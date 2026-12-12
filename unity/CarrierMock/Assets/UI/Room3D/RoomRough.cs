using System;
using System.Collections.Generic;
using UnityEngine;

// 部品ごとのラフ画の処理を、本物の 3D の部屋に実行中にかける（GPU の仕上げ）。
// 根拠: ユーザー 2026-11-02「それぞれの部品をラフ画みたいな感じにしたい」→ 見本 B3d →「案3でやって欲しい」。発注書 scratch/dec097/soft-room/order-rough-runtime.md。
// アルゴリズムと値の正本は ArtSource/make-room-rough.py（stylize・plates_over）。入力の作り（部品の色分け・人の板の桃色と緑の 2 枚）は Assets/Editor/RoomPartsExport.cs と同じ。
// 部品の見分けは頂点色（結合の前に入れる。StaticBatchingUtility.Combine は頂点色を結合したメッシュへ持ち越す）。番号は各チャンネル 32 刻みの 8 段階（RoomPartsExport と同じ符号・lowp の補間でも崩れない）。
// 部屋の型には依らない。部屋ごとの値は RoomRoughStyle で渡す。
public sealed class RoomRough : IDisposable
{
    // 戻り順の確かめ（Editor の RoomRoughParity）だけが立てる。立っていると Render が投げる
    public static bool FailForCheck;

    const int LutWidth = 512;
    const int NoiseSize = 256;
    // make-room-rough.py の SEED
    const int Seed = 5;
    // Render が作る Target の数（下の Target 呼び出しと同じ数に保つ）。端末の行に出す
    const int DeviceTargetCount = 7;
    // RoomRough.shader のパスの数（0〜4 は取締役会・経営会議、5〜8 は本社の毎コマ）
    const int FramePassCount = 9;
    // RoomRough.shader の遮へいの検査（fragCheck）
    const int CheckPass = 4;

    readonly GameObject _root;
    readonly Camera _camera;
    readonly RoomRoughStyle _style;
    // 本社の線のゆがみの強さ（WOB1）。本社（毎コマ）以外は 1
    readonly float _wobble;
    readonly List<string> _groups = new List<string> { L.T("(背景)") };
    readonly List<MeshRenderer> _parts = new List<MeshRenderer>();
    // 部品の組ごとの材質の色（_groups の 1 番から）。どの姿勢にも映らなかった組の表の色に使う
    readonly List<Color32> _groupColors = new List<Color32>();
    // 人の板（表・裏）と名札
    readonly List<MeshRenderer> _plates = new List<MeshRenderer>();
    readonly List<MeshRenderer> _platesByDistance = new List<MeshRenderer>();
    // 部品ごとに複製したメッシュ（部品・元のメッシュ・複製）。Share には入れず、部屋の解放で ReleaseCopies が消す
    readonly List<(MeshFilter Filter, Mesh Original, Mesh Copy)> _copies = new List<(MeshFilter Filter, Mesh Original, Mesh Copy)>();
    readonly Shader _idShader;
    readonly Shader _flatShader;
    readonly Shader _finishShader;
    Material _finish;
    Texture2D _noise;
    Texture2D _lut;
    // 光ありの絵の段を決めたか（部屋ごとに 1 回・RoomMsaa）
    bool _litDecided;

    public int GroupCount => _groups.Count - 1;
    public int MeshesCopied => _copies.Count;
    // 部屋が作ったメッシュのうち、複製せずに頂点色を入れた数
    public int MeshesInPlace { get; private set; }
    // 最後の Render の内訳（ms）。表を作るのは最初の 1 回だけ
    public string Timing { get; private set; } = string.Empty;

    // 部屋を組んだ直後・結合の前に呼ぶ。rtrough0・シェーダーが読めない・対応しないときは null（投げない。理由は警告に出す）。
    // owned は部屋が作ったメッシュ（HqMaterialShare.Owned など）。null は「作ったメッシュは無い」と扱い、全部品を複製する
    // 失敗は条件の判定で知る（WebGL は webGLExceptionSupport=1 で、明示の throw 以外は catch に届かない・本部長の返事 honbucho-ok-webview-rt.md の直し 1）。catch は残りの網
    public static RoomRough TryCreate(GameObject root, Camera camera, RoomRoughStyle style, IEnumerable<UnityEngine.Object> owned = null)
    {
        if (LaunchOptions.Has("rtrough0")) return null;
        if (style.PerFrame && FailsAt("ctor")) return null;
        try
        {
            LogDevice();
            var rough = new RoomRough(root, camera, style);
            var error = rough.Init(owned);
            if (error == null) return rough;
            Debug.LogWarning("[rt3d] ラフ画の処理を用意できない。書き出した絵に戻す: " + error);
            return null;
        }
        catch (Exception error)
        {
            Debug.LogWarning("[rt3d] ラフ画の処理を用意できない。書き出した絵に戻す: " + error.Message);
            return null;
        }
    }

    // Android WebView で止まる起動の段を切り分けるための端末の値（発注書 scratch/dec097/soft-room/order-wv1-stagelog.md）
    static bool _deviceLogged;
    static void LogDevice()
    {
        if (_deviceLogged) return;
        _deviceLogged = true;
        Debug.Log("[rt3d] device gpu=" + SystemInfo.graphicsDeviceName + " ver=" + SystemInfo.graphicsDeviceVersion
            + " vendor=" + SystemInfo.graphicsDeviceVendor + " maxTex=" + SystemInfo.maxTextureSize
            + " fmt=ARGB32:" + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32)
            + ",ARGBHalf:" + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBHalf)
            + ",ARGBFloat:" + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGBFloat)
            + ",Depth:" + SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.Depth)
            + " rt=1920x1080 count=" + DeviceTargetCount + "+msaa");
    }

    // 本社の線のゆがみの強さ（発注書 WOB1）。語は ScreenTag.Enabled（デバッグ表示が入ったとき）の中でだけ読む。無ければ 1（今の絵）
    static float WobbleOf()
    {
        if (!ScreenTag.Enabled) return 1f;
        if (LaunchOptions.Has("rtwobble50")) return 0.5f;
        if (LaunchOptions.Has("rtwobble25")) return 0.25f;
        return 1f;
    }

    RoomRough(GameObject root, Camera camera, RoomRoughStyle style)
    {
        Debug.Log("[rt3d] stage ctor-start");
        _root = root;
        _camera = camera;
        _style = style;
        _wobble = style.PerFrame ? WobbleOf() : 1f;
        if (style.PerFrame) Debug.Log("[rt3d] hq room wobble=" + _wobble.ToString("F2", System.Globalization.CultureInfo.InvariantCulture));
        _idShader = Resources.Load<Shader>("Room3D/RoomRoughId");
        _finishShader = Resources.Load<Shader>("Room3D/RoomRough");
        // 人の板を写すときの部屋の部品（背景と同じ色の無光）。実行版に常時同梱（Assets/Editor/EnsureRoomShaders.cs）
        _flatShader = Shader.Find("Unlit/Color");
    }

    // 失敗の理由を返す（null は成功）。失敗したら部品を元のメッシュへ戻し、作った物を消してある
    string Init(IEnumerable<UnityEngine.Object> owned)
    {
        var error = Missing(_idShader, "Room3D/RoomRoughId") ?? Missing(_finishShader, "Room3D/RoomRough") ?? Missing(_flatShader, "Unlit/Color");
        if (error == null)
        {
            Debug.Log("[rt3d] stage ctor-material");
            _finish = new Material(_finishShader);
            // 本社の段（毎コマ）は板の描画と仕上げの入口（RoomRough.shader の 5〜8）を使う。WebGL で読めずに別のシェーダーに替わると数が減る
            if (_style.PerFrame && _finish.passCount < FramePassCount) error = L.F("RoomRough のパスが {0}（{1} 未満）", _finish.passCount, FramePassCount);
        }
        if (error == null)
        {
            Debug.Log("[rt3d] stage ctor-noise");
            _noise = MakeNoise();
            Debug.Log("[rt3d] stage ctor-tag");
            error = Tag(owned);
        }
        if (error == null)
        {
            Debug.Log("[rt3d] stage ctor-done");
            return null;
        }
        // 結合の前に失敗した（TryCreate は null を返す）。部品を元のメッシュへ戻してから複製を消す
        foreach (var copy in _copies)
            if (copy.Filter != null) copy.Filter.sharedMesh = copy.Original;
        ReleaseCopies();
        Dispose();
        return error;
    }

    static string Missing(Shader shader, string name)
    {
        return shader == null || !shader.isSupported ? L.F("シェーダーが無い・対応しない: {0}", name) : null;
    }

    string Tag(IEnumerable<UnityEngine.Object> owned)
    {
        var ownedSet = owned == null ? new HashSet<UnityEngine.Object>() : new HashSet<UnityEngine.Object>(owned);
        var renderers = _root.GetComponentsInChildren<MeshRenderer>(true);
        // 使う部品の数は先に全部品を見て数える（同じメッシュを 2 つ以上の部品が使うと、後の部品の色が前の色を上書きする）
        var uses = new Dictionary<Mesh, int>();
        foreach (var renderer in renderers)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            uses[filter.sharedMesh] = uses.TryGetValue(filter.sharedMesh, out var count) ? count + 1 : 1;
        }
        var index = new Dictionary<string, int> { { "(背景)", 0 } };
        foreach (var renderer in renderers)
        {
            var filter = renderer.GetComponent<MeshFilter>();
            if (filter == null || filter.sharedMesh == null) continue;
            var plate = _style.IsPlate(renderer);
            var id = 0;
            if (!plate)
            {
                var group = _style.MergeGroup(renderer.name);
                if (!index.TryGetValue(group, out id))
                {
                    id = _groups.Count;
                    if (id >= LutWidth) return L.F("部品の組が {0} を超えた", (LutWidth - 1));
                    index[group] = id;
                    _groups.Add(group);
                    var material = renderer.sharedMaterial;
                    _groupColors.Add(material != null && material.HasProperty("_Color") ? (Color32)material.color : new Color32(255, 255, 255, 255));
                }
                _parts.Add(renderer);
            }
            else _plates.Add(renderer);
            var mesh = filter.sharedMesh;
            // HqRoomBuilder.TileMesh と同じ扱い（読めないメッシュには色を入れられない）
            if (!mesh.isReadable) return L.F("組み込みメッシュを読めない（頂点色を入れられない）: {0}", mesh.name);
            // 部屋が作ったメッシュで、使う部品が 1 つだけならそのまま色を入れる。組み込みのメッシュは全部品が同じ物を指すので、部品ごとに複製してから入れる
            if (ownedSet.Contains(mesh) && uses[mesh] == 1) MeshesInPlace++;
            else
            {
                var original = mesh;
                mesh = UnityEngine.Object.Instantiate(mesh);
                filter.sharedMesh = mesh;
                _copies.Add((filter, original, mesh));
            }
            var color = new Color32((byte)(((id >> 6) & 7) * 32), (byte)(((id >> 3) & 7) * 32), (byte)((id & 7) * 32), (byte)(plate ? 0 : 255));
            var colors = new Color32[mesh.vertexCount];
            for (var i = 0; i < colors.Length; i++) colors[i] = color;
            mesh.colors32 = colors;
        }
        return null;
    }

    // 止まった段を最後の行に残すため、段の直前に出す
    bool _stageLogged;
    void Stage(string name)
    {
        if (!_stageLogged) Debug.Log("[rt3d] stage " + name);
    }

    // 最後の Render・RenderFrame が false を返した理由
    public string FailReason { get; private set; }

    // 段の行を出し、失敗の段を真似る道（rtroughfail-<段>・debugtag のときだけ）なら false
    bool Step(string name)
    {
        Stage(name);
        if (!FailsAt(name)) return true;
        FailReason = L.F("失敗の段を真似る道（{0}）", name);
        return false;
    }

    // shoot は光ありの絵を target へ描く（環境・MSAA・解決は呼び出し側の道。部屋のカメラの背景色をそのまま使う）。
    // 失敗は false と FailReason で返す（投げない）。Android WebView で check の段の throw が catch に届かずに止まった（提案書 webview-fix-proposal.md・発注 WV2）
    public bool Render(RenderTexture picture, Action<RenderTexture> shoot)
    {
        FailReason = null;
        if (FailForCheck)
        {
            FailReason = L.T("戻り順の確かめのための失敗");
            return false;
        }
        int w = picture.width, h = picture.height;
        var made = new List<RenderTexture>();
        // Graphics.Blit は書いた先を RenderTexture.active に残す。残すと、呼び出し側が絵の置き場を解放するときに警告が出る
        var previousActive = RenderTexture.active;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var laps = new List<string>();
        void Lap(string name)
        {
            laps.Add(name + "=" + watch.ElapsedMilliseconds);
            watch.Restart();
        }
        try
        {
            // 置き場は使う直前に作る（撮影の MSAA と重なる GPU のメモリの山を下げる）
            if (!Step("lit")) return false;
            var lit = Target(made, w, h, 0);
            if (lit == null) return false;
            shoot(lit);
            RoomMsaa.BlackenIfSimulated(lit);
            Lap("lit");
            if (!Step("id")) return false;
            var id = Target(made, w, h, 24);
            if (id == null) return false;
            ShootId(id);
            Lap("id");
            if (_lut == null)
            {
                if (!Step("lut")) return false;
                var decided = DecideOrAccumulate(lit, id, shoot);
                if (decided != null)
                {
                    FailReason = decided;
                    return false;
                }
                var error = MakeLut(out _lut);
                if (error != null)
                {
                    FailReason = error;
                    return false;
                }
                Lap("lut");
            }
            if (!Step("plates")) return false;
            var plateM = Target(made, w, h, 0);
            if (plateM == null) return false;
            ShootPlates(plateM, Color.magenta, shoot);
            Stage("plate-g");
            var plateG = Target(made, w, h, 0);
            if (plateG == null) return false;
            ShootPlates(plateG, Color.green, shoot);
            if (!Step("check")) return false;
            if (!CheckOccluders(plateM, plateG, out var reason))
            {
                FailReason = reason;
                return false;
            }
            Lap("plates");

            if (!Step("finish")) return false;
            var prep = Target(made, w, h, 0);
            var half = Target(made, w, h, 0);
            var smooth = Target(made, w, h, 0);
            if (prep == null || half == null || smooth == null) return false;

            _finish.SetVector("_Size", new Vector4(w, h, 1f / w, 1f / h));
            _finish.SetFloat("_Soft", _style.Soft);
            _finish.SetFloat("_Ink", _style.InkOf(w));
            _finish.SetFloat("_InkLight", RoomRoughStyle.InkLight);
            _finish.SetTexture("_Id", id);
            _finish.SetTexture("_Lut", _lut);
            _finish.SetTexture("_Noise", _noise);
            _finish.SetTexture("_Edge", prep);
            _finish.SetTexture("_Smooth", smooth);
            _finish.SetTexture("_PlateM", plateM);
            _finish.SetTexture("_PlateG", plateG);
            Graphics.Blit(lit, prep, _finish, 0);
            Graphics.Blit(prep, half, _finish, 1);
            Graphics.Blit(half, smooth, _finish, 2);
            Graphics.Blit(lit, picture, _finish, 3);
            Lap("finish");
            Stage("done");
            return true;
        }
        finally
        {
            _stageLogged = true;
            Timing = string.Join(" ", laps);
            RenderTexture.active = previousActive;
            foreach (var rt in made)
            {
                rt.Release();
                MeetingRoomBuilder.Kill(rt);
            }
        }
    }

    // ---- 毎コマ描く部屋（本社）。設計 scratch/dec097/soft-room/rt-rooms-design.md §2・発注書 order-hq2-runtime.md ----
    // RT は持ち続け、部屋の画面を離れたら ReleaseTargets で放す。失敗は false で返す（投げない）。呼び出し側はふつうの 3D に戻す

    // 失敗の段を真似る道の段の名前（URL の語 rtroughfail-<段>。debugtag のときだけ効く）
    public static readonly string[] FrameStages = { "ctor", "targets", "lut", "lit", "id", "blur", "plate", "finish" };
    // 取締役会・経営会議（Render）の段。同じ URL の語で真似る
    public static readonly string[] RenderStages = { "lit", "id", "lut", "plates", "check", "finish" };
    // Editor の RoomRoughParity だけが立てる（URL の語と同じ道を通す）
    public static string FailStageForCheck;
    static string _urlFailStage;
    static readonly HashSet<string> FrameStagesLogged = new HashSet<string>();

    RenderTexture _fLit, _fId, _fPrep, _fHalf, _fSmooth, _fPlate;
    // 光あり・ID・ぼかしが今のカメラの姿勢のものか（止まったコマは描き直さない）
    bool _frameReady;
    Material _plateMaterial;
    UnityEngine.Rendering.CommandBuffer _plateCommands;

    // 最後の RenderFrame の内訳（ms）: 光あり・ID・ぼかし・板・仕上げ（描き直さなかった段は 0）
    public readonly double[] FrameMs = new double[5];
    public RenderTexture PlateTarget => _fPlate;
    public bool HasLut => _lut != null;

    static bool FailsAt(string stage)
    {
        var fail = FailStageForCheck;
        if (fail == null)
        {
            if (_urlFailStage == null)
            {
                _urlFailStage = string.Empty;
                // 公開版の通常の URL では効かない（発注書の完了条件 9）
                if (ScreenTag.Enabled)
                {
                    foreach (var name in FrameStages)
                        if (LaunchOptions.Has("rtroughfail-" + name)) _urlFailStage = name;
                    foreach (var name in RenderStages)
                        if (LaunchOptions.Has("rtroughfail-" + name)) _urlFailStage = name;
                }
            }
            fail = _urlFailStage;
        }
        if (fail != stage) return false;
        Debug.LogWarning("[rt3d] stage " + stage + " fail=check（失敗の段を真似る道）");
        return true;
    }

    // 本社の段の行。段ごとに最初の 1 回だけ（止まったコマでは板と仕上げしか通らないため、段の名前で数える）
    static bool FrameStep(string stage)
    {
        if (FrameStagesLogged.Add(stage)) Debug.Log("[rt3d] stage hq-" + stage);
        return !FailsAt(stage);
    }

    static RenderTexture MakeTarget(int w, int h, int depth)
    {
        var rt = new RenderTexture(w, h, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            antiAliasing = 1,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        if (rt.Create()) return rt;
        rt.Release();
        MeetingRoomBuilder.Kill(rt);
        return null;
    }

    bool EnsureFrameTargets(int w, int h)
    {
        if (_fLit != null && _fLit.width == w && _fLit.height == h
            && _fLit.IsCreated() && _fId.IsCreated() && _fPrep.IsCreated() && _fHalf.IsCreated() && _fSmooth.IsCreated() && _fPlate.IsCreated())
            return true;
        ReleaseTargets();
        if (!FrameStep("targets")) return false;
        if (w <= 0 || h <= 0 || w > SystemInfo.maxTextureSize || h > SystemInfo.maxTextureSize
            || !SystemInfo.SupportsRenderTextureFormat(RenderTextureFormat.ARGB32))
        {
            Debug.LogWarning("[rt3d] 本社のラフ画の置き場を作れない（" + w + "×" + h + "・形式）");
            return false;
        }
        _fLit = MakeTarget(w, h, 0);
        _fId = MakeTarget(w, h, 24);
        _fPrep = MakeTarget(w, h, 0);
        _fHalf = MakeTarget(w, h, 0);
        _fSmooth = MakeTarget(w, h, 0);
        _fPlate = MakeTarget(w, h, 0);
        if (_fLit != null && _fId != null && _fPrep != null && _fHalf != null && _fSmooth != null && _fPlate != null) return true;
        Debug.LogWarning("[rt3d] 本社のラフ画の置き場を作れない（RenderTexture.Create が失敗）");
        ReleaseTargets();
        return false;
    }

    // 持ち続けている RT を全部放す（部屋の画面を離れたとき）。表（LUT）は残す。次の RenderFrame で作り直す
    public void ReleaseTargets()
    {
        _frameReady = false;
        foreach (var rt in new[] { _fLit, _fId, _fPrep, _fHalf, _fSmooth, _fPlate })
        {
            if (rt == null) continue;
            if (RenderTexture.active == rt) RenderTexture.active = null;
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
        }
        _fLit = _fId = _fPrep = _fHalf = _fSmooth = _fPlate = null;
    }

    // 表の 1 姿勢ぶん（本社はコマ 0 と 53 の姿勢で呼ぶ）。shootLit は人の板を隠した光ありの絵を描く
    public bool AddLutSample(int w, int h, Action<RenderTexture> shootLit)
    {
        if (_lut != null) return true;
        if (!EnsureFrameTargets(w, h)) return false;
        if (!FrameStep("lut")) return false;
        var previousActive = RenderTexture.active;
        shootLit(_fLit);
        RoomMsaa.BlackenIfSimulated(_fLit);
        ShootId(_fId);
        var decided = DecideOrAccumulate(_fLit, _fId, shootLit);
        RenderTexture.active = previousActive;
        _frameReady = false;
        if (decided == null) return true;
        FailReason = decided;
        return false;
    }

    public bool FreezeLut()
    {
        if (_lut != null) return true;
        var error = MakeLut(out _lut);
        if (error == null) return true;
        Debug.LogWarning("[rt3d] 本社の表を作れない: " + error);
        return false;
    }

    // 1 コマ。cameraMoved が偽で前のコマの光あり・ID・ぼかしが残っていれば、板と仕上げだけ描く。
    // noiseOffset は模様の読み位置のずれ（1920 の画素・カメラの回転の分）
    public bool RenderFrame(RenderTexture picture, Action<RenderTexture> shootLit, bool cameraMoved, Vector2 noiseOffset)
    {
        Array.Clear(FrameMs, 0, FrameMs.Length);
        if (FailForCheck || _lut == null) return false;
        int w = picture.width, h = picture.height;
        if (!EnsureFrameTargets(w, h)) return false;
        var previousActive = RenderTexture.active;
        var started = System.Diagnostics.Stopwatch.GetTimestamp();
        double Lap()
        {
            var now = System.Diagnostics.Stopwatch.GetTimestamp();
            var ms = (now - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            started = now;
            return ms;
        }
        var ok = DrawFrame(picture, shootLit, cameraMoved || !_frameReady, noiseOffset, Lap);
        RenderTexture.active = previousActive;
        Timing = "lit=" + FrameMs[0].ToString("F1") + " id=" + FrameMs[1].ToString("F1") + " blur=" + FrameMs[2].ToString("F1")
            + " plate=" + FrameMs[3].ToString("F1") + " finish=" + FrameMs[4].ToString("F1");
        return ok;
    }

    bool DrawFrame(RenderTexture picture, Action<RenderTexture> shootLit, bool redraw, Vector2 noiseOffset, Func<double> lap)
    {
        int w = picture.width, h = picture.height;
        _finish.SetVector("_Size", new Vector4(w, h, 1f / w, 1f / h));
        // 値は 1920 の画素で書いてある（make-room-rough.py の PARAMS）。960 の絵では 2
        _finish.SetFloat("_Scale", 1920f / w);
        _finish.SetVector("_Offset", new Vector4(noiseOffset.x, noiseOffset.y, 0, 0));
        _finish.SetFloat("_Wobble", _wobble);
        _finish.SetFloat("_Ink", _style.InkOf(w));
        _finish.SetFloat("_InkLight", RoomRoughStyle.InkLight);
        _finish.SetTexture("_Id", _fId);
        _finish.SetTexture("_Lut", _lut);
        _finish.SetTexture("_Noise", _noise);
        _finish.SetTexture("_Edge", _fPrep);
        _finish.SetTexture("_Smooth", _fSmooth);
        _finish.SetTexture("_Plate", _fPlate);
        if (redraw)
        {
            _frameReady = false;
            if (!FrameStep("lit")) return false;
            shootLit(_fLit);
            RoomMsaa.BlackenIfSimulated(_fLit);
            FrameMs[0] = lap();
            if (!FrameStep("id")) return false;
            ShootId(_fId);
            FrameMs[1] = lap();
            if (!FrameStep("blur")) return false;
            Graphics.Blit(_fLit, _fPrep, _finish, 0);
            Graphics.Blit(_fPrep, _fHalf, _finish, 5);
            Graphics.Blit(_fHalf, _fSmooth, _finish, 6);
            FrameMs[2] = lap();
            _frameReady = true;
        }
        if (!FrameStep("plate")) return false;
        DrawPlates();
        FrameMs[3] = lap();
        if (!FrameStep("finish")) return false;
        Graphics.Blit(_fLit, picture, _finish, 7);
        FrameMs[4] = lap();
        return true;
    }

    // 人の板だけを、ID の絵の深度で机・椅子に隠しながら前乗算で 1 回描く（本社の板は無光の RoomFade なので光の計算が要らない）。
    // 部屋の描画の外で描くので、カメラの行列を先に入れる（RoomRough.shader の 8）
    void DrawPlates()
    {
        _plateMaterial ??= new Material(_finishShader);
        _plateCommands ??= new UnityEngine.Rendering.CommandBuffer { name = "RoomRough plates" };
        _plateCommands.Clear();
        _plateCommands.SetRenderTarget(_fPlate, _fId);
        _plateCommands.ClearRenderTarget(false, true, Color.clear);
        Graphics.ExecuteCommandBuffer(_plateCommands);
        // 板どうしは深度を書かないので、カメラから遠い順に描いて手前の板を上に重ねる（始まりの演出で後ろの秘書が朝倉の前に出た・20261202-16cf1f0a）
        _platesByDistance.Clear();
        _platesByDistance.AddRange(_plates);
        var eye = _camera.transform.position;
        _platesByDistance.Sort((a, b) => a == null || b == null ? 0 : (b.bounds.center - eye).sqrMagnitude.CompareTo((a.bounds.center - eye).sqrMagnitude));
        foreach (var plate in _platesByDistance)
        {
            if (plate == null || !plate.enabled || !plate.gameObject.activeInHierarchy) continue;
            var source = plate.sharedMaterial;
            if (source == null || source.mainTexture == null) continue;
            _plateMaterial.SetTexture("_PlateTex", source.mainTexture);
            _plateMaterial.SetVector("_PlateTex_ST", new Vector4(source.mainTextureScale.x, source.mainTextureScale.y, source.mainTextureOffset.x, source.mainTextureOffset.y));
            // rt3dnofade の道（Unlit/Transparent・透明度を画素に焼いた絵）には _Alpha が無い
            _plateMaterial.SetFloat("_Alpha", source.HasProperty("_Alpha") ? source.GetFloat("_Alpha") : 1f);
            _plateCommands.Clear();
            _plateCommands.SetRenderTarget(_fPlate, _fId);
            _plateCommands.SetViewProjectionMatrices(_camera.worldToCameraMatrix, _camera.projectionMatrix);
            _plateCommands.DrawRenderer(plate, _plateMaterial, 0, 8);
            Graphics.ExecuteCommandBuffer(_plateCommands);
        }
    }

    // 作れなければ null と FailReason（作りかけは made に入れて、Render の finally が消す）
    RenderTexture Target(List<RenderTexture> made, int w, int h, int depth)
    {
        var rt = new RenderTexture(w, h, depth, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear)
        {
            antiAliasing = 1,
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        made.Add(rt);
        if (rt.Create()) return rt;
        FailReason = L.F("RenderTexture を作れない（ラフ画の処理・{0}×{1}・深度 {2}）", w, h, depth);
        return null;
    }

    // 部品の番号の絵（MSAA なし・背景は 0）。人の板と名札は頂点色の透明度 0 で捨てる
    void ShootId(RenderTexture target)
    {
        var cam = _camera;
        var background = cam.backgroundColor;
        bool hdr = cam.allowHDR, msaa = cam.allowMSAA;
        try
        {
            cam.backgroundColor = Color.clear;
            cam.targetTexture = target;
            // 本社は板を ID の絵の深度で隠す（DrawPlates）。HDR・MSAA の中間の置き場に描くと、色だけが写されて深度が target に残らない
            if (_style.PerFrame)
            {
                cam.allowHDR = false;
                cam.allowMSAA = false;
            }
            cam.RenderWithShader(_idShader, "RenderType");
        }
        finally
        {
            cam.targetTexture = null;
            cam.backgroundColor = background;
            cam.allowHDR = hdr;
            cam.allowMSAA = msaa;
        }
    }

    // 遮へいの差し替えが効かないと、部屋の部品が桃色・緑の 2 枚で同じ色になり |m−g| が 0 に近づく（人の板が部屋ごと透けずに重なる）。
    // 縮めた差の絵（96×54・1 回だけ読む）の平均が半分（128）に届かなければ false。人の板は画面の一部なので、効いていれば平均は 255 に近い。
    // 段の行と値は WebView の切り分け用（本部長の返事 honbucho-ok-webview-fix.md の補い 1: パス 4 が無ければ Blit の前に戻る・mean は常に出す）
    bool CheckOccluders(RenderTexture plateM, RenderTexture plateG, out string reason)
    {
        reason = null;
        var shader = _finish.shader;
        var supported = shader != null && shader.isSupported;
        if (!_stageLogged)
            Debug.Log("[rt3d] check-pre shader=" + (shader != null ? shader.name : "null") + " supported=" + supported + " passCount=" + _finish.passCount
                + " plateM=" + plateM.width + "x" + plateM.height + " created=" + plateM.IsCreated()
                + " plateG=" + plateG.width + "x" + plateG.height + " created=" + plateG.IsCreated());
        Stage("check-support");
        if (!supported || _finish.passCount <= CheckPass)
        {
            reason = L.F("遮へいの検査のパス {0} が無い・対応しない（supported={1} passCount={2}）", CheckPass, supported, _finish.passCount);
            return false;
        }
        if (!plateM.IsCreated() || !plateG.IsCreated())
        {
            reason = L.T("人の板の絵が無い（遮へいの検査）");
            return false;
        }
        var small = new RenderTexture(96, 54, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear) { antiAliasing = 1, filterMode = FilterMode.Point };
        try
        {
            if (!small.Create())
            {
                reason = L.T("RenderTexture を作れない（遮へいの検査）");
                return false;
            }
            Stage("check-blit");
            _finish.SetTexture("_PlateG", plateG);
            Graphics.Blit(plateM, small, _finish, CheckPass);
            Stage("check-read");
            long sum = 0;
            var px = Read(small);
            foreach (var p in px) sum += p.r;
            var mean = sum / (double)px.Length;
            if (!_stageLogged) Debug.Log("[rt3d] check mean=" + mean.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture));
            if (mean >= 128) return true;
            reason = "人の板の遮へいが効いていない（桃色と緑の差の平均 " + mean.ToString("0") + " < 128）";
            return false;
        }
        finally
        {
            if (RenderTexture.active == small) RenderTexture.active = null;
            small.Release();
            MeetingRoomBuilder.Kill(small);
        }
    }

    // 人の板と名札だけを元の材質で、背景を桃色か緑にして描く。部屋の部品は背景と同じ色の無光で描き、椅子・机に隠れる所を残す
    void ShootPlates(RenderTexture target, Color background, Action<RenderTexture> shoot)
    {
        var cam = _camera;
        var savedBackground = cam.backgroundColor;
        var saved = new Material[_parts.Count][];
        var occluder = new Material(_flatShader) { color = background };
        try
        {
            for (var i = 0; i < _parts.Count; i++)
            {
                saved[i] = _parts[i].sharedMaterials;
                var mats = new Material[saved[i].Length];
                for (var k = 0; k < mats.Length; k++) mats[k] = occluder;
                _parts[i].sharedMaterials = mats;
            }
            cam.backgroundColor = background;
            shoot(target);
            RoomMsaa.BlackenIfSimulated(target);
        }
        finally
        {
            for (var i = 0; i < _parts.Count; i++)
                if (saved[i] != null) _parts[i].sharedMaterials = saved[i];
            cam.backgroundColor = savedBackground;
            MeetingRoomBuilder.Kill(occluder);
        }
    }

    // 部品ごとの値の表（512×3）。行 0: 光ありの絵の中央値の色・行 1: 筆跡の角度°・間隔 px・濃さ×100・柄を残すか・行 2: 中央値の輝度×256（16 bit）。
    // 毎回取り直さない（毎コマ描く本社で、影の面と斜線がちらつくため）。作るのは Render（1 姿勢）と AddLutSample・FreezeLut（本社の 2 姿勢）

    // 度数（色・輝度・画素数）。本社は 2 つの姿勢の絵を同じ度数に足してから表にする（設計 rt-rooms-design.md §2-4）
    sealed class Histogram
    {
        public int[] Channel, Lum, Count;
        public long Unknown, Total;
    }

    Histogram _histogram;

    // 光ありの総和（r＋g＋b の合計）を返す。段を決めるとき（DecideOrAccumulate）の判定に使う
    long Accumulate(RenderTexture lit, RenderTexture id)
    {
        Stage("lut-read-lit");
        var litPx = Read(lit);
        Stage("lut-read-id");
        var idPx = Read(id);
        Stage("lut-hist");
        var n = _groups.Count;
        var h = _histogram ??= new Histogram { Channel = new int[n * 768], Lum = new int[n * 766], Count = new int[n] };
        long litSum = 0;
        for (var i = 0; i < idPx.Length; i++)
        {
            var c = idPx[i];
            var k = ((c.r + 16) / 32 & 7) * 64 + ((c.g + 16) / 32 & 7) * 8 + ((c.b + 16) / 32 & 7);
            if (k >= n)
            {
                k = 0;
                h.Unknown++;
            }
            var p = litPx[i];
            litSum += p.r + p.g + p.b;
            h.Channel[k * 768 + p.r]++;
            h.Channel[k * 768 + 256 + p.g]++;
            h.Channel[k * 768 + 512 + p.b]++;
            h.Lum[k * 766 + p.r + p.g + p.b]++;
            h.Count[k]++;
        }
        h.Total += idPx.Length;
        return litSum;
    }

    // 光ありの絵の段を決める（部屋ごとに 1 回）。lit は今の段で描いて解決し、id も描いてある。集計した光ありの総和が 0 の段は、表の集計を捨てて次の段で描き直す（RoomMsaa）。
    // 決めたあとは、その段の絵を集計するだけ。どの段も 0 なら理由を返す（null は成功）
    string DecideOrAccumulate(RenderTexture lit, RenderTexture id, Action<RenderTexture> shootLit)
    {
        if (_litDecided)
        {
            Accumulate(lit, id);
            return null;
        }
        var tried = new List<string>();
        while (true)
        {
            var aa = RoomMsaa.Current;
            _histogram = null;
            var sum = Accumulate(lit, id);
            tried.Add(aa + ":" + sum);
            if (sum > 0 || RoomMsaa.CheckOffForCheck)
            {
                _litDecided = true;
                RoomMsaa.Adopt(aa, sum, string.Join(",", tried));
                return null;
            }
            if (!RoomMsaa.Lower())
            {
                var reason = L.F("光ありの絵の輝度の総和が全段 0（段 {0}）", string.Join(",", tried));
                RoomMsaa.Fail(string.Join(",", tried), reason);
                return reason;
            }
            shootLit(lit);
            RoomMsaa.BlackenIfSimulated(lit);
        }
    }

    // 失敗の理由を返す（null は成功）。どの絵にも映らなかった部品は、材質の色・輝度 128 にする（黒にすると別の姿勢で映ったとき黒く塗られる）
    string MakeLut(out Texture2D lut)
    {
        lut = null;
        var h = _histogram;
        _histogram = null;
        if (h == null) return L.T("表の絵が 1 枚も無い");
        var n = _groups.Count;
        // 頂点色が結合で落ちる・ID の絵が描けないと、部品が背景か未知の番号になる。黙って平らな絵を出さず、戻り道へ回す
        var visible = 0;
        for (var k = 1; k < n; k++)
            if (h.Count[k] > 0) visible++;
        if (visible < 2) return L.F("ID の絵に部品が {0} 組しか無い（頂点色か ID の描画が効いていない）", visible);
        if (h.Unknown > h.Total * 0.02) return "ID の絵に未知の番号が " + (100.0 * h.Unknown / h.Total).ToString("0.0") + "% ある（2% を超えた）";
        var px = new Color32[LutWidth * 3];
        for (var k = 0; k < n; k++)
        {
            var name = _groups[k];
            var keep = _style.ImageParts.Contains(name) || (_style.KeepImage != null && _style.KeepImage(name));
            var stroke = (Prefix: (string)null, Angle: 0, Gap: 0, Op: 0f);
            foreach (var s in _style.Strokes)
            {
                if (!name.StartsWith(s.Prefix, StringComparison.Ordinal)) continue;
                stroke = s;
                break;
            }
            px[LutWidth + k] = new Color32((byte)stroke.Angle, (byte)stroke.Gap, (byte)Mathf.RoundToInt(stroke.Op * 100f), (byte)(keep ? 255 : 0));
            // 輪郭の線の重み（RoomRoughStyle.InkWeightOf・100 が 1 倍）。3 段目の B は空いていた
            var weight = (byte)Mathf.Clamp(Mathf.RoundToInt(_style.InkWeightOf(name) * 100f), 0, 255);
            if (h.Count[k] == 0)
            {
                if (k == 0) continue;
                var fallback = _groupColors[k - 1];
                px[k] = new Color32(fallback.r, fallback.g, fallback.b, 255);
                px[LutWidth * 2 + k] = new Color32(128, 0, weight, 255);
                continue;
            }
            var r = Median(h.Channel, k * 768, 256, h.Count[k]);
            var g = Median(h.Channel, k * 768 + 256, 256, h.Count[k]);
            var b = Median(h.Channel, k * 768 + 512, 256, h.Count[k]);
            px[k] = new Color32((byte)Mathf.RoundToInt(r), (byte)Mathf.RoundToInt(g), (byte)Mathf.RoundToInt(b), 255);
            var med = Mathf.Clamp(Mathf.RoundToInt(Median(h.Lum, k * 766, 766, h.Count[k]) / 3f * 256f), 0, 65535);
            px[LutWidth * 2 + k] = new Color32((byte)(med >> 8), (byte)(med & 255), weight, 255);
        }
        Stage("lut-apply");
        lut = new Texture2D(LutWidth, 3, TextureFormat.RGBA32, false, true)
        {
            filterMode = FilterMode.Point,
            wrapMode = TextureWrapMode.Clamp,
        };
        lut.SetPixels32(px);
        lut.Apply(false, true);
        return null;
    }

    // numpy の median と同じ（数が偶数なら真ん中の 2 つの平均）
    static float Median(int[] hist, int offset, int bins, int count)
    {
        int lo = (count - 1) / 2, hi = count / 2, seen = 0, loValue = -1;
        for (var v = 0; v < bins; v++)
        {
            seen += hist[offset + v];
            if (loValue < 0 && seen > lo) loValue = v;
            if (seen > hi) return (loValue + v) * 0.5f;
        }
        return loValue;
    }

    static Color32[] Read(RenderTexture rt)
    {
        var previous = RenderTexture.active;
        var texture = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false, true);
        try
        {
            RenderTexture.active = rt;
            texture.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            return texture.GetPixels32();
        }
        finally
        {
            RenderTexture.active = previous;
            MeetingRoomBuilder.Kill(texture);
        }
    }

    // make-room-rough.py の乱数の代わり: 4 チャンネルそれぞれに独立の正規乱数（値 v/6+0.5・±3σ で切る）。シェーダーが格子として読む
    static Texture2D MakeNoise()
    {
        var random = new System.Random(Seed);
        var px = new Color32[NoiseSize * NoiseSize];
        byte Next()
        {
            var u1 = 1.0 - random.NextDouble();
            var u2 = random.NextDouble();
            var v = Math.Sqrt(-2.0 * Math.Log(u1)) * Math.Cos(2.0 * Math.PI * u2);
            return (byte)Math.Round(Math.Clamp(v / 6.0 + 0.5, 0.0, 1.0) * 255.0);
        }
        for (var i = 0; i < px.Length; i++) px[i] = new Color32(Next(), Next(), Next(), Next());
        var noise = new Texture2D(NoiseSize, NoiseSize, TextureFormat.RGBA32, false, true)
        {
            filterMode = FilterMode.Bilinear,
            wrapMode = TextureWrapMode.Repeat,
        };
        noise.SetPixels32(px);
        noise.Apply(false, true);
        return noise;
    }

    // 戻り道の絵（書き出した絵）を dst へ写す。絵が無い・読めない・大きさが dst と違うときは false（3D の描画に戻る）
    public static bool TryBlitPicture(string resource, RenderTexture dst)
    {
        // 根拠: review-rt2 N1。Graphics.Blit が RenderTexture.active を dst に残すため、呼び手の値を finally で戻す
        var previous = RenderTexture.active;
        var asset = Resources.Load<TextAsset>(resource);
        if (asset == null) return false;
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false);
        try
        {
            if (!texture.LoadImage(asset.bytes))
            {
                Debug.LogWarning("RoomRough: " + resource + " を絵として読めない。3D の部屋を描く");
                return false;
            }
            if (texture.width != dst.width || texture.height != dst.height)
            {
                Debug.LogWarning("RoomRough: " + resource + " は " + texture.width + "×" + texture.height + "（" + dst.width + "×" + dst.height + " ではない）。3D の部屋を描く");
                return false;
            }
            Graphics.Blit(texture, dst);
            return true;
        }
        finally
        {
            RenderTexture.active = previous;
            MeetingRoomBuilder.Kill(texture);
        }
    }

    // GPU の物（材質・ノイズ・LUT）だけを消す。2 回呼んでも安全。複製したメッシュは部品が指しているので消さない（ReleaseCopies）
    public void Dispose()
    {
        MeetingRoomBuilder.Kill(_finish);
        MeetingRoomBuilder.Kill(_noise);
        MeetingRoomBuilder.Kill(_lut);
        _lut = null;
        ReleaseTargets();
        MeetingRoomBuilder.Kill(_plateMaterial);
        _plateMaterial = null;
        _plateCommands?.Release();
        _plateCommands = null;
    }

    // 複製したメッシュを消す。部屋の解放（BoardView.ReleaseRoom3D・MeetingRoomView.Dispose）から必ず呼ぶ。部品の参照は書き換えない（部屋ごと消える）
    public void ReleaseCopies()
    {
        foreach (var copy in _copies) MeetingRoomBuilder.Kill(copy.Copy);
        _copies.Clear();
    }
}

// 部屋ごとの値: 部品名の表（merge_group・IMAGE_PARTS・STROKES）・板の見分け・戻り道の絵の名前。
// 取締役会と経営会議は同じ部品名の表を使う（経営会議の部品名の集合は取締役会と同じ・parts.tsv の差 0 件）。
public sealed class RoomRoughStyle
{
    // make-room-rough.py の merge_group（同じ面を区切っただけの境には線を引かない）
    public Func<string, string> MergeGroup;
    // make-room-rough.py の IMAGE_PARTS（絵のまま残す部品）
    public HashSet<string> ImageParts;
    // 名前で決める絵のまま残す部品（ImageParts に並べきれない、州ごとの地表など）。null は無し
    public Func<string, bool> KeepImage;
    // make-room-rough.py の STROKES（名前の前方一致 → 角度°・間隔 px・濃さ）。最初に当たった前方一致だけ使う
    public (string Prefix, int Angle, int Gap, float Op)[] Strokes;
    // 人の板（表・裏）と名札の絵は部品に数えず、最後に元のまま重ねる（RoomPartsExport.IsPlate と同じ）
    public Func<Renderer, bool> IsPlate;
    // 戻り道の絵（Resources の名前・RoomPartsExport が書いた 1920×1080 の絵）。取締役会は戻り道を持たない（社名と印を焼いた絵になるため・26d29aef）ので null
    public string PicturePath;

    public static readonly RoomRoughStyle Board = WithInk(Common(null));
    public static readonly RoomRoughStyle Meeting = WithInk(Common("Room3D/meeting-room-rough.jpg"));

    // 画面いっぱいの部屋も社内・地図・サービスエリアと同じマーカーの線にする
    static RoomRoughStyle WithInk(RoomRoughStyle style)
    {
        style.InkScreen = SmallScreenInk;
        return style;
    }

    static RoomRoughStyle Common(string picturePath)
    {
        return new RoomRoughStyle
        {
            MergeGroup = MergeGroupOf,
            ImageParts = new HashSet<string> { "screen-map", "panel", "frame-paper", "frame-hill", "frame-seal" },
            Strokes = new (string Prefix, int Angle, int Gap, float Op)[]
            {
                ("floor", 8, 15, 0.16f), ("desk-body", 90, 20, 0.15f), ("desk-top", 0, 22, 0.10f), ("wainscot", 90, 17, 0.13f),
                ("wall", 90, 26, 0.09f), ("chair-back", 82, 11, 0.12f), ("ceiling", 0, 26, 0.07f),
            },
            IsPlate = renderer => renderer.name.StartsWith("person-", StringComparison.Ordinal) || renderer.name == "name-card",
            PicturePath = picturePath,
        };
    }

    static string MergeGroupOf(string name)
    {
        if (name.StartsWith("floor-", StringComparison.Ordinal)) return "floor";
        if (name.StartsWith("wall-right", StringComparison.Ordinal)) return "wall-right";
        return name;
    }

    // 仕上げを弱める度合い（0 は make-room-rough.py の絵のまま・1 は線のゆがみと二重線を消し、斜線と筆跡を薄くする）。
    // 画面の小さい社内・地図・サービスエリアは強いとゆがんで読みにくい（人の指示 20261203）。1 回だけ描く道（Render）だけが読む
    public float Soft;

    // 輪郭をマーカーの線で描くときの線の幅（出力の px・0 は鉛筆の線）。太さはほぼ揃え、角で少し太らせ、縁だけ細かく荒らす（Claude の絵の線・20261203-220bae91）。
    public float Ink;

    // 画面いっぱいの部屋（本社・始まりの演出・取締役会・経営会議・タイトル）の輪郭の線の幅（960 幅の画面の px）。出力の幅で掛け直す（InkOf）。0 は鉛筆の線
    public float InkScreen;

    // 今回の線の色の薄さ（0 は墨色・1 は薄い灰茶。透明度は変えない）。0.6 は 3 段の撮影から選んだ値（20261203-220bae91）。撮影の口 inklight=<0〜1> で試す
    // 起動の値は起動の後に変わらないので、毎コマ読み直さず初めの 1 回だけ読む
    public static float InkLight => _inkLight ??= float.TryParse(LaunchOptions.Value("inklight"), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? Mathf.Clamp01(v) : DefaultInkLight;

    static float? _inkLight;

    const float DefaultInkLight = 0.6f;

    // 撮影の口 pencilline は前の鉛筆の線で描く（線の前後の比べ）
    public float InkOf(int outputWidth) => (_pencilLine ??= LaunchOptions.Has("pencilline")) ? 0f : Ink > 0 ? Ink : InkScreen * outputWidth / ScreenWidth;

    static bool? _pencilLine;

    const float ScreenWidth = 960f;

    // 部品ごとの輪郭の線の太さの倍率（名前に含む語・前から最初に当たった物。無ければ 1）。小物を細くし、大きな面の縁を太く残す
    // （社内が見づらかった）。0 はその部品の輪郭を鉛筆の線で描く。値は LUT の 3 段目の B に入れて仕上げ（fragPrep）が境の画素ごとに小さい方を使う
    // null は DefaultInkWeights（型は静的な初期化の途中で作られるので、既定の表は読むときに当てる）
    public (string Part, float Weight)[] InkWeights;

    public float InkWeightOf(string name)
    {
        foreach (var (part, weight) in InkWeights ?? DefaultInkWeights)
            if (name.Contains(part)) return weight;
        return 1f;
    }

    // 全国地図・サービスエリアの細かい部品（家・木・ビル・モール・鉄塔・山・雪・窓）は画面 1.5px 基準、地形・海岸・州の縁は SmallScreenInk
    static readonly (string Part, float Weight)[] SmallPartsInk =
    {
        ("house", SmallPartInk / SmallScreenInk), ("tree", SmallPartInk / SmallScreenInk), ("building", SmallPartInk / SmallScreenInk),
        ("mall", SmallPartInk / SmallScreenInk), ("tower", SmallPartInk / SmallScreenInk), ("roof", SmallPartInk / SmallScreenInk),
        ("mountain", SmallPartInk / SmallScreenInk), ("snow", SmallPartInk / SmallScreenInk), ("glass", SmallPartInk / SmallScreenInk),
    };

    // サービスエリアは家を画面 0.8px・ビルを 1.2px（家が 1 軒ずつ濃く縁取られ、粒の模様に見えた・Sol の検収 20261204）
    static readonly (string Part, float Weight)[] AreaPartsInk =
    {
        ("house", 0.8f / SmallScreenInk), ("roof", 0.8f / SmallScreenInk), ("building", 1.2f / SmallScreenInk), ("tree", SmallPartInk / SmallScreenInk),
        ("mall", SmallPartInk / SmallScreenInk), ("tower", SmallPartInk / SmallScreenInk), ("mountain", SmallPartInk / SmallScreenInk),
        ("snow", SmallPartInk / SmallScreenInk), ("glass", SmallPartInk / SmallScreenInk),
    };

    const float OfficeInk = 1f;
    const float SmallPartInk = 1.5f;

    static readonly (string Part, float Weight)[] DefaultInkWeights =
    {
        ("book", 0.35f), ("cup", 0.35f), ("mug", 0.35f), ("pen", 0.35f), ("phone", 0.35f), ("lamp", 0.35f), ("clock", 0.35f),
        ("knob", 0.35f), ("tag", 0.35f), ("tray", 0.35f), ("name", 0.35f), ("orchid", 0.35f), ("plant", 0.35f), ("leaf", 0.35f),
        ("pot", 0.35f), ("monitor", 0.35f), ("equipment", 0.35f), ("mast", 0.35f), ("rack", 0.35f), ("shelf", 0.35f),
        ("mullion", 0.35f), ("blind", 0.35f), ("slat", 0.35f), ("chair", 0.35f), ("cert", 0.35f), ("gold", 0.35f),
        ("shield", 0.35f), ("pic-", 0.35f), ("frame", 0.35f), ("papers", 0.35f), ("folder", 0.35f), ("button", 0.35f),
        ("rail", 0.35f), ("trim", 0.35f), ("house", 0.35f), ("tree", 0.35f), ("tower", 0.35f), ("roof", 0.35f),
        ("snow", 0.35f), ("glass", 0.35f), ("mall", 0.35f), ("building", 0.35f), ("person", 0.35f),
        ("desk", 0.6f), ("table", 0.6f), ("counter", 0.6f), ("bench", 0.6f), ("sofa", 0.6f), ("door", 0.6f), ("cred", 0.6f),
        ("drawers", 0.6f), ("front-panel", 0.6f), ("top", 0.6f), ("leg", 0.6f), ("mountain", 0.6f), ("board", 0.6f),
        ("window", 0.6f), ("stair", 0.6f), ("rug", 0.6f), ("screen", 0.6f), ("panel", 0.6f),
    };

    // 毎コマ描く部屋（RoomRough.RenderFrame・板を 1 回だけ描く）。取締役会・経営会議は偽（1 回だけ・桃色と緑の 2 回）
    public bool PerFrame;

    // 本社。値の正本は make-room-rough.py の HQ_IMAGE_PARTS・HQ_STROKES・HQ_MERGE（コミット 59640d5d）
    public static readonly RoomRoughStyle Hq = MakeHq();

    // 始まりの演出のエレベーターと廊下（IntroHallBuilder・20261202-16cf1f0a）。本社の型に、かごの木目の壁と鏡を絵のまま残す部品を足す（線を重ねると木目が焦げたトゲに見えた）
    public static readonly RoomRoughStyle Intro = MakeIntro();

    static RoomRoughStyle MakeIntro()
    {
        var style = MakeHq();
        style.ImageParts.UnionWith(new[] { "wall-car-left", "wall-car-right", "mirror-hidden-wall-car-back", "mirror-hidden-panel-back", "mirror-hidden-panel-glass", "chair-mesh", "chair-leg", "chair-hub", "chair-spine", "chair-post-cover" });
        return style;
    }

    static RoomRoughStyle MakeHq()
    {
        var style = Common(null);
        style.PerFrame = true;
        style.MergeGroup = HqGroupOf;
        style.ImageParts.UnionWith(new[]
        {
            "scroll", "nameplate-face", "tray-tag", "panel-back", "clock-face", "sky", "street", "far", "low",
            "pic-sky", "pic-hill", "pic-sun", "frame-art", "cert-paper", "cert-line", "cert-title", "cert-seal",
            "orchid-petal", "orchid-bud", "orchid-heart",
        });
        var strokes = new List<(string Prefix, int Angle, int Gap, float Op)>(style.Strokes)
        {
            ("top", 0, 22, 0.10f), ("front-panel", 90, 20, 0.15f), ("drawers", 90, 20, 0.15f), ("leg", 90, 20, 0.15f),
            ("back", 90, 17, 0.13f), ("door", 90, 14, 0.12f), ("cred", 0, 20, 0.11f), ("slat", 90, 17, 0.13f),
            ("sofa-back", 82, 11, 0.12f), ("lounge-rug", 0, 9, 0.12f), ("rug", 0, 9, 0.12f),
        };
        style.Strokes = strokes.ToArray();
        return WithInk(style);
    }

    // 社内・全国地図・サービスエリアの仕上げの弱さ（Soft）
    const float SmallScreenSoft = 0.8f;

    // 社内・全国地図・サービスエリアのマーカーの線の幅（画面の px）。出力は画面の Scale 倍で描くので掛けて渡す
    const float SmallScreenInk = 2.4f;

    // 社内の風景の建物（OfficeBuildingBuilder・1 回だけ描く）。窓のガラス・ラックの灯り・扉のガラスは絵のまま残す。階ごとの床・窓は 1 つの組にまとめる
    public static readonly RoomRoughStyle Office = MakeOffice();

    static RoomRoughStyle MakeOffice()
    {
        var style = Common(null);
        style.ImageParts = new HashSet<string> { "sky", "rack-lamp", "door" };
        style.MergeGroup = name =>
        {
            if (name.StartsWith("sky-", StringComparison.Ordinal)) return "sky";
            if (name.StartsWith("slab-", StringComparison.Ordinal)) return "slab";
            // 床は階ごとに部署の色が違うので組を分ける（1 つにまとめると最初の階の色で塗られる）
            if (name.StartsWith("floor-", StringComparison.Ordinal)) return name;
            return MergeGroupOf(name);
        };
        // 線の濃さは本社の表の半分（断面は部品が小さく、同じ濃さだと黒い斜線が面を覆った・Sol の検収 20261203）
        style.Strokes = new (string Prefix, int Angle, int Gap, float Op)[]
        {
            ("floor", 8, 15, 0.08f), ("desk-body", 90, 20, 0.07f), ("desk-top", 0, 22, 0.05f), ("wall", 90, 26, 0.05f),
            ("chair-back", 82, 11, 0.06f), ("slab", 0, 18, 0.05f), ("core", 90, 22, 0.06f), ("pillar", 90, 20, 0.06f),
            ("counter", 90, 17, 0.06f), ("shelf", 90, 17, 0.06f), ("rack", 90, 9, 0.06f), ("ground", 8, 15, 0.06f),
        };
        style.Soft = SmallScreenSoft;
        // 社内は部品を問わず画面 1px 基準の今回の線
        style.Ink = OfficeInk * OfficeBuildingView.Scale;
        style.InkWeights = Array.Empty<(string Part, float Weight)>();
        return style;
    }

    // サービスエリアの地形（AreaTerrainBuilder・1 回だけ描く）。地表の絵（電波の色分け・道・川・線路）と海は絵のまま残す。人の板は無い
    public static readonly RoomRoughStyle Area = MakeArea();

    static RoomRoughStyle MakeArea()
    {
        var style = Common(null);
        style.ImageParts = new HashSet<string> { "terrain", "sea", "glass" };
        style.Strokes = new (string Prefix, int Angle, int Gap, float Op)[]
        {
            ("building", 90, 8, 0.05f), ("house", 90, 8, 0.04f), ("mall", 90, 10, 0.05f),
        };
        style.IsPlate = renderer => false;
        // ビルと家の模型は質感の色のまま（名前ごとに塗りを 1 色にまとめると全棟が灰色の単色になった・人の答え 20261205-adc553c1）。輪郭の線は今のまま
        style.KeepImage = name => name.StartsWith("stack-", StringComparison.Ordinal);
        style.Soft = SmallScreenSoft;
        style.Ink = SmallScreenInk * AreaTerrainView.Scale;
        style.InkWeights = AreaPartsInk;
        return style;
    }

    // タイトルの外の場面（TitleSceneBuilder・1 回だけ描く）。空の帯と窓の灯りは絵のまま残す。人の板は無い
    public static readonly RoomRoughStyle Outdoor = MakeOutdoor();

    static RoomRoughStyle MakeOutdoor()
    {
        var style = Common(null);
        style.ImageParts = new HashSet<string> { "sky", "glow", "sign" };
        style.IsPlate = renderer => false;
        return WithInk(style);
    }

    // 上場の式典（IpoCeremonyView・毎コマ）。字・印・掲示・窓は絵のまま残し、人の板と花束は板として最後に重ねる。値は本社の表と同じ流儀の案
    public static readonly RoomRoughStyle Ceremony = MakeCeremony();

    static RoomRoughStyle MakeCeremony()
    {
        var style = Common(null);
        style.PerFrame = true;
        style.ImageParts = new HashSet<string> { "ticker-outer", "ticker-inner", "screen-face", "backdrop", "podium-face", "window", "glass", "booth-screen", "booth-ring" };
        style.Strokes = new (string Prefix, int Angle, int Gap, float Op)[]
        {
            ("floor", 8, 15, 0.16f), ("wall", 90, 26, 0.09f), ("ceiling", 0, 26, 0.07f), ("carpet", 0, 9, 0.12f), ("podium", 90, 20, 0.13f),
            ("screen-frame", 90, 20, 0.12f), ("ring-base", 0, 22, 0.10f), ("desk-body", 90, 20, 0.13f), ("booth-counter", 90, 20, 0.13f), ("column", 90, 26, 0.07f),
        };
        style.IsPlate = renderer => renderer.name.StartsWith(IpoCeremonyBuilder.PersonPrefix, StringComparison.Ordinal)
            || renderer.name.StartsWith(IpoCeremonyBuilder.BouquetPrefix, StringComparison.Ordinal);
        return WithInk(style);
    }

    // HQ_MERGE は名前全体の一致（re.fullmatch）。group が None の行は 1 つ目の括弧の中身
    static readonly (System.Text.RegularExpressions.Regex Pattern, string Group)[] HqMerge =
    {
        (new System.Text.RegularExpressions.Regex("^wainscot-back-[lmr]$"), "wainscot-back"),
        (new System.Text.RegularExpressions.Regex("^wainscot-cap-[lr]$"), "wainscot-cap"),
        (new System.Text.RegularExpressions.Regex("^(gold|cert|rug-edge)-[lnrs]$"), null),
        (new System.Text.RegularExpressions.Regex("^frame-(l|r|top)$"), "frame"),
        (new System.Text.RegularExpressions.Regex("^mold-[blr]$"), "mold"),
        (new System.Text.RegularExpressions.Regex("^back-(above|below|left|right)$"), "back"),
    };

    static string HqGroupOf(string name)
    {
        foreach (var (pattern, group) in HqMerge)
        {
            var match = pattern.Match(name);
            if (match.Success) return group ?? match.Groups[1].Value;
        }
        return MergeGroupOf(name);
    }
}

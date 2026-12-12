using System;
using System.Collections.Generic;
using UnityEngine;

// 根拠: 撮影用の旧コードの RenderAnimYaw（HQ_SLIDE=1 の経路）と WalkPerson の slide 経路を、実行中に時刻から演算する。
// 連番 StreamingAssets/hq3d（960x540 JPG）は scratch/dec097/immersion/hq3d/page/yaw/d2c2 と同じ（サンプル画素で差 0.00）。元の 1920x1080 PNG は anim-yaw/d2c2。
// SlideFrames と YawMaxDegrees は連番から決まらないため呼び出し側が渡す（比較用の旧コードの Run が PNG に合わせて探す）。
public readonly struct HqMotion
{
    public readonly float SlideFrames;
    public readonly float YawMaxDegrees;

    public HqMotion(float slideFrames, float yawMaxDegrees)
    {
        SlideFrames = slideFrames;
        YawMaxDegrees = yawMaxDegrees;
    }
}

public readonly struct HqCameraPose
{
    public readonly Vector3 Position;
    public readonly Quaternion Rotation;
    public readonly float Fov;

    public HqCameraPose(Vector3 position, Quaternion rotation, float fov)
    {
        Position = position;
        Rotation = rotation;
        Fov = fov;
    }
}

public sealed class HqRoomView : IDisposable
{
    // 根拠: 枚数 54 = 26 + 24 + 4。26 は anim-yaw/d2c2 で 27 コマ目から全体が動き出す差分の測定と一致、4 は folder 名 d2（遅れ / 2）から
    const int CameraStartFrame = 26;
    const int MotionFrames = 24;
    const int YawDelayFrames = 4;
    public const int FrameCount = CameraStartFrame + MotionFrames + YawDelayFrames;

    // 根拠: 公開先 unityroom が 960x540 前提（ユーザー指示 20261101-7ade7073・docs/ui/README.md「全画面共通の要件」）。測定用に、HqProposalView.TryEnableRoom3D が部屋を作る前に URL の語（rt3dw1920・rt3dw960・rt3dw640）から入れる
    public static int TargetWidth = 960;
    // 段の最大は RoomMsaa（3 部屋共通）
    public static int MaxAntiAliasing { get => RoomMsaa.MaxAntiAliasing; set => RoomMsaa.MaxAntiAliasing = value; }

    // 測定用（URL の語 rt3dnosh・rt3dlampsh0・rt3dcasc1・rt3dbatch）。HqProposalView.TryEnableRoom3D が部屋を作る前に入れる
    public static bool ShadowsOff;
    public static bool LampShadowOff;
    public static bool OneShadowCascade;
    public static bool StaticBatch;
    static bool _cascReadbackLogged;

    // 戻り順の確かめ（Editor の RoomRoughParity）だけが立てる。立っていると置き場を作れない扱い（連番 JPG へ戻る）
    public static bool FailForCheck;

    readonly HqRoom _room;
    RenderTexture _target;
    // 実行中のラフ画の処理（rough を立てて組めたときだけ）。描けなかったら外し、以後はふつうの 3D
    RoomRough _rough;
    // ラフ画の道で組んだ部屋: 画面に出す _target は解決済み（MSAA・深度なし）、光ありの絵は _msaa に描いて解決する
    readonly bool _resolved;
    RenderTexture _msaa;
    bool _roughPoseValid;
    HqCameraPose _roughPose;
    bool _disposed;
    int _frame = -1;
    Color32[] _fadeBuffer;
    float _fadeApplied = -1f;

    // 根拠: 比較用の旧コードの Run の探索結果（sweep.tsv の best: slide_frames 38.000・yaw_max_deg 6.500）
    public static readonly HqMotion Default = new HqMotion(38f, 6.5f);

    public HqRoomView(HqRoom room) : this(room, Default)
    {
    }

    // rough: 実行中のラフ画の処理をかける（本社の画面だけが立てる。Editor の道具はふつうの 3D と PNG を比べるので立てない）。
    // 戻り順はラフ画 → ふつうの 3D（この中で落とす）→ 連番 JPG（HqProposalView）。rtrough0 では TryCreate が null を返し、今のふつうの 3D の道のまま
    public HqRoomView(HqRoom room, HqMotion motion, bool rough = false)
    {
        _room = room;
        Motion = motion;
        if (ShadowsOff)
            foreach (var light in room.Root.GetComponentsInChildren<Light>(true)) light.shadows = LightShadows.None;
        if (LampShadowOff) room.LampLight.shadows = LightShadows.None;
        // 部品の番号は頂点色で、結合の前に入れる（RoomRough.Tag）
        if (rough) _rough = RoomRough.TryCreate(room.Root, room.Camera, RoomRoughStyle.Hq, room.Share?.Owned);
        _resolved = _rough != null;
        if (StaticBatch) CombineStatic(room);
        // 置き場を作れないときは Target が null のまま（HqProposalView.EnsureRoom3D が EnsureTargets を見て連番 JPG に戻す）
        if (!EnsureTargets())
        {
            if (_rough != null) DropRough(L.T("置き場を作れない"));
        }
        else if (_rough != null && !BuildLut()) DropRough(L.T("表（LUT）を作れない"));
    }

    public HqMotion Motion { get; set; }

    public Texture Output => _target;

    // 画面に出す絵。ReleaseTargets の後は null（EnsureTargets で作り直す）
    public RenderTexture Target => _target;

    public RoomRough Rough => _rough;

    public HqRoom Room => _room;

    // 最後に描いた道（runtime・plain）。確かめと記録に使う
    public string RenderPath { get; private set; } = "none";

    // 最後に失敗した理由（TrySetFrame が false のとき。成功の呼びで消す）
    public string FailReason { get; private set; }

    // 光ありの絵を作れなかった（ShootLit の中で立つ。立った描画は使わない）
    bool _litFailed;
    // ラフ画を落とした後の plain の絵は 1 回だけ読んで検査する（毎コマは読まない）。真っ黒・全部透明なら理由を残し、以後は描かない
    bool _plainChecked;
    string _plainBrokenReason;

    // 置き場（画面に出す絵・MSAA・ラフ画の RT）を作る。作れないときは false（投げない）
    public bool EnsureTargets()
    {
        if (FailForCheck) return false;
        if (_target != null && _target.IsCreated() && (!_resolved || (_msaa != null && _msaa.IsCreated()))) return true;
        ReleaseTargets();
        var msaa = CreateMsaaTarget();
        if (msaa == null) return false;
        if (!_resolved)
        {
            _target = msaa;
            _room.Camera.targetTexture = _target;
            return true;
        }
        _msaa = msaa;
        _target = new RenderTexture(TargetWidth, TargetWidth * 9 / 16, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        if (_target.Create()) return true;
        ReleaseTargets();
        return false;
    }

    // 画面を離れたら置き場を全部放す（本部長の返事 honbucho-ok-hq2.md の直し 1: 取締役会・経営会議の RT と同時に残さない）。部屋と表は残す
    public void ReleaseTargets()
    {
        _rough?.ReleaseTargets();
        // タイトルへ戻ると場面ごと部屋のカメラが消える。消えたカメラに触ると例外になり、EnsureRoom3D が以後ずっと連番 JPG に落ちた（モンキーテスト B-063・20261211-da0e5d6d）
        if (_room.Camera != null) _room.Camera.targetTexture = null;
        Kill(ref _target);
        Kill(ref _msaa);
        _frame = -1;
        _roughPoseValid = false;
    }

    static void Kill(ref RenderTexture rt)
    {
        if (rt == null) return;
        if (RenderTexture.active == rt) RenderTexture.active = null;
        rt.Release();
        MeetingRoomBuilder.Kill(rt);
        rt = null;
    }

    // 表（LUT）はコマ 0 とコマ 53 の姿勢の 2 枚から作る（0 だけだと 53 にしか映らない部品が黒くなる・設計 §2-4）
    bool BuildLut()
    {
        var cam = _room.Camera;
        foreach (var index in new[] { 0, FrameCount - 1 })
        {
            var pose = CameraPoseAt(index, Motion);
            cam.transform.position = pose.Position;
            cam.transform.rotation = pose.Rotation;
            cam.fieldOfView = pose.Fov;
            var ok = false;
            _litFailed = false;
            WithEnvironment(() => ok = _rough.AddLutSample(_target.width, _target.height, ShootLit));
            if (!ok || _litFailed) return false;
        }
        return _rough.FreezeLut();
    }

    void DropRough(string reason)
    {
        Debug.LogWarning("[rt3d] 本社のラフ画の処理を外す。ふつうの 3D で描く: " + reason + (_rough.FailReason != null ? " ／ ラフ画の理由: " + _rough.FailReason : string.Empty));
        // 複製したメッシュは部品が指しているので、部屋の解放（Dispose）まで持つ
        _rough.Dispose();
        _roughRetired = _rough;
        _rough = null;
    }

    RoomRough _roughRetired;

    // 人の板を隠した光ありの絵（板は RoomRough が ID の深度で 1 回だけ重ねる）。板は影を落とさない（HqRoomBuilder の Person）
    void ShootLit(RenderTexture dst)
    {
        var person = _room.Person.gameObject;
        var shown = person.activeSelf;
        person.SetActive(false);
        try
        {
            if (!ShootMsaa(dst)) _litFailed = true;
        }
        finally
        {
            person.SetActive(shown);
        }
    }

    bool ShootMsaa(RenderTexture dst)
    {
        // 今の段と違う RT は作り直す（光ありの総和が 0 の段を下げたとき・記憶した段に合わせるとき）
        if (_msaa == null || _msaa.antiAliasing != RoomMsaa.Current)
        {
            Kill(ref _msaa);
            _msaa = RoomMsaa.CreateCurrent(TargetWidth, TargetWidth * 9 / 16, 24, out _);
            if (_msaa == null)
            {
                FailReason = L.T("RenderTexture を作れない（本社の光ありの絵の段）");
                return false;
            }
        }
        var cam = _room.Camera;
        cam.targetTexture = _msaa;
        cam.Render();
        cam.targetTexture = null;
        Graphics.Blit(_msaa, dst);
        return true;
    }

    // 模様の読み位置のずれ（1920 の画素）。コマ 0 の正面の奥の点が、今の姿勢で画面のどこに動いたかの逆向き（設計 §2-7 の第一案）。
    // 本社のカメラは位置がほぼ動かず向きだけが変わるので、画面の中央の動きで模様を部屋に貼り付ける
    Vector2 NoiseOffset()
    {
        var first = CameraPoseAt(0, Motion);
        // 奥の壁（HqPreset の BackZ 6.2）のあたり
        var point = first.Position + first.Rotation * Vector3.forward * 6f;
        var v = _room.Camera.WorldToViewportPoint(point);
        return new Vector2((0.5f - v.x) * 1920f, (v.y - 0.5f) * 1920f * _target.height / _target.width);
    }

    public bool IsAlive => _room.Root != null;

    public void ExcludeFromScene()
    {
        HqRoomBuilder.ExcludeLayerFromScene(_room.Root.transform);
    }

    // 描いた段（光ありの絵の MSAA の RT・ふつうの 3D の RT）
    public int AntiAliasing => _msaa != null ? _msaa.antiAliasing : _target != null ? _target.antiAliasing : 0;

    // 測定用: 直近の SetFrame の内訳（ミリ秒）。人の絵を作り直さなかったコマの LastPersonMs は 0（ApplyPerson は作り直したコマだけ _fadeApplied を変える）
    public double LastPersonMs { get; private set; }

    public double LastCameraMs { get; private set; }

    // 1 コマを描く。失敗は例外でなく false と FailReason で返す。RenderTexture.active は必ず戻す
    public bool TrySetFrame(int index)
    {
        if (index < 0 || index >= FrameCount) throw new ArgumentOutOfRangeException(nameof(index));
        if (!TryDraw(CameraPoseAt(index, Motion), index)) return false;
        _frame = index;
        return true;
    }

    // タイトルの止め絵（20261126-97d21506）: 決まった姿勢で 1 枚描く。人の動きはコマ 0（まだ入ってこない）
    public bool TryDrawPose(HqCameraPose pose) => TryDraw(pose, 0);

    // 部品 name の中心へコマ 0 の位置から向き、部品の高さが画面の縦の fill の割合になる画角の姿勢
    public HqCameraPose PoseToward(string name, float fill)
    {
        Renderer target = null;
        foreach (var r in _room.Root.GetComponentsInChildren<Renderer>(true))
            if (r.name == name) { target = r; break; }
        if (target == null) throw new InvalidOperationException("本社の部屋に部品が無い: " + name);
        var from = CameraPoseAt(0, Motion).Position;
        var bounds = target.bounds;
        var distance = Vector3.Distance(from, bounds.center);
        var fov = 2f * Mathf.Atan(bounds.size.y / 2f / fill / distance) * Mathf.Rad2Deg;
        return new HqCameraPose(from, Quaternion.LookRotation(bounds.center - from), fov);
    }

    bool TryDraw(HqCameraPose pose, int personIndex)
    {
        FailReason = null;
        if (_plainBrokenReason != null)
        {
            FailReason = _plainBrokenReason;
            return false;
        }
        var previousActive = RenderTexture.active;
        try
        {
            var cam = _room.Camera;
            cam.transform.position = pose.Position;
            cam.transform.rotation = pose.Rotation;
            cam.fieldOfView = pose.Fov;
            float fadeBefore = _fadeApplied;
            long personStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            ApplyPerson(personIndex, Motion.SlideFrames);
            LastPersonMs = _fadeApplied != fadeBefore ? (System.Diagnostics.Stopwatch.GetTimestamp() - personStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency : 0.0;
            if (!EnsureTargets())
            {
                FailReason = L.T("RenderTexture を作り直せない（本社の部屋）");
                return false;
            }
            long cameraStarted = System.Diagnostics.Stopwatch.GetTimestamp();
            bool drawn = false;
            WithEnvironment(() => drawn = Draw(pose));
            LastCameraMs = (System.Diagnostics.Stopwatch.GetTimestamp() - cameraStarted) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
            if (!drawn) return false;
            // 光ありの段の失敗を経て plain で描けた場合、前の理由を残さない
            FailReason = null;
            return true;
        }
        finally
        {
            RenderTexture.active = previousActive;
        }
    }

    // 従来の呼び手（HqProposalView.ShowRoom3DFrame）は例外で連番 JPG に戻る。戻りを見る新しい呼び手は TrySetFrame を使う
    public void SetFrame(int index)
    {
        if (!TrySetFrame(index)) throw new InvalidOperationException("本社の部屋のコマ " + index + " を描けない: " + FailReason);
    }

    bool Draw(HqCameraPose pose)
    {
        var path = "plain";
        if (_rough != null)
        {
            // == は近似の比べ（四元数は内積 0.999999 まで等しい）で、コマ 50〜53 の 0.04° の回転を「動いていない」と見て前の絵を使ってしまう。成分ごとに比べる
            var moved = !_roughPoseValid || !pose.Position.Equals(_roughPose.Position) || !pose.Rotation.Equals(_roughPose.Rotation) || pose.Fov != _roughPose.Fov;
            _litFailed = false;
            if (_rough.RenderFrame(_target, ShootLit, moved, NoiseOffset()) && !_litFailed)
            {
                _roughPose = pose;
                _roughPoseValid = true;
                path = "runtime";
            }
            else DropRough(_litFailed ? L.T("光ありの絵の段を作れない") : L.T("RenderFrame が失敗を返した"));
        }
        if (path == "plain")
        {
            if (_resolved)
            {
                if (!ShootMsaa(_target)) return false;
            }
            else _room.Camera.Render();
            if (_roughRetired != null && !_plainChecked && !CheckPlain()) return false;
        }
        if (path != RenderPath) Debug.Log("[rt3d] hq room path=" + path + (path == "runtime" ? " " + _rough.Timing : string.Empty));
        RenderPath = path;
        return true;
    }

    // ラフ画を落としたあとの plain の絵を 1 回だけ読む（失敗のときだけ。毎コマは読まない）。全部黒・全部透明なら理由を残して false
    bool CheckPlain()
    {
        _plainChecked = true;
        var kind = BlankKind(_target);
        if (kind == null) return true;
        _plainBrokenReason = L.F("plain の絵が{0}（前のラフ画の理由: {1}）", kind, (_roughRetired?.FailReason ?? L.T("なし")));
        Debug.LogWarning("[rt3d] 本社の絵を出せない: " + _plainBrokenReason);
        FailReason = _plainBrokenReason;
        return false;
    }

    // 画素を 1 回読む。全部の RGB が 0 なら "全部黒"、全部の A が 0 なら "全部透明"、どちらでも無ければ null
    static string BlankKind(RenderTexture rt)
    {
        var previous = RenderTexture.active;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.ARGB32, false);
        try
        {
            RenderTexture.active = rt;
            tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0, false);
            bool black = true, clear = true;
            foreach (var c in tex.GetPixels32())
            {
                if (c.r != 0 || c.g != 0 || c.b != 0) black = false;
                if (c.a != 0) clear = false;
                if (!black && !clear) return null;
            }
            return black ? L.T("全部黒") : L.T("全部透明");
        }
        finally
        {
            RenderTexture.active = previous;
            MeetingRoomBuilder.Kill(tex);
        }
    }

    // 部屋を描く間だけ本社の光・環境を当てて戻す（rt3dcasc1 の QualitySettings も）
    void WithEnvironment(Action draw)
    {
        var environment = HqRoomBuilder.SaveEnvironment();
        HqRoomBuilder.ApplyEnvironment();
        int savedCascades = 0;
        float savedDistance = 0f;
        try
        {
            // QualitySettings は全体に効くため、描画の後で必ず戻す（rt3dcasc1）
            if (OneShadowCascade)
            {
                savedCascades = QualitySettings.shadowCascades;
                savedDistance = QualitySettings.shadowDistance;
                QualitySettings.shadowCascades = 1;
                QualitySettings.shadowDistance = 12f;
            }
            // 測定用（rt3dcasc1）: 描画の直前に値が効いているかを読み戻す（1 回だけ）
            if (OneShadowCascade && !_cascReadbackLogged)
            {
                _cascReadbackLogged = true;
                Debug.Log("[rt3d] casc1 readback cascades=" + QualitySettings.shadowCascades + " dist=" + QualitySettings.shadowDistance);
            }
            draw();
        }
        finally
        {
            HqRoomBuilder.RestoreEnvironment(environment);
            if (OneShadowCascade)
            {
                QualitySettings.shadowCascades = savedCascades;
                QualitySettings.shadowDistance = savedDistance;
            }
        }
    }

    // 根拠: 撮影用の旧コードの RenderAnimYaw の loop（tv・th・ev・eh・Euler・Lerp の式をそのまま写した）
    public static HqCameraPose CameraPoseAt(int index, HqMotion motion)
    {
        var p1 = HqPreset.P1;
        var p2 = HqPreset.P2;
        int jj = index - CameraStartFrame;
        float tv = Mathf.Clamp01(jj / (float)(MotionFrames - 1));
        float th = Mathf.Clamp01((jj - YawDelayFrames) / (float)(MotionFrames - 1));
        float ev = tv * tv * (3f - 2f * tv), eh = th * th * (3f - 2f * th);
        return new HqCameraPose(
            new Vector3(0, Mathf.Lerp(p1.CamY, p2.CamY, ev), 0),
            Quaternion.Euler(Mathf.Lerp(p1.Pitch, p2.Pitch, ev), motion.YawMaxDegrees * eh, 0),
            Mathf.Lerp(p1.Fov, p2.Fov, ev));
    }

    // 人の板を場面の人の絵に替える（コマ 0 のときだけ呼ぶ。コマ 0 は透明度 0 なので絵は飛ばない）
    public void SetPerson(string key, Texture2D tex)
    {
        HqRoomBuilder.SetPerson(_room, key, tex);
        ResetPerson();
    }

    // 人の板を久世に戻す（コマ 0 のときだけ呼ぶ）。すでに久世なら何もしない
    public void RestoreKuzePerson()
    {
        if (_room.PersonKey == null) return;
        HqRoomBuilder.RestoreKuze(_room);
        ResetPerson();
    }

    // 板の画素の長さが替わるので、透明度を掛けた画素の作業用の配列と、適用済みの透明度を捨てる（次のコマで貼り直す）
    void ResetPerson()
    {
        _fadeBuffer = null;
        _fadeApplied = -1f;
    }

    // 根拠: 撮影用の旧コードの WalkPerson の fade 経路のうち slide の分岐（撮影用の旧コードは fade = slide で同じ経路に入る）
    void ApplyPerson(int index, float slideFrames)
    {
        var person = _room.Person;
        _room.PersonShadow.gameObject.SetActive(false);
        const float scale = 1.3f;
        person.localScale = new Vector3(_room.PersonBaseScale.x * scale, _room.PersonBaseScale.y * scale, 1f);
        float beltY = 0.94f, drop = _room.PersonBottom + _room.PersonHeight / 2 - beltY;
        person.position = new Vector3(0.5f * 2.25f / 2.45f, 0.70f + drop * scale, 2.25f);
        float t = Mathf.Clamp01(index / slideFrames), e = 1f - (1f - t) * (1f - t) * (1f - t);
        person.position = new Vector3(0.5f * 2.25f / 2.45f + 0.8f * (1f - e), person.position.y, 2.25f);
        float a = 1f - Mathf.Pow(1f - Mathf.Clamp01(index / slideFrames), 3f);
        person.gameObject.SetActive(a > 0f);
        // a が同じコマは画素も同じ。毎コマ 3MB 超の配列の割り当てと転送を避ける（WebGL では GC と転送が重い）
        if (a == _fadeApplied) return;
        // 測定用（rt3dfade）: 元の画素は材質に 1 回入っているので、透明度だけを _Alpha で渡す
        if (_room.FadeByShader)
        {
            _room.PersonMaterial.SetFloat("_Alpha", a);
            _fadeApplied = a;
            return;
        }
        var src = _room.PersonPixels;
        if (_fadeBuffer == null) _fadeBuffer = new Color32[src.Length];
        var px = _fadeBuffer;
        for (int k = 0; k < px.Length; k++)
        {
            var c = src[k];
            px[k] = new Color32(c.r, c.g, c.b, (byte)(c.a * a));
        }
        _room.PersonFade.SetPixels32(px);
        _room.PersonFade.Apply();
        _fadeApplied = a;
    }

    // 根拠: 元の Capture と同じ ARGB32・深度 24。段は RoomMsaa（今の段から、作れなければ下げる）。どれも作れなければ null
    static RenderTexture CreateMsaaTarget()
    {
        return RoomMsaa.CreateCurrent(TargetWidth, TargetWidth * 9 / 16, 24, out _);
    }

    // 根拠: 発注書の名指し（タスク 20261101-c385d388）。測定の対象から外す
    static readonly string[] UnbatchedNames = { "nameplate", "nameplate-face", "scroll", "scroll-frame", "tray-tag" };

    // 測定用（rt3dbatch）。結合後は Transform を動かしても描かれ方が変わらないため、動く人の板・人の影は除く
    static void CombineStatic(HqRoom room)
    {
        var list = new List<GameObject>();
        foreach (var renderer in room.Root.GetComponentsInChildren<MeshRenderer>(true))
        {
            if (renderer.transform == room.Person || renderer.transform == room.PersonShadow) continue;
            if (Array.IndexOf(UnbatchedNames, renderer.gameObject.name) >= 0) continue;
            list.Add(renderer.gameObject);
        }
        StaticBatchingUtility.Combine(list.ToArray(), room.Root);
        int batched = 0;
        foreach (var go in list)
            if (go.GetComponent<MeshRenderer>().isPartOfStaticBatch) batched++;
        Debug.Log("[rt3d] batch combined=" + batched + " of " + list.Count);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        // ponytail: 部屋が作った Texture2D は解放しない。ビューを作り直すたびに残るので、作り直しを増やすなら HqRoom に一覧を持たせて Destroy する（Material は rt3dshare のときだけ下で解放する）
        // 編集モード（Editor の確かめ）では Destroy が使えないので Kill（実行中は Destroy）
        ReleaseTargets();
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _roughRetired?.ReleaseCopies();
        _rough = null;
        _roughRetired = null;
        MeetingRoomBuilder.Kill(_room.Root);
        MeetingRoomBuilder.Kill(_room.PersonFade);
        if (_room.Kuze.Fade != _room.PersonFade) MeetingRoomBuilder.Kill(_room.Kuze.Fade);
        // 測定用（rt3dshare）: 共有で作った材質と、複製したメッシュを解放する
        if (_room.Share != null) foreach (var owned in _room.Share.Owned) MeetingRoomBuilder.Kill(owned);
    }
}

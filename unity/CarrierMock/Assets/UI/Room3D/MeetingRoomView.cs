using System;
using System.Globalization;
using System.Linq;
using UnityEngine;
using UnityEngine.Rendering;

// 経営会議の背景を、実行中に演算する 3D の部屋で 1 回だけ描く（固定カメラ・動きが無いので毎コマは描かない）。
// 出力は RenderTexture（Target）。描画の前後で環境光を入れ替えて戻す（画面全体の環境を変えない）。
// rough を立てたときだけ、実行中のラフ画の処理 → 書き出した絵（既定の席・1920 のときだけ）→ ふつうの 3D の順に描く（取締役会の BoardView と同じ戻り順）。
public sealed class MeetingRoomView : IDisposable
{
    // 根拠: 本社の部屋は HqRoomBuilder.RoomLayer（31）を使うため、別の層にする。HqRoomBuilder の注記どおり 6〜31 は Project の layer 表で空き
    public const int RoomLayer = 30;
    // 根拠: 元の撮影の大きさ（元の撮影道具（コミット 2375084d の親にあった Room3DMeetingShot.cs）の W・H）
    public const int DefaultWidth = 1920;
    // 戻り順の確かめ（Editor の RoomRoughParity）だけが変える・読む
    public static bool RoughPictureOff;

    readonly RenderTexture _target;
    readonly int _width;
    readonly int _height;
    readonly bool _useRough;
    // 書き出した絵は既定の席・既定の名前・札が全部ある組で描いたもの（それ以外は絵を使わない）
    readonly bool _defaultSeats;
    MeetingRoom _room;
    RoomRough _rough;
    // 描き直しに失敗して外したラフ画の処理。複製のメッシュを部屋の解放まで持つ（ReleaseRough で消す）
    RoomRough _roughRetired;
    bool _disposed;

    public MeetingRoomView(Func<string, Texture2D> load, int width = DefaultWidth, bool rough = false)
        : this(load, width, SeatLayout.Default, MeetingRoomBuilder.PersonNames, null, rough)
    {
    }

    // 席の配置（layout）と、席の順の名前（names・左の手前→奥、右の手前→奥、端。null は空席）で描く。
    // labels は席の順の名前（字）。空の名前の席は札を置かない（null は名前のある席すべてに札を置く）。
    // rough は実行中のラフ画の処理と、書き出した絵の戻り道を使うか（呼び出し側が明示したときだけ）
    public MeetingRoomView(Func<string, Texture2D> load, int width, SeatLayout layout, string[] names, string[] labels, bool rough = false)
    {
        _width = width;
        _height = width * 9 / 16;
        _useRough = rough;
        _defaultSeats = layout.Equals(SeatLayout.Default) && names != null && names.SequenceEqual(MeetingRoomBuilder.PersonNames) && (labels == null || labels.All(label => !string.IsNullOrEmpty(label)));
        _target = CreateResolved(_width, _height);
        try
        {
            _room = MeetingRoomBuilder.Build(load, RoomLayer, layout, names, labels: labels);
            // 部品の番号は頂点色で、結合の前に入れる
            if (rough) _rough = RoomRough.TryCreate(_room.Root, _room.Camera, RoomRoughStyle.Meeting, _room.Share?.Owned);
            MeetingRoomBuilder.Combine(_room);
            RenderOnce();
        }
        catch
        {
            ReleaseRough();
            MeetingRoomBuilder.Release(_room);
            ReleaseTarget(_target);
            throw;
        }
        Debug.Log("[rt3d] meeting room built renderers=" + _room.RendererCount
            + " materials before=" + _room.Share.Requests + " after=" + _room.Share.Made
            + " renderMs=" + RenderMs.ToString("F2", CultureInfo.InvariantCulture)
            + " cutout=" + MeetingRoomBuilder.LastCutoutShader);
    }

    public RenderTexture Target => _target;

    // 実行中のラフ画の処理（rough を立てて組めたときだけ。描き直しに失敗して外したあとは null）
    public RoomRough Rough => _rough;

    // 描いた道（runtime・picture・plain）。確かめと記録に使う
    public string RenderPath { get; private set; } = "none";

    // 席ごとの板の投影（960×540・左上原点）。組んだ部屋のカメラと板の位置だけで決まる
    public (string Name, Rect Spot)[] SeatRects()
    {
        ThrowIfDisposed();
        return MeetingRoomBuilder.SeatRects(_room);
    }

    // 席ごとの当たり判定（PersonSpots と同じ定義・960×540・左上原点）。板の不透明な画素のうち天板の線より上の外接矩形
    public (string Name, Rect Spot)[] SeatHitRects()
    {
        ThrowIfDisposed();
        return MeetingRoomBuilder.SeatHitRects(_room);
    }

    // 場面を読み直すと部屋の物（カメラなど）は消えるが、静的に持つ側には残る（言語の切り替え・遊び直し）。消えていたら組み直す
    public bool Alive => !_disposed && _room?.Camera != null;

    // 席ごとの札の投影（960×540・左上原点）。名前の字は呼び手がこの矩形に重ねる
    public (string Name, Rect Spot)[] SeatCardRects()
    {
        ThrowIfDisposed();
        return MeetingRoomBuilder.SeatCardRects(_room);
    }

    // Dispose の後は部屋の Transform が壊れている。黙って空を返さず、呼び手の誤りを例外で知らせる
    void ThrowIfDisposed()
    {
        if (_disposed) throw new ObjectDisposedException(nameof(MeetingRoomView));
    }

    // 描くときに使った MSAA の段（一時の RT の値。Target 自体は解決済みで MSAA 無し）
    public int AntiAliasing { get; private set; }

    public double RenderMs { get; private set; }

    // 描いた絵が失われていたら描き直す（GPU の文脈が失われた後など）。経営会議の絵は 1 回しか描かないので、呼び手（MeetingController.SyncRoom3D）が毎回呼んで確かめる
    public void EnsureRendered()
    {
        if (_disposed || _target.IsCreated()) return;
        if (!_target.Create()) throw new InvalidOperationException("RenderTexture を作り直せない");
        RenderOnce();
    }

    // 部屋の層を、画面側の有効なカメラと既存のライトから外す（部屋の内側のライトは部屋の層だけを照らす）
    public void ExcludeFromScene()
    {
        MeetingRoomBuilder.ExcludeLayerFromScene(_room.Root.transform, RoomLayer);
    }

    // 実行版の絵は Resources/Room3D/<名前>.png.bytes（PNG のバイト列）。地図は mipmap を持たない（元の Crop と同じ）
    // 人の板（meeting-person-<鍵>）は、本社の部屋と同じく席のある人なら組んだ顔から作る（焼き込みの板だと人事・決裁の顔と違う人に見えた・ur87）
    public static Texture2D LoadRuntimeTexture(string name)
    {
        const string personPrefix = "meeting-person-";
        // 種が決まる前（序章）は焼き込みの板（序章の中身は固定・顔を組むと種を読んで決めてしまう・PrologueCheck）
        if (GameRun.MasterSeed != 0 && name.StartsWith(personPrefix, StringComparison.Ordinal))
        {
            var made = FaceArt.PlateOf(name.Substring(personPrefix.Length));
            if (made != null) return made;
        }
        var asset = Resources.Load<TextAsset>("Room3D/" + name + ".png");
        if (asset == null) throw new InvalidOperationException("Resources に無い: Room3D/" + name + ".png");
        var t = new Texture2D(2, 2, TextureFormat.RGBA32, name != MeetingRoomBuilder.MapName);
        t.LoadImage(asset.bytes);
        return t;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        ReleaseRough();
        MeetingRoomBuilder.Release(_room);
        ReleaseTarget(_target);
    }

    // 描く順: 実行中のラフ画の処理（rough のときだけ）→ 書き出した絵（rough・既定の席・1920 のときだけ）→ ふつうの 3D。BoardView と同じ戻り順
    void RenderOnce()
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        string path = null;
        if (_rough != null)
        {
            string reason = null;
            try
            {
                // 失敗は false で返る（WebView では throw が catch に届かずに止まった・発注 WV2）。catch は残りの網
                if (_rough.Render(_target, RenderPlain)) path = "runtime";
                else reason = _rough.FailReason;
            }
            catch (Exception error)
            {
                reason = error.Message;
            }
            if (path == null)
            {
                Debug.LogWarning("[rt3d] 経営会議のラフ画の処理が動かない。書き出した絵に戻す: " + reason);
                _rough.Dispose();
                _roughRetired = _rough;
                _rough = null;
            }
        }
        if (path == null && _useRough && _defaultSeats && _width == DefaultWidth && !RoughPictureOff
            && RoomRough.TryBlitPicture(RoomRoughStyle.Meeting.PicturePath, _target))
            path = "picture";
        if (path == null)
        {
            RenderPlain(_target);
            path = "plain";
        }
        RenderPath = path;
        RenderMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Debug.Log("[rt3d] meeting room path=" + path + " ms=" + RenderMs.ToString("F0", CultureInfo.InvariantCulture)
            + (path == "runtime" ? " " + _rough.Timing : string.Empty));
    }

    // ふつうの 3D（環境を入れて描き、解決して dst へ写す）。ラフ画の処理は、この関数を shoot として呼ぶ
    void RenderPlain(RenderTexture dst)
    {
        // 根拠: 1 回しか描かない絵の MSAA の RT を持ち続けない（1920×1080・MSAA 8 で約 140MB・review-gap-meeting3d.md の R2）。
        // 描くときだけ MSAA の RT を作り、解決した絵を dst（MSAA 無し・約 8MB）へ写して捨てる
        var msaa = CreateTarget(dst.width, dst.height, out int antiAliasing);
        AntiAliasing = antiAliasing;
        var saved = HqRoomBuilder.SaveEnvironment();
        var previousActive = RenderTexture.active;
        try
        {
            ApplyEnvironment();
            _room.Camera.targetTexture = msaa;
            _room.Camera.Render();
            Graphics.Blit(msaa, dst);
        }
        finally
        {
            _room.Camera.targetTexture = null;
            RenderTexture.active = previousActive;
            HqRoomBuilder.RestoreEnvironment(saved);
            ReleaseTarget(msaa);
        }
    }

    // 複製したメッシュは部品が指しているので、部屋の解放まで持つ。GPU の物は Dispose で消す。2 回呼んでも安全
    void ReleaseRough()
    {
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _roughRetired?.ReleaseCopies();
        _rough = null;
        _roughRetired = null;
    }

    // 根拠: 同じ道具の Shoot が設定していた環境（空を切り、三色の環境光）
    static void ApplyEnvironment()
    {
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = MeetingRoomBuilder.Hex("#E8E2D6");
        RenderSettings.ambientEquatorColor = MeetingRoomBuilder.Hex("#C9BFAE");
        RenderSettings.ambientGroundColor = MeetingRoomBuilder.Hex("#6E6458");
    }

    // 根拠: 元の Capture と同じ ARGB32・深度 24。段は RoomMsaa（今の段から、作れなければ下げる）
    static RenderTexture CreateTarget(int width, int height, out int antiAliasing)
    {
        var rt = RoomMsaa.CreateCurrent(width, height, 24, out antiAliasing);
        if (rt == null) throw new InvalidOperationException("RenderTexture を作れない（光ありの絵の段・RoomMsaa）");
        return rt;
    }

    // 解決済みの絵の置き場。深度は要らず、MSAA も無い
    static RenderTexture CreateResolved(int width, int height)
    {
        var rt = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        if (!rt.Create())
        {
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
            throw new InvalidOperationException("RenderTexture を作れない（解決済みの絵の置き場）");
        }
        return rt;
    }

    static void ReleaseTarget(RenderTexture rt)
    {
        if (rt == null) return;
        rt.Release();
        MeetingRoomBuilder.Kill(rt);
    }
}

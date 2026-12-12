using System;
using UnityEngine;

// 上場の式典の会場（IpoCeremonyBuilder）を 960×540 の RenderTexture へ描く。本社と同じ毎コマのラフ画の道（RoomRough.RenderFrame）を使い、
// 物が動くコマ（回るチッカー・揺れる鐘・木槌）だけ光ありの絵から描き直し、止まっているコマは板と仕上げだけ重ねる。
// 表（LUT）は 3 つの撮影の姿勢から作る（1 つだと他の姿勢にしか映らない部品が黒くなる・本社の BuildLut と同じ理由）。
// ラフ画を作れない・描けないときはふつうの 3D に落とし、それも描けなければ Draw が false を返す（呼び手は式典を飛ばして先へ進む）。失敗は投げない
public sealed class IpoCeremonyView : IDisposable
{
    // 根拠: 公開先 unityroom の 960×540（docs/ui/README.md「全画面共通の要件」）
    public const int Width = 960;
    public const int Height = 540;

    readonly IpoHall _hall;
    RoomRough _rough;
    RoomRough _retired;
    RenderTexture _target;
    RenderTexture _msaa;
    bool _litFailed;
    bool _poseValid;
    IpoShot _pose;
    bool _disposed;

    public IpoCeremonyView(IpoHall hall, bool rough = true)
    {
        _hall = hall;
        if (rough) _rough = RoomRough.TryCreate(hall.Root, hall.Camera, RoomRoughStyle.Ceremony, hall.Share.Owned);
        if (!EnsureTargets()) return;
        if (_rough != null && !BuildLut()) Drop(L.T("表（LUT）を作れない"));
    }

    public IpoHall Hall => _hall;
    public RenderTexture Target => _target;
    // 最後に描いた道（runtime・plain・none）
    public string RenderPath { get; private set; } = "none";
    public string FailReason { get; private set; }

    bool EnsureTargets()
    {
        if (_target != null && _target.IsCreated()) return true;
        Kill(ref _target);
        _target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1, name = "ipo-hall" };
        if (_target.Create()) return true;
        Kill(ref _target);
        FailReason = L.T("RenderTexture を作れない（式典の絵）");
        return false;
    }

    bool BuildLut()
    {
        foreach (IpoShot shot in Enum.GetValues(typeof(IpoShot)))
        {
            IpoCeremonyBuilder.Aim(_hall.Camera, shot);
            var ok = false;
            _litFailed = false;
            WithEnvironment(() => ok = _rough.AddLutSample(Width, Height, ShootLit));
            if (!ok || _litFailed) return false;
        }
        _poseValid = false;
        return _rough.FreezeLut();
    }

    // shot の姿勢で 1 コマ描く。moving は前のコマから物が動いたか（動いたら光ありの絵から描き直す）
    public bool Draw(IpoShot shot, bool moving)
    {
        if (_disposed) return false;
        var previousActive = RenderTexture.active;
        try
        {
            if (!EnsureTargets()) return false;
            IpoCeremonyBuilder.Aim(_hall.Camera, shot);
            var path = "plain";
            if (_rough != null)
            {
                var redraw = moving || !_poseValid || _pose != shot;
                _litFailed = false;
                var ok = false;
                WithEnvironment(() => ok = _rough.RenderFrame(_target, ShootLit, redraw, Vector2.zero));
                if (ok && !_litFailed)
                {
                    _pose = shot;
                    _poseValid = true;
                    path = "runtime";
                }
                else Drop(_litFailed ? L.T("光ありの絵の段を作れない") : L.T("RenderFrame が失敗を返した"));
            }
            if (path == "plain")
            {
                var drawn = false;
                WithEnvironment(() => drawn = ShootMsaa(_target));
                if (!drawn) return false;
            }
            if (path != RenderPath) Debug.Log("[ipo] hall path=" + path + (path == "runtime" ? " " + _rough.Timing : string.Empty));
            RenderPath = path;
            return true;
        }
        finally
        {
            RenderTexture.active = previousActive;
        }
    }

    void Drop(string reason)
    {
        Debug.LogWarning("[ipo] 式典のラフ画の処理を外す。ふつうの 3D で描く: " + reason + (_rough?.FailReason != null ? " ／ " + _rough.FailReason : string.Empty));
        _rough?.Dispose();
        _retired = _rough;
        _rough = null;
    }

    // 人の板と花束を隠した光ありの絵（板は RoomRough が ID の深度で重ねる）
    void ShootLit(RenderTexture dst)
    {
        foreach (var plate in _hall.Plates) if (plate != null) plate.enabled = false;
        try
        {
            if (!ShootMsaa(dst)) _litFailed = true;
        }
        finally
        {
            foreach (var plate in _hall.Plates) if (plate != null) plate.enabled = true;
        }
    }

    bool ShootMsaa(RenderTexture dst)
    {
        if (_msaa == null || _msaa.antiAliasing != RoomMsaa.Current)
        {
            Kill(ref _msaa);
            _msaa = RoomMsaa.CreateCurrent(Width, Height, 24, out _);
            if (_msaa == null)
            {
                FailReason = L.T("RenderTexture を作れない（式典の光ありの絵の段）");
                return false;
            }
        }
        var cam = _hall.Camera;
        cam.targetTexture = _msaa;
        cam.Render();
        cam.targetTexture = null;
        Graphics.Blit(_msaa, dst);
        return true;
    }

    static void WithEnvironment(Action draw)
    {
        var saved = HqRoomBuilder.SaveEnvironment();
        HqRoomBuilder.ApplyEnvironment();
        try { draw(); }
        finally { HqRoomBuilder.RestoreEnvironment(saved); }
    }

    static void Kill(ref RenderTexture rt)
    {
        if (rt == null) return;
        if (RenderTexture.active == rt) RenderTexture.active = null;
        rt.Release();
        MeetingRoomBuilder.Kill(rt);
        rt = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _rough?.ReleaseTargets();
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _retired?.ReleaseCopies();
        _rough = null;
        _retired = null;
        Kill(ref _target);
        Kill(ref _msaa);
        IpoCeremonyBuilder.Release(_hall);
    }
}

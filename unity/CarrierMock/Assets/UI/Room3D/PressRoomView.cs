using System;
using UnityEngine;

// 式典と同じ RoomRough の描画経路。引きと寄りの両方を LUT に含め、お辞儀の間だけ描き直す。
public sealed class PressRoomView : IDisposable
{
    public const int Width = IpoCeremonyView.Width, Height = IpoCeremonyView.Height;
    const int DepthBits = 24;
    public PressHall Hall { get; }
    public RenderTexture Target => _target;
    RoomRough _rough;
    RoomRough _retired;
    RenderTexture _target, _msaa;
    PressShot _shot;
    bool _drawn, _litFailed, _disposed;

    public PressRoomView(PressHall hall)
    {
        Hall = hall;
        try
        {
            _target = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32) { name = "press-hall" };
            if (!_target.Create()) throw new InvalidOperationException("会見の描き先を作れない");
            _rough = RoomRough.TryCreate(hall.Root, hall.Camera, RoomRoughStyle.Ceremony, hall.Share.Owned);
            if (_rough != null)
            {
                foreach (PressShot shot in Enum.GetValues(typeof(PressShot)))
                {
                    PressRoomBuilder.Aim(hall.Camera, shot);
                    var ok = false;
                    WithEnvironment(() => ok = _rough.AddLutSample(Width, Height, ShootLit));
                    if (!ok || _litFailed) { DropRough(); break; }
                }
                if (_rough != null && !_rough.FreezeLut()) DropRough();
            }
        }
        catch { Dispose(); throw; }
    }

    public bool Draw(PressShot shot, bool moving = false)
    {
        if (_disposed) return false;
        if (_drawn && _shot == shot && !moving) return true;
        var active = RenderTexture.active;
        try
        {
            PressRoomBuilder.Aim(Hall.Camera, shot);
            var ok = false;
            if (_rough != null)
            {
                _litFailed = false;
                WithEnvironment(() => ok = _rough.RenderFrame(_target, ShootLit, true, Vector2.zero));
                if (!ok || _litFailed) { DropRough(); ok = false; }
            }
            if (!ok) WithEnvironment(() => ok = ShootMsaa(_target));
            _shot = shot;
            _drawn = ok;
            return ok;
        }
        catch (Exception e)
        {
            Debug.LogWarning("[press] 会場を描けない: " + e.Message);
            return false;
        }
        finally { RenderTexture.active = active; }
    }

    void DropRough()
    {
        _rough?.ReleaseTargets();
        _rough?.Dispose();
        _retired = _rough;
        _rough = null;
    }

    void ShootLit(RenderTexture target)
    {
        foreach (var plate in Hall.Plates) plate.enabled = false;
        try { if (!ShootMsaa(target)) _litFailed = true; }
        finally { foreach (var plate in Hall.Plates) plate.enabled = true; }
    }

    bool ShootMsaa(RenderTexture target)
    {
        if (_msaa == null || !_msaa.IsCreated() || _msaa.antiAliasing != RoomMsaa.Current)
        {
            Kill(ref _msaa);
            _msaa = RoomMsaa.CreateCurrent(Width, Height, DepthBits, out _);
            if (_msaa == null) return false;
        }
        Hall.Camera.targetTexture = _msaa;
        try { Hall.Camera.Render(); }
        finally { Hall.Camera.targetTexture = null; }
        Graphics.Blit(_msaa, target);
        return true;
    }

    static void WithEnvironment(Action draw)
    {
        var saved = HqRoomBuilder.SaveEnvironment();
        try { HqRoomBuilder.ApplyEnvironment(); draw(); }
        finally { HqRoomBuilder.RestoreEnvironment(saved); }
    }

    static void Kill(ref RenderTexture target)
    {
        if (target == null) return;
        if (RenderTexture.active == target) RenderTexture.active = null;
        target.Release();
        MeetingRoomBuilder.Kill(target);
        target = null;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _rough?.ReleaseTargets();
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _retired?.ReleaseCopies();
        Kill(ref _target);
        Kill(ref _msaa);
        PressRoomBuilder.Release(Hall);
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 組んだ場を 1 回だけ描いて絵（Target）にする（固定のカメラ・動かない場。社内の建物・全国地図・サービスエリアで共用・裁定 20261203-b66d55ac）。
// 描く順は ラフ画の処理 → ふつうの 3D（MeetingRoomView と同じ戻り順。書き出した絵の戻り道は持たない・焼き込みをしない）。
// 描く前後で環境光を入れ替えて戻し、描いた後は場を止める（同じ層の別の場に写り込まない）。場そのものの解放は持ち主がする
public sealed class RoughSnapshot : IDisposable
{
    // 環境光（上・横・下）の色の名前（色の表の #RRGGBB）
    public readonly struct Ambient
    {
        public readonly string Sky, Equator, Ground;
        public Ambient(string sky, string equator, string ground) { Sky = sky; Equator = equator; Ground = ground; }
    }

    readonly RenderTexture _target;
    readonly GameObject _root;
    readonly Camera _camera;
    readonly Ambient _ambient;
    readonly string _label;
    RoomRough _rough;
    RoomRough _roughRetired;
    bool _disposed;

    // plates は人の板（結合しない）。owned は場の材質の持ち物（RoomRough が複製のメッシュを足す）
    public RoughSnapshot(string label, GameObject root, Camera camera, ICollection<Renderer> plates, RoomRoughStyle style, List<UnityEngine.Object> owned, int width, int height, Ambient ambient)
    {
        _label = label;
        _root = root;
        _camera = camera;
        _ambient = ambient;
        _target = new RenderTexture(width, height, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1, name = label };
        if (!_target.Create())
        {
            MeetingRoomBuilder.Kill(_target);
            throw new InvalidOperationException("RenderTexture を作れない（" + label + "）");
        }
        try
        {
            MeetingRoomBuilder.ExcludeLayerFromScene(root.transform, root.layer);
            // 部品の番号は頂点色で、結合の前に入れる
            _rough = RoomRough.TryCreate(root, camera, style, owned);
            var list = new List<GameObject>();
            foreach (var renderer in root.GetComponentsInChildren<MeshRenderer>(true))
                if (plates == null || !plates.Contains(renderer)) list.Add(renderer.gameObject);
            StaticBatchingUtility.Combine(list.ToArray(), root);
            RenderOnce(plates?.Count ?? 0);
            root.SetActive(false);
        }
        catch
        {
            Dispose();
            throw;
        }
    }

    public RenderTexture Target => _target;
    public string RenderPath { get; private set; } = "none";
    public double RenderMs { get; private set; }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _roughRetired?.ReleaseCopies();
        _rough = null;
        _roughRetired = null;
        if (_target != null)
        {
            _target.Release();
            MeetingRoomBuilder.Kill(_target);
        }
    }

    void RenderOnce(int plates)
    {
        long started = System.Diagnostics.Stopwatch.GetTimestamp();
        string path = null;
        if (_rough != null)
        {
            string reason = null;
            try
            {
                if (_rough.Render(_target, RenderPlain)) path = "runtime";
                else reason = _rough.FailReason;
            }
            catch (Exception error)
            {
                reason = error.Message;
            }
            if (path == null)
            {
                Debug.LogWarning("[rt3d] " + _label + " のラフ画の処理が動かない。ふつうの 3D で描く: " + reason);
                _rough.Dispose();
                _roughRetired = _rough;
                _rough = null;
            }
        }
        if (path == null)
        {
            RenderPlain(_target);
            path = "plain";
        }
        RenderPath = path;
        RenderMs = (System.Diagnostics.Stopwatch.GetTimestamp() - started) * 1000.0 / System.Diagnostics.Stopwatch.Frequency;
        Debug.Log("[rt3d] " + _label + " path=" + path + " ms=" + Mathf.RoundToInt((float)RenderMs)
            + " plates=" + plates + (path == "runtime" ? " " + _rough.Timing : string.Empty));
    }

    // ふつうの 3D（環境を入れて MSAA で描き、解決して dst へ写す）。ラフ画の処理は、この関数を shoot として呼ぶ
    void RenderPlain(RenderTexture dst)
    {
        var msaa = RoomMsaa.CreateCurrent(dst.width, dst.height, 24, out _);
        if (msaa == null) throw new InvalidOperationException("RenderTexture を作れない（" + _label + " の光ありの絵）");
        var saved = HqRoomBuilder.SaveEnvironment();
        var previousActive = RenderTexture.active;
        try
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = MeetingRoomBuilder.Hex(_ambient.Sky);
            RenderSettings.ambientEquatorColor = MeetingRoomBuilder.Hex(_ambient.Equator);
            RenderSettings.ambientGroundColor = MeetingRoomBuilder.Hex(_ambient.Ground);
            _camera.targetTexture = msaa;
            _camera.Render();
            Graphics.Blit(msaa, dst);
        }
        finally
        {
            _camera.targetTexture = null;
            RenderTexture.active = previousActive;
            HqRoomBuilder.RestoreEnvironment(saved);
            msaa.Release();
            MeetingRoomBuilder.Kill(msaa);
        }
    }
}

using System;
using UnityEngine;

// サービスエリアの地形（AreaTerrainBuilder）を 1 回だけ描く（RoughSnapshot）。描いた絵は同じ配置（AreaLayout.Key: 種・州・電波の段・家の多さ）の間ずっと使い回し、
// 州を替えたか段が変わったら組み直す。GPU の文脈が失われて絵が消えても組み直す。組めないときは null を返す（呼び手は PNG の絵と AreaLayout.Legacy のまま）
public static class AreaTerrainView
{
    // 絵の 1 画素を何画素で描くか（サービスエリアの地図は 928×344 をそのまま出す）
    public const int Scale = 2;

    static AreaTerrain _terrain;
    static RoughSnapshot _snapshot;
    static string _key;
    static bool _failed;

    // 最後に組むのにかかった時間（ミリ秒・検査と撮影の記録用）
    public static double LastBuildMs { get; private set; }
    // そのうち場を組む分（描く RoughSnapshot を除く・配置で増えた分を見る）
    public static double LastAssembleMs { get; private set; }

    public static RenderTexture Target(AreaLayout layout)
    {
        if (_failed || layout == null || layout.IsLegacy) return null;
        if (_snapshot != null && _key == layout.Key && _snapshot.Target.IsCreated()) return _snapshot.Target;
        Release();
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            _terrain = AreaTerrainBuilder.Build(layout);
            LastAssembleMs = watch.Elapsed.TotalMilliseconds;
            _snapshot = new RoughSnapshot("area terrain", _terrain.Root, _terrain.Camera, null, RoomRoughStyle.Area, _terrain.Share.Owned,
                (int)AreaTerrainBuilder.PlaneWidth * Scale, (int)AreaTerrainBuilder.PlaneHeight * Scale,
                new RoughSnapshot.Ambient(AreaColors.AmbientSky, AreaColors.AmbientEquator, AreaColors.AmbientGround));
            _key = layout.Key;
            LastBuildMs = watch.Elapsed.TotalMilliseconds;
            return _snapshot.Target;
        }
        catch (Exception e)
        {
            _failed = true;
            Release();
            Debug.LogWarning("[area3d] サービスエリアの地形を組めない。PNG の絵のまま: " + e.Message);
            return null;
        }
    }

    // 組めない（PNG の旧の絵に戻した）か
    public static bool Failed => _failed;

    static void Release()
    {
        _snapshot?.Dispose();
        _snapshot = null;
        _key = null;
        AreaTerrainBuilder.Release(_terrain);
        _terrain = null;
    }
}

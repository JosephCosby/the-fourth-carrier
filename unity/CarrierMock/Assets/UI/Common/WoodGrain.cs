using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// クリーム地の画面の地に白樺の木目を敷く。地の色は要素の背景（役 surface-ground）から読み、木目はゲームのシードから作る。
// 同じ遊びの間は同じ木目を使い回し、遊びを作り直すとシードが変わって木目も変わる（20261123-2814e4fa の答え）。
public static class WoodGrain
{
    private const int Width = 480, Height = 270;
    // 木目の濃さ（答えは「弱い」）と、年輪・繊維・斑点の暗くする割合
    private const float Amount = 0.35f, LineWeight = 0.55f, FiberWeight = 0.25f;
    private static readonly Vector3 Darken = new Vector3(0.80f, 0.74f, 0.62f);
    private static readonly Vector3 Fleck = new Vector3(0.75f, 0.68f, 0.55f);
    private static readonly Dictionary<(long, Color), Texture2D> Cache = new Dictionary<(long, Color), Texture2D>();

    public static void Apply(VisualElement root)
    {
        // 根に自前の変数が無いと CustomStyleResolvedEvent が来ないことがあるので、初めの配置でも塗る
        root.RegisterCallback<CustomStyleResolvedEvent>(_ => Paint(root));
        root.RegisterCallback<GeometryChangedEvent>(_ => Paint(root));
    }

    private static long Seed() => GameRun.MasterSeed == 0 ? GameRun.PlannedSeed : GameRun.MasterSeed;

    private static void Paint(VisualElement root)
    {
        var baseColor = root.resolvedStyle.backgroundColor;
        if (baseColor.a <= 0f) return;
        var key = (Seed(), baseColor);
        if (!Cache.TryGetValue(key, out var tex))
        {
            // 遊びを作り直すとシードが変わるので、前の遊びの木目を捨てる（残すと作り直すたびに約 518KB 増えた・review-v36.md P2）
            Purge(key.Item1);
            tex = Make(key.Item1, baseColor);
            Cache[key] = tex;
        }
        root.style.backgroundImage = new StyleBackground(tex);
    }

    private static void Purge(long seed)
    {
        var stale = new List<(long, Color)>();
        foreach (var k in Cache.Keys) if (k.Item1 != seed) stale.Add(k);
        foreach (var k in stale)
        {
            if (Application.isPlaying) Object.Destroy(Cache[k]); else Object.DestroyImmediate(Cache[k]);
            Cache.Remove(k);
        }
    }

    private static Texture2D Make(long seed, Color c)
    {
        var rnd = new System.Random(unchecked((int)(seed ^ (seed >> 32)) ^ 0x5EED));
        var wave = Noise(rnd, 64);
        var wave2 = Noise(rnd, 64);
        var fiber = new float[Height];
        for (var y = 0; y < Height; y++) fiber[y] = (float)rnd.NextDouble();
        var freq = 0.045f + (float)rnd.NextDouble() * 0.03f;
        var px = new Color32[Width * Height];
        for (var y = 0; y < Height; y++)
        for (var x = 0; x < Width; x++)
        {
            var v = y + 18f * Sample(wave, x / 90f) + 6f * Sample(wave2, x / 23f + y / 40f);
            var ring = v * freq % 1f;
            var line = Mathf.Pow(1f - Mathf.Min(ring, 1f - ring) * 2f, 10f);
            var d = Amount * (LineWeight * line + FiberWeight * (fiber[y] - 0.5f));
            // テクスチャは上下が逆（y=0 が下）なので、上から数えた行に置く
            px[(Height - 1 - y) * Width + x] = new Color(c.r * (1f - d * (1f - Darken.x)), c.g * (1f - d * (1f - Darken.y)), c.b * (1f - d * (1f - Darken.z)), 1f);
        }
        for (var k = 0; k < Width * Height / 9000; k++)
        {
            var fx = (int)(rnd.NextDouble() * Width);
            var fy = (int)(rnd.NextDouble() * Height);
            var len = 4 + (int)(rnd.NextDouble() * 10);
            for (var t = 0; t < len && fx + t < Width; t++)
            {
                var i = (Height - 1 - fy) * Width + fx + t;
                Color p = px[i];
                px[i] = new Color(p.r * Fleck.x, p.g * Fleck.y, p.b * Fleck.z, 1f);
            }
        }
        var tex = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Bilinear, name = "wood-grain" };
        tex.SetPixels32(px);
        tex.Apply(false, true);
        return tex;
    }

    private static float[] Noise(System.Random rnd, int n)
    {
        var v = new float[n + 1];
        for (var i = 0; i <= n; i++) v[i] = (float)rnd.NextDouble();
        return v;
    }

    private static float Sample(float[] v, float x)
    {
        var n = v.Length - 1;
        var i = (int)Mathf.Floor(x) % n;
        var f = x - Mathf.Floor(x);
        var s = f * f * (3f - 2f * f);
        return v[i] * (1f - s) + v[i + 1] * s;
    }
}

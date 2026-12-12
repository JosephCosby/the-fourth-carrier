using System.Collections.Generic;
using UnityEngine;

// 全国地図の平らな地形図の重ね絵（人の答え 20261206-4908b61b の A: 陰影の付いた平らな地形図に電波の塗りを重ねる・実在のエリアマップの描き方は虎の巻 carrier-area-map-elements.md）。
// 陸の地色・海岸・州境は MapView がベクタで描き、ここは陰影（本島の背骨に沿った山並み）・高い所の色・市街地・町の点を半透明の絵にする（浅瀬のぼかしは島が海に浮いたシールに見えた・Sol の検収 sol-2）。
// 島の形はどの対局も同じなので、標高などの場は 1 回だけ数え、色は配色（Map.uss の変数）ごとに 1 枚作って使い回す
public static class MapTerrain
{
    // 地図面の 1 画素を何画素で描くか。陰影と市街地はぼけてよい絵で、くっきりさが要る海岸・州境はベクタなので 1 でよい（2 では Editor で 2.2 秒かかった）
    public const int Scale = 1;
    public static readonly int Width = (int)MapGeometry.PlaneWidth * Scale;
    public static readonly int Height = (int)MapGeometry.PlaneHeight * Scale;

    public struct Palette
    {
        public Color Shade, Light, High, Urban, Town;
        public bool Ready => Shade.a > 0f && Light.a > 0f && High.a > 0f && Urban.a > 0f && Town.a > 0f;
        public string Key => string.Join(",", ColorUtility.ToHtmlStringRGBA(Shade), ColorUtility.ToHtmlStringRGBA(Light), ColorUtility.ToHtmlStringRGBA(High),
            ColorUtility.ToHtmlStringRGBA(Urban), ColorUtility.ToHtmlStringRGBA(Town));
    }

    // 場（地図面の上から下の行順・Width×Height）
    static float[] _height;     // 標高 0〜1（海は 0）
    static float[] _urban;      // 市街地の濃さ 0〜1
    static float[] _town;       // 町の点 0〜1
    static bool[] _land;
    // 地図面の画素ごとの州（MapRegions.Areas の番号＋1・海と小島は 0）。州名の置き場を探すときの内外判定に使う（多角形で数えると地図の組み立てが 90ms に伸びた）
    static byte[] _area;
    // _area を 1px 内側へ削った物（州ごと・陸ごと）
    static byte[] _areaInner, _landInner;
    static readonly Dictionary<string, Texture2D> Textures = new Dictionary<string, Texture2D>();

    // 最後に場と絵を作るのにかかった時間（AreaSeedCheck が読む）
    public static double LastFieldMs, LastPaintMs;

    // 地図面の点の標高 0〜1（電波の塗りが人の多い低地から届くのに使う）
    // 場と絵を捨てて次に読むときに数え直す（Editor の検査が数回測って最小を取る）
    public static void Forget()
    {
        _height = null;
        Textures.Clear();
    }

    // 地図面の点がある州の番号（MapRegions.Areas の番号）。海・小島・地図面の外は -1
    public static int AreaAt(Vector2 at)
    {
        Ensure();
        var x = (int)(at.x * Scale);
        var y = (int)(at.y * Scale);
        if (x < 0 || y < 0 || x >= Width || y >= Height) return -1;
        return _area[y * Width + x] - 1;
    }

    // 上下左右 1px 先も同じ州のときだけ州の番号を返す（画素の升目は海岸で 1px ずれ、札の角が海に出た）。海・州境は -1
    public static int AreaInside(Vector2 at) => Lookup(_areaInner, at) - 1;

    // 上下左右 1px 先までどこかの州の陸
    public static bool LandInside(Vector2 at) => Lookup(_landInner, at) > 0;

    static byte Lookup(byte[] grid, Vector2 at)
    {
        Ensure();
        var x = (int)(at.x * Scale);
        var y = (int)(at.y * Scale);
        return x < 0 || y < 0 || x >= Width || y >= Height ? (byte)0 : grid[y * Width + x];
    }

    public static float HeightAt(Vector2 at)
    {
        Ensure();
        var x = Mathf.Clamp((int)(at.x * Scale), 0, Width - 1);
        var y = Mathf.Clamp((int)(at.y * Scale), 0, Height - 1);
        return _height[y * Width + x];
    }

    public static Texture2D Texture(Palette palette)
    {
        Ensure();
        var key = palette.Key;
        if (Textures.TryGetValue(key, out var made) && made != null) return made;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var pixels = new Color32[Width * Height];
        var light = new Vector3(-1f, -1f, 1.1f).normalized;
        // 高さの誇張（標高 1 を地図面の何画素の高さとみなすか）
        const float Relief = 40f;
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                // 海は透明のまま（配列の既定値）
                if (!_land[i]) continue;
                var c = default(Color);
                var h = _height[i];
                // 下地は電波の塗りより弱く（陰影と高所の色が強いと山並みの地形図に見え、電波の図と読めなかった・Sol の比較 sol-cmp）
                c = Over(c, palette.High, Smooth(0.3f, 0.85f, h) * 0.4f);
                var dx = (_height[y * Width + Mathf.Min(x + 1, Width - 1)] - _height[y * Width + Mathf.Max(x - 1, 0)]) * Scale / 2f;
                var dy = (_height[Mathf.Min(y + 1, Height - 1) * Width + x] - _height[Mathf.Max(y - 1, 0) * Width + x]) * Scale / 2f;
                var normal = new Vector3(-dx * Relief, -dy * Relief, 1f).normalized;
                var lit = Vector3.Dot(normal, light) - light.z;
                c = lit < 0f ? Over(c, palette.Shade, Mathf.Min(0.3f, -lit * 1f)) : Over(c, palette.Light, Mathf.Min(0.35f, lit * 1f));
                c = Over(c, palette.Urban, _urban[i] * 0.5f);
                c = Over(c, palette.Town, _town[i]);
                // 絵の行は下から上（地図面の y は上から下）
                pixels[(Height - 1 - y) * Width + x] = c;
            }
        var texture = new Texture2D(Width, Height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp, hideFlags = HideFlags.DontSave };
        texture.SetPixels32(pixels);
        texture.Apply(false, true);
        Textures[key] = texture;
        LastPaintMs = watch.Elapsed.TotalMilliseconds;
        return texture;
    }

    // 色を半透明で上に重ねる（下も半透明のことがある）
    static Color Over(Color below, Color top, float alpha)
    {
        if (alpha <= 0f) return below;
        var a = alpha + below.a * (1f - alpha);
        var rgb = ((Vector4)top * alpha + (Vector4)below * (below.a * (1f - alpha))) / a;
        return new Color(rgb.x, rgb.y, rgb.z, a);
    }

    static float Smooth(float a, float b, float x)
    {
        var t = Mathf.Clamp01((x - a) / (b - a));
        return t * t * (3f - 2f * t);
    }

    static void Ensure()
    {
        if (_height != null) return;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var geometry = MapGeometry.Current;
        var n = Width * Height;
        _land = new bool[n];
        _area = new byte[n];
        for (var k = 0; k < MapRegions.Areas.Length; k++)
        {
            // ニエリ諸島は地図面の外の小図の座標
            if (MapRegions.Areas[k].Slugs[0] == "suzuna") continue;
            foreach (var slug in MapRegions.Areas[k].Slugs)
                foreach (var shape in geometry.Drawn[slug]) Fill(shape, (byte)(k + 1));
        }
        if (geometry.IsletShapes != null) foreach (var shape in geometry.IsletShapes) Fill(shape, 0);
        else foreach (var (at, r) in geometry.Islets) FillCircle(at, r);
        _areaInner = new byte[n];
        _landInner = new byte[n];
        for (var y = 1; y < Height - 1; y++)
            for (var x = 1; x < Width - 1; x++)
            {
                var i = y * Width + x;
                var a = _area[i];
                if (a == 0) continue;
                byte l = _area[i - 1], r = _area[i + 1], u = _area[i - Width], d = _area[i + Width];
                if (l == a && r == a && u == a && d == a) _areaInner[i] = a;
                if (l > 0 && r > 0 && u > 0 && d > 0) _landInner[i] = 1;
            }
        var inland = Distance(false);

        _height = new float[n];
        _urban = new float[n];
        _town = new float[n];
        // 都市と町は盆地・平野にある: 町の回りの標高を下げる掛け率
        var basin = new float[n];
        for (var i = 0; i < n; i++) basin[i] = 1f;
        // 州の都市の市街地は市場の大きさ（都心ほど広い）で変える（都市がどれも同じ大きさで、どれが大きいか分からなかった・Sol の検収 sol-4）
        foreach (var (slug, at, size) in geometry.Towns) Scatter(at, size, size >= 1f ? CityScale(slug) : 1f, basin);

        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                if (!_land[i]) continue;
                var p = new Vector2((x + 0.5f) / Scale, (y + 0.5f) / Scale);
                var coast = inland[i] / Scale;
                // 背骨の山並み（本島）か、内陸ほど高い丘（西の島・小島）
                var ridge = Mathf.Max(MapGeometry.Ridge(p), 0.4f * Smooth(4f, 30f, coast));
                // 尾根と谷の刻み（なめらかな背骨だけでは片側の影が海岸に落ちた帯に見えた・Sol の検収 sol-3）
                var rough = 1f - Mathf.Abs(2f * Fbm(p.x / 9f, p.y / 9f, 3) - 1f);
                var hill = Fbm(p.x / 46f + 31.7f, p.y / 46f - 12.3f, 2);
                _height[i] = Smooth(0f, 10f, coast) * (0.04f + 0.96f * ridge * (0.3f + 0.7f * rough * rough)) * (0.75f + 0.5f * hill) * basin[i];
                // 市街地は海岸の線まで来ない（海に灰がにじまない）
                _urban[i] *= Smooth(0f, 1.5f, coast);
            }
        LastFieldMs = watch.Elapsed.TotalMilliseconds;
    }

    // 町 1 つ分の盆地・市街地・点を、町の回りの四角の中にだけ足す
    // 州の都市の大きさの倍率（市場の番号 0＝都心〜5＝辺境）
    public static float CityScale(string slug)
    {
        var area = System.Array.Find(MapRegions.Areas, a => System.Array.IndexOf(a.Slugs, slug) >= 0);
        return area == null ? 1f : 1.3f - 0.12f * area.Market;
    }

    static void Scatter(Vector2 at, float size, float scale, float[] basin)
    {
        var city = size >= 1f;
        var flat = (9f + 16f * size) * scale;
        var spread = city ? 11f * scale : 3.5f + 6f * size;
        // 町の点は陰影の粒と見分けられる大きさに（1.3〜2.1px では山肌の斑点に見えた・Sol の検収 sol-4・sol-review2）
        var dot = city ? 0f : 1.8f + 1.6f * size;
        var reach = Mathf.Max(flat * 2.5f, spread * 2f);
        int x0 = Mathf.Max(0, (int)((at.x - reach) * Scale)), x1 = Mathf.Min(Width - 1, (int)((at.x + reach) * Scale));
        int y0 = Mathf.Max(0, (int)((at.y - reach) * Scale)), y1 = Mathf.Min(Height - 1, (int)((at.y + reach) * Scale));
        // 画素ごとの計算は Vector2 の演算子を使わず数で書く（Editor で町の段が 50ms を超えた）
        float flatK = -1f / (2f * flat * flat), spreadK = -1f / (2f * spread * spread), deepen = 0.85f * Mathf.Min(1f, size * 1.4f), weight = city ? 1f : 0.7f;
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                var i = y * Width + x;
                if (!_land[i]) continue;
                float px = (x + 0.5f) / Scale, py = (y + 0.5f) / Scale, dx = px - at.x, dy = py - at.y;
                var d2 = dx * dx + dy * dy;
                basin[i] *= 1f - deepen * Mathf.Exp(d2 * flatK);
                // 市街地の縁は細かい揺らぎで街区のようにぎざぎざにする（揺らいでも 0.42 に届かない遠い所は数えない）
                var density = Mathf.Exp(d2 * spreadK);
                if (density < 0.3f) continue;
                density *= 0.75f + 0.5f * Fbm(px / 2.2f + 7.1f, py / 2.2f + 3.3f, 2);
                var urban = Smooth(0.42f, 0.62f, density) * weight;
                if (urban > _urban[i]) _urban[i] = urban;
                if (dot > 0f) _town[i] = Mathf.Max(_town[i], 1f - Smooth(dot - 0.5f, dot + 0.5f, Mathf.Sqrt(d2)));
            }
    }

    // 多角形を行ごとに塗る（画素の中心で判定）
    static void Fill(Vector2[] shape, byte area)
    {
        var xs = new List<float>();
        for (var y = 0; y < Height; y++)
        {
            var py = (y + 0.5f) / Scale;
            xs.Clear();
            for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
            {
                var a = shape[i]; var b = shape[j];
                if ((a.y > py) != (b.y > py)) xs.Add(a.x + (py - a.y) / (b.y - a.y) * (b.x - a.x));
            }
            xs.Sort();
            for (var k = 0; k + 1 < xs.Count; k += 2)
            {
                var from = Mathf.Max(0, Mathf.CeilToInt(xs[k] * Scale - 0.5f));
                var to = Mathf.Min(Width - 1, Mathf.FloorToInt(xs[k + 1] * Scale - 0.5f));
                for (var x = from; x <= to; x++)
                {
                    _land[y * Width + x] = true;
                    if (area > 0) _area[y * Width + x] = area;
                }
            }
        }
    }

    static void FillCircle(Vector2 at, float r)
    {
        for (var y = Mathf.Max(0, (int)((at.y - r) * Scale)); y <= Mathf.Min(Height - 1, (int)((at.y + r) * Scale)); y++)
            for (var x = Mathf.Max(0, (int)((at.x - r) * Scale)); x <= Mathf.Min(Width - 1, (int)((at.x + r) * Scale)); x++)
                if ((new Vector2((x + 0.5f) / Scale, (y + 0.5f) / Scale) - at).sqrMagnitude <= r * r) _land[y * Width + x] = true;
    }

    // 陸（toLand=false なら海）までの距離（画素・縦横 1 斜め √2 の面取りの近似を 2 回の走査で。Mathf を呼ぶと Editor で 4 倍遅かった）
    static float[] Distance(bool toLand)
    {
        int w = Width, h = Height, n = w * h;
        var d = new float[n];
        const float Far = 1e6f, Diagonal = 1.4142f;
        for (var i = 0; i < n; i++) d[i] = _land[i] == toLand ? 0f : Far;
        for (var y = 0; y < h; y++)
            for (var x = 0; x < w; x++)
            {
                var i = y * w + x;
                var v = d[i];
                if (v == 0f) continue;
                float q;
                if (x > 0 && (q = d[i - 1] + 1f) < v) v = q;
                if (y > 0)
                {
                    if ((q = d[i - w] + 1f) < v) v = q;
                    if (x > 0 && (q = d[i - w - 1] + Diagonal) < v) v = q;
                    if (x < w - 1 && (q = d[i - w + 1] + Diagonal) < v) v = q;
                }
                d[i] = v;
            }
        for (var y = h - 1; y >= 0; y--)
            for (var x = w - 1; x >= 0; x--)
            {
                var i = y * w + x;
                var v = d[i];
                if (v == 0f) continue;
                float q;
                if (x < w - 1 && (q = d[i + 1] + 1f) < v) v = q;
                if (y < h - 1)
                {
                    if ((q = d[i + w] + 1f) < v) v = q;
                    if (x < w - 1 && (q = d[i + w + 1] + Diagonal) < v) v = q;
                    if (x > 0 && (q = d[i + w - 1] + Diagonal) < v) v = q;
                }
                d[i] = v;
            }
        return d;
    }

    // 値の雑音（格子の点に固定の乱数・形を作る種と同じく対局の種は使わない）
    static float Hash(int x, int y)
    {
        unchecked
        {
            var h = (uint)(x * 374761393 + y * 668265263 + 20261206);
            h = (h ^ (h >> 13)) * 1274126177u;
            return ((h ^ (h >> 16)) & 0xffffff) / 16777215f;
        }
    }

    static float Noise(float x, float y)
    {
        var ix = (int)x; if (ix > x) ix--;
        var iy = (int)y; if (iy > y) iy--;
        float fx = x - ix, fy = y - iy;
        fx = fx * fx * (3f - 2f * fx);
        fy = fy * fy * (3f - 2f * fy);
        var a = Hash(ix, iy);
        var top = a + (Hash(ix + 1, iy) - a) * fx;
        var c = Hash(ix, iy + 1);
        var bottom = c + (Hash(ix + 1, iy + 1) - c) * fx;
        return top + (bottom - top) * fy;
    }

    static float Fbm(float x, float y, int octaves)
    {
        float sum = 0f, amp = 0.5f, norm = 0f;
        for (var k = 0; k < octaves; k++)
        {
            sum += Noise(x, y) * amp;
            norm += amp;
            amp *= 0.5f;
            x = x * 2.03f + 17.1f;
            y = y * 2.03f - 9.7f;
        }
        return sum / norm;
    }
}

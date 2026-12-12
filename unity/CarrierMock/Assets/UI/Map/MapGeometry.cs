using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// 全国地図の陸地（地図面 652×404 の画素）。対局の種で変えず、弓なりに長い本島と南西の島の 1 つの島国の形にする（人の書き足し 20261206-a26a7bc6・判断 20261206-1a767a57 の案 1）。
// 州の数・並び・名前は MapRegions のまま。本島を背骨に沿って 6 区画、西の島を 2 区画に切り、ニエリ諸島は地図面の外の小図の座標で作る。
// 作れない形（区画が細い・多角形が自己交差する）は海岸の波を引き直し、尽きたら Legacy（ArtSource/h2-sheet.html の旧輪郭）を使う
public static class MapGeometry
{
    public sealed class Layout
    {
        public Dictionary<string, Vector2[][]> Shapes;
        public Dictionary<string, Vector2> TowerBase;
        // 州に入らない小島（中心・半径の画素）
        public (Vector2 At, float R)[] Islets;
        // 区画ごとの都市（鉄塔の足元・大きさ 1）と町（大きさ 0.15〜0.55）。島の家並みと電波の塗りの人の密度が同じ町を使う
        public List<(string Slug, Vector2 At, float Size)> Towns = new List<(string, Vector2, float)>();
        // 本島と西の島の外形。旧の形は持たない
        public Vector2[] Main, West;
        // 小島の外形（真円では押せる丸印に見えた・Sol の検収 sol-3）と道（町と町を結ぶ）。描く地図（Current）にしか要らないので初めて読むときに作る（種ごとの形の検査を遅くしない）。旧の形は持たない
        Vector2[][] _isletShapes;
        List<(Vector2 A, Vector2 B)> _roads;
        public Vector2[][] IsletShapes => IsLegacy ? null : _isletShapes ??= MakeIslets(this);
        public List<(Vector2 A, Vector2 B)> Roads => IsLegacy ? new List<(Vector2, Vector2)>() : _roads ??= MakeRoads(this);
        // 州の形の州境の辺を細かく折れる線にした物（描く・押す・塗る・州名を置くのはこれ。陸の外形は Shapes と同じ）。旧の形は Shapes のまま
        Dictionary<string, Vector2[][]> _drawn;
        public Dictionary<string, Vector2[][]> Drawn => IsLegacy ? Shapes : _drawn ??= MakeDrawn(this);
        // 地形図の海岸線（本島・西の島・小島）。旧の形は null（州の辺から海岸を引く）
        public Vector2[][] Coasts => IsLegacy ? null : new[] { Main, West }.Concat(IsletShapes).ToArray();
        public bool IsLegacy;
    }

    public const float PlaneWidth = 652f;
    public const float PlaneHeight = 404f;
    // 凡例（y 350〜）と枠の内側に陸を収める
    const float LandTop = 14f, LandBottom = 348f, LandLeft = 24f, LandRight = 600f;
    // 本島の 6 区画（背骨に沿って南西から順に置き、そこから Voronoi で切る。束ねる州の 2 区画どうしは隣に並ぶ）
    static readonly string[] MainSlugs = { "sumie", "kitaho", "kirimo", "howa", "towa", "seio" };
    // 本島の背骨（南西→北東）と各点の半幅。長さ約 470px・幅 70〜110px の弓なりの島（日本の本州のような細長い島国の形）
    static readonly Vector2[] Spine = { new Vector2(200f, 262f), new Vector2(266f, 240f), new Vector2(334f, 214f), new Vector2(394f, 174f), new Vector2(450f, 126f), new Vector2(512f, 84f), new Vector2(566f, 50f) };
    static readonly float[] HalfWidth = { 36f, 48f, 56f, 56f, 52f, 44f, 34f };
    // 区画ごとの町の数と、町どうし・都市との間（画素）
    const int TownsPerSlug = 5;
    const float TownGap = 16f;
    // 形を作る乱数の種（対局の種は使わない）
    const long ShapeSeed = 20261206;
    // 鉄塔の回り（鉄塔の印と州名の札）に境が来ない
    const float TowerRoom = 24f;
    const int Attempts = 12;

    static Layout _current;
    // どの対局も同じ島国の地図
    public static Layout Current => _current ??= For(ShapeSeed);

    public static Dictionary<string, Vector2[][]> Shapes => Current.Shapes;
    public static Dictionary<string, Vector2> TowerBase => Current.TowerBase;

    public static Layout For(long seed)
    {
        for (var attempt = 0; attempt < Attempts; attempt++)
        {
            var made = TryMake(new System.Random(Mix(seed, 0x6d61, attempt)));
            if (made != null) return made;
        }
        return Legacy;
    }

    // 種と番号を混ぜて System.Random の種にする（近い種の最初の出目がそろわないよう SplitMix で散らす）
    public static int Mix(long seed, long a, long b = 0)
    {
        var h = SplitMix((ulong)seed);
        h = SplitMix(h ^ (ulong)a);
        h = SplitMix(h ^ (ulong)b);
        return (int)(h ^ (h >> 32));
    }

    static ulong SplitMix(ulong z)
    {
        z += 0x9E3779B97F4A7C15UL;
        z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
        z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
        return z ^ (z >> 31);
    }

    static Layout TryMake(System.Random random)
    {
        float F(float a, float b) => a + (float)random.NextDouble() * (b - a);
        var shapes = new Dictionary<string, Vector2[][]>();
        var towers = new Dictionary<string, Vector2>();

        // 本島（背骨に沿った帯）。区画の種は背骨の長さを 6 等分した中ほどに置く
        var main = Chaikin(Band(random), 1);
        if (!Fits(main)) return null;
        var sites = new Vector2[MainSlugs.Length];
        for (var i = 0; i < MainSlugs.Length; i++) sites[i] = SpineAt((i + 0.5f) / MainSlugs.Length, out _) + new Vector2(F(-6f, 6f), F(-6f, 6f));
        if (!Partition(main, MainSlugs, sites, shapes, towers)) return null;
        var mainCenter = SpineAt(0.5f, out _);
        var mainRadius = new Vector2(230f, 110f);
        // 束ねる州の 2 区画（スリマ州・ミキタミ州）は境を接している
        if (!Touch(shapes["sumie"][0], shapes["kitaho"][0]) || !Touch(shapes["towa"][0], shapes["howa"][0])) return null;

        // 西の島（ベレ州の 2 区画）
        // 本島の南西の端の沖（地図の左下）に、海峡を挟んで斜めに立てて置く。2 区画は島の長い向きに沿って並べる（短い向きに切ると片方が細くなり鉄塔の足元が取れなかった）
        var westRadius = new Vector2(F(60f, 64f), F(32f, 35f));
        var westCenter = new Vector2(F(88f, 92f), F(284f, 288f));
        var westTilt = F(-0.95f, -0.8f);
        // 点を半分にして角を切る（Chaikin で点が倍になり、種ごとの形の検査が 3 倍遅くなった）
        var west = Chaikin(Blob(random, westCenter, westRadius, westTilt, 24, 0.07f), 1);
        if (!Fits(west) || Gap(west, main) < 14f) return null;
        var westAxis = new Vector2(Mathf.Cos(westTilt), Mathf.Sin(westTilt));
        var westSites = new[] { westCenter - westAxis * westRadius.x * F(0.42f, 0.5f), westCenter + westAxis * westRadius.x * F(0.42f, 0.5f) };
        if (!Partition(west, new[] { "minato", "sango" }, westSites, shapes, towers)) return null;

        // ニエリ諸島（地図面の外の小図の座標・旧の小図の枠 46〜110 × 502〜552）
        var isles = new List<Vector2[]>();
        var count = random.Next(3, 7);
        for (var tries = 0; tries < 80 && isles.Count < count; tries++)
        {
            var r = F(4f, 8.5f);
            var at = new Vector2(F(46f + r, 110f - r), F(502f + r, 552f - r));
            var isle = Blob(random, at, new Vector2(r * F(1f, 1.4f), r), F(-0.6f, 0.6f), 10, 0.12f);
            var apart = true;
            foreach (var other in isles) if (Gap(isle, other) < 3f) { apart = false; break; }
            if (apart) isles.Add(isle);
        }
        if (isles.Count < 3) return null;
        shapes["suzuna"] = isles.ToArray();

        // 州に入らない小島（本島の東の沖）
        var islets = new List<(Vector2, float)>();
        var islands = random.Next(1, 4);
        for (var tries = 0; tries < 60 && islets.Count < islands; tries++)
        {
            var angle = F(-1.1f, 0.9f);
            var r = F(5f, 10f);
            var dir = new Vector2(Mathf.Cos(angle), Mathf.Sin(angle));
            var at = mainCenter + new Vector2(dir.x * mainRadius.x, dir.y * mainRadius.y) * 1.05f + dir * F(22f, 40f);
            if (at.x + r > PlaneWidth - 10f || at.y - r < LandTop || at.y + r > LandBottom) continue;
            if (Inside(at, main) || EdgeDistance(at, main) < r + 8f) continue;
            var apart = true;
            foreach (var (other, or) in islets) if (Vector2.Distance(at, other) < r + or + 6f) { apart = false; break; }
            if (apart) islets.Add((at, r));
        }
        // 町（形を作り終えてから引くので、形は町の有無で変わらない）
        var towns = new List<(string, Vector2, float)>();
        foreach (var pair in towers)
        {
            towns.Add((pair.Key, pair.Value, 1f));
            var shape = shapes[pair.Key][0];
            var min = shape[0]; var max = shape[0];
            foreach (var q in shape) { min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
            var placed = new List<Vector2> { pair.Value };
            for (int added = 0, tries = 0; added < TownsPerSlug && tries < 50; tries++)
            {
                var q = new Vector2(F(min.x, max.x), F(min.y, max.y));
                if (!Inside(q, shape) || EdgeDistance(q, shape) < 6f) continue;
                var far = true;
                foreach (var other in placed) if (Vector2.Distance(q, other) < TownGap) { far = false; break; }
                if (!far) continue;
                placed.Add(q);
                towns.Add((pair.Key, q, F(0.15f, 0.55f)));
                added++;
            }
        }
        return new Layout { Shapes = shapes, TowerBase = towers, Islets = islets.ToArray(), Towns = towns, Main = main, West = west };
    }

    // ほかの区画と接する辺（州境）だけを折れ線にする。接する辺は両側で同じ折れ方になる（Jag）
    static Dictionary<string, Vector2[][]> MakeDrawn(Layout layout)
    {
        var land = layout.Shapes.Where(p => p.Key != "suzuna").ToList();
        var result = new Dictionary<string, Vector2[][]>();
        // 両側の多角形は同じ州境の端を別々に数え（Clean が 0.75px 未満の点を別々に落とすので端が最大 1px ずれる。0.5px では ソム州とミキタミ州の境が両側で別の折れ線になり、
        // 最大 14px 食い違って破線が欠けた）、端が 1.5px 以内の辺は同じ州境として 1 つの折れ線を使い回す。別の州境の端は 16px 以上離れている
        const float SameEnd = 1.5f;
        var made = new List<(Vector2 A, Vector2 B, List<Vector2> Points)>();
        List<Vector2> JagOnce(Vector2 a, Vector2 b)
        {
            foreach (var (ma, mb, points) in made)
            {
                if (Vector2.Distance(ma, a) < SameEnd && Vector2.Distance(mb, b) < SameEnd) return points;
                if (Vector2.Distance(ma, b) < SameEnd && Vector2.Distance(mb, a) < SameEnd) { var back = new List<Vector2>(points); back.Reverse(); return back; }
            }
            var jag = Jag(a, b);
            made.Add((a, b, jag));
            return jag;
        }
        foreach (var pair in layout.Shapes)
        {
            if (pair.Key == "suzuna") { result[pair.Key] = pair.Value; continue; }
            result[pair.Key] = pair.Value.Select(shape =>
            {
                // 辺ごとの隣の区画（無ければ海岸）。片側の多角形だけ州境が 2 辺に分かれることがあるので、同じ隣と続く辺はまとめて 1 本として折る
                var n = shape.Length;
                var neighbor = new string[n];
                for (var i = 0; i < n; i++)
                {
                    var mid = (shape[i] + shape[(i + 1) % n]) / 2f;
                    neighbor[i] = land.FirstOrDefault(o => o.Key != pair.Key && o.Value.Any(other => EdgeDistance(mid, other) < 0.6f)).Key;
                }
                // 隣が変わる所から回り始める（続きの途中から始めると 1 本が 2 つに切れる）
                var start = 0;
                for (var i = 0; i < n; i++)
                    if (neighbor[i] != neighbor[(i + n - 1) % n]) { start = i; break; }
                var points = new List<Vector2>();
                for (var step = 0; step < n;)
                {
                    var i = (start + step) % n;
                    points.Add(shape[i]);
                    if (neighbor[i] == null) { step++; continue; }
                    var run = 1;
                    while (step + run < n && neighbor[(start + step + run) % n] == neighbor[i]) run++;
                    var jag = JagOnce(shape[i], shape[(start + step + run) % n]);
                    for (var k = 1; k < jag.Count - 1; k++) points.Add(jag[k]);
                    step += run;
                }
                return points.ToArray();
            }).ToArray();
        }
        return result;
    }

    // 州境の 1 辺を細かく折れる線にする（実在の図の行政界は細かく折れる・虎の巻 carrier-area-map-elements.md。まっすぐな破線は盤の区切りに見えた）。
    // 両端を入れた点の列。両側の州で同じ形になるよう、端の並びを決めてから揺らし、逆向きなら裏返す
    public static List<Vector2> Jag(Vector2 a, Vector2 b)
    {
        var flip = a.x > b.x || (a.x == b.x && a.y > b.y);
        if (flip) (a, b) = (b, a);
        // 両側の州の多角形は同じ端を別々に数えるので、1/8px に丸めて種にする
        var random = new System.Random(Mix((long)Math.Round(a.x * 8f) * 100003 + (long)Math.Round(a.y * 8f), (long)Math.Round(b.x * 8f) * 100003 + (long)Math.Round(b.y * 8f)));
        var points = new List<Vector2> { a, b };
        var length = Vector2.Distance(a, b);
        // 短い辺は折らない。中ほどを辺の長さの 2 割まで振り、段ごとに半分にする（5 段で 32 区間。1 割・4 段では定規で引いた区切りに見えた・Sol の検収 sol-border）
        var amp = length < 8f ? 0f : length * 0.2f;
        for (var depth = 0; depth < 5 && amp > 0.3f; depth++, amp *= 0.55f)
        {
            var next = new List<Vector2> { points[0] };
            for (var i = 0; i + 1 < points.Count; i++)
            {
                var p = points[i];
                var q = points[i + 1];
                var normal = new Vector2(p.y - q.y, q.x - p.x).normalized;
                next.Add((p + q) / 2f + normal * amp * (float)(random.NextDouble() * 2.0 - 1.0));
                next.Add(q);
            }
            points = next;
        }
        if (flip) points.Reverse();
        return points;
    }

    // 小島の外形は形・町と別の乱数で引く（形と町は変わらない）
    static Vector2[][] MakeIslets(Layout layout)
    {
        var extra = new System.Random(Mix(ShapeSeed, 0x726f));
        return layout.Islets.Select(i => Chaikin(Blob(extra, i.At, new Vector2(i.R * 1.25f, i.R * 0.8f), (float)(extra.NextDouble() * Math.PI), 14, 0.16f), 2)).ToArray();
    }

    static List<(Vector2, Vector2)> MakeRoads(Layout layout)
    {
        var roads = new List<(Vector2, Vector2)>();
        Connect(layout.Towns.Where(t => Array.IndexOf(MainSlugs, t.Slug) >= 0).ToList(), layout.Main, roads);
        Connect(layout.Towns.Where(t => Array.IndexOf(MainSlugs, t.Slug) < 0).ToList(), layout.West, roads);
        return roads;
    }

    // 1 つの島の町と都市を、近い順につなぐ木（最小全域木）の道で結ぶ。海を渡る道は引かない（都市どうしを 1 本の幹線で結ぶと、同じ丸を道でつないだ双六のマスに見えた・Sol の検収 sol-4）
    static void Connect(List<(string Slug, Vector2 At, float Size)> towns, Vector2[] land, List<(Vector2, Vector2)> roads)
    {
        bool OnLand(Vector2 a, Vector2 b)
        {
            for (var k = 1; k < 12; k++)
            {
                var q = Vector2.Lerp(a, b, k / 12f);
                if (!Inside(q, land) || EdgeDistance(q, land) < 3f) return false;
            }
            return true;
        }
        // Kruskal: 近い組から、まだつながっていない町どうしで海を渡らない道だけ足す
        var group = Enumerable.Range(0, towns.Count).ToArray();
        int Root(int k) { while (group[k] != k) k = group[k] = group[group[k]]; return k; }
        var pairs = new List<(float D, int A, int B)>();
        for (var a = 0; a < towns.Count; a++)
            for (var b = a + 1; b < towns.Count; b++)
                pairs.Add(((towns[a].At - towns[b].At).sqrMagnitude, a, b));
        pairs.Sort((x, y) => x.D.CompareTo(y.D));
        foreach (var (_, a, b) in pairs)
        {
            if (Root(a) == Root(b) || !OnLand(towns[a].At, towns[b].At)) continue;
            group[Root(a)] = Root(b);
            roads.Add((towns[a].At, towns[b].At));
        }
    }

    // 角を切って滑らかにする（Chaikin。直線と角が目立ち、多角形を切り出したように見えた・Sol の検収 sol-4）
    static Vector2[] Chaikin(Vector2[] shape, int times)
    {
        for (var t = 0; t < times; t++)
        {
            var next = new Vector2[shape.Length * 2];
            for (var i = 0; i < shape.Length; i++)
            {
                var a = shape[i];
                var b = shape[(i + 1) % shape.Length];
                next[2 * i] = Vector2.Lerp(a, b, 0.25f);
                next[2 * i + 1] = Vector2.Lerp(a, b, 0.75f);
            }
            shape = next;
        }
        return shape;
    }

    // 外形: 楕円に低い次数の波（入り江・岬）と細かい波（海岸のぎざぎざ）を足した星形の多角形
    static Vector2[] Blob(System.Random random, Vector2 center, Vector2 radius, float tilt, int sides, float wave)
    {
        var amp = new float[13];
        var phase = new float[13];
        for (var k = 2; k < amp.Length; k++)
        {
            amp[k] = (float)random.NextDouble() * (k <= 5 ? wave * 2f / k : wave * 0.22f);
            phase[k] = (float)(random.NextDouble() * Math.PI * 2);
        }
        var points = new Vector2[sides];
        float c = Mathf.Cos(tilt), s = Mathf.Sin(tilt);
        for (var i = 0; i < sides; i++)
        {
            var a = i * Mathf.PI * 2f / sides;
            var r = 1f;
            for (var k = 2; k < amp.Length; k++) r += amp[k] * Mathf.Cos(k * a + phase[k]);
            var x = Mathf.Cos(a) * radius.x * r;
            var y = Mathf.Sin(a) * radius.y * r;
            points[i] = center + new Vector2(x * c - y * s, x * s + y * c);
        }
        return points;
    }

    // 背骨の上の t（0〜1・長さの割合）の点と、その所の向き（単位ベクトル）
    static Vector2 SpineAt(float t, out Vector2 dir)
    {
        var lengths = new float[Spine.Length - 1];
        var total = 0f;
        for (var i = 0; i < lengths.Length; i++) total += lengths[i] = Vector2.Distance(Spine[i], Spine[i + 1]);
        var at = Mathf.Clamp01(t) * total;
        for (var i = 0; i < lengths.Length; i++)
        {
            if (at <= lengths[i] || i == lengths.Length - 1)
            {
                dir = (Spine[i + 1] - Spine[i]).normalized;
                return Vector2.Lerp(Spine[i], Spine[i + 1], Mathf.Clamp01(at / lengths[i]));
            }
            at -= lengths[i];
        }
        dir = Vector2.right;
        return Spine[0];
    }

    // 本島の背骨の山並みの高さ 0〜1（背骨の上で 1、半幅の 4 割ほどで裾へ落ちる）。地形図の陰影（MapTerrain）が使う
    public static float Ridge(Vector2 p)
    {
        // 地形図の画素ごとに呼ぶので Vector2 の演算子を使わず数で書く（Editor で標高の段が 100ms を超えた）
        var best = float.MaxValue;
        var width = HalfWidth[0];
        for (var i = 0; i + 1 < Spine.Length; i++)
        {
            float ax = Spine[i].x, ay = Spine[i].y, bx = Spine[i + 1].x - ax, by = Spine[i + 1].y - ay;
            var t = ((p.x - ax) * bx + (p.y - ay) * by) / (bx * bx + by * by);
            t = t < 0f ? 0f : t > 1f ? 1f : t;
            float dx = p.x - ax - bx * t, dy = p.y - ay - by * t;
            var d2 = dx * dx + dy * dy;
            if (d2 < best) { best = d2; width = HalfWidth[i] + (HalfWidth[i + 1] - HalfWidth[i]) * t; }
        }
        var s2 = best / (0.42f * width * 0.42f * width);
        return Mathf.Exp(-s2);
    }

    // 背骨の上の t の半幅（点の間は線形）
    static float WidthAt(float t)
    {
        var x = Mathf.Clamp01(t) * (HalfWidth.Length - 1);
        var i = Mathf.Min((int)x, HalfWidth.Length - 2);
        return Mathf.Lerp(HalfWidth[i], HalfWidth[i + 1], x - i);
    }

    // 本島の外形: 背骨の左右に半幅だけずらした点を両端の丸い岬でつなぐ。左右別々に、低い波（湾・半島）と細かい波（海岸のぎざぎざ）を半幅に掛ける
    static Vector2[] Band(System.Random random)
    {
        float Wave(float[] amp, float[] phase, float t)
        {
            var r = 1f;
            for (var k = 0; k < amp.Length; k++) r += amp[k] * Mathf.Sin((k + 2) * Mathf.PI * t * 1.5f + phase[k]);
            return r;
        }
        float[] Amp() { var a = new float[9]; for (var k = 0; k < a.Length; k++) a[k] = (float)random.NextDouble() * (k < 3 ? 0.1f : 0.03f); return a; }
        float[] Phase() { var p = new float[9]; for (var k = 0; k < p.Length; k++) p[k] = (float)(random.NextDouble() * Math.PI * 2); return p; }
        var leftAmp = Amp(); var leftPhase = Phase(); var rightAmp = Amp(); var rightPhase = Phase();
        // 点を半分にして角を切る（Chaikin で点が倍になる）
        const int Steps = 48;
        const int Cap = 8;
        var left = new List<Vector2>();
        var right = new List<Vector2>();
        for (var i = 0; i <= Steps; i++)
        {
            var t = (float)i / Steps;
            var p = SpineAt(t, out var d);
            var n = new Vector2(-d.y, d.x);
            var w = WidthAt(t);
            left.Add(p + n * w * Wave(leftAmp, leftPhase, t));
            right.Add(p - n * w * Wave(rightAmp, rightPhase, t));
        }
        var outline = new List<Vector2>(left);
        // 北東の端の岬（左から右へ回る半円）
        var endP = SpineAt(1f, out var endD);
        for (var k = 1; k < Cap; k++)
        {
            var a = Mathf.PI * k / Cap;
            var n = new Vector2(-endD.y, endD.x);
            outline.Add(endP + (n * Mathf.Cos(a) + endD * Mathf.Sin(a)) * WidthAt(1f));
        }
        for (var i = right.Count - 1; i >= 0; i--) outline.Add(right[i]);
        // 南西の端の岬（右から左へ回る半円）
        var startP = SpineAt(0f, out var startD);
        for (var k = 1; k < Cap; k++)
        {
            var a = Mathf.PI * k / Cap;
            var n = new Vector2(-startD.y, startD.x);
            outline.Add(startP + (-n * Mathf.Cos(a) - startD * Mathf.Sin(a)) * WidthAt(0f));
        }
        // 背骨の曲がりの内側では左右にずらした点が折り返して細いトゲになる（地形図で海岸の線が海へ突き出した・Sol の検収 sol-2）。角の細い点を消す
        for (var removed = true; removed && outline.Count > 3;)
        {
            removed = false;
            for (var i = 0; i < outline.Count; i++)
            {
                var p = outline[i];
                if (Vector2.Angle(outline[(i + outline.Count - 1) % outline.Count] - p, outline[(i + 1) % outline.Count] - p) >= 70f) continue;
                outline.RemoveAt(i);
                removed = true;
                break;
            }
        }
        return outline.ToArray();
    }

    static bool Fits(Vector2[] shape)
    {
        foreach (var p in shape)
            if (p.x < LandLeft || p.x > LandRight || p.y < LandTop || p.y > LandBottom) return false;
        return Simple(shape);
    }

    // 陸を区画の種（sites）に近い順に切る。区画は外形を二等分線の半平面で順に切った凸多角形との交わり
    static bool Partition(Vector2[] land, string[] slugs, Vector2[] sites, Dictionary<string, Vector2[][]> shapes, Dictionary<string, Vector2> towers)
    {
        for (var i = 0; i < sites.Length; i++)
        {
            var cell = new List<Vector2>(land);
            for (var j = 0; j < sites.Length && cell.Count >= 3; j++)
                if (j != i) cell = Clip(cell, sites[i], sites[j]);
            var shape = Clean(cell);
            if (shape == null || !Simple(shape)) return false;
            var tower = Tower(shape, sites[i]);
            if (EdgeDistance(tower, shape) < TowerRoom) return false;
            shapes[slugs[i]] = new[] { shape };
            towers[slugs[i]] = tower;
        }
        return true;
    }

    // Sutherland–Hodgman: a に b より近い側だけを残す
    static List<Vector2> Clip(List<Vector2> poly, Vector2 a, Vector2 b)
    {
        var mid = (a + b) / 2f;
        var n = b - a;
        float D(Vector2 p) => Vector2.Dot(p - mid, n);
        var result = new List<Vector2>();
        for (var i = 0; i < poly.Count; i++)
        {
            var p = poly[i];
            var q = poly[(i + 1) % poly.Count];
            float dp = D(p), dq = D(q);
            if (dp <= 0f) result.Add(p);
            if ((dp < 0f && dq > 0f) || (dp > 0f && dq < 0f)) result.Add(p + (q - p) * (dp / (dp - dq)));
        }
        return result;
    }

    // 近すぎる連続点を除く（耳切りが同じ点で止まる）
    static Vector2[] Clean(List<Vector2> points)
    {
        var result = new List<Vector2>();
        foreach (var p in points)
            if (result.Count == 0 || Vector2.Distance(result[result.Count - 1], p) > 0.75f) result.Add(p);
        while (result.Count > 1 && Vector2.Distance(result[0], result[result.Count - 1]) <= 0.75f) result.RemoveAt(result.Count - 1);
        return result.Count >= 3 ? result.ToArray() : null;
    }

    // 鉄塔の足元: 区画の中で縁から最も遠い所（種の近くを少し好む）
    static Vector2 Tower(Vector2[] shape, Vector2 site)
    {
        var min = shape[0];
        var max = shape[0];
        foreach (var p in shape) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        var best = site;
        var bestScore = float.MinValue;
        for (var y = min.y; y <= max.y; y += 5f)
            for (var x = min.x; x <= max.x; x += 5f)
            {
                var p = new Vector2(x, y);
                if (!Inside(p, shape)) continue;
                var score = Mathf.Min(EdgeDistance(p, shape), 40f) - 0.15f * Vector2.Distance(p, site);
                if (score > bestScore) { bestScore = score; best = p; }
            }
        return best;
    }

    // 2 つの区画が境の線分を共有している（同じ二等分線の上に 2 点以上ずつ）
    static bool Touch(Vector2[] a, Vector2[] b)
    {
        var shared = 0;
        foreach (var p in a)
            foreach (var q in b)
                if (Vector2.Distance(p, q) < 1f) { shared++; break; }
        return shared >= 2;
    }

    public static bool Simple(Vector2[] shape)
    {
        var n = shape.Length;
        for (var i = 0; i < n; i++)
            for (var j = i + 1; j < n; j++)
            {
                if (j == i + 1 || (i == 0 && j == n - 1)) continue;
                if (Cross(shape[i], shape[(i + 1) % n], shape[j], shape[(j + 1) % n])) return false;
            }
        return true;
    }

    static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float O(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
        float o1 = O(a, b, c), o2 = O(a, b, d), o3 = O(c, d, a), o4 = O(c, d, b);
        return o1 * o2 < 0f && o3 * o4 < 0f;
    }

    public static bool Inside(Vector2 p, Vector2[] shape)
    {
        var inside = false;
        for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
            if ((shape[i].y > p.y) != (shape[j].y > p.y) && p.x < (shape[j].x - shape[i].x) * (p.y - shape[i].y) / (shape[j].y - shape[i].y) + shape[i].x)
                inside = !inside;
        return inside;
    }

    public static float EdgeDistance(Vector2 p, Vector2[] shape)
    {
        var best = float.MaxValue;
        for (var i = 0; i < shape.Length; i++)
        {
            var a = shape[i];
            var ab = shape[(i + 1) % shape.Length] - a;
            var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            best = Mathf.Min(best, Vector2.Distance(p, a + ab * t));
        }
        return best;
    }

    // 2 つの多角形の頂点どうしの最短（重なっていれば 0）
    static float Gap(Vector2[] a, Vector2[] b)
    {
        foreach (var p in a) if (Inside(p, b)) return 0f;
        foreach (var p in b) if (Inside(p, a)) return 0f;
        var best = float.MaxValue;
        foreach (var p in a) best = Mathf.Min(best, EdgeDistance(p, b));
        return best;
    }

    // ArtSource/h2-sheet.html の陸地輪郭を地図面の座標（652×404）へ変換した値。HTML の変換（scale 0.8）と同じ式で作る。
    // ニエリ諸島だけは地図面の外の小図なので、元の座標のまま（描くときに枠へ合わせて拡縮する）。今の PNG の地図の絵（h2-map3-base）と同じ形
    public static readonly Layout Legacy = new Layout
    {
        IsLegacy = true,
        Shapes = new Dictionary<string, Vector2[][]>
        {
            { "kitaho", new[] { new[] { new Vector2(353.4f, 36f), new Vector2(381.4f, 24.8f), new Vector2(413.4f, 33.6f), new Vector2(433.4f, 24f), new Vector2(463f, 36.8f), new Vector2(478.2f, 52.8f), new Vector2(501.4f, 60.8f), new Vector2(487.8f, 104.8f), new Vector2(435.8f, 120.8f), new Vector2(383.8f, 112.8f), new Vector2(354.2f, 95.2f) } } },
            { "kirimo", new[] { new[] { new Vector2(501.4f, 60.8f), new Vector2(527.8f, 51.2f), new Vector2(541.4f, 70.4f), new Vector2(555.8f, 80f), new Vector2(547.8f, 99.2f), new Vector2(562.2f, 117.6f), new Vector2(553.4f, 141.6f), new Vector2(564.6f, 165.6f), new Vector2(549.4f, 184.8f), new Vector2(522.2f, 178.4f), new Vector2(509.4f, 158.4f), new Vector2(486.2f, 149.6f), new Vector2(462.2f, 144.8f), new Vector2(435.8f, 120.8f), new Vector2(487.8f, 104.8f) } } },
            { "seio", new[] { new[] { new Vector2(441.4f, 234.4f), new Vector2(470.2f, 221.6f), new Vector2(495.8f, 215.2f), new Vector2(513.4f, 228f), new Vector2(526.2f, 220f), new Vector2(544.6f, 235.2f), new Vector2(554.2f, 257.6f), new Vector2(547f, 277.6f), new Vector2(559.8f, 294.4f), new Vector2(543.8f, 315.2f), new Vector2(515.8f, 320.8f), new Vector2(495f, 336f), new Vector2(469.4f, 324.8f), new Vector2(440.6f, 326.4f), new Vector2(424.6f, 304f), new Vector2(415.8f, 264.8f) } } },
            { "towa", new[] { new[] { new Vector2(351.8f, 224f), new Vector2(391f, 227.2f), new Vector2(415.8f, 216f), new Vector2(441.4f, 234.4f), new Vector2(415.8f, 264.8f), new Vector2(424.6f, 304f), new Vector2(440.6f, 326.4f), new Vector2(413.4f, 336.8f), new Vector2(395f, 326.4f), new Vector2(371.8f, 336f), new Vector2(354.2f, 316.8f), new Vector2(330.2f, 309.6f), new Vector2(326.2f, 287.2f), new Vector2(304.6f, 272.8f), new Vector2(312.6f, 246.4f) } } },
            { "howa", new[] { new[] { new Vector2(291.8f, 120.8f), new Vector2(325.4f, 117.6f), new Vector2(354.2f, 95.2f), new Vector2(383.8f, 112.8f), new Vector2(395f, 148.8f), new Vector2(384.6f, 171.2f), new Vector2(406.2f, 196f), new Vector2(415.8f, 216f), new Vector2(391f, 227.2f), new Vector2(351.8f, 224f), new Vector2(312.6f, 246.4f), new Vector2(299f, 229.6f), new Vector2(283f, 236f), new Vector2(267.8f, 214.4f), new Vector2(274.2f, 190.4f), new Vector2(263f, 167.2f), new Vector2(274.2f, 144f) } } },
            { "sumie", new[] { new[] { new Vector2(291.8f, 120.8f), new Vector2(278.2f, 104.8f), new Vector2(289.4f, 85.6f), new Vector2(281.4f, 65.6f), new Vector2(304.6f, 56f), new Vector2(321.4f, 40f), new Vector2(343.8f, 48f), new Vector2(353.4f, 36f), new Vector2(354.2f, 95.2f), new Vector2(325.4f, 117.6f) } } },
            { "minato", new[] { new[] { new Vector2(77.4f, 283.2f), new Vector2(97.4f, 272.8f), new Vector2(119f, 282.4f), new Vector2(137.4f, 273.6f), new Vector2(163f, 285.6f), new Vector2(173.4f, 307.2f), new Vector2(156.6f, 324.8f), new Vector2(165.4f, 343.2f), new Vector2(140.6f, 352f), new Vector2(115f, 341.6f), new Vector2(96.6f, 352f), new Vector2(75.8f, 336.8f), new Vector2(59.8f, 332f), new Vector2(55f, 307.2f) } } },
            { "sango", new[] { new[] { new Vector2(163f, 285.6f), new Vector2(187.8f, 275.2f), new Vector2(207.8f, 284f), new Vector2(223.8f, 275.2f), new Vector2(240.6f, 290.4f), new Vector2(259f, 294.4f), new Vector2(267.8f, 315.2f), new Vector2(255f, 336f), new Vector2(234.2f, 333.6f), new Vector2(217.4f, 352f), new Vector2(192.6f, 344f), new Vector2(165.4f, 343.2f), new Vector2(156.6f, 324.8f), new Vector2(173.4f, 307.2f) } } },
            { "suzuna", new[]
                {
                    new[] { new Vector2(64f, 504f), new Vector2(75f, 501f), new Vector2(83f, 507f), new Vector2(79f, 517f), new Vector2(66f, 518f), new Vector2(61f, 511f) },
                    new[] { new Vector2(92f, 514f), new Vector2(101f, 511f), new Vector2(107f, 518f), new Vector2(104f, 526f), new Vector2(94f, 527f), new Vector2(89f, 521f) },
                    new[] { new Vector2(79f, 538f), new Vector2(89f, 533f), new Vector2(98f, 539f), new Vector2(94f, 549f), new Vector2(82f, 548f) },
                    new[] { new Vector2(49f, 529f), new Vector2(57f, 525f), new Vector2(64f, 532f), new Vector2(59f, 540f), new Vector2(49f, 538f) },
                    new[] { new Vector2(49f, 509f), new Vector2(54f, 506f), new Vector2(58f, 511f), new Vector2(55f, 516f), new Vector2(49f, 515f) }
                } }
        },
        TowerBase = new Dictionary<string, Vector2>
        {
            { "sumie", new Vector2(319.8f, 87.2f) },
            { "kitaho", new Vector2(433.4f, 80f) },
            { "kirimo", new Vector2(524.6f, 144f) },
            { "howa", new Vector2(353.4f, 190.4f) },
            { "towa", new Vector2(373.4f, 284.8f) },
            { "seio", new Vector2(495.8f, 269.6f) },
            { "minato", new Vector2(110.2f, 311.2f) },
            { "sango", new Vector2(213.4f, 315.2f) },
        },
        // 今の地図の絵（h2-map3-base.png）の本島の東の 2 つの位置と大きさ
        Islets = new[] { (new Vector2(589f, 121f), 9f), (new Vector2(584f, 148f), 7f) },
    };
}

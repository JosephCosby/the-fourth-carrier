using System;
using System.Collections.Generic;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;

// 人の絵の合成（Unity に依らない計算）。部品は今のラフ画から切り出した物（tools/face_tuner/export_parts.py）で、
// 組み合わせと部品ごとの位置・傾き・大きさ・重なり順は人が目で直した値（face-tuning.json の「良し」・manifest.json の combos）。
// 部品の変換と仕上げは tools/face_tuner/render.py と scratch/dec097/immersion/realistic/export.py の paper-plain と同じ。
// 画素は上から下へ並ぶ RGBA（非乗算）。重ねと縮小は乗算アルファで行い、結果を非乗算に戻す。
public static class FaceCore
{
    public const int Width = 488;
    public const int Height = 672;

    // 頭頂は alpha >= 128 が初めて現れる行。切り出しの中心はそこから 118 行下（make-person-art.py の face）
    private const byte HeadAlpha = 128;
    private const int CrownToCenter = 118;

    // 用途の切り出し（make-person-art.py の face の引数）。枠は USS が描くので、ここでは枠の無い切り出しだけ
    public static readonly FaceUse UseFace = new FaceUse(480, 0.249, 108, 124);
    public static readonly FaceUse UseDesk = new FaceUse(360, 0.45, 88, 88);
    public static readonly FaceUse UseHr = new FaceUse(330, 0.40, 128, 140);
    public static readonly FaceUse UsePortrait = new FaceUse(380, 0.40, 160, 180);
    public static readonly FaceUse UseRules = new FaceUse(340, 0.40, 72, 80);
    public static readonly FaceUse UseBoardPortrait = new FaceUse(340, 0.42, 64, 64);
    public static readonly FaceUse UseBust = new FaceUse(460, 0.40, 320, 320);

    // 紙の絵（hi__sketch）の大きさ。全体の絵を縮めて作る。人事の紙の表示幅 286 が最大
    public const int SketchOutW = 286;
    public const int SketchOutH = 394;

    // 部品の回転・拡縮の中心（render.py の UNITS と同じ）
    private static readonly Dictionary<string, (string Part, string Transform, double Cx, double Cy)> Units =
        new Dictionary<string, (string, string, double, double)>(StringComparer.Ordinal)
        {
            ["hairBack"] = ("hair-back", "hair", 244, 210),
            ["body"] = ("body", "body", 244, 540),
            ["neck"] = ("neck", "neck", 244, 340),
            ["face"] = ("face", "face", 244, 250),
            ["hairFront"] = ("hair-front", "hair", 244, 210),
            ["glasses"] = ("glasses", "glasses", 244, 240),
        };

    // 仕上げ（export.py の paper-plain）: 0.9 倍・横は中央・下を揃え、外形の内側を紙の色で裏打ちする
    private const double PaperScale = 0.9;
    private const byte OutlineAlpha = 12;
    private static readonly byte[] Paper = { 247, 242, 230 };

    private const double DefaultGlassRate = 0.3;

    public static string BandOf(bool female, int low, int high)
    {
        return (female ? "F " : "M ") + low.ToString(CultureInfo.InvariantCulture) + "-" + high.ToString(CultureInfo.InvariantCulture);
    }

    // 名簿を読んだ後に 1 回だけ通す。組が指す元・部品の無さは読み込みで止める
    public static void Validate(FaceManifest m, Func<string, bool> hasPart)
    {
        if (m.schema != 2) throw Fail(L.F("顔の名簿の版が違う: {0}", m.schema));
        var sources = new HashSet<string>(StringComparer.Ordinal);
        foreach (var s in Items(m.sources))
            if (!sources.Add(s.id)) throw Fail(L.F("元の鍵が重なる: {0}", s.id));
        var parts = new HashSet<string>(StringComparer.Ordinal);
        foreach (var p in Items(m.parts))
        {
            if (!parts.Add(p.name)) throw Fail(L.F("部品の名が重なる: {0}", p.name));
            if (p.w <= 0 || p.h <= 0 || p.x < 0 || p.y < 0 || p.x + p.w > Width || p.y + p.h > Height) throw Fail(L.F("部品の範囲が絵の外: {0}", p.name));
            if (!hasPart(p.name)) throw Fail(L.F("名簿が指す部品が Resources に無い: {0}", p.name));
        }
        var keys = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in Items(m.combos))
        {
            if (!keys.Add(c.key)) throw Fail(L.F("組の鍵が重なる: {0}", c.key));
            foreach (var id in new[] { c.hair, c.face, c.body })
                if (!sources.Contains(id)) throw Fail(L.F("組 {0} の元が名簿に無い: {1}", c.key, id));
            if (!string.IsNullOrEmpty(c.glasses) && !sources.Contains(c.glasses)) throw Fail(L.F("組 {0} の眼鏡の元が名簿に無い: {1}", c.key, c.glasses));
            var order = Items(c.order);
            foreach (var unit in order)
                if (!Units.ContainsKey(unit)) throw Fail(L.F("組 {0} の重なりに未知の部品: {1}", c.key, unit));
            if (new HashSet<string>(order, StringComparer.Ordinal).Count != order.Length) throw Fail(L.F("組 {0} の重なりに同じ部品が 2 つ", c.key));
            if (!parts.Contains("face-" + c.face)) throw Fail(L.F("組 {0} の顔の部品が無い", c.key));
            // 首と服は服の元から取る（ComposePlain）。首の部品が無いと首の無い絵になった（来客の服 13・14・75b06bdc の一言）
            if (System.Array.IndexOf(order, "neck") >= 0 && !parts.Contains("neck-" + c.body)) throw Fail(L.F("組 {0} の首の部品が無い: neck-{1}", c.key, c.body));
            if (!parts.Contains("body-" + c.body)) throw Fail(L.F("組 {0} の服の部品が無い: body-{1}", c.key, c.body));
        }
    }

    // 席ごとに、性別が同じで年代が席の年齢の範囲に重なる組を、同じ遊びで重ねずに 1 組ずつ配る。
    // 選ぶ順: 候補の少ない席から（同じ人物 ID の順）。席の中では、まだ使っていない顔の元・眼鏡の有無が種の引きと合う・SHA-256 の値が小さい順。
    // 候補が尽きた席があれば例外（その遊びの間は今の 1 枚絵に戻す）。
    // extras（中途採用の候補の市場の席）は seats を配り終えてから配り、尽きた帯では使った組を使い回す
    // （市場の席 30 を seats に混ぜると帯 M 53-53 の 12 組が尽き、全員が今の 1 枚絵に戻った。seats の配りは extras の有無で変わらない）
    // after は extras を配り終えてから配る組（来客の席。足しても市場の席の顔が変わらないように・visit の review.md P1）
    public static Dictionary<string, FaceAppearance> Assign(long seed, IList<FaceSeat> seats, FaceManifest m, IList<FaceSeat> extras = null, IList<FaceSeat> after = null)
    {
        var seedText = Text(seed);
        var sources = new Dictionary<string, FaceSource>(StringComparer.Ordinal);
        foreach (var s in Items(m.sources)) sources[s.id] = s;
        var candidates = new Dictionary<FaceSeat, List<FaceCombo>>();
        var all = new List<FaceSeat>(seats);
        if (extras != null) all.AddRange(extras);
        if (after != null) all.AddRange(after);
        foreach (var seat in all)
        {
            var list = new List<FaceCombo>();
            foreach (var c in Items(m.combos))
            {
                var face = sources[c.face];
                if (Fits(seat, face, c)) list.Add(c);
            }
            candidates[seat] = list;
        }
        // 組ごとに配った回数。使い回しの段では回数の少ない組から選ぶ（同じ年度の候補どうしが同じ顔に並ばないように）
        var usedCombos = new Dictionary<string, int>(StringComparer.Ordinal);
        var usedFaces = new HashSet<string>(StringComparer.Ordinal);
        var result = new Dictionary<string, FaceAppearance>(StringComparer.Ordinal);
        Deal(seats, false);
        if (extras != null) Deal(extras, true);
        if (after != null) Deal(after, true);
        return result;

        void Deal(IList<FaceSeat> group, bool reuse)
        {
            var order = new List<FaceSeat>(group);
            order.Sort((p, q) =>
            {
                var byCount = candidates[p].Count.CompareTo(candidates[q].Count);
                return byCount != 0 ? byCount : string.CompareOrdinal(p.PersonId, q.PersonId);
            });
            foreach (var seat in order)
            {
                if (result.ContainsKey(seat.Key)) throw Fail(L.F("席の鍵が重なる: {0}", seat.Key));
                var wantGlasses = Unit(Digest("glasses-v2|" + seedText + "|" + seat.Band + "|" + seat.PersonId), 0) < RateOf(m, seat.Band);
                FaceCombo best = null;
                var bestRank = 0;
                byte[] bestDigest = null;
                foreach (var c in candidates[seat])
                {
                    usedCombos.TryGetValue(c.key, out var times);
                    if (times > 0 && !reuse) continue;
                    var rank = times * 4 + (usedFaces.Contains(c.face) ? 2 : 0) + (string.IsNullOrEmpty(c.glasses) == wantGlasses ? 1 : 0);
                    var digest = Digest("face-v2|" + seedText + "|" + seat.PersonId + "|" + c.key);
                    if (best == null || rank < bestRank || (rank == bestRank && Compare(digest, bestDigest) < 0))
                    {
                        best = c;
                        bestRank = rank;
                        bestDigest = digest;
                    }
                }
                if (best == null)
                {
                    // 市場の席は候補 0 でも表全体を止めない（77 席の絵まで今の 1 枚絵に戻さない）
                    if (reuse) continue;
                    throw Fail(L.F("容量不足: 帯 {0} の席 {1} に配る組が残っていない（候補 {2} 組）", seat.Band, seat.Key, candidates[seat].Count));
                }
                usedCombos[best.key] = usedCombos.TryGetValue(best.key, out var n) ? n + 1 : 1;
                usedFaces.Add(best.face);
                result[seat.Key] = new FaceAppearance { Key = seat.Key, PersonId = seat.PersonId, Band = seat.Band, Combo = best };
            }
        }
    }

    // 帯ごとに、配れる候補の組の数（検査が不足を数える）
    public static int CandidateCount(FaceSeat seat, FaceManifest m)
    {
        var sources = new Dictionary<string, FaceSource>(StringComparer.Ordinal);
        foreach (var s in Items(m.sources)) sources[s.id] = s;
        var n = 0;
        foreach (var c in Items(m.combos))
        {
            var face = sources[c.face];
            if (Fits(seat, face, c)) n++;
        }
        return n;
    }

    private static bool Fits(FaceSeat seat, FaceSource face, FaceCombo c) =>
        face.female == seat.Female && face.decade <= seat.AgeHigh && face.decade + 9 >= seat.AgeLow && OutfitFits(seat.Outfit, c.body);

    // 銀行の担当・取引先の担当は専用の服だけ、営業の執行役員は背広だけ、ほかの人は専用の服を着ない
    public static bool OutfitFits(FaceOutfit outfit, string body) => outfit switch
    {
        FaceOutfit.Formal => FormalBodies.Contains(body),
        FaceOutfit.Bank => BankBodies.Contains(body),
        FaceOutfit.Client => ClientBodies.Contains(body),
        _ => !BankBodies.Contains(body) && !ClientBodies.Contains(body),
    };

    // 来客の専用の服（画像生成の銀行員・取引先の営業の下絵を手本に Astra が描いた服の部品・scratch/cinema/visitor-parts・75b06bdc「銀行の担当は別で組み合わせを作れ」）
    public static readonly HashSet<string> BankBodies = new HashSet<string>(StringComparer.Ordinal) { "13-1", "13-2" };
    public static readonly HashSet<string> ClientBodies = new HashSet<string>(StringComparer.Ordinal) { "14-1", "14-2" };

    // 背広（男はネクタイつき・女はブラウスに背広）の胴の部品。営業の執行役員はここからだけ選ぶ（営業がオフィスカジュアルは変・657ea8c8）。
    // 仕分けは scratch/cinema/attire の一覧（46 種）を見て付けた。部品を足したらここも見直す
    public static readonly HashSet<string> FormalBodies = new HashSet<string>(StringComparer.Ordinal)
    {
        "01-1", "01-2", "01-4", "02-1", "02-2", "02-4", "04-1", "04-3", "06-1", "06-2", "08-1", "08-2", "08-5", "10-1", "10-4",
        "03-1", "03-2", "03-3", "05-2", "05-4", "07-3", "09-4", "12-1", "12-4",
    };

    private static double RateOf(FaceManifest m, string band)
    {
        foreach (var rate in Items(m.glassRates)) if (rate.band == band) return rate.rate;
        return DefaultGlassRate;
    }

    // 組を重ねただけの絵（488×672・仕上げ無し）。part は部品の名から（切り出した RGBA・幅・高さ）を返す
    public static byte[] ComposePlain(FaceManifest m, FaceCombo c, Func<string, (byte[] Rgba, int W, int H)> part)
    {
        var info = new Dictionary<string, FacePart>(StringComparer.Ordinal);
        foreach (var p in Items(m.parts)) info[p.name] = p;
        var canvas = PooledCanvas();
        foreach (var unit in Items(c.order))
        {
            var u = Units[unit];
            var source = unit == "hairBack" || unit == "hairFront" ? c.hair : unit == "face" ? c.face : unit == "glasses" ? c.glasses : c.body;
            if (string.IsNullOrEmpty(source)) continue;
            var name = u.Part + "-" + source;
            if (!info.TryGetValue(name, out var where)) continue;
            var pixels = part(name);
            if (pixels.W != where.w || pixels.H != where.h) throw Fail(L.F("部品の大きさが名簿と違う: {0}", name));
            DrawTransformed(canvas, pixels.Rgba, where, TransformOf(c, u.Transform), u.Cx, u.Cy);
        }
        return Flatten(canvas);
    }

    // ゲームの絵（paper-plain の仕上げ後・488×672）
    public static byte[] Compose(FaceManifest m, FaceCombo c, Func<string, (byte[] Rgba, int W, int H)> part) => Finish(ComposePlain(m, c, part));

    private static FaceTransform TransformOf(FaceCombo c, string which)
    {
        switch (which)
        {
            case "hair": return c.hair_t ?? FaceTransform.Identity;
            case "face": return c.face_t ?? FaceTransform.Identity;
            case "neck": return c.neck_t ?? FaceTransform.Identity;
            case "body": return c.body_t ?? FaceTransform.Identity;
            default: return c.glasses_t ?? FaceTransform.Identity;
        }
    }

    // SVG の translate(dx dy) translate(cx cy) rotate(rot) scale(s) translate(-cx -cy) を、行き先の画素から逆にたどって双一次で取る（乗算アルファ）
    private static void DrawTransformed(float[] canvas, byte[] rgba, FacePart where, FaceTransform t, double cx, double cy)
    {
        var rad = t.rot * Math.PI / 180;
        var cos = Math.Cos(rad);
        var sin = Math.Sin(rad);
        var scale = t.scale == 0 ? 1 : t.scale;
        // 部品の四隅を行き先へ写して、触る範囲を決める
        double minX = double.MaxValue, minY = double.MaxValue, maxX = double.MinValue, maxY = double.MinValue;
        foreach (var (px, py) in new[] { (where.x, where.y), (where.x + where.w, where.y), (where.x, where.y + where.h), (where.x + where.w, where.y + where.h) })
        {
            var qx = (px - cx) * scale;
            var qy = (py - cy) * scale;
            var X = qx * cos - qy * sin + cx + t.dx;
            var Y = qx * sin + qy * cos + cy + t.dy;
            minX = Math.Min(minX, X);
            minY = Math.Min(minY, Y);
            maxX = Math.Max(maxX, X);
            maxY = Math.Max(maxY, Y);
        }
        var x0 = Math.Max(0, (int)Math.Floor(minX) - 1);
        var y0 = Math.Max(0, (int)Math.Floor(minY) - 1);
        var x1 = Math.Min(Width - 1, (int)Math.Ceiling(maxX) + 1);
        var y1 = Math.Min(Height - 1, (int)Math.Ceiling(maxY) + 1);
        var identity = t.rot == 0 && scale == 1 && t.dx == Math.Floor(t.dx) && t.dy == Math.Floor(t.dy);
        for (var y = y0; y <= y1; y++)
            for (var x = x0; x <= x1; x++)
            {
                double r, g, b, a;
                if (identity)
                {
                    var sx = x - (int)t.dx - where.x;
                    var sy = y - (int)t.dy - where.y;
                    if (sx < 0 || sy < 0 || sx >= where.w || sy >= where.h) continue;
                    var i = (sy * where.w + sx) * 4;
                    a = rgba[i + 3] / 255.0;
                    if (a == 0) continue;
                    r = rgba[i] / 255.0 * a;
                    g = rgba[i + 1] / 255.0 * a;
                    b = rgba[i + 2] / 255.0 * a;
                }
                else
                {
                    // 画素の中心を元の座標へ戻す: 平行移動を外し、中心の周りで逆に回して縮める
                    var qx = x + 0.5 - t.dx - cx;
                    var qy = y + 0.5 - t.dy - cy;
                    var ux = (qx * cos + qy * sin) / scale + cx - where.x - 0.5;
                    var uy = (-qx * sin + qy * cos) / scale + cy - where.y - 0.5;
                    Sample(rgba, where.w, where.h, ux, uy, out r, out g, out b, out a);
                    if (a <= 0) continue;
                }
                var o = (y * Width + x) * 4;
                var inverse = 1 - a;
                canvas[o] = (float)(r + canvas[o] * inverse);
                canvas[o + 1] = (float)(g + canvas[o + 1] * inverse);
                canvas[o + 2] = (float)(b + canvas[o + 2] * inverse);
                canvas[o + 3] = (float)(a + canvas[o + 3] * inverse);
            }
    }

    // 双一次（乗算アルファ）。範囲の外は透明
    private static void Sample(byte[] rgba, int w, int h, double ux, double uy, out double r, out double g, out double b, out double a)
    {
        r = g = b = a = 0;
        var ix = (int)Math.Floor(ux);
        var iy = (int)Math.Floor(uy);
        var fx = ux - ix;
        var fy = uy - iy;
        for (var dy = 0; dy <= 1; dy++)
            for (var dx = 0; dx <= 1; dx++)
            {
                var sx = ix + dx;
                var sy = iy + dy;
                if (sx < 0 || sy < 0 || sx >= w || sy >= h) continue;
                var k = (dx == 0 ? 1 - fx : fx) * (dy == 0 ? 1 - fy : fy);
                if (k == 0) continue;
                var i = (sy * w + sx) * 4;
                var sa = rgba[i + 3] / 255.0;
                r += rgba[i] / 255.0 * sa * k;
                g += rgba[i + 1] / 255.0 * sa * k;
                b += rgba[i + 2] / 255.0 * sa * k;
                a += sa * k;
            }
    }

    // export.py の paper-plain: 0.9 倍（Lanczos）で下揃え・横は中央に置き、外形の内側を紙の色で裏打ちして、その上に人を重ねる
    public static byte[] Finish(byte[] full)
    {
        var fw = Round(Width * PaperScale);
        var fh = Round(Height * PaperScale);
        var small = Resample(full, Width, Height, fw, fh);
        var placed = new byte[Width * Height * 4];
        var ox = (Width - fw) / 2;
        var oy = Height - fh;
        for (var y = 0; y < fh; y++) Array.Copy(small, y * fw * 4, placed, ((oy + y) * Width + ox) * 4, fw * 4);
        var inside = MinFilter(OutlineSolid(placed), 3);
        var result = new byte[placed.Length];
        for (var i = 0; i < Width * Height; i++)
        {
            var o = i * 4;
            var ba = inside[i] / 255.0;
            var fa = placed[o + 3] / 255.0;
            var outA = fa + ba * (1 - fa);
            if (outA <= 0) continue;
            for (var c = 0; c < 3; c++)
                result[o + c] = To8((placed[o + c] / 255.0 * fa + Paper[c] / 255.0 * ba * (1 - fa)) / outA);
            result[o + 3] = To8(outA);
        }
        return result;
    }

    // 外形: 薄い塗りも拾い（alpha > 12）、線の隙間を閉じてから（9×9 の最大→最小）、外から届かない穴を埋める
    private static byte[] OutlineSolid(byte[] rgba)
    {
        var m = new byte[Width * Height];
        for (var i = 0; i < m.Length; i++) m[i] = rgba[i * 4 + 3] > OutlineAlpha ? (byte)255 : (byte)0;
        m = MinFilter(MaxFilter(m, 9), 9);
        var outside = new bool[m.Length];
        var stack = new Stack<int>();
        void Seed(int x, int y)
        {
            var i = y * Width + x;
            if (m[i] == 0 && !outside[i])
            {
                outside[i] = true;
                stack.Push(i);
            }
        }
        for (var x = 0; x < Width; x += 8) Seed(x, 0);
        for (var y = 0; y < Height; y += 8)
        {
            Seed(0, y);
            Seed(Width - 1, y);
        }
        while (stack.Count > 0)
        {
            var i = stack.Pop();
            var x = i % Width;
            var y = i / Width;
            if (x > 0) Seed(x - 1, y);
            if (x < Width - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < Height - 1) Seed(x, y + 1);
        }
        var solid = new byte[m.Length];
        for (var i = 0; i < m.Length; i++) solid[i] = outside[i] ? (byte)0 : (byte)255;
        return solid;
    }

    private static byte[] MaxFilter(byte[] m, int size) => Rank(m, size, true);

    private static byte[] MinFilter(byte[] m, int size) => Rank(m, size, false);

    // 0/255 の輪郭マスクでは、窓に 255（最大）か 0（最小）が一つでもあればその値になる。
    // 窓の端で出入りする画素だけ数える。画像の端では窓を切り詰める。
    private static byte[] Rank(byte[] m, int size, bool max)
    {
        var mid = new byte[m.Length];
        var output = new byte[m.Length];
        var sought = max ? (byte)255 : (byte)0;
        var other = max ? (byte)0 : (byte)255;
        var radius = size / 2;
        Slide(m, mid, Width, Height, 1, Width);
        Slide(mid, output, Height, Width, Width, 1);
        return output;

        void Slide(byte[] source, byte[] destination, int length, int lines, int step, int advance)
        {
            for (var line = 0; line < lines; line++)
            {
                var start = line * advance;
                var matches = 0;
                for (var offset = 0; offset <= Math.Min(radius, length - 1); offset++)
                    if (source[start + offset * step] == sought) matches++;
                for (var offset = 0; offset < length; offset++)
                {
                    destination[start + offset * step] = matches > 0 ? sought : other;
                    var leaving = offset - radius;
                    var entering = offset + radius + 1;
                    if (leaving >= 0 && source[start + leaving * step] == sought) matches--;
                    if (entering < length && source[start + entering * step] == sought) matches++;
                }
            }
        }
    }

    // 層は下から 1 枚ずつ重ねる（乗算アルファ・float）。canvas は Width×Height×4 の乗算済みの色と alpha
    public static float[] NewCanvas() => new float[Width * Height * 4];

    // 合成の一時の器は使い回す。WebGL の GC はフレームの終わりにしか回らず、1 人ごとに数 MB〜十数 MB を捨てると 1 フレームに数人組むだけでヒープが伸びきる（ur87 の OOM）
    [ThreadStatic] private static float[] _canvas;
    [ThreadStatic] private static double[] _mid;
    [ThreadStatic] private static double[] _out;

    private static float[] PooledCanvas()
    {
        _canvas ??= NewCanvas();
        Array.Clear(_canvas, 0, _canvas.Length);
        return _canvas;
    }

    // 中身は呼んだ側がすべて書く（消さない）
    private static double[] Pooled(ref double[] buffer, int length)
    {
        if (buffer == null || buffer.Length < length) buffer = new double[length];
        return buffer;
    }

    public static byte[] Flatten(float[] canvas)
    {
        var rgba = new byte[canvas.Length];
        for (var i = 0; i < canvas.Length; i += 4)
        {
            var a = canvas[i + 3];
            if (a <= 0) continue;
            rgba[i] = To8(canvas[i] / a);
            rgba[i + 1] = To8(canvas[i + 1] / a);
            rgba[i + 2] = To8(canvas[i + 2] / a);
            rgba[i + 3] = To8(a);
        }
        return rgba;
    }

    // make-person-art.py の face と同じ式。頭頂 T・中心 C=T+118・切り出し幅 W・高さ H=W×出力高/出力幅。
    // 四辺は偶数丸め。枠の外は透明。縮小は Lanczos3（Pillow の順: 水平→垂直・乗算アルファ）
    public static byte[] Crop(byte[] full, FaceUse use) => CropAt(full, HeadTopRow(full), use);

    // 頭頂の行を外から渡す（紙の縁を付けた絵は縁の分だけ頭頂が上がるので、縁の前の絵の行で切る）
    public static byte[] CropAt(byte[] full, int headTop, FaceUse use)
    {
        var center = headTop + CrownToCenter;
        var cropHeight = use.CropWidth * use.OutH / use.OutW;
        var left = Width / 2.0 - use.CropWidth / 2.0;
        var top = center - use.HeadFraction * cropHeight;
        var x0 = Round(left);
        var y0 = Round(top);
        var bw = Round(left + use.CropWidth) - x0;
        var bh = Round(top + cropHeight) - y0;
        var region = new byte[bw * bh * 4];
        for (var y = 0; y < bh; y++)
        {
            var sy = y0 + y;
            if (sy < 0 || sy >= Height) continue;
            for (var x = 0; x < bw; x++)
            {
                var sx = x0 + x;
                if (sx < 0 || sx >= Width) continue;
                Array.Copy(full, (sy * Width + sx) * 4, region, (y * bw + x) * 4, 4);
            }
        }
        return Resample(region, bw, bh, use.OutW, use.OutH);
    }

    // 全体の絵を切らずに大きさだけ変える（紙の絵の大きさ）
    public static byte[] Fit(byte[] full, int outW, int outH) => Resample(full, Width, Height, outW, outH);

    public static int HeadTopRow(byte[] rgba)
    {
        for (var y = 0; y < Height; y++)
            for (var x = 0; x < Width; x++)
                if (rgba[(y * Width + x) * 4 + 3] >= HeadAlpha) return y;
        throw Fail(L.T("頭頂が無い（alpha が 128 以上の行が無い）"));
    }

    private static byte[] Resample(byte[] src, int sw, int sh, int dw, int dh)
    {
        Taps(sw, dw, out var hMin, out var hWeights);
        Taps(sh, dh, out var vMin, out var vWeights);
        var mid = Pooled(ref _mid, dw * sh * 4);
        for (var y = 0; y < sh; y++)
            for (var x = 0; x < dw; x++)
            {
                var weights = hWeights[x];
                var first = hMin[x];
                double r = 0, g = 0, b = 0, a = 0;
                for (var j = 0; j < weights.Length; j++)
                {
                    var i = (y * sw + first + j) * 4;
                    var sa = src[i + 3] / 255.0;
                    var k = weights[j];
                    r += src[i] / 255.0 * sa * k;
                    g += src[i + 1] / 255.0 * sa * k;
                    b += src[i + 2] / 255.0 * sa * k;
                    a += sa * k;
                }
                var o = (y * dw + x) * 4;
                mid[o] = Clamp01(r);
                mid[o + 1] = Clamp01(g);
                mid[o + 2] = Clamp01(b);
                mid[o + 3] = Clamp01(a);
            }
        var outp = Pooled(ref _out, dw * dh * 4);
        for (var y = 0; y < dh; y++)
            for (var x = 0; x < dw; x++)
            {
                var weights = vWeights[y];
                var first = vMin[y];
                double r = 0, g = 0, b = 0, a = 0;
                for (var j = 0; j < weights.Length; j++)
                {
                    var i = ((first + j) * dw + x) * 4;
                    var k = weights[j];
                    r += mid[i] * k;
                    g += mid[i + 1] * k;
                    b += mid[i + 2] * k;
                    a += mid[i + 3] * k;
                }
                var o = (y * dw + x) * 4;
                outp[o] = Clamp01(r);
                outp[o + 1] = Clamp01(g);
                outp[o + 2] = Clamp01(b);
                outp[o + 3] = Clamp01(a);
            }
        return Unpremultiply(outp, dw * dh * 4);
    }

    private static void Taps(int inSize, int outSize, out int[] first, out double[][] weights)
    {
        var scale = inSize / (double)outSize;
        var filterScale = Math.Max(scale, 1.0);
        var support = 3.0 * filterScale;
        first = new int[outSize];
        weights = new double[outSize][];
        for (var x = 0; x < outSize; x++)
        {
            var center = (x + 0.5) * scale;
            var min = Math.Max((int)(center - support + 0.5), 0);
            var count = Math.Min((int)(center + support + 0.5), inSize) - min;
            var w = new double[count];
            double sum = 0;
            for (var j = 0; j < count; j++)
            {
                w[j] = Lanczos3((j + min - center + 0.5) / filterScale);
                sum += w[j];
            }
            for (var j = 0; j < count; j++) w[j] /= sum;
            first[x] = min;
            weights[x] = w;
        }
    }

    private static double Lanczos3(double x)
    {
        x = Math.Abs(x);
        return x < 3 ? Sinc(x) * Sinc(x / 3) : 0;
    }

    private static double Sinc(double x) => x == 0 ? 1 : Math.Sin(Math.PI * x) / (Math.PI * x);

    private static byte[] Unpremultiply(double[] pm, int length)
    {
        var rgba = new byte[length];
        for (var i = 0; i < length; i += 4)
        {
            var a = pm[i + 3];
            if (a <= 0) continue;
            rgba[i] = To8(pm[i] / a);
            rgba[i + 1] = To8(pm[i + 1] / a);
            rgba[i + 2] = To8(pm[i + 2] / a);
            rgba[i + 3] = To8(a);
        }
        return rgba;
    }

    private static byte To8(double unit) => (byte)Math.Round(Math.Min(Math.Max(unit * 255, 0), 255), MidpointRounding.ToEven);

    private static double Clamp01(double v) => v < 0 ? 0 : v > 1 ? 1 : v;

    private static int Round(double v) => (int)Math.Round(v, MidpointRounding.ToEven);

    private static T[] Items<T>(T[] items) => items ?? Array.Empty<T>();

    private static double Unit(byte[] d, int at)
    {
        var word = ((uint)d[at] << 24) | ((uint)d[at + 1] << 16) | ((uint)d[at + 2] << 8) | d[at + 3];
        return word / 4294967296.0;
    }

    private static byte[] Digest(string text)
    {
        using (var sha = SHA256.Create()) return sha.ComputeHash(Encoding.UTF8.GetBytes(text));
    }

    private static int Compare(byte[] a, byte[] b)
    {
        for (var i = 0; i < a.Length; i++)
            if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
        return 0;
    }

    private static string Text(long value) => value.ToString(CultureInfo.InvariantCulture);

    private static Exception Fail(string message) => new InvalidOperationException("FaceCore: " + message);
}

// 以下は JsonUtility が読む名簿の形（public の字段と配列だけ・tools/face_tuner/export_parts.py が書く）
[Serializable]
public sealed class FacePart
{
    public string name;
    public int x;
    public int y;
    public int w;
    public int h;
}

[Serializable]
public sealed class FaceSource
{
    public string id;
    public bool female;
    public int decade;
}

[Serializable]
public sealed class FaceTransform
{
    public double dx;
    public double dy;
    public double rot;
    public double scale = 1;

    public static readonly FaceTransform Identity = new FaceTransform();
}

[Serializable]
public sealed class FaceCombo
{
    public string key;
    public string hair;
    public string face;
    public string body;
    public string glasses;
    public string[] order;
    public FaceTransform hair_t;
    public FaceTransform face_t;
    public FaceTransform neck_t;
    public FaceTransform body_t;
    public FaceTransform glasses_t;
}

[Serializable]
public sealed class GlassRate
{
    public string band;
    public double rate;
}

[Serializable]
public sealed class FaceManifest
{
    public int schema;
    public FacePart[] parts;
    public FaceSource[] sources;
    public FaceCombo[] combos;
    public GlassRate[] glassRates;
}

// 席が着る服の組（FaceCore.OutfitFits）
public enum FaceOutfit { Any, Formal, Bank, Client }

public sealed class FaceSeat
{
    public readonly string Key;
    public readonly string PersonId;
    public readonly bool Female;
    public readonly int AgeLow;
    public readonly int AgeHigh;
    public readonly string Band;
    public readonly FaceOutfit Outfit;

    public FaceSeat(string key, string personId, bool female, int ageLow, int ageHigh, FaceOutfit outfit = FaceOutfit.Any)
    {
        Outfit = outfit;
        Key = key;
        PersonId = personId;
        Female = female;
        AgeLow = ageLow;
        AgeHigh = ageHigh;
        Band = FaceCore.BandOf(female, ageLow, ageHigh);
    }
}

public sealed class FaceAppearance
{
    public string Key;
    public string PersonId;
    public string Band;
    public FaceCombo Combo;
}

public sealed class FaceUse
{
    public readonly double CropWidth;
    public readonly double HeadFraction;
    public readonly int OutW;
    public readonly int OutH;

    public FaceUse(double cropWidth, double headFraction, int outW, int outH)
    {
        CropWidth = cropWidth;
        HeadFraction = headFraction;
        OutW = outW;
        OutH = outH;
    }
}

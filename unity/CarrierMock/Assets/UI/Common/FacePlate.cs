using System;
using System.Collections.Generic;

// 3D の部屋の人の切り絵の板（488×932）を、組んだ絵（FaceCore.Compose の仕上げ後・488×672）から作る計算（Unity に依らない）。
// ArtSource/make-person-art.py の plate と同じ順序・定数: 色 Y（HSV の S×1.3・V を V_LUT）→ 紙の縁と影（paper_sticker）→ 頭 1.1 倍（bighead・支点は CHIN+14）
// → 下の延長と CHIN_ROW に揃えた切り出し → 明るさ 0.95。画素は上から下へ並ぶ RGBA（非乗算）。
// PIL との差: Gaussian は PIL の 3 回の箱ぼかしでなく本物の正規分布の核（端は端の値で延ばす）、HSV は Pillow の変換式を写した。差は FaceCompositorCheck が数字で示す。
public static class FacePlate
{
    public const int Width = 488;
    public const int SrcHeight = 672;
    public const int ChinRow = 470;
    public const int Below = 462;
    public const int Height = ChinRow + Below;

    private const double HeadScale = 1.1;
    private const int EdgePx = 15;
    private const int EdgeRamp = 60;
    private const float Bright = 0.95f;
    private static readonly byte[] Paper = { 247, 242, 230 };
    private static readonly byte[] VLut = BuildLut();

    // mouthTops は名簿の sources の id → mouthTop（FaceSource は mouthTop を持たないので FaceArt が別に読む）
    // CHIN（上唇の上縁の行）。名簿の mouthTop（元の 488×672 の座標）を、組の face_t（中心 244,250・x は中心の列）で写し、
    // 仕上げ（0.9 倍・下揃え: y' = 67 + 0.9 y）で写した行
    public static int ChinOf(IDictionary<string, int> mouthTops, FaceCombo combo)
    {
        if (!mouthTops.TryGetValue(combo.face ?? string.Empty, out var mouthTop)) throw new InvalidOperationException("FacePlate: 名簿に顔の元の mouthTop が無い: " + combo.face);
        var t = combo.face_t ?? FaceTransform.Identity;
        var scale = t.scale == 0 ? 1 : t.scale;
        var y = (mouthTop - 250) * scale * Math.Cos(t.rot * Math.PI / 180) + 250 + t.dy;
        return (int)Math.Round(67 + 0.9 * y, MidpointRounding.ToEven);
    }

    // finish は 488×672 の RGBA（FaceCore.Compose の結果）。返すのは 488×932 の RGBA
    public static byte[] Make(byte[] finish, int chin)
    {
        if (finish.Length != Width * SrcHeight * 4) throw new InvalidOperationException("FacePlate: 絵の大きさが 488×672 ではない");
        var anchor = chin + 14;
        var edged = PaperSticker(ColorY(finish));
        var big = BigHead(edged, anchor, out var extra);
        var h = SrcHeight + extra;
        var chinOut = (int)Math.Round(anchor - (anchor - chin) * HeadScale + extra, MidpointRounding.ToEven);
        var extRows = Below - (h - chinOut) + 120;
        var full = new byte[(h - 120 + extRows) * Width * 4];
        Array.Copy(big, full, (h - 120) * Width * 4);
        for (var k = 0; k < extRows; k++)
        {
            var yy = extRows == 1 ? 0 : (int)(k * 119.0 / (extRows - 1));
            var rowStart = (h - 120 + yy) * Width * 4;
            var s = 1.0f - 0.10f * k / extRows;
            var outStart = (h - 120 + k) * Width * 4;
            for (var x = 0; x < Width; x++)
            {
                var sx = Width / 2.0f + (x - Width / 2.0f) / s;
                if (sx < 0 || sx > Width - 1) continue;
                var x0 = Math.Min(Math.Max((int)Math.Floor(sx), 0), Width - 2);
                var f = Math.Min(Math.Max(sx - x0, 0f), 1f);
                for (var c = 0; c < 4; c++)
                {
                    var v = big[rowStart + x0 * 4 + c] * (1 - f) + big[rowStart + (x0 + 1) * 4 + c] * f;
                    full[outStart + x * 4 + c] = (byte)Math.Min(Math.Max(v, 0f), 255f);
                }
            }
        }
        var top = chinOut - ChinRow;
        var plate = new byte[Width * Height * 4];
        for (var y = 0; y < Height; y++)
        {
            var sy = y + top;
            if (sy < 0 || sy * Width * 4 >= full.Length) continue;
            Array.Copy(full, sy * Width * 4, plate, y * Width * 4, Width * 4);
        }
        for (var i = 0; i < plate.Length; i += 4)
            for (var c = 0; c < 3; c++)
                plate[i + c] = (byte)Math.Min(Math.Max(Math.Round(plate[i + c] * Bright, MidpointRounding.ToEven), 0), 255);
        return plate;
    }

    private static byte[] BuildLut()
    {
        int[] vin = { 0, 60, 72, 84, 96, 108, 120, 132, 144, 156, 168, 180, 192, 204, 216, 228, 240, 255 };
        int[] vout = { 0, 60, 72, 84, 94, 101, 108, 116, 127, 138, 149, 162, 174, 188, 202, 217, 233, 255 };
        var lut = new byte[256];
        for (var i = 0; i < 256; i++)
        {
            var seg = 0;
            while (seg < vin.Length - 2 && i > vin[seg + 1]) seg++;
            var f = (i - vin[seg]) / (double)(vin[seg + 1] - vin[seg]);
            lut[i] = (byte)Math.Min(Math.Max(Math.Round(vout[seg] + f * (vout[seg + 1] - vout[seg]), MidpointRounding.ToEven), 0), 255);
        }
        return lut;
    }

    // Pillow の RGB→HSV（各 0〜255・小数は切り捨て）→ S×1.3（切り捨て）・V を表で写す → HSV→RGB（四捨五入）
    private static byte[] ColorY(byte[] rgba)
    {
        var o = new byte[rgba.Length];
        for (var i = 0; i < rgba.Length; i += 4)
        {
            float r = rgba[i], g = rgba[i + 1], b = rgba[i + 2];
            var max = Math.Max(r, Math.Max(g, b));
            var min = Math.Min(r, Math.Min(g, b));
            float h = 0, s = 0;
            if (max != min)
            {
                var delta = max - min;
                s = delta / max;
                var rc = (max - r) / delta;
                var gc = (max - g) / delta;
                var bc = (max - b) / delta;
                h = r == max ? bc - gc : g == max ? 2f + rc - bc : 4f + gc - rc;
                h = (h / 6f + 1f) % 1f;
            }
            var h8 = (int)(h * 255f);
            var s8 = (int)(s * 255f);
            s8 = (int)Math.Min(Math.Max(s8 * 1.3f, 0f), 255f);
            var v8 = VLut[(int)max];
            float rr, gg, bb;
            if (s8 == 0) { rr = gg = bb = v8; }
            else
            {
                var hf = h8 / 255f * 6f;
                var seg = (int)hf;
                var f = hf - seg;
                var sf = s8 / 255f;
                var p = v8 * (1f - sf);
                var q = v8 * (1f - sf * f);
                var t = v8 * (1f - sf * (1f - f));
                switch (seg % 6)
                {
                    case 0: rr = v8; gg = t; bb = p; break;
                    case 1: rr = q; gg = v8; bb = p; break;
                    case 2: rr = p; gg = v8; bb = t; break;
                    case 3: rr = p; gg = q; bb = v8; break;
                    case 4: rr = t; gg = p; bb = v8; break;
                    default: rr = v8; gg = p; bb = q; break;
                }
            }
            o[i] = ToByte(rr);
            o[i + 1] = ToByte(gg);
            o[i + 2] = ToByte(bb);
            o[i + 3] = rgba[i + 3];
        }
        return o;
    }

    private static byte ToByte(float v) => (byte)Math.Min(Math.Max(Math.Round(v, MidpointRounding.ToEven), 0), 255);

    // 3D の部屋の人の板と同じ紙の縁と影だけを付ける（秘書の立ち姿・アーティファクト ab4411fc で決めた白縁。488×672 のまま）
    public static byte[] Edged(byte[] finish) => PaperSticker(finish);

    private static byte[] PaperSticker(byte[] fig)
    {
        var n = Width * SrcHeight;
        var alpha = new byte[n];
        for (var i = 0; i < n; i++) alpha[i] = fig[i * 4 + 3];
        var solid = OutlineSolid(alpha);
        solid = Threshold(Gaussian(solid, 5), 100);
        var field = Gaussian(solid, EdgePx * 0.7);
        var grown = new byte[n];
        for (var i = 0; i < n; i++) grown[i] = (byte)Math.Max(0, Math.Min(255, (field[i] - 2) * 255 / EdgeRamp));
        var shadow = Gaussian(grown, 4);
        for (var i = 0; i < n; i++) shadow[i] = (byte)(shadow[i] * 90 / 255);
        var o = new byte[n * 4];
        for (var y = 0; y < SrcHeight; y++)
            for (var x = 0; x < Width; x++)
            {
                var i = y * Width + x;
                // base に影を貼る（PIL の paste は各チャンネルを混ぜるので、色は乗算した値・alpha は mask のまま）
                var sx = x - 3;
                var sy = y - 5;
                var m = sx >= 0 && sy >= 0 && sx < Width && sy < SrcHeight ? shadow[sy * Width + sx] : 0;
                double br = Mul255(30, m), bg = Mul255(36, m), bb = Mul255(34, m), ba = m;
                Over(ref br, ref bg, ref bb, ref ba, Paper[0], Paper[1], Paper[2], grown[i]);
                Over(ref br, ref bg, ref bb, ref ba, fig[i * 4], fig[i * 4 + 1], fig[i * 4 + 2], fig[i * 4 + 3]);
                o[i * 4] = ToByte((float)br);
                o[i * 4 + 1] = ToByte((float)bg);
                o[i * 4 + 2] = ToByte((float)bb);
                o[i * 4 + 3] = ToByte((float)ba);
            }
        return o;
    }

    private static double Mul255(int c, int m) => Math.Round(c * m / 255.0, MidpointRounding.AwayFromZero);

    // 非乗算の alpha_composite（src を dst の上に重ねる）
    private static void Over(ref double dr, ref double dg, ref double db, ref double da, double sr, double sg, double sb, double sa)
    {
        if (sa <= 0) return;
        var s = sa / 255.0;
        var d = da / 255.0;
        var outA = s + d * (1 - s);
        dr = (sr * s + dr * d * (1 - s)) / outA;
        dg = (sg * s + dg * d * (1 - s)) / outA;
        db = (sb * s + db * d * (1 - s)) / outA;
        da = outA * 255.0;
    }

    private static byte[] Threshold(byte[] m, int above)
    {
        var o = new byte[m.Length];
        for (var i = 0; i < m.Length; i++) o[i] = m[i] > above ? (byte)255 : (byte)0;
        return o;
    }

    // 外形: alpha > 12 → 9×9 の最大→最小 → 外から届かない穴を埋める（FaceCore の OutlineSolid と同じ・あちらは private なので写した）
    private static byte[] OutlineSolid(byte[] alpha)
    {
        var m = new byte[alpha.Length];
        for (var i = 0; i < m.Length; i++) m[i] = alpha[i] > 12 ? (byte)255 : (byte)0;
        m = Rank(Rank(m, 9, true), 9, false);
        var outside = new bool[m.Length];
        var stack = new Stack<int>();
        void Seed(int x, int y)
        {
            var i = y * Width + x;
            if (m[i] == 0 && !outside[i]) { outside[i] = true; stack.Push(i); }
        }
        for (var x = 0; x < Width; x += 8) Seed(x, 0);
        for (var y = 0; y < SrcHeight; y += 8) { Seed(0, y); Seed(Width - 1, y); }
        while (stack.Count > 0)
        {
            var i = stack.Pop();
            var x = i % Width;
            var y = i / Width;
            if (x > 0) Seed(x - 1, y);
            if (x < Width - 1) Seed(x + 1, y);
            if (y > 0) Seed(x, y - 1);
            if (y < SrcHeight - 1) Seed(x, y + 1);
        }
        var solid = new byte[m.Length];
        for (var i = 0; i < m.Length; i++) solid[i] = outside[i] ? (byte)0 : (byte)255;
        return solid;
    }

    private static byte[] Rank(byte[] m, int size, bool max)
    {
        var half = size / 2;
        var mid = new byte[m.Length];
        for (var y = 0; y < SrcHeight; y++)
            for (var x = 0; x < Width; x++)
            {
                var v = max ? (byte)0 : (byte)255;
                for (var k = Math.Max(0, x - half); k <= Math.Min(Width - 1, x + half); k++)
                {
                    var s = m[y * Width + k];
                    v = max ? Math.Max(v, s) : Math.Min(v, s);
                }
                mid[y * Width + x] = v;
            }
        var o = new byte[m.Length];
        for (var y = 0; y < SrcHeight; y++)
            for (var x = 0; x < Width; x++)
            {
                var v = max ? (byte)0 : (byte)255;
                for (var k = Math.Max(0, y - half); k <= Math.Min(SrcHeight - 1, y + half); k++)
                {
                    var s = mid[k * Width + x];
                    v = max ? Math.Max(v, s) : Math.Min(v, s);
                }
                o[y * Width + x] = v;
            }
        return o;
    }

    // 正規分布の核の分離ぼかし（8 ビットの L）。端は端の値で延ばす
    private static byte[] Gaussian(byte[] src, double sigma)
    {
        var radius = (int)Math.Ceiling(sigma * 3);
        var kernel = new float[radius * 2 + 1];
        float sum = 0;
        for (var i = -radius; i <= radius; i++)
        {
            kernel[i + radius] = (float)Math.Exp(-i * i / (2 * sigma * sigma));
            sum += kernel[i + radius];
        }
        for (var i = 0; i < kernel.Length; i++) kernel[i] /= sum;
        var mid = new float[src.Length];
        for (var y = 0; y < SrcHeight; y++)
            for (var x = 0; x < Width; x++)
            {
                float v = 0;
                for (var k = -radius; k <= radius; k++)
                    v += kernel[k + radius] * src[y * Width + Math.Min(Math.Max(x + k, 0), Width - 1)];
                mid[y * Width + x] = v;
            }
        var o = new byte[src.Length];
        for (var y = 0; y < SrcHeight; y++)
            for (var x = 0; x < Width; x++)
            {
                float v = 0;
                for (var k = -radius; k <= radius; k++)
                    v += kernel[k + radius] * mid[Math.Min(Math.Max(y + k, 0), SrcHeight - 1) * Width + x];
                o[y * Width + x] = (byte)Math.Min(Math.Max(Math.Round(v, MidpointRounding.ToEven), 0), 255);
            }
        return o;
    }

    // 支点 anchor より上を 1.1 倍（anchor+60 まで 1 倍へ戻す）。双一次（非乗算の float）・結果は切り捨て（numpy の astype と同じ）
    private static byte[] BigHead(byte[] fig, int anchor, out int extra)
    {
        const int w = Width;
        const int h = SrcHeight;
        extra = (int)((anchor - 100) * (HeadScale - 1)) + 20;
        var outH = h + extra;
        var blendEnd = anchor + 60;
        var o = new byte[outH * w * 4];
        for (var oy = 0; oy < outH; oy++)
        {
            float y = oy - extra;
            float s = y < anchor ? (float)HeadScale : y < blendEnd ? (float)HeadScale + (1f - (float)HeadScale) * (y - anchor) / (blendEnd - anchor) : 1f;
            var sy = y < anchor ? anchor + (y - anchor) / (float)HeadScale : y;
            var y0 = Math.Min(Math.Max((int)Math.Floor(sy), 0), h - 2);
            var fy = Math.Min(Math.Max(sy - y0, 0f), 1f);
            for (var x = 0; x < w; x++)
            {
                var sx = w / 2.0f + (x - w / 2.0f) / s;
                if (sx < 0 || sx > w - 1 || sy < 0 || sy > h - 1) continue;
                var x0 = Math.Min(Math.Max((int)Math.Floor(sx), 0), w - 2);
                var fx = Math.Min(Math.Max(sx - x0, 0f), 1f);
                for (var c = 0; c < 4; c++)
                {
                    var p00 = fig[(y0 * w + x0) * 4 + c];
                    var p01 = fig[(y0 * w + x0 + 1) * 4 + c];
                    var p10 = fig[((y0 + 1) * w + x0) * 4 + c];
                    var p11 = fig[((y0 + 1) * w + x0 + 1) * 4 + c];
                    var a = p00 * (1 - fx) + p01 * fx;
                    var b = p10 * (1 - fx) + p11 * fx;
                    o[(oy * w + x) * 4 + c] = (byte)Math.Min(Math.Max(a * (1 - fy) + b * fy, 0f), 255f);
                }
            }
        }
        return o;
    }
}

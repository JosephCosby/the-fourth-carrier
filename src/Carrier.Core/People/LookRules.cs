using System.Collections.Generic;

namespace Carrier.Core.People
{
    /// <summary>絵の組み合わせ = 元 SVG（PartSources の番号 0〜59）の組。眼鏡の元は無しが −1。首は服の元から取る。</summary>
    public readonly struct LookSpec
    {
        public readonly int Hair, Face, Body, Glasses;
        public LookSpec(int hair, int face, int body, int glasses) { Hair = hair; Face = face; Body = body; Glasses = glasses; }
        public bool Equals(LookSpec o) => Hair == o.Hair && Face == o.Face && Body == o.Body && Glasses == o.Glasses;
    }

    /// <summary>
    /// 組み合わせの規則（compose_people.py の choose を元にした）。
    /// 髪と顔は同性・年代差 10 以内・顔の幅の差は 8 以内を先に（無いときだけ 12 以内）・服は顔と同性・髪＝顔＝服は禁止・
    /// 人物の性別と 4 つの元の性別が一致・年齢は顔の元の年代 ±10 歳・眼鏡の元は眼鏡つきで顔の幅の差 12 以内。選べるのは Usable の 48 件だけ。
    /// 幅は PartSource.FaceWidth10（10 倍の整数）。
    /// </summary>
    public static class LookRules
    {
        public const int WidthNear10 = 80, WidthFar10 = 120, DecadeGap = 10, AgeSpan = 10;

        private static PartSource P(int i) => PartSources.All[i];
        private static int Width(int a, int b) { int d = P(a).FaceWidth10 - P(b).FaceWidth10; return d < 0 ? -d : d; }
        private static int Gap(int a, int b) { int d = P(a).Decade - P(b).Decade; return d < 0 ? -d : d; }

        /// <summary>髪の候補。顔の幅の差が 8 以内の元があればその元だけ、無ければ 12 以内。</summary>
        public static int[] HairCandidates(int face)
        {
            var near = new List<int>(); var far = new List<int>();
            for (int h = 0; h < PartSources.All.Length; h++)
            {
                if (!P(h).Usable || P(h).Female != P(face).Female || Gap(h, face) > DecadeGap) continue;
                int w = Width(h, face);
                if (w <= WidthNear10) near.Add(h); else if (w <= WidthFar10) far.Add(h);
            }
            return (near.Count > 0 ? near : far).ToArray();
        }

        public static int[] BodyCandidates(int face, int hair)
        {
            var l = new List<int>();
            for (int b = 0; b < PartSources.All.Length; b++)
                if (P(b).Usable && P(b).Female == P(face).Female && !(hair == face && face == b)) l.Add(b);
            return l.ToArray();
        }

        public static int[] GlassesCandidates(int face)
        {
            var l = new List<int>();
            for (int g = 0; g < PartSources.All.Length; g++)
                if (P(g).Usable && P(g).HasGlasses && P(g).Female == P(face).Female && Width(g, face) <= WidthFar10) l.Add(g);
            return l.ToArray();
        }

        /// <summary>顔の候補。年齢が顔の元の年代 ±10 歳・同性・髪の候補があり、眼鏡をかける人には眼鏡の候補もあること。</summary>
        public static int[] FaceCandidates(bool female, int age, bool wantGlasses)
        {
            var l = new List<int>();
            for (int f = 0; f < PartSources.All.Length; f++)
            {
                if (!P(f).Usable || P(f).Female != female) continue;
                int d = age - P(f).Decade; if (d < 0) d = -d;
                if (d > AgeSpan) continue;
                if (HairCandidates(f).Length == 0) continue;
                if (wantGlasses && GlassesCandidates(f).Length == 0) continue;
                l.Add(f);
            }
            return l.ToArray();
        }

        /// <summary>規則違反の一覧（空なら良い）。試験と生成の自己検査が使う。</summary>
        public static List<string> Violations(in LookSpec k, bool female, int age)
        {
            var v = new List<string>();
            int n = PartSources.All.Length;
            if (k.Hair < 0 || k.Hair >= n || k.Face < 0 || k.Face >= n || k.Body < 0 || k.Body >= n || k.Glasses < -1 || k.Glasses >= n) { v.Add("素材番号が範囲外"); return v; }
            int[] parts = k.Glasses >= 0 ? new[] { k.Hair, k.Face, k.Body, k.Glasses } : new[] { k.Hair, k.Face, k.Body };
            foreach (int i in parts)
            {
                if (!P(i).Usable) v.Add("使えない元 " + i);
                if (P(i).Female != female) v.Add("性別が違う元 " + i);
            }
            if (Gap(k.Hair, k.Face) > DecadeGap) v.Add("髪と顔の年代差が 10 を超える");
            int ad = age - P(k.Face).Decade; if (ad < 0) ad = -ad;
            if (ad > AgeSpan) v.Add("年齢が顔の元の年代 ±10 歳の外");
            if (Width(k.Hair, k.Face) > WidthFar10) v.Add("髪と顔の幅の差が 12 を超える");
            else if (Width(k.Hair, k.Face) > WidthNear10 && HairCandidates(k.Face).Length > 0 && Width(HairCandidates(k.Face)[0], k.Face) <= WidthNear10)
                v.Add("幅の差 8 以内の候補があるのに 12 を選んだ");
            if (k.Hair == k.Face && k.Face == k.Body) v.Add("髪＝顔＝服");
            if (k.Glasses >= 0)
            {
                if (!P(k.Glasses).HasGlasses) v.Add("眼鏡の無い元を眼鏡に使った");
                if (Width(k.Glasses, k.Face) > WidthFar10) v.Add("眼鏡と顔の幅の差が 12 を超える");
            }
            return v;
        }
    }
}

using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// 価格形成・マーケットインパクトが要する固定小数点の初等関数。
    ///
    /// **なぜ本ファイルが要るか**: `32` §3.3 の `P̂` 更新は<u>対数空間</u>のクランプであり
    /// （`40-02` §2.1.1 (c) が線形空間クランプを名指しで誤りとした）、`ln` と `exp` の双方を要する。
    /// `32` §4.2 のインパクトは `exp(λA/S)` と `(S/λ)(e^{λq/S} − 1)` を要する。
    /// **`System.Math` と浮動小数点は C9 で禁止**（`contracts/rounding-determinism` §1.8・`34` §5.6。
    /// `ForbiddenApiTests` が IL 走査で検出する）ため、Int128 中間表現の整数演算で実装する。
    /// 丸めの唯一の実装点は `DivRound.Div` である。
    ///
    /// **`Politics.PoliticsNumerics.ExpNeg` を再利用しない理由**: 同関数は `x ≥ 0` の
    /// `exp(−x)` 専用（値域 (0,1]）であり、本ドメインが要する `exp(+x)`（`x` は正負両方）・
    /// `ln`・`expm1/x` を持たない。同ファイル自身が「共有数値基盤への昇格候補」と述べているが、
    /// **昇格は別担当のファイルの改変を伴う**ため行わず、本ファイルに独立に置く。
    /// 昇格するときの統合点は `Ln2Raw`（両者で同一値）である。
    ///
    /// ### 内部精度 Q32.48
    /// すべての級数は Q32.32 より 16 ビット深い **Q32.48** で積み上げ、最後に 1 回だけ落とす
    /// （`40-01` §7.2.1 A-2「Int64 へ落とすのは最後の 1 回だけ」の級数版）。
    /// </summary>
    public static class PriceMath
    {
        /// <summary>Q32.32 の 1 ビットあたり ＝ 2^-32。</summary>
        public const int Inner = 16;                        // Q32.32 → Q32.48
        internal const int Frac48 = Fx.FracBits + Inner;     // 48
        public static readonly Int128 One48 = (Int128)1 << Frac48;

        /// <summary>
        /// ln 2 の Q32.32 表現（`Politics.PoliticsNumerics.Ln2Raw` と同一値）。
        /// **本ファイルは値を literal で置かず `Ln2_48` から導く** —— 導出可能な値を 2 箇所に書かない。
        /// </summary>
        public static long Ln2Raw => DivRound.NarrowToInt64(
            DivRound.Div(Ln2_48, (Int128)1 << Inner, Rounding.Nearest), "PriceMath.Ln2Raw");

        /// <summary>
        /// ln 2 を Q32.48 で保持する。**literal ではなく atanh 級数から起動時に導出する**
        /// （`m = 2` は `LnMantissa48` の定義域の上端 `z = 1/3` にあたる）。
        /// </summary>
        internal static readonly Int128 Ln2_48 = LnMantissa48(One48 << 1);

        /// <summary>`exp` の Maclaurin 級数の項数。`r ∈ [0, ln2)` で `r^20/20! ≤ 2.4e-22 ≪ 2^-48`。</summary>
        private const int ExpTerms = 20;
        /// <summary>`(e^x−1)/x` の級数の項数（`|x| ≤ 1/2` で用いる。`0.5^24/25! ≤ 4e-33`）。</summary>
        private const int ExpM1Terms = 24;
        /// <summary>`atanh` 級数の項数（`z ≤ 1/3` で `z^49/49 ≤ 1.4e-25`）。</summary>
        private const int AtanhTerms = 24;

        /// <summary>`|x| ≤ 8.0`。`32` §4.2.1 (2) の `Φ` の定義域（`docs/core/architecture.md` の `DetMath.Exp` の要求域）。</summary>
        public static readonly Fx ExpDomain = Fx.FromInt(8);

        // ── exp ────────────────────────────────────────────────────────────────

        /// <summary>
        /// `exp(x)`（`|x| ≤ 8`）。範囲縮小 `x = q·ln2 + r`（`q` ＝ 整数・`r ∈ [0, ln2)`）→ `2^q · exp(r)`。
        /// **`2^q` の適用は Q32.48 のまま行う**（先に丸めてから移すと情報が消える）。
        /// </summary>
        public static Fx Exp(Fx x)
        {
            Int128 e48 = ExpInner48(x);
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div(e48, (Int128)1 << Inner, Rounding.Nearest), "PriceMath.Exp"));
        }

        /// <summary>`exp(x)` を Q32.48 のまま返す。定義域外は例外（A-3「飽和させない」）。</summary>
        public static Int128 ExpInner48(Fx x) => ExpInner48(ToQ48(x));

        public static Int128 ExpInner48(Int128 x48)
        {
            Int128 mag = x48 < Int128.Zero ? -x48 : x48;
            if (mag > (Int128)ExpDomain.Raw << Inner)
                throw new ArgumentOutOfRangeException(nameof(x48), x48.ToString(),
                    "PriceMath.Exp: |x| > 8（32 §4.2.1 (2) の定義域外。数量の切り下げは呼び出し側の責務）");

            // q = floor(x / ln2)（負側も床）、r = x − q·ln2 ∈ [0, ln2)
            long q = (long)(x48 / Ln2_48);
            Int128 r = x48 - (Int128)q * Ln2_48;
            if (r < Int128.Zero) { q -= 1; r += Ln2_48; }

            Int128 rHi = r;                       // 既に Q32.48
            Int128 term = One48;
            Int128 sum = Int128.Zero;
            for (int k = 0; k < ExpTerms; k++)
            {
                sum += term;
                term = DivRound.Div(term * rHi, One48, Rounding.Nearest);
                term = DivRound.Div(term, (Int128)(k + 1), Rounding.Nearest);
                if (term == Int128.Zero) break;
            }

            if (q >= 0) return sum << (int)q;
            return DivRound.Div(sum, (Int128)1 << (int)(-q), Rounding.Nearest);
        }

        // ── (e^x − 1)/x ────────────────────────────────────────────────────────

        public static Fx ExpM1OverX(Fx x)
        {
            Int128 v = ExpM1OverX48(x);
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div(v, (Int128)1 << Inner, Rounding.Nearest), "PriceMath.ExpM1OverX"));
        }

        public static Int128 ExpM1OverX48(Fx x) => ExpM1OverX48(ToQ48(x));

        /// <summary>`(e^x − 1)/x`（引数も Q32.48）。`Ψ` の評価はこちらを使う（P-5c）。</summary>
        public static Int128 ExpM1OverX48(Int128 x48)
        {
            Int128 mag0 = x48 < Int128.Zero ? -x48 : x48;
            if (mag0 > (Int128)ExpDomain.Raw << Inner)
                throw new ArgumentOutOfRangeException(nameof(x48), x48.ToString(), "PriceMath.ExpM1OverX: |x| > 8");

            // |x| ≤ 1/2: 級数 Σ_{k≥0} x^k/(k+1)!（最大項が 1 であり打ち消しが起きない）
            if (mag0 <= (One48 >> 1))
            {
                Int128 xHi = x48;
                Int128 term = One48;
                Int128 sum = Int128.Zero;
                for (int k = 0; k < ExpM1Terms; k++)
                {
                    sum += term;
                    term = DivRound.Div(term * xHi, One48, Rounding.Nearest);
                    term = DivRound.Div(term, (Int128)(k + 2), Rounding.Nearest);
                    if (term == Int128.Zero) break;
                }
                return sum;
            }

            if (x48 == Int128.Zero) return One48;   // 到達不能（上の枝が拾う）。定義の明示。
            Int128 num = ExpInner48(x48) - One48;
            // Q32.48 ÷ Q32.48 → Q32.48（分子を 48 ビット持ち上げる）
            return DivRound.Div(num << Frac48, x48, Rounding.Nearest);
        }

        // ── ln ─────────────────────────────────────────────────────────────────

        /// <summary>
        /// `ln m`（`m ∈ [1, 2]` を Q32.48 で与える）。`ln m = 2·atanh(z)`、`z = (m−1)/(m+1) ∈ [0, 1/3]`。
        /// 交代しない正項級数であり打ち消しが無い。
        /// </summary>
        internal static Int128 LnMantissa48(Int128 m48)
        {
            Int128 num = m48 - One48;
            if (num == Int128.Zero) return Int128.Zero;
            Int128 den = m48 + One48;
            Int128 z = DivRound.Div(num << Frac48, den, Rounding.Nearest);       // Q32.48
            Int128 z2 = DivRound.Div(z * z, One48, Rounding.Nearest);

            Int128 pow = z;                 // z^(2k+1)
            Int128 sum = Int128.Zero;
            for (int k = 0; k < AtanhTerms; k++)
            {
                sum += DivRound.Div(pow, (Int128)(2 * k + 1), Rounding.Nearest);
                pow = DivRound.Div(pow * z2, One48, Rounding.Nearest);
                if (pow == Int128.Zero) break;
            }
            return sum * 2;
        }

        /// <summary>`ln x`（`x &gt; 0`）。`x = 2^k·m` へ正規化して `k·ln2 + ln m`。</summary>
        public static Fx Ln(Fx x)
        {
            if (x.Raw <= 0)
                throw new ArgumentOutOfRangeException(nameof(x), x.Raw, "PriceMath.Ln: x ≤ 0");
            Int128 v = LnRaw48(x.Raw, Fx.FracBits);
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div(v, (Int128)1 << Inner, Rounding.Nearest), "PriceMath.Ln"));
        }

        /// <summary>
        /// `ln( n / 2^scaleBits )` を Q32.48 で返す（`n &gt; 0`）。
        /// `scaleBits = 0` なら整数 `n` の対数、`= 32` なら Q32.32 値の対数。
        /// </summary>
        internal static Int128 LnRaw48(long n, int scaleBits)
        {
            if (n <= 0) throw new ArgumentOutOfRangeException(nameof(n), n, "PriceMath.LnRaw48: n ≤ 0");
            int b = MsbIndex(n);                                   // n = 2^b · m,  m ∈ [1,2)
            Int128 m48 = ((Int128)n << Frac48) >> b;               // Q32.48。ビット落ちしない
            return (Int128)(b - scaleBits) * Ln2_48 + LnMantissa48(m48);
        }

        /// <summary>金額（正）の自然対数を Q32.48 で返す。`P̂` の対数空間クランプの入力。</summary>
        internal static Int128 LnMoney48(Money m)
        {
            if (m.Raw <= 0)
                throw new ArgumentOutOfRangeException(nameof(m), m.Raw, "PriceMath.LnMoney48: 金額 ≤ 0");
            return LnRaw48(m.Raw, 0);
        }

        /// <summary>`ln(a/b)`（`a, b &gt; 0`）。差を Q32.48 で取ってから 1 回だけ落とす。</summary>
        public static Fx LnRatio(Money a, Money b)
            => new Fx(DivRound.NarrowToInt64(
                DivRound.Div(LnMoney48(a) - LnMoney48(b), (Int128)1 << Inner, Rounding.Nearest),
                "PriceMath.LnRatio"));

        /// <summary>最上位ビットの添字（0 起点）。`n &gt; 0`。</summary>
        internal static int MsbIndex(long n)
        {
            if (n <= 0) throw new ArgumentOutOfRangeException(nameof(n), n, "MsbIndex: n ≤ 0");
            int b = 0;
            ulong u = (ulong)n;
            if (u >= 1UL << 32) { u >>= 32; b += 32; }
            if (u >= 1UL << 16) { u >>= 16; b += 16; }
            if (u >= 1UL << 8) { u >>= 8; b += 8; }
            if (u >= 1UL << 4) { u >>= 4; b += 4; }
            if (u >= 1UL << 2) { u >>= 2; b += 2; }
            if (u >= 1UL << 1) { b += 1; }
            return b;
        }

        // ── 補助 ───────────────────────────────────────────────────────────────

        /// <summary>`num/den` を Q32.32 で表す（設計書の値を分数のまま書ける入口）。</summary>
        public static Fx Ratio(long num, long den)
        {
            if (den == 0) throw new DivideByZeroException("PriceMath.Ratio: den == 0");
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)num * Fx.OneRaw, (Int128)den, Rounding.Nearest), "PriceMath.Ratio"));
        }

        public static Fx Clamp(Fx v, Fx lo, Fx hi)
        {
            if (hi < lo) throw new ArgumentException("PriceMath.Clamp: hi < lo");
            return v < lo ? lo : (v > hi ? hi : v);
        }

        internal static Int128 Clamp128(Int128 v, Int128 lo, Int128 hi)
            => v < lo ? lo : (v > hi ? hi : v);

        /// <summary>
        /// Q32.48 同士の乗算。**中間積が Int128 を溢れないことを先に検査する**
        /// （`40-01` §7.2.1 A-3「飽和させない」。溢れは例外）。
        /// </summary>
        public static Int128 MulQ48(Int128 a, Int128 b)
        {
            if (a == Int128.Zero || b == Int128.Zero) return Int128.Zero;
            Int128 aa = a < Int128.Zero ? -a : a;
            Int128 bb = b < Int128.Zero ? -b : b;
            if (bb > Int128.MaxValue / aa)
                throw new OverflowException(
                    "PriceMath.MulQ48: Int128 中間表現を溢れる（数量の切り下げが先行すべき。32 §4.2.1 (2)）");
            return DivRound.Div(a * b, One48, Rounding.Nearest);
        }

        /// <summary>`Fx` を Q32.48 へ持ち上げる（情報を失わない）。</summary>
        public static Int128 ToQ48(Fx v) => (Int128)v.Raw << Inner;
    }
}

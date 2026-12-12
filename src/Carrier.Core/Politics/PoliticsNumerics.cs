using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 政治ドメインが必要とする固定小数点の初等関数。
    ///
    /// **なぜ本ファイルが要るか**: 33 §3.4 の得票率は softmax（exp）、§5.2 の成功確率は
    /// `1 − exp(−L/…)` と `(D/4)^0.5` を含む。**`System.Math` と浮動小数点は C9 で禁止**
    /// （contracts/rounding-determinism §1.8・34 §5.6。`ForbiddenApiTests` が IL 走査で検出する）ため、
    /// Int128 中間表現の整数演算で実装する。丸めの唯一の実装点は `DivRound.Div` である
    /// （40-01 §7.2.1 A-2「中間表現は Int128。Int64 へ落とすのは最後の 1 回だけ」）。
    ///
    /// **丸めの向きについて**: 33 §0.5 の X-4（プレイヤーに不利な向き）は**金額の受払**に対する規律であり、
    /// 本ファイルが扱う無次元量（確率・指数・世論）は受払ではない。∴ 既定の同値点規則
    /// **half-to-even**（40-01 §7.2.1 SC-7）を用いる。金額化の丸めは呼び出し側（LOB-3 は 33 §0.5 #1、
    /// 課徴金は #2）が行う。
    ///
    /// **本ファイルは共有数値基盤への昇格候補である**（Fx の初等関数は政治固有ではない）。
    /// 領域境界を跨がないため `Politics` 配下に置く。
    /// </summary>
    public static class PoliticsNumerics
    {
        /// <summary>
        /// ln 2 の Q32.32 表現。`round(ln 2 × 2^32)` ＝ 2977044472
        /// （厳密値 2977044471.8195720714956…、half-to-even）。
        /// **導出は再現可能である**（本値以外の literal を本ファイルに置かない）。
        /// </summary>
        public const long Ln2Raw = 2977044472L;

        /// <summary>
        /// exp の Maclaurin 級数の項数。r ∈ [0, ln 2) において打切り誤差は
        /// `r^12/12! ≤ 2.57e-11` であり **1 raw ＝ 2^-32 ＝ 2.33e-10 を下回る**。
        /// 余裕を見て 16 項とる（追加項のコストは無視できる）。
        /// </summary>
        public const int ExpTerms = 16;

        /// <summary>級数の内部精度。Q32.32 より 16 ビット深い Q32.48 で積み上げ、最後に 1 回だけ落とす。</summary>
        private const int InnerShift = 16;

        /// <summary>num / den を Q32.32 で表す。**設計書の値を分数のまま書けるようにするための入口**。</summary>
        public static Fx Ratio(long num, long den)
        {
            if (den == 0) throw new DivideByZeroException("PoliticsNumerics.Ratio: den == 0");
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)num * Fx.OneRaw, (Int128)den, Rounding.Nearest), "PoliticsNumerics.Ratio"));
        }

        public static Fx Clamp(Fx v, Fx lo, Fx hi)
        {
            if (hi < lo) throw new ArgumentException("PoliticsNumerics.Clamp: hi < lo");
            return v < lo ? lo : (v > hi ? hi : v);
        }

        /// <summary>33 §3.3 の `clamp(・, 0, 1)`。世論・確率の値域はすべてこれ。</summary>
        public static Fx Clamp01(Fx v) => Clamp(v, Fx.Zero, Fx.One);

        /// <summary>
        /// **exp(−x)（x ≥ 0）**。値域は (0, 1]。
        /// 範囲縮小 `x = q·ln2 + r`（q ＝ 整数、r ∈ [0, ln2)）→ `exp(−x) = 2^−q × exp(−r)`。
        /// `exp(−r)` は交代級数 Σ (−r)^k / k! で求める。
        ///
        /// **2^−q の適用は級数の内部精度のまま行う**（先に丸めてから右シフトすると
        /// q が大きいときに情報が消えるため）。
        /// </summary>
        public static Fx ExpNeg(Fx x)
        {
            if (x.Raw < 0) throw new ArgumentOutOfRangeException(nameof(x), x.Raw, "ExpNeg は x ≥ 0 のみ");
            long q = x.Raw / Ln2Raw;              // x ≥ 0 なので C# の切り捨て除算＝floor
            long r = x.Raw - q * Ln2Raw;          // r ∈ [0, Ln2Raw)

            // exp(−x) < 2^−32（＝ 1 raw）となるのは x > 32·ln2 すなわち q ≥ 32。余裕を見て 33 で切る。
            if (q >= 33) return Fx.Zero;

            Int128 one = (Int128)1 << (Fx.FracBits + InnerShift);   // Q32.48 の 1.0
            Int128 rHi = (Int128)r << InnerShift;

            Int128 mag = one;          // |第 k 項|
            Int128 sum = Int128.Zero;
            bool plus = true;
            for (int k = 0; k < ExpTerms; k++)
            {
                sum += plus ? mag : -mag;
                // 次項 = 当項 × r / (k+1)
                mag = DivRound.Div(mag * rHi, one, Rounding.Nearest);
                mag = DivRound.Div(mag, (Int128)(k + 1), Rounding.Nearest);
                plus = !plus;
                if (mag == Int128.Zero) break;
            }
            if (sum < Int128.Zero) sum = Int128.Zero;   // 交代級数の打切りが 0 を割ることは無いが保険

            // Q32.48 → Q32.32 へ落としつつ 2^−q を適用（丸めは 1 回だけ）
            Int128 divisor = (Int128)1 << (InnerShift + (int)q);
            Int128 res = DivRound.Div(sum, divisor, Rounding.Nearest);
            if (res > (Int128)Fx.OneRaw) res = Fx.OneRaw;   // x = 0 のとき厳密に 1
            return new Fx(DivRound.NarrowToInt64(res, "PoliticsNumerics.ExpNeg"));
        }

        /// <summary>√(num/den)（num ≥ 0・den &gt; 0）を Q32.32 で厳密に切り捨てて返す。</summary>
        public static Fx SqrtRatio(long num, long den)
        {
            if (den <= 0) throw new ArgumentOutOfRangeException(nameof(den), den, "den > 0");
            if (num < 0) throw new ArgumentOutOfRangeException(nameof(num), num, "num ≥ 0");
            // √(n/d) × 2^32 = √( n × 2^64 / d )
            Int128 radicand = ((Int128)num << (2 * Fx.FracBits)) / den;
            return new Fx(DivRound.NarrowToInt64(ISqrt(radicand), "PoliticsNumerics.SqrtRatio"));
        }

        /// <summary>√x（x ≥ 0）を Q32.32 で厳密に切り捨てて返す。</summary>
        public static Fx Sqrt(Fx x)
        {
            if (x.Raw < 0) throw new ArgumentOutOfRangeException(nameof(x), x.Raw, "Sqrt は x ≥ 0 のみ");
            return new Fx(DivRound.NarrowToInt64(ISqrt((Int128)x.Raw << Fx.FracBits), "PoliticsNumerics.Sqrt"));
        }

        /// <summary>
        /// Int128 の整数平方根（floor）。ビット単位の古典法。
        /// **浮動小数点も `System.Math` も用いない**（C9）。
        /// </summary>
        public static Int128 ISqrt(Int128 n)
        {
            if (n < Int128.Zero) throw new ArgumentOutOfRangeException(nameof(n), "ISqrt: n < 0");
            if (n == Int128.Zero) return Int128.Zero;

            Int128 rem = n;
            Int128 res = Int128.Zero;
            Int128 bit = (Int128)1 << 126;           // 最上位の偶数ビット
            while (bit > rem) bit >>= 2;
            while (bit != Int128.Zero)
            {
                Int128 t = res + bit;
                if (rem >= t) { rem -= t; res = (res >> 1) + bit; }
                else { res >>= 1; }
                bit >>= 2;
            }
            return res;
        }
    }
}

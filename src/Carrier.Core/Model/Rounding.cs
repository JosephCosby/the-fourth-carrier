using System;

namespace Carrier.Core.Model
{
    /// <summary>
    /// 丸め方向の機構。contracts/rounding-determinism §1.6・40-01 §7.2.1。
    /// 「Rounding は方向の機構であって規約ではない」——
    /// どの方向を選ぶかは 3 本の丸め表（31 §2.1／32 §4.7／33 §0.5）が持つ。
    /// </summary>
    public enum Rounding
    {
        ToZero = 0,
        AwayFromZero = 1,
        Floor = 2,
        Ceiling = 3,
        /// <summary>同値点は half-to-even（銀行家丸め）。40-01 §7.2.1 SC-7 の確定。</summary>
        Nearest = 4,
    }

    /// <summary>
    /// Int128 中間表現に対する丸め付き除算の唯一の実装点。
    /// 40-01 §7.2.1 A-2「中間表現は Int128。Int64 へ落とすのは最後の 1 回だけ」。
    /// </summary>
    public static class DivRound
    {
        /// <summary>
        /// num / den を Rounding r で丸めた Int128 を返す。den != 0・den > 0 を要求する
        /// （呼び出し側で符号を den 側に寄せない形にするため、den の符号も扱う）。
        /// </summary>
        public static Int128 Div(Int128 num, Int128 den, Rounding r)
        {
            if (den == Int128.Zero) throw new DivideByZeroException("DivRound.Div: den == 0");

            // 符号を num 側に集約する（den を正に正規化）。
            if (den < Int128.Zero) { num = -num; den = -den; }

            Int128 q = num / den;       // C# の整数除算はゼロ方向切り捨て
            Int128 rem = num - q * den; // rem の符号は num と同じ

            if (rem == Int128.Zero) return q;

            switch (r)
            {
                case Rounding.ToZero:
                    return q;

                case Rounding.AwayFromZero:
                    return num > Int128.Zero ? q + Int128.One : q - Int128.One;

                case Rounding.Floor:
                    // 負側で余りがあるなら 1 つ下げる（C# の除算はゼロ方向のため）
                    return num < Int128.Zero ? q - Int128.One : q;

                case Rounding.Ceiling:
                    return num > Int128.Zero ? q + Int128.One : q;

                case Rounding.Nearest:
                {
                    // |rem| * 2 と den を比べる。同値点は偶数側（half-to-even）。
                    Int128 twice = (rem < Int128.Zero ? -rem : rem) * 2;
                    if (twice > den) return num > Int128.Zero ? q + Int128.One : q - Int128.One;
                    if (twice < den) return q;
                    // tie: q が偶数ならそのまま、奇数なら絶対値を 1 つ上げて偶数へ倒す
                    bool qEven = (q % 2) == Int128.Zero;
                    if (qEven) return q;
                    return num > Int128.Zero ? q + Int128.One : q - Int128.One;
                }

                default:
                    throw new ArgumentOutOfRangeException(nameof(r), r, "未知の Rounding");
            }
        }

        /// <summary>Int128 → Int64 の narrowing。表現域超過は例外（A-3「飽和させない」）。</summary>
        public static long NarrowToInt64(Int128 v, string site)
        {
            if (v > (Int128)long.MaxValue || v < (Int128)long.MinValue)
                throw new OverflowException($"narrowing overflow at {site}: value out of Int64 range");
            return (long)v;
        }
    }
}

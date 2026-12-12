using System;

namespace Carrier.Core.Market
{
    /// <summary>
    /// IPO 清算価格 `p*` の評価に必要な**厳密整数演算**（32 §11.3・40-01 §7.3）。
    ///
    /// ### なぜ `Exp`／`Log` ではないのか［判断 J-2］
    /// `40-01` §7.3 は `x^y = Exp(y·Log x)` を実装方針として挙げるが、
    /// **`ε = 2.50 = 5/2` は有理数であり、定義式は全指数が整数の形に書き直せる**:
    ///
    /// ```
    ///   p^{1+ε} = ω_IPO · Pool^K · p_ref^ε / n_IPO          （32 §11.3）
    /// ⟺ p^{(a+b)/a} = W · p_ref^{b/a} / n_IPO               （ε = b/a、W = ω_IPO·Pool^K）
    /// ⟺ p^{a+b} · n_IPO^a = W^a · p_ref^b                   （両辺を a 乗）
    ///   a = 2, b = 5 のとき   p^7 · n_IPO² = W² · p_ref^5
    /// ```
    ///
    /// **∴ `p*` は「この不等式を満たす最大の整数 `p`」であり、二分探索で厳密に求まる。**
    /// - **32 §11.3 の精度基準「許容誤差 0」が<u>構成的に</u>満たされる** ——
    ///   近似関数の誤差評価もゴールデンベクタによる固定も要らない。返す値は**厳密な床関数値**である。
    /// - **32 §4.7 #10 の「切り捨て」が定義そのもの**（公開価格を低く ＝ 調達額を少なく ＝ プレイヤー不利側）。
    /// - **浮動小数点・`System.Math` を一切用いない**（C9）。
    ///
    /// ### 表現域
    /// `40-02` 検査点 V-I5 は入力域を **`Pool ≤ 10^12` CU・`n_IPO ≤ 10^8` 株**と通知する。
    /// 右辺 `W² · p_ref^5` は `Int128`（≈ 1.7×10^38）を**超えうる**ため、
    /// 本ファイルは **256 ビットの符号なし整数**（64 ビット × 4 リム）で評価する。
    /// **桁溢れは飽和させず、右辺側は例外**（40-01 A-3「飽和させない。表現域超過は実装欠陥の合図」）。
    /// 左辺は二分探索の上界探索で自然に溢れうるため、**「右辺より大きい」として扱う**（探索は下へ向かう）。
    /// </summary>
    public static class IpoNumerics
    {
        private const int Limbs = 4;   // 64 × 4 = 256 ビット

        /// <summary>
        /// `base^exp` を 256 ビットで累積する。桁溢れしたら `false`（値は不定）。
        /// </summary>
        private static bool TryPow(Span<ulong> acc, long value, int exp)
        {
            if (value < 0) throw new ArgumentOutOfRangeException(nameof(value), value, "value ≥ 0");
            for (int i = 0; i < exp; i++)
                if (!TryMulSmall(acc, (ulong)value)) return false;
            return true;
        }

        /// <summary>`acc *= b`。桁溢れしたら `false`。</summary>
        private static bool TryMulSmall(Span<ulong> acc, ulong b)
        {
            UInt128 carry = UInt128.Zero;
            for (int i = 0; i < Limbs; i++)
            {
                UInt128 t = (UInt128)acc[i] * b + carry;
                acc[i] = (ulong)t;
                carry = t >> 64;
            }
            return carry == UInt128.Zero;
        }

        /// <summary>リム列の大小比較（−1／0／+1）。</summary>
        private static int Compare(ReadOnlySpan<ulong> a, ReadOnlySpan<ulong> b)
        {
            for (int i = Limbs - 1; i >= 0; i--)
            {
                if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
            }
            return 0;
        }

        private static void SetOne(Span<ulong> v)
        {
            for (int i = 0; i < Limbs; i++) v[i] = 0;
            v[0] = 1;
        }

        /// <summary>
        /// `p^(a+b) · n^a ≤ rhs` か。**左辺が 256 ビットを溢れたら「超えている」と判定する**
        /// （右辺は 256 ビットに収まることを <see cref="ClearingPrice"/> が保証済みであるため、
        /// 溢れた左辺は必ず右辺より大きい）。
        /// </summary>
        private static bool LhsWithin(long p, long n, int a, int b, ReadOnlySpan<ulong> rhs)
        {
            Span<ulong> lhs = stackalloc ulong[Limbs];
            SetOne(lhs);
            if (!TryPow(lhs, p, a + b)) return false;
            if (!TryPow(lhs, n, a)) return false;
            return Compare(lhs, rhs) <= 0;
        }

        /// <summary>
        /// 清算価格 `p*`（32 §11.3 の閉形式。**厳密な切り捨て**）。
        ///
        /// <paramref name="w"/> ＝ `⌊ω_IPO · Pool^K_t⌋`（金額 CU）、
        /// <paramref name="pRef"/> ＝ 参照価格（CU／株）、<paramref name="nIpo"/> ＝ 公開株数。
        /// いずれも非負。`w = 0` または `pRef = 0` のとき `p* = 0`。
        /// </summary>
        public static long ClearingPrice(long w, long pRef, long nIpo, int epsNum, int epsDen)
        {
            if (w < 0) throw new ArgumentOutOfRangeException(nameof(w), w, "w ≥ 0");
            if (pRef < 0) throw new ArgumentOutOfRangeException(nameof(pRef), pRef, "p_ref ≥ 0");
            if (nIpo <= 0) throw new ArgumentOutOfRangeException(nameof(nIpo), nIpo, "n_IPO > 0");
            if (epsNum <= 0 || epsDen <= 0) throw new ArgumentOutOfRangeException(nameof(epsNum), "ε > 0");
            if (w == 0 || pRef == 0) return 0;

            int a = epsDen, b = epsNum;

            // 右辺 W^a · p_ref^b。**溢れたら例外**（定義域は呼び出し側の責務。40-01 A-3／A-4）。
            Span<ulong> rhs = stackalloc ulong[Limbs];
            SetOne(rhs);
            if (!TryPow(rhs, w, a) || !TryPow(rhs, pRef, b))
                throw new OverflowException(
                    $"IpoNumerics.ClearingPrice: 右辺が 256 ビットを超えた（w={w}, p_ref={pRef}, ε={b}/{a}）。" +
                    "40-02 V-I5 の入力域（Pool ≤ 10^12・n_IPO ≤ 10^8）を確認すること");

            // 上界を倍々で探す（p = 1 は必ず成立するとは限らないので lo = 0 から）
            long hi = 1;
            while (LhsWithin(hi, nIpo, a, b, rhs))
            {
                if (hi > (long.MaxValue >> 1)) throw new OverflowException("IpoNumerics: 上界探索が発散した");
                hi <<= 1;
            }
            long lo = 0;                       // p = 0 は常に成立
            while (lo < hi - 1)
            {
                long mid = lo + (hi - lo) / 2;
                if (LhsWithin(mid, nIpo, a, b, rhs)) lo = mid; else hi = mid;
            }
            return lo;
        }

        /// <summary>
        /// **`p*` の定義そのものを表明する述語**（テストと常設検査が使う）。
        /// `p^{a+b}·n^a ≤ W^a·p_ref^b` かつ `(p+1)^{a+b}·n^a > W^a·p_ref^b`。
        /// </summary>
        public static bool IsExactFloorRoot(long p, long w, long pRef, long nIpo, int epsNum, int epsDen)
        {
            if (p < 0) return false;
            int a = epsDen, b = epsNum;
            Span<ulong> rhs = stackalloc ulong[Limbs];
            SetOne(rhs);
            if (!TryPow(rhs, w, a) || !TryPow(rhs, pRef, b)) return false;
            return LhsWithin(p, nIpo, a, b, rhs) && !LhsWithin(p + 1, nIpo, a, b, rhs);
        }
    }
}

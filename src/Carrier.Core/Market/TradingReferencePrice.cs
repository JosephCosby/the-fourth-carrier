using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>取引の向き（32 §8.2 の不利側適用）。</summary>
    public enum CapitalSide
    {
        /// <summary>株式を市場へ**出す**側（増資・公募・第三者割当・§9.6 の段階的売出し）→ `min(R_t, P_t)`。</summary>
        Issue = 1,
        /// <summary>株式・持分を**取得する**側（自社株買い・M&amp;A 対価）→ `max(R_t, P_t)`。</summary>
        Acquire = 2,
    }

    /// <summary>
    /// (D) 基準価格（32 §8.1・§8.2）。
    ///
    /// ```
    /// R_t = Σ_{s=t−K+1}^{t} P_s·w_s / Σ_{s=t−K+1}^{t} w_s ,   w_s = max(v_s, v_min)
    /// v_min = 発行済株式数の 0.10%
    /// ```
    ///
    /// ### `v_min` が何を塞いでいるか（32 §8.1）
    /// **`v_min` がなければ、プレイヤーは 1 ティックだけ大量に取引して VWAP をそのティックに支配させられる**
    /// （＝ `R_t` の操作）。`v_min` により**単一ティックの重みは高々 `v_s/(v_s + (K−1)·v_min)`** に抑えられる。
    /// ∴ `v_min = 0` は (D) を空文化させる。**陽性対照 `WithVMin(0)` がこれを示す。**
    /// </summary>
    public static class TradingReferencePrice
    {
        /// <summary>
        /// `R_t` の分子・分母（`Int128`）。**丸めは呼び出し側が向きつきで行う**（32 §4.7 #4:
        /// 売り側基準は切り捨て・買い側基準は切り上げ ＝ §8.2 の不利側と同方向）。
        ///
        /// **`#47 price_hist` の未書込スロットは寄与させない** ——
        /// 未書込は `P_s = 0` で表現されるが、`T16` の価格は常に 1 CU 以上であるため区別できる。
        /// 上場前（`R_t` が未定義。32 §8.1）に呼ぶと分母 0 になり、呼び出し側が例外を受ける。
        /// </summary>
        public static void VwapTerms(WorldState s, int company, in TradingParams p,
                                     out Int128 num, out Int128 den, out int samples)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (company < 0 || company >= Dim.Companies)
                throw new ArgumentOutOfRangeException(nameof(company), company, "company は 0..6");

            long sharesOutstanding = s.S[company];
            // v_min ＝ 発行済株式数の 0.10%（切り捨て。数量は下方向）
            long vMin = (long)DivRound.Div((Int128)sharesOutstanding * p.VMinBpsOfS, (Int128)10_000, Rounding.Floor);
            if (vMin < 0) vMin = 0;

            num = Int128.Zero;
            den = Int128.Zero;
            samples = 0;
            int head = s.PriceHistHead[company];
            for (int back = 1; back <= p.K; back++)
            {
                int slot = ((head - back) % Dim.RingLen + Dim.RingLen) % Dim.RingLen;
                Money price = s.PriceHistPrice[company * Dim.RingLen + slot];
                if (price.Raw <= 0) continue;                       // 未書込（上場前・履歴不足）
                long v = s.PriceHistVol[company * Dim.RingLen + slot];
                long w = v > vMin ? v : vMin;
                if (w <= 0) w = 1;                                   // S = 0 かつ出来高 0 の退化を避ける
                num += (Int128)price.Raw * w;
                den += w;
                samples++;
            }
        }

        /// <summary>
        /// `R_t`（32 §8.1）。`r` は 32 §4.7 #4 の向き（売り側 ＝ Floor・買い側 ＝ Ceiling）。
        /// 履歴が 1 件も無い場合は `false` を返す（上場前は `R_t` が未定義）。
        /// </summary>
        public static bool TryR(WorldState s, int company, in TradingParams p, Rounding r, out Money rt)
        {
            VwapTerms(s, company, in p, out Int128 num, out Int128 den, out int samples);
            if (samples == 0 || den == Int128.Zero) { rt = Money.Zero; return false; }
            rt = new Money(DivRound.NarrowToInt64(DivRound.Div(num, den, r), "TradingReferencePrice.R"));
            return true;
        }

        public static Money AdverseBase(WorldState s, int company, Money pHatPrev, CapitalSide side, in TradingParams p)
        {
            // 32 §4.7 #4: 売り（出す）側は切り捨て、買い（取得）側は切り上げ。いずれも不利側。
            Rounding r = side == CapitalSide.Issue ? Rounding.Floor : Rounding.Ceiling;
            if (!TryR(s, company, in p, r, out Money rt)) return pHatPrev;
            return side == CapitalSide.Issue ? Money.Min(rt, pHatPrev) : Money.Max(rt, pHatPrev);
        }

        /// <summary>
        /// 単一ティックの VWAP 支配率の上界（32 §8.1）。`v_s / (v_s + (K−1)·v_min)`。
        /// **陽性対照が「`v_min = 0` なら支配率が 1 に到達する」ことを示すために公開する。**
        /// 返すのは百分率の bps（切り上げ ＝ 支配率を過小評価しない）。
        /// </summary>
        public static long SingleTickWeightShareBps(long vs, long sharesOutstanding, in TradingParams p)
        {
            long vMin = (long)DivRound.Div((Int128)sharesOutstanding * p.VMinBpsOfS, (Int128)10_000, Rounding.Floor);
            if (vMin < 0) vMin = 0;
            long w = vs > vMin ? vs : vMin;
            Int128 others = (Int128)(p.K - 1) * (vMin > 0 ? vMin : 1);
            Int128 total = w + others;
            if (total == Int128.Zero) return 10_000;
            return (long)DivRound.Div((Int128)w * 10_000, total, Rounding.Ceiling);
        }
    }
}

using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 本業 ROIC の測定実装（FR-711・31 §7.1）。**[Derived]**（状態に持たない）。
    ///
    ///   NOPAT_t   = 営業利益_t × (1 − τ_t)                             丸め #11（切り捨て・利益）
    ///   投下資本_t = 有利子負債_t + 自己資本_t − ( 現金 + 金融資産_t )
    ///                金融資産 ≜ 国債簿価 + AI 競合株の評価額
    ///   ROIC_t    = 4 × NOPAT_t / max( IC_floor , (IC_t + IC_{t−1})/2 )   ［年率］
    ///   ROIC_ma,t = ( Σ_{k=0}^{N_ma−1} ROIC_{t−k} ) / N_ma               N_ma = 8
    ///
    /// **金融資産を分母から除くことが測定の要である**（企画書 §10.2.0）——
    /// 除かなければ株式・国債の大量保有だけで分母が膨らみ、序列制約が自動的に満たされる抜け穴になる。
    /// **周波数免許（A-05 − A-06）は「金融資産」ではないため除外せず算入する**（DM-3・42 §8.3）。
    /// **のれん（A-12 − A-13）も算入する**（42 §8.11.1）。
    /// </summary>
    public static class Roic
    {
        /// <summary>金融資産 ＝ 国債簿価（A-07 ＋ A-08） ＋ AI 競合株の評価額（A-09 ＋ A-10）。</summary>
        /// <remarks>
        /// 31 §7.1 は AI 競合株を**時価評価額**とするが、時価（`P̂`）による評価は
        /// `domains/capital-market/*`（M4）の担当である。本実装は簿価（A-09 ＋ A-10）を用いる。
        /// **FR-711 の受入基準（「金融資産を大量保有しても投下資本が増えない」）は簿価でも成立する。**
        /// </remarks>
        public static Money FinancialAssets(WorldState s, int c)
            => s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A07_GovBond))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A08_AccruedBondInterest))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A09_AiPeerShares))]
             + s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.A10_InvestmentValuationLoss))];

        /// <summary>現金及び現金同等物 ＝ A-01 ＋ A-02（42 裁定 C-3）。</summary>
        public static Money CashAndEquivalents(WorldState s, int c) => s.Cash[c] + s.BidBondLocked[c];

        /// <summary>投下資本（31 §7.1）。</summary>
        public static Money InvestedCapital(WorldState s, int c)
            => s.Debt[c] + BusinessEconomy.Equity(s, c) - (CashAndEquivalents(s, c) + FinancialAssets(s, c));

        /// <summary>NOPAT ＝ 営業利益 × (1 − τ_t)。丸め #11（切り捨て・利益）。</summary>
        public static Money Nopat(Money operatingIncome, Regime regime)
        {
            long tauNum = EconParams.CorporateTaxNum(regime);
            return Round.Floor(operatingIncome, EconParams.TCorpDen - tauNum, EconParams.TCorpDen);
        }

        /// <summary>
        /// ROIC（年率・bps）。分母は期首・期末平均かつ `IC_floor` で下限を切る。
        /// 分母が 0 になりえないため 0 割りは構造的に起こらない。
        /// </summary>
        public static long RoicBps(Money nopat, Money icNow, Money icPrev)
        {
            Money avg = new Money(DivRound.NarrowToInt64(
                DivRound.Div((Int128)icNow.Raw + icPrev.Raw, (Int128)2, Rounding.Floor), "Roic.avg"));
            long denom = avg.Raw < EconParams.IcFloor ? EconParams.IcFloor : avg.Raw;
            // 年率 ＝ 4 × NOPAT / IC。bps 表示のため 10,000 倍する。
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)nopat.Raw * EconParams.TicksPerYear * 10_000, (Int128)denom, Rounding.Floor),
                "Roic.RoicBps");
        }

        /// <summary>ROIC_ma（N_ma = 8 ティックの単純移動平均・bps）。31 §7.1［確定］。</summary>
        public static long MovingAverageBps(ReadOnlySpan<long> roicBpsSeries)
        {
            int n = roicBpsSeries.Length < EconParams.RoicMaTicks
                  ? roicBpsSeries.Length : EconParams.RoicMaTicks;
            if (n <= 0) return 0;
            Int128 sum = Int128.Zero;
            for (int i = 0; i < n; i++) sum += roicBpsSeries[i];
            return DivRound.NarrowToInt64(DivRound.Div(sum, (Int128)n, Rounding.Floor), "Roic.MovingAverage");
        }
    }
}

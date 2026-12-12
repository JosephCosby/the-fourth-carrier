using System;
using Carrier.Core.Model;
using Carrier.Core.Politics;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 信用格付（`docs/core/economy.md` §6.2・FR-719）。
    /// 事業の強さ × 財務の強さの表（S&amp;P「Business Risk/Financial Risk Matrix Expanded」2012-09-18 の Table 1・2）で
    /// ノッチを引き、7 段へ畳む。債務超過は表の外で CCC（同 第 11 項）。
    /// 強さはどちらも 0〜5 で大きいほど良い。ノッチは 0＝AAA〜15＝B− で小さいほど良い。
    /// </summary>
    public static class CreditRating
    {
        public const int StrengthMax = 5;

        // Table 1。行＝事業（Excellent→Vulnerable）、列＝財務（Minimal→Highly Leveraged）。
        // 空欄（組合せが極めてまれ・同 第 12 項）は同じ行の一番近い欄で埋める。"AAA/AA+" は AAA、"B- or below" は B−。
        private static readonly int[,] AnchorNotchTable =
        {
            //  Min  Mod  Int  Sig  Agg  HL
            {   0,   2,   5,   6,   8,   8 },   // Excellent:    AAA  AA   A    A-   BBB  (--)
            {   2,   5,   6,   8,  11,  12 },   // Strong:       AA   A    A-   BBB  BB   BB-
            {   6,   7,   8,  10,  12,  13 },   // Satisfactory: A-   BBB+ BBB  BB+  BB-  B+
            {   9,   9,  10,  11,  12,  14 },   // Fair:         (--) BBB- BB+  BB   BB-  B
            {  11,  11,  11,  12,  13,  15 },   // Weak:         (--) (--) BB   BB-  B+  B-
            {  13,  13,  13,  13,  14,  15 },   // Vulnerable:   (--) (--) (--) B+   B    B-
        };

        // Table 2 の上限（未満なら当てはまる）。Minimal→Aggressive の 5 段。超えたら Highly Leveraged。
        private static readonly long[] DebtToEbitdaUpperX10 = { 15, 20, 30, 40, 50 };
        private static readonly long[] DebtToCapitalUpperPct = { 25, 35, 45, 50, 60 };

        /// <summary>
        /// 財務の強さ（5＝Minimal〜0＝Highly Leveraged）。純有利子負債/EBITDA と 純有利子負債/(純有利子負債＋自己資本) の悪い方。
        /// 純有利子負債 ≤ 0 は Minimal（無借金と、借入を現金が上回る会社が同じ段になり、借入 1 円での崖が無い）。
        /// 損益の履歴が無い（創業直後）ときは資本の比だけで決める。
        /// </summary>
        public static int FinancialStrength(Money netDebt, Money equity, Money ebitdaAnnual, bool hasEarningsHistory)
        {
            if (netDebt.Raw <= 0) return StrengthMax;
            Int128 d = netDebt.Raw;
            Int128 cap = d + equity.Raw;
            int capBand = DebtToCapitalUpperPct.Length;
            if (cap > 0)
                for (int i = 0; i < DebtToCapitalUpperPct.Length; i++)
                    if (d * 100 < DebtToCapitalUpperPct[i] * cap) { capBand = i; break; }

            int ebitdaBand = 0;
            if (hasEarningsHistory)
            {
                ebitdaBand = DebtToEbitdaUpperX10.Length;
                if (ebitdaAnnual.Raw > 0)
                    for (int i = 0; i < DebtToEbitdaUpperX10.Length; i++)
                        if (d * 10 < DebtToEbitdaUpperX10[i] * (Int128)ebitdaAnnual.Raw) { ebitdaBand = i; break; }
            }
            return StrengthMax - (capBand > ebitdaBand ? capBand : ebitdaBand);
        }

        /// <summary>
        /// 事業の強さ（5＝Excellent〜0＝Vulnerable）。加入者の市場シェアと営業利益率の点の和（`EconParams.Rating*`）。
        /// 同じ国・同じ業種の会社だけなので、S&amp;P の事業リスクのうち競争上の地位（規模・収益性）だけを見る。
        /// <paramref name="revenueAnnual"/> ≤ 0（創業直後）は利益率の点を 0 とする。
        /// </summary>
        public static int BusinessStrength(long subscribers, long allSubscribers, Money ebitAnnual, Money revenueAnnual)
        {
            int pts = 0;
            if (allSubscribers > 0)
            {
                Int128 bp = (Int128)subscribers * 10_000;
                pts += bp >= (Int128)EconParams.RatingShareHighBps * allSubscribers ? 2
                     : bp >= (Int128)EconParams.RatingShareMidBps * allSubscribers ? 1
                     : bp >= (Int128)EconParams.RatingShareLowBps * allSubscribers ? 0 : -1;
            }
            if (revenueAnnual.Raw > 0)
            {
                Int128 bp = (Int128)ebitAnnual.Raw * 10_000;
                Int128 rev = revenueAnnual.Raw;
                pts += bp >= EconParams.RatingMarginHighBps * rev ? 2
                     : bp >= EconParams.RatingMarginMidBps * rev ? 1
                     : bp >= 0 ? 0
                     : bp >= -EconParams.RatingMarginMidBps * rev ? -1 : -2;
            }
            int strength = pts + 1;
            return strength < 0 ? 0 : strength > StrengthMax ? StrengthMax : strength;
        }

        /// <summary>
        /// ノッチ（0＝AAA〜15＝B−）。表の値そのもの。安定配当による 1 ノッチの加点は外した
        /// （格付会社の手法に根拠が無く、大きな株主還元はむしろ債権者に悪材料と見られる・realism-finance C2）。
        /// </summary>
        public static int Notch(int business, int financial)
            => AnchorNotchTable[StrengthMax - business, StrengthMax - financial];

        /// <summary>ノッチを 7 段へ畳む（AAA／AA+〜AA−→AA／…／B+〜B−→B）。CCC は表の外（<see cref="Compute"/>）。</summary>
        public static Rating Discretize(int notch)
            => notch <= 0 ? Rating.AAA
             : notch <= 3 ? Rating.AA
             : notch <= 6 ? Rating.A
             : notch <= 9 ? Rating.BBB
             : notch <= 12 ? Rating.BB
             : Rating.B;

        /// <summary>
        /// 会社 <paramref name="c"/> の当ティックの格付（`Tick.T10_Funding` から当ティックの利払記帳の<u>後</u>に呼ぶ。判定記録 113）。
        /// 読む状態: `D_t`・`E_t`・現金（入札保証金 `#76` は含まない・INV-BOND）、`EBIT_ma4`（`[t−4,t−1]`）、
        /// `pl_acc`（直前 `T15` の 1 ティック分。償却 P-06・P-07 と売上 P-01 を 4 倍して年に直す）、加入者、配当実績。
        /// </summary>
        public static Rating Compute(WorldState s, int c) => Explain(s, c).Rating;

        /// <summary>
        /// 格付の内訳（FR-719 の「算出根拠を UI で確認できる」）。<see cref="Compute"/> と同じ入力から同じ格付を返し、
        /// 途中の事業の強さ・財務の強さ・入力の比を添える。
        /// </summary>
        public static Breakdown Explain(WorldState s, int c)
        {
            Money equity = BusinessEconomy.Equity(s, c);
            if (equity.Raw <= 0) return new Breakdown(Rating.CCC, true, 0, 0, 0, null);   // 債務超過は表の外（S&P 同 第 11 項）

            int filled = 0;
            for (int k = 0; k < Dim.EbitMa4Len; k++) if (s.EbitMa4[c * Dim.EbitMa4Len + k].Raw != 0) filled++;
            bool hasHistory = filled > 0;
            Money ebitAnnual = hasHistory
                ? new Money(DivRound.NarrowToInt64(DivRound.Div((Int128)BusinessEconomy.EbitMa4Sum(s, c).Raw * Dim.EbitMa4Len, filled, Rounding.Floor), "CreditRating.Compute"))
                : Money.Zero;

            int pl = c * Dim.PlItems;
            Money da = s.PlAcc[pl + ChartOfAccounts.PlIndex(Ledger.Account.P06_DepreciationEquipment)]
                     + s.PlAcc[pl + ChartOfAccounts.PlIndex(Ledger.Account.P07_AmortizationLicense)];
            Money revenueTick = -s.PlAcc[pl + ChartOfAccounts.PlIndex(Ledger.Account.P01_Revenue)];   // 借方正なので売上は負
            Money ebitdaAnnual = ebitAnnual + new Money(da.Raw * EconParams.TicksPerYear);
            Money revenueAnnual = hasHistory ? new Money(revenueTick.Raw * EconParams.TicksPerYear) : Money.Zero;
            if (c == 0 && hasHistory)
            {
                // 格付け会社は会社が出す決算の数字で格付けする（裏の手 A 系の報告の差・misconduct.md §10）。借入の上乗せは格付けから引くのでそのまま有利になる
                (long adjRev, long adjEbitda) = Governance.Misconduct.ReportedAnnualAdjustment(s);
                ebitAnnual += new Money(adjEbitda);
                ebitdaAnnual += new Money(adjEbitda);
                revenueAnnual += new Money(adjRev);
            }

            long subs = BusinessEconomy.SubscriberTotal(s, c), all = 0;
            for (int k = 0; k < Dim.Companies; k++)
                if (s.CompaniesArr[k].Active) all += BusinessEconomy.SubscriberTotal(s, k);

            Money debt = s.Debt[c];
            bool hasDebt = debt.Raw > 0;
            // 上場前の会社は出資者（ファンド・創業出資者）が支配する。S&P は financial sponsor の支配する会社の財務を比率によらず
            // FS-6＝Highly Leveraged とするのが原則（"Credit FAQ: How We Treat Financial Sponsors In Our Credit Analysis" 2023-11-02）。
            // S&P は保有の長いインフラファンドを sponsor から外すが、ここの出資者は上場で売り抜ける期限つきの組合として数える（economy.md §6.2・判断 20261120-5d30f4d8）
            bool sponsorCapped = !s.CompaniesArr[c].Listed;
            int fin = sponsorCapped ? 0 : FinancialStrength(debt - s.Cash[c], equity, ebitdaAnnual, hasHistory);
            int biz = BusinessStrength(subs, all, ebitAnnual, revenueAnnual);
            int notch = Notch(biz, fin);
            long shareBps = all > 0 ? (long)((Int128)subs * 10_000 / all) : 0;
            long? marginBps = revenueAnnual.Raw > 0 ? (long?)(long)((Int128)ebitAnnual.Raw * 10_000 / revenueAnnual.Raw) : null;
            return new Breakdown(Discretize(notch), false, biz, fin, shareBps, marginBps, sponsorCapped);
        }

        /// <summary><see cref="Explain"/> の結果。強さは 0〜5（5 が良い）。比は bp（切り捨て）。<c>MarginBps</c> は売上の履歴が無いとき null。</summary>
        public readonly struct Breakdown
        {
            public readonly Rating Rating;
            public readonly bool Insolvent;
            public readonly int Business, Financial;
            public readonly long ShareBps;
            public readonly long? MarginBps;
            /// <summary>上場前のため財務を出資者の支配で Highly Leveraged に置いた（比率の表を引いていない）。</summary>
            public readonly bool SponsorCapped;

            public Breakdown(Rating rating, bool insolvent, int business, int financial, long shareBps, long? marginBps, bool sponsorCapped = false)
            {
                Rating = rating; Insolvent = insolvent; Business = business; Financial = financial;
                ShareBps = shareBps; MarginBps = marginBps; SponsorCapped = sponsorCapped;
            }
        }

        /// <summary>
        /// `dividend/ni`（`ni &gt; 0` 前提）を `[0,1]` にクランプした配当性向（`Fx`。`Floor`）。
        /// `Tick.T1_ApplyCommands` の配当実績パスから、当ティックの実現配当を用いた
        /// 「配当性向の実績」（`#40 payout_ratio`／`#117 payout_ratio_hist`）の算出に使う。
        /// 内部は <see cref="ClampedFractionFloor"/> と同一規律（Int128・単発 Floor）。
        /// </summary>
        public static Fx ClampRatioFloor(Money dividend, Money ni)
            => ClampedFractionFloor(dividend.Raw, ni.Raw);

        /// <summary>
        /// `num/den`（`den &gt; 0` 前提）を `[0,1]` にクランプして `Fx` へ丸める（`Floor`。
        /// `QualityIndex.Headroom` と同型の「先にクランプ判定してから 1 回だけ割る」規律）。
        /// </summary>
        private static Fx ClampedFractionFloor(Int128 num, Int128 den)
        {
            if (den <= 0) return Fx.Zero;              // 防御的（呼び出し側は常に den>0 を保証する）
            if (num <= 0) return Fx.Zero;
            if (num >= den) return Fx.One;
            Int128 q = DivRound.Div(num * Fx.OneRaw, den, Rounding.Floor);
            return new Fx(DivRound.NarrowToInt64(q, "CreditRating.ClampedFractionFloor"));
        }
    }
}

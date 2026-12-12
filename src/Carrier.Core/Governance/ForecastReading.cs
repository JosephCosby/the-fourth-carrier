using System.Collections.Generic;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public enum ForecastSection { Gain, Pay, Risk, Detail }
    public enum ForecastRowKind { Share, Quality, Morale, PeopleGain, NetCash, CashSafety, Range, CurrentSpend, FourQuarterSpend, RevenueLoss, Cost, OperatingCf, ProfitMargin, Roe, PriceEffect, CashAfter }
    public enum ForecastRating { None, Favorable, Unfavorable, Neutral }

    public readonly struct ForecastReadingRow
    {
        public readonly ForecastSection Section;
        public readonly ForecastRowKind Kind;
        public readonly ForecastRating Rating;
        public readonly long Value;
        // 読みの幅（起案者の誤差 ε を欄の単位に直した値）。この内の差は中立
        public readonly long Band;

        public ForecastReadingRow(ForecastSection section, ForecastRowKind kind, ForecastRating rating, long value, long band)
        {
            Section = section; Kind = kind; Rating = rating; Value = value; Band = band;
        }
    }

    /// <summary>
    /// 社長の机の見込みの表の行（ringi-spec.md §2.4 の末尾）。得る物・払う物・危うさに有利・不利を付け、ほかの欄は内訳として評価しない。
    /// 同じお金を 2 行以上で評価しない（支出・営業 CF・費用・増収／減収を別々に数えると 1 つの支出が 4〜6 票になり、見込みを読む遊び方が段階 Founding のまま解職された）
    /// </summary>
    public static class ForecastReading
    {
        // ε 点を欄の単位に直す係数（ProposalEstimator.Subjective と同じ: シェア ×5bp・品質と士気 /2・お金は前期売上×ε/1000）
        private const long ShareBpPerPoint = 5;
        private const int PointsPerQualityUnit = 2;
        private const long MoneyPerMillePerPoint = 1000;
        // 資金の安全: 使える額から今期の支出を引いた額が、営業費用のこの期数分を割れば不利（年度の判定の経路 C と同じ使える額）
        public const int SafeOpexQuarters = 2;
        // ROE の行の中立の幅（bp）。ProposalBridge.PointText が「0.1 ポイント未満」と書く 5bp 未満
        public const long RoeBandBp = 4;

        /// <summary>
        /// 今の世界から読む（前期の売上・使える額・直近 1 期の営業費用）。committed は同じ机で先に通した案の今期の支出の和で、使える額から引く。
        /// その案の予約（承認済み・取締役会待ち）は使える額に戻す（予約と今期の支出で同じお金を 2 回引かない）
        /// </summary>
        /// <summary>配当の稟議（18 型）の見込みの行の元: 払った後の ROE の差（bp）・株価の動きの目安（bp・配当落ち）・配当後の現金（保存の型に持たず、読むときに今の世界から当てる）</summary>
        public readonly struct DividendView
        {
            public readonly long RoeBp, PriceBp, CashAfter;
            public DividendView(long roeBp, long priceBp, long cashAfter) { RoeBp = roeBp; PriceBp = priceBp; CashAfter = cashAfter; }
        }

        // 配当の行は今の世界から当てるので、払った後・断った後の稟議（記録の頁）には付けない（配当後の現金から払った額を二重に引き、ROE・株価が次の期の上限で動く）
        private static bool IsDividendOpen(ProposalState p) =>
            p.Kind == ProposalKind.ShareholderReturn && p.Status != ProposalStatus.Executed && p.Status != ProposalStatus.Rejected && p.Status != ProposalStatus.Returned;

        public static ForecastReadingRow[] Rows(WorldState s, ProposalState p, long committed = 0)
        {
            long own = 0;
            if (s.Governance != null)
                foreach (BudgetReservation r in s.Governance.Reservations) if (r.ProposalId == p.Id) own += r.Cash.Raw;
            return Rows(p, new Money(Economy.Sr.Read(s, Economy.Sr.C7_Revenue, 1)), new Money(StarterTemplates.UsableCash(s) + own - committed), new Money(Economy.Sr.Read(s, Economy.Sr.C6_OperatingExpense, 1)),
                IsDividendOpen(p) ? StarterTemplates.ReadDividend(s, p) : (DividendView?)null);
        }

        public static ForecastReadingRow[] Rows(ProposalState p, Money previousRevenue, Money usable, Money quarterOperatingExpense) => Rows(p, previousRevenue, usable, quarterOperatingExpense, null);

        public static ForecastReadingRow[] Rows(ProposalState p, Money previousRevenue, Money usable, Money quarterOperatingExpense, DividendView? dividend)
        {
            ProposalForecast f = p.Forecast;
            int w = f.Width;
            var rows = new List<ForecastReadingRow>();
            Rate(rows, ForecastSection.Gain, ForecastRowKind.Share, f.ShareDeltaBp, w * ShareBpPerPoint);
            Rate(rows, ForecastSection.Gain, ForecastRowKind.Quality, f.QualityDelta, w / PointsPerQualityUnit);
            if (StarterTemplates.IsOrganization(p.Kind))
            {
                // 士気は人事の稟議だけが動かす（ほかの型の士気の値は起案者の誤差だけ）
                Rate(rows, ForecastSection.Gain, ForecastRowKind.Morale, f.MoraleDelta, w / PointsPerQualityUnit);
                long gain = PeopleGain(p);
                rows.Add(new ForecastReadingRow(ForecastSection.Gain, ForecastRowKind.PeopleGain, gain > 0 ? ForecastRating.Favorable : ForecastRating.None, gain, 0));
            }
            // 配当は払うと自己資本が減って ROE が上がる（年度計画の柱 3 の印に効く）。0.05 ポイント未満の差は表に「0.1 ポイント未満」と出る大きさで、有利とは言わない（実測 4〜16bp）
            if (dividend.HasValue) Rate(rows, ForecastSection.Gain, ForecastRowKind.Roe, dividend.Value.RoeBp, RoeBandBp);
            long revenue = previousRevenue.Raw > 0 ? previousRevenue.Raw : 0;
            Rate(rows, ForecastSection.Pay, ForecastRowKind.NetCash, f.CashFlowDelta.Raw - f.CapitalLocked.Raw, revenue * w / MoneyPerMillePerPoint);
            long room = usable.Raw - QuarterSpend(p) - SafeOpexQuarters * quarterOperatingExpense.Raw;
            // 足りるときも有利にはしない（票を水増ししない）
            rows.Add(new ForecastReadingRow(ForecastSection.Risk, ForecastRowKind.CashSafety, room < 0 ? ForecastRating.Unfavorable : ForecastRating.Neutral, room, 0));
            rows.Add(new ForecastReadingRow(ForecastSection.Risk, ForecastRowKind.Range, ForecastRating.None, w, 0));
            Plain(rows, ForecastRowKind.CurrentSpend, f.CurrentQuarterSpend.Raw);
            Plain(rows, ForecastRowKind.FourQuarterSpend, f.FourQuarterSpend.Raw);
            Plain(rows, ForecastRowKind.RevenueLoss, f.RevenueLoss.Raw);
            Plain(rows, ForecastRowKind.Cost, f.CostDelta.Raw);
            Plain(rows, ForecastRowKind.OperatingCf, f.CashFlowDelta.Raw);
            Plain(rows, ForecastRowKind.ProfitMargin, f.ProfitMarginDeltaBp);
            if (dividend.HasValue)
            {
                Plain(rows, ForecastRowKind.PriceEffect, dividend.Value.PriceBp);
                Plain(rows, ForecastRowKind.CashAfter, dividend.Value.CashAfter);
            }
            return rows.ToArray();
        }

        /// <summary>今期に出ていく現金（資金繰りの防衛の CurrentQuarterSpend は借入・国債売却で入る現金なので負・上場の申請は 0）</summary>
        public static long QuarterSpend(ProposalState p) =>
            p.Kind == ProposalKind.LiquidityDefense ? -p.Forecast.CurrentQuarterSpend.Raw
            : p.Kind == ProposalKind.CapitalRaise ? 0
            : p.Forecast.CurrentQuarterSpend.Raw;

        /// <summary>有利の行の数と不利の行の数（評価の付く行だけ・中立と内訳は数えない）</summary>
        public static (int Favorable, int Unfavorable) Count(ForecastReadingRow[] rows)
        {
            int fav = 0, unfav = 0;
            foreach (ForecastReadingRow r in rows)
            {
                if (r.Rating == ForecastRating.Favorable) fav++;
                else if (r.Rating == ForecastRating.Unfavorable) unfav++;
            }
            return (fav, unfav);
        }

        // 人事の稟議の得る物: 採用は人数、研修・職場の更新は 1 件（表の外にあった得る物・core-proposal-generator.md）
        private static long PeopleGain(ProposalState p)
        {
            long n = 0;
            foreach (ProposalAction a in p.Actions)
                if (a.CommandId == GovernanceConstants.CommandIdPayOrganizationCost) n += a.Quantity > 0 ? a.Quantity : 1;
            return n;
        }

        private static void Rate(List<ForecastReadingRow> rows, ForecastSection section, ForecastRowKind kind, long value, long band)
        {
            ForecastRating r = value > band ? ForecastRating.Favorable : value < -band ? ForecastRating.Unfavorable : ForecastRating.Neutral;
            rows.Add(new ForecastReadingRow(section, kind, r, value, band));
        }

        private static void Plain(List<ForecastReadingRow> rows, ForecastRowKind kind, long value)
            => rows.Add(new ForecastReadingRow(ForecastSection.Detail, kind, ForecastRating.None, value, 0));
    }
}

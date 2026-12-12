using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;

namespace Carrier.Play
{
    // 画面の代わりの文字の表示。値はどれも Core の世界から読む（画面の字と同じ元）
    internal static class View
    {
        private const int Player = 0;
        private const int QuartersPerYear = 4;
        // 創業から始めた対局は 1年度から、IPO 直前の始まりは 7年度から（Unity の GameRun.FirstYearOf と同じ）
        private const int EstablishedFirstYear = 7;
        private const int FoundingFirstYear = 1;

        public static string Render(Game g)
        {
            WorldState s = g.World;
            var b = new StringBuilder();
            int p = g.Meta.Period;
            int firstYear = s.FoundedTick >= 0 ? FoundingFirstYear : EstablishedFirstYear;
            b.AppendLine("== 期 " + p + "/16（" + (firstYear + (p - 1) / QuartersPerYear) + "年度 第" + ((p - 1) % QuartersPerYear + 1) + "四半期）seed " + g.Meta.Seed);
            foreach (string line in g.Meta.LastLog) b.AppendLine("  前の期の決裁 " + line);
            foreach (string line in g.Meta.LastClose) b.AppendLine("  " + line);
            foreach (string line in g.Meta.Board) b.AppendLine("  取締役会 " + line);
            if (g.Meta.Ended.Length > 0)
            {
                b.AppendLine("** 終わり: " + g.Meta.Ended);
                Company(b, s);
                Plan(b, s);
                return b.ToString();
            }
            Company(b, s);
            Plan(b, s);
            Proposals(b, s);
            return b.ToString();
        }

        private static void Company(StringBuilder b, WorldState s)
        {
            long subs = BusinessEconomy.SubscriberTotal(s, Player);
            long all = 0;
            for (int c = 0; c < Dim.Companies; c++) if (s.CompaniesArr[c].Active) all += BusinessEconomy.SubscriberTotal(s, c);
            b.AppendLine("[会社] 現金 " + Program.Dollars(s.Cash[Player].Raw)
                + "・加入者 " + (subs / 10000.0).ToString("0.0", CultureInfo.InvariantCulture) + "万人"
                + "・全国シェア " + (all > 0 ? (100.0 * subs / all).ToString("0.0", CultureInfo.InvariantCulture) : "-") + "%"
                + "・前の期の売上 " + Program.Dollars(Sr.Read(s, Sr.C7_Revenue, 1))
                + "・営業利益 " + Program.Dollars(Sr.Read(s, Sr.C8_OperatingIncome, 1))
                + "・営業 CF " + Program.Dollars(Sr.Read(s, Sr.C9_OperatingCf, 1)));
            var prices = new List<string>();
            for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    long own = s.P[WorldState.IdxCMS(Player, m, seg)].Raw;
                    long rival = CompetitorMeanPrice(s, m, seg);
                    if (own <= 0) continue;
                    prices.Add("地域" + m + "区分" + (seg + 1) + " 自社 " + Program.Dollars(own) + "／他社平均 " + (rival > 0 ? Program.Dollars(rival) : "-"));
                }
            b.AppendLine("[料金（1 加入者・四半期）] " + string.Join("・", prices));
        }

        private static void Plan(StringBuilder b, WorldState s)
        {
            FiscalPlanView v = FiscalPlanView.Read(s);
            b.AppendLine("[年度計画] 判定済み " + v.JudgedYears + " 年度・うち未達 " + v.MissedYears + "（数えるのは 8〜10年度。7年度は慣らしで数えない。8〜10年度に 1 年度でも未達があると勝てない）"
                + "・解職の段階 " + StageName(v.Stage) + "・連続未達 " + v.MissStreak + (v.MotionPending ? "・解職の議案あり" : string.Empty)
                + "・年度の判定まで " + v.QuartersToJudgment + " 期" + (v.IsTrainingYear ? "（慣らしの年: 売上を保てば達成）" : string.Empty));
            for (int i = 0; i < v.PillarCount; i++)
            {
                FiscalPillarView x = v.Pillars[i];
                b.AppendLine("  柱" + (i + 1) + " " + PillarName(x.Id) + ": 基準 " + PillarValue(x.Id, x.B) + " → 目標 " + PillarValue(x.Id, x.T)
                    + "・今年度の見込み（ここまでの期の年換算） " + (x.ForecastValid ? PillarValue(x.Id, x.X) + "（達成度 " + Percent(x.Achievement) + "%・100% 以上で達成・80% 未満で未達）" : "まだ無い"));
            }
        }

        private static void Proposals(StringBuilder b, WorldState s)
        {
            List<ProposalState> list = Decidable(s);
            b.AppendLine("[社長の机の稟議 " + list.Count + " 件]（決め方: turn <dir> \"ID=a ID=r ...\"・a 承認・r 却下・ret 差し戻し・h 保留（差し戻し 3 回の後）・書かない稟議は次の期へ持ち越し）");
            foreach (ProposalState p in list)
            {
                ProposalForecast f = p.Forecast;
                var parts = new List<string>();
                if (f.CurrentQuarterSpend.Raw != 0) parts.Add((p.Kind == ProposalKind.LiquidityDefense ? "入金 " : "今期の支出 ") + Program.Dollars(f.CurrentQuarterSpend.Raw));
                if (f.FourQuarterSpend.Raw > 0 && f.FourQuarterSpend.Raw != f.CurrentQuarterSpend.Raw) parts.Add("1 年の支出 " + Program.Dollars(f.FourQuarterSpend.Raw));
                if (f.ShareDeltaBp != 0) parts.Add("シェア " + Signed(f.ShareDeltaBp / 100.0, "0.00") + "pt");
                if (f.ProfitMarginDeltaBp != 0) parts.Add("営業利益率 " + Signed(f.ProfitMarginDeltaBp / 100.0, "0.00") + "pt");
                if (f.QualityDelta != 0) parts.Add("品質 " + Signed(f.QualityDelta, "0") + "点");
                if (f.MoraleDelta != 0) parts.Add("士気 " + Signed(f.MoraleDelta, "0") + "点");
                if (f.CashFlowDelta.Raw != 0) parts.Add("営業 CF " + Program.Dollars(f.CashFlowDelta.Raw));
                if (f.FixedCostDelta.Raw != 0) parts.Add("現金余力 " + Program.Dollars(f.FixedCostDelta.Raw));
                if (f.RevenueLoss.Raw != 0) parts.Add(f.RevenueLoss.Raw > 0 ? "減収 " + Program.Dollars(f.RevenueLoss.Raw) : "増収 " + Program.Dollars(-f.RevenueLoss.Raw));
                if (f.CostDelta.Raw != 0) parts.Add("費用 " + Program.Dollars(f.CostDelta.Raw));
                var actions = new List<string>();
                foreach (ProposalAction a in p.Actions)
                    if (a.CommandId == GovernanceConstants.CommandIdSetPlanPrice)
                        actions.Add("地域" + a.Target0 + "区分" + (a.Target1 + 1) + "の料金を " + Program.Dollars(s.P[WorldState.IdxCMS(Player, a.Target0, a.Target1)].Raw) + " → " + Program.Dollars(a.Amount.Raw));
                string rival = GovernanceFlow.PriceRivals(s, p, true).Count > 0 ? "・同じ料金の承認済みがあり承認できない"
                    : GovernanceFlow.PriceRivals(s, p, false).Count > 0 ? "・同じ料金を変える未決の案 " + string.Join("/", GovernanceFlow.PriceRivals(s, p, false).ConvertAll(x => x.Id.ToString(CultureInfo.InvariantCulture))) + " と先に承認した 1 件だけ通る"
                    : string.Empty;
                b.AppendLine("  " + p.Id + " " + KindName(p.Kind) + (p.RegionId >= 0 ? "（地域" + p.RegionId + "）" : string.Empty) + "・第" + p.Version + "版"
                    + "・見込み（承認しない場合との 4 期の差）: " + (parts.Count == 0 ? "なし" : string.Join("・", parts))
                    + (actions.Count > 0 ? "・中身: " + string.Join("・", actions) : string.Empty) + rival);
            }
        }

        // 他社の平均料金（StarterTemplates.CompetitorMeanPrice と同じ式。Core では internal）
        private static long CompetitorMeanPrice(WorldState s, int m, int seg)
        {
            long sum = 0;
            int count = 0;
            for (int c = 1; c < Dim.Companies; c++)
            {
                long v = s.P[WorldState.IdxCMS(c, m, seg)].Raw;
                if (s.CompaniesArr[c].Active && v > 0) { sum += v; count++; }
            }
            return count == 0 ? 0 : sum / count;
        }

        // 社長が決裁できる状態（GameRun.IsDecidable と同じ）
        public static List<ProposalState> Decidable(WorldState s) => s.Governance.Proposals.FindAll(p =>
            (p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted || p.Status == ProposalStatus.WaitingPresident || p.Status == ProposalStatus.WaitingReDecision)
            && !s.Governance.Proposals.Exists(y => y.SeriesId == p.SeriesId && y.Version > p.Version));

        public static string[] CloseSummary(WorldState before, WorldState after, int rejected)
        {
            var lines = new List<string> { "期を閉じた: 現金 " + Program.Dollars(before.Cash[Player].Raw) + " → " + Program.Dollars(after.Cash[Player].Raw) + (rejected > 0 ? "・実行されなかった命令 " + rejected : string.Empty) };
            FiscalPlanState f = after.FiscalPlan;
            if (f.JudgedYears > before.FiscalPlan.JudgedYears)
                lines.Add("年度の判定: " + (f.LastVerdict == 0 ? "達成" : f.LastVerdict == 1 ? "ぎりぎり" : "未達") + "（判定済み " + f.JudgedYears + "・未達 " + f.MissedYears + "）");
            return lines.ToArray();
        }

        public static string KindName(ProposalKind k) => k switch
        {
            ProposalKind.CoreRegionAcquisition => "重点地域の獲得",
            ProposalKind.RegulatoryCompliance => "制度対応（義務の網）",
            ProposalKind.SpectrumAcquisition => "周波数確保",
            ProposalKind.CapitalIncrease => "増資",
            ProposalKind.ShareholderReturn => "株主還元（配当）",
            ProposalKind.PriceRevision => "料金の見直し（値上げ）",
            ProposalKind.CostReview => "費用の見直し（広告）",
            ProposalKind.LowPriceService => "低価格プラン",
            ProposalKind.ValueUpgrade => "上位プランの価値向上",
            ProposalKind.CompetitorCounter => "競合対抗の値下げ",
            ProposalKind.CongestionRelief => "混雑の解消（設備）",
            ProposalKind.Promotion => "販促",
            ProposalKind.OutOfCoverageExpansion => "圏外の解消（設備）",
            ProposalKind.ChurnPrevention => "解約の防止",
            ProposalKind.LiquidityDefense => "資金繰りの防衛（借入・国債）",
            ProposalKind.CapitalRaise => "上場の申請",
            ProposalKind.Hire => "採用",
            ProposalKind.Training => "研修",
            ProposalKind.Renewal => "職場の更新",
            ProposalKind.ExternalHire => "課長の中途採用",
            _ => k.ToString(),
        };

        private static string StageName(int stage) => stage switch { 0 => "平常", 1 => "懸念", 2 => "予告", 3 => "最終通知", 4 => "議案", _ => stage.ToString(CultureInfo.InvariantCulture) };

        private static string PillarName(int id) => id switch { 1 => "売上（年換算）", 2 => "EBITDA（年換算）", 3 => "ROE", _ => "柱" + id };

        private static string PillarValue(int id, long raw) => id == 3 ? ((double)raw / Fx.OneRaw).ToString("0.0", CultureInfo.InvariantCulture) + "%" : Program.Dollars(raw);

        private static string Percent(Fx v) => ((double)v.Raw / Fx.OneRaw).ToString("0", CultureInfo.InvariantCulture);

        private static string Signed(double v, string format) => (v > 0 ? "+" : string.Empty) + v.ToString(format, CultureInfo.InvariantCulture);
    }
}

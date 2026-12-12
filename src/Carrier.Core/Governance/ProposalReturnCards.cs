using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    // 差し戻しの理由の札（ringi-spec §4.1 の非人事の基本理由 4 つ）。None は札なしで、今までどおり費用 8 割の変換（ProposalPresidentDecision.Return）。
    public enum ReturnCardKind { None = 0, Cost = 1, Evidence = 2, Quality = 3, Target = 4 }

    // 札が押せない理由（None なら押せる）。Personnel は §12 の理由で扱う人事の稟議、Request は版・人物・状態が決裁できる形でない。
    public enum ReturnCardError { None, Request, LimitReached, Personnel, NotApplicable, NoConversion, NoForecaster, NoBias, NoAdIncrease, NoCapex, TooSmall, Unsafe, NoTarget, AlreadyBest, NoOtherCandidate }

    public struct ReturnCardOption
    {
        public ReturnCardKind Card;
        public ReturnCardError Error;
        public bool Available => Error == ReturnCardError.None;
    }

    internal struct ReturnConversion
    {
        public ReturnCardError Error;
        public List<ProposalAction> Actions;
        public ProposalForecast Forecast;
        public int RegionId;
        public int SegmentId;
    }

    // 97-ringi-spec §4.1 の理由の札による束の作り直し。ここは状態を変えない（確定は ProposalPresidentDecision.Return）。
    // 仕様に式が無い所は PL 裁定（scratch/dec097/return-cards/answer.md）。根拠: 表示−真の全差の半減（ε と b は保存されていない）。品質: 広告の増額幅の 2 割を a(Y) の逆で Money にして設備へ。対象: 現在の必要度最大。
    public static class ProposalReturnCards
    {
        private const int Player = 0;
        private const int MoveTenths = 2;
        private static readonly ReturnCardKind[] All = { ReturnCardKind.Cost, ReturnCardKind.Evidence, ReturnCardKind.Quality, ReturnCardKind.Target };

        // 稟議ごとに 4 枚それぞれの可否と理由。画面は押せない札を押せない形で出す。状態は変えない。
        public static List<ReturnCardOption> List(WorldState s, ProposalDecisionRequest req)
        {
            var list = new List<ReturnCardOption>();
            ReturnCardError gate = ReturnCardError.None;
            int index;
            if (ProposalPresidentDecision.Validate(s, req, out index) != DecisionOutcome.Ok) gate = ReturnCardError.Request;
            else if (ProposalPresidentDecision.ReturnedCount(s.Governance, s.Governance.Proposals[index], s.Tick) >= ProposalPresidentDecision.ReturnLimit) gate = ReturnCardError.LimitReached;
            foreach (ReturnCardKind card in All)
                list.Add(new ReturnCardOption { Card = card, Error = gate != ReturnCardError.None ? gate : Convert(s, s.Governance.Proposals[index], card).Error });
            return list;
        }

        internal static ReturnConversion Convert(WorldState s, ProposalState p, ReturnCardKind card)
        {
            var c = new ReturnConversion { Actions = p.Actions, Forecast = p.Forecast, RegionId = p.RegionId, SegmentId = p.SegmentId };
            if (p.Kind == ProposalKind.Hire) c.Error = card == ReturnCardKind.Target ? HireDestination(s, p, ref c) : ReturnCardError.Personnel;
            else if (AppointBundle.IsAppointKind(p.Kind)) c.Error = Recommend(s, p, card, ref c);
            else if (StarterTemplates.IsOrganization(p.Kind)) c.Error = ReturnCardError.Personnel;
            else if (card == ReturnCardKind.Cost) c = Cost(s, p);
            else if (card == ReturnCardKind.Evidence) c.Error = Evidence(s, p, ref c);
            else if ((card == ReturnCardKind.Quality || card == ReturnCardKind.Target) && (p.Kind == ProposalKind.LiquidityDefense || p.Kind == ProposalKind.CapitalRaise || p.Kind == ProposalKind.LoanRepayment)) c.Error = ReturnCardError.NotApplicable;
            else if (card == ReturnCardKind.Quality) c.Error = Quality(s, p, ref c);
            else if (card == ReturnCardKind.Target) c.Error = Target(s, p, ref c);
            else c.Error = ReturnCardError.NotApplicable;
            return c;
        }

        // 費用＝規模 80%。束の各行に「8 割を残す」を順に当て、変換できた行だけ反映する（札なしの差し戻しと同じ）。
        internal static ReturnConversion Cost(WorldState s, ProposalState p)
        {
            // 地域と客層も写す（見込みの作り直しはこの範囲を測る。写さないと既定の地域 0・客層 0 を測り、地域 0 以外の案では「費用を絞る」の効き目の減りが見込みに出なかった・20261208-a2443c5c の k7）
            var probe = new ProposalState { Kind = p.Kind, RegionId = p.RegionId, SegmentId = p.SegmentId, DueTick = p.DueTick, Actions = p.Actions, Forecast = p.Forecast };
            for (int i = 0; i < p.Actions.Count; i++)
            {
                var card = new ConditionSelection { ActionId = p.Actions[i].Sequence, TargetId = p.Actions[i].Target0, Tenths = 8, Verb = (int)ConditionVerb.Keep };
                ProposalRewriteResult r = ProposalRewrite.TryRewrite(s, probe, card);
                if (r.Error != RewriteError.None) continue;
                probe.Actions = r.Actions;
                probe.Forecast = r.Forecast;
            }
            bool none = ReferenceEquals(probe.Actions, p.Actions);
            return new ReturnConversion { Error = none ? ReturnCardError.NoConversion : ReturnCardError.None, Actions = probe.Actions, Forecast = probe.Forecast, RegionId = p.RegionId, SegmentId = p.SegmentId };
        }

        private static ReturnCardError Evidence(WorldState s, ProposalState p, ref ReturnConversion c)
        {
            List<ICommand>? bundle;
            if (!ProposalEstimator.Default.CanEstimate(s)) return ReturnCardError.NoForecaster;
            if (!CommandBundleExecutor.TryBuild(p, out bundle)) return ReturnCardError.NoConversion;
            ProposalForecast truth = ProposalEstimator.Default.EstimateOne(s, p);
            int share = p.Forecast.ShareDeltaBp - truth.ShareDeltaBp;
            int margin = p.Forecast.ProfitMarginDeltaBp - truth.ProfitMarginDeltaBp;
            if (share == 0 && margin == 0) return ReturnCardError.NoBias;
            c.Forecast.ShareDeltaBp = truth.ShareDeltaBp + share / 2;
            c.Forecast.ProfitMarginDeltaBp = truth.ProfitMarginDeltaBp + margin / 2;
            return ReturnCardError.None;
        }

        // 採用の差し戻しは配属先の変更だけ（97-ringi-design-rev1 §5「採用は『その人を採る』稟議」）。人数・費用は変えず（採用者の削減・差し替えは禁止）、
        // 行き先は不足（必要作業 ÷ 100 − 員数）が最大の部署（対象の札＝必要度最大の人事版・同点は部署 Id 昇順）。初任役職は Core に持ち物が無く変えられない。
        private static ReturnCardError HireDestination(WorldState s, ProposalState p, ref ReturnConversion c)
        {
            int at = p.Actions.FindIndex(a => a.OrganizationEffect == OrganizationEffectKind.Hire);
            if (at < 0) return ReturnCardError.NoConversion;
            int best = -1;
            long bestShortage = 0;
            foreach (DepartmentState d in s.Governance.Departments)
            {
                long shortage = d.RequiredWork / 100 - d.EmployeeCount;
                if (shortage > bestShortage || (shortage == bestShortage && shortage > 0 && d.Id < best)) { best = d.Id; bestShortage = shortage; }
            }
            if (best < 0) return ReturnCardError.NoTarget;
            if (best == p.Actions[at].OrganizationTargetId) return ReturnCardError.AlreadyBest;
            var acts = new List<ProposalAction>(p.Actions);
            ProposalAction a = acts[at];
            a.Target0 = best;
            a.OrganizationTargetId = best;
            acts[at] = a;
            c.Actions = acts;
            return ReturnCardError.None;
        }

        // 部長の増員・中途の課長採用の差し戻しは、固定済みの候補（束の Appoint 行）から推薦者を選び直す（rev1 §5「任命・昇進の候補者方式」）。乱数で補充せず、いまも有効（AppointBundle.StillValid）で、同じ系列の前の版が推薦した人でもない人だけが対象。
        // 札ごとの基準は費用＝給与の増分が最小、根拠＝推薦点が最大（同点は役員 Id 昇順）。品質・対象と札なしは基準が仕様に無いので無効（要確認）。
        private static ReturnCardError Recommend(WorldState s, ProposalState p, ReturnCardKind card, ref ReturnConversion c)
        {
            if (card != ReturnCardKind.Cost && card != ReturnCardKind.Evidence) return ReturnCardError.NotApplicable;
            GovernanceState g = s.Governance;
            var asked = new HashSet<int>();
            foreach (ProposalState x in g.Proposals) if (x.SeriesId == p.SeriesId && x.Version <= p.Version) asked.Add(AppointBundle.SelectedId(x));
            int pick = -1;
            for (int i = 0; i < p.Actions.Count; i++)
            {
                ProposalAction a = p.Actions[i];
                if (a.OrganizationEffect != OrganizationEffectKind.Appoint || asked.Contains(a.OrganizationTargetId)) continue;
                if (!AppointBundle.StillValid(g, p.Kind, a.OrganizationTargetId)) continue;
                if (pick < 0 || Precedes(card, a, p.Actions[pick])) pick = i;
            }
            if (pick < 0) return ReturnCardError.NoOtherCandidate;
            var acts = new List<ProposalAction>(p.Actions);
            for (int i = 0; i < acts.Count; i++)
            {
                ProposalAction a = acts[i];
                if (a.OrganizationEffect == OrganizationEffectKind.Appoint) a.RateBp = i == pick ? 1 : 0;
                acts[i] = a;
            }
            Money spend = acts[pick].Amount;
            c.Actions = acts;
            c.Forecast.CurrentQuarterSpend = spend;
            c.Forecast.FourQuarterSpend = spend * 4;
            c.Forecast.AuthorityAmount = spend;
            return ReturnCardError.None;
        }

        private static bool Precedes(ReturnCardKind card, ProposalAction a, ProposalAction b)
        {
            if (card == ReturnCardKind.Cost && a.Amount.Raw != b.Amount.Raw) return a.Amount.Raw < b.Amount.Raw;
            if (a.Quantity != b.Quantity) return a.Quantity > b.Quantity;
            return a.OrganizationTargetId < b.OrganizationTargetId;
        }

        private static ReturnCardError Quality(WorldState s, ProposalState p, ref ReturnConversion c)
        {
            var acts = new List<ProposalAction>(p.Actions);
            long revenue = Sr.Read(s, Sr.C7_Revenue, 1);
            long moved = 0;
            for (int i = 0; i < acts.Count; i++)
            {
                if (acts[i].CommandId != GovernanceConstants.CommandIdSetAdBudget) continue;
                long delta = acts[i].RateBp - acts[i].Quantity;
                if (delta < 0) return ReturnCardError.NoAdIncrease;
                if (delta == 0) continue;
                long k = delta * MoveTenths / 10;
                long money = ProposalRewrite.AdSpend(revenue, k);
                if (k <= 0 || money <= 0) return ReturnCardError.TooSmall;
                ProposalAction ad = acts[i];
                ad.RateBp -= (int)k;
                acts[i] = ad;
                moved += money;
            }
            if (moved == 0) return ReturnCardError.NoAdIncrease;
            int capex = acts.FindIndex(x => x.CommandId == GovernanceConstants.CommandIdPlaceCapex);
            if (capex < 0) return ReturnCardError.NoCapex;
            ProposalAction a = acts[capex];
            a.Amount = new Money(a.Amount.Raw + moved);
            acts[capex] = a;
            return Finish(s, p, acts, ref c);
        }

        private static ReturnCardError Target(WorldState s, ProposalState p, ref ReturnConversion c)
        {
            int region, segment;
            // 束の稟議（複数地域・32 点の 8）は 1 地域へ付け替えると同じ地域の料金が重なるので、対象の札は使えない
            if (p.RegionId < 0 || ProposalGenerator.BundleRegions(p).Count > 1 || !ProposalGenerator.TryMaxNeedTarget(s, p.Kind, out region, out segment)) return ReturnCardError.NoTarget;
            if (region == p.RegionId && segment == p.SegmentId) return ReturnCardError.AlreadyBest;
            var acts = new List<ProposalAction>(p.Actions);
            ProposalGenerator.Retarget(s, acts, region, segment);
            if (acts.SequenceEqual(p.Actions)) return ReturnCardError.NoConversion;
            c.RegionId = region;
            c.SegmentId = segment;
            return Finish(s, p, acts, ref c);
        }

        // 束が変わる札の共通の仕上げ: 機械的に不可なら無効、費用・権限判定額と（予測器があれば）見込みを作り直す。
        private static ReturnCardError Finish(WorldState s, ProposalState p, List<ProposalAction> acts, ref ReturnConversion c)
        {
            if (!StarterTemplates.IsMechanicallyValid(s, new ProposalState { Kind = p.Kind, Actions = acts })) return ReturnCardError.Unsafe;
            c.Actions = acts;
            c.Forecast = ProposalRewrite.Spend(p, acts);
            if (ProposalEstimator.Default.CanEstimate(s)) c.Forecast = ProposalEstimator.Reforecast(s, p, acts, c.Forecast, c.RegionId, c.SegmentId);
            return ReturnCardError.None;
        }
    }
}

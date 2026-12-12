using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public static class CirculationService
    {
        public static void Add(GovernanceState g, int proposalId, int version, int officerId, TickIndex quarter)
        {
            if (g.Circulations.Exists(x => x.ProposalId == proposalId && x.Version == version && x.OfficerId == officerId)) return;
            g.Circulations.Add(new CirculationState { ProposalId = proposalId, Version = version, OfficerId = officerId, CirculatedQuarter = quarter, ObjectionDueQuarter = new TickIndex(quarter.Value + 2) });
        }

        public static bool View(GovernanceState g, int proposalId, int version, int officerId, TickIndex quarter)
        {
            int i = g.Circulations.FindIndex(x => x.ProposalId == proposalId && x.Version == version && x.OfficerId == officerId);
            if (i < 0 || g.Circulations[i].UnreadClosedQuarter.Value != 0) return false;
            CirculationState x = g.Circulations[i];
            if (x.ViewedQuarter.Value == 0) { x.ViewedQuarter = quarter; g.Circulations[i] = x; }
            return true;
        }

        // §5.2: Q+2 期の開始で未閲だけを綴じる。異議は実行を巻き戻さない別の変更稟議である。
        public static void CloseUnread(GovernanceState g, TickIndex quarter)
        {
            for (int i = 0; i < g.Circulations.Count; i++)
            {
                CirculationState x = g.Circulations[i];
                if (x.ViewedQuarter.Value == 0 && x.UnreadClosedQuarter.Value == 0 && quarter.Value >= x.ObjectionDueQuarter.Value) { x.UnreadClosedQuarter = quarter; g.Circulations[i] = x; }
            }
        }

        public static bool CanObject(GovernanceState g, int proposalId, int version, int officerId, TickIndex quarter)
        {
            int i = g.Circulations.FindIndex(x => x.ProposalId == proposalId && x.Version == version && x.OfficerId == officerId);
            return i >= 0 && g.Circulations[i].ViewedQuarter.Value != 0 && quarter.Value < g.Circulations[i].ObjectionDueQuarter.Value;
        }

        public static void SubmitOpinion(GovernanceState g, int proposalId, int officerId, ProposalKind kind, TickIndex quarter, int adjustment)
        {
            int i = g.Opinions.FindIndex(x => x.OfficerId == officerId && x.Kind == kind);
            var x = new OpinionState { ProposalId = proposalId, OfficerId = officerId, Kind = kind, SubmittedQuarter = quarter, Adjustment = GovernanceMath.Max(-5, GovernanceMath.Min(5, adjustment)) };
            if (i < 0) g.Opinions.Add(x);
            else if (g.Opinions[i].SubmittedQuarter.Value <= quarter.Value) g.Opinions[i] = x;
        }

        public static int OpinionAdjustment(GovernanceState g, int officerId, ProposalKind kind, TickIndex quarter)
        {
            int i = g.Opinions.FindIndex(x => x.OfficerId == officerId && x.Kind == kind);
            return i >= 0 && g.Opinions[i].SubmittedQuarter.Value + 1 == quarter.Value ? g.Opinions[i].Adjustment : 0;
        }

        public static void EvaluateIdle(GovernanceState g, TickIndex completedQuarter)
        {
            for (int i = 0; i < g.Officers.Count; i++)
            {
                int officer = g.Officers[i].Id;
                int row = g.CirculationIdles.FindIndex(x => x.OfficerId == officer);
                OfficerCirculationIdle x = row < 0 ? new OfficerCirculationIdle { OfficerId = officer } : g.CirculationIdles[row];
                if (x.LastEvaluatedQuarter.Value >= completedQuarter.Value) continue;
                bool hasDocument = false;
                bool viewed = false;
                for (int c = 0; c < g.Circulations.Count; c++)
                {
                    CirculationState circulation = g.Circulations[c];
                    if (circulation.OfficerId != officer) continue;
                    if (circulation.ViewedQuarter.Value == completedQuarter.Value) viewed = true;
                    // 閲覧できる自分の回覧がその期にあったか: 置かれた期から、閲を受けるか未読で閉じる期の前まで（54 点の 117・ringi-spec の放置期数）
                    bool unviewedThen = circulation.ViewedQuarter.Value == 0 || circulation.ViewedQuarter.Value > completedQuarter.Value;
                    bool openThen = circulation.UnreadClosedQuarter.Value == 0 || circulation.UnreadClosedQuarter.Value > completedQuarter.Value;
                    if (circulation.CirculatedQuarter.Value <= completedQuarter.Value && unviewedThen && openThen) hasDocument = true;
                }
                if (viewed) x.IdleQuarters = 0;
                else if (hasDocument) x.IdleQuarters++;
                x.LastEvaluatedQuarter = completedQuarter;
                if (row < 0) g.CirculationIdles.Add(x); else g.CirculationIdles[row] = x;
            }
        }
    }
}

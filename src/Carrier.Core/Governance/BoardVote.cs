using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public struct BoardVoteResult
    {
        public DecisionOutcome Outcome;
        public bool Passed;
        public int Yes;
        public int No;
        /// <summary>票の並び: 0 社長・1〜4 取締役（FiscalPlanState.DirectorTrust の添字 0〜3＝榎本・水野・久世・相原）。true が賛成。</summary>
        public bool[] Votes;
    }

    /// <summary>
    /// 取締役会待ちの稟議の採決。出席は社長と取締役 4 人の 5 人で、稟議の議案は全員賛成で必ず可決する（ringi-spec §13 の unityroom 版の読み）。
    /// </summary>
    public static class BoardVote
    {
        public const int Attendees = FiscalPlanState.Directors + 1;
        public const int YesNeeded = Attendees / 2 + 1;

        /// <summary>採決の結果を読むだけ（世界は変えない）。取締役会待ちでない稟議は InvalidStatus。</summary>
        public static BoardVoteResult Tally(WorldState s, int proposalId)
        {
            var r = new BoardVoteResult { Votes = new bool[Attendees] };
            ProposalState? p = s.Governance.Proposals.Find(x => x.Id == proposalId);
            if (p == null) { r.Outcome = DecisionOutcome.NotFound; return r; }
            int ds = s.Governance.DecisionStates.FindIndex(x => x.ProposalId == p.Id && x.Version == p.Version);
            if (ds < 0 || s.Governance.DecisionStates[ds].Kind != ProposalDecisionKind.WaitingBoard || p.Status != ProposalStatus.Approved)
            {
                r.Outcome = DecisionOutcome.InvalidStatus;
                return r;
            }

            // 稟議の議案は全員が賛成して必ず可決する（日本の取締役会で執行側の議案が否決されるのは例外・ユーザーの答え 20261126-ad80e397）。
            // 信任で賛否が分かれるのは規程の改定（TallyRuleRevision）と解職の議案（DismissalVote）だけ。細かい仕様は通常版 DEFER(D-133)
            for (int i = 0; i < Attendees; i++) r.Votes[i] = true;
            foreach (bool v in r.Votes) if (v) r.Yes++;
            r.No = Attendees - r.Yes;
            r.Passed = r.Yes >= YesNeeded;
            r.Outcome = DecisionOutcome.Ok;
            return r;
        }

        /// <summary>
        /// 規程の改定（専決の割合・ringi-spec §7.2）の採決。案に現金・利益率の見込みは無いので、取締役は信任だけで賛否を決める（Tally の見込みの点が 0 の場合と同じ）。社長は提案者なので賛成。世界は変えない
        /// </summary>
        public static BoardVoteResult TallyRuleRevision(WorldState s)
        {
            var r = new BoardVoteResult { Votes = new bool[Attendees] };
            FiscalPlanState f = s.FiscalPlan;
            r.Votes[0] = true;
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                Fx trust = f.PlanInitialized ? f.DirectorTrust[d] : Fx.FromInt(FiscalPlanParams.InitialTrust(d));
                r.Votes[d + 1] = trust > Fx.FromInt(FiscalPlanParams.TrustAgainst);
            }
            foreach (bool v in r.Votes) if (v) r.Yes++;
            r.No = Attendees - r.Yes;
            r.Passed = r.Yes >= YesNeeded;
            r.Outcome = DecisionOutcome.Ok;
            return r;
        }

        /// <summary>採決して結果どおりに取締役会待ちを解く（GovernanceFlow.ResolveBoard）。失敗のときは世界を変えない。</summary>
        public static BoardVoteResult Resolve(WorldState s, int proposalId)
        {
            BoardVoteResult r = Tally(s, proposalId);
            if (r.Outcome != DecisionOutcome.Ok) return r;
            r.Outcome = GovernanceFlow.ResolveBoard(s, proposalId, r.Passed);
            return r;
        }
    }
}

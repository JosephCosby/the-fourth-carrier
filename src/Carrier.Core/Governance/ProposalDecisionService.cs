using System.Collections.Generic;
using Carrier.Core.Model;
using Carrier.Core.Rng;

namespace Carrier.Core.Governance
{
    public enum RouteError { None, NoRule, MissingDecider, SelfDecision, Cycle, BoardSubstitute }

    public enum ConsultationOutcome { Completed, NotFound, InvalidStatus, RouteRejected, CapacityExceeded }

    public struct RouteSlot
    {
        public int DepartmentId;
        public int OfficerId;
    }

    public sealed class RouteStage
    {
        public ProposalReviewStage Kind;
        public List<RouteSlot> Slots = new List<RouteSlot>();
    }

    public sealed class ResolvedRoute
    {
        public RouteError Error;
        public List<RouteStage> Stages = new List<RouteStage>();
    }

    public static class ProposalDecisionService
    {
        // 初期規程の生成専用（実行時の合議は編集済み経路だけから解決する）。97-ringi-spec §3 の影響部署と「自部署以外」。
        public static int InitialConsultationMask(GovernanceState g, ProposalState p)
        {
            int mask = 0;
            for (int i = 0; i < p.Actions.Count; i++)
            {
                ProposalAction a = p.Actions[i];
                if (a.CommandId == GovernanceConstants.CommandIdSetPlanPrice || a.CommandId == GovernanceConstants.CommandIdSetAdBudget) mask |= Bit(DepartmentKind.Sales);
                if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex) mask |= Bit(DepartmentKind.Network);
                if (a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond) mask |= Bit(DepartmentKind.Finance);
                // 支出・金融＝財務（§3）: 設備の発注・組織施策の費用は支出
                if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex || a.CommandId == GovernanceConstants.CommandIdPayOrganizationCost) mask |= Bit(DepartmentKind.Finance);
                if (a.OrganizationEffect != OrganizationEffectKind.None) mask |= Bit(DepartmentKind.HumanResources);
            }
            int lead = DepartmentIndex(g, p.LeadDepartmentId);
            return lead < 0 ? mask : mask & ~Bit(g.Departments[lead].Kind);
        }

        public static RouteError ValidateApprovalChain(GovernanceState g, int drafterOfficerId, IList<int> chain)
        {
            if (chain.Count == 0) return RouteError.MissingDecider;
            var seen = new HashSet<int>();
            for (int i = 0; i < chain.Count; i++)
            {
                if (chain[i] == GovernanceConstants.BoardSeatOfficerId) return RouteError.BoardSubstitute;
                if (OfficerIndex(g, chain[i]) < 0) return RouteError.MissingDecider;
                if (chain[i] == drafterOfficerId) return RouteError.SelfDecision;
                if (!seen.Add(chain[i])) return RouteError.Cycle;
            }
            return RouteError.None;
        }

        // Stages[0] は常に合議段（空もあり得る）。以降は規程の役職昇順で、最上位が決裁段、それ未満が中間承認段。
        public static ResolvedRoute ResolveRoute(GovernanceState g, ProposalState p, TickIndex tick)
        {
            var route = new ResolvedRoute();
            var rules = new List<AuthorityRule>();
            for (int i = 0; i < g.AuthorityRules.Count; i++)
            {
                AuthorityRule r = g.AuthorityRules[i];
                if (r.Kind == p.Kind && r.EffectiveFrom.Value <= tick.Value && (r.EffectiveUntil.Value == 0 || tick.Value <= r.EffectiveUntil.Value)) rules.Add(r);
            }
            if (rules.Count == 0) return Fail(route, RouteError.NoRule);
            rules.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : a.Id.CompareTo(b.Id));
            int mask = 0;
            for (int i = 0; i < rules.Count; i++) mask |= rules[i].RequiredConsultationMask;
            var consult = new RouteStage { Kind = ProposalReviewStage.Consultation };
            route.Stages.Add(consult);
            for (int bit = 0; bit < ProposalConsultationScoring.Weights.Length; bit++)
            {
                if ((mask >> bit & 1) == 0) continue;
                int d = DepartmentByKind(g, (DepartmentKind)bit);
                if (d < 0) return Fail(route, RouteError.MissingDecider);
                bool sawDrafter;
                int officer = FirstEligible(g, g.Departments[d], StartRank(g, g.Departments[d]), 0, null, out sawDrafter);
                if (officer == 0) return Fail(route, RouteError.MissingDecider);
                if (officer != p.DrafterOfficerId) consult.Slots.Add(new RouteSlot { DepartmentId = g.Departments[d].Id, OfficerId = officer });
            }
            var chain = new List<int>();
            RouteStage? stage = null;
            for (int i = 0; i < rules.Count; i++)
            {
                AuthorityRule r = rules[i];
                if (stage == null || r.Rank != rules[i - 1].Rank)
                {
                    stage = new RouteStage { Kind = r.Rank == rules[rules.Count - 1].Rank ? ProposalReviewStage.Decision : ProposalReviewStage.IntermediateApproval };
                    route.Stages.Add(stage);
                }
                int d = DepartmentByKind(g, r.Jurisdiction);
                if (d < 0) return Fail(route, RouteError.MissingDecider);
                bool sawDrafter;
                int officer = FirstEligible(g, g.Departments[d], r.Rank, p.DrafterOfficerId, chain, out sawDrafter);
                if (officer == 0) return Fail(route, sawDrafter ? RouteError.SelfDecision : RouteError.MissingDecider);
                stage.Slots.Add(new RouteSlot { DepartmentId = g.Departments[d].Id, OfficerId = officer });
                chain.Add(officer);
            }
            route.Error = ValidateApprovalChain(g, p.DrafterOfficerId, chain);
            return route;
        }

        // 規程発効時の再検証（97-ringi-spec §7.2）。経路が成立しない案件の ID を返す。新たな必須合議段が増えた案件は未合議へ戻し、既存の有効印は残す。
        public static List<int> Revalidate(GovernanceState g, TickIndex tick)
        {
            var blocked = new List<int>();
            for (int i = 0; i < g.Proposals.Count; i++)
            {
                ProposalState p = g.Proposals[i];
                if (p.Status != ProposalStatus.Drafted && p.Status != ProposalStatus.Consulted && p.Status != ProposalStatus.WaitingPresident && p.Status != ProposalStatus.WaitingDelegated) continue;
                ResolvedRoute route = ResolveRoute(g, p, tick);
                if (route.Error != RouteError.None)
                {
                    blocked.Add(p.Id);
                    continue;
                }
                for (int j = 0; j < route.Stages[0].Slots.Count; j++)
                    if (ProposalConsultationScoring.MarkIndex(p, route.Stages[0].Slots[j]) < 0) p.Status = ProposalStatus.Drafted;
            }
            return blocked;
        }

        /// <summary>承認を HardViolation で断った稟議の、実行できない理由の札（StarterTemplates.NotExecutableReason）。実行できれば null。</summary>
        public static string NotExecutableReason(WorldState state, ProposalState proposal) =>
            StarterTemplates.NotExecutableReason(state, proposal) ?? (GovernanceFlow.PriceRivals(state, proposal, true).Count > 0 ? PriceConflictReason : null);

        /// <summary>社長の承認が HardViolation で断られるか（ProposalPresidentDecision.Decide の hard と同じ判定）。机が押す前に断りを出すために読む。</summary>
        public static bool ApprovalIsHardViolation(WorldState state, ProposalState proposal) =>
            !AmendmentProposals.IsNoOp(proposal) && !StarterTemplates.IsMechanicallyValid(state, proposal);

        /// <summary>条件付き承認が書き換えの元にする原案の版（ProposalRewrite.Baseline）。机が条件の札の左の額を出すために読む。</summary>
        public static ProposalState ConditionBaseline(GovernanceState g, ProposalState proposal) => ProposalRewrite.Baseline(g, proposal);

        public const string PriceConflictReason = "PriceConflict";

        public static ConsultationOutcome CompleteConsultations(WorldState state, int proposalId, Money previousRevenue, bool mandatory)
        {
            GovernanceState g = state.Governance;
            ProposalState? p = null;
            for (int i = 0; i < g.Proposals.Count; i++) if (g.Proposals[i].Id == proposalId) p = g.Proposals[i];
            if (p == null) return ConsultationOutcome.NotFound;
            if (p.Status != ProposalStatus.Drafted && p.Status != ProposalStatus.Consulted && p.Status != ProposalStatus.ReviseAfterCondition) return ConsultationOutcome.InvalidStatus;
            ResolvedRoute route = ResolveRoute(g, p, state.Tick);
            if (route.Error != RouteError.None) return ConsultationOutcome.RouteRejected;
            List<RouteSlot> slots = route.Stages[0].Slots;
            int cost = ProposalConsultationScoring.ReviewPoints(p);
            var officers = new List<int>();
            var charge = new List<int>();
            for (int i = 0; i < slots.Count; i++)
            {
                if (!officers.Contains(slots[i].OfficerId)) officers.Add(slots[i].OfficerId);
                if (!charge.Contains(slots[i].OfficerId) && !ProposalConsultationScoring.HasReceipt(g, p, slots[i].OfficerId)) charge.Add(slots[i].OfficerId);
            }
            officers.Sort();
            charge.Sort();
            if (!mandatory)
                for (int i = 0; i < charge.Count; i++)
                    if (ProposalConsultationScoring.Capacity(g, charge[i]) - ProposalConsultationScoring.Outstanding(g, charge[i], state.Tick) < cost) return ConsultationOutcome.CapacityExceeded;
            for (int i = 0; i < officers.Count; i++) ProposalConsultationScoring.EnsureSnapshot(state, p, officers[i], previousRevenue);
            for (int i = 0; i < charge.Count; i++) ProposalConsultationScoring.Charge(g, p, charge[i], state.Tick, cost, mandatory);
            for (int i = 0; i < slots.Count; i++) ProposalConsultationScoring.WriteMark(g, p, slots[i], previousRevenue);
            p.Status = ProposalStatus.Consulted;
            g.Normalize();
            return ConsultationOutcome.Completed;
        }

        public static DecisionOutcome DecideByPresident(WorldState state, ProposalDecisionRequest request) { return ProposalPresidentDecision.Decide(state, request); }
        public static DelegatedProcessResult ProcessDelegated(WorldState state) { return ProposalDelegatedDecision.Process(state); }
        public static DecisionOutcome HoldAfterReturnLimit(WorldState state, ProposalDecisionRequest request, bool externalWait) { return ProposalPresidentDecision.Hold(state, request, externalWait); }
        // 印のある稟議を選挙の後に回す（PL-14）。差し戻しの回数に関わらず選べ、士気を下げず、選挙の確定の翌期に再開する
        public static DecisionOutcome HoldForRegimeWait(WorldState state, ProposalDecisionRequest request) { return ProposalPresidentDecision.Hold(state, request, true, true); }
        public static int ResumeHeldProposals(WorldState state, List<int>? expired = null) { return ProposalPresidentDecision.Resume(state, expired); }
        public static List<ReturnCardOption> ReturnCardOptions(WorldState state, ProposalDecisionRequest request) { return ProposalReturnCards.List(state, request); }
        public static ProposalRewriteResult PreviewCondition(WorldState state, ProposalDecisionRequest request, ConditionSelection card) { return ProposalRewrite.PreviewCondition(state, request, card); }
        public static ProposalRewriteResult CommitCondition(WorldState state, ProposalDecisionRequest request, ConditionSelection card) { return ProposalRewrite.CommitCondition(state, request, card); }

        // 欠員は同格を尽くしてから上位、次に上位部署。同格内は SameGradeDelegateOrder（仮置き）、責任者は先頭。
        private static int FirstEligible(GovernanceState g, DepartmentState start, OfficerRank rank, int drafterId, List<int>? used, out bool sawDrafter)
        {
            sawDrafter = false;
            DepartmentState d = start;
            for (int depth = 0; depth <= g.Departments.Count; depth++)
            {
                var candidates = new List<OfficerState>();
                for (int i = 0; i < g.Officers.Count; i++) if ((g.Officers[i].DepartmentId == d.Id || g.Officers[i].Id == d.LeaderOfficerId) && g.Officers[i].Rank >= rank && !g.Officers[i].Specialist) candidates.Add(g.Officers[i]);
                int leader = d.LeaderOfficerId;
                candidates.Sort((a, b) => a.Rank != b.Rank ? a.Rank.CompareTo(b.Rank) : (a.Id == leader) != (b.Id == leader) ? (a.Id == leader ? -1 : 1) : GovernanceConstants.SameGradeDelegateOrder == SameGradeDelegateOrderKind.OfficerIdAscending ? a.Id.CompareTo(b.Id) : 0);
                for (int i = 0; i < candidates.Count; i++)
                {
                    if (drafterId != 0 && candidates[i].Id == drafterId) sawDrafter = true;
                    else if (used == null || !used.Contains(candidates[i].Id)) return candidates[i].Id;
                }

                int parent = DepartmentIndex(g, d.ParentDepartmentId);
                if (parent < 0) break;
                d = g.Departments[parent];
            }

            return 0;
        }

        private static OfficerRank StartRank(GovernanceState g, DepartmentState d)
        {
            int leader = OfficerIndex(g, d.LeaderOfficerId);
            return leader >= 0 ? g.Officers[leader].Rank : GovernanceConstants.VacantLeaderGrade;
        }

        internal static int OfficerIndex(GovernanceState g, int id)
        {
            for (int i = 0; i < g.Officers.Count; i++) if (g.Officers[i].Id == id) return i;
            return -1;
        }

        internal static int DepartmentIndex(GovernanceState g, int id)
        {
            for (int i = 0; i < g.Departments.Count; i++) if (g.Departments[i].Id == id) return i;
            return -1;
        }

        private static int DepartmentByKind(GovernanceState g, DepartmentKind kind)
        {
            int best = -1;
            for (int i = 0; i < g.Departments.Count; i++) if (g.Departments[i].Kind == kind && (best < 0 || g.Departments[i].Id < g.Departments[best].Id)) best = i;
            return best;
        }
        private static int Bit(DepartmentKind kind) { return 1 << (int)kind; }
        private static ResolvedRoute Fail(ResolvedRoute route, RouteError error) { route.Error = error; return route; }
    }
}

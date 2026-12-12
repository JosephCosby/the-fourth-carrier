using System.Collections.Generic;
using System.Reflection;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public enum DelegatedProcessResult { Disabled, NoWork, Processed, DependencyCycle, DependencyUnknown, DependencyBlocked, ExecutorFailed }
    public interface IProposalDependencyGraph { bool IsComplete { get; } bool IsKnown(int proposalId); IList<int> DependenciesOf(int proposalId); }
    public interface IProposalBundleExecutor { bool TryExecute(WorldState state, ProposalState proposal); }

    public static class ProposalDelegatedDecision
    {
        public static DelegatedProcessResult Process(WorldState state)
        {
            // 実運用では依存対応表・束実行器が未接続なので、成立履歴を作らない。
            return GovernanceConstants.DelegatedExecutionEnabled ? DelegatedProcessResult.NoWork : DelegatedProcessResult.Disabled;
        }

        public static DelegatedProcessResult ProcessForTest(WorldState state, IProposalDependencyGraph dependencies, IProposalBundleExecutor executor)
        {
            if (!dependencies.IsComplete) return DelegatedProcessResult.Disabled;
            var pending = new List<ProposalState>();
            for (int i = 0; i < state.Governance.Proposals.Count; i++)
            {
                ProposalState p = state.Governance.Proposals[i];
                if (p.Status == ProposalStatus.WaitingDelegated || p.Status == ProposalStatus.Consulted) pending.Add(p);
            }
            if (pending.Count == 0) return DelegatedProcessResult.NoWork;
            pending.Sort(Compare);
            bool known = GraphIsKnown(dependencies, pending);
            if (!known || HasCycle(dependencies, pending, new List<int>())) return known ? DelegatedProcessResult.DependencyCycle : DelegatedProcessResult.DependencyUnknown;
            var executed = new List<int>();
            for (int i = 0; i < state.Governance.Proposals.Count; i++) if (state.Governance.Proposals[i].Status == ProposalStatus.Executed) executed.Add(state.Governance.Proposals[i].Id);
            bool processed = false;
            while (pending.Count != 0)
            {
                int next = -1;
                for (int i = 0; i < pending.Count && next < 0; i++) if (DependenciesDone(dependencies.DependenciesOf(pending[i].Id), executed)) next = i;
                if (next < 0) return processed ? DelegatedProcessResult.Processed : DelegatedProcessResult.DependencyBlocked;
                ProposalState p = pending[next];
                pending.RemoveAt(next);
                Approval result = Approve(state, p, executor);
                if (result == Approval.Failed) return DelegatedProcessResult.ExecutorFailed;
                if (result == Approval.Executed) { executed.Add(p.Id); processed = true; }
            }
            return processed ? DelegatedProcessResult.Processed : DelegatedProcessResult.DependencyBlocked;
        }

        private enum Approval { Waiting, Executed, Failed }
        private static int Compare(ProposalState a, ProposalState b)
        {
            if (a.DueTick.Value == 0 && b.DueTick.Value != 0) return 1;
            if (a.DueTick.Value != 0 && b.DueTick.Value == 0) return -1;
            if (a.DueTick.Value != b.DueTick.Value) return a.DueTick.Value.CompareTo(b.DueTick.Value);
            if (a.Version != b.Version) return b.Version.CompareTo(a.Version);
            return a.Id.CompareTo(b.Id);
        }

        private static bool GraphIsKnown(IProposalDependencyGraph graph, List<ProposalState> pending)
        {
            for (int i = 0; i < pending.Count; i++)
            {
                if (!graph.IsKnown(pending[i].Id)) return false;
                IList<int> needs = graph.DependenciesOf(pending[i].Id);
                if (needs == null) return false;
                for (int j = 0; j < needs.Count; j++) if (!graph.IsKnown(needs[j])) return false;
            }
            return true;
        }

        private static bool HasCycle(IProposalDependencyGraph graph, List<ProposalState> pending, List<int> path)
        {
            for (int i = 0; i < pending.Count; i++) if (Visit(graph, pending, pending[i].Id, path, new List<int>())) return true;
            return false;
        }

        private static bool Visit(IProposalDependencyGraph graph, List<ProposalState> pending, int id, List<int> path, List<int> done)
        {
            if (done.Contains(id)) return false;
            if (path.Contains(id)) return true;
            path.Add(id);
            IList<int> needs = graph.DependenciesOf(id);
            for (int i = 0; i < needs.Count; i++) if (pending.Exists(x => x.Id == needs[i]) && Visit(graph, pending, needs[i], path, done)) return true;
            path.Remove(id); done.Add(id); return false;
        }

        private static bool DependenciesDone(IList<int> needs, List<int> executed)
        {
            for (int i = 0; i < needs.Count; i++) if (!executed.Contains(needs[i])) return false;
            return true;
        }

        private static Approval Approve(WorldState state, ProposalState original, IProposalBundleExecutor executor)
        {
            WorldState work = state.Clone();
            int row = work.Governance.Proposals.FindIndex(x => x.Id == original.Id && x.Version == original.Version);
            if (row < 0) { original.Status = ProposalStatus.WaitingReDecision; return Approval.Waiting; }
            ProposalState p = work.Governance.Proposals[row];
            ResolvedRoute route = ProposalDecisionService.ResolveRoute(work.Governance, p, work.Tick);
            int decider;
            if (route.Error != RouteError.None || !ApproveStages(work.Governance, p, route, work.Tick, out decider)) { original.Status = ProposalStatus.WaitingReDecision; return Approval.Waiting; }
            if (ProposalPresidentDecision.IsBoardMatter(work, p))
            {
                ProposalPresidentDecision.Record(work.Governance, p, ProposalDecisionKind.WaitingBoard, decider, work.Tick, false, 0);
                p.Status = ProposalStatus.WaitingReDecision; Commit(state, work); return Approval.Waiting;
            }
            if (!executor.TryExecute(work, p)) { original.Status = ProposalStatus.WaitingReDecision; return Approval.Failed; }
            ProposalPresidentDecision.Record(work.Governance, p, ProposalDecisionKind.Approved, decider, work.Tick, false, 0);
            p.Status = ProposalStatus.Executed;
            for (int i = 0; i < work.Governance.Officers.Count; i++) if (work.Governance.Officers[i].Id != decider) CirculationService.Add(work.Governance, p.Id, p.Version, work.Governance.Officers[i].Id, work.Tick);
            work.Governance.Normalize(); Commit(state, work); return Approval.Executed;
        }

        private static bool ApproveStages(GovernanceState g, ProposalState p, ResolvedRoute route, TickIndex tick, out int decider)
        {
            decider = 0;
            for (int stage = 1; stage < route.Stages.Count; stage++)
            {
                List<RouteSlot> slots = new List<RouteSlot>(route.Stages[stage].Slots);
                slots.Sort((a, b) => GovernanceConstants.SameGradeDelegateOrder == SameGradeDelegateOrderKind.OfficerIdAscending ? a.OfficerId.CompareTo(b.OfficerId) : 0);
                int selected = 0;
                for (int i = 0; i < slots.Count; i++) if (CanApprove(g, p, slots[i].OfficerId)) { selected = slots[i].OfficerId; break; }
                if (selected == 0) return false;
                Charge(g, p, selected, route.Stages[stage].Kind, tick);
                if (stage == route.Stages.Count - 1) decider = selected;
            }
            return decider != 0;
        }

        private static void Charge(GovernanceState g, ProposalState p, int officer, ProposalReviewStage stage, TickIndex tick)
        {
            if (g.ReviewReceipts.Exists(x => x.ProposalId == p.Id && x.Version == p.Version && x.OfficerId == officer && x.ReviewStage == stage)) return;
            int cost = ProposalConsultationScoring.ReviewPoints(p);
            g.ReviewReceipts.Add(new ProposalReviewReceipt { ProposalId = p.Id, Version = p.Version, OfficerId = officer, ReviewStage = stage, Points = cost });
            int row = g.ReviewCapacities.FindIndex(x => x.OfficerId == officer && x.Quarter.Value == tick.Value);
            OfficerReviewCapacity capacity = row < 0 ? new OfficerReviewCapacity { OfficerId = officer, Quarter = tick } : g.ReviewCapacities[row];
            capacity.UsedPoints += cost;
            if (row < 0) g.ReviewCapacities.Add(capacity); else g.ReviewCapacities[row] = capacity;
        }

        private static void Commit(WorldState target, WorldState source)
        {
            FieldInfo[] fields = typeof(WorldState).GetFields(BindingFlags.Instance | BindingFlags.Public);
            for (int i = 0; i < fields.Length; i++) fields[i].SetValue(target, fields[i].GetValue(source));
        }


        public static bool CanApprove(GovernanceState g, ProposalState p, int officerId)
        {
            int oi = ProposalDecisionService.OfficerIndex(g, officerId);
            if (oi < 0 || p.SubjectiveCompanyScore < 10) return false;
            bool concern = p.Consultations.Exists(x => x.Verdict == GovernanceConstants.VerdictConcern);
            if (!concern) return true;
            int idle = g.CirculationIdles.FindIndex(x => x.OfficerId == officerId);
            OfficerState o = g.Officers[oi];
            int bonus = idle < 0 ? 0 : GovernanceConstants.DelegatedBoldnessBonus(g.CirculationIdles[idle].IdleQuarters, o.Boldness, o.Ambition, o.Caution);
            return p.SubjectiveCompanyScore >= 30 && o.Boldness + bonus >= 70;
        }
    }
}

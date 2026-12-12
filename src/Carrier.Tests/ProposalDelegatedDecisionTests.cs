using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class ProposalDelegatedDecisionTests
    {
        [Theory]
        [InlineData(-1, 0, 0, 0, 0)] [InlineData(0, 0, 0, 0, 0)]
        [InlineData(1, 49, 0, 0, 0)] [InlineData(1, 50, 0, 0, 1)]
        [InlineData(1, 99, 0, 0, 1)] [InlineData(1, 100, 0, 0, 2)]
        [InlineData(1, 149, 0, 0, 2)] [InlineData(1, 150, 0, 0, 3)]
        [InlineData(1, 199, 0, 0, 3)] [InlineData(1, 200, 0, 0, 3)]
        [InlineData(4, 50, 0, 0, 4)] [InlineData(5, 50, 0, 0, 4)]
        public void BoldnessBonus_UsesExactLAndFloorBoundaries(int idle, int boldness, int ambition, int caution, int expected)
        {
            Assert.Equal(expected, GovernanceConstants.DelegatedBoldnessBonus(idle, boldness, ambition, caution));
        }

        [Theory]
        [InlineData(9, false)] [InlineData(10, true)] [InlineData(29, false)] [InlineData(30, true)]
        public void CanApprove_UsesScoreAndConcernBoundaries(int score, bool expected)
        {
            WorldState s = Ready(); ProposalState p = s.Governance.Proposals[0]; p.SubjectiveCompanyScore = score;
            if (score >= 29) { p.Consultations.Add(new ConsultationState { Verdict = GovernanceConstants.VerdictConcern }); SetBold(s, 7, 70); }
            Assert.Equal(expected, ProposalDelegatedDecision.CanApprove(s.Governance, p, 7));
        }

        [Fact]
        public void ProcessForTest_UsesAllStagesSameGradeOrderAndDependencyOrder()
        {
            WorldState s = Ready(); Add(s, 2, 2); s.Governance.Proposals[1].DueTick = new TickIndex(1);
            s.Governance.AuthorityRules.Add(new AuthorityRule { Id = 2, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.Director, Jurisdiction = DepartmentKind.Network, EffectiveFrom = new TickIndex(1) });
            s.Governance.AuthorityRules.Add(new AuthorityRule { Id = 3, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.Director, Jurisdiction = DepartmentKind.Finance, EffectiveFrom = new TickIndex(1) });
            foreach (ProposalState p in s.Governance.Proposals) { p.SubjectiveCompanyScore = 30; p.Consultations.Add(new ConsultationState { Verdict = GovernanceConstants.VerdictConcern }); }
            SetBold(s, 2, 0); SetBold(s, 5, 70); SetBold(s, 7, 70);
            var executor = new Executor(true);
            Assert.Equal(DelegatedProcessResult.Processed, ProposalDelegatedDecision.ProcessForTest(s, new Graph(1, 2).Needs(2, 1), executor));
            Assert.Equal(new[] { 1, 2 }, executor.Order); Assert.Equal(2, s.Governance.DecisionStates.Count);
        }

        [Fact]
        public void ProcessForTest_DiscardsMutatingFailureAndLeavesNoHistoryOrCirculation()
        {
            WorldState s = Ready(); long cash = s.Cash[0].Raw;
            Assert.Equal(DelegatedProcessResult.ExecutorFailed, ProposalDelegatedDecision.ProcessForTest(s, new Graph(1), new Executor(false)));
            Assert.Equal(cash, s.Cash[0].Raw); Assert.Empty(s.Governance.DecisionStates); Assert.Empty(s.Governance.Circulations);
            Assert.Equal(ProposalStatus.WaitingReDecision, s.Governance.Proposals[0].Status);
        }

        [Fact]
        public void ProcessForTest_RetryDoesNotDuplicateReviewReceipt()
        {
            WorldState s = Ready(); s.Governance.ReviewReceipts.Add(new ProposalReviewReceipt { ProposalId = 1, Version = 1, OfficerId = 7, ReviewStage = ProposalReviewStage.Decision, Points = 1 });
            Assert.Equal(DelegatedProcessResult.ExecutorFailed, ProposalDelegatedDecision.ProcessForTest(s, new Graph(1), new Executor(false)));
            s.Governance.Proposals[0].Status = ProposalStatus.WaitingDelegated;
            Assert.Equal(DelegatedProcessResult.Processed, ProposalDelegatedDecision.ProcessForTest(s, new Graph(1), new Executor(true)));
            Assert.Single(s.Governance.ReviewReceipts);
        }

        [Fact]
        public void ProcessForTest_RejectsCyclesAndUnknownDependenciesBeforeExecution()
        {
            WorldState cycle = Ready(); Add(cycle, 2, 1); var executor = new Executor(true);
            Assert.Equal(DelegatedProcessResult.DependencyCycle, ProposalDelegatedDecision.ProcessForTest(cycle, new Graph(1, 2).Needs(1, 2).Needs(2, 1), executor));
            WorldState unknown = Ready();
            Assert.Equal(DelegatedProcessResult.DependencyUnknown, ProposalDelegatedDecision.ProcessForTest(unknown, new Graph(1).Needs(1, 99), executor));
            Assert.Empty(executor.Order);
        }

        [Fact]
        public void ProcessForTest_BoardWaitNeverExecutesOrUnblocksDependent()
        {
            WorldState s = Ready(); ProposalState p = s.Governance.Proposals[0]; p.Kind = ProposalKind.LiquidityDefense;
            p.Actions[0] = new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdDrawOrRepayLoan };
            AuthorityRule rule = s.Governance.AuthorityRules[0]; rule.Kind = p.Kind; s.Governance.AuthorityRules[0] = rule;
            s.Governance.BoardApprovals.Add(new BoardApprovalState { ProposalId = 1, Version = 1, AuthorityAmount = new Money(1), ConditionDigest = 99, AppliedRuleId = 99, Status = 1 });
            Add(s, 2, 2); var executor = new Executor(true);
            Assert.Equal(DelegatedProcessResult.DependencyBlocked, ProposalDelegatedDecision.ProcessForTest(s, new Graph(1, 2).Needs(2, 1), executor));
            Assert.Empty(executor.Order); Assert.Empty(s.Governance.Circulations); Assert.Single(s.Governance.DecisionStates);
            Assert.Equal(ProposalDecisionKind.WaitingBoard, s.Governance.DecisionStates[0].Kind);
        }

        [Fact]
        public void NormalEntry_IsDisabledUntilDependencyMapAndExecutorAreConnected()
        {
            WorldState s = DecisionFixture.Create(0, 1, 1);
            Assert.Equal(DelegatedProcessResult.Disabled, ProposalDecisionService.ProcessDelegated(s)); Assert.Empty(s.Governance.DecisionStates);
        }

        private static WorldState Ready()
        {
            WorldState s = DecisionFixture.Create(0, 1, 1); ProposalState p = s.Governance.Proposals[0];
            p.Status = ProposalStatus.WaitingDelegated; p.SubjectiveCompanyScore = 10; return s;
        }
        private static void Add(WorldState s, int id, int series)
        {
            ProposalState p = s.Governance.Clone().Proposals[0]; p.Id = id; p.SeriesId = series; p.Status = ProposalStatus.WaitingDelegated; s.Governance.Proposals.Add(p);
        }
        private static void SetBold(WorldState s, int id, int boldness)
        {
            int i = s.Governance.Officers.FindIndex(x => x.Id == id); s.Governance.Officers[i] = s.Governance.Officers[i] with { Boldness = boldness, Ambition = 0, Caution = 0 };
        }

        private sealed class Graph : IProposalDependencyGraph
        {
            private readonly List<int> _known = new List<int>(); private readonly Dictionary<int, IList<int>> _needs = new Dictionary<int, IList<int>>();
            public Graph(params int[] known) { _known.AddRange(known); } public bool IsComplete { get { return true; } }
            public bool IsKnown(int id) { return _known.Contains(id); } public IList<int> DependenciesOf(int id) { return _needs.ContainsKey(id) ? _needs[id] : new List<int>(); }
            public Graph Needs(int id, params int[] needs) { _needs[id] = new List<int>(needs); return this; }
        }
        private sealed class Executor : IProposalBundleExecutor
        {
            private readonly bool _result; public readonly List<int> Order = new List<int>(); public Executor(bool result) { _result = result; }
            public bool TryExecute(WorldState state, ProposalState proposal) { Order.Add(proposal.Id); state.Cash[0] = new Money(state.Cash[0].Raw + 99); return _result; }
        }
    }
}

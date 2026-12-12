using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class CirculationServiceTests
    {
        [Fact]
        public void IdleEvaluation_ViewsResetNonzeroAndNoDocumentKeepsValue()
        {
            GovernanceState g = State(); SetIdle(g, 2, 3);
            CirculationService.Add(g, 1, 1, 2, new TickIndex(5)); CirculationService.View(g, 1, 1, 2, new TickIndex(5));
            CirculationService.EvaluateIdle(g, new TickIndex(5)); Assert.Equal(0, Idle(g));
            SetIdle(g, 2, 3); CirculationService.EvaluateIdle(g, new TickIndex(6)); Assert.Equal(3, Idle(g));
        }

        [Fact]
        public void IdleEvaluation_IncrementsOnceAndCountsPriorDocumentViewedThisQuarter()
        {
            GovernanceState g = State(); SetIdle(g, 2, 2); CirculationService.Add(g, 1, 1, 2, new TickIndex(5));
            CirculationService.EvaluateIdle(g, new TickIndex(5)); CirculationService.EvaluateIdle(g, new TickIndex(5)); Assert.Equal(3, Idle(g));
            CirculationService.View(g, 1, 1, 2, new TickIndex(6)); CirculationService.EvaluateIdle(g, new TickIndex(6)); Assert.Equal(0, Idle(g));
        }

        [Fact]
        public void IdleEvaluation_CountsUnviewedDocumentFromEarlierQuarterUntilClosed()
        {
            GovernanceState g = State(); SetIdle(g, 2, 0); CirculationService.Add(g, 1, 1, 2, new TickIndex(5));
            CirculationService.EvaluateIdle(g, new TickIndex(5)); CirculationService.EvaluateIdle(g, new TickIndex(6)); Assert.Equal(2, Idle(g));
            CirculationService.CloseUnread(g, new TickIndex(7)); CirculationService.EvaluateIdle(g, new TickIndex(7)); Assert.Equal(2, Idle(g));
        }

        [Fact]
        public void IdleAndBonus_AreStableAcrossSaveRestore()
        {
            WorldState s = DecisionFixture.Create(0, 1, 1); GovernanceState g = s.Governance; SetIdle(g, 7, 4);
            int before = GovernanceConstants.DelegatedBoldnessBonus(Idle(g, 7), 50, 50, 0); WorldState restored = SaveFile.Decode(SaveFile.Encode(s)).State ?? throw new System.InvalidOperationException();
            Assert.Equal(Idle(g, 7), Idle(restored.Governance, 7)); Assert.Equal(before, GovernanceConstants.DelegatedBoldnessBonus(Idle(restored.Governance, 7), 50, 50, 0));
        }

        [Fact]
        public void Circulation_ClosesOnlyUnreadAndOpinionStaysOneAndNewest()
        {
            GovernanceState g = State(); CirculationService.Add(g, 1, 1, 2, new TickIndex(5)); CirculationService.Add(g, 2, 1, 3, new TickIndex(5));
            CirculationService.View(g, 2, 1, 3, new TickIndex(5)); CirculationService.CloseUnread(g, new TickIndex(7));
            Assert.Equal(7, g.Circulations.Find(x => x.ProposalId == 1).UnreadClosedQuarter.Value); Assert.Equal(0, g.Circulations.Find(x => x.ProposalId == 2).UnreadClosedQuarter.Value);
            CirculationService.SubmitOpinion(g, 1, 2, ProposalKind.CoreRegionAcquisition, new TickIndex(6), 5);
            CirculationService.SubmitOpinion(g, 2, 2, ProposalKind.CoreRegionAcquisition, new TickIndex(5), -5);
            CirculationService.SubmitOpinion(g, 3, 2, ProposalKind.CoreRegionAcquisition, new TickIndex(6), -4);
            Assert.Single(g.Opinions); Assert.Equal(-4, CirculationService.OpinionAdjustment(g, 2, ProposalKind.CoreRegionAcquisition, new TickIndex(7)));
        }

        [Fact]
        public void ObjectionEligibility_DoesNotAlterExecutedDecision()
        {
            GovernanceState g = State(); g.DecisionStates.Add(new ProposalDecisionState { ProposalId = 1, Version = 1, Kind = ProposalDecisionKind.Approved });
            CirculationService.Add(g, 1, 1, 2, new TickIndex(5)); CirculationService.View(g, 1, 1, 2, new TickIndex(5));
            Assert.True(CirculationService.CanObject(g, 1, 1, 2, new TickIndex(6))); Assert.Single(g.DecisionStates);
        }

        private static GovernanceState State() { return DecisionFixture.Create(0, 1, 1).Governance; }
        private static void SetIdle(GovernanceState g, int officer, int idle)
        {
            int i = g.CirculationIdles.FindIndex(x => x.OfficerId == officer); var x = new OfficerCirculationIdle { OfficerId = officer, IdleQuarters = idle };
            if (i < 0) g.CirculationIdles.Add(x); else g.CirculationIdles[i] = x;
        }
        private static int Idle(GovernanceState g) { return Idle(g, 2); }
        private static int Idle(GovernanceState g, int officer) { return g.CirculationIdles.Find(x => x.OfficerId == officer).IdleQuarters; }
    }
}

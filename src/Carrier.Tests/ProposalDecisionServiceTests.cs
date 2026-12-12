using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    internal static class DecisionFixture
    {
        public static int Bit(DepartmentKind kind) { return 1 << (int)kind; }

        public static OfficerState Officer(int id, int department, OfficerRank rank)
        {
            return new OfficerState { Id = id, DepartmentId = department, Rank = rank, Analysis = 100, SalesExpertise = 100, NetworkExpertise = 100, CustomerCareExpertise = 100, HumanResourcesExpertise = 100, FinanceExpertise = 100, StrategyLegalExpertise = 100, Optimism = 50, Caution = 50, Boldness = 50, Loyalty = 50, Management = 50 };
        }

        // 部署 1..6 = Sales..StrategyLegal の各責任者が役員 1..6（部長）。役員 7 = 企画法務の執行役員。決裁段は執行役員。
        public static WorldState Create(int mask, int drafterOfficerId, int actionCount)
        {
            WorldState s = WorldState.CreateMinimal(97);
            s.GovernanceMode = GovernanceMode.Ringi;
            s.Tick = new TickIndex(5);
            GovernanceState g = new GovernanceState { RuleVersion = 1, NextProposalId = 2, NextProposalSeriesId = 2 };
            for (int i = 1; i <= 6; i++)
            {
                g.Departments.Add(new DepartmentState { Id = i, Kind = (DepartmentKind)(i - 1), LeaderOfficerId = i, EmployeeCount = 1 });
                g.Officers.Add(Officer(i, i, OfficerRank.Director));
            }

            g.Officers.Add(Officer(7, 6, OfficerRank.ExecutiveOfficer));
            // 部署 7 = 営業企画部（長は役員 1）・部署 8 = 秘書室（長は役員 7）。GovernanceBootstrap と同じ 8 部署
            g.Departments.Add(new DepartmentState { Id = 7, Kind = DepartmentKind.SalesPlanning, LeaderOfficerId = 1, EmployeeCount = 1 });
            g.Departments.Add(new DepartmentState { Id = 8, Kind = DepartmentKind.Secretariat, LeaderOfficerId = 7, EmployeeCount = 1 });
            g.AuthorityRules.Add(new AuthorityRule { Id = 1, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.ExecutiveOfficer, Jurisdiction = DepartmentKind.StrategyLegal, RequiredConsultationMask = mask, EffectiveFrom = new TickIndex(1) });
            ProposalState p = new ProposalState { Id = 1, SeriesId = 1, Version = 1, Kind = ProposalKind.CoreRegionAcquisition, DrafterOfficerId = drafterOfficerId, LeadDepartmentId = drafterOfficerId, Status = ProposalStatus.Drafted };
            for (int i = 0; i < actionCount; i++) p.Actions.Add(new ProposalAction { Sequence = i, CommandId = 3 });
            g.Proposals.Add(p);
            s.Governance = g;
            return s;
        }

        public static List<int> Officers(RouteStage stage)
        {
            var result = new List<int>();
            for (int i = 0; i < stage.Slots.Count; i++) result.Add(stage.Slots[i].OfficerId);
            return result;
        }
    }

    public class ProposalDecisionServiceTests
    {
        private static ResolvedRoute Resolve(WorldState s)
        {
            return ProposalDecisionService.ResolveRoute(s.Governance, s.Governance.Proposals[0], s.Tick);
        }

        [Fact]
        public void Route_ComesOnlyFromEditedRule_NotFromActions()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Finance), 1, 3);
            s.Governance.Proposals[0].Actions.Add(new ProposalAction { Sequence = 9, CommandId = 1 });
            ResolvedRoute route = Resolve(s);
            Assert.Equal(RouteError.None, route.Error);
            Assert.Equal(new List<int> { 5 }, DecisionFixture.Officers(route.Stages[0]));
        }

        [Fact]
        public void InitialMask_ExcludesLeadDepartment_ButCountsOtherAffectedOnes()
        {
            WorldState s = DecisionFixture.Create(0, 1, 1);
            ProposalState p = s.Governance.Proposals[0];
            p.Actions.Add(new ProposalAction { Sequence = 1, CommandId = 1 });
            p.Actions.Add(new ProposalAction { Sequence = 2, CommandId = 8 });
            int mask = ProposalDecisionService.InitialConsultationMask(s.Governance, p);
            Assert.Equal(DecisionFixture.Bit(DepartmentKind.Network) | DecisionFixture.Bit(DepartmentKind.Finance), mask);
        }

        [Fact]
        public void Route_DoesNotCountDraftersOwnMark_EvenWhenOwnDepartmentIsRouted()
        {
            int mask = DecisionFixture.Bit(DepartmentKind.Sales) | DecisionFixture.Bit(DepartmentKind.Network);
            WorldState s = DecisionFixture.Create(mask, 1, 1);
            Assert.Equal(new List<int> { 2 }, DecisionFixture.Officers(Resolve(s).Stages[0]));
        }

        [Fact]
        public void Vacancy_ExhaustsSameGradeInIdOrder_ThenHigherGrade_ThenParentDepartment()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Network), 1, 1);
            GovernanceState g = s.Governance;
            g.Officers.RemoveAll(x => x.Id == 2);
            g.Officers.Add(DecisionFixture.Officer(30, 2, OfficerRank.Director));
            g.Officers.Add(DecisionFixture.Officer(20, 2, OfficerRank.Director));
            g.Officers.Add(DecisionFixture.Officer(40, 2, OfficerRank.ExecutiveOfficer));
            Assert.Equal(new List<int> { 20 }, DecisionFixture.Officers(Resolve(s).Stages[0]));
            g.Officers.RemoveAll(x => x.Id == 20 || x.Id == 30);
            Assert.Equal(new List<int> { 40 }, DecisionFixture.Officers(Resolve(s).Stages[0]));
            g.Officers.RemoveAll(x => x.Id == 40);
            g.Departments[1] = new DepartmentState { Id = 2, Kind = DepartmentKind.Network, LeaderOfficerId = 2, ParentDepartmentId = 4 };
            Assert.Equal(new List<int> { 4 }, DecisionFixture.Officers(Resolve(s).Stages[0]));
        }

        [Fact]
        public void Route_HasIntermediateStage_AndParallelMembersInOneStage()
        {
            WorldState s = DecisionFixture.Create(0, 1, 1);
            GovernanceState g = s.Governance;
            g.AuthorityRules.Add(new AuthorityRule { Id = 2, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.Director, Jurisdiction = DepartmentKind.Network, EffectiveFrom = new TickIndex(1) });
            g.AuthorityRules.Add(new AuthorityRule { Id = 3, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.Director, Jurisdiction = DepartmentKind.Finance, EffectiveFrom = new TickIndex(1) });
            ResolvedRoute route = Resolve(s);
            Assert.Equal(new[] { ProposalReviewStage.Consultation, ProposalReviewStage.IntermediateApproval, ProposalReviewStage.Decision }, new[] { route.Stages[0].Kind, route.Stages[1].Kind, route.Stages[2].Kind });
            Assert.Equal(new List<int> { 2, 5 }, DecisionFixture.Officers(route.Stages[1]));
            Assert.Equal(new List<int> { 7 }, DecisionFixture.Officers(route.Stages[2]));
        }

        [Fact]
        public void Chain_RejectsCycleMissingDeciderSelfApprovalAndBoardSubstitute()
        {
            GovernanceState g = DecisionFixture.Create(0, 1, 1).Governance;
            Assert.Equal(RouteError.Cycle, ProposalDecisionService.ValidateApprovalChain(g, 1, new[] { 2, 3, 2 }));
            Assert.Equal(RouteError.MissingDecider, ProposalDecisionService.ValidateApprovalChain(g, 1, new[] { 2, 99 }));
            Assert.Equal(RouteError.MissingDecider, ProposalDecisionService.ValidateApprovalChain(g, 1, new int[0]));
            Assert.Equal(RouteError.SelfDecision, ProposalDecisionService.ValidateApprovalChain(g, 1, new[] { 2, 1 }));
            Assert.Equal(RouteError.BoardSubstitute, ProposalDecisionService.ValidateApprovalChain(g, 1, new[] { 2, GovernanceConstants.BoardSeatOfficerId }));
            Assert.Equal(RouteError.None, ProposalDecisionService.ValidateApprovalChain(g, 1, new[] { 2, 3 }));
        }

        [Fact]
        public void Route_WhenOnlyDrafterQualifiesForDecider_IsSelfDecision()
        {
            WorldState s = DecisionFixture.Create(0, 7, 1);
            Assert.Equal(RouteError.SelfDecision, Resolve(s).Error);
        }

        [Fact]
        public void Revalidate_KeepsValidMarks_ButSendsBackProposalsWithNewRequiredStage()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Finance), 1, 1);
            GovernanceState g = s.Governance;
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            Assert.Empty(ProposalDecisionService.Revalidate(g, s.Tick));
            Assert.Equal(ProposalStatus.Consulted, g.Proposals[0].Status);
            AuthorityRule rule = g.AuthorityRules[0];
            rule.RequiredConsultationMask |= DecisionFixture.Bit(DepartmentKind.Network);
            g.AuthorityRules[0] = rule;
            Assert.Empty(ProposalDecisionService.Revalidate(g, s.Tick));
            Assert.Equal(ProposalStatus.Drafted, g.Proposals[0].Status);
            Assert.Single(g.Proposals[0].Consultations);
            g.AuthorityRules.Clear();
            Assert.Equal(new List<int> { 1 }, ProposalDecisionService.Revalidate(g, s.Tick));
        }
    }
}

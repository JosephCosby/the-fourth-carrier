using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class ProposalDecisionServiceConsultationTests
    {
        private static WorldState SalesConsult(int actionCount)
        {
            return DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, actionCount);
        }

        // 営業の責任者（分析・専門性 100 で固定誤差 0、楽観＝慎重、方針 0）の評点は V だけで決まる。V = 利益率 40・シェア 60。
        [Theory]
        [InlineData(0, 250, 10, GovernanceConstants.VerdictSupport)]
        [InlineData(5, 230, 9, GovernanceConstants.VerdictReserve)]
        [InlineData(-25, -150, -9, GovernanceConstants.VerdictReserve)]
        [InlineData(0, -250, -10, GovernanceConstants.VerdictConcern)]
        [InlineData(-5, -230, -10, GovernanceConstants.VerdictConcern)]
        [InlineData(0, -260, -11, GovernanceConstants.VerdictConcern)]
        public void Score_Boundaries_FixTheMarkAtPlusMinusTen(int shareBp, int marginBp, int score, int verdict)
        {
            WorldState s = SalesConsult(1);
            s.Governance.Proposals[0].Forecast.ShareDeltaBp = shareBp;
            s.Governance.Proposals[0].Forecast.ProfitMarginDeltaBp = marginBp;
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            ConsultationState mark = Assert.Single(s.Governance.Proposals[0].Consultations);
            Assert.Equal(score, mark.Score);
            Assert.Equal(verdict, mark.Verdict);
            Assert.Equal(score, Assert.Single(s.Governance.Proposals[0].ConsultationSnapshots).Score);
        }

        [Fact]
        public void Concern_RecordsTheWorstKpiAsEvidence()
        {
            WorldState s = SalesConsult(1);
            s.Governance.Proposals[0].Forecast.ProfitMarginDeltaBp = -300;
            ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false);
            Assert.Equal(1, s.Governance.Proposals[0].Consultations[0].EvidenceKey);
        }

        [Theory]
        [InlineData(1, 1)]
        [InlineData(4, 1)]
        [InlineData(5, 2)]
        [InlineData(8, 2)]
        [InlineData(9, 3)]
        public void Charge_IsOneReceiptAndOneLedgerEntry_WithReviewPointsFormula(int actions, int points)
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales) | DecisionFixture.Bit(DepartmentKind.Finance), 2, actions);
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            GovernanceState g = s.Governance;
            Assert.Equal(2, g.ReviewReceipts.Count);
            Assert.All(g.ReviewReceipts, r => Assert.Equal(points, r.Points));
            Assert.All(g.ReviewReceipts, r => Assert.Equal(ProposalReviewStage.Consultation, r.ReviewStage));
            Assert.All(g.ReviewCapacities, c => Assert.Equal(points, c.UsedPoints));
            Assert.Equal(new[] { 1, 5 }, new[] { g.ReviewCapacities[0].OfficerId, g.ReviewCapacities[1].OfficerId });
        }

        [Fact]
        public void Resend_DoesNotChargeTwice_AndLeavesStateByteIdentical()
        {
            WorldState s = SalesConsult(5);
            ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false);
            byte[] before = Serializer.ToCanonicalBytes(s);
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Single(s.Governance.ReviewReceipts);
            Assert.Equal(2, s.Governance.ReviewCapacities[0].UsedPoints);
        }

        [Fact]
        public void OneOfficerInTwoParallelDepartments_SharesOneReceiptAndOneCapacitySlot()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales) | DecisionFixture.Bit(DepartmentKind.Finance), 2, 1);
            DepartmentState finance = s.Governance.Departments[4];
            finance.LeaderOfficerId = 1;
            s.Governance.Departments[4] = finance;
            s.Governance.Officers.RemoveAll(x => x.Id == 5);
            ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false);
            Assert.Equal(2, s.Governance.Proposals[0].Consultations.Count);
            Assert.Single(s.Governance.ReviewReceipts);
            Assert.Equal(1, s.Governance.ReviewCapacities[0].UsedPoints);
        }

        [Fact]
        public void OverCapacity_IsRefusedWithoutChange_ButMandatoryBorrowsAndDebtCarriesToNextQuarter()
        {
            WorldState s = SalesConsult(5);
            GovernanceState g = s.Governance;
            OfficerState sales = g.Officers[0];
            sales.Management = 0;
            g.Officers[0] = sales;
            g.ReviewCapacities.Add(new OfficerReviewCapacity { OfficerId = 1, Quarter = s.Tick, UsedPoints = 7 });
            byte[] before = Serializer.ToCanonicalBytes(s);
            Assert.Equal(ConsultationOutcome.CapacityExceeded, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), true));
            Assert.Equal(9, g.ReviewCapacities[0].UsedPoints);
            Assert.Equal(1, g.ReviewCapacities[0].MandatoryDebt);
            Assert.True(g.ReviewReceipts[0].IsMandatory);
            s.Tick = new TickIndex(6);
            g.Proposals.Add(new ProposalState { Id = 2, SeriesId = 2, Version = 1, Kind = ProposalKind.CoreRegionAcquisition, DrafterOfficerId = 2, LeadDepartmentId = 2, Status = ProposalStatus.Drafted, Actions = { new ProposalAction { CommandId = 3 } } });
            g.ReviewCapacities[0] = new OfficerReviewCapacity { OfficerId = 1, Quarter = new TickIndex(5), UsedPoints = 8, MandatoryDebt = 8 };
            Assert.Equal(ConsultationOutcome.CapacityExceeded, ProposalDecisionService.CompleteConsultations(s, 2, new Money(0), false));
        }

        [Fact]
        public void FixedError_IsCreatedOncePerPersonAndSeries_AndReusedAcrossRevisions()
        {
            WorldState s = SalesConsult(1);
            OfficerState sales = s.Governance.Officers[0];
            sales.Analysis = 40;
            sales.SalesExpertise = 40;
            s.Governance.Officers[0] = sales;
            ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false);
            ProposalConsultationSnapshot first = s.Governance.Proposals[0].ConsultationSnapshots[0];
            Assert.InRange(first.Error, -20, 20);
            WorldState again = SalesConsult(1);
            again.Governance.Officers[0] = sales;
            ProposalDecisionService.CompleteConsultations(again, 1, new Money(0), false);
            Assert.Equal(first.Error, again.Governance.Proposals[0].ConsultationSnapshots[0].Error);
            ProposalState v2 = new ProposalState { Id = 2, SeriesId = 1, Version = 2, Kind = ProposalKind.CoreRegionAcquisition, DrafterOfficerId = 2, LeadDepartmentId = 2, Status = ProposalStatus.Drafted };
            v2.Forecast.ShareDeltaBp = 500;
            s.Governance.Proposals.Add(v2);
            ProposalDecisionService.CompleteConsultations(s, 2, new Money(0), false);
            Assert.Equal(first, v2.ConsultationSnapshots[0]);
            Assert.Equal(first.Score, v2.Consultations[0].Score);
            Assert.Equal(2, s.Governance.ReviewReceipts.Count);
        }
    }
}

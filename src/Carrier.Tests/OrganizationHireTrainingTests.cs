using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §11.1「新入社員は未研修」・§12.1「次期着任」: 採用は実行した期の組織の段の終わりに員数へ入り、研修の充足率をそのとき人数の比で薄める
    public class OrganizationHireTrainingTests
    {
        private static GovernanceState WithDepartment(int employees, int coverage)
        {
            var g = new GovernanceState();
            g.Departments.Add(new DepartmentState { Id = 1, Kind = DepartmentKind.Network, RegionId = -1, EmployeeCount = employees, TrainingCoverage = coverage });
            return g;
        }

        private static ProposalState Hire(int quantity) => new ProposalState
        {
            Kind = ProposalKind.Hire,
            Status = ProposalStatus.Executed,
            Actions = new List<ProposalAction> { new ProposalAction { OrganizationEffect = OrganizationEffectKind.Hire, OrganizationTargetId = 1, Quantity = quantity } },
        };

        [Fact]
        public void Hire_WaitsUntilArrival_ThenIsHalfWork()
        {
            var g = WithDepartment(300, 80);
            OrganizationStep.ApplyExecuted(g, Hire(100));
            Assert.Equal(300, g.Departments[0].EmployeeCount);
            Assert.Equal(100, OrganizationStep.StaffingOf(g, 1).PendingHires);
        }

        [Fact]
        public void Training_RestoresFullCoverage_AndMarksTheQuarter()
        {
            var g = WithDepartment(300, 40);
            OrganizationStep.ApplyExecuted(g, new ProposalState
            {
                Kind = ProposalKind.Training,
                Status = ProposalStatus.Executed,
                Actions = new List<ProposalAction> { new ProposalAction { OrganizationEffect = OrganizationEffectKind.Train, OrganizationTargetId = 1 } },
            });
            Assert.Equal(100, g.Departments[0].TrainingCoverage);
            Assert.True(OrganizationStep.StaffingOf(g, 1).TrainingThisQuarter);
        }
    }
}

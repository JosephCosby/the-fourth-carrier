using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class ProposalGeneratorTests
    {
        [Fact]
        public void ProposalGenerator_GeneratesCoreRegionBundle()
        {
            WorldState state = CreateSalesState(20);

            ProposalGenerator.Generate(state);

            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(ProposalKind.CoreRegionAcquisition, proposal.Kind);
            Assert.Collection(
                proposal.Actions,
                action => Assert.Equal(3, action.CommandId),
                action => Assert.Equal(1, action.CommandId),
                action => Assert.Equal(4, action.CommandId));
            Assert.Equal(state.Governance.Departments[0].ProposalWorkAvailable - 1800, state.Governance.Departments[0].ProposalWorkPoints);
        }

        [Fact]
        public void ProposalGenerator_DoesNotGenerateTwiceInSameTick()
        {
            WorldState state = CreateSalesState(20);

            ProposalGenerator.Generate(state);
            ProposalGenerator.Generate(state);

            Assert.Single(state.Governance.Proposals);
            Assert.Equal(2, state.Governance.NextProposalId);
            Assert.Equal(2, state.Governance.NextProposalSeriesId);
        }

        [Fact]
        public void ProposalGenerator_MoreEmployeesCreateMoreProposals_WhenTargetsRemain()
        {
            WorldState few = CreateSalesState(18);
            WorldState many = CreateSalesState(90);
            few.N[1] = 1000;
            few.P[1] = new Money(1000);
            many.N[1] = 1000;
            many.P[1] = new Money(1000);

            ProposalGenerator.Generate(few);
            ProposalGenerator.Generate(many);

            Assert.True(many.Governance.Proposals.Count > few.Governance.Proposals.Count);
        }

        private static WorldState CreateSalesState(int employees)
        {
            WorldState state = WorldState.CreateMinimal(97);
            state.GovernanceMode = GovernanceMode.Ringi;
            state.Tick = new TickIndex(1);
            state.N[0] = 1000;
            state.P[0] = new Money(1000);
            state.Governance = new GovernanceState
            {
                GeneratedThroughTick = new TickIndex(0),
                NextProposalId = 1,
                NextProposalSeriesId = 1,
            };
            state.Governance.Departments.Add(new DepartmentState
            {
                Id = 1,
                Kind = DepartmentKind.SalesPlanning,
                LeaderOfficerId = 1,
                EmployeeCount = employees * 1000 / ProposalGenerator.DraftPermille(DepartmentKind.SalesPlanning),
                Morale = 50,
                BudgetGuide = new Money(1000000),
            });
            state.Governance.Officers.Add(new OfficerState
            {
                Id = 1,
                DepartmentId = 1,
                Execution = 50,
                SalesExpertise = 50,
            });
            return state;
        }
    }
}

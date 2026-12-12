using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 改訂の起案点の借越（ringi-spec §4「不足」・54 点の 105）: 足りない分を借りて当期に改訂し、次の期の付与から返す。残る間は新規の起案を止める
    public class ProposalWorkOverdraftTests
    {
        [Fact]
        public void ReturnWithoutWork_BorrowsTheShortfall()
        {
            WorldState s = GovernanceScenario.Start(7);
            ProposalState p = GovernanceScenario.Open(s)[0];
            int d = s.Governance.Departments.FindIndex(x => x.Id == p.LeadDepartmentId);
            DepartmentState dep = s.Governance.Departments[d];
            dep.ProposalWorkPoints = 300;
            dep.ProposalWorkOverdraft = 0;   // 前の期の差し戻しの借りを持ち越していることがある
            s.Governance.Departments[d] = dep;

            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Returned));

            dep = s.Governance.Departments[d];
            Assert.Equal(0, dep.ProposalWorkPoints);
            Assert.Equal(1500, dep.ProposalWorkOverdraft);
        }

        [Fact]
        public void Overdraft_IsRepaidFirst_AndBlocksNewDraftsWhileOutstanding()
        {
            WorldState s = GovernanceScenario.Start(7);
            GovernanceScenario.DecideAlternately(s);
            int d = s.Governance.Departments.FindIndex(x => x.Kind == DepartmentKind.SalesPlanning);
            DepartmentState dep = s.Governance.Departments[d];
            dep.ProposalWorkOverdraft = 1_000_000;
            s.Governance.Departments[d] = dep;

            WorldState next = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;

            DepartmentState after = next.Governance.Departments[d];
            Assert.True(after.ProposalWorkOverdraft < 1_000_000);
            List<ProposalState> drafted = GovernanceScenario.NewThisPeriod(next);
            Assert.DoesNotContain(drafted, x => x.LeadDepartmentId == dep.Id);
        }
    }
}

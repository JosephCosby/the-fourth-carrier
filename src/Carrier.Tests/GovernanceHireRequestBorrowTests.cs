using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §2.5: 採用の頼みは人事総務部の起案点が尽きていても 1 件まで前借りで書く（人事総務部が手いっぱいで採用が頼めず、どの部署も人が減って詰んだ）
    public class GovernanceHireRequestBorrowTests
    {
        private static WorldState Opened()
        {
            WorldState s = EstablishedStart.CreateFromSeed(4);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            foreach (ProposalState open in s.Governance.Proposals)
                if (open.Status != ProposalStatus.Executed) open.Status = ProposalStatus.Rejected;
            return s;
        }

        private static int Index(GovernanceState g, DepartmentKind kind) => g.Departments.FindIndex(d => d.Kind == kind);

        private static PresidentRequest Hire(GovernanceState g, DepartmentKind target) =>
            new PresidentRequest { Kind = PresidentRequestKind.Hire, RegionId = -1, DepartmentId = g.Departments[Index(g, target)].Id };

        [Fact]
        public void HireRequest_WhenHrIsBusy_IsDraftedOnBorrowedWork_OnceUntilRepaid()
        {
            WorldState s = Opened();
            GovernanceState g = s.Governance;
            int hr = Index(g, DepartmentKind.HumanResources);
            DepartmentState d = g.Departments[hr];
            d.ProposalWorkPoints = 0;
            g.Departments[hr] = d;

            Assert.Equal(PresidentRequestCheck.Ready, GovernanceFlow.RequestProposal(s, Hire(g, DepartmentKind.Network), true, out int id));
            ProposalState p = g.Proposals.Find(x => x.Id == id)!;
            Assert.Equal(ProposalKind.Hire, p.Kind);
            Assert.True(p.PresidentRequested);
            Assert.True(g.Departments[hr].ProposalWorkOverdraft > 0);

            // 前借りが残る間の次の頼みは持ち越し
            Assert.Equal(PresidentRequestCheck.Busy, GovernanceFlow.RequestProposal(s, Hire(g, DepartmentKind.CustomerCare), true, out _));
            Assert.Single(g.PendingRequests);
        }

        [Fact]
        public void OtherRequests_StillQueueWhenBusy()
        {
            WorldState s = Opened();
            GovernanceState g = s.Governance;
            int net = Index(g, DepartmentKind.Network);
            DepartmentState d = g.Departments[net];
            d.ProposalWorkPoints = 0;
            g.Departments[net] = d;
            var congestion = new PresidentRequest { Kind = PresidentRequestKind.Congestion, RegionId = 0, ScalePct = 100 };
            Assert.Equal(PresidentRequestCheck.Busy, GovernanceFlow.RequestProposal(s, congestion, true, out _));
        }
    }
}

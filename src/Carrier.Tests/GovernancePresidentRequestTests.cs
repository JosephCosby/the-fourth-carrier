using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 社長が秘書を通して頼む稟議（期中の起案・社長指示・次の期への持ち越し）。20261121-e9d2ddff
    public class GovernancePresidentRequestTests
    {
        // 画面の始まりと同じ（GameRun.StartNew: 4 期の慣らし → 期首の起案）に、期を quarters 回す（何も承認しない）
        private static WorldState Opened(int seed, int quarters)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            for (int q = 0; q < quarters; q++)
            {
                s = GovernanceFlow.RunQuarter(s, Array.Empty<ICommand>(), openPeriod: false).Next;
                GovernanceFlow.OpenPeriod(s);
            }
            return s;
        }

        private static PresidentRequest Congestion(int region, int scale = 100) =>
            new PresidentRequest { Kind = PresidentRequestKind.Congestion, RegionId = region, ScalePct = scale };

        private static int DepartmentIndex(GovernanceState g, DepartmentKind kind) => g.Departments.FindIndex(d => d.Kind == kind);

        private static void EmptyWork(GovernanceState g, DepartmentKind kind)
        {
            int i = DepartmentIndex(g, kind);
            DepartmentState d = g.Departments[i];
            d.ProposalWorkPoints = 0;
            g.Departments[i] = d;
        }

        [Fact]
        public void Ready_DraftsOneRequestedProposalOnTheDesk_InTheSameTick()
        {
            WorldState s = Opened(1, 3);
            TickIndex tick = s.Tick;
            int before = s.Governance.Proposals.Count;
            int work = s.Governance.Departments[DepartmentIndex(s.Governance, DepartmentKind.Network)].ProposalWorkPoints;
            Assert.Equal(PresidentRequestCheck.Ready, ProposalGenerator.CheckRequest(s, Congestion(2)));
            PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, Congestion(2), true, out int id);
            Assert.Equal(PresidentRequestCheck.Ready, r);
            ProposalState p = s.Governance.Proposals.Find(x => x.Id == id)!;
            Assert.True(p.PresidentRequested);
            Assert.Equal(ProposalKind.CongestionRelief, p.Kind);
            Assert.Equal(2, p.RegionId);
            Assert.Equal(tick.Value, p.DraftedTick.Value);
            Assert.True(p.Status == ProposalStatus.Consulted || p.Status == ProposalStatus.WaitingPresident || p.Status == ProposalStatus.Drafted);
            Assert.True(s.Governance.Proposals.Count > before);
            Assert.Equal(work - 1800, s.Governance.Departments[DepartmentIndex(s.Governance, DepartmentKind.Network)].ProposalWorkPoints);
            Assert.Empty(s.Governance.PendingRequests);
        }

        [Fact]
        public void Scale_ChangesTheRequestedAmount()
        {
            WorldState small = Opened(2, 3), large = Opened(2, 3);
            GovernanceFlow.RequestProposal(small, Congestion(1, 50), false, out int a);
            GovernanceFlow.RequestProposal(large, Congestion(1, 150), false, out int b);
            Money capexSmall = small.Governance.Proposals.Find(x => x.Id == a)!.Actions[0].Amount;
            Money capexLarge = large.Governance.Proposals.Find(x => x.Id == b)!.Actions[0].Amount;
            Assert.True(capexLarge.Raw > capexSmall.Raw * 2, capexSmall.Raw + " " + capexLarge.Raw);
        }

        [Fact]
        public void Scale_DoesNotGrowLaterInThePeriod()
        {
            WorldState early = Opened(2, 3), late = Opened(2, 3);
            // 期の後半: 起案点の残りが 1 件分だけ（期の初めの点 ProposalWorkAvailable は同じ）
            int i = DepartmentIndex(late.Governance, DepartmentKind.Network);
            DepartmentState d = late.Governance.Departments[i];
            d.ProposalWorkPoints = 1800;
            late.Governance.Departments[i] = d;
            GovernanceFlow.RequestProposal(early, Congestion(1), false, out int a);
            GovernanceFlow.RequestProposal(late, Congestion(1), false, out int b);
            Assert.Equal(early.Governance.Proposals.Find(x => x.Id == a)!.Actions[0].Amount.Raw, late.Governance.Proposals.Find(x => x.Id == b)!.Actions[0].Amount.Raw);
        }

        [Fact]
        public void Duplicate_IsPromotedToThePresidentWithoutANewProposal()
        {
            WorldState s = Opened(3, 3);
            GovernanceFlow.RequestProposal(s, Congestion(0), false, out int first);
            int count = s.Governance.Proposals.Count;
            Assert.Equal(PresidentRequestCheck.Promoted, GovernanceFlow.RequestProposal(s, Congestion(0), true, out int id));
            // 重なる未決の稟議を返す（秘書がその番号を言う）
            Assert.Equal(first, id);
            Assert.Equal(count, s.Governance.Proposals.Count);
            Assert.Empty(s.Governance.PendingRequests);
        }

        [Fact]
        public void Busy_IsQueued_AndDraftedFirstAtTheNextPeriod_WithoutDelegation()
        {
            WorldState s = Opened(4, 3);
            EmptyWork(s.Governance, DepartmentKind.Network);
            Assert.Equal(PresidentRequestCheck.Busy, GovernanceFlow.RequestProposal(s, Congestion(3), true, out int id));
            Assert.Equal(0, id);
            Assert.Single(s.Governance.PendingRequests);
            // 保存して読み直しても予約が残る
            WorldState restored = SaveFile.Decode(SaveFile.Encode(s)).State ?? throw new InvalidOperationException();
            Assert.Single(restored.Governance.PendingRequests);
            Assert.Equal(PresidentRequestKind.Congestion, restored.Governance.PendingRequests[0].Kind);
            WorldState next = GovernanceFlow.RunQuarter(restored, Array.Empty<ICommand>(), openPeriod: false).Next;
            GovernanceFlow.OpenPeriod(next);
            Assert.Empty(next.Governance.PendingRequests);
            ProposalState p = next.Governance.Proposals.Find(x => x.PresidentRequested && x.DraftedTick.Value == next.Tick.Value)!;
            Assert.NotNull(p);
            Assert.Equal(3, p.RegionId);
            // 専決にかけず社長の机へ
            Assert.NotEqual(ProposalStatus.WaitingDelegated, p.Status);
            Assert.NotEqual(ProposalStatus.Approved, p.Status);
            Assert.True(ProposalDelegation.PresidentReserved(next, p));
        }

        // 同じ頼みを 2 度持ち越しても 1 件で、後の規模に置き換わる（rev-v36 k5）
        [Fact]
        public void Busy_SameRequestTwice_IsQueuedOnce_WithTheLaterScale()
        {
            WorldState s = Opened(4, 3);
            EmptyWork(s.Governance, DepartmentKind.Network);
            GovernanceFlow.RequestProposal(s, Congestion(3, 50), true, out _);
            GovernanceFlow.RequestProposal(s, Congestion(3, 150), true, out _);
            Assert.Single(s.Governance.PendingRequests);
            Assert.Equal(150, s.Governance.PendingRequests[0].ScalePct);
        }

        [Fact]
        public void RequestedFlag_SurvivesSaveAndClone()
        {
            WorldState s = Opened(5, 3);
            GovernanceFlow.RequestProposal(s, Congestion(4), false, out int id);
            WorldState restored = SaveFile.Decode(SaveFile.Encode(s)).State ?? throw new InvalidOperationException();
            Assert.True(restored.Governance.Proposals.Find(x => x.Id == id)!.PresidentRequested);
            Assert.True(s.Clone().Governance.Proposals.Find(x => x.Id == id)!.PresidentRequested);
        }

        [Fact]
        public void EachKind_IsDraftedOrGivesAReason_AndDraftedBundlesAreAcceptedByTick()
        {
            var kinds = new[] { PresidentRequestKind.Congestion, PresidentRequestKind.Coverage, PresidentRequestKind.Acquisition, PresidentRequestKind.Churn, PresidentRequestKind.Funding, PresidentRequestKind.Hire };
            var drafted = new HashSet<PresidentRequestKind>();
            for (int seed = 1; seed <= 4; seed++)
            {
                foreach (PresidentRequestKind kind in kinds)
                {
                    for (int region = 0; region < Dim.Markets; region++)
                    {
                        WorldState s = Opened(seed, 4);
                        // 何も決裁しない世界では前の期の稟議が残り、ほとんどが重複になる。社長が未決を片付けた後の机で頼む
                        foreach (ProposalState open in s.Governance.Proposals)
                            if (open.Status != ProposalStatus.Executed) open.Status = ProposalStatus.Rejected;
                        int hireTarget = s.Governance.Departments[DepartmentIndex(s.Governance, DepartmentKind.Network)].Id;
                        var request = new PresidentRequest { Kind = kind, RegionId = region, DepartmentId = hireTarget, ScalePct = 100 };
                        PresidentRequestCheck r = GovernanceFlow.RequestProposal(s, request, false, out int id);
                        if (r != PresidentRequestCheck.Ready) continue;
                        drafted.Add(kind);
                        ProposalState p = s.Governance.Proposals.Find(x => x.Id == id)!;
                        Assert.True(CommandBundleExecutor.TryBuild(p, out List<ICommand>? commands));
                        TickResult t = Tick.Run(s, commands!);
                        Assert.True(t.Rejected.Count == 0, "seed " + seed + " " + kind + " region " + region + " rejected " + string.Join(",", t.Rejected));
                        if (kind == PresidentRequestKind.Funding || kind == PresidentRequestKind.Hire) break;
                    }
                }
            }
            // 資金は足りている世界が多いので、借入は理由（NotNeeded）で返ってよい
            foreach (PresidentRequestKind kind in kinds)
                if (kind != PresidentRequestKind.Funding) Assert.Contains(kind, drafted);
        }
    }
}

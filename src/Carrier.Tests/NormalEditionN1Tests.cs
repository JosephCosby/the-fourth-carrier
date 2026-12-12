using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 通常版 N1 の Core の直し（docs/showcase/normal-edition.md・docs/governance/core-proposal-generator.md の 22・23・economy.md の CS-3）
    public sealed class NormalEditionN1Tests
    {
        private const long Seed = 950301L;

        private static License PlayerLicense(WorldState s) => s.Licenses.First(l => l.Holder.Value == 1 && l.Status == LicenseStatus.Active);

        [Fact]
        public void FoundingLicense_CountsDutyAndExpiryFromPlayStart()
        {
            WorldState s = FoundingStart.Create(Seed);
            License lic = PlayerLicense(s);
            Assert.Equal(NewGameWorld.MilestoneTick + FoundingStart.PlayStartTick, lic.Milestones![0].Deadline.Value);
            Assert.Equal(NewGameWorld.InitialLicenseTerm + FoundingStart.PlayStartTick, lic.Expiry.Value);
            // IPO 直前の始まりは動かさない
            WorldState established = EstablishedStart.CreateFromSeed(Seed);
            License old = PlayerLicense(established);
            Assert.True(old.Milestones == null || old.Milestones.Length == 0 || old.Milestones[0].Deadline.Value == NewGameWorld.MilestoneTick);
        }

        [Fact]
        public void Compliance_HasNeedWhileTheFirstCoverageDutyIsNearAndUnmet()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int i = 0; i < FoundingStart.PlayStartTick; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            (long need, long amount) = ProposalGenerator.ComplianceState(s);
            Assert.True(need > 0);
            Assert.True(amount > 0 && amount <= need);
        }

        [Fact]
        public void UsoMarkets_GetNoPartialEntryProposals()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int i = 0; i < FoundingStart.PlayStartTick; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            Span<bool> uso = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, LawModule.ParamsFor(s.Difficulty), uso);
            foreach (ProposalState p in s.Governance.Proposals)
            {
                if (p.Kind == ProposalKind.RegulatoryCompliance) continue;
                foreach (ProposalAction a in p.Actions)
                    if (a.CommandId == GovernanceConstants.CommandIdPlaceCapex) Assert.False(uso[a.Target0], p.Kind + " が指定の地域 " + a.Target0 + " に設備を置いた");
            }
        }

        [Fact]
        public void CapexCap_NeverBlocksTheLegalDutyWithinCash()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int i = 0; i < FoundingStart.PlayStartTick; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            (long need, _) = ProposalGenerator.ComplianceState(s);
            long cashRoom = s.Cash[0].Raw - Carrier.Core.Politics.AuctionBidding.WcMin(s, 0).Raw;
            Assert.True(Tick.CapexCap(s, new EntityId(1)).Raw >= Math.Min(need, cashRoom));
        }

        // 26 型（費用の見直し・広告）: EBITDA が目標に届かない年度の 2 期目の初めに 1 回、他社の広告の率の平均（競合並み）まで下げる（core-proposal-generator.md の 26）
        [Fact]
        public void CostReview_LowersAdsOnlyToTheRivalsAverage_OnceAYear_WhenEbitdaLags()
        {
            WorldState s = FoundingStart.Create(Seed);
            for (int i = 0; i < 16; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            Carrier.Core.Economy.Sr.Write(s, Carrier.Core.Economy.Sr.C7_Revenue, 1_000_000_000_000L);   // 前の期の売上（命令なしでは加入者がいない）
            Carrier.Core.Economy.Sr.Write(s, Carrier.Core.Economy.Sr.C8_OperatingIncome, 0);
            s.Tick = new TickIndex(s.Tick.Value + 1);
            FiscalPlanState f = s.FiscalPlan;
            f.PillarCount = 2;
            f.PlanPillarId[1] = FiscalPlanParams.PillarEbitda;
            f.PlanB[1] = 0;
            f.PlanT[1] = long.MaxValue / 8;   // 目標に遠く届かない
            f.PlanQuarter = 1;
            long sum = 0, n = 0;
            for (int c = 1; c < Dim.Companies; c++) if (s.CompaniesArr[c].Active) { sum += s.AdBudget[c].Raw; n++; }
            long rivals = sum / n;

            s.AdBudget[0] = new Money(rivals + 300);
            Assert.Equal(300L, ProposalGenerator.CostReviewCut(s));       // 不足が大きくても競合並みより下げない
            s.AdBudget[0] = new Money(rivals);
            Assert.Equal(0L, ProposalGenerator.CostReviewCut(s));         // 競合並みなら出さない
            s.AdBudget[0] = new Money(rivals + 300);
            f.PlanQuarter = 2;
            Assert.Equal(0L, ProposalGenerator.CostReviewCut(s));         // 年度に 1 回（2 期目の初めだけ）
            f.PlanQuarter = 1;
            f.PlanT[1] = f.PlanB[1] - 1;                                   // 目標に届いている
            Assert.Equal(0L, ProposalGenerator.CostReviewCut(s));
        }
    }
}

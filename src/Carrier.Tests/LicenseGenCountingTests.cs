using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>LIC-3・auction.md §2.7.4: 義務の段の達成・K_duty・是正の上限は、その免許の世代以上の局で数える（k69）</summary>
    public class LicenseGenCountingTests
    {
        private static long Req(long bp, int m) => NetworkPhysics.RequiredEquipRawFor(LicenseRules.BpToFx(bp).Raw, m);

        private static void SetStations(WorldState s, int slot, int gen, long bp)
        {
            for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetEquip(s, slot, m, gen, 0, Req(bp, m));
            NetworkPhysics.RefreshCoverage(s);
        }

        private static bool[] Met(WorldState s, int licIdx)
        {
            LicenseRules.EvaluateMilestones(s, licIdx, new EventBuffer());
            return s.Licenses[licIdx].Milestones.Select(m => m.Met).ToArray();
        }

        [Fact]
        public void Gen1License_Gen0Stations90Percent_MeetNeitherOpeningNorNationalStage()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 1, 0, 1_000_000);   // 世代 1・低
            M3Fixture.Grant(s, 0, 1, 0, 0, 1_000_000);   // 世代 0 の局を稼働に数える免許（LIC-10d・k94）
            s.Tick = new TickIndex(1);
            SetStations(s, 0, 0, 9_000);
            Assert.Equal(new[] { false, false, false }, Met(s, 0));
            Assert.Equal(0, LicenseRules.NationalCoverageBp(s, 0, 1));
            Assert.True(LicenseRules.NationalCoverageBp(s, 0) >= 8_900);   // 全世代の被覆（客の選び・USO が読む）は変わらない
        }

        [Fact]
        public void Gen1License_OpeningStageMetWhenEveryMarketHasFivePercentOfGen1Stations()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 1, 0, 1_000_000);
            M3Fixture.Grant(s, 0, 1, 0, 0, 1_000_000);   // LIC-10d・k94
            s.Tick = new TickIndex(1);
            SetStations(s, 0, 0, 9_000);

            // 1 市場だけ欠けても開局は済まない
            for (int m = 0; m < Dim.Markets - 1; m++) M3Fixture.SetEquip(s, 0, m, 1, 0, Req(500, m));
            NetworkPhysics.RefreshCoverage(s);
            Assert.Equal(new[] { false, false, false }, Met(s, 0));

            M3Fixture.SetEquip(s, 0, Dim.Markets - 1, 1, 0, Req(500, Dim.Markets - 1));
            NetworkPhysics.RefreshCoverage(s);
            // 開局（5%）だけ済み、全国 45% の段は世代 1 の局が 5% では届かない
            Assert.Equal(new[] { true, false, false }, Met(s, 0));
        }

        [Fact]
        public void Gen0License_Gen1StationsAdvanceTheStages()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);   // 世代 0（世代 G 以上＝全世代）
            M3Fixture.Grant(s, 0, 1, 1, 0, 1_000_000);   // 世代 1 の局を稼働に数える免許（LIC-10d・k94）
            s.Tick = new TickIndex(1);
            SetStations(s, 0, 1, 9_000);                 // 局は世代 1 だけ
            Assert.Equal(new[] { true, true, true }, Met(s, 0));
        }

        [Fact]
        public void SingleMilestoneLicense_IsCountedNationally_NotAsOpening()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
            License lic = s.Licenses[0];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(8), TargetCov = LicenseRules.BpToFx(4_500), Met = false } };
            s.Licenses[0] = lic;
            Assert.False(LicenseRules.IsOpeningStage(in lic, 0));
            for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetEquip(s, 0, m, 0, 0, Req(m == 0 ? 9_000 : 4_000, m));
            NetworkPhysics.RefreshCoverage(s);
            Assert.True(LicenseRules.NationalCoverageBp(s, 0) >= 4_500);   // 全国では届き、各市場では届かない
            Assert.Equal(new[] { true }, Met(s, 0));
        }

        [Fact]
        public void DutyBuildout_ForGenGLot_EqualsOpeningRateInEveryMarket_WhenNoGenGStations_AndAuc36RejectsAtThatAmount()
        {
            WorldState s = M3AuctionFixture.Create();   // 自社は世代 0 の局を満被覆に近く持つ。ロットは世代 2
            const int player = M3AuctionFixture.PlayerSlot;
            s.BidCap[player] = new Money(long.MaxValue / 4);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, gen: 2);
            long expected = 0;
            for (int m = 0; m < Dim.Markets; m++) expected += Req(LawParams.MilestoneCoverageBp[AuctionParams.TierLow, 0], m);
            Money duty = AuctionBidding.DutyBuildout(s, player, in lot);
            Assert.Equal(expected, duty.Raw);

            // 世代 G の局があれば、その分だけ減る（世代 G の免許を持つ間・LIC-10d・k94）
            M3Fixture.Grant(s, player, 5, 2, 0, 1_000_000);
            M3Fixture.SetEquip(s, player, 0, 2, 0, Req(500, 0));
            Assert.Equal(expected - Req(500, 0), AuctionBidding.DutyBuildout(s, player, in lot).Raw);
            M3Fixture.SetEquip(s, player, 0, 2, 0, 0);

            // 世代 0 のロットは世代 0 の局で数える（今までどおり）
            Lot lot0 = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, gen: 0);
            Assert.Equal(0, AuctionBidding.DutyBuildout(s, player, in lot0).Raw);

            Money cap = AuctionBidding.ComputeBidCapacity(s, player) - duty;
            Assert.Equal(ReasonCode.NoCapacity, AuctionBidding.CheckBidTerms(s, AuctionParams.Default, player, in lot, cap + new Money(1)));
            Assert.NotEqual(ReasonCode.NoCapacity, AuctionBidding.CheckBidTerms(s, AuctionParams.Default, player, in lot, cap));
        }

        [Fact]
        public void CureCapacity_CountsOnlyStationsAndOrdersOfTheLicenseGenAndAbove()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 1, 2, 1_000_000);   // 世代 1
            M3Fixture.Grant(s, 0, 1, 0, 2, 1_000_000);   // 世代 0
            s.Tick = new TickIndex(20);
            for (int i = 0; i < 2; i++)
            {
                License l = s.Licenses[i];
                l.Milestones = new[] { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
                s.Licenses[i] = l;
            }
            SetStations(s, 0, 0, 10_000);   // 世代 0 だけで満被覆
            License gen1 = s.Licenses[0], gen0 = s.Licenses[1];
            Assert.Equal(1, gen1.Gen);
            Assert.Equal(0, gen0.Gen);

            long target = Req(6_000, 0);
            Assert.Equal(target, DeploymentHalt.RemainingCureCapacity(s, in gen1, 0));   // 世代 0 の局は数えない
            Assert.Equal(0, DeploymentHalt.RemainingCureCapacity(s, in gen0, 0));
            Assert.True(DeploymentHalt.CureRequiresDeploymentIn(s, in gen1, 0));
            Assert.False(DeploymentHalt.CureRequiresDeploymentIn(s, in gen0, 0));

            // 世代 1 の局・世代 1 の発注は数える。世代 0 の発注は数えない
            M3Fixture.SetEquip(s, 0, 0, 1, 0, target / 4);
            Assert.Equal(target - target / 4, DeploymentHalt.RemainingCureCapacity(s, in gen1, 0));
            s.CapexOrders.Add(new CapexOrder { Company = gen1.Holder, Market = new EntityId(0), Gen = 0, Amount = new Money(1_000_000), OrderTick = new TickIndex(20) });
            Assert.Equal(target - target / 4, DeploymentHalt.RemainingCureCapacity(s, in gen1, 0));
            s.CapexOrders.Add(new CapexOrder { Company = gen1.Holder, Market = new EntityId(0), Gen = 1, Amount = new Money(1_000_000), OrderTick = new TickIndex(20) });
            Assert.True(DeploymentHalt.RemainingCureCapacity(s, in gen1, 0) < target - target / 4);
        }

        // ── USO 指定で未参入の市場は開局の対象にしない（入ると 60% の義務者になる）──

        private static bool[] BlockedMask(WorldState s, int slot)
        {
            var b = new bool[Dim.Markets];
            LicenseRules.UsoEntryBlockedMask(s, slot, b);
            return b;
        }

        private static WorldState UsoWorld(int licenseSlot)
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;                                   // USO 指定が 3 市場ある
            M3Fixture.Grant(s, licenseSlot, 0, 0, 0, 1_000_000);     // 世代 0・低（開局 5%）
            M3Fixture.Grant(s, licenseSlot, 1, 1, 0, 1_000_000);     // 世代 1 の局を稼働に数える免許（LIC-10d・k94）
            s.Tick = new TickIndex(4);
            NetworkPhysics.RefreshCoverage(s);
            return s;
        }

        [Fact]
        public void OpeningStage_SkipsUsoMarketsTheCompanyHasNotEntered()
        {
            WorldState s = UsoWorld(0);
            bool[] blocked = BlockedMask(s, 0);
            Assert.Contains(true, blocked);
            Assert.Contains(false, blocked);
            for (int m = 0; m < Dim.Markets; m++)
                if (!blocked[m]) M3Fixture.SetEquip(s, 0, m, 0, 0, Req(500, m));
            NetworkPhysics.RefreshCoverage(s);
            Assert.Equal(new[] { true, false, false }, Met(s, 0));   // 未参入の USO の地域に建てなくても開局は済む

            WorldState s2 = UsoWorld(0);
            int skip = Array.IndexOf(blocked, false);
            for (int m = 0; m < Dim.Markets; m++)
                if (!blocked[m] && m != skip) M3Fixture.SetEquip(s2, 0, m, 0, 0, Req(500, m));
            NetworkPhysics.RefreshCoverage(s2);
            Assert.False(Met(s2, 0)[0]);                              // 参入できる市場が欠けたら済まない
        }

        [Fact]
        public void OpeningStage_UsoMarketOnceEnteredIsCounted()
        {
            WorldState s = UsoWorld(0);
            bool[] blocked = BlockedMask(s, 0);
            int entered = Array.IndexOf(blocked, true);
            for (int m = 0; m < Dim.Markets; m++)
                if (!blocked[m]) M3Fixture.SetEquip(s, 0, m, 0, 0, Req(500, m));
            M3Fixture.SetEquip(s, 0, entered, 1, 0, Req(600, entered));   // 世代 1 の局で入った（全世代の被覆が存在の閾値 5% 以上）
            NetworkPhysics.RefreshCoverage(s);
            Assert.False(BlockedMask(s, 0)[entered]);
            Assert.True(Met(s, 0)[0]);
        }

        [Fact]
        public void Cure_DoesNotRequireDeploymentInUnenteredUsoMarketForOpeningStage()
        {
            WorldState s = UsoWorld(0);
            bool[] blocked = BlockedMask(s, 0);
            s.Tick = new TickIndex(10);                               // 開局の期限（8）だけ過ぎた
            License lic = s.Licenses[0];
            int mBlocked = Array.IndexOf(blocked, true), mFree = Array.IndexOf(blocked, false);
            Assert.False(DeploymentHalt.CureRequiresDeploymentIn(s, in lic, mBlocked));
            Assert.True(DeploymentHalt.CureRequiresDeploymentIn(s, in lic, mFree));
            Assert.Equal(0, DeploymentHalt.RemainingCureCapacity(s, in lic, mBlocked));
        }

        [Fact]
        public void DutyBuildout_ExcludesUsoMarketsTheCompanyHasNotEntered()
        {
            WorldState s = M3AuctionFixture.Create();                 // 自社は全市場に世代 0 の局を持つ
            s.Regime = Regime.SOC;
            const int player = M3AuctionFixture.PlayerSlot;
            bool[] blocked = BlockedMask(s, player);
            Assert.Contains(true, blocked);
            for (int m = 0; m < Dim.Markets; m++)
                if (blocked[m]) M3Fixture.SetEquip(s, player, m, 0, 0, 0);   // USO の地域には入っていない
            NetworkPhysics.RefreshCoverage(s);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, gen: 2);
            long expected = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (!blocked[m]) expected += Req(500, m);
            Assert.Equal(expected, AuctionBidding.DutyBuildout(s, player, in lot).Raw);
            // V_i の網の側は外さない
            Assert.True(AuctionValuation.NetworkBuildoutTo(s, player, AuctionLicenseTerms.FirstTargetCov(0), 2).Raw > expected);
        }

        [Fact]
        public void ComplianceNeed_OpeningBranch_SkipsUnenteredUsoMarkets()
        {
            WorldState s = UsoWorld(0);
            bool[] blocked = BlockedMask(s, 0);
            // 期限 8・今 4・先読み 2 期 → 残り 2 期。USO の地域は全部未参入なので、不足は参入できる市場の開局の分だけ
            long expected = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (!blocked[m]) expected += (Req(500, m) + 1) / 2;
            Assert.Contains(true, blocked);
            Assert.Equal(expected, Carrier.Core.Governance.ProposalGenerator.ComplianceState(s).Need);
        }

        [Fact]
        public void AiBaseNeeds_OpeningStage_SkipsUnenteredUsoMarkets()
        {
            WorldState s = UsoWorld(1);
            bool[] blocked = BlockedMask(s, 1);
            Assert.Contains(true, blocked);
            var need = new long[Dim.Markets];
            Carrier.Core.Ai.AiFunds.BaseNeeds(s, 1, need);
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (blocked[m]) Assert.Equal(0, need[m]);
                else Assert.Equal(Req(500, m), need[m]);
            }
        }

        [Fact]
        public void ComplaintTrigger_UsesTheFirstNationalStageTarget_NotTheOpeningRate()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);   // 3 段・中（開局 7.5%・全国 60%）
            M3Fixture.SetCovBp(s, 0, 0, 4_000);          // 開局の近似（17.5%）なら満たすが、全国の段 60% + 10pt には届かない
            Assert.True(Carrier.Core.MinorEvents.MinorEventCatalog.TriggerMet(s, MinorEventKind.Complaint, 1, 0));
            M3Fixture.SetCovBp(s, 0, 0, 7_500);
            Assert.False(Carrier.Core.MinorEvents.MinorEventCatalog.TriggerMet(s, MinorEventKind.Complaint, 1, 0));
        }

        [Fact]
        public void AiPlacement_WhenNewestGenLicenseIsHalted_CutsTheOrderAtTheCureLimit()
        {
            WorldState s = M3Fixture.New();
            s.CurrentGen = 1;
            EntityId ai = M3Fixture.Id(s, 1);
            M3Fixture.Grant(s, 1, 0, 0, 2, 1_000_000);   // 世代 0（停止していない）
            M3Fixture.Grant(s, 1, 1, 1, 2, 1_000_000);   // 世代 1（停止中）
            s.Tick = new TickIndex(20);
            License halted = s.Licenses[1];
            halted.Milestones = new[] { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
            halted.SanctionStep = 4; halted.CurrentSanctionStep = 4;
            s.Licenses[1] = halted;
            long limit = DeploymentHalt.RemainingCureCapacity(s, in halted, 0);
            Assert.True(limit > 0);

            var amount = new Money(limit * 2);
            Assert.False(Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, ai, 1, 0, amount));   // 切らないと世代 0 へ回る
            Money cut = AiEquipmentInvestment.CapToCureLimit(s, ai, 0, amount);
            Assert.Equal(limit, cut.Raw);
            Assert.True(Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, ai, 1, 0, cut));

            // 上限の内ならそのまま
            Assert.Equal(limit, AiEquipmentInvestment.CapToCureLimit(s, ai, 0, new Money(limit)).Raw);
            // 停止していなければそのまま
            halted.SanctionStep = 0; halted.CurrentSanctionStep = 0; s.Licenses[1] = halted;
            Assert.Equal(amount.Raw, AiEquipmentInvestment.CapToCureLimit(s, ai, 0, amount).Raw);
        }

        [Fact]
        public void AuctionTermsReadTheSameRatesAsLawParams()
        {
            for (int t = 0; t <= AuctionParams.TierHigh; t++)
            {
                Milestone[] a = AuctionLicenseTerms.MakeMilestones(new TickIndex(0), t);
                Milestone[] b = LicenseRules.MakeMilestones(new TickIndex(0), t);
                for (int k = 0; k < 3; k++) Assert.Equal(b[k].TargetCov.Raw, a[k].TargetCov.Raw);
                Assert.Equal(LicenseRules.BpToFx(LawParams.MilestoneCoverageBp[t, 0]).Raw, AuctionLicenseTerms.FirstTargetCov(t).Raw);
                Assert.Equal(LicenseRules.BpToFx(LawParams.MilestoneCoverageBp[t, 2]).Raw, AuctionLicenseTerms.FinalTargetCov(t).Raw);
            }
            Assert.Equal(750, LawParams.MilestoneCoverageBp[1, 0]);
        }
    }
}

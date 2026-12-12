using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Campaign;
using Carrier.Core.Commands;
using Carrier.Core.Delegation;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// core#16（需要総量 N の成長と上限 N̄）・core#2（委任項目 1 の更新閾値）・core#18（資本蓄積のスコア算入）。
    /// </summary>
    public class GrowthDelegationScoreTests
    {
        private const long Seed = 20260819;

        private static long TotalN(WorldState s) => s.N.Sum();

        // ── core#16 ─────────────────────────────────────────────────────────────

        [Fact]
        public void DemandGrowth_GrowsEachTick_FollowingFormula()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.C = Fx.Zero;
            long before = s.N[WorldState.IdxMS(0, 1)];
            DemandGrowth.Step(s);
            // c = 0: ×(1 + 1.20/400) = ×1.003（切り捨て）
            Assert.Equal(before * 1003 / 1000, s.N[WorldState.IdxMS(0, 1)]);
            Assert.True(TotalN(s) > NewGameWorld.NationalDemand);
        }

        [Fact]
        public void DemandGrowth_ResponsesToBusinessCycle()
        {
            WorldState up = NewGameWorld.Create(Seed, Difficulty.Standard);
            WorldState down = NewGameWorld.Create(Seed, Difficulty.Standard);
            up.C = EconParams.BpsToFx(400);      // c = +4.00%pt
            down.C = EconParams.BpsToFx(-400);
            DemandGrowth.Step(up);
            DemandGrowth.Step(down);
            Assert.True(TotalN(up) > TotalN(down));
        }

        [Fact]
        public void DemandGrowth_StopsAtCap_1_6xInitial()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.C = EconParams.BpsToFx(400);
            for (int i = 0; i < 400; i++) DemandGrowth.Step(s);
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Segments; g++)
                Assert.Equal(NewGameWorld.DemandCap(m, g), s.N[WorldState.IdxMS(m, g)]);
            Assert.InRange(TotalN(s), NewGameWorld.NationalDemand * 16 / 10 - 3, NewGameWorld.NationalDemand * 16 / 10);
        }

        [Fact]
        public void DemandGrowth_DifficultyMultiplier_ChangesGrowth()
        {
            long[] after = new long[3];
            Difficulty[] ds = { Difficulty.Standard, Difficulty.Challenge, Difficulty.Harsh };
            for (int i = 0; i < 3; i++)
            {
                WorldState s = NewGameWorld.Create(Seed, ds[i]);
                s.C = Fx.Zero;   // 景気の影響を除き g_sub 乗数だけを見る
                DemandGrowth.Step(s);
                after[i] = TotalN(s);
            }
            Assert.True(after[0] > after[1]);
            Assert.True(after[1] > after[2]);
            Assert.True(after[2] > NewGameWorld.NationalDemand);   // 過酷でも 0.84%／年で伸びる
        }

        [Fact]
        public void Tick_GrowsN_ThroughT4()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            long before = TotalN(s);
            (WorldState next, Carrier.Verification.VerifyResult verify, _) = M2Fixture.Step(s);
            Assert.True(verify.Ok, "検証違反: " + verify);
            Assert.True(TotalN(next) > before);
        }

        // ── core#2 ──────────────────────────────────────────────────────────────

        private static WorldState WorldWithEquip(long equip, int market = 0)
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Equip[WorldState.IdxCMG(0, market, s.CurrentGen)] = new Money(equip);
            s.Stations[WorldState.IdxCMG(0, market, s.CurrentGen)] = new Money(equip);   // 局の物量（r6）
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(equip);
            s.DelegationOn[0] = true;
            return s;
        }

        [Fact]
        public void DelegationItem1_NoOrder_WhenYoungAndNotBusy()
        {
            WorldState s = WorldWithEquip(1_000_000_000L);
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(23 * Fx.OneRaw);
            Assert.DoesNotContain(Delegation.Plan(s), a => a.Item == 0);
        }

        [Fact]
        public void DelegationItem1_Orders_WhenAgeReachesAHalf_UpTo5PercentOfBookValue()
        {
            WorldState s = WorldWithEquip(1_000_000_000L);
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(24 * Fx.OneRaw);
            DelegationAction a = Assert.Single(Delegation.Plan(s), x => x.Item == 0);
            var cmd = Assert.IsType<PlaceCapex>(a.Command);
            Money bv = BusinessEconomy.EquipmentBookValue(s, 0);
            Assert.Equal(Round.Floor(bv, 5, 100), cmd.Amount);
            Assert.Equal(0, cmd.Market);
        }

        [Fact]
        public void DelegationItem1_Orders_WhenUtilizationReaches90Percent()
        {
            WorldState s = WorldWithEquip(1_000_000_000L);
            long cap = QualityIndex.Capacity(s, 0, 0);
            Assert.True(cap > 0);
            // 稼働率 ≈ 0.95（負荷 ＝ 容量 × 0.95 を 1 セグメントに置く）
            s.SubN[WorldState.IdxCMS(0, 0, 1)] = cap * 95 / 100;
            Assert.Single(Delegation.Plan(s), x => x.Item == 0);

            s.SubN[WorldState.IdxCMS(0, 0, 1)] = cap * 80 / 100;
            Assert.DoesNotContain(Delegation.Plan(s), x => x.Item == 0);
        }

        [Fact]
        public void DelegationItem1_OnlyQualifyingMarkets_AndTotalWithinCap()
        {
            WorldState s = WorldWithEquip(1_000_000_000L, market: 0);
            s.Equip[WorldState.IdxCMG(0, 2, s.CurrentGen)] = new Money(1_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 2, s.CurrentGen)] = new Money(1_000_000_000L);   // 局の物量（r6）
            s.Equip[WorldState.IdxCMG(0, 3, s.CurrentGen)] = new Money(1_000_000_000L);
            s.Stations[WorldState.IdxCMG(0, 3, s.CurrentGen)] = new Money(1_000_000_000L);   // 局の物量（r6）
            int a03 = WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost));
            s.Accounts[a03] = s.Accounts[a03] + new Money(2_000_000_000L);
            s.EquipAge[WorldState.IdxCMG(0, 0, s.CurrentGen)] = new Fx(30 * Fx.OneRaw);
            s.EquipAge[WorldState.IdxCMG(0, 3, s.CurrentGen)] = new Fx(24 * Fx.OneRaw);
            // 市場 2 は若い

            var orders = Delegation.Plan(s).Where(x => x.Item == 0).Select(x => (PlaceCapex)x.Command).ToList();
            Assert.Equal(new[] { 0, 3 }, orders.Select(o => o.Market).ToArray());
            Money cap = Round.Floor(BusinessEconomy.EquipmentBookValue(s, 0), 5, 100);
            Assert.True(orders.Sum(o => o.Amount.Raw) <= cap.Raw);
        }

        // ── core#18 ─────────────────────────────────────────────────────────────

        [Fact]
        public void CapitalAccumulation_IsEquityPerTickOverBase_AndEntersTotal()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Tick = new TickIndex(10);
            long acc = CampaignScore.CapitalAccumulation(s);
            Money eq = BusinessEconomy.Equity(s, 0);
            Assert.Equal(eq.Raw * 100 / (10 * NewGameWorld.InitialEquity), acc);
            Assert.True(acc > 0);

            long total = CampaignScore.Total(s);
            long others = CampaignScore.AchievementSpeed(s) + CampaignScore.BusinessScale(s) + CampaignScore.CapitalEfficiency(s);
            Assert.Equal(others + acc, total);   // 標準難易度（×1.00）・減点 0
        }

        [Fact]
        public void CapitalAccumulation_DoesNotGrowWithTimeAlone()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            s.Tick = new TickIndex(10);
            long at10 = CampaignScore.CapitalAccumulation(s);
            s.Tick = new TickIndex(100);
            Assert.True(CampaignScore.CapitalAccumulation(s) < at10);   // 自己資本が同じなら時間で下がる
            s.Tick = new TickIndex(0);
            Assert.Equal(0, CampaignScore.CapitalAccumulation(s));
        }
    }
}

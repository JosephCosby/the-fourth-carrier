using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class AiEquipmentInvestmentTests
    {
        private const long Seed = 20260827L;
        private const int Player = 0;
        private const int Ai1 = 1;
        private const int Market0 = 0, Market1 = 1;

        /// <summary>プレイヤーのみ加入者を持つ最小世界。AI1 だけを在籍させ、他の AI は不在にする
        /// （`AiEquipmentInvestment` は在籍する会社 1..6 全てを走査するため、対象外の副作用を消す）。</summary>
        private static WorldState MinimalWorld()
        {
            var s = new WorldState
            {
                MasterSeed = Seed,
                Tick = new TickIndex(1),
                Phase = new Phase(0),
                Difficulty = Difficulty.Standard,
                Regime = Regime.IND,
                Stage = Stage.Growth,
                NextEntityId = Dim.Companies + 1,
                CurrentGen = 0,
            };
            NewGameWorld.InitGenerations(s, Seed);

            for (int c = 0; c < Dim.Companies; c++)
            {
                s.CompaniesArr[c] = new Company
                {
                    Id = new EntityId(c + 1),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Active = c == Player || c == Ai1,
                    EntryTick = new TickIndex(0),
                };
            }
            // 発注は敷設できる免許の世代に限る（FR-205・4C）ので、AI1 に現行世代 0 の免許を持たせる
            s.Licenses.Add(new License
            {
                Id = new EntityId(1000), Holder = new EntityId(Ai1 + 1), Status = LicenseStatus.Active,
                Band = 0, Gen = 0, Expiry = new TickIndex(100), Tier = 1, GrantedTick = new TickIndex(0),
            });
            return s;
        }

        private static TickCtx NewCtx(WorldState s) => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };

        /// <summary>
        /// 混雑の増設の独立なオラクル（r3）: 稼働率 &gt; 80% なら 70% に戻す容量ぶんの局。
        /// 局 = Δ容量 × C_new(G_0) × perf_0 ／ (1,000 × perf_current)、切り上げ。
        /// </summary>
        private static long CongestionOracle(WorldState s, int c, int m)
        {
            long cap = QualityIndex.Capacity(s, c, m);
            long load = 0;
            for (int g = 0; g < Dim.Segments; g++) load += s.SubN[WorldState.IdxCMS(c, m, g)];
            if (load * 100 <= cap * 80) return 0;
            long capTarget = (load * 100 + 69) / 70;
            Int128 num = (Int128)(capTarget - cap) * NetworkPhysics.CNewG0 * s.GenPerf[0].Raw;
            Int128 den = (Int128)1_000 * s.GenPerf[s.CurrentGen].Raw;
            return (long)((num + den - 1) / den);
        }

        /// <summary>
        /// 市場 m で AI1 の局を被覆 50% 分置き、加入者を容量の ratioPct% にする。値段は単位運用費と同じ（粗利 0 ⇒ 被覆を広げる投資は出ない）。
        /// </summary>
        private static void Congest(WorldState s, int m, long ratioPct)
        {
            int k = WorldState.IdxCMG(Ai1, m, 0);
            s.Stations[k] = new Money(NetworkPhysics.RequiredEquipRawFor(PriceMath.Ratio(50, 100).Raw, m));
            NetworkPhysics.RefreshCoverage(s);
            long cap = QualityIndex.Capacity(s, Ai1, m);
            s.SubN[WorldState.IdxCMS(Ai1, m, 0)] = cap * ratioPct / 100;
            for (int g = 0; g < Dim.Segments; g++)
            {
                s.N[WorldState.IdxMS(m, g)] = cap * 2;
                s.P[WorldState.IdxCMS(Ai1, m, g)] = new Money(BusinessEconomy.CBase);
            }
        }

        [Fact]
        public void Apply_AddsCapacity_WhenUtilizationExceedsEightyPercent()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 95);
            s.Cash[Ai1] = new Money(1_000_000_000_000_000L);

            long exp = CongestionOracle(s, Ai1, Market0);
            Assert.True(exp > 0);
            Assert.Equal(0, AiEquipmentInvestment.CoverageNeed(s, Ai1, Market0, Carrier.Core.Ai.AiBidPolicy.AnnuityFactorRaw(500, 40)));   // 粗利 0
            Assert.True(exp < Tick.CapexCap(s, new EntityId(Ai1 + 1)).Raw, "発注上限に掛からない設計値（前提）");

            TickCtx ctx = NewCtx(s);
            AiEquipmentInvestment.Apply(ctx);

            CapexOrder order = Assert.Single(s.CapexOrders);
            Assert.Equal(new EntityId(Ai1 + 1), order.Company);
            Assert.Equal(Market0, order.Market.Value);
            Assert.Equal(s.CurrentGen, order.Gen);            // 購入世代は current_gen 固定
            Assert.Equal(new Money(exp), order.Amount);
            var ev = Assert.IsType<AiEquipmentInvestmentOrdered>(Assert.Single(ctx.Ev.Items));
            Assert.False(ev.CapClamped);
        }

        [Fact]
        public void Apply_OrdersNothing_WhenUncongested_AndCoverageDoesNotPay()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 70);
            s.Cash[Ai1] = new Money(1_000_000_000_000_000L);
            Assert.Equal(0, CongestionOracle(s, Ai1, Market0));

            TickCtx ctx = NewCtx(s);
            AiEquipmentInvestment.Apply(ctx);
            Assert.Empty(s.CapexOrders);
            Assert.Empty(ctx.Ev.Items);
        }

        /// <summary>被覆を広げる投資は粗利が正のときだけ出て、割引率が高いほど小さい（r3 の NPV）。</summary>
        [Fact]
        public void CoverageNeed_IsPositiveOnlyWithMargin_AndShrinksWithHigherDiscountRate()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 50);
            Assert.Equal(0, AiEquipmentInvestment.CoverageNeed(s, Ai1, Market0, Carrier.Core.Ai.AiBidPolicy.AnnuityFactorRaw(500, 40)));
            for (int g = 0; g < Dim.Segments; g++) s.P[WorldState.IdxCMS(Ai1, Market0, g)] = new Money(10_000);
            long low = AiEquipmentInvestment.CoverageNeed(s, Ai1, Market0, Carrier.Core.Ai.AiBidPolicy.AnnuityFactorRaw(500, 40));
            long high = AiEquipmentInvestment.CoverageNeed(s, Ai1, Market0, Carrier.Core.Ai.AiBidPolicy.AnnuityFactorRaw(3_000, 40));
            Assert.True(low > 0, "粗利が正なら被覆を広げる");
            Assert.True(high <= low, $"割引率が高いと投資は小さい: {high} ≤ {low}");
        }

        /// <summary>**ゲート1（現金 &lt; 4 ティック opex）**: 混雑していても現金が負なら発注しない。</summary>
        [Fact]
        public void Apply_OrdersNothing_WhenCashIsBelowFourTickOpexFloor()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 95);
            s.Cash[Ai1] = new Money(-1);
            Assert.True(CongestionOracle(s, Ai1, Market0) > 0, "混雑そのものは健在（前提）");

            TickCtx ctx = NewCtx(s);
            AiEquipmentInvestment.Apply(ctx);
            Assert.Empty(s.CapexOrders);
            Assert.Empty(ctx.Ev.Items);
        }

        /// <summary>**ゲート2（発注上限）＋ゲート4（`E-R2` 最大剰余法によるマーケット別按分）**。</summary>
        [Fact]
        public void Apply_ClampsAndProportionallyAllocates_WhenTotalDesiredExceedsCapexCap()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 99);
            Congest(s, Market1, 90);
            long desired0 = CongestionOracle(s, Ai1, Market0);
            long desired1 = CongestionOracle(s, Ai1, Market1);
            Assert.True(desired0 > 0 && desired1 > 0);

            long totalDesired = desired0 + desired1;
            // 現金は 4 期の営業費用のゲートを越えるだけ持たせ、上限は営業 CF の通常規則（前 4 期 × 2）で総額の 60% に絞る
            s.Cash[Ai1] = new Money(1_000_000_000_000_000L);
            s.EverPositiveOcf[Ai1] = true;
            s.OcfMa4[Ai1 * Dim.EbitMa4Len] = new Money(totalDesired * 6 / 10 / 2);
            Money cap = Tick.CapexCap(s, new EntityId(Ai1 + 1));
            Assert.True(cap.Raw > 0 && cap.Raw < totalDesired, "発注上限が正かつ総額未満（前提）");

            Span<long> desired = stackalloc long[Dim.Markets];
            desired[Market0] = desired0; desired[Market1] = desired1;
            Span<Money> expectedAlloc = stackalloc Money[Dim.Markets];
            Round.LargestRemainder(cap, desired, expectedAlloc);

            TickCtx ctx = NewCtx(s);
            AiEquipmentInvestment.Apply(ctx);

            Assert.Equal(2, s.CapexOrders.Count);
            Money sumAllocated = Money.Zero;
            foreach (CapexOrder order in s.CapexOrders)
            {
                int m = order.Market.Value;
                Assert.Equal(expectedAlloc[m], order.Amount);
                sumAllocated += order.Amount;
                var ev = Assert.IsType<AiEquipmentInvestmentOrdered>(
                    Assert.Single(ctx.Ev.Items, e => e is AiEquipmentInvestmentOrdered a && a.Market == m));
                Assert.True(ev.CapClamped);
            }
            Assert.Equal(cap, sumAllocated);
        }

        [Fact]
        public void Apply_BuysTheNewestLicensedGeneration_AndNothingWithoutALicense()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 95);
            s.Cash[Ai1] = new Money(1_000_000_000_000_000L);
            s.CurrentGen = 1;                                   // 免許は世代 0 だけ
            AiEquipmentInvestment.Apply(NewCtx(s));
            CapexOrder order = Assert.Single(s.CapexOrders);
            Assert.Equal(0, order.Gen);

            WorldState u = MinimalWorld();
            Congest(u, Market0, 95);
            u.Cash[Ai1] = new Money(1_000_000_000_000_000L);
            u.Licenses.Clear();
            TickCtx ctx = NewCtx(u);
            AiEquipmentInvestment.Apply(ctx);
            Assert.Empty(u.CapexOrders);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is AiEquipmentInvestmentOrdered);
        }

        [Fact]
        public void T1ApplyCommands_OrdersAiEquipmentInvestment_ThroughRealTickWiring()
        {
            WorldState s = MinimalWorld();
            Congest(s, Market0, 95);
            s.Cash[Ai1] = new Money(1_000_000_000_000_000L);
            long exp = CongestionOracle(s, Ai1, Market0);

            TickCtx ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T0_ValidateCommands(ctx);
            Tick.T1_ApplyCommands(ctx);

            Assert.Contains(ctx.Ev.Items, e => e is AiEquipmentInvestmentOrdered);
            Assert.Contains(s.CapexOrders, o => o.Company == new EntityId(Ai1 + 1) && o.Market.Value == Market0 && o.Amount == new Money(exp));
        }
    }
}

using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class BL9529EquipmentBlackoutCapTests
    {
        private const long Seed = 95290829;
        private const int MktA = 2, MktB = 3, MktRest = 1;

        private readonly ITestOutputHelper _o;
        public BL9529EquipmentBlackoutCapTests(ITestOutputHelper o) => _o = o;

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        /// <summary>
        /// 会社 0 の全設備セルを 0 にし、`kA`＝6%・`kB`＝6%・`kRest`＝88%（合計 100 単位）の
        /// 制御された保有簿価構成を作る。φ_gen=1.00 になるよう全セルを `s.CurrentGen` に置く
        /// （既存 `M4EquipmentDisposalTests` と同じ方針）。
        /// </summary>
        private static (WorldState S, EntityId Player, int KA, int KB, int KRest) SetupControlledBook(long seed)
        {
            WorldState s = M2Fixture.Create(seed);
            EntityId player = s.CompaniesArr[0].Id;
            // `M2Fixture.Create` は `Tick = 0` を既定にする。`#23/#24`（`GenAnnTick`／`GenSwTick`）の
            // 「値 0 以下 ＝ 未設定」規約（`NewGameWorld`）と衝突しないよう、非 0 の任意ティックへ進める。
            s.Tick = new TickIndex(30);

            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Gens; g++)
            {
                int k = WorldState.IdxCMG(0, m, g);
                s.Equip[k] = Money.Zero;
                s.Stations[k] = Money.Zero;   // 局の物量（r6）
                s.EquipCost[k] = Money.Zero;
            }

            int kA = WorldState.IdxCMG(0, MktA, s.CurrentGen);
            int kB = WorldState.IdxCMG(0, MktB, s.CurrentGen);
            int kRest = WorldState.IdxCMG(0, MktRest, s.CurrentGen);

            s.Equip[kRest] = new Money(88_000_000_000L);
            s.Stations[kRest] = new Money(88_000_000_000L);   // 局の物量（r6）
            s.EquipCost[kRest] = new Money(88_000_000_000L);
            s.Equip[kA] = new Money(6_000_000_000L);
            s.Stations[kA] = new Money(6_000_000_000L);   // 局の物量（r6）
            s.EquipCost[kA] = new Money(6_000_000_000L);
            s.Equip[kB] = new Money(6_000_000_000L);
            s.Stations[kB] = new Money(6_000_000_000L);   // 局の物量（r6）
            s.EquipCost[kB] = new Money(6_000_000_000L);
            // 保有簿価合計 = 100,000,000,000（100B）。X_eq=10% 上限 = 10,000,000,000（10B）。

            s.Pool = new Money(1_000_000_000_000_000L);   // プール枠は潤沢にし、X_eq だけを孤立させる
            return (s, player, kA, kB, kRest);
        }

        private static TickCtx RunCtx(WorldState s, params ICommand[] cmds)
        {
            var ctx = BareCtx(s, cmds);
            ctx.OpeningPool = s.Pool;
            Tick.T1_ApplyCommands(ctx);
            return ctx;
        }

        // ════════════════════════════════════════════════════════════════════════
        //  (1) ブラックアウト中・X_eq 超過 → 拒否
        // ════════════════════════════════════════════════════════════════════════

        [Fact]
        public void Rejected_WhenSingleOrderExceedsXEq_DuringAnnouncementBlackout()
        {
            (WorldState s, EntityId player, _, _, int kRest) = SetupControlledBook(Seed);
            s.GenAnnTick[1] = s.Tick;   // 告知ティック t_ann を当ティックへ固定 ⇒ 窓の中心
            Assert.True(TradingBlackout.IsGenerationTransitionWindow(s, s.Tick, TradingParams.Default.LBo),
                "前提: 当ティックが世代交代ブラックアウト窓の中であること");

            long over = 11_000_000_000L;   // 11B > 10B(=X_eq 上限＝保有簿価100Bの10%)
            var ctx = RunCtx(s, new SellEquipment(player, MktRest, s.CurrentGen, new Money(over)));

            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.BlackoutWindow, ctx.Rejected[0].Reason);
            Assert.Equal(88_000_000_000L, s.Equip[kRest].Raw);   // 拒否されたので状態は動かない
            _o.WriteLine($"[BL-95-29] ブラックアウト中に 11B（>10B=X_eq 上限）を要求 → {ctx.Rejected[0].Reason} で拒否");
        }

        // ════════════════════════════════════════════════════════════════════════
        //  (2) ブラックアウト中・X_eq 以内 → 通る（正当な更新投資を妨げない。仕様 R3=5〜8%）
        // ════════════════════════════════════════════════════════════════════════

        [Fact]
        public void Accepted_WhenWithinXEq_DuringSwitchBlackout()
        {
            (WorldState s, EntityId player, int kA, _, _) = SetupControlledBook(Seed);
            // 切替ティック t_sw を当ティックへ固定（t_ann ではなく t_sw 側の窓であることを確認する）。
            s.GenSwTick[1] = s.Tick;
            Assert.True(TradingBlackout.IsGenerationTransitionWindow(s, s.Tick, TradingParams.Default.LBo),
                "前提: t_sw 側でもブラックアウト窓の中であること");

            var ctx = RunCtx(s, new SellEquipment(player, MktA, s.CurrentGen, new Money(6_000_000_000L)));   // 6% ≤ 10%

            Assert.Empty(ctx.Rejected);
            Assert.Equal(0L, s.Equip[kA].Raw);   // 全額 6B が実際に除却されている（クランプされずに通る）
            _o.WriteLine("[BL-95-29] t_sw ブラックアウト中の 6%（≤X_eq=10%）は拒否されず除却完了");
        }

        // ════════════════════════════════════════════════════════════════════════
        //  (3) ブラックアウト外 → X_eq 超過でも無制限（既存挙動を壊していないことの確認）
        // ════════════════════════════════════════════════════════════════════════

        [Fact]
        public void Unrestricted_OutsideGenerationBlackout_EvenWhenExceedingXEq()
        {
            (WorldState s, EntityId player, _, _, int kRest) = SetupControlledBook(Seed);
            // GenAnnTick／GenSwTick は既定で未設定（0）のまま ⇒ ブラックアウト窓の外。
            Assert.False(TradingBlackout.IsGenerationTransitionWindow(s, s.Tick, TradingParams.Default.LBo),
                "前提: ブラックアウト窓の外であること");

            long over = 50_000_000_000L;   // 50% ≫ X_eq=10%
            var ctx = RunCtx(s, new SellEquipment(player, MktRest, s.CurrentGen, new Money(over)));

            Assert.Empty(ctx.Rejected);
            Assert.Equal(88_000_000_000L - over, s.Equip[kRest].Raw);
            _o.WriteLine("[BL-95-29] ブラックアウト外の 50%（≫X_eq=10%）は拒否されず全額除却（既存挙動を維持）");
        }

        // ════════════════════════════════════════════════════════════════════════
        //  (4) 分割による迂回の防止 — 同一ティック内の複数注文は合算判定される
        // ════════════════════════════════════════════════════════════════════════

        [Fact]
        public void SplitOrders_CumulativeExceedsXEq_SecondOrderRejected_FirstAccepted()
        {
            (WorldState s, EntityId player, int kA, int kB, _) = SetupControlledBook(Seed);
            s.GenAnnTick[1] = s.Tick;

            // kA=6%・kB=6%。単独ならどちらも X_eq=10% 以内だが、合算すると 12% > 10%。
            var ctx = RunCtx(s,
                new SellEquipment(player, MktA, s.CurrentGen, new Money(6_000_000_000L)),
                new SellEquipment(player, MktB, s.CurrentGen, new Money(6_000_000_000L)));

            Assert.Single(ctx.Rejected);
            Assert.Equal(1, ctx.Rejected[0].CommandIndex);   // 2 件目（index=1）が拒否される
            Assert.Equal(ReasonCode.BlackoutWindow, ctx.Rejected[0].Reason);
            Assert.Equal(0L, s.Equip[kA].Raw);        // 1 件目（6%）は通り、全額除却されている
            Assert.Equal(6_000_000_000L, s.Equip[kB].Raw);   // 2 件目は拒否され、保有に残る
            _o.WriteLine("[BL-95-29] 6%+6% の分割注文 → 1件目は通り2件目（累計12%>10%）が拒否（分割迂回の防止）");
        }

        // ════════════════════════════════════════════════════════════════════════
        //  (5) `ApplySellEquipmentToPool` 直接呼び出しの多重防御（REG-8 と同型）
        // ════════════════════════════════════════════════════════════════════════

        [Fact]
        public void ApplySellEquipmentToPool_ExceedsXEqDuringBlackout_ReturnsZero_DirectCall()
        {
            (WorldState s, _, _, _, int kRest) = SetupControlledBook(Seed);
            s.GenAnnTick[1] = s.Tick;
            var buf = new LedgerBuffer();

            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(
                s, buf, 0, MktRest, s.CurrentGen, new Money(11_000_000_000L));

            Assert.Equal(Money.Zero, proceeds);
            Assert.Equal(88_000_000_000L, s.Equip[kRest].Raw);   // 状態は動かない（早期 return）
            _o.WriteLine("[BL-95-29] 直接呼び出し経路でも多重防御が効く（REG-8 と同型の早期 return）");
        }
    }
}

using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class BL958AiSharesRejectionTests
    {
        private const long Seed = 20260827;
        private static readonly EntityId Player = new EntityId(1);
        private static readonly EntityId Rival = new EntityId(2);   // s.CompaniesArr[1]（Listed・S=1,000,000）

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        private static bool RejectedWith(TickCtx ctx, ReasonCode rc)
        {
            foreach (Rejection r in ctx.Rejected) if (r.Reason == rc) return true;
            return false;
        }

        // ══════════════ ① `ExceedsPositionLimit`（issuer／portfolio 層。`ReasonCode.PositionLimitExceeded`）══

        [Fact]
        public void TradeAiShares_Buy_ExceedsIssuerCap_IsObservablyRejected_ViaPositionLimitExceeded()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;   // コベナンツ層を無効化（`CovenantCapFor` が負値を返す）

            long issuerCap = PoolPositionLimits.IssuerCapShares(s.S[1]);
            Assert.True(issuerCap > 0);

            var cmd = new TradeAiShares(Player, Rival, IsBuy: true, Shares: issuerCap + 1);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.PositionLimitExceeded));
            Assert.Equal(0, s.Hold[1]);   // 全量拒否 ＝ 状態不変
        }

        // ══════════════ ② `ShortSaleNotAllowed`（`ReasonCode.ShortSaleNotAllowed`。新設）══════════════

        [Fact]
        public void TradeAiShares_Sell_MoreThanHeld_IsObservablyRejected_ViaShortSaleNotAllowed()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Hold[1] = 0;   // 保有ゼロ

            var cmd = new TradeAiShares(Player, Rival, IsBuy: false, Shares: 10);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.ShortSaleNotAllowed));
            Assert.Equal(0, s.Hold[1]);
        }

        // ══════════════ ③ `PoolBudgetInsufficient`（`ReasonCode.PoolBudgetInsufficient`。新設）══════════

        [Fact]
        public void TradeAiShares_Sell_ExceedsPoolBudget_IsObservablyRejected()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Hold[1] = 1_000;   // 売れる分を保有させる

            var cmd = new TradeAiShares(Player, Rival, IsBuy: false, Shares: 10);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.PoolBudgetInsufficient));
            Assert.Equal(1_000, s.Hold[1]);   // 全量拒否 ＝ 状態不変
        }

        // ══════════════ ④ `OutOfImpactDomain`（`ReasonCode.OutOfImpactDomain`。新設）══════════════════

        [Fact]
        public void TradeAiShares_Sell_HoldOutOfImpactDomain_IsObservablyRejected()
        {
            WorldState s = M2Fixture.Create(Seed);
            // S[1] = 1,000,000（`M2Fixture` 既定）。定義域: |a/s| ≤ 8/0.35 ≈ 22.857 ⇒ a ≤ 22,857,142。
            s.Hold[1] = 30_000_000;   // 意図的に定義域外まで積んだ手作り状態

            var cmd = new TradeAiShares(Player, Rival, IsBuy: false, Shares: 10);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.OutOfImpactDomain));
            Assert.Equal(30_000_000, s.Hold[1]);   // 全量拒否 ＝ 状態不変
        }
    }
}

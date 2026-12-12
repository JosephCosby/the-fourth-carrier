using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class CapitalPolicyRejectionTests
    {
        private static readonly CapitalParams CP = CapitalParams.Default;

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        private static bool RejectedWith(TickCtx ctx, ReasonCode rc)
        {
            foreach (Rejection r in ctx.Rejected) if (r.Reason == rc) return true;
            return false;
        }

        /// <summary>
        /// **`IssueEquity`**: 発行承認枠が無い状態（付議を一度も行っていない）での増資申請は、
        /// 数量を問わず即座に拒否される（`32` §9.3）。プレイヤーが最も到達しやすい黙殺ケース
        /// ——「増資ボタンを押しても、先に発行承認を取っていなければ何も起きない」を実証する。
        /// </summary>
        [Fact]
        public void IssueEquity_NoAuthorizedCapital_IsObservablyRejected_ViaCapitalNoAuthorizedCapital()
        {
            WorldState s = M4TradingFixture.Listed();

            var cmd = new IssueEquity(new EntityId(1), Shares: 1_000);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.CapitalNoAuthorizedCapital));
            Assert.Equal(0, s.CumAbsorb[0]);   // 何も執行されていない（状態不変）
        }

        /// <summary>
        /// **`BuybackShares`**: 上場前の自社株買いは拒否される（`FR-704`）。
        /// </summary>
        [Fact]
        public void BuybackShares_NotListed_IsObservablyRejected_ViaNotListed()
        {
            WorldState s = M4TradingFixture.Unlisted();

            var cmd = new BuybackShares(new EntityId(1), Shares: 1_000);
            TickCtx ctx = BareCtx(s, cmd);
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.NotListed));
        }

        /// <summary>
        /// **`ProposeAuthorizedCapital`**: 既に有効な発行承認枠がある間の重複付議は拒否される
        /// （`32` §9.3・FR-849①「都度の発行承認」）。プレイヤーが「増資枠のボタンをもう一度押す」
        /// という、ごくありふれた誤操作で到達する。
        /// </summary>
        [Fact]
        public void ProposeAuthorizedCapital_AlreadyOutstanding_IsObservablyRejected_ViaCapitalAuthAlreadyOutstanding()
        {
            WorldState s = M4TradingFixture.Listed();
            var first = new ProposeAuthorizedCapital(new EntityId(1), Shares: 10_000);
            TickCtx ctx1 = BareCtx(s, first);
            Tick.T1_ApplyCommands(ctx1);
            Assert.Empty(ctx1.Rejected);   // 1本目は正常に受理される（前提の確認）
            Assert.True(s.AuthPendingTick.HasValue);

            var second = new ProposeAuthorizedCapital(new EntityId(1), Shares: 10_000);
            TickCtx ctx2 = BareCtx(s, second);
            Tick.T1_ApplyCommands(ctx2);

            Assert.True(RejectedWith(ctx2, ReasonCode.CapitalAuthAlreadyOutstanding));
        }
    }
}

using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1578是正: SC-10のロット不在とSC-12 IPOの6原因を、共通のNotEligibleから
    /// 個別ReasonCodeへ分ける回帰検査。</summary>
    [Collection("M2")]
    public class Ki1578ReasonCodeTests
    {
        private static EntityId Player => new EntityId(1);

        /// <summary>REV-055 failing case (a): 盤上に無いロット番号の入札はBidLotNotFoundになり、
        /// AuctionBidding.CanSubmitBidが返すNotEligible（適格性）とは別コードになる。</summary>
        [Fact]
        public void SubmitBid_UnknownLotId_IsRejectedWithBidLotNotFound_NotNotEligible()
        {
            WorldState s = M3AuctionFixture.Create();
            var cmds = new List<ICommand> { new SubmitBid(Player, new EntityId(999_999), new Money(1)) };

            TickResult res = Tick.Run(s, cmds);

            Assert.Single(res.Rejected);
            Assert.Equal(ReasonCode.BidLotNotFound, res.Rejected[0].Reason);
            Assert.NotEqual(ReasonCode.NotEligible, res.Rejected[0].Reason);
        }

        /// <summary>REV-055 failing case (b): SC-12のIPO棄却は、AlreadyListedとBlackoutで
        /// 別々のReasonCodeになる（以前はどちらもNotEligibleで同じ文だった）。</summary>
        [Fact]
        public void ExecuteIpo_AlreadyListed_IsRejectedWithIpoAlreadyListed()
        {
            WorldState s = M4PoolFixture.Create();   // ListedSince済み
            var cmds = new List<ICommand> { new ExecuteIpo(Player, 1_000) };

            TickResult res = Tick.Run(s, cmds);

            Assert.Single(res.Rejected);
            Assert.Equal(ReasonCode.IpoAlreadyListed, res.Rejected[0].Reason);
        }

        [Fact]
        public void ExecuteIpo_Blackout_IsRejectedWithIpoBlackout_DifferentFromAlreadyListed()
        {
            WorldState s = M4PoolFixture.UnlistedWorld();
            int phase = TradingBlackout.PhaseOf(s.Tick);
            s.BlackoutSet[phase] = true;
            var cmds = new List<ICommand> { new ExecuteIpo(Player, 1_000) };

            TickResult res = Tick.Run(s, cmds);

            Assert.Single(res.Rejected);
            Assert.Equal(ReasonCode.IpoBlackout, res.Rejected[0].Reason);
            Assert.NotEqual(ReasonCode.IpoAlreadyListed, res.Rejected[0].Reason);
            Assert.NotEqual(ReasonCode.NotEligible, res.Rejected[0].Reason);
        }
    }
}

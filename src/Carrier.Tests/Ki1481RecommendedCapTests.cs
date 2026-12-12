using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1481・AUC-14: `RecommendedCap = min(V̂, C_player − K_duty)`。K_duty は自社の今の網から最初の段に届く不足額で、公示の K_buildout は効かない（auction.md §2.7.4）</summary>
    public class Ki1481RecommendedCapTests
    {
        private const int Player = AuctionValuation.PlayerSlot;

        [Fact]
        public void ReturnsValuation_WhenValuationIsTheSmallerSide()
        {
            WorldState s = M3AuctionFixture.Create();
            Money capacity = AuctionBidding.ComputeBidCapacity(s, Player);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, gen: 0);   // 網は世代 0 の局。K_duty はロットの世代以上の局で数える
            Money vHat = new Money(capacity.Raw - 1_000_000_000L);

            Money rec = AuctionBidding.RecommendedCap(s, Player, in lot, vHat);

            Assert.Equal(vHat, rec);
        }

        [Fact]
        public void ReturnsCapacityMinusDuty_WhenValuationIsTheLargerSide()
        {
            WorldState s = M3AuctionFixture.Create();
            Money capacity = AuctionBidding.ComputeBidCapacity(s, Player);
            for (int m = 0; m < Dim.Markets; m++) s.Stations[WorldState.IdxCMG(Player, m, 0)] = Money.Zero;   // 網ゼロ: 最初の段の不足が正
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), new Money(capacity.Raw * 3));
            Money duty = AuctionBidding.DutyBuildout(s, Player, in lot);
            var vHat = new Money(long.MaxValue / 4);

            Money rec = AuctionBidding.RecommendedCap(s, Player, in lot, vHat);

            Assert.True(duty.Raw > 0 && duty < lot.KBuildout);
            Assert.Equal(capacity - duty, rec);
        }

        [Fact]
        public void StaysNegative_WhenDutyExceedsCapacity()
        {
            WorldState s = M3AuctionFixture.Create();
            for (int m = 0; m < Dim.Markets; m++) s.Stations[WorldState.IdxCMG(Player, m, 0)] = Money.Zero;
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero);
            Money duty = AuctionBidding.DutyBuildout(s, Player, in lot);
            s.Cash[Player] = new Money(s.Cash[Player].Raw - AuctionBidding.ComputeBidCapacity(s, Player).Raw + duty.Raw - 1_000_000_000L);   // 余力 ＝ 不足 − 10 億
            Money capacity = AuctionBidding.ComputeBidCapacity(s, Player);
            var vHat = new Money(long.MaxValue / 4);

            Money rec = AuctionBidding.RecommendedCap(s, Player, in lot, vHat);

            Assert.True(rec.Raw < 0, "余力不足は負のまま返す——0 に丸めない（ViewModel の責務）");
            Assert.Equal(capacity - duty, rec);
        }

        [Fact]
        public void IgnoresPublicKBuildout_WhenOwnNetworkAlreadyMeetsTheFirstStep()
        {
            WorldState s = M3AuctionFixture.Create();
            Money capacity = AuctionBidding.ComputeBidCapacity(s, Player);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), new Money(capacity.Raw * 3), gen: 0);   // 世代 0 のロットは世代 0 の局で最初の段に届いている
            var vHat = new Money(long.MaxValue / 4);

            Money rec = AuctionBidding.RecommendedCap(s, Player, in lot, vHat);

            Assert.Equal(Money.Zero, AuctionBidding.DutyBuildout(s, Player, in lot));
            Assert.Equal(capacity, rec);
        }
    }
}

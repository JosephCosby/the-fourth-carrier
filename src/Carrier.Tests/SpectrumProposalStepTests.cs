using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>23 型（周波数確保）の段と 24 型の不足額（docs/governance/core-proposal-generator.md の 23・24 の行）</summary>
    public class SpectrumProposalStepTests
    {
        private const int Player = AuctionValuation.PlayerSlot;
        private static readonly AuctionParams P = AuctionParams.Default;

        // 告知（決済の 8 期前）まで回し、ロットが見える最初の期（決済の 7 期前）の世界を返す
        private static WorldState FirstVisibleTick()
        {
            WorldState s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            int announce = AuctionCalendar.NormalSettleTick(s).Value - AuctionCalendar.AnnounceLead;
            s.Tick = new TickIndex(announce);
            AuctionEngine.Step(s, P, buf, ev);
            M3AuctionFixture.CloseBondAccounts(s, buf);
            s.Tick = new TickIndex(announce + 1);
            return s;
        }

        private static Lot FirstLot(WorldState s)
        {
            (int li, _, _) = ProposalGenerator.SpectrumState(s);
            Assert.True(li >= 0, "前提: 自社が入札資格を持ち推奨上限が最低価格以上のロットがある");
            return s.ActiveLots[li];
        }

        [Fact]
        public void CapStep_IsProposed_WhenTheCapLeftFromThePreviousAuctionIsBelowTheRecommendation()
        {
            WorldState s = FirstVisibleTick();
            Lot lot = FirstLot(s);
            (_, _, Money rec) = ProposalGenerator.SpectrumState(s);
            Assert.True(rec > lot.Reserve, "前提: 推奨が最低価格より高い");
            s.BidCap[Player] = lot.Reserve;                      // 前の競りの上限（最低価格以上・推奨未満）が残っている
            Assert.Equal(1, ProposalGenerator.SpectrumState(s).Step);
        }

        [Fact]
        public void CapStep_IsNotProposedAgain_OnLaterTicks_WhenTheCapReachesTheReserve()
        {
            WorldState s = FirstVisibleTick();
            Lot lot = FirstLot(s);
            s.Tick = new TickIndex(s.Tick.Value + 1);            // 決済の 6 期前
            s.BidCap[Player] = lot.Reserve;
            Assert.Equal(0, ProposalGenerator.SpectrumState(s).Step);
            s.BidCap[Player] = new Money(lot.Reserve.Raw - 1);   // 最低価格に届かない上限は置き直す
            Assert.Equal(1, ProposalGenerator.SpectrumState(s).Step);
        }

        [Fact]
        public void BidStep_NeedsACapAtOrAboveTheReserve()
        {
            WorldState s = FirstVisibleTick();
            Lot lot = FirstLot(s);
            s.Tick = new TickIndex(AuctionCalendar.NormalSettleTick(s).Value - AuctionCalendar.BidLead);
            s.BidCap[Player] = new Money(lot.Reserve.Raw - 1);
            Assert.Equal(0, ProposalGenerator.SpectrumState(s).Step);
            s.BidCap[Player] = lot.Reserve;
            Assert.Equal(2, ProposalGenerator.SpectrumState(s).Step);
        }

        [Fact]
        public void Shortfall_CountsThePayableCash_EvenWhenCapacityAndCapSuffice()
        {
            WorldState s = FirstVisibleTick();
            Lot lot = FirstLot(s);
            s.BidCap[Player] = lot.Reserve;
            Assert.Equal(0L, ProposalGenerator.SpectrumShortfall(s));
            s.Cash[Player] = new Money(lot.Reserve.Raw - 1_000_000_000L);   // 払える現金が最低価格に 10 億足りない（入札余力は未使用の枠で足りる）
            Assert.True(AuctionBidding.ComputeBidCapacity(s, Player) - AuctionBidding.DutyBuildout(s, Player, in lot) >= lot.Reserve, "前提: 入札余力は足りる");
            Assert.Equal(lot.Reserve.Raw - ProposalGenerator.PayableCash(s).Raw, ProposalGenerator.SpectrumShortfall(s));
            Assert.True(ProposalGenerator.SpectrumShortfall(s) > 1_000_000_000L, "払える現金は現金から、これから払う物と安全の線も引く");
        }
    }
}

using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>AUC-7b (3): 同じ帯域・世代の有効な免許を持つ社は、そのロットの受理・INV-LOT の資格者の数・決済の有効入札のどれにも入らない。フィクスチャの自社は帯域 5・世代 0 を持つ</summary>
    public sealed class Auc7bSameBandGenTests
    {
        private static readonly AuctionParams P = AuctionParams.Default;
        private const int Player = M3AuctionFixture.PlayerSlot;
        private const int Band = M3AuctionFixture.IncumbentBand;

        [Fact]
        public void CheckBidTerms_RejectsPlayer_OnSameBandAndGen_ButNotOnAnotherBand()
        {
            WorldState s = M3AuctionFixture.Create();
            s.BidCap[Player] = new Money(long.MaxValue / 4);
            Lot same = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, band: Band, gen: 0);
            Lot other = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, band: 0, gen: 0);

            Assert.Equal(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in same, new Money(2_000)));
            Assert.NotEqual(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in other, new Money(2_000)));
        }

        [Fact]
        public void EnforceInvLotOnSupply_DoesNotCountPlayerHoldingSameBandAndGen()
        {
            WorldState s = M3AuctionFixture.Create();
            for (int i = 0; i < 4; i++) M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, band: Band, gen: 0);

            AuctionAnnounce.EnforceInvLotOnSupply(s, Band, 0);

            int open = 0;
            foreach (Lot l in s.ActiveLots) if (l.Band == Band && l.PoolKind == PoolKind.Normal) open++;
            Assert.Equal(3, open);   // 資格者は世代 0 を持たない AI 4 社だけ → max(1, 4 − 1)
        }

        [Fact]
        public void Settle_SkipsPlayerHoldingSameBandAndGen_AndTheLotGoesToTheNextBidder()
        {
            WorldState s = M3AuctionFixture.Create();
            Money reserve = new Money(500_000_000L);
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve, Money.Zero, band: Band, gen: 0);
            s.Bids[Player] = reserve * 3;   // 最高額でも落札の枠を占めない
            s.Bids[1] = reserve;            // 世代 0 を持たない AI

            var ledger = new LedgerBuffer();
            AuctionSettlement.Settle(s, P, Band, ledger, new EventBuffer());

            int playerHeld = 0;
            bool aiWon = false;
            foreach (License l in s.Licenses)
            {
                if (l.Band != Band || l.Gen != 0 || l.Status != LicenseStatus.Active) continue;
                if (l.Holder == new EntityId(Player + 1)) playerHeld++;
                if (l.Holder == new EntityId(2)) aiWon = true;
            }
            Assert.Equal(1, playerHeld);
            Assert.True(aiWon, "自社を除いた有効入札の AI が落札すること");
            for (int i = 0; i < ledger.Count; i++)
            {
                ref readonly JournalEntry e = ref ledger.At(i);
                Assert.False(e.Company == new EntityId(Player + 1) && (e.Fs == FsCode.S6 || e.Fs == FsCode.S7), "自社は代金も没収も払わない");
            }
        }
    }
}

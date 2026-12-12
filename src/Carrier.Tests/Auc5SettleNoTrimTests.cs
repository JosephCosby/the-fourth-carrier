using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>AUC-5・AUC-9: 決済では N_open を有効入札の数で削らない。有効入札がロット以下なら全員が R で落札し、余りは繰り越す</summary>
    public sealed class Auc5SettleNoTrimTests
    {
        [Fact]
        public void Settle_TwoValidBidsOnThreeLots_BothWinAtReserve_AndOneLotCarries()
        {
            WorldState s = M3AuctionFixture.Create();
            Money reserve = new Money(500_000_000L);
            for (int i = 0; i < 3; i++) M3AuctionFixture.MakeLot(s, PoolKind.Normal, reserve, Money.Zero, band: 0, gen: 2);
            s.Bids[1] = reserve * 3;   // 世代 2 を持たない AI 2 社
            s.Bids[3] = reserve * 2;

            var events = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, 0, new LedgerBuffer(), events);

            var results = events.Items.OfType<AuctionEvent.AuctionResult>().ToList();
            Assert.Equal(2, results.Count);
            Assert.All(results, r => Assert.Equal(reserve, r.ClearingPrice));
            Assert.Single(s.CarriedLots);
        }
    }
}

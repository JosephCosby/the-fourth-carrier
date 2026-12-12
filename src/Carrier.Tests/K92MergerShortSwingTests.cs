using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>k92: M&amp;A の決済が (A) の買いの脚 A8・A9 を記録し、W 以内の売りと突き合わされる（stock-market.md §7.2・S-29）。</summary>
    public sealed class K92MergerShortSwingTests
    {
        private static readonly TradingParams TP = TradingParams.Default;

        /// <summary>S-29: 高値で増資（A3）→ W 以内に自社株を持つ AI を買収（A9）の往復は没収される。</summary>
        [Fact]
        public void A3Sell_ThenMergerWithSelfShares_IsForfeited()
        {
            WorldState s = M4PoolFixture.Create();
            s.Cash[0] = new Money(long.MaxValue / 8);
            EntityId player = s.CompaniesArr[0].Id;
            const long nA = 1_000;
            MergerSnapshot snap = MergerSettlement.Capture(s, 0, 1, nA, in TP);
            TradingShortSwing.Record(s, s.Tick, TradeKind.A3, player, nA, snap.SelfPrice * 2);

            Assert.True(MergerSettlement.Settle(s, snap, new Carrier.Core.Ledger.LedgerBuffer()).Accepted);

            Money forfeit = TradingShortSwing.MatchIssuer(s, player, s.Tick, in TP, apply: false);
            Assert.Equal(snap.SelfPrice.Raw * nA, forfeit.Raw);
        }

        /// <summary>A8: 対象の AI 株を高く売ってから W 以内に M&amp;A で取り戻す往復も没収される。</summary>
        [Fact]
        public void A1Sell_ThenMergerOfSameIssuer_IsForfeited()
        {
            WorldState s = M4PoolFixture.Create();
            s.Cash[0] = new Money(long.MaxValue / 8);
            MergerSnapshot snap = MergerSettlement.Capture(s, 0, 1, 0, in TP);
            Money unit = TradingShortSwing.NetUnitPrice(MergerSettlement.Consideration(snap), snap.UntakenShares, isSell: false);
            TradingShortSwing.Record(s, s.Tick, TradeKind.A1, snap.Target, 100, unit + new Money(500));

            Assert.True(MergerSettlement.Settle(s, snap, new Carrier.Core.Ledger.LedgerBuffer()).Accepted);

            Assert.Equal(100 * 500, TradingShortSwing.MatchIssuer(s, snap.Target, s.Tick, in TP, apply: false).Raw);
        }

        /// <summary>セーフハーバーの短縮審査 2 でも、確定は申請から W（3）ティック後（§8.2 のリードタイム）。</summary>
        [Fact]
        public void SafeHarbourReview_DoesNotUndercutLeadTimeW()
            => Assert.True(Antitrust.ReviewTicks(MergerZone.SafeHarbor) >= TP.W);
    }
}

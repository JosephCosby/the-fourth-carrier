using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// DEFER(D-138): 通常版 1.0 ではロビイングを開始できない（docs/core/domains/politics-law/lobbying.md の冒頭）。
    /// 今の振る舞いを意図として固定する。較正の値を置いて有効にするときは、この試験を C-S9-i の見直しと一緒に書き直す。
    /// </summary>
    public class LobbyDeferredTests
    {
        [Fact]
        public void Default_IsNotCalibrated_AndACampaignIsRejected()
        {
            var p = PoliticsParams.Default();
            Assert.False(p.LobbyCalibrated);
            WorldState s = M2Fixture.Create(masterSeed: 4242);
            bool ok = LobbyEngine.TryStart(s, p, 1, 0, 0, new Money(1_000_000_000), 4, out _, out LobbyRejectReason r);
            Assert.False(ok);
            Assert.Equal(LobbyRejectReason.NotCalibrated, r);
        }

        [Fact]
        public void LRef_IsTheCurrentRevenueTimesFour_NotTheRevenueHistory()
        {
            WorldState s = M2Fixture.Create(masterSeed: 4242);
            var p = PoliticsParams.Default();
            Money expect = Round.Floor(RevenueBase.TickRevenue(s, 0) * 4, p.LRefRevenueNum, p.LRefRevenueDen);
            Assert.True(expect.Raw > 0, "売上が 0 の世界では比べられない");
            Assert.Equal(expect, LobbyEngine.LRef(s, p));

            // 売上の履歴（#85 の SR-C7）に別の値を入れても変わらない（課徴金と同じ当ティックの売上 × 4・regulation.md §4.2.3）
            for (int i = 0; i < Dim.RingLen; i++) s.Hist[Sr.C7_Revenue * Dim.RingLen + i] = 123_456_789;
            Assert.Equal(expect, LobbyEngine.LRef(s, p));
        }
    }
}

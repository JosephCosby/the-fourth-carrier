using Carrier.Core.Model;
using Carrier.Core.Market;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 加入者の 8 ティックの伸び（#131 subs_hist9）が ĝ と ĝ^val に届く（stock-market.md §3.2・PL 裁定 answer-pbr2 の U2・answer-rest の k1）。
    /// 検査の G1 は π の項だけを見るので、加入者成長の経路はここで押さえる
    /// </summary>
    public sealed class SubscriberGrowthToGValTests
    {
        private static WorldState WithHistory(long then, long now)
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.Tick = new TickIndex(12);
            const int c = 1;
            s.SubsHist9[c * Dim.SubsHistLen + (12 % Dim.SubsHistLen)] = now;
            s.SubsHist9[c * Dim.SubsHistLen + (4 % Dim.SubsHistLen)] = then;
            return s;
        }

        [Fact]
        public void Growth_ReachesGRaw_AndGValCapsAtThreePercent()
        {
            WorldState flat = WithHistory(1_000_000, 1_000_000);
            WorldState slow = WithHistory(1_000_000, 1_040_000);   // 2 年で 4% ＝ 年率 200bps
            WorldState fast = WithHistory(1_000_000, 1_500_000);   // 2 年で 50% ＝ 年率 2,500bps
            Assert.Equal(0, PriceFormation.SubscriberGrowthBps(flat, 1));
            Assert.Equal(200, PriceFormation.SubscriberGrowthBps(slow, 1));
            Assert.Equal(2_500, PriceFormation.SubscriberGrowthBps(fast, 1));

            const long pi = 200;
            long gFlat = PriceFormation.GRawBps(PriceFormation.SubscriberGrowthBps(flat, 1), pi);
            long gSlow = PriceFormation.GRawBps(PriceFormation.SubscriberGrowthBps(slow, 1), pi);
            long gFast = PriceFormation.GRawBps(PriceFormation.SubscriberGrowthBps(fast, 1), pi);
            Assert.True(gFlat < gSlow && gSlow < gFast, $"ĝ {gFlat} {gSlow} {gFast}");
            Assert.Equal(PriceFormation.GValMaxBps, PriceFormation.GValBps(gFast));   // 伸びが大きいと ĝ^val は +3% で頭打ち
            Assert.True(PriceFormation.GValBps(gSlow) > PriceFormation.GValBps(gFlat));
        }

        [Fact]
        public void Growth_IsZero_BeforeEightTicksOfHistory()
        {
            WorldState s = WithHistory(1_000_000, 1_500_000);
            s.Tick = new TickIndex(7);
            Assert.Equal(0, PriceFormation.SubscriberGrowthBps(s, 1));
        }
    }
}

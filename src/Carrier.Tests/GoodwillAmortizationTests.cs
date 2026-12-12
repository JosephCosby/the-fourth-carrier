using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>balance-sheet.md §8.7: のれんは T_gw = 40 ティックの定額償却で、40 ティック経過で簿価が厳密に 0。以後は償却しない。</summary>
    public class GoodwillAmortizationTests
    {
        [Theory]
        [InlineData(4_000_000_000L)]   // 40 で割り切れる
        [InlineData(4_000_000_039L)]   // 残余 39 を 40 回目へ
        [InlineData(79L)]              // ⌊G/40⌋ = 1 で残余 39 が ⌊G/40⌋ より大きい
        [InlineData(39L)]              // ⌊G/40⌋ = 0（1 回で全額）
        public void CarryingReachesExactlyZero_ByTick40_AndStopsThere(long g)
        {
            Money cost = new Money(g), accum = Money.Zero;
            int ticks = 0;
            for (int t = 1; t <= 45; t++)
            {
                Money a = Tick.GoodwillAmortization(cost, accum);
                Assert.True(a.Raw >= 0);
                if (a.Raw > 0) ticks = t;
                accum += a;
                Assert.True(accum <= cost, $"tick {t}: 累計 {accum.Raw} > のれん {g}");
            }
            Assert.Equal(cost, accum);
            Assert.True(ticks <= GameConstants.TGw, $"最後の償却が {ticks} ティック目");
            if (g >= GameConstants.TGw) Assert.Equal(GameConstants.TGw, ticks);
        }
    }
}

using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 保つ目標（t ≤ b）: ROE の上限（8%）と慣らしの年の売上。目標ちょうどで 100、その柱の標準改善幅 1 年分足りないと 0
    public class FiscalPlanQualityCapTests
    {
        private const long Cap = FiscalPlanParams.RoeTargetCapRaw;
        private const long Step = FiscalPlanParams.RoeStdRaw;
        private const int Roe = FiscalPlanParams.PillarRoe;
        private const int Revenue = FiscalPlanParams.PillarRevenue;

        [Fact]
        public void RoeKeepTarget_AchievementIs100AtTheCap_AndZeroOneStepShort()
        {
            long b = Cap + 4 * Step;
            Assert.Equal(Fx.FromInt(100), AnnualReview.Achievement(Roe, Cap, b, Cap));
            Assert.Equal(Fx.FromInt(120), AnnualReview.Achievement(Roe, b, b, Cap));
            Assert.InRange(AnnualReview.Achievement(Roe, Cap - Step / 5, b, Cap).Raw, Fx.FromInt(80).Raw, Fx.FromInt(80).Raw + 10_000);
            Assert.Equal(Fx.Zero, AnnualReview.Achievement(Roe, Cap - Step, b, Cap));
        }

        [Fact]
        public void RevenueKeepTarget_80AtOneFifthOfTheStepShort()
        {
            const long b = 1_000_000;
            long step = b * FiscalPlanParams.RevenueStdOfBPercent / 100;
            Assert.Equal(Fx.FromInt(100), AnnualReview.Achievement(Revenue, b, b, b));
            Assert.Equal(Fx.FromInt(80), AnnualReview.Achievement(Revenue, b - step / 5, b, b));
            Assert.Equal(Fx.Zero, AnnualReview.Achievement(Revenue, b - step, b, b));
        }
    }
}

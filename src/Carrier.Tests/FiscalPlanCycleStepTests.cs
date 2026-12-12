using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 長い世界の目標の幅は周期の初めの幅を上限にする（fiscal-plan.md の標準改善幅）。
    // 周期の途中でシェアが落ちても翌年の目標の伸びが上がらない（負けるほど目標が厳しくなるのを止める）。
    public class FiscalPlanCycleStepTests
    {
        private static void HalvePlayerSubs(WorldState w)
        {
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++) w.SubN[WorldState.IdxCMS(0, m, g)] /= 2;
        }

        [Fact]
        public void LongWorld_ShareFallsInsideTheCycle_StepDoesNotExceedTheCycleStart()
        {
            WorldState w = FiscalFx.New();
            Assert.False(w.ShowcaseTermEnabled);
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(1, f.PlanCycleYear);
            long[] step0 = new long[2];
            for (int i = 0; i < 2; i++) step0[i] = AnnualReview.StandardStep(w, i + 1, f.PlanB[i]);

            for (int k = 2; k <= 3; k++)
            {
                HalvePlayerSubs(w);
                // 前提: シェアが落ちて今の幅は周期の初めより広い（売上の柱）
                Assert.True(AnnualReview.StandardStep(w, 1, f.PlanB[0]) > step0[0]);
                for (int q = 0; q < 4; q++) FiscalFx.Q(w, 101, 101);
                Assert.Equal(k, f.PlanCycleYear);
                // 1 年目の t は幅の半分（切り捨て）なので、逆算した幅は最大 1 だけ大きい
                for (int i = 0; i < 2; i++) Assert.True(f.PlanT[i] - f.PlanB[i] <= k * (step0[i] + 1), $"pillar {i + 1} year {k}");
            }
        }
    }
}

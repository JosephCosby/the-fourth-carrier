using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 通常版の年度計画: 未達の翌年度は b を実績で取り直す・ROE だけの未達はぎりぎり（goal-system.md §1.2・k12）
    public class FiscalPlanRebaseTests
    {
        // 創業から始めた通常版で上場済み（柱 3 本）にし、慣らしの年を済ませて 1 年目の入口に置く
        private static WorldState LongWorldAtCycleStart(bool founded = true)
        {
            WorldState w = FiscalFx.New();
            if (founded) w.FoundedTick = 0;
            w.CompaniesArr[0].Listed = true;
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(1, w.FiscalPlan.PlanCycleYear);
            Assert.Equal(3, w.FiscalPlan.PillarCount);
            return w;
        }

        // ROE の柱の達成度を 0（基準を実績より 10pt 上に置く）か 100（保つ目標で実績ちょうど）にする
        private static void SetRoe(WorldState w, bool miss)
        {
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            AnnualReview.Measure(w, 4, x, valid);
            Assert.True(valid[2]);
            FiscalPlanState f = w.FiscalPlan;
            f.PlanB[2] = miss ? x[2] + 10 * Fx.OneRaw : x[2];
            f.PlanT[2] = miss ? f.PlanB[2] + Fx.OneRaw : x[2];
        }

        // lastCash は最終四半期だけの現金（安全条件の違反を単発で作る）
        private static void Year(WorldState w, int achG, int achQ, bool roeMiss, long lastCash = FiscalFx.RichCash)
        {
            FiscalFx.Prep(w);
            SetRoe(w, roeMiss);
            for (int q = 0; q < 4; q++) FiscalFx.Q(w, achG, achQ, cash: q == 3 ? lastCash : FiscalFx.RichCash);
        }

        [Fact]
        public void RoeOnlyMiss_WithRevenueAndEbitdaAt80OrMore_IsMarginal_NoStreak_NoRebase()
        {
            WorldState w = LongWorldAtCycleStart();
            FiscalPlanState f = w.FiscalPlan;
            long[] fixedBefore = (long[])f.PlanFixedBase.Clone();
            Year(w, 90, 90, roeMiss: true);
            Assert.Equal(AnnualReview.VerdictMarginal, f.LastVerdict);
            Assert.Equal(0, f.MissStreak);
            Assert.Equal(2, f.PlanCycleYear);
            Assert.Equal(fixedBefore, f.PlanFixedBase);
        }

        [Fact]
        public void RoeOnlyMiss_WithRevenueBelow80_StaysAMiss()
        {
            WorldState w = LongWorldAtCycleStart();
            Year(w, 70, 90, roeMiss: true);
            Assert.Equal(AnnualReview.VerdictMiss, w.FiscalPlan.LastVerdict);
        }

        [Fact]
        public void PillarMiss_RebasesNextYearOnTheActuals_AndRestartsTheCycle_KeepingTheStreak()
        {
            WorldState w = LongWorldAtCycleStart();
            FiscalPlanState f = w.FiscalPlan;
            Year(w, 50, 50, roeMiss: false);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            Assert.Equal(1, f.MissStreak);
            Assert.Equal(1, f.PlanCycleYear);
            long actualRevenue = FiscalFx.RevenueQuarterAt(50) * 4;
            long actualEbitda = FiscalFx.EbitdaQuarterAt(50) * 4;
            Assert.Equal(actualRevenue, f.PlanFixedBase[0]);
            Assert.Equal(actualRevenue, f.PlanB[0]);
            Assert.Equal(actualEbitda, f.PlanFixedBase[1]);
            Assert.Equal(f.PlanB[0] + AnnualReview.StandardStep(w, 1, f.PlanB[0]) / 2, f.PlanT[0]);
        }

        [Fact]
        public void SafetyOnlyMiss_AllPillarsAt100_DoesNotRebase()
        {
            WorldState w = LongWorldAtCycleStart();
            FiscalPlanState f = w.FiscalPlan;
            long[] fixedBefore = (long[])f.PlanFixedBase.Clone();
            Year(w, 105, 105, roeMiss: false, lastCash: FiscalFx.Cost / 2);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            Assert.Equal(2, f.PlanCycleYear);
            Assert.Equal(fixedBefore, f.PlanFixedBase);
        }

        [Fact]
        public void NotALongWorld_PillarMiss_KeepsTheThreeYearBase()
        {
            WorldState w = LongWorldAtCycleStart(founded: false);
            FiscalPlanState f = w.FiscalPlan;
            long[] fixedBefore = (long[])f.PlanFixedBase.Clone();
            Year(w, 50, 50, roeMiss: false);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            Assert.Equal(2, f.PlanCycleYear);
            Assert.Equal(fixedBefore, f.PlanFixedBase);
        }
    }
}

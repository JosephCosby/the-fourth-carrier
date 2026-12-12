using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 短縮モードの終わり（docs/governance/goal-system.md「短縮モードの終わり」）。
    public class ShortTermTests
    {
        private static WorldState At(int closedPeriods, int judged, int missed, bool dismissed = false)
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            f.LastClosedPlanYearIndex = (closedPeriods - 1) / 4;
            f.LastClosedPlanQuarter = (closedPeriods - 1) % 4;
            f.JudgedYears = judged;
            f.MissedYears = missed;
            f.Dismissed = dismissed;
            return w;
        }

        [Fact]
        public void Judge_Won_WhenTheTermIsOverAndNoJudgedYearWasMissed()
            => Assert.Equal(TermOutcome.Won, ShortTerm.Judge(At(16, 3, 0), 16));

        [Fact]
        public void Judge_Unfinished_WhenAYearWasMissed()
            => Assert.Equal(TermOutcome.Unfinished, ShortTerm.Judge(At(16, 3, 1), 16));

        [Fact]
        public void Judge_Dismissed_WinsOverEverythingElse()
        {
            Assert.Equal(TermOutcome.Dismissed, ShortTerm.Judge(At(16, 3, 0, dismissed: true), 16));
            Assert.Equal(TermOutcome.Dismissed, ShortTerm.Judge(At(6, 1, 0, dismissed: true), 16));
        }

        [Fact]
        public void Judge_InProgress_BeforeTheTerm_AndWhenNoYearHasBeenJudged()
        {
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(At(15, 3, 0), 16));
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(FiscalFx.New(), 16));
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(At(16, 0, 0), 16));
        }

        [Fact]
        public void Judge_InProgress_WhileADismissalMotionAwaitsTheVote()
        {
            WorldState w = At(16, 3, 1);
            w.FiscalPlan.MotionPending = true;
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(w, 16));
            WorldState v = At(16, 3, 0);
            v.FiscalPlan.MotionPending = true;
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(v, 16));
        }

        [Fact]
        public void Judge_Unfinished_NeverHasZeroMissedYears()
        {
            for (int judged = 0; judged <= 4; judged++)
                for (int missed = 0; missed <= judged; missed++)
                    if (ShortTerm.Judge(At(16, judged, missed), 16) == TermOutcome.Unfinished) Assert.True(missed >= 1);
        }

        [Fact]
        public void Judge_DoesNotChangeTheWorld()
        {
            WorldState w = At(16, 3, 0);
            byte[] before = Serializer.ToCanonicalBytes(w);
            ShortTerm.Judge(w, 16);
            Assert.Equal(before, Serializer.ToCanonicalBytes(w));
        }

        [Fact]
        public void YearJudgements_AreCounted_TrainingYearJudgedButNotAMissNorInStreak_MarginalIsNotAMiss_AMissIsNotUndoneByLaterAchievement()
        {
            // 1 年目（慣らしの年）は判定して JudgedYears に数えるが、未達は MissedYears にも連続未達にも数えない（判断 20261205-6efa2912 の A・20261118-77c7ec16 の A）
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(1, f.JudgedYears);
            Assert.Equal(0, f.MissedYears);
            Assert.Equal(0, f.MissStreak);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            FiscalFx.Year(w, 90, 101);
            Assert.Equal(2, f.JudgedYears);
            Assert.Equal(0, f.MissedYears);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(3, f.JudgedYears);
            Assert.Equal(1, f.MissedYears);
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(4, f.JudgedYears);
            Assert.Equal(1, f.MissedYears);
            Assert.Equal(0, f.MissStreak);
            Assert.Equal(TermOutcome.Unfinished, ShortTerm.Judge(w, 16));
        }

        [Fact]
        public void Judge_TrainingYearMissThenThreeAchievedYears_IsWonAtPeriod16()
        {
            // 7年度は決裁と関係なく未達になり誰も勝てなかった。慣らしの年の未達は勝ち負けに数えない（判断 20261205-6efa2912 の A）
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 50, 50);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            for (int i = 0; i < 3; i++) FiscalFx.Year(w, 101, 101);
            Assert.Equal(4, w.FiscalPlan.JudgedYears);
            Assert.Equal(0, w.FiscalPlan.MissedYears);
            Assert.Equal(3, ShortTerm.ScoredYears(w.FiscalPlan.JudgedYears));
            Assert.Equal(TermOutcome.Won, ShortTerm.Judge(w, 16));
        }

        [Fact]
        public void Judge_AfterThreeAchievedYears_IsWonAtPeriod16()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            for (int i = 0; i < 3; i++) FiscalFx.Year(w, 101, 101);
            Assert.Equal(TermOutcome.InProgress, ShortTerm.Judge(w, 20));
            Assert.Equal(TermOutcome.Won, ShortTerm.Judge(w, 16));
        }

        [Fact]
        public void Showcase_AfterSixteen_ReviewsFinalYearResultsAtTwentyEightAndForty()
        {
            WorldState w = FiscalFx.New();
            ShortTerm.PrepareShowcase(w);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            Assert.True(ShortTerm.AuctionsClosed(w));
            for (int year = 0; year < 4; year++) FiscalFx.Year(w, 120, 120);
            Assert.Equal(TermOutcome.Won, ShortTerm.Judge(w, ShortTerm.ShowcaseCheckpointPeriods));
            Assert.Equal(4, w.FiscalPlan.JudgedYears);

            var first = FiscalPlanView.Read(w);
            Assert.True(first.IsMidterm);
            Assert.Equal(12, first.QuartersToJudgment);
            Assert.Equal(4 * FiscalFx.RevenueQuarterAt(120), first.Pillars[0].B);

            for (int cycle = 0; cycle < 2; cycle++)
            {
                long accumulatedRevenue = 0, accumulatedEbitda = 0;
                var opening = FiscalPlanView.Read(w);
                for (int quarter = 1; quarter <= 12; quarter++)
                {
                    int performance = 100 + quarter;
                    FiscalFx.Quarter(w, performance, performance);
                    // 中計は最終年度（9〜12 四半期目）の値で測る（判断 20261123-027be342）
                    if (quarter > 8)
                    {
                        accumulatedRevenue += FiscalFx.RevenueQuarterAt(performance);
                        accumulatedEbitda += FiscalFx.EbitdaQuarterAt(performance);
                    }
                    var current = FiscalPlanView.Read(w);
                    Assert.Equal(4, current.JudgedYears);
                    if (quarter < 12)
                    {
                        Assert.Equal(opening.Pillars[0].T, current.Pillars[0].T);
                        Assert.Equal(opening.Pillars[1].T, current.Pillars[1].T);
                        Assert.Equal(12 - quarter, current.QuartersToJudgment);
                        if (quarter % 4 == 0) Assert.Equal(-1, current.LastVerdict);
                        continue;
                    }

                    Assert.True(current.LastVerdict >= 0);
                    Assert.NotNull(current.LastMidtermPillars);
                    Assert.Equal(accumulatedRevenue, current.LastMidtermPillars![0].X);
                    Assert.Equal(accumulatedEbitda, current.LastMidtermPillars[1].X);
                    Assert.Equal(opening.Pillars[0].T, current.LastMidtermPillars[0].T);
                    Assert.Equal(opening.Pillars[1].T, current.LastMidtermPillars[1].T);
                }
            }
        }
    }
}

using System;
using System.Collections;
using System.Reflection;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 年度計画・信任・解職議案（docs/core/fiscal-plan.md）の試験の道具。Tick を回さず、履歴 Sr と加入者・現金を直接書いて 1 四半期を作る。
    internal static class FiscalFx
    {
        public const long Cost = 100_000_000L;
        public const long RichCash = 10_000_000_000L;
        // 柱①売上と柱② EBITDA の基準（年の額）と 1 年の幅。四半期の値が割り切れる数にしてある
        public const long RevB = 4_000_000_000L;
        public const long RevStep = 600_000_000L;
        public const long EbB = 2_000_000_000L;
        public const long EbStep = 200_000_000L;

        // 競合の加入者を会社 1 に寄せた作り物の世界で起案の試算（Tick の写し）を回すと、会社 1 の ROIC が約 2,000% になり INV-M-PBR が鳴る。
        // 起案を見ない試験は部署の人数と起案点を 0 にして起案を止める（scratch/dec097/pbr の調べ）
        public static void StopDrafting(WorldState w)
        {
            for (int i = 0; i < w.Governance.Departments.Count; i++) { DepartmentState d = w.Governance.Departments[i]; d.EmployeeCount = 0; d.ProposalWorkPoints = 0; w.Governance.Departments[i] = d; }
        }

        public static WorldState New(int seed = 1)
        {
            WorldState w = GovernanceScenario.Start(seed);
            Assert.True(w.FiscalPlan.PlanInitialized);
            return w;
        }

        public static Fx T(int v) => Fx.FromInt(v);

        public static void SetTrust(WorldState w, params int[] v)
        {
            for (int d = 0; d < 4; d++) w.FiscalPlan.DirectorTrust[d] = T(v[d]);
        }

        // 年度の頭: 柱を「売上 b=RevB・t=b+RevStep／EBITDA b=EbB・t=b+EbStep」に固定する（慣らしの年は売上 1 本なので②は使われない）。
        public static void Prep(WorldState w)
        {
            FiscalPlanState f = w.FiscalPlan;
            f.PlanB[0] = RevB; f.PlanT[0] = RevB + RevStep;
            f.PlanB[1] = EbB; f.PlanT[1] = EbB + EbStep;
        }

        // 達成度 ach% の四半期の値（年の額 ÷ 4）
        public static long RevenueQuarterAt(int ach) => (RevB + RevStep / 100 * ach) / 4;
        public static long EbitdaQuarterAt(int ach) => (EbB + EbStep / 100 * ach) / 4;

        // 売上（Sr C7）・営業利益（Sr C8）・償却（PlAcc の P06）を書いて 1 四半期進める。EBITDA＝営業利益＋償却が達成度 achEb% になるよう償却を決める
        public static void Quarter(WorldState w, int achRev, int achEb, long inc = Cost, long cost = Cost, long cash = RichCash)
        {
            Sr.Write(w, Sr.C7_Revenue, RevenueQuarterAt(achRev));
            Sr.Write(w, Sr.C8_OperatingIncome, inc);
            Sr.Write(w, Sr.C6_OperatingExpense, cost);
            w.PlAcc[ChartOfAccounts.PlIndex(Account.P06_DepreciationEquipment)] = new Money(EbitdaQuarterAt(achEb) - inc);
            w.PlAcc[ChartOfAccounts.PlIndex(Account.P07_AmortizationLicense)] = Money.Zero;
            w.Cash[0] = new Money(cash);
            w.Tick = new TickIndex(w.Tick.Value + 1);
            AnnualReview.Step(w);
        }

        // 達成度が（売上 achG・EBITDA achQ）%相当の 1 四半期。
        public static void Q(WorldState w, int achG, int achQ, long inc = Cost, long cost = Cost, long cash = RichCash)
            => Quarter(w, achG, achQ, inc, cost, cash);

        public static void Year(WorldState w, int achG, int achQ, long inc = Cost, long cost = Cost, long cash = RichCash)
        {
            Prep(w);
            for (int q = 0; q < 4; q++) Q(w, achG, achQ, inc, cost, cash);
        }

        // 信任が sens 倍で delta 動いた後の値（0〜100 に一度だけ収める）。
        public static Fx After(Fx before, int delta, int d)
        {
            Fx v = before + Fx.Mul(Fx.FromInt(delta), FiscalPlanParams.SensitivityOf(d), Rounding.Nearest);
            return v < Fx.Zero ? Fx.Zero : v > Fx.FromInt(100) ? Fx.FromInt(100) : v;
        }

        public static byte[] FiscalBytes(WorldState w)
        {
            foreach ((int id, string _, byte[] bytes) in Serializer.ToFieldSegments(w))
                if (id == 128) return bytes;
            throw new InvalidOperationException("field 128 not serialized");
        }

        public static void AssertSameFiscalPlan(FiscalPlanState a, FiscalPlanState b)
        {
            foreach (FieldInfo fi in typeof(FiscalPlanState).GetFields(BindingFlags.Public | BindingFlags.Instance))
            {
                object? x = fi.GetValue(a), y = fi.GetValue(b);
                if (x is Array ax)
                {
                    var ay = (Array)y!;
                    Assert.Equal(ax.Length, ay.Length);
                    for (int i = 0; i < ax.Length; i++) Assert.True(Equals(ax.GetValue(i), ay.GetValue(i)), fi.Name + "[" + i + "]");
                }
                else
                {
                    Assert.True(Equals(x, y), fi.Name);
                }
            }
        }
    }

    public class FiscalPlanTests
    {
        // (a) 達成度と判定の境界
        [Fact]
        public void Achievement_Boundaries_80_100_120_AndClip()
        {
            Assert.Equal(AnnualReview.PercentRaw(80), AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 80, 0, 100).Raw);
            Assert.True(AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 79, 0, 100).Raw < AnnualReview.PercentRaw(80));
            Assert.Equal(AnnualReview.PercentRaw(100), AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 100, 0, 100).Raw);
            Assert.True(AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 99, 0, 100).Raw < AnnualReview.PercentRaw(100));
            Assert.Equal(AnnualReview.PercentRaw(120), AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 500, 0, 100).Raw);
            Assert.Equal(0, AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, -50, 0, 100).Raw);
            Assert.Equal(AnnualReview.PercentRaw(50), AnnualReview.Achievement(FiscalPlanParams.PillarEbitda, 150, 100, 200).Raw);
        }

        [Theory]
        [InlineData(101, 101, 0)]
        [InlineData(99, 101, 1)]
        [InlineData(101, 90, 1)]
        [InlineData(81, 81, 1)]
        [InlineData(79, 101, 2)]
        [InlineData(101, 79, 2)]
        [InlineData(79, 79, 2)]
        public void YearVerdict_FollowsThePillars_IncludingOnlyOnePillarBelow80(int achG, int achQ, int verdict)
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(1, w.FiscalPlan.PlanYearIndex);
            FiscalFx.Year(w, achG, achQ);
            Assert.Equal(verdict, w.FiscalPlan.LastVerdict);
        }

        [Fact]
        public void SafetyConditionBreach_MakesTheYearAMiss_AndCountsInTheStreak_ButNotInTheYearTrust()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 50, 50, 50, 50);
            FiscalFx.Prep(w);
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 101, 101);
            // 最終四半期だけ現金が営業費用の 0.75 期分を割る（柱は両方達成）。
            FiscalFx.Q(w, 101, 101, cash: FiscalFx.Cost / 2);
            FiscalPlanState f = w.FiscalPlan;
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            Assert.Equal(1, f.MissStreak);
            // 安全条件だけで未達になった年（柱は全部達成）は、年度の信任の差分が 0。四半期の資金の減点 -3 だけが入る。
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.After(FiscalFx.T(50), -3, d), f.DirectorTrust[d]);
        }

        // (b) 慣らしの年
        [Fact]
        public void TrainingYear_MissDoesNotCountNorNotice_AndNoMotionFromAnyRoute()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 5, 5, 5, 5);
            FiscalFx.Prep(w);
            // 赤字・現金不足・柱の未達がすべて揃った慣らしの年。
            for (int q = 0; q < 4; q++) FiscalFx.Q(w, 50, 50, inc: -FiscalFx.Cost, cash: FiscalFx.Cost / 10);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            Assert.Equal(0, f.MissStreak);
            Assert.Equal(0, f.NoticeLevel);
            Assert.False(f.MotionPending);
            Assert.Equal(0, f.MotionIssuedCount);
            Assert.Equal(1, f.PlanYearIndex);
        }

        [Fact]
        public void TrainingYear_StillAppliesConcernAndTrustUpdates()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 60, 60, 60, 60);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 50, 50);
            FiscalFx.Q(w, 50, 50);
            Assert.Equal(1, f.DismissalStage);
            FiscalFx.Q(w, 50, 50, inc: -FiscalFx.Cost);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.After(FiscalFx.T(60), -3, d), f.DirectorTrust[d]);
        }

        [Fact]
        public void TrainingYear_MissDoesNotLowerTrustAtYearEnd()
        {
            // 慣らしの年の未達では年度の信任の差分（−10）を入れない（判断 20261205-9e72ba8d の 2）。懸念の知らせは出る
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 60, 60, 60, 60);
            FiscalFx.Prep(w);
            for (int q = 0; q < 4; q++) FiscalFx.Q(w, 50, 50);
            Assert.Equal(AnnualReview.VerdictMiss, f.LastVerdict);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(60), f.DirectorTrust[d]);
        }

        [Fact]
        public void FirstYearOfTheCycle_TargetIsHalfTheStandardStep_LaterYearsAreTwoAndThreeSteps()
        {
            // 周期の 1 年目は標準幅の半分（売上 +10%・EBITDA +7.5%）、2・3 年目は 2・3 倍（判断 20261205-9e72ba8d の 3）
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(1, f.PlanCycleYear);
            for (int i = 0; i < f.PillarCount; i++)
            {
                long step = AnnualReview.StandardStep(w, i + 1, f.PlanB[i]);
                Assert.Equal(f.PlanB[i] + step / 2, f.PlanT[i]);
            }
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(2, f.PlanCycleYear);
            Assert.Equal(f.PlanB[0] + 2 * AnnualReview.StandardStep(w, 1, f.PlanB[0]), f.PlanT[0]);
        }

        // (c) 連続未達 → 予告 → 最終通知 → 議案 → 採決
        [Fact]
        public void Chain_Miss1_Notice_FinalNotice_Miss2_Motion_Passes()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);

            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Prep(w);
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 50, 50);
            Assert.Equal(1, f.DismissalStage);
            FiscalFx.SetTrust(w, 100, 100, 100, 33);
            FiscalFx.Q(w, 50, 50);
            Assert.Equal(1, f.MissStreak);
            Assert.Equal(2, f.DismissalStage);
            Assert.Equal(1, f.NoticeYearIndex);
            Assert.False(f.MotionPending);

            FiscalFx.Prep(w);
            FiscalFx.Q(w, 50, 50);
            FiscalFx.Q(w, 50, 50);
            Assert.Equal(2, f.DismissalStage);
            FiscalFx.Q(w, 50, 50);
            Assert.Equal(3, f.DismissalStage);
            FiscalFx.SetTrust(w, 30, 35, 38, 20);
            FiscalFx.Q(w, 50, 50);
            Assert.Equal(2, f.MissStreak);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonDistrust, f.MotionReason);
            Assert.Equal(4, f.DismissalStage);
            Assert.Equal(1, f.MotionIssuedCount);

            DismissalResult r = GovernanceFlow.ResolveDismissal(w);
            Assert.Equal(DecisionOutcome.Ok, r.Outcome);
            Assert.True(r.Passed);
            Assert.Equal(4, r.Yes);
            Assert.True(f.Dismissed);
        }

        [Fact]
        public void Notice_NeedsSomeoneAt30OrLess_AndMotionNeedsAPriorNotice()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(1, f.MissStreak);
            Assert.Equal(0, f.NoticeLevel);
            Assert.Equal(0, f.DismissalStage);

            // 連続未達 2・信任 30 以下が 3 人でも、予告が先に出ていなければこの判定では予告だけ（議案は次）。
            FiscalFx.SetTrust(w, 30, 35, 38, 100);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.MissStreak);
            Assert.False(f.MotionPending);
            Assert.Equal(2, f.NoticeLevel);
            FiscalFx.Year(w, 50, 50);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonDistrust, f.MotionReason);
        }

        [Fact]
        public void Motion_NeedsThreeAt30OrLess_TwoIsNotEnough()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.NoticeLevel);
            FiscalFx.SetTrust(w, 100, 100, 30, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.MissStreak);
            Assert.False(f.MotionPending);
        }

        [Fact]
        public void MissStreak_NeverExceedsTwo()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            for (int y = 0; y < 4; y++)
            {
                FiscalFx.SetTrust(w, 100, 100, 100, 100);
                FiscalFx.Year(w, 50, 50);
            }

            Assert.Equal(2, w.FiscalPlan.MissStreak);
        }

        [Theory]
        [InlineData(45, 45, 46, 50, false, 2)]
        [InlineData(45, 45, 45, 50, true, 3)]
        [InlineData(0, 0, 0, 0, true, 4)]
        [InlineData(46, 46, 46, 46, false, 0)]
        public void Vote_YesIsTrustAtMost45_PassesWithThreeOrMore(int a, int b, int c, int d, bool passes, int yes)
        {
            WorldState w = FiscalFx.New();
            FiscalFx.SetTrust(w, a, b, c, d);
            AnnualReview.IssueMotion(w.FiscalPlan, AnnualReview.ReasonLoss);
            DismissalResult r = GovernanceFlow.ResolveDismissal(w);
            Assert.Equal(DecisionOutcome.Ok, r.Outcome);
            Assert.Equal(passes, r.Passed);
            Assert.Equal(yes, r.Yes);
            Assert.Equal(4 - yes, r.No);
            Assert.Equal(passes, w.FiscalPlan.Dismissed);
        }

        // (o) 閾値をまたぐ
        [Fact]
        public void Thresholds_30And45_AreInclusive_ByOneRawStep()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            f.DirectorTrust[0] = FiscalFx.T(30);
            f.DirectorTrust[1] = new Fx(FiscalFx.T(30).Raw + 1);
            Assert.Equal(1, AnnualReview.CountAtMost(f, FiscalPlanParams.TrustDistrust));
            f.DirectorTrust[0] = FiscalFx.T(45);
            f.DirectorTrust[1] = new Fx(FiscalFx.T(45).Raw + 1);
            f.DirectorTrust[2] = new Fx(FiscalFx.T(45).Raw - 1);
            f.DirectorTrust[3] = FiscalFx.T(90);
            Assert.Equal(2, AnnualReview.CountAtMost(f, FiscalPlanParams.TrustAgainst));
        }

        // (d)(p) 経路 B・C
        // 経路 B は年度末に、慣らしの年を除く完了年度の営業損益で判定する（3 年度連続の赤字、または直近 min(5, n) 年度の通算が負）。
        [Fact]
        public void RouteB_ThreeLossYears_FiresAtTheYearEnd_NoWarningNorTrustNeeded()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(f.MotionPending);
            Assert.True(f.FundWarnActive);
            FiscalFx.Prep(w);
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 101, 101, inc: -1000);
            Assert.False(f.MotionPending);
            FiscalFx.Q(w, 101, 101, inc: -1000);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
            Assert.Equal(4, f.DismissalStage);
        }

        [Fact]
        public void RouteB_NoWarningFromThePreviousQuarterIsNeeded_ThreeLossYearsWithAProfitableLastQuarter()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Prep(w);
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 101, 101, inc: -1000);
            FiscalFx.Q(w, 101, 101, inc: 100);
            // 年度営業損益は 3 年度とも負（-3900 / -4000 / -4000）。最終四半期が黒字でも成り立つ。
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
        }

        [Fact]
        public void RouteB_TwoLossYearsOnly_DoesNotFire_AndTheTrainingYearIsLeftOut()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(f.MotionPending);
            Assert.Equal(3, f.PlanYearIndex);
        }

        [Fact]
        public void RouteB_CumulativeLoss_FiresEvenWhenTheLatestYearIsInTheBlack()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: 100);
            // 直近 3 年度の和 = -4000 - 4000 + 400 < 0 （3 年連続の赤字ではない）。
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
        }

        [Fact]
        public void RouteB_AProfitableYearKeepsTheTotalPositive_NoMotion()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: 3000);
            Assert.False(f.MotionPending);
        }

        // 年度の四半期ごとの営業損益を指定して 1 年度を回す。
        private static void YearOf(WorldState w, params long[] incomes)
        {
            FiscalFx.Prep(w);
            foreach (long inc in incomes) FiscalFx.Q(w, 101, 101, inc: inc);
        }

        private static WorldState AfterTrainingYear()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            return w;
        }

        [Fact]
        public void RouteB_TwoLossYearsInARow_RaiseTheLossConcernAtTheYearEnd_AndTheThirdLossYearFiresTheMotion()
        {
            WorldState w = AfterTrainingYear();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(f.LossConcern);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.True(f.LossConcern);
            Assert.False(f.MotionPending);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
        }

        // 段階 1 の出どころが予告だけであること: 最後の四半期が黒字なら資金警告は立たず、見込みの懸念も年度末には無い。
        [Fact]
        public void RouteB_TheLossConcernAloneMakesStage1_WhenTheLastQuarterIsInTheBlack()
        {
            WorldState w = AfterTrainingYear();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: -1000);
            YearOf(w, -1000, -1000, -1000, 100);
            Assert.False(f.FundWarnActive);
            Assert.False(f.ConcernForecast);
            Assert.True(f.LossConcern);
            Assert.Equal(1, f.DismissalStage);
            WorldState v = AfterTrainingYear();
            FiscalFx.Year(v, 101, 101, inc: 3000);
            YearOf(v, -1000, -1000, -1000, 100);
            Assert.False(v.FiscalPlan.LossConcern);
            Assert.Equal(0, v.FiscalPlan.DismissalStage);
        }

        [Fact]
        public void RouteB_AProfitableYearBetweenLossYears_RaisesNoLossConcern_AndAProfitableNextYearClearsIt()
        {
            WorldState w = AfterTrainingYear();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: 3000);
            Assert.False(f.LossConcern);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(f.LossConcern);

            WorldState v = AfterTrainingYear();
            FiscalFx.Year(v, 101, 101, inc: -1000);
            FiscalFx.Year(v, 101, 101, inc: -1000);
            Assert.True(v.FiscalPlan.LossConcern);
            FiscalFx.Year(v, 101, 101, inc: 3000);
            Assert.False(v.FiscalPlan.MotionPending);
            Assert.False(v.FiscalPlan.LossConcern);
        }

        // (a) だけが成り立つ: 直近 2 年度が赤字だが、窓に残る年度の和は正（3 年前が大きな黒字）。
        [Fact]
        public void RouteB_ForecastClauseA_AloneHolds_TwoLossYearsAfterABigProfitYear()
        {
            WorldState w = AfterTrainingYear();
            FiscalFx.Year(w, 101, 101, inc: 3000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(w.FiscalPlan.LossConcern);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            // 年度損益 +12000 / -4000 / -4000: 和 = 4000 > 0（(b) は偽）、直近 2 年度は赤字（(a) は真）。
            Assert.True(w.FiscalPlan.LossConcern);
        }

        // (b) だけが成り立つ: 直近の年度が黒字で (a) は偽だが、窓に残る年度の和が 0 以下。
        [Fact]
        public void RouteB_ForecastClauseB_AloneHolds_AWindowSumAtMostZeroWithoutTwoLossYears()
        {
            WorldState w = AfterTrainingYear();
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: 100);
            // 年度損益 -4000 / +400: 和 = -3600 ≤ 0（(b) は真）、直近の年度が黒字（(a) は偽）。
            Assert.True(w.FiscalPlan.LossConcern);
            WorldState v = AfterTrainingYear();
            FiscalFx.Year(v, 101, 101, inc: 3000);
            FiscalFx.Year(v, 101, 101, inc: 100);
            Assert.False(v.FiscalPlan.LossConcern);
        }

        // 黒字の後の 1 年度の大赤字: 予告なしには議案が出ない。予告を立ててから 1 年後に出る。
        [Fact]
        public void RouteB_ASuddenBigLossAfterProfitableYears_GetsTheLossConcernFirst_AndTheMotionAYearLater()
        {
            WorldState w = AfterTrainingYear();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: 100);
            FiscalFx.Year(w, 101, 101, inc: 100);
            Assert.False(f.LossConcern);
            YearOf(w, 100, 100, 100, -10000);
            // 年度損益 +400 / +400 / -9700: 3 年度の通算は負だが、前の年度末に予告が無いので議案は出ない。
            Assert.False(f.MotionPending);
            Assert.True(f.LossConcern);
            FiscalFx.Year(w, 101, 101, inc: 100);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
        }

        // 乱数列（固定シード）で作った 6 年分の四半期損益 300 本。経路 B の議案が出たら、1 年度前の年度末に LossConcern が真だった。
        [Fact]
        public void RouteB_EveryMotionIsPrecededByTheLossConcernOfTheYearBefore_OverSeededRandomHistories()
        {
            ulong rng = 0x9E3779B97F4A7C15UL;
            long Next(long lo, long hi)
            {
                rng = rng * 6364136223846793005UL + 1442695040888963407UL;
                return lo + (long)((rng >> 33) % (ulong)(hi - lo + 1));
            }

            int motions = 0, preceded = 0;
            for (int run = 0; run < 300; run++)
            {
                WorldState w = AfterTrainingYear();
                FiscalPlanState f = w.FiscalPlan;
                bool prev = false;
                for (int y = 1; y <= 6 && !f.MotionPending; y++)
                {
                    long level = Next(-3000, 1500);
                    var qs = new long[4];
                    for (int q = 0; q < 4; q++) qs[q] = level / 2 + Next(-1000, 1000);
                    YearOf(w, qs);
                    if (f.MotionPending && f.MotionReason == AnnualReview.ReasonLoss)
                    {
                        motions++;
                        if (prev) preceded++;
                    }

                    prev = f.LossConcern;
                }
            }

            Assert.True(motions >= 30, "motions " + motions);
            Assert.Equal(motions, preceded);
        }

        [Fact]
        public void RouteC_CashBelowThreeQuarters_NeedsTheWarningFromBefore_AndAJumpDownAloneDoesNotFire()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 101, 101);
            Assert.False(f.FundWarnActive);
            FiscalFx.Q(w, 101, 101, cash: FiscalFx.Cost / 2);
            Assert.False(f.MotionPending);
            Assert.True(f.FundWarnActive);
            FiscalFx.Q(w, 101, 101, cash: FiscalFx.Cost / 2);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonCash, f.MotionReason);
        }

        [Fact]
        public void RouteC_AtExactlyThreeQuartersOfCost_IsNotABreach()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.Prep(w);
            long edge = FiscalFx.Cost * 3 / 4;
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 101, 101, cash: edge);
            Assert.False(f.MotionPending);
            Assert.True(f.FundWarnActive);
            FiscalFx.Q(w, 101, 101, cash: edge - 1);
            Assert.True(f.MotionPending);
        }

        [Fact]
        public void RoutesBandC_AreProtectedInTheTrainingYear_ButCanFireAtPeriod5()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101, inc: -1000, cash: FiscalFx.Cost / 10);
            Assert.False(f.MotionPending);
            Assert.True(f.FundWarnActive);
            Assert.Equal(1, f.PlanYearIndex);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 101, 101, inc: -1000, cash: FiscalFx.Cost / 10);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonCash, f.MotionReason);
        }

        [Fact]
        public void RejectedRoute_CoolsDownFourQuarters_ThenCanFireAgain()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.True(f.MotionPending);
            // 信任が高ければ否決（賛成は信任 45 以下の者だけ）。
            DismissalResult rej = GovernanceFlow.ResolveDismissal(w);
            Assert.False(rej.Passed);
            Assert.False(f.Dismissed);
            Assert.False(f.MotionPending);
            Assert.Equal(1, f.MotionRejectedCount);
            Assert.Equal(FiscalPlanParams.MotionCooldownQuarters, f.CooldownB);
            // 次の年度末（4 四半期後）は冷却中で再発議しない（赤字が続いていても）。
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.False(f.MotionPending);
            Assert.Equal(0, f.CooldownB);
            // その次の年度末には再発議できる。
            FiscalFx.Year(w, 101, 101, inc: -1000);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonLoss, f.MotionReason);
        }

        // (e) 二重に数えない
        [Fact]
        public void SameQuarter_AbcTrue_YieldsExactlyOneMotion_ReasonA_AndTheFinalTrustMatchesTheTable()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.NoticeLevel);
            FiscalFx.SetTrust(w, 30, 35, 38, 20);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 50, 50);
            FiscalFx.Q(w, 50, 50);
            FiscalFx.Q(w, 50, 50, inc: -1000);
            Assert.False(f.MotionPending);
            // 年度の最終四半期: 現金 0.75 期分未満（C）・連続未達 2 ＋ 3 人が 30 以下（A）が同時に成り立つ（B は年度の条件でこの年は成り立たない）。
            FiscalFx.Q(w, 50, 50, inc: -1000, cash: FiscalFx.Cost / 10);
            Assert.True(f.MotionPending);
            Assert.Equal(1, f.MotionIssuedCount);
            Assert.Equal(AnnualReview.ReasonDistrust, f.MotionReason);
            // 赤字の四半期 -3（2 回）・現金不足 -3・年度の未達 -10 が、それぞれ 1 回だけ入る。
            int[] t0 = { 30, 35, 38, 20 };
            for (int d = 0; d < 4; d++)
            {
                Fx expect = FiscalFx.After(FiscalFx.After(FiscalFx.T(t0[d]), -3, d), -16, d);
                Assert.Equal(expect, f.DirectorTrust[d]);
            }
        }

        // (f) 解除
        [Fact]
        public void AchievingTheNoticedYear_ClearsNoticeAndStreak()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.NoticeLevel);
            FiscalFx.Year(w, 101, 101);
            Assert.Equal(0, f.NoticeLevel);
            Assert.Equal(0, f.MissStreak);
            Assert.Equal(-1, f.NoticeYearIndex);
            Assert.Equal(0, f.DismissalStage);
        }

        [Fact]
        public void MarginalYear_KeepsTheStreak_ButLiftsTheNotice()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.NoticeLevel);
            FiscalFx.Year(w, 90, 90);
            Assert.Equal(AnnualReview.VerdictMarginal, f.LastVerdict);
            Assert.Equal(1, f.MissStreak);
            Assert.Equal(0, f.NoticeLevel);   // 予告は次の年度末の判定まで（goal-system.md §1.3）
        }

        // 未達・ぎりぎり・未達では議案は出ず、予告が出直す（議案は予告中の年度が再び未達のときだけ）
        [Fact]
        public void MissMarginalMiss_RaisesANewNotice_NotAMotion()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 20, 20, 20, 20);
            FiscalFx.Year(w, 50, 50);
            FiscalFx.SetTrust(w, 20, 20, 20, 20);
            FiscalFx.Year(w, 90, 90);
            FiscalFx.SetTrust(w, 20, 20, 20, 20);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(2, f.MissStreak);
            Assert.False(f.MotionPending);
            Assert.Equal(2, f.NoticeLevel);
        }

        // 予告も議案も、その年度が未達のときだけ（ぎりぎりの年は出さない・goal-system.md §1.3 の人の答え）
        [Fact]
        public void MarginalYear_RaisesNeitherNoticeNorMotion()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            FiscalFx.Year(w, 50, 50);
            Assert.Equal(1, f.MissStreak);
            Assert.Equal(0, f.NoticeLevel);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 90, 90);
            Assert.Equal(AnnualReview.VerdictMarginal, f.LastVerdict);
            Assert.Equal(0, f.NoticeLevel);

            WorldState v = FiscalFx.New();
            FiscalPlanState g = v.FiscalPlan;
            FiscalFx.Year(v, 101, 101);
            FiscalFx.SetTrust(v, 100, 100, 100, 20);
            FiscalFx.Year(v, 50, 50);
            FiscalFx.Year(v, 50, 50);
            Assert.Equal(2, g.MissStreak);
            Assert.Equal(2, g.NoticeLevel);
            Assert.False(g.MotionPending);
            FiscalFx.SetTrust(v, 20, 20, 20, 20);
            FiscalFx.Year(v, 90, 90);
            Assert.Equal(AnnualReview.VerdictMarginal, g.LastVerdict);
            Assert.False(g.MotionPending);
        }

        // (g) 解任後は何も進まない
        [Fact]
        public void AfterDismissal_RunQuarterAndOpenPeriodDoNothing()
        {
            WorldState w = GovernanceScenario.Start(3);
            Assert.True(FiscalPlanFixtures.ForceDismissalMotion(w));
            Assert.True(GovernanceFlow.IsQuarterBlocked(w));
            byte[] withMotion = Serializer.ToCanonicalBytes(w);
            TickResult blocked = GovernanceFlow.RunQuarter(w, GovernanceScenario.NoCommands);
            Assert.Equal(w.Tick.Value, blocked.Next.Tick.Value);
            Assert.Equal(withMotion, Serializer.ToCanonicalBytes(w));
            Assert.Equal(withMotion, Serializer.ToCanonicalBytes(blocked.Next));

            Assert.True(GovernanceFlow.ResolveDismissal(w).Passed);
            Assert.True(w.FiscalPlan.Dismissed);
            byte[] done = Serializer.ToCanonicalBytes(w);
            TickResult r = GovernanceFlow.RunQuarter(w, GovernanceScenario.NoCommands);
            Assert.Equal(w.Tick.Value, r.Next.Tick.Value);
            Assert.Equal(done, Serializer.ToCanonicalBytes(r.Next));
            GovernanceFlow.OpenPeriod(w);
            Assert.Equal(done, Serializer.ToCanonicalBytes(w));
        }

        // (h) 信任値の初期値と更新
        [Fact]
        public void InitialTrust_VariesBySeed_SameForSameSeed_WithinPlusMinus5OfTheBase()
        {
            int[][] seen = { new int[11], new int[11], new int[11], new int[11] };
            for (int seed = 1; seed <= 40; seed++)
            {
                FiscalPlanState f = FiscalFx.New(seed).FiscalPlan;
                for (int d = 0; d < 4; d++)
                {
                    int v = (int)(f.DirectorTrust[d].Raw >> Fx.FracBits);
                    int baseV = FiscalPlanParams.InitialTrust(d);
                    Assert.InRange(v, baseV - 5, baseV + 5);
                    seen[d][v - baseV + 5]++;
                }
            }

            for (int d = 0; d < 4; d++)
            {
                int distinct = 0;
                for (int i = 0; i < 11; i++) if (seen[d][i] > 0) distinct++;
                Assert.True(distinct >= 5, "director " + d + " distinct " + distinct);
            }

            FiscalPlanState a = FiscalFx.New(7).FiscalPlan, b = FiscalFx.New(7).FiscalPlan;
            for (int d = 0; d < 4; d++) Assert.Equal(a.DirectorTrust[d], b.DirectorTrust[d]);
        }

        [Fact]
        public void TrustUpdate_FollowsTheTable_SensitivityAndClamp()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 50, 50, 50, 50);
            FiscalFx.Prep(w);
            for (int q = 0; q < 3; q++) FiscalFx.Q(w, 101, 101);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(50), f.DirectorTrust[d]);
            FiscalFx.Q(w, 101, 101);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.After(FiscalFx.T(50), 6, d), f.DirectorTrust[d]);

            FiscalFx.SetTrust(w, 100, 98, 2, 0);
            FiscalFx.Year(w, 79, 79);
            Assert.Equal(FiscalFx.After(FiscalFx.T(100), -10, 0), f.DirectorTrust[0]);
            Assert.Equal(FiscalFx.After(FiscalFx.T(98), -10, 1), f.DirectorTrust[1]);
            Assert.Equal(FiscalFx.T(0), f.DirectorTrust[2]);
            Assert.Equal(FiscalFx.T(0), f.DirectorTrust[3]);
        }

        [Fact]
        public void Listing_AddsAOneTimeBonus_AndThePillarOnlyFromTheNextYear()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            Assert.False(w.CompaniesArr[0].Listed);
            Assert.False(f.ListedBonusGiven);
            FiscalFx.SetTrust(w, 50, 50, 50, 50);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 101, 101);
            w.CompaniesArr[0].Listed = true;
            FiscalFx.Q(w, 101, 101);
            Assert.True(f.ListedBonusGiven);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.After(FiscalFx.T(50), 10, d), f.DirectorTrust[d]);
            Assert.Equal(FiscalPlanParams.TrainingPillars, f.PillarCount);
            FiscalFx.SetTrust(w, 50, 50, 50, 50);
            FiscalFx.Q(w, 101, 101);
            FiscalFx.Q(w, 101, 101);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.After(FiscalFx.T(50), 6, d), f.DirectorTrust[d]);
            Assert.Equal(3, f.PillarCount);
            Assert.Equal(3, f.PlanPillarId[2]);
        }

        [Fact]
        public void EbitdaTarget_IsAPositiveStep_AndRoeTarget_StopsAt8Percent()
        {
            WorldState w = FiscalFx.New();
            w.CompaniesArr[0].Listed = true;
            FiscalFx.Year(w, 101, 101);
            FiscalPlanState f = w.FiscalPlan;
            Assert.Equal(3, f.PillarCount);
            Assert.True(f.PlanT[1] > f.PlanB[1]);
            long roeT = Math.Min(f.PlanB[2] + FiscalPlanParams.RoeStdRaw, FiscalPlanParams.RoeTargetCapRaw);
            Assert.Equal(roeT, f.PlanT[2]);
        }

        // (i) 実エンジンでの契約
        [Fact]
        public void RunQuarter_DoesNotChangeItsInput_IsDeterministic_AndAdvancesTheYearCount()
        {
            WorldState a = GovernanceScenario.Start(5), b = GovernanceScenario.Start(5);
            byte[] before = Serializer.ToCanonicalBytes(a);
            Assert.Equal(GovernanceMode.Ringi, a.GovernanceMode);
            for (int i = 0; i < 4; i++)
            {
                TickResult ra = GovernanceFlow.RunQuarter(a, GovernanceScenario.NoCommands);
                TickResult rb = GovernanceFlow.RunQuarter(b, GovernanceScenario.NoCommands);
                if (i == 0) Assert.Equal(before, Serializer.ToCanonicalBytes(a));
                Assert.Equal(Serializer.ToCanonicalBytes(ra.Next), Serializer.ToCanonicalBytes(rb.Next));
                a = ra.Next;
                b = rb.Next;
                if (a.FiscalPlan.MotionPending || a.FiscalPlan.Dismissed) break;
            }

            Assert.Equal(1, a.FiscalPlan.PlanYearIndex);
            Assert.Equal(0, a.FiscalPlan.PlanQuarter);
            Assert.InRange(a.FiscalPlan.LastVerdict, 0, 2);
            Assert.Equal(0, a.FiscalPlan.LastClosedPlanYearIndex);
            Assert.Equal(3, a.FiscalPlan.LastClosedPlanQuarter);
        }

        [Fact]
        public void ResolveDismissal_SecondCallAndNoMotion_FailWithoutChangingTheWorld()
        {
            WorldState w = GovernanceScenario.Start(2);
            byte[] none = Serializer.ToCanonicalBytes(w);
            Assert.Equal(DecisionOutcome.InvalidStatus, GovernanceFlow.ResolveDismissal(w).Outcome);
            Assert.Equal(none, Serializer.ToCanonicalBytes(w));

            FiscalPlanFixtures.ForceDismissalMotion(w);
            Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveDismissal(w).Outcome);
            byte[] after = Serializer.ToCanonicalBytes(w);
            Assert.Equal(DecisionOutcome.InvalidStatus, GovernanceFlow.ResolveDismissal(w).Outcome);
            Assert.Equal(after, Serializer.ToCanonicalBytes(w));
        }

        [Fact]
        public void ForceDismissalMotion_SetsAllTrustTo20_ThroughTheNormalRouteC_AndRefusesWhilePending()
        {
            WorldState w = GovernanceScenario.Start(4);
            Assert.True(FiscalPlanFixtures.ForceDismissalMotion(w));
            FiscalPlanState f = w.FiscalPlan;
            Assert.False(f.Dismissed);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonCash, f.MotionReason);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(20), f.DirectorTrust[d]);
            Assert.False(FiscalPlanFixtures.ForceDismissalMotion(w));
        }

        // Astra 5: 読み出しと採決は渡された世界だけを見る
        [Fact]
        public void ViewAndVote_SeeOnlyTheWorldTheyAreGiven()
        {
            WorldState world = GovernanceScenario.Start(6);
            WorldState pending = world.Clone();
            FiscalPlanFixtures.ForceDismissalMotion(pending);
            pending.FiscalPlan.PlanQuarter = 2;
            Assert.False(FiscalPlanView.Read(world).MotionPending);
            Assert.True(FiscalPlanView.Read(pending).MotionPending);
            Assert.Equal(2, FiscalPlanView.Read(pending).NextQuarter);
            Assert.Equal(0, FiscalPlanView.Read(world).NextQuarter);
            byte[] worldBytes = Serializer.ToCanonicalBytes(world);
            Assert.Equal(DecisionOutcome.InvalidStatus, GovernanceFlow.ResolveDismissal(world).Outcome);
            DismissalResult r = GovernanceFlow.ResolveDismissal(pending);
            Assert.Same(pending, r.World);
            Assert.True(r.Passed);
            Assert.False(world.FiscalPlan.Dismissed);
            Assert.Equal(worldBytes, Serializer.ToCanonicalBytes(world));
        }

        [Fact]
        public void LastMotionResult_StaysReadable_UntilTheNextQuarterStep()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 100);
            for (int y = 0; y < 3; y++) FiscalFx.Year(w, 101, 101, inc: -1000);
            GovernanceFlow.ResolveDismissal(w);
            for (int i = 0; i < 2; i++)
            {
                FiscalMotionResultView m = FiscalPlanView.Read(w).LastMotion;
                Assert.True(m.Valid);
                Assert.False(m.Passed);
                Assert.Equal(0, m.Yes);
                Assert.Equal(4, m.No);
                Assert.Equal(AnnualReview.ReasonLoss, m.Reason);
            }

            Assert.False(FiscalPlanView.Read(w).MotionPending);
            FiscalFx.Q(w, 101, 101);
            Assert.False(FiscalPlanView.Read(w).LastMotion.Valid);
        }

        [Fact]
        public void View_ShowsPillarsPositionAndForecast_WithoutTrust()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanView v0 = FiscalPlanView.Read(w);
            Assert.True(v0.Initialized);
            Assert.True(v0.IsTrainingYear);
            Assert.Equal(FiscalPlanParams.TrainingPillars, v0.PillarCount);
            Assert.Equal(FiscalPlanParams.PillarRevenue, v0.Pillars[0].Id);
            Assert.False(v0.LastClosedValid);
            Assert.Equal(4, v0.QuartersToJudgment);
            Assert.False(v0.Pillars[0].ForecastValid);

            FiscalFx.Prep(w);
            FiscalFx.Q(w, 90, 110);
            FiscalFx.Q(w, 90, 110);
            FiscalPlanView v = FiscalPlanView.Read(w);
            Assert.Equal(2, v.QuartersToJudgment);
            Assert.True(v.LastClosedValid);
            Assert.Equal(0, v.LastClosedYearIndex);
            Assert.Equal(1, v.LastClosedQuarter);
            Assert.True(v.Pillars[0].ForecastValid);
            Assert.InRange(v.Pillars[0].Achievement.Raw, AnnualReview.PercentRaw(89), AnnualReview.PercentRaw(91));
        }

        // (j)(m) 保存の往復と Clone
        [Fact]
        public void SerializerRoundTrip_AndClone_KeepEveryFiscalPlanField()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 50, 50, inc: -1000);
            FiscalPlanState f = w.FiscalPlan;
            f.LastMotionValid = true; f.LastMotionPassed = true; f.LastMotionYes = 3; f.LastMotionNo = 1; f.LastMotionReason = 2;
            f.MotionRejectedCount = 2; f.CooldownB = 3; f.CooldownC = 1; f.ListedBonusGiven = true;
            f.JudgedYears = 3; f.MissedYears = 1; f.LossConcern = true;

            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(w));
            FiscalFx.AssertSameFiscalPlan(f, back.FiscalPlan);
            FiscalFx.AssertSameFiscalPlan(f, w.Clone().FiscalPlan);
        }

        [Fact]
        public void Clone_ShareNoArrayWithTheOriginal()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            byte[] before = FiscalFx.FiscalBytes(w);
            FiscalPlanState c = w.Clone().FiscalPlan;
            for (int i = 0; i < 3; i++) { c.PlanPillarId[i] = 99; c.PlanB[i] = 99; c.PlanT[i] = 99; }
            for (int d = 0; d < 4; d++) c.DirectorTrust[d] = FiscalFx.T(1);
            Assert.Equal(before, FiscalFx.FiscalBytes(w));
            Assert.NotSame(f.DirectorTrust, c.DirectorTrust);
            Assert.NotSame(f.PlanB, c.PlanB);
        }

        // (n) 各段階で保存→復元しても、同じ操作列の後の世界が一致する
        [Fact]
        public void SaveRestore_AtEveryStage_GivesTheSameWorldAfterTheSameOperations()
        {
            WorldState w = FiscalFx.New();
            Assert.Equal(GovernanceMode.Ringi, w.GovernanceMode);
            FiscalFx.StopDrafting(w);   // 見るのは保存と再開の一致だけ
            var stages = new System.Collections.Generic.List<Action<WorldState>>
            {
                x => { },                                                       // 慣らしの年の頭
                x => { FiscalFx.Prep(x); FiscalFx.Q(x, 50, 50); FiscalFx.Q(x, 50, 50); },   // 懸念
                x => { FiscalFx.Q(x, 50, 50); FiscalFx.SetTrust(x, 100, 100, 100, 20); FiscalFx.Q(x, 50, 50); },   // 慣らし明け
                x => { FiscalFx.Year(x, 50, 50); },                              // 予告
                x => { FiscalFx.Prep(x); FiscalFx.Q(x, 50, 50); FiscalFx.Q(x, 50, 50); FiscalFx.Q(x, 50, 50); },   // 最終通知
                x => { FiscalFx.SetTrust(x, 30, 30, 30, 30); FiscalFx.Q(x, 50, 50); },   // 議案
                x => { GovernanceFlow.ResolveDismissal(x); },                     // 採決後
            };
            foreach (Action<WorldState> advance in stages)
            {
                advance(w);
                WorldState restored = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(w));
                WorldState kept = w.Clone();
                GovernanceFlow.OpenPeriod(restored);
                GovernanceFlow.OpenPeriod(kept);
                Assert.Equal(Serializer.ToCanonicalBytes(kept), Serializer.ToCanonicalBytes(restored));
                if (!w.FiscalPlan.MotionPending && !w.FiscalPlan.Dismissed)
                {
                    FiscalFx.Prep(kept); FiscalFx.Prep(restored);
                    FiscalFx.Q(kept, 90, 90); FiscalFx.Q(restored, 90, 90);
                    Assert.Equal(Serializer.ToCanonicalBytes(kept), Serializer.ToCanonicalBytes(restored));
                }
            }
        }

        [Fact]
        public void OpenPeriod_DoesNotReinitializeTheTrustOrNotice()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.StopDrafting(w);   // 見るのは年度計画の状態だけ
            FiscalFx.Year(w, 101, 101);
            FiscalFx.SetTrust(w, 100, 100, 100, 20);
            FiscalFx.Year(w, 50, 50);
            byte[] before = FiscalFx.FiscalBytes(w);
            GovernanceFlow.OpenPeriod(w);
            GovernanceFlow.OpenPeriod(w);
            Assert.Equal(before, FiscalFx.FiscalBytes(w));
            Assert.Equal(2, w.FiscalPlan.NoticeLevel);
        }

        [Fact]
        public void PillarB_IsTheLastYearsActual_AndTargetIsB_PlusTheStandardStep()
        {
            WorldState w = FiscalFx.New();
            ShortTerm.PrepareShowcase(w);   // 短縮モードの率（長い世界はシェアで下げる・下の LongWorld の試験）
            FiscalFx.Year(w, 101, 101);
            FiscalPlanState f = w.FiscalPlan;
            Assert.Equal(1, f.PlanYearIndex);
            Assert.Equal(FiscalFx.RevenueQuarterAt(101) * 4, f.PlanB[0]);
            Assert.Equal(FiscalFx.EbitdaQuarterAt(101) * 4, f.PlanB[1]);
            // 周期の 1 年目は標準幅の半分（判断 20261205-9e72ba8d の 3）
            Assert.Equal(f.PlanB[0] + f.PlanB[0] * FiscalPlanParams.RevenueStdOfBPercent / 100 / 2, f.PlanT[0]);
            long byB = f.PlanB[1] * FiscalPlanParams.EbitdaStdOfBPercent / 100, byCost = FiscalFx.Cost * 4 * FiscalPlanParams.EbitdaStdOfCostPercent / 100;
            Assert.Equal(f.PlanB[1] + Math.Max(byB, byCost) / 2, f.PlanT[1]);
        }

        // 長い世界（通常版）は売上の標準幅を全国シェアで下げ、3% を下回らない（goal-system.md §1.2・fiscal-plan.md）
        [Fact]
        public void LongWorld_RevenueStep_FallsWithNationalShare_AndKeepsTheFloor()
        {
            WorldState w = FiscalFx.New();
            Assert.False(w.ShowcaseTermEnabled);
            long b = 1_000_000_000L;
            long share = Carrier.Core.Law.Concentration.NationalShareBp(w, 0);
            long rate = Math.Max(FiscalPlanParams.MatureStdBp, share >= FiscalPlanParams.MatureShareBp ? 0 : FiscalPlanParams.RevenueStdOfBPercent * 100L * (FiscalPlanParams.MatureShareBp - share) / FiscalPlanParams.MatureShareBp);
            Assert.Equal(b * rate / 10_000, AnnualReview.StandardStep(w, FiscalPlanParams.PillarRevenue, b));
            Assert.True(AnnualReview.StandardStep(w, FiscalPlanParams.PillarRevenue, b) >= b * FiscalPlanParams.MatureStdBp / 10_000);
            ShortTerm.PrepareShowcase(w);
            Assert.Equal(b * FiscalPlanParams.RevenueStdOfBPercent / 100, AnnualReview.StandardStep(w, FiscalPlanParams.PillarRevenue, b));
        }

        // 基準 b は 3 年度固定: 周期の 1〜3 年度目は b0 を動かさず、t = b0 + k × 標準幅（k = 1 は半分）。4 年度目で b0 を測り直す。
        [Fact]
        public void PillarBase_IsFixedForThreeYears_ThenRemeasured()
        {
            WorldState w = FiscalFx.New();
            ShortTerm.PrepareShowcase(w);
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.Year(w, 101, 101);
            long b0 = f.PlanB[0];
            long step = b0 * FiscalPlanParams.RevenueStdOfBPercent / 100;
            Assert.Equal(1, f.PlanCycleYear);
            Assert.Equal(b0, f.PlanFixedBase[0]);
            Assert.Equal(b0 + step / 2, f.PlanT[0]);
            FiscalFx.Year(w, 130, 101);
            Assert.Equal(2, f.PlanCycleYear);
            Assert.Equal(b0, f.PlanB[0]);
            Assert.Equal(b0 + 2 * step, f.PlanT[0]);
            FiscalFx.Year(w, 160, 101);
            Assert.Equal(3, f.PlanCycleYear);
            Assert.Equal(b0, f.PlanB[0]);
            Assert.Equal(b0 + 3 * step, f.PlanT[0]);
            FiscalFx.Year(w, 200, 101);
            Assert.Equal(1, f.PlanCycleYear);
            Assert.Equal(FiscalFx.RevenueQuarterAt(200) * 4, f.PlanB[0]);
            Assert.Equal(f.PlanB[0] + f.PlanB[0] * FiscalPlanParams.RevenueStdOfBPercent / 100 / 2, f.PlanT[0]);
        }

        // 柱②の EBITDA は営業利益（Sr C8）＋その四半期の償却（P06・P07）の和を年換算した額。償却は Step が四半期ごとに残す
        [Fact]
        public void EbitdaPillar_IsOperatingIncomePlusTheDepreciationOfEachQuarter()
        {
            WorldState w = FiscalFx.New();
            FiscalFx.Year(w, 101, 101);
            FiscalFx.Prep(w);
            FiscalFx.Q(w, 101, 120, inc: 300_000_000);
            FiscalFx.Q(w, 101, 80, inc: -50_000_000);
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            AnnualReview.Measure(w, 2, x, valid);
            Assert.True(valid[1]);
            Assert.Equal((FiscalFx.EbitdaQuarterAt(120) + FiscalFx.EbitdaQuarterAt(80)) * 2, x[1]);
            Assert.Equal((FiscalFx.RevenueQuarterAt(101) * 2) * 2, x[0]);
        }

        // 柱③の ROE は直近 4 期の純利益 ÷ 自己資本（pt）。自己資本が 0 以下なら測れない
        [Fact]
        public void RoePillar_IsNetIncomeOverEquity_InPoints()
        {
            WorldState w = FiscalFx.New();
            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            AnnualReview.Measure(w, 4, x, valid);
            long equity = BusinessEconomy.Equity(w, 0).Raw;
            Assert.True(equity > 0);
            Assert.True(valid[2]);
            Assert.Equal((long)((Int128)Carrier.Core.Market.IpoWiring.NetIncome4Of(w, 0).Raw * 100 * Fx.OneRaw / equity), x[2]);
        }

        // R15: 信任は 0〜100 に収まる
        [Fact]
        public void Trust_StaysWithin0To100_AtBothEnds()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            FiscalFx.SetTrust(w, 99, 99, 99, 99);
            w.CompaniesArr[0].Listed = true;
            FiscalFx.Year(w, 101, 101);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(100), f.DirectorTrust[d]);
            w.CompaniesArr[0].Listed = false;
            f.PillarCount = 2;
            FiscalFx.Year(w, 101, 101);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(100), f.DirectorTrust[d]);
            FiscalFx.SetTrust(w, 3, 3, 3, 3);
            FiscalFx.Year(w, 50, 50);
            for (int d = 0; d < 4; d++) Assert.Equal(FiscalFx.T(0), f.DirectorTrust[d]);
        }

        // R15: 最短の A 経路は 12 期目の決算（慣らしの年の次の年から数えて連続未達 2＋予告済み＋3 人が 30 以下）
        [Fact]
        public void EarliestRouteA_FiresAtThe12thQuarterClose_NotBefore()
        {
            WorldState w = FiscalFx.New();
            FiscalPlanState f = w.FiscalPlan;
            int steps = 0;
            for (int year = 0; year < 3; year++)
            {
                FiscalFx.SetTrust(w, 0, 0, 0, 0);
                FiscalFx.Prep(w);
                for (int q = 0; q < 4; q++)
                {
                    FiscalFx.Q(w, 50, 50);
                    steps++;
                    if (steps < 12) Assert.False(f.MotionPending, "step " + steps);
                }
            }

            Assert.Equal(12, steps);
            Assert.True(f.MotionPending);
            Assert.Equal(AnnualReview.ReasonDistrust, f.MotionReason);
        }

        // 慣らしの年は売上 1 本で、始まりの前の 4 期の売上を保つ目標（t = b）
        [Fact]
        public void TrainingYear_IsRevenueOnly_KeepingThePreStartRevenue()
        {
            WorldState w = GovernanceScenario.Start(8);
            FiscalPlanState f = w.FiscalPlan;
            Assert.Equal(FiscalPlanParams.TrainingPillars, f.PillarCount);
            Assert.Equal(FiscalPlanParams.PillarRevenue, f.PlanPillarId[0]);
            long revenue4 = 0;
            for (int k = 1; k <= 4; k++) revenue4 += Sr.Read(w, Sr.C7_Revenue, k);
            Assert.Equal(revenue4, f.PlanB[0]);
            Assert.Equal(f.PlanB[0], f.PlanT[0]);
        }
    }
}

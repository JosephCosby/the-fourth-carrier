using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 年次表彰（goal-system §2・Awards）。判定の純関数と、期の確定での積み上げ・保存と再開。
    public class AwardsTests
    {
        private static AwardCompanyMeasure Co(long subs, long qualityPct, long churnBp, long growthBp = 0, int years = 3)
            => new AwardCompanyMeasure
            {
                Measured = true, Subs = subs, RevenueGrowthBp = growthBp, GrowthYears = years,
                QualityRaw = Fx.OneRaw / 100 * qualityPct, ChurnRaw = Fx.OneRaw / 10000 * churnBp,
            };

        private static AwardMeasure Measure(params AwardCompanyMeasure[] cs)
        {
            var all = new AwardCompanyMeasure[Dim.Companies];
            for (int i = 0; i < cs.Length; i++) all[i] = cs[i];
            return new AwardMeasure
            {
                Companies = all,
                Player = new AwardPlayerMeasure { MoraleAvg = 70, OverworkAvgX100 = 0, TurnoverBp = 400, PrevTurnoverBp = 500, MinTraining = 85 },
            };
        }

        private static AwardRecord Of(AwardRecord[] rs, int id) => System.Array.Find(rs, r => r.AwardId == id);

        [Fact]
        public void Judge_RecordsEveryJudgedAwardInOrder()
        {
            AwardRecord[] rs = Awards.Judge(Measure(Co(100, 80, 100, 50), Co(100, 70, 200, 60)));
            Assert.Equal(Awards.Judged, System.Array.ConvertAll(rs, r => r.AwardId));
        }

        [Fact]
        public void Judge_SurveyAwardsGoToTheTopCompany_AndTellThePlayerWhy()
        {
            AwardRecord[] rs = Awards.Judge(Measure(Co(100, 71, 100), Co(100, 80, 300)));
            AwardRecord q = Of(rs, Awards.Quality);
            Assert.Equal(1 << 1, q.WinnersMask);
            Assert.Equal(1, q.FailedCondition);
            Assert.Equal(Fx.OneRaw / 100 * 80, q.Threshold);   // 1 位の会社の値を並べる
            Assert.True(Awards.PlayerWon(Of(rs, Awards.Retention)));
        }

        [Fact]
        public void Judge_RevenueGrowthNeedsComparableYearsAndPositiveGrowth()
        {
            // 自社がいちばん伸びれば受賞し、閾値の欄は比べた年数
            AwardRecord g = Of(Awards.Judge(Measure(Co(100, 80, 100, growthBp: 1500, years: 2), Co(300, 80, 100, growthBp: 900, years: 2))), Awards.Growth);
            Assert.Equal(1, g.WinnersMask);
            Assert.Equal(2, g.Threshold);
            // 比べる前の年が無ければ誰も取らず、自社は測れない
            g = Of(Awards.Judge(Measure(Co(100, 80, 100, years: 0), Co(300, 80, 100, years: 0))), Awards.Growth);
            Assert.Equal(0, g.WinnersMask);
            Assert.False(g.PlayerEligible);
            // 全社が縮んでいれば該当なし（自社は 1 番目の条件で落ちる）
            g = Of(Awards.Judge(Measure(Co(100, 80, 100, growthBp: -100), Co(300, 80, 100, growthBp: -200))), Awards.Growth);
            Assert.Equal(0, g.WinnersMask);
            Assert.Equal(1, g.FailedCondition);
        }

        [Fact]
        public void CloseRevenueYear_KeepsTheNewestThreeYears()
        {
            var a = new AwardState();
            for (int y = 1; y <= 4; y++)
            {
                a.RevenueSumRaw[0] = y * 100;
                a.RevenueQuarters[0] = y == 3 ? 2 : 4;   // 3 年目は 2 期しか積めなかった
                a.CloseRevenueYear();
            }
            Assert.Equal(3, a.RevenueYearCount);
            Assert.Equal(new long[] { 400, 0, 200 }, a.RevenueYearsRaw[..AwardState.RevenueYears]);   // 4 期に満たない年は比べる元にしない
        }

        // 中計の満了（16 期）の後も年度の番号は戻らない（AnnualReview の PlanYearIndex は増えるだけ）ので、17 期以降の年度末も 1 回ずつ判定する
        [Fact]
        public void Step_JudgesEveryYearEnd_PastTheMidtermEnd()
        {
            WorldState s = GovernanceScenario.Start(3);
            // 何も決めないと解職の議案が立つので、取締役の信任を上げて否決させ、遊びを 24 期まで続ける
            for (int quarter = 0; quarter < 24; quarter++)
            {
                if (s.FiscalPlan.MotionPending)
                {
                    for (int d = 0; d < FiscalPlanState.Directors; d++) s.FiscalPlan.DirectorTrust[d] = Fx.FromInt(100);
                    s = DismissalVote.Resolve(s).World;
                }
                Assert.False(s.FiscalPlan.Dismissed);
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            }
            for (int y = 0; y < 6; y++)
                Assert.Equal(Awards.Judged.Length, s.Award!.Records.FindAll(r => r.YearIndex == y).Count);
        }

        [Fact]
        public void Step_JudgesAtYearEnd_AndSaveResumeKeepsTheSameRecords()
        {
            WorldState s = GovernanceScenario.Start(3);
            for (int i = 0; i < 2; i++) s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            Assert.NotNull(s.Award);
            Assert.Empty(s.Award!.Records);

            WorldState resumed = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            for (int i = 0; i < 2; i++)
            {
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                resumed = GovernanceFlow.RunQuarter(resumed, GovernanceScenario.NoCommands).Next;
            }

            Assert.Equal(Awards.Judged.Length, s.Award!.Records.Count);
            Assert.All(s.Award.Records, r => Assert.Equal(0, r.YearIndex));
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(resumed));
        }

        private static AwardRecord Won(int id, int year = 0) => new AwardRecord { AwardId = id, YearIndex = year, WinnersMask = 1 };

        [Fact]
        public void ApplyEffects_LowersOpinionAndRaisesTrust_WithTheYearCaps_AndOthersWinsGiveNothing()
        {
            WorldState s = GovernanceScenario.Start(3);
            var opinion = (Fx[])s.Opinion.Clone();
            var trust = (Fx[])s.FiscalPlan.DirectorTrust.Clone();

            Awards.ApplyEffects(s, new[] { new AwardRecord { AwardId = Awards.Growth, WinnersMask = 1 << 1 } });
            Assert.Equal(opinion, s.Opinion);   // 他社の受賞は効かない
            Assert.Equal(trust, s.FiscalPlan.DirectorTrust);

            // 働きやすい 1%＋伸び 2%＋電波 2%＋お客様 2%＋育成 1%＝8% は年の上限 5% で止まる（判定の順に足す）。信任は伸び 2＋お客様 2＝4
            Awards.ApplyEffects(s, new[] { Won(Awards.Workplace), Won(Awards.Growth), Won(Awards.Quality), Won(Awards.Retention), Won(Awards.Training) });
            long dropped = 0;
            for (int i = 0; i < Dim.Opinion; i++) dropped += opinion[i].Raw - s.Opinion[i].Raw;
            Assert.Equal(Fx.OneRaw / 100 * 5, dropped);
            Assert.Equal(opinion[Carrier.Core.Politics.OpinionModel.IBigBiz].Raw - Fx.OneRaw / 100 * 1, s.Opinion[Carrier.Core.Politics.OpinionModel.IBigBiz].Raw);
            for (int d = 0; d < FiscalPlanState.Directors; d++)
            {
                Fx want = trust[d] + Fx.FromInt(2 * AwardParams.TrustSmall);
                Assert.Equal(want > Fx.FromInt(100) ? Fx.FromInt(100) : want, s.FiscalPlan.DirectorTrust[d]);
            }
        }

        [Fact]
        public void ApplyEffects_RecountsAPendingMotionWithTheNewTrust()
        {
            WorldState s = GovernanceScenario.Start(3);
            FiscalPlanState f = s.FiscalPlan;
            for (int d = 0; d < FiscalPlanState.Directors; d++) f.DirectorTrust[d] = Fx.FromInt(FiscalPlanParams.TrustAgainst);
            AnnualReview.IssueMotion(f, AnnualReview.ReasonDistrust);
            Assert.Equal(FiscalPlanState.Directors, f.MotionYes);

            Awards.ApplyEffects(s, new[] { Won(Awards.Growth) });
            Assert.Equal(0, f.MotionYes);
            Assert.Equal(FiscalPlanState.Directors, f.MotionNo);
        }

        [Fact]
        public void HiringRelief_LastsOnlyThroughTheYearAfterTheAward()
        {
            WorldState s = GovernanceScenario.Start(3);
            s.Award = new AwardState();
            s.Award.Records.Add(Won(Awards.Workplace, year: 1));
            s.Award.Records.Add(Won(Awards.Training, year: 1));
            s.Award.Records.Add(Won(Awards.Growth, year: 1));
            s.FiscalPlan.PlanYearIndex = 2;
            Assert.Equal(2 * AwardParams.HiringSmallBp, Awards.HiringReliefBp(s));
            s.FiscalPlan.PlanYearIndex = 3;
            Assert.Equal(0, Awards.HiringReliefBp(s));
        }
    }
}

using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public struct FiscalPillarView
    {
        /// <summary>1 売上・2 EBITDA（年の額）・3 ROE（pt・上場の次の年度から）。FiscalPlanParams の柱の番号。</summary>
        public int Id;
        public long B;
        public long T;
        /// <summary>年度計画では計画の期間に換算した値（経過が 0 期のあいだは B）。中計では、ShowcaseTerm.MidtermPillars は今年度の累計（年換算の前）、
        /// Read が返す値は最終年度の見込み、LastMidtermPillars は最終年度の実績。</summary>
        public long X;
        /// <summary>達成度（0〜120%）。<see cref="ForecastValid"/> が偽のあいだは 0。</summary>
        public Fx Achievement;
        public bool ForecastValid;
    }

    public struct FiscalMotionResultView
    {
        public bool Valid;
        public bool Passed;
        public int Yes;
        public int No;
        public int Reason;
    }

    /// <summary>
    /// 画面へ渡す年度計画の読み出し。信任値と個別の票は渡さない。渡された世界だけを読む
    /// （Unity は Open のとき World・Closed のとき PendingWorld を渡す）。
    /// </summary>
    public sealed class FiscalPlanView
    {
        public bool Initialized;
        public bool Dismissed;
        /// <summary>次に実行する期の位置（年度 0 起点・四半期 0〜3）。</summary>
        public int NextYearIndex;
        public int NextQuarter;
        /// <summary>直近に閉じた期の位置。閉じた期が無ければ LastClosedValid が偽。</summary>
        public bool LastClosedValid;
        public int LastClosedYearIndex;
        public int LastClosedQuarter;
        public bool IsTrainingYear;
        public bool IsMidterm;
        public int QuartersToJudgment;
        public int PillarCount;
        public FiscalPillarView[] Pillars = new FiscalPillarView[FiscalPlanState.PillarSlots];
        public FiscalPillarView[]? LastMidtermPillars;
        /// <summary>0 平常・1 懸念・2 予告・3 最終通知・4 議案。</summary>
        public int Stage;
        public int MissStreak;
        /// <summary>経路 B（営業赤字）の懸念の通知が立っている。</summary>
        public bool LossConcern;
        /// <summary>判定済みの年度の数（慣らしの年も数える）と、そのうち未達だった年度の数（判断 20261118-77c7ec16 の A）。</summary>
        public int JudgedYears;
        public int MissedYears;
        /// <summary>直近の年度判定。-1 無し・0 達成・1 ぎりぎり・2 未達。</summary>
        public int LastVerdict;
        public bool MotionPending;
        public int MotionReason;
        public int MotionYes;
        public int MotionNo;
        public FiscalMotionResultView LastMotion;
        public int MotionIssuedCount;
        public int MotionRejectedCount;

        public static FiscalPlanView Read(WorldState s)
        {
            FiscalPlanState f = s.FiscalPlan;
            FiscalPillarView[]? midterm = s.ShowcaseTerm?.MidtermPillars;
            FiscalPillarView[]? lastMidterm = s.ShowcaseTerm?.LastMidtermPillars;
            int elapsed = f.PlanQuarter;
            var v = new FiscalPlanView
            {
                Initialized = f.PlanInitialized,
                Dismissed = f.Dismissed,
                NextYearIndex = f.PlanYearIndex,
                NextQuarter = f.PlanQuarter,
                LastClosedValid = f.LastClosedPlanYearIndex >= 0,
                LastClosedYearIndex = f.LastClosedPlanYearIndex,
                LastClosedQuarter = f.LastClosedPlanQuarter,
                IsTrainingYear = f.PlanYearIndex == 0,
                IsMidterm = midterm != null,
                QuartersToJudgment = AnnualReview.QuartersPerYear * (midterm == null ? 1 : AnnualReview.FixedBaseYears) - elapsed
                    - (midterm == null ? 0 : (f.PlanCycleYear - 1) * AnnualReview.QuartersPerYear),
                PillarCount = f.PillarCount,
                LastMidtermPillars = lastMidterm == null ? null : (FiscalPillarView[])lastMidterm.Clone(),
                Stage = f.DismissalStage,
                MissStreak = f.MissStreak,
                LossConcern = f.LossConcern,
                JudgedYears = f.JudgedYears,
                MissedYears = f.MissedYears,
                LastVerdict = f.LastVerdict,
                MotionPending = f.MotionPending,
                MotionReason = f.MotionReason,
                MotionYes = f.MotionYes,
                MotionNo = f.MotionNo,
                MotionIssuedCount = f.MotionIssuedCount,
                MotionRejectedCount = f.MotionRejectedCount,
            };
            v.LastMotion = new FiscalMotionResultView
            {
                Valid = f.LastMotionValid, Passed = f.LastMotionPassed, Yes = f.LastMotionYes, No = f.LastMotionNo, Reason = f.LastMotionReason,
            };
            if (!f.PlanInitialized) return v;
            if (midterm != null)
            {
                // 年度の初め（まだ四半期を閉じていない）は、閉じた年度の 4 四半期から見込む（X は次の四半期の締めで 0 に戻る）
                bool yearStart = elapsed == 0 && f.PlanCycleYear > 1;
                for (int i = 0; i < midterm.Length; i++)
                    v.Pillars[i] = yearStart
                        ? AnnualReview.ForecastMidterm(midterm[i], f.PlanCycleYear - 1, AnnualReview.QuartersPerYear)
                        : AnnualReview.ForecastMidterm(midterm[i], f.PlanCycleYear, elapsed);
                return v;
            }

            var x = new long[FiscalPlanState.PillarSlots];
            var valid = new bool[FiscalPlanState.PillarSlots];
            if (elapsed > 0) AnnualReview.Measure(s, elapsed, x, valid);
            for (int i = 0; i < f.PillarCount; i++)
            {
                bool ok = elapsed > 0 && valid[i];
                v.Pillars[i] = new FiscalPillarView
                {
                    Id = f.PlanPillarId[i],
                    B = f.PlanB[i],
                    T = f.PlanT[i],
                    X = ok ? x[i] : f.PlanB[i],
                    Achievement = ok ? AnnualReview.Achievement(f.PlanPillarId[i], x[i], f.PlanB[i], f.PlanT[i]) : Fx.Zero,
                    ForecastValid = ok,
                };
            }

            return v;
        }
    }
}

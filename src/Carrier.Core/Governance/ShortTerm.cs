using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public enum TermOutcome { InProgress, Won, Unfinished, Dismissed }

    public sealed class ShowcaseTermState
    {
        public FiscalPillarView[]? MidtermPillars;
        public FiscalPillarView[]? LastMidtermPillars;

        public ShowcaseTermState Clone() => new ShowcaseTermState
        {
            MidtermPillars = MidtermPillars == null ? null : (FiscalPillarView[])MidtermPillars.Clone(),
            LastMidtermPillars = LastMidtermPillars == null ? null : (FiscalPillarView[])LastMidtermPillars.Clone(),
        };
    }

    /// <summary>
    /// 短縮モードの終わりの判定（docs/governance/goal-system.md「短縮モードの終わり」）。純関数。通常モードは呼ばない。
    /// 期数は RunQuarter の回数で、解任の採決の後（期 termPeriods の閉期の後）に呼ぶ。上場の状態は読まない。
    /// </summary>
    public static class ShortTerm
    {
        public const int ShowcaseCheckpointPeriods = 16;
        public const int ShowcaseLimitPeriods = 40;
        // 勝ち負けに数える年度（慣らしの 1 年目を除く・判断 20261205-6efa2912 の A）。16 期なら 3
        public const int ShowcaseScoredYears = ShowcaseCheckpointPeriods / 4 - 1;

        // 判定済みの年度のうち勝ち負けに数える年度（慣らしの 1 年目を除く）。慣らしの年は必ず最初の年度
        public static int ScoredYears(int judgedYears) => judgedYears > 0 ? judgedYears - 1 : 0;

        public static void PrepareShowcase(WorldState start)
        {
            start.ShowcaseTerm = new ShowcaseTermState();
            System.Array.Clear(start.GenAnnTick, 0, start.GenAnnTick.Length);
            System.Array.Clear(start.GenSwTick, 0, start.GenSwTick.Length);
        }

        // unityroom 版は周波数オークションを開かない（告知・入札・決済・ブラックアウト）。世代交代を止めると資格が自社だけになり、
        // 自社は入札しないので毎回不成立になる（確認 20261123-b9140dd5・20261123-ad0f3e3b「不成立になる競りを入れる必要があると思えない。」）
        public static bool AuctionsClosed(WorldState s) => s.ShowcaseTermEnabled;

        // unityroom 版は 16 期の中では Core の上場を起こさない（終わりの上場は式典の結末で見せる・PL 裁定 answer-ipo の I1）。
        // 付議の基準で設備投資が 1 期遅れると、seed によってはプールが 8 期で足りて上場の稟議が出た（20261126-86ee4e8d）ので、性質に頼らず門にする
        public static bool IpoClosed(WorldState s) => s.ShowcaseTermEnabled && ClosedPeriods(s.FiscalPlan) < ShowcaseCheckpointPeriods;

        static int ClosedPeriods(FiscalPlanState f) => f.LastClosedPlanYearIndex < 0 ? 0 : f.LastClosedPlanYearIndex * 4 + f.LastClosedPlanQuarter + 1;

        public static TermOutcome Judge(WorldState s, int termPeriods)
        {
            FiscalPlanState f = s.FiscalPlan;
            if (f.Dismissed) return TermOutcome.Dismissed;
            // 議案が出て採決の前は、解任になるか否決かが決まるまで勝ちも準備未了も言わない。
            if (f.MotionPending) return TermOutcome.InProgress;
            int closed = f.LastClosedPlanYearIndex < 0 ? 0 : f.LastClosedPlanYearIndex * 4 + f.LastClosedPlanQuarter + 1;
            if (closed < termPeriods) return TermOutcome.InProgress;
            if (f.MissedYears > 0) return TermOutcome.Unfinished;
            // 判定済みの年度が無いうちは勝ちにも準備未了にもしない（準備未了は未達の年度が 1 以上のときだけ＝画面の文の N が 0 にならない）。
            return f.JudgedYears > 0 ? TermOutcome.Won : TermOutcome.InProgress;
        }
    }
}

using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    public struct DismissalResult
    {
        public DecisionOutcome Outcome;
        public bool Passed;
        public int Yes;
        public int No;
        public int Reason;
        /// <summary>採決を行った世界（渡された世界そのもの）。可決のときの最終の世界。</summary>
        public WorldState World;
    }

    /// <summary>
    /// 解職議案の採決。社長は本人なので票が無く、取締役 4 人のうち信任が 45 以下の者が賛成する。可決は賛成 3 人以上（2 人は否決）。
    /// </summary>
    public static class DismissalVote
    {
        /// <summary>取締役ごとの解職への票（世界は変えない）。添字は FiscalPlanState.DirectorTrust と同じ（BoardVoteResult.Votes の 1〜4）。true が賛成（信任が TrustAgainst 以下）。採決の演出が各人の票を先に読む</summary>
        public static bool[] DirectorVotes(FiscalPlanState f, out bool passed)
        {
            var votes = new bool[FiscalPlanState.Directors];
            Fx limit = Fx.FromInt(FiscalPlanParams.TrustAgainst);
            int yes = 0;
            for (int d = 0; d < FiscalPlanState.Directors; d++)
                if (votes[d] = f.DirectorTrust[d] <= limit) yes++;
            passed = yes >= FiscalPlanParams.MotionYesNeeded;
            return votes;
        }

        public static DismissalResult Resolve(WorldState s)
        {
            FiscalPlanState f = s.FiscalPlan;
            var r = new DismissalResult { World = s };
            if (!f.PlanInitialized || f.Dismissed || !f.MotionPending)
            {
                r.Outcome = DecisionOutcome.InvalidStatus;
                return r;
            }

            int yes = 0;
            bool[] votes = DirectorVotes(f, out bool passed);
            foreach (bool v in votes) if (v) yes++;
            int no = FiscalPlanState.Directors - yes;
            int reason = f.MotionReason;
            f.LastMotionValid = true;
            f.LastMotionPassed = passed;
            f.LastMotionYes = yes;
            f.LastMotionNo = no;
            f.LastMotionReason = reason;
            f.MotionPending = false;
            f.MotionReason = AnnualReview.ReasonNone;
            f.MotionYes = 0;
            f.MotionNo = 0;
            if (passed)
            {
                f.Dismissed = true;
                Misconduct.NoteDismissal(s);
            }
            else
            {
                f.MotionRejectedCount++;
                if (reason == AnnualReview.ReasonLoss) f.CooldownB = FiscalPlanParams.MotionCooldownQuarters;
                if (reason == AnnualReview.ReasonCash) f.CooldownC = FiscalPlanParams.MotionCooldownQuarters;
            }

            AnnualReview.RefreshStage(f);
            r.Outcome = DecisionOutcome.Ok;
            r.Passed = passed;
            r.Yes = yes;
            r.No = no;
            r.Reason = reason;
            return r;
        }
    }
}

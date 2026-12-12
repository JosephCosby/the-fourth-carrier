using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>開発用の口。Unity の debugdismiss はこれを呼ぶだけにする（Dismissed を直接立てず、採決は通常の ResolveDismissal を通る）。</summary>
    public static class FiscalPlanFixtures
    {
        // 4 人の信任を 20 にし、経路 C の議案を通常の発議の関数で出す。出せなければ false（既に議案中・解任済み）。
        public static bool ForceDismissalMotion(WorldState s)
        {
            AnnualReview.EnsureInitialized(s);
            FiscalPlanState f = s.FiscalPlan;
            if (f.Dismissed || f.MotionPending) return false;
            for (int d = 0; d < FiscalPlanState.Directors; d++) f.DirectorTrust[d] = Fx.FromInt(20);
            AnnualReview.IssueMotion(f, AnnualReview.ReasonCash);
            return true;
        }
    }
}

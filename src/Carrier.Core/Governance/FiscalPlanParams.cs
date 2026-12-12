using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年度計画・信任・解職議案の暫定の数字（調整はこの表だけ。較正は order-core-auto-play の P-A の年次の中央値で置き換える）。
    /// 出典: scratch/dec097/unityroom/order-core-dismissal.md「決めたこと」。仕様に式が無い物（RS:1334・RS:1337）は PM の暫定案。
    /// </summary>
    public static class FiscalPlanParams
    {
        // 案 D（判断 20261122-a1ed32b3・虎の巻 pre-ipo-plan-metrics.md: 上場前の通信 3 社は EBITDA＋成長の指標で年度の計画を測り、ROE は使わない）
        public const int PillarRevenue = 1;
        public const int PillarEbitda = 2;
        public const int PillarRoe = 3;

        // 標準改善幅。売上は b の割合、EBITDA は b の割合と営業費用の割合の大きい方（必ず正）、ROE は百分率の pt。
        // 水準は 4 つの遊び方 × 8 シードの測り（20261122-70a69eed）: 考えて選ぶ遊び方は慣らしの年の実績から 1 年目 +23〜51%・3 年目 +67〜117%、交互は 1 年目 +14〜37%、放置は毎年 −20%
        public const int RevenueStdOfBPercent = 20;
        public const int EbitdaStdOfBPercent = 15;
        public const int EbitdaStdOfCostPercent = 1;
        // 長い世界（短縮モードなし・通常版）の成熟の割引: 売上と EBITDA の b に掛ける率 × (1 − 全国シェア ÷ MatureShareBp)、下限 MatureStdBp（goal-system.md §1.2・fiscal-plan.md）
        public const long MatureShareBp = 3_000;
        public const long MatureStdBp = 300;
        // 外因 E がこの値以上の柱の未達は数えない（goal-system.md §1.2）
        public const int DutyExcuseE = 80;
        public const long RoeStdRaw = 1L * Fx.OneRaw;
        // ROE の目標の上限（8%）。伊藤レポート（経済産業省 2014）の「最低限 8%」。基準が上限以上の年は上限を保つ目標になる
        public const long RoeTargetCapRaw = 8L * Fx.OneRaw;
        // 慣らしの年（PlanYearIndex 0）は売上 1 本で、基準（始まりの前の 4 期）を保つ目標。EBITDA は始まりの年にどの遊び方でも 12〜28% 落ちる（放置も同じ・測り 20261122-70a69eed）ので置かない
        public const int TrainingPillars = 1;

        public const int AchievedAt = 100;
        public const int MissBelow = 80;
        public const int AchievementCap = 120;

        // 使用可能現金が営業費用の 0.75 期分（安全条件・経路 C）と 1 期分（警告）。
        public const int SafeCashQuarters4 = 3;
        public const int WarnCashQuarters4 = 4;

        public const int TrustDistrust = 30;
        public const int TrustAgainst = 45;
        public const int MotionYesNeeded = 3;
        public const int MotionCooldownQuarters = 4;
        public const int NoticeAnyDirectors = 1;
        public const int MotionAMajority = 3;

        public const int TrustInitJitter = 5;
        public const int TrustInitJitterBound = 11;
        // WorldGen の purposeId（0 Harness・1 AI 選抜・2 自社の始まり・3 人・4 選抜 AI の被覆）。key0 = 取締役の添字。
        public const int TrustPurposeId = 5;

        public const int YearAchieved = 6;
        public const int YearMarginal = -2;
        public const int YearMiss = -10;
        public const int QuarterLoss = -3;
        public const int QuarterCashLow = -3;
        public const int ListedBonus = 10;

        private static readonly int[] InitTrust = { 70, 60, 55, 55 };
        // 榎本・水野・久世・相原（1.0 = 10）。
        private static readonly int[] Sensitivity10 = { 5, 13, 10, 10 };

        public static int InitialTrust(int director) => InitTrust[director];

        public static Fx SensitivityOf(int director) => new Fx(Fx.OneRaw * Sensitivity10[director] / 10);
    }
}

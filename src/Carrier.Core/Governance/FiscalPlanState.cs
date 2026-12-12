using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年度計画・取締役の信任・解職議案の状態（WorldState #128）。意味は docs/core/fiscal-plan.md。
    /// 信任値は内部のみ（画面へ渡す読み出しは FiscalPlanView で、信任値と個別の票は出さない）。
    /// </summary>
    public sealed class FiscalPlanState
    {
        public const int PillarSlots = 3;
        public const int Directors = 4;

        public bool PlanInitialized;
        public int PlanYearIndex;
        public int PlanQuarter;
        // 直近に閉じた期の位置。閉じた期が無いあいだは -1。
        public int LastClosedPlanYearIndex = -1;
        public int LastClosedPlanQuarter = -1;

        public int PillarCount;
        public int[] PlanPillarId = new int[PillarSlots];
        public long[] PlanB = new long[PillarSlots];
        public long[] PlanT = new long[PillarSlots];
        // 3 年固定の基準 b0（柱ごと）と、周期内の年度（0＝未開始・1〜3）。
        public long[] PlanFixedBase = new long[PillarSlots];
        public int PlanCycleYear;
        // 今年度の四半期ごとの償却（P06・P07）。EBITDA の柱＝営業利益＋償却に使う（Sr に償却の履歴が無い）。添字は PlanQuarter
        public long[] DaQuarter = new long[4];

        public int MissStreak;
        // 0 平常・1 懸念・2 予告・3 最終通知・4 議案（画面用の導出値。NoticeLevel・ConcernForecast・FundWarnActive・LossConcern・MotionPending から作る）
        public int DismissalStage;
        public int NoticeLevel;
        public int NoticeYearIndex = -1;
        public bool ConcernForecast;
        public bool FundWarnActive;
        public int CooldownB;
        public int CooldownC;
        // 直近の年度判定: -1 無し・0 達成・1 ぎりぎり・2 未達
        public int LastVerdict = -1;
        // 経路 B（営業赤字）の議案が次の年度末に出うる状態。年度末に更新し、次の年度末まで残る。次の年度末の議案の前提で、段階 1 の材料。
        public bool LossConcern;
        // 判定済みの年度の数（慣らしの年も数える）と、慣らしの年を除いて未達（ぎりぎりは含めない）だった年度の数（判断 20261205-6efa2912 の A）。LastVerdict/MissStreak と違い、後の達成で戻らない。連続未達・予告・議案には慣らしの年を数えない（判断 20261118-77c7ec16 の A）。
        public int JudgedYears;
        public int MissedYears;

        public Fx[] DirectorTrust = new Fx[Directors];

        public bool MotionPending;
        public int MotionReason;
        public int MotionYes;
        public int MotionNo;
        public int MotionIssuedCount;
        public int MotionRejectedCount;

        public bool LastMotionValid;
        public bool LastMotionPassed;
        public int LastMotionYes;
        public int LastMotionNo;
        public int LastMotionReason;

        public bool Dismissed;
        public bool ListedBonusGiven;

        public FiscalPlanState Clone()
        {
            var d = (FiscalPlanState)MemberwiseClone();
            d.PlanPillarId = (int[])PlanPillarId.Clone();
            d.PlanB = (long[])PlanB.Clone();
            d.PlanT = (long[])PlanT.Clone();
            d.PlanFixedBase = (long[])PlanFixedBase.Clone();
            d.DaQuarter = (long[])DaQuarter.Clone();
            d.DirectorTrust = (Fx[])DirectorTrust.Clone();
            return d;
        }
    }
}

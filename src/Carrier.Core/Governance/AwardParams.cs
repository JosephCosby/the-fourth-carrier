namespace Carrier.Core.Governance
{
    /// <summary>
    /// 年次表彰の閾値と効果（goal-system §2.1・§2.2）。認定の賞（AW-01・11）の基準は仮置きで、Core の分布を複数シードで測って確かめる（§7.5）。
    /// 調査の 1 位の賞（AW-02・03・05）は全社の比べなので閾値を持たない。割合は bp（1% = 100）。
    /// </summary>
    public static class AwardParams
    {
        // AW-01 働きやすい会社: 士気の年平均・過重労働の声の年平均件数（未満）・離職率（以下）
        public const int WorkplaceMoraleMin = 60;
        public const int WorkplaceOverworkBelow = 1;
        public const int WorkplaceTurnoverMaxBp = 600;
        // AW-11 人を育てた会社: 全部署の研修充足
        public const int TrainingMinPct = 80;

        // 効果（§2.1）: 世論は尺度（0〜1）の百分率・信任は 0〜100 の点・採用は離職率の bp。1 年度の合計の上限つき
        public const int OpinionSmallPct = 1, OpinionMidPct = 2, OpinionYearCapPct = 5;
        public const int TrustSmall = 2, TrustYearCap = 10;
        public const int HiringSmallBp = 50;
    }
}

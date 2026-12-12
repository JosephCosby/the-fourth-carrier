using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 免許の期間とカバレッジ義務マイルストーン（`33` §7.1 LIC-1・§7.2 LIC-3）。
    /// **値はすべて `33` が ［本書］ として与えた確定値**であり、較正待ちではない。
    /// </summary>
    public static class AuctionLicenseTerms
    {
        /// <summary>LIC-1: `T_lic ＝ 40 ティック`（10 年）。AUC-17a により再付与でも常に新規 40。</summary>
        public const int TLicTicks = 40;

        /// <summary>LIC-3: マイルストーンの期限オフセット（取得 +8／+16／+24 ティック）。</summary>
        public static readonly int[] MilestoneOffsets = { 8, 16, 24 };

        /// <summary>LIC-3: ティア × マイルストーンの目標カバレッジ（`LawParams.MilestoneCoverageBp` の値。+8 は開局の率で 7.5% を持つので bp で読む）。</summary>
        private static Fx TargetCovOf(int tier, int k)
            => PoliticsNumerics.Ratio(Law.LawParams.MilestoneCoverageBp[tier, k], Law.Scale.Bp);

        /// <summary>`MakeMilestones(t, tier)`（`40-03` §4.3）。3 件。`met` は false で始まる。</summary>
        public static Milestone[] MakeMilestones(TickIndex grantedTick, int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > AuctionParams.TierHigh) tier = AuctionParams.TierHigh;
            var ms = new Milestone[MilestoneOffsets.Length];
            for (int k = 0; k < ms.Length; k++)
            {
                ms[k] = new Milestone
                {
                    Deadline = grantedTick + MilestoneOffsets[k],
                    TargetCov = TargetCovOf(tier, k),
                    Met = false,
                };
            }
            return ms;
        }

        /// <summary>最初の段（+8・開局）の各市場の目標カバレッジ。</summary>
        public static Fx FirstTargetCov(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > AuctionParams.TierHigh) tier = AuctionParams.TierHigh;
            return TargetCovOf(tier, 0);
        }

        /// <summary>最終マイルストーン（+24）の目標カバレッジ。AI の目標カバレッジの下限に用いる。</summary>
        public static Fx FinalTargetCov(int tier)
        {
            if (tier < 0) tier = 0;
            if (tier > AuctionParams.TierHigh) tier = AuctionParams.TierHigh;
            return TargetCovOf(tier, 2);
        }
    }
}

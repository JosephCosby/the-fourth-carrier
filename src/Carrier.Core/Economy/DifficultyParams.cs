using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class DifficultyParams
    {
        private static int Idx(Difficulty d) => (int)d switch
        {
            0 or 1 or 2 => (int)d,
            _ => throw new ArgumentOutOfRangeException(nameof(d), d, "Difficulty は Standard/Challenge/Harsh の 3 値のみ"),
        };

        // ── #1 創業時払込資本（§9.1 行 1）─────────────────────────────────────
        private static readonly long[] FoundingCapitalNum = { 100, 75, 55 };
        public static (long Num, long Den) FoundingCapital(Difficulty d) => (FoundingCapitalNum[Idx(d)], 100);

        // ── #2 初期融資枠（§9.1 行 2）─────────────────────────────────────────
        private static readonly long[] CreditLineNum = { 100, 80, 60 };
        public static (long Num, long Den) CreditLine(Difficulty d) => (CreditLineNum[Idx(d)], 100);

        // ── #3 AI 初期規模（加入者・設備・現金。§9.1 行 3）───────────────────────
        private static readonly long[] AiInitialScaleNum = { 100, 125, 155 };
        public static (long Num, long Den) AiInitialScale(Difficulty d) => (AiInitialScaleNum[Idx(d)], 100);

        // ── #4 κ_AI（§9.1 行 4。読み手＝`Economy.AiPricing.Apply`。上記クラス doc 参照）────
        private static readonly long[] KappaAiNum = { 100, 125, 150 };
        public static (long Num, long Den) KappaAi(Difficulty d) => (KappaAiNum[Idx(d)], 100);

        private static readonly long[] CBarBpsTable = { 0, -50, -120 };
        public static long CBarBps(Difficulty d) => CBarBpsTable[Idx(d)];

        // ── #9 g_sub 乗数（game-design.md §9.1 行 9。読み手は DemandGrowth.Step。基準値だけに掛ける）──────────
        private static readonly long[] GSubMultiplierNum = { 100, 85, 70 };
        public static (long Num, long Den) GSubMultiplier(Difficulty d) => (GSubMultiplierNum[Idx(d)], 100);

        /// <summary>
        /// `Money` を `(num/den)` 倍する（切り捨て）。初期資本・AI 規模のスケーリングに使う唯一の関数
        /// ——**丸め方向を 1 か所に固定する**（発明ではなく既存の `Round.Floor` 系の慣用に揃える）。
        /// </summary>
        public static Money ScaleFloor(Money v, (long Num, long Den) ratio)
            => Round.Floor(v, ratio.Num, ratio.Den);

        /// <summary>`long`（人数等の整数量）を `(num/den)` 倍する（切り捨て）。</summary>
        public static long ScaleFloor(long v, (long Num, long Den) ratio)
            => (long)((Int128)v * ratio.Num / ratio.Den);
    }
}

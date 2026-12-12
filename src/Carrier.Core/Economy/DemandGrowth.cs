using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 需要総量 `N` の成長（`docs/core/economy.md` §4.2・§3.6）:
    /// `N_t = min( N̄ , N_{t-1} · (1 + (g_sub + β_N·c_t)/400) )`。`c_t` は T3 で更新済みの `s.C`（%pt／年）。
    /// `g_sub = 1.20%`（`docs/core/balance-sheet.md` 行 99）に難易度乗数（`docs/core/game-design.md` §9.1）を掛け、
    /// `β_N = 0.35`。人数は切り捨て（`31` §2.1 #2）。
    /// 世代交代の切替後 4 ティックの `g_sub` +2.0%pt（economy.md §3.6 表。乗数は掛けずに足す）は先送り DEFER(D-37)。
    /// </summary>
    public static class DemandGrowth
    {
        /// <summary>`g_sub` の基準値（%pt×100。`EconParams.FxToBps` と同じ単位）。</summary>
        public const long GSubBaseBps = 120;
        /// <summary>`β_N` ＝ 0.35 の分子（分母 100）。</summary>
        public const long BetaNNum = 35;

        public static void Step(WorldState s)
        {
            long gBps = DifficultyParams.ScaleFloor(GSubBaseBps, DifficultyParams.GSubMultiplier(s.Difficulty));
            long cBps = EconParams.FxToBps(s.C);
            // (g_sub + β_N·c)/400 [%] = (gBps + 0.35·cBps)/40_000 ＝ (100·gBps + 35·cBps)/4_000_000
            Int128 growthNum = (Int128)100 * gBps + (Int128)BetaNNum * cBps;
            Int128 den = 4_000_000;

            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                int k = WorldState.IdxMS(m, seg);
                Int128 grown = DivRound.Div((Int128)s.N[k] * (den + growthNum), den, Rounding.Floor);
                long cap = NewGameWorld.DemandCap(s, m, seg);
                s.N[k] = grown > cap ? cap : (long)grown;
            }
        }
    }
}

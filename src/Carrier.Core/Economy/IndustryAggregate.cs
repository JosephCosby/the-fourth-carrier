using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class IndustryAggregate
    {
        /// <summary>`#107` の書込位置。**`tick mod 8` の導出**（`#86 hist_head` と同じ規律）。</summary>
        public static int HeadForTick(TickIndex t)
            => ((t.Value % Dim.IndustryCapexHistLen) + Dim.IndustryCapexHistLen) % Dim.IndustryCapexHistLen;

        /// <summary>当ティックの業界 capex を `#107` へ書く（`T17`）。</summary>
        public static void WriteCapex(WorldState s, Money industryCapexThisTick)
            => s.IndustryCapexHist[HeadForTick(s.Tick)] = industryCapexThisTick;

        /// <summary>
        /// `back` ティック前の業界 capex（**`back = 1` が前ティック**。`Sr.Read` と同じ約束）。
        /// </summary>
        public static Money ReadCapex(WorldState s, int back)
        {
            if (back < 1 || back > Dim.IndustryCapexHistLen)
                throw new ArgumentOutOfRangeException(nameof(back), back,
                    $"back は 1..{Dim.IndustryCapexHistLen}");
            int slot = (((s.Tick.Value - back) % Dim.IndustryCapexHistLen) + Dim.IndustryCapexHistLen)
                       % Dim.IndustryCapexHistLen;
            return s.IndustryCapexHist[slot];
        }

        public const long GRefNum = 4, GRefDen = 100;      // 8 ティック（2 年）で 4.00%

        public static Fx? Growth8(WorldState s)
        {
            Int128 recent = Int128.Zero, prior = Int128.Zero;
            for (int back = 1; back <= 4; back++) recent += ReadCapex(s, back).Raw;
            for (int back = 5; back <= Dim.IndustryCapexHistLen; back++) prior += ReadCapex(s, back).Raw;

            if (prior <= Int128.Zero) return null;          // 0 で割らない（上の注記）

            // growth = recent/prior − 1 を Q32.32 で。丸めは Floor（成長を過大にしない）。
            Int128 ratio = DivRound.Div(recent * Fx.OneRaw, prior, Rounding.Floor);
            Int128 growth = ratio - Fx.OneRaw;              // 負（縮小）もありうる
            return new Fx(DivRound.NarrowToInt64(growth, "IndustryAggregate.Growth8"));
        }
    }
}

using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-085: `T16_PriceFormation` は `StepT16` 確定後の `P̂` を `#47 price_hist` の
    /// 当ティック分へ書き戻す（IPO 分岐と同型の 1 行）。通常ティックでは M1 暫定 DCF 骨格値の
    /// まま残っていた（是正前は本テストが赤になる）。</summary>
    public class Ki085PriceHistTests
    {
        private const long Seed = 20260908;

        [Fact]
        public void PriceHist_MatchesConfirmedPHat_AfterOrdinaryTick()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            bool checkedAny = false;
            for (int t = 0; t < 8; t++)
            {
                WorldState next = Tick.Run(s, Array.Empty<ICommand>()).Next;
                for (int c = 0; c < Dim.Companies; c++)
                {
                    if (!next.CompaniesArr[c].Listed || !next.CompaniesArr[c].Active) continue;
                    checkedAny = true;
                    int last = (next.PriceHistHead[c] - 1 + Dim.RingLen) % Dim.RingLen;
                    Assert.Equal(next.PHat[c].Raw, next.PriceHistPrice[c * Dim.RingLen + last].Raw);
                }
                s = next;
            }
            Assert.True(checkedAny, "上場中の会社が 1 社も無く検査が空振りした");
        }
    }
}

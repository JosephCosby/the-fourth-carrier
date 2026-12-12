using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class KI292InterestPinTests
    {
        private readonly ITestOutputHelper _o;
        public KI292InterestPinTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260819;

        private static int FirstActiveAi(WorldState s)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (c != AuctionValuation.PlayerSlot && s.CompaniesArr[c].Active) return c;
            throw new InvalidOperationException("Active な AI が 1 社も無い —— 前提が崩れている");
        }

        /// <summary>
        /// `MacroRates.SpreadBps` と同一式（`rf_t + spread_t` の `spread_t` 側）を、格付だけ
        /// 引数で明示的に固定して計算する（本クラス doc「何を固定するか」参照。`MacroRates.MulDiv`
        /// は internal で `Carrier.Tests` から呼べないため `DivRound` で同型に組み直す——新しい
        /// 丸め規約は発明しない）。
        /// </summary>
        private static long SpreadBpsForRating(MacroRates rates, Fx cFx, Rating forcedRating)
        {
            long cBps = EconParams.Clamp(EconParams.FxToBps(cFx), -EconParams.CClampBps, EconParams.CClampBps);
            long baseS = EconParams.SpreadByRatingBps(forcedRating);
            long neg = cBps < 0 ? -cBps : 0;
            long negAdj = DivRound.NarrowToInt64(
                DivRound.Div((Int128)neg * EconParams.PhiSNum, (Int128)EconParams.PhiSDen, Rounding.Nearest),
                "test.KI292.phiS");
            return EconParams.Clamp(baseS + negAdj, EconParams.SpreadMinBps, EconParams.SpreadMaxBps);
        }

        [Fact]
        public void OneTick_Ai1InterestMa4_MatchesRatingDependentFormula()
        {
            WorldState s0 = NewGameWorld.Create(Seed, Difficulty.Standard);
            NewGameWorld.ApplyScenario(s0, ScenarioPreset.Standard);
            int ai1 = FirstActiveAi(s0);
            _o.WriteLine($"最初の Active AI スロット = {ai1}");

            Assert.Equal(Rating.BB, s0.RatingArr[ai1]);

            Money debt0 = s0.Debt[ai1];
            _o.WriteLine($"debt0(AI スロット {ai1}) = {debt0.Raw}");

            TickResult res = Tick.Run(s0, new List<ICommand>());
            WorldState s1 = res.Next;

            MacroRates rates = MacroRates.Compute(s1);
            long spread = SpreadBpsForRating(rates, s1.C, Rating.BB);
            long rb = rates.RfBps + spread;
            _o.WriteLine($"rf={rates.RfBps} spread(rating=BB固定)={spread} rb={rb}");

            Money expected = Round.Ceil(debt0, rb, 10_000 * EconParams.TicksPerYear);

            int slot = ai1 * Dim.InterestMa4Len + 0;   // 本クラス doc「スロット添字について」参照
            Money actual = s1.InterestMa4[slot];
            _o.WriteLine($"expected={expected.Raw} actual={actual.Raw}");

            Assert.Equal(expected, actual);

            long spreadAaa = SpreadBpsForRating(rates, s1.C, Rating.AAA);
            long rbAaa = rates.RfBps + spreadAaa;
            Money expectedIfRatingStuckAtAaa = Round.Ceil(debt0, rbAaa, 10_000 * EconParams.TicksPerYear);
            _o.WriteLine($"陽性対照: spread(AAA固定)={spreadAaa} rbAaa={rbAaa} "
                       + $"expectedIfStuckAtAaa={expectedIfRatingStuckAtAaa.Raw}");
            Assert.NotEqual(expectedIfRatingStuckAtAaa, actual);
        }
    }
}

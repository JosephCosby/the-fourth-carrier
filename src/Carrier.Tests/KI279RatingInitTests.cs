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
    public class KI279RatingInitTests
    {
        private readonly ITestOutputHelper _o;
        public KI279RatingInitTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260819;

        public static IEnumerable<object[]> AllScenarios()
        {
            foreach (ScenarioPreset preset in Enum.GetValues<ScenarioPreset>())
                yield return new object[] { preset };
        }

        [Theory]
        [MemberData(nameof(AllScenarios))]
        public void Create_ThenApplyScenario_RatingArrMatchesCompute_ForEveryActiveCompany(ScenarioPreset preset)
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            NewGameWorld.ApplyScenario(s, preset);

            int playerChecked = 0, aiChecked = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Rating expected = CreditRating.Compute(s, c);
                Assert.True(expected == s.RatingArr[c],
                    $"[{preset}] 会社 {c}: RatingArr={s.RatingArr[c]} だが Compute()={expected}"
                    + " —— 初期格付が式と不整合（KI-279 再発）");
                if (c == AuctionValuation.PlayerSlot) playerChecked++; else aiChecked++;
                _o.WriteLine($"[{preset}] 会社 {c}: rating={s.RatingArr[c]}");
            }
            Assert.True(playerChecked == 1 && aiChecked > 0,
                $"プレイヤー・AI の両方を検査できていない —— 検査が空虚になっている"
                + $"（playerChecked={playerChecked}・aiChecked={aiChecked}）");
        }

        [Theory]
        [MemberData(nameof(AllScenarios))]
        public void Create_ThenApplyScenario_InitialRatingLevels_MatchTheDocumentedValues(ScenarioPreset preset)
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);
            NewGameWorld.ApplyScenario(s, preset);

            int playerChecked = 0, aiChecked = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                // economy.md §6.2。プレイヤー: 無借金（財務 Minimal）だが加入者も売上も無く事業 Vulnerable → B+ → B。
                // AI 各社: シェア 20〜35%・売上の履歴なしで事業 Fair、D/(D+E)=0.5（§2.5）で財務は Intermediate〜Significant → BB。
                bool isPlayer = c == AuctionValuation.PlayerSlot;
                Rating expected = isPlayer ? Rating.B : Rating.BB;
                Assert.True(expected == s.RatingArr[c],
                    $"[{preset}] 会社 {c}: RatingArr={s.RatingArr[c]} だが期待値={expected}"
                    + " —— 初期格付の水準が正本の閾値と不整合（KI-279/KI-292 再発）");
                if (isPlayer) playerChecked++; else aiChecked++;
            }
            Assert.True(playerChecked == 1 && aiChecked > 0,
                $"プレイヤー・AI の両方を検査できていない —— 検査が空虚になっている"
                + $"（playerChecked={playerChecked}・aiChecked={aiChecked}）");
        }

        [Fact]
        public void NoCommands_TickZeroToOne_PlayerRatingIsUnchanged()
        {
            WorldState s0 = NewGameWorld.Create(Seed, Difficulty.Standard);
            Rating before = s0.RatingArr[0];

            TickResult res = Tick.Run(s0, new List<ICommand>());
            Rating after = res.Next.RatingArr[0];

            _o.WriteLine($"t=0 rating={before}・t=1 rating={after}");
            Assert.Equal(before, after);
        }
    }
}

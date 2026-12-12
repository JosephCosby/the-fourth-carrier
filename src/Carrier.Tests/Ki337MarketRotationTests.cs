using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class Ki337MarketRotationTests
    {
        private readonly ITestOutputHelper _out;
        public Ki337MarketRotationTests(ITestOutputHelper o) { _out = o; }

        private const int Ticks = 40;

        /// <summary>新規ゲームを <see cref="Ticks"/> ティック進め、その時点で存在する
        /// 全ての小粒事象（確定済み `MinorEventLog` ＋ 繰り延べ中 `DeferredEvents`）を
        /// `Id` で重複排除し、(RaisedTick, Kind, Variant, Market) の列として返す
        /// （並び順は RaisedTick 昇順・同点は Id 昇順で安定させる）。</summary>
        private static List<(int Tick, MinorEventKind Kind, int Variant, int Market)> RunAndObserve(long seed)
        {
            WorldState s = NewGameWorld.Create(seed, Difficulty.Standard);
            for (int t = 0; t < Ticks; t++)
                s = Tick.Run(s, System.Array.Empty<ICommand>()).Next;

            var byId = new Dictionary<int, MinorEvent>();
            foreach (MinorEvent e in s.MinorEventLog) byId[e.Id.Value] = e;
            foreach (MinorEvent e in s.DeferredEvents) if (!byId.ContainsKey(e.Id.Value)) byId[e.Id.Value] = e;

            return byId.Values
                .OrderBy(e => e.RaisedTick.Value)
                .ThenBy(e => e.Id.Value)
                .Select(e => (e.RaisedTick.Value, e.Kind, e.Variant, e.Target.Value))
                .ToList();
        }

        [Fact]
        public void OverFortyTicks_NewGame_EventsOccurInAtLeastTwoDistinctMarkets()
        {
            var observed = RunAndObserve(seed: 12345);

            var byMarket = observed.GroupBy(o => o.Market)
                .ToDictionary(g => g.Key, g => g.Count());
            int distinctMarkets = byMarket.Count;

            // done_when: マーケット別件数を報告に残す（PASS/FAIL いずれでもテスト出力に残す）。
            string dist = string.Join(", ", byMarket.OrderBy(kv => kv.Key).Select(kv => $"m{kv.Key}={kv.Value}"));
            _out.WriteLine($"[KI-337] 40 ティック分布（seed=12345）: {dist}");
            foreach (var o in observed) _out.WriteLine($"  tick={o.Tick} kind={o.Kind} variant={o.Variant} market={o.Market}");

            Assert.True(distinctMarkets >= 2,
                $"輪番是正後も発生マーケットが {distinctMarkets} 種のみ（分布: {dist}）");
        }

        [Fact]
        public void SameSeed_ProducesIdenticalEventSequence()
        {
            var first = RunAndObserve(seed: 777);
            var second = RunAndObserve(seed: 777);
            Assert.Equal(first, second);
        }

        [Fact]
        public void EachTick_GeneratesOneToThreeNewEvents()
        {
            // 毎ティックの確率判定で 1〜3 件（`docs/core/game-design.md` §11.3 規則 1・2）。
            var observed = RunAndObserve(seed: 999);
            var perTick = observed.GroupBy(o => o.Tick).ToDictionary(g => g.Key, g => g.Count());
            for (int t = 0; t < Ticks; t++)
            {
                Assert.True(perTick.TryGetValue(t, out int n), $"tick={t} に事象が 1 件も無い");
                Assert.InRange(n, 1, 3);
            }
            Assert.True(perTick.Values.Distinct().Count() >= 2, "件数が毎ティック同じ");
        }
    }
}

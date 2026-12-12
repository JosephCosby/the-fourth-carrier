using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M6NewGameWorldTests
    {
        private readonly ITestOutputHelper _o;
        public M6NewGameWorldTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260819;

        [Fact]
        public void M6_14_PlaceCapexIsAccepted_FromTheShippedPath_AndRejectedInTheOldSandbox()
        {
            var player = new EntityId(1);
            // CORE の満被覆の 1/10 —— **初期現金 6.00×10^10 の範囲に収まる額**を選ぶ
            // （`docs/core/balance-sheet.md` §2.7 の初期資本で買える物理量であることが要点）。
            var amount = new Money(NetworkPhysics.CoverageDenominatorRaw(0) / 10);

            WorldState w0 = NewGameWorld.Create(Seed, Difficulty.Standard);
            var cmds = new List<ICommand> { new PlaceCapex(player, 0, 0, amount) };
            TickResult res = Tick.Run(w0, cmds);
            _o.WriteLine($"[出荷世界] 棄却 {res.Rejected.Count} 件・事象 {res.Events.Count} 件");
            foreach (Rejection r in res.Rejected)
                _o.WriteLine($"    棄却理由: {r.Reason} —— {r.Detail}");
            // ★★**本検査の主張**★★ —— 棄却が 0 件（＝ 受理された）
            Assert.True(res.Rejected.Count == 0,
                "出荷経路の新規ゲームで `PlaceCapex` が棄却された: "
                + string.Join(" / ", System.Linq.Enumerable.Select(res.Rejected,
                    (Rejection r) => r.Reason + ":" + r.Detail)));
            Assert.True(res.Next.CapexOrders.Count > 0,
                "棄却は 0 件だが発注列が空 —— **黙殺**されている（`D2-58` が禁じた形）");

            TickResult sb = Tick.Run(WorldState.CreateMinimal(Seed),
                new List<ICommand> { new PlaceCapex(player, 0, 0, amount) });
            _o.WriteLine($"[旧・砂場] 棄却 {sb.Rejected.Count} 件・発注列 {sb.Next.CapexOrders.Count} 件");
            foreach (Rejection r in sb.Rejected)
                _o.WriteLine($"    棄却理由: {r.Reason} —— {r.Detail}");

            Assert.True(sb.Next.CapexOrders.Count == 0,
                "**対照が成立していない** —— 砂場でも `PlaceCapex` が通った。"
                + "本検査は『較正済みの世界だから通る』を主張できていない");
        }

        [Fact]
        public void M6_14_TheShippedWorldCarriesTheCalibratedNumbers()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);

            // §2.7 プレイヤー
            Assert.Equal(NewGameWorld.InitialCash, s.Cash[0].Raw);
            Assert.Equal(0L, s.Debt[0].Raw);
            Assert.Equal(NewGameWorld.InitialCreditLine, s.Undrawn[0].Raw);
            Assert.Equal(NewGameWorld.InitialEquity, s.EquityPaid[0].Raw);
            Assert.Equal(Regime.IND, s.Regime);
            Assert.Equal(NewGameWorld.Pool0, s.Pool.Raw);

            // §2.7 プレイヤーの加入者は 0・免許は CORE 1 枚（マイルストーンつき）
            long playerSubs = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                playerSubs += s.SubN[WorldState.IdxCMS(0, m, seg)];
            Assert.Equal(0L, playerSubs);

            int playerLicenses = 0, withMilestone = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
                if (s.Licenses[i].Holder == new EntityId(1))
                {
                    playerLicenses++;
                    if (s.Licenses[i].Milestones is { Length: > 0 }) withMilestone++;
                }
            Assert.Equal(1, playerLicenses);
            Assert.Equal(1, withMilestone);

            long aiSubs = 0;
            for (int c = 1; c < Dim.Companies; c++)
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                aiSubs += s.SubN[WorldState.IdxCMS(c, m, seg)];
            Assert.Equal(9_000_000L, aiSubs);

            long demand = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                demand += s.N[WorldState.IdxMS(m, seg)];
            Assert.Equal(NewGameWorld.NationalDemand, demand);

            // §2.5 上場 3 社・12,000,000 株
            int listed = 0;
            for (int c = 0; c < Dim.Companies; c++) if (s.CompaniesArr[c].Listed) listed++;
            Assert.Equal(3, listed);
            foreach (int c in NewGameWorld.InitialAiSlots(Seed))
                Assert.Equal(NewGameWorld.AiListedShares, s.S[c]);

            _o.WriteLine($"[`M6-14`] 出荷経路の新規ゲーム: 現金 {s.Cash[0].Raw}・枠 {s.Undrawn[0].Raw}"
                       + $"・AI 加入者 {aiSubs}・需要 {demand}・免許 {s.Licenses.Count} 枚・Pool {s.Pool.Raw}");
        }

        [Fact]
        public void D2_60_GenerationStateIsPopulated_AndObservableThroughUsedEquipmentValue()
        {
            WorldState s = NewGameWorld.Create(Seed, Difficulty.Standard);

            Assert.Equal(0, s.CurrentGen);                                  // #22（初代 ＝ 配列添字 0）
            Assert.Equal(Fx.OneRaw, s.GenPerf[0].Raw);                      // perf_1 = 1.00
            Assert.Equal(NetworkPhysics.CNewG0, s.GenCapex[0].Raw);         // capex_1 = C_new(G_0)

            for (int g = 1; g < Dim.Gens; g++)
            {
                // ① FR-207: 性能は世代間で狭義単調増加
                Assert.True(s.GenPerf[g].Raw > s.GenPerf[g - 1].Raw,
                    $"gen_perf[{g}]({s.GenPerf[g].Raw}) ≤ gen_perf[{g - 1}]({s.GenPerf[g - 1].Raw}) —— FR-207 違反");
                // ② FR-206: 単価も狭義単調増加（v_G ≥ 0.20 ＞ 0）
                Assert.True(s.GenCapex[g].Raw > s.GenCapex[g - 1].Raw,
                    $"gen_capex[{g}] が前世代以下 —— FR-206 違反");
                // 域の検査（一様(0.35,0.75) と 一様(0.20,0.55) の内側にあること）
                long uBp = (s.GenPerf[g].Raw - s.GenPerf[g - 1].Raw) * 10_000 / s.GenPerf[g - 1].Raw;
                long vBp = (s.GenCapex[g].Raw - s.GenCapex[g - 1].Raw) * 10_000 / s.GenCapex[g - 1].Raw;
                Assert.InRange(uBp, 3_500, 7_500);
                Assert.InRange(vBp, 2_000, 5_500);
                _o.WriteLine($"  G{g + 1}: perf {s.GenPerf[g].Raw} (u={uBp} bp)"
                           + $"・capex {s.GenCapex[g].Raw} (v={vBp} bp)");
            }

            // ③ **`#22 current_gen` に読み手があること**（`#25`／`#26` ではない。上記の訂正を参照）——
            //    `UsedEquipmentValue` は `k = CurrentGen − gen` で `φ_gen(k)` を引く。
            //    **`CurrentGen = 0` の世界では、初代の設備は割引されない**（`k = 0` ⇒ 100%）。
            //    **`CurrentGen` を 1 つ進めた世界では同じ設備が 55% に落ちる** ——
            //    これが「世代交代で旧世代設備が陳腐化する」（FR-204）の実体である。
            var book = new Money(1_000_000_000);
            long vNow = BusinessEconomy.UsedEquipmentValue(s, book, 0).Raw;
            WorldState advanced = s.Clone();
            advanced.CurrentGen = 1;
            long vOld = BusinessEconomy.UsedEquipmentValue(advanced, book, 0).Raw;
            _o.WriteLine($"  中古評価（簿価 {book.Raw} の初代設備）: CurrentGen=0 で {vNow}"
                       + $" / CurrentGen=1 で {vOld}");
            Assert.Equal(book.Raw, vNow);                       // 新品は割引されない（k = 0）
            Assert.Equal(book.Raw * 55 / 100, vOld);            // 1 世代遅れは φ_gen(1) = 0.55

            // ④ 決定論（同じ種 → 同じ値）
            WorldState t = NewGameWorld.Create(Seed, Difficulty.Standard);
            for (int g = 0; g < Dim.Gens; g++)
            {
                Assert.Equal(s.GenPerf[g].Raw, t.GenPerf[g].Raw);
                Assert.Equal(s.GenCapex[g].Raw, t.GenCapex[g].Raw);
            }
        }
    }
}

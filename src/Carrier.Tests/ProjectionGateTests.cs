using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Delegation;
using Carrier.Core.Economy;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Projection;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class ProjectionGateTests
    {
        private static string CoreDll => typeof(WorldState).Assembly.Location;

        private const string RngDraw = "Carrier.Core.Rng.Rng::Draw";
        private const string RngDrawBelow = "Carrier.Core.Rng.Rng::DrawBelow";

        /// <summary>設計裁定§1 ゲート2の拒否リスト（メンバ単位。型単位にしない——doc 参照）。</summary>
        private static readonly string[] AiDecisionDenylist =
        {
            "Carrier.Core.Economy.AiPricing::Apply",
            "Carrier.Core.Economy.AiEquipmentInvestment::Apply",
            "Carrier.Core.Economy.AiDividendReaction::Apply",
            "Carrier.Core.Ai.AiBidPolicy::Submit",
            "Carrier.Core.Politics.AuctionEngine::Step",
            "Carrier.Core.Politics.PoliticsStep::T6",
            "Carrier.Core.Politics.PoliticsStep::T8WithLobbyTick",
            "Carrier.Core.Politics.PoliticsStep::T8LobbyTick",
            "Carrier.Core.Law.LawModule::StepT6",
            "Carrier.Core.Law.LawModule::StepT8",
            "Carrier.Core.MinorEvents.MinorEventEngine::Generate",
            "Carrier.Core.Market.PriceFormation::StepT16",
            "Carrier.Core.Economy.BusinessEconomy::Macro",
            "Carrier.Core.TickPipeline.Tick::T12_AiBankruptcy",
        };

        // 競りの暦（不定期化）は第 index 回の決済ティックをシードと回の番号だけから鍵つきで引く純関数で、乱数の流れを進めない。
        // 投影の T0 が入札の受付の段を確かめるために今の回の暦を読むだけなので、ゲート1の中へは辿らない（answer-v8 の K2）
        private static readonly string[] Gate1Opaque =
        {
            "Carrier.Core.Model.TickIndex Carrier.Core.Politics.AuctionCalendar::NormalSettleTick(System.Int64,System.Int32)",
        };

        // ══════════════════════════════════════════════════════════════════
        // ゲート1: 到達閉包 —— Projection.Pipeline の各段は Rng に到達しない
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void Gate1_PipelineStages_NeverReachRng()
        {
            var offenders = new List<string>();
            for (int i = 0; i < Projection.Pipeline.Length; i++)
            {
                (string id, System.Delegate fn) = (Projection.Pipeline[i].Id, Projection.Pipeline[i].Fn);
                System.Reflection.MethodInfo mi = fn.Method;
                HashSet<string> reachable = IlScanner.ReachableMethods(
                    CoreDll, mi.DeclaringType!.FullName!, mi.Name, Gate1Opaque);
                Assert.True(reachable.Count > 0,
                    $"ゲート1非退化性違反: 段 {id}（{mi.DeclaringType!.FullName}::{mi.Name}）の到達閉包が空——" +
                    "根（起点メソッド）が見つかっていない可能性が高い（IlScanner.ReachableMethods 参照）。");
                foreach (string r in reachable)
                    if (r == RngDraw || r == RngDrawBelow)
                        offenders.Add($"{id} ({mi.DeclaringType!.FullName}::{mi.Name}) -> {r}");
            }
            Assert.True(offenders.Count == 0,
                "ゲート1違反（Rng へ到達する投影段）: " + string.Join("; ", offenders));
        }

        // ══════════════════════════════════════════════════════════════════
        // ゲート2: AI 決定の明示拒否リスト（メンバ単位）
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void Gate2_PipelineStages_NeverReachAiDecisionMembers()
        {
            var offenders = new List<string>();
            for (int i = 0; i < Projection.Pipeline.Length; i++)
            {
                (string id, System.Delegate fn) = (Projection.Pipeline[i].Id, Projection.Pipeline[i].Fn);
                System.Reflection.MethodInfo mi = fn.Method;
                HashSet<string> reachable = IlScanner.ReachableMethods(
                    CoreDll, mi.DeclaringType!.FullName!, mi.Name);
                Assert.True(reachable.Count > 0,
                    $"ゲート2非退化性違反: 段 {id}（{mi.DeclaringType!.FullName}::{mi.Name}）の到達閉包が空——" +
                    "根（起点メソッド）が見つかっていない可能性が高い（IlScanner.ReachableMethods 参照）。");
                foreach (string denied in AiDecisionDenylist)
                    if (reachable.Contains(denied))
                        offenders.Add($"{id} ({mi.DeclaringType!.FullName}::{mi.Name}) -> {denied}");
            }
            Assert.True(offenders.Count == 0,
                "ゲート2違反（AI決定メンバへ到達する投影段）: " + string.Join("; ", offenders));
        }

        // ══════════════════════════════════════════════════════════════════
        // ゲート3: 純度 —— Project の前後で s の正準バイト列が一致する
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void Gate3_Project_DoesNotMutateInput()
        {
            WorldState s = NewGameWorld.Create(20260905, Difficulty.Standard);
            byte[] before = Carrier.Persistence.Serializer.ToCanonicalBytes(s);

            var cmds = new List<ICommand> { new SetAdBudget(new EntityId(1), 400) };
            _ = Projection.Project(s, cmds, 2);

            byte[] after = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            Assert.Equal(before, after);
        }

        // ══════════════════════════════════════════════════════════════════
        // ゲート4: 複合体との結線 —— T1_ApplyCommands の IL が T1a/T1c を参照している
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void Gate4_T1ApplyCommands_ReferencesT1aAndT1c()
        {
            HashSet<string> refs = IlScanner.ReferencedMembers(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T1_ApplyCommands");
            Assert.Contains("Carrier.Core.TickPipeline.Tick::T1a_ApplyCommands", refs);
            Assert.Contains("Carrier.Core.TickPipeline.Tick::T1b_AiDividendReaction", refs);
            Assert.Contains("Carrier.Core.TickPipeline.Tick::T1c_DividendBookkeeping", refs);
            Assert.Contains("Carrier.Core.TickPipeline.Tick::T1d_AiPricingAndEquipmentInvestment", refs);
        }

        // ══════════════════════════════════════════════════════════════════
        // ゲート5: 陽性対照 —— 検査そのものが赤化できることを実証する
        // ══════════════════════════════════════════════════════════════════

        /// <summary>★陽性対照★ T3_Macro（偽パイプラインの代表）は Rng に到達する（ゲート1が赤化すること）。</summary>
        [Fact]
        public void PositiveControl_T3Macro_ReachesRng()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T3_Macro");
            Assert.Contains(RngDraw, reachable);
        }

        /// <summary>★陽性対照★ T1_ApplyCommands 複合体は AiPricing.Apply に到達する（ゲート2が赤化すること）。</summary>
        [Fact]
        public void PositiveControl_T1ApplyCommandsComposite_ReachesAiPricing()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T1_ApplyCommands");
            Assert.Contains("Carrier.Core.Economy.AiPricing::Apply", reachable);
        }

        [Fact]
        public void PositiveControl_ApplyLobbyCommands_ReachesRng()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.Politics.PoliticsStep", "ApplyLobbyCommands");
            Assert.Contains(RngDraw, reachable);
        }

        [Fact]
        public void PositiveControl_LobbyEngineStep_ReachesRng()
        {
            HashSet<string> reachableStep = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.Politics.LobbyEngine", "Step");
            Assert.Contains(RngDraw, reachableStep);

            HashSet<string> reachableT8LobbyTick = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.Politics.PoliticsStep", "T8LobbyTick");
            Assert.Contains(RngDraw, reachableT8LobbyTick);
        }

        [Fact]
        public void S9LobbySpend_NeverReachesLobbyEngineStepOrResolve()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.Projection.Projection", "S9_LobbySpend");
            Assert.DoesNotContain("Carrier.Core.Politics.LobbyEngine::Step", reachable);
            Assert.DoesNotContain("Carrier.Core.Politics.LobbyEngine::Resolve", reachable);
            Assert.DoesNotContain(RngDraw, reachable);
            Assert.DoesNotContain(RngDrawBelow, reachable);
        }

        [Fact]
        public void PositiveControl_Gate1StyleNonDegeneracyAssertion_FailsWhenRootMethodNotFound()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.DoesNotExist.NoSuchType", "NoSuchMethod");
            // 前提確認: 根未発見は本当に空集合を返す（そうでなければ以下は無内容）。
            Assert.Empty(reachable);

            Assert.Throws<Xunit.Sdk.TrueException>(() =>
                Assert.True(reachable.Count > 0, "Gate1/Gate2 と同型の非退化性主張"));
        }

        [Fact]
        public void ReachableMethods_IncludesConvexWalkClosureBody_ViaLdsfldIntoCctor()
        {
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T1a_ApplyCommands");
            Assert.Contains("Carrier.Core.Market.ImpactAmount::.ctor", reachable);
        }

        // ══════════════════════════════════════════════════════════════════
        // ゲート6: 忠実度 —— 漏洩を招く要因がゼロの構成で Tick.Run と Project が一致する
        // ══════════════════════════════════════════════════════════════════

        /// <summary>
        /// AI 全社 `Active=false`・無借金・国債なし・`t%4≠0`・非選挙・ロット無しの構成状態を作る。
        /// `t=1` を選ぶ：`t%4=1≠0`（T7bストライキ判定の年度境界を外す）・
        /// `ElectionEngine.IsElectionTick(1,…)=false`（`FirstElectionTick=19`）・
        /// `t mod 20 = 1`（`AUC-3` の入札位相 18 でもブラックアウト位相帯でもない）。
        /// internal — `Ki207LobbyProjectionTests` が同一の「漏洩要因ゼロ」構成を再利用する。
        /// </summary>
        internal static WorldState BuildFidelityFixture()
        {
            WorldState s = NewGameWorld.Create(20260905, Difficulty.Standard);
            s.Tick = new TickIndex(1);
            s.Phase = new Phase(1);

            // **新規ゲームのプレイヤーは加入者0のまま**（`NewGameWorld.Create` は AI にしか
            // 初期加入者を配らない）——それでは収入・人件費・広告費・税がすべて 0 のまま動かず、
            // 「一致する」ことに内容が無くなる（非退化性チェックが検出する）。
            // AI（会社1）の初期配分を写して、プレイヤーにも実際に動く経済状態を与える。
            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
                s.SubN[WorldState.IdxCMS(0, m, seg)] = s.SubN[WorldState.IdxCMS(1, m, seg)];

            for (int c = 0; c < Dim.Companies; c++)
            {
                s.Debt[c] = Money.Zero;
                s.Bonds[c].Clear();
                if (c == 0) continue;   // c=0 はプレイヤー。Active はそのまま。
                Company co = s.CompaniesArr[c];
                co.Active = false;
                s.CompaniesArr[c] = co;
            }
            s.ActiveLots.Clear();
            return s;
        }

        [Fact]
        public void Gate6_Fidelity_MatchesRealTickUnderNoLeakageConditions()
        {
            WorldState s = BuildFidelityFixture();
            int player = IpoWiring.PlayerSlotOf(s);

            Money before = s.Cash[player];
            TickResult real = Tick.Run(s, Array.Empty<ICommand>());
            ProjectionResult projected = Projection.Project(s, Array.Empty<ICommand>(), 1);

            // 非退化性: 1ティックで実際に現金が動くこと（そうでなければ一致は無内容になる）。
            Assert.NotEqual(before.Raw, real.Next.Cash[player].Raw);
            Assert.Equal(real.Next.Cash[player].Raw, projected.States[0].Cash[player].Raw);
        }

        /// <summary>
        /// ★陽性対照（対）★ 上のゲート6を無条件に緑にする検査ではないことを示す ——
        /// 負債を持つプレイヤーを作ると、実 `Tick.Run` と `Project` の `Cash[0]` が乖離する
        /// 具体例が少なくとも1つ存在することを実証する。
        ///
        /// **原因は `T12_AiBankruptcy` ではない**（この構成は AI 全社 `Active=false` であり
        /// `T12` はプレイヤーには作用しない）。実際の原因は `Projection.KnownFidelityGaps` の
        /// (4): 投影は `T3_Macro`（`s.C`／`s.Pi`／`s.Z` の AR(2) 更新）を除外するため、
        /// `T10_Funding` の `Economy.MacroRates.Compute(s)` が読む3値が投影開始時点のまま
        /// 据え置かれる。無借金だと金利差が 0 に掛かって消えるため、本テストは意図的に
        /// 負債を持たせて `InterestExpense` の乖離を顕在化させる（`Projection.cs` の
        /// `KnownFidelityGaps` doc 参照）。
        /// </summary>
        [Fact]
        public void PositiveControl_Fidelity_DivergesWhenDebtIntroduced()
        {
            WorldState s = BuildFidelityFixture();
            int player = IpoWiring.PlayerSlotOf(s);

            // プレイヤーへ負債を持たせる（`T10_Funding` の利払いに金利差を反映させるため）。
            s.Debt[player] = s.Cash[player] * 100 + new Money(1_000_000_00L);
            s.Cash[player] = new Money(-1);

            TickResult real = Tick.Run(s, Array.Empty<ICommand>());
            ProjectionResult projected = Projection.Project(s, Array.Empty<ICommand>(), 1);

            Assert.NotEqual(real.Next.Cash[player].Raw, projected.States[0].Cash[player].Raw);
        }

        [Fact]
        public void Gate6b_Fidelity_MatchesRealTick_WhenDelegationPlanIsNonEmpty()
        {
            WorldState s = BuildFidelityFixture();
            int player = IpoWiring.PlayerSlotOf(s);
            s.AdBudget[player] = new Money(200);
            s.DelegationOn[2] = true;

            IReadOnlyList<DelegationAction> plan = Delegation.Plan(s);
            Assert.NotEmpty(plan);

            var cmds = new List<ICommand>(plan.Count);
            for (int i = 0; i < plan.Count; i++) cmds.Add(plan[i].Command);

            TickResult real = Tick.Run(s, cmds);
            ProjectionResult projected = Projection.Project(s, Array.Empty<ICommand>(), 1);

            // 非退化性（強化）: 通常のティックでも現金は動く（opex・収入等）ため、
            // 「現金が動いた」だけでは委任コマンド自体が効いたことの証拠にならない。
            // 委任コマンド無しの `Tick.Run` と比べて結果が異なることまで確かめる。
            TickResult withoutPlan = Tick.Run(s, Array.Empty<ICommand>());
            Assert.NotEqual(withoutPlan.Next.Cash[player].Raw, real.Next.Cash[player].Raw);

            Assert.Equal(real.Next.Cash[player].Raw, projected.States[0].Cash[player].Raw);
        }

        [Fact]
        public void KnownFidelityGaps_MechanicallyIncludes_T16PriceHoldover()
        {
            Assert.Contains("T16", Projection.KnownFidelityGaps);
            Assert.Contains("PHat", Projection.KnownFidelityGaps);
        }

        // ══════════════════════════════════════════════════════════════════
        // 前提の主張: MaxHorizon <= NewGameWorld.LAnn（設計裁定§1・Projection.cs の doc 参照）
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void MaxHorizon_DoesNotExceed_GenerationAnnounceLeadTime()
        {
            Assert.True(Projection.MaxHorizon <= NewGameWorld.LAnn,
                $"Projection.MaxHorizon={Projection.MaxHorizon} が NewGameWorld.LAnn={NewGameWorld.LAnn} を超えている——" +
                "投影ホライズン内で「投影開始時点で未告知の世代切替」が起こりうる前提が崩れる。");
        }

        [Fact]
        public void ReachableMethods_FollowsLdftn_IntoClosureBackingMethods_ThatReferencedMembersMisses()
        {
            HashSet<string> direct = IlScanner.ReferencedMembers(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T1a_ApplyCommands");
            HashSet<string> reachable = IlScanner.ReachableMethods(
                CoreDll, "Carrier.Core.TickPipeline.Tick", "T1a_ApplyCommands");

            bool DirectHasClosure(string needle)
            {
                foreach (string r in direct) if (r.Contains(needle, StringComparison.Ordinal)) return true;
                return false;
            }
            bool ReachableHasClosure(string needle)
            {
                foreach (string r in reachable) if (r.Contains(needle, StringComparison.Ordinal)) return true;
                return false;
            }

            Assert.False(DirectHasClosure("<QuoteIssue>b__"),
                "前提が崩れている: ReferencedMembers が QuoteIssue のクロージャを直接含んでいる（非推移的のはず）。");
            Assert.False(DirectHasClosure("<QuoteBuyback>b__"),
                "前提が崩れている: ReferencedMembers が QuoteBuyback のクロージャを直接含んでいる（非推移的のはず）。");
            Assert.True(ReachableHasClosure("<QuoteIssue>b__"),
                "ReachableMethods が QuoteIssue のクロージャ(Ldftn 経由)へ到達していない。");
            Assert.True(ReachableHasClosure("<QuoteBuyback>b__"),
                "ReachableMethods が QuoteBuyback のクロージャ(Ldftn 経由)へ到達していない。");
        }

        // ══════════════════════════════════════════════════════════════════
        // Sensitivity のスモークテスト（実際に実行して結果が返ることを確認する）
        // ══════════════════════════════════════════════════════════════════
        [Fact]
        public void Sensitivity_Analyze_RunsAndReturnsSortedBoundedResults()
        {
            WorldState s = BuildFidelityFixture();

            // L1〜L3 のみ（キュー無し）。
            IReadOnlyList<SensitivityResult> baseline = Sensitivity.Analyze(s, Array.Empty<ICommand>(), 1);
            Assert.Equal(3, baseline.Count);   // Price/AdBudget/WageIndex の3本のみ。

            // L4+ ありのケース（掃引対象コマンドを1つキューに積む）。
            var withCapex = new List<ICommand> { new PlaceCapex(new EntityId(1), 0, 0, new Money(1_000_00L)) };
            IReadOnlyList<SensitivityResult> withCommand = Sensitivity.Analyze(s, withCapex, 1);
            Assert.Equal(4, withCommand.Count);   // L1〜L3 ＋ PlaceCapex 用の1本。

            // |Δ| 降順 ＋ レバーIDのタイブレークで全順序になっていること（不安定ソートでも一意）。
            for (int i = 1; i < withCommand.Count; i++)
            {
                long prevAbs = Math.Abs(withCommand[i - 1].AbsDelta.Raw);
                long curAbs = Math.Abs(withCommand[i].AbsDelta.Raw);
                Assert.True(prevAbs > curAbs ||
                            (prevAbs == curAbs && withCommand[i - 1].Lever.Id < withCommand[i].Lever.Id),
                    $"ソート順が不正: index {i - 1}->{i}");
            }

            // Bound が全レバー種別で例外を投げないこと（L4+ は withCommand のキューを渡す）。
            _ = Sensitivity.Bound(s, Array.Empty<ICommand>(), new Lever(1, LeverKind.Price, -1));
            _ = Sensitivity.Bound(s, Array.Empty<ICommand>(), new Lever(2, LeverKind.AdBudget, -1));
            _ = Sensitivity.Bound(s, Array.Empty<ICommand>(), new Lever(3, LeverKind.WageIndex, -1));
            _ = Sensitivity.Bound(s, withCapex, new Lever(4, LeverKind.QueuedCommand, 0));
        }

        [Fact]
        public void Bound_Price_SkipsMarketsWithNoReferenceArpuBasis()
        {
            WorldState s = NewGameWorld.Create(20260905, Difficulty.Standard);
            const int market0 = 0;
            int regSeg = Carrier.Core.Law.PriceCapRules.RegulatedSegment;

            for (int c = 0; c < Dim.Companies; c++)
                s.SubN[WorldState.IdxCMS(c, market0, regSeg)] = 0;

            // 前提確認: 市場0の規制対象セグメントは基準が定義できない状態になっている。
            Assert.Equal(0L, Carrier.Core.Law.PriceCapRules.ReferenceArpu(s, market0, regSeg).Raw);

            SensitivityBound bound = Sensitivity.Bound(s, Array.Empty<ICommand>(), new Lever(1, LeverKind.Price, -1));

            // 非退化性: 他の市場の少なくとも1つに基準があること（そうでなければ以下の主張が
            // 無内容になる）。`NewGameWorld.Create` は AI に初期加入者を配るため通常は真——
            // 崩れたらこのテスト自体を市場選択から見直す必要がある、という前提を明示する。
            bool anyOtherMarketHasBasis = false;
            for (int m = 0; m < Dim.Markets; m++)
            {
                if (m == market0) continue;
                if (Carrier.Core.Law.PriceCapRules.ReferenceArpu(s, m, regSeg).Raw > 0) anyOtherMarketHasBasis = true;
            }
            Assert.True(anyOtherMarketHasBasis,
                "前提が崩れている: 市場0以外に基準ARPUを持つ市場が無く、本テストが無内容になる。");

            // 他の市場に基準があるので Upper はその最小値のはずで、0 にはならない
            // （0 になるのは「市場0の擬似上限0」を拾ってしまったバグの再現）。
            Assert.True(bound.HasUpper);
            Assert.True(bound.Upper > 0,
                "市場0（基準なし）が Upper=0 として紛れ込んでいる——ReferenceArpu<=0 の市場を読み飛ばせていない。");
        }
    }
}

using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M2DemandChainTests
    {
        private readonly ITestOutputHelper _o;
        public M2DemandChainTests(ITestOutputHelper o) { _o = o; }

        private const long Seed = 20260819L;
        private const long NPerCell = 1_000_000;      // N_{m,seg}（全マーケット同一）
        private const long StartSubs = 50_000;        // 初期加入者（全社・全セル同一）
        private const int Player = 0;

        /// <summary>
        /// 交絡を潰した世界。設備は 0 で作り、各検査が置く。
        /// **`docs/core/balance-sheet.md` の較正値には触れていない**（規模だけを揃えた検査用の世界である）。
        /// </summary>
        private static WorldState Level(long seed = Seed)
        {
            var s = new WorldState
            {
                MasterSeed = seed,
                Tick = new TickIndex(1),
                Phase = new Phase(0),
                Difficulty = Difficulty.Standard,
                Regime = Regime.IND,
                Stage = Stage.Growth,
                NextEntityId = 1,
                CurrentGen = 0,                        // 初代。`genmix` の分母 = perf_0 = 1.00
            };
            NewGameWorld.InitGenerations(s, seed);

            for (int c = 0; c < Dim.Companies; c++)
            {
                s.CompaniesArr[c] = new Company
                {
                    Id = new EntityId(c + 1),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Active = c < 3,                    // プレイヤー ＋ AI 2 社
                    EntryTick = new TickIndex(0),
                };
                s.AdBudget[c] = new Money(BusinessEconomy.AdBudgetDefaultBps);
            }
            s.NextEntityId = Dim.Companies + 1;

            for (int m = 0; m < Dim.Markets; m++)
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                s.N[WorldState.IdxMS(m, seg)] = NPerCell;
                for (int c = 0; c < Dim.Companies; c++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    s.SubN[k] = s.CompaniesArr[c].Active ? StartSubs : 0;
                    s.P[k] = new Money(EconParams.ArpuBase);
                }
            }
            s.WageIndex = Fx.One;
            return s;
        }

        /// <summary>設備を置く（世代 0）。`Equip` は簿価［CU］であり `cov` の分子そのもの。</summary>
        private static void Place(WorldState s, int c, int m, long cu)
        {
            int k = WorldState.IdxCMG(c, m, 0);
            s.Equip[k] = new Money(cu);
            s.Stations[k] = new Money(cu);   // 局の物量（r6）
            s.EquipCost[k] = new Money(cu);
        }

        private static void RefreshCoverage(WorldState s) => NetworkPhysics.RefreshCoverage(s);

        // 1 ティックの純増は区分の人口の 0.8pt（流出＋0.8pt）で頭打ち（economy.md §4.3・λ_in の行）なので、1 ティックでは料金や被覆の差が上限に隠れる。
        // 差が出る向きを測るため、上限に当たらない釣り合いの近くまで回す（100 ティック。上限を 2.0pt→0.8pt に下げて 40 ティックでは両方が上限のまま・20261210-5ecd0448）
        private const int SettleTicks = 100;
        private static void Settle(WorldState s) => Settle(s, QualityIndex.DefaultWeights);
        private static void Settle(WorldState s, in QualityWeights w)
        {
            for (int t = 0; t < SettleTicks; t++) SubscriberChoice.Step(s, in w);
        }

        private static long Subs(WorldState s, int c, int m)
        {
            long n = 0;
            for (int seg = 0; seg < Dim.Segments; seg++) n += s.SubN[WorldState.IdxCMS(c, m, seg)];
            return n;
        }

        // ══════════════════════════════════════════════════════════════════════════
        // 対照 1 —— 被覆の高いマーケットのほうが加入者が多く増える
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **`VALE`(m=4) と `FARN`(m=5) は `area_m` が同じ 8,000 km²**（`docs/core/balance-sheet.md` §1.10 の表）。
        /// ∴ **同じ 2 市場に<u>違う額</u>を置けば、差は被覆だけになる。**
        /// **被覆の高いほうが加入者を多く増やすこと**を測る（方向と大小関係。「変化した」ではない）。
        /// </summary>
        [Fact]
        public void HigherCoverageMarket_GainsMoreSubscribers_ThanTheLowerOne()
        {
            const int Vale = 4, Farn = 5;
            Assert.Equal(NetworkPhysics.AreaOf(Vale), NetworkPhysics.AreaOf(Farn));   // 交絡が無いことの確認

            var s = Level();
            long dV = NetworkPhysics.CoverageDenominatorRaw(Vale);
            Place(s, Player, Vale, dV * 60 / 100);      // cov ≈ 0.60
            Place(s, Player, Farn, dV * 15 / 100);      // cov ≈ 0.15
            RefreshCoverage(s);

            long covV = s.Cov[WorldState.IdxCM(Player, Vale)].Raw;
            long covF = s.Cov[WorldState.IdxCM(Player, Farn)].Raw;
            Assert.True(covV > covF, "前提が崩れている: VALE の被覆が FARN 以下");

            long beforeV = Subs(s, Player, Vale), beforeF = Subs(s, Player, Farn);
            Settle(s);   // 1 ティックでは両方が純増の上限 0.8pt に当たって差が出ない（20261210-5ecd0448）
            long gainV = Subs(s, Player, Vale) - beforeV;
            long gainF = Subs(s, Player, Farn) - beforeF;

            _o.WriteLine($"cov VALE={covV * 10000 / Fx.OneRaw}bp FARN={covF * 10000 / Fx.OneRaw}bp");
            _o.WriteLine($"純増 VALE={gainV} FARN={gainF}");

            Assert.True(gainV > gainF,
                $"被覆の高い VALE の純増 {gainV} が FARN の純増 {gainF} を上回っていない —— "
                + "被覆が加入者選択に届いていない（PT-18 の再発）");
        }

        [Fact]
        public void FiringProof_ZeroingTheCoverageWeightInQ_ShrinksTheEffect()
        {
            const int Vale = 4, Farn = 5;

            long GapUnder(in QualityWeights w)
            {
                var s = Level();
                long d = NetworkPhysics.CoverageDenominatorRaw(Vale);
                Place(s, Player, Vale, d * 60 / 100);
                Place(s, Player, Farn, d * 15 / 100);
                RefreshCoverage(s);
                long bV = Subs(s, Player, Vale), bF = Subs(s, Player, Farn);
                Settle(s, in w);
                return (Subs(s, Player, Vale) - bV) - (Subs(s, Player, Farn) - bF);
            }

            long withCov = GapUnder(QualityIndex.DefaultWeights);
            long noCov = GapUnder(new QualityWeights(0, QualityIndex.WHeadNum, QualityIndex.WGenNum,
                                                     QualityIndex.WDen));

            _o.WriteLine($"純増差（VALE − FARN）: w_c=0.40 で {withCov} ／ w_c=0 で {noCov}");
            Assert.True(withCov > noCov,
                $"`Q` の cov 項を 0 にしても効果が縮まなかった（{withCov} vs {noCov}）—— "
                + "`w_c·cov` が加入者選択に効いていない");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // 対照 2 —— 同額投資なら area_m の小さいマーケットのほうが被覆も加入者も伸びる
        // ══════════════════════════════════════════════════════════════════════════

        [Fact]
        public void SameSpend_SmallerAreaMarket_BuysMoreCoverage_AndMoreSubscribers()
        {
            const int Core = 0, Farn = 5;
            var s = Level();
            long spend = NetworkPhysics.CoverageDenominatorRaw(Core) * 30 / 100;   // CORE で cov ≈ 0.30
            Place(s, Player, Core, spend);
            Place(s, Player, Farn, spend);                                          // FARN では 1/5 の被覆
            RefreshCoverage(s);

            long covC = s.Cov[WorldState.IdxCM(Player, Core)].Raw;
            long covF = s.Cov[WorldState.IdxCM(Player, Farn)].Raw;
            _o.WriteLine($"同額 {spend} CU: cov CORE={covC * 10000 / Fx.OneRaw}bp "
                       + $"FARN={covF * 10000 / Fx.OneRaw}bp（area {NetworkPhysics.AreaOf(Core)} 対 "
                       + $"{NetworkPhysics.AreaOf(Farn)} km²）");
            Assert.True(covC > covF, "同額なのに面積の小さい CORE の被覆が上回っていない —— area_m が効いていない");

            long bC = Subs(s, Player, Core), bF = Subs(s, Player, Farn);
            SubscriberChoice.Step(s);
            long gC = Subs(s, Player, Core) - bC, gF = Subs(s, Player, Farn) - bF;
            _o.WriteLine($"純増 CORE={gC} FARN={gF}");

            Assert.True(gC > gF,
                $"同額投資で CORE の純増 {gC} が FARN の純増 {gF} を上回っていない —— "
                + "area_m がマーケット選択に届いていない");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // 対照 3 —— 値上げすると加入者が減る（§4.3 の選択関数が効いていること）
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **同一条件の 2 つの世界で、片方だけプレイヤーの料金を上げる。**
        /// `docs/core/economy.md` §4.3 の `− α_g·(p/p̄)` と §4.4 の `κ_p·max(0, p/p̄ − 1)` の両方が効くため、
        /// **値上げした世界のほうが加入者が少なくなる**はずである。
        /// **AI 2 社の料金は据え置く**ので `p̄` が動き、比 `p/p̄` が 1 を超える。
        /// </summary>
        [Fact]
        public void RaisingPrice_LosesSubscribers_RelativeToHoldingPrice()
        {
            long Run(long playerPrice)
            {
                var s = Level();
                for (int m = 0; m < Dim.Markets; m++)
                {
                    Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) * 50 / 100);
                    for (int c = 1; c < 3; c++)
                        Place(s, c, m, NetworkPhysics.CoverageDenominatorRaw(m) * 50 / 100);
                    for (int seg = 0; seg < Dim.Segments; seg++)
                        s.P[WorldState.IdxCMS(Player, m, seg)] = new Money(playerPrice);
                }
                RefreshCoverage(s);
                SubscriberChoice.Step(s);
                return BusinessEconomy.SubscriberTotal(s, Player);
            }

            long held = Run(EconParams.ArpuBase);
            long raised = Run(EconParams.ArpuBase * 130 / 100);      // +30%

            _o.WriteLine($"加入者総数: 据え置き {held} ／ +30% 値上げ {raised}（差 {held - raised}）");
            Assert.True(raised < held,
                $"値上げしたのに加入者が減っていない（据え置き {held} → 値上げ {raised}）—— "
                + "§4.3 の価格項が効いていない");
        }

        [Fact]
        public void CuttingPrice_GainsSubscribers_RelativeToHoldingPrice()
        {
            long Run(long playerPrice)
            {
                var s = Level();
                for (int m = 0; m < Dim.Markets; m++)
                {
                    Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) * 50 / 100);
                    for (int c = 1; c < 3; c++)
                        Place(s, c, m, NetworkPhysics.CoverageDenominatorRaw(m) * 50 / 100);
                    for (int seg = 0; seg < Dim.Segments; seg++)
                        s.P[WorldState.IdxCMS(Player, m, seg)] = new Money(playerPrice);
                }
                RefreshCoverage(s);
                Settle(s);
                return BusinessEconomy.SubscriberTotal(s, Player);
            }

            long held = Run(EconParams.ArpuBase);
            long cut = Run(EconParams.ArpuBase * 70 / 100);          // −30%

            _o.WriteLine($"加入者総数: 据え置き {held} ／ −30% 値下げ {cut}（差 {cut - held}）");
            Assert.True(cut > held,
                $"値下げしたのに加入者が増えていない（据え置き {held} → 値下げ {cut}）");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // 対照 4 —— presence 閾値（cov < 0.05 ⇒ share = 0）
        // ══════════════════════════════════════════════════════════════════════════

        [Fact]
        public void BelowPresenceThreshold_NoInflow_AboveIt_Inflow()
        {
            long Delta(long covPct)
            {
                var s = Level();
                const int M = 0;
                Place(s, Player, M, NetworkPhysics.CoverageDenominatorRaw(M) * covPct / 100);
                for (int c = 1; c < 3; c++) Place(s, c, M, NetworkPhysics.CoverageDenominatorRaw(M) / 2);
                RefreshCoverage(s);
                long before = Subs(s, Player, M);
                SubscriberChoice.Step(s);
                return Subs(s, Player, M) - before;
            }

            long below = Delta(4);      // cov = 0.04 < 0.05
            long above = Delta(80);     // cov = 0.80

            _o.WriteLine($"純増: cov=4% で {below} ／ cov=80% で {above}");
            Assert.True(below < 0, $"cov 4% で加入者が減っていない（{below}）—— presence 閾値が効いていない");
            Assert.True(above > 0, $"cov 80% で加入者が増えていない（{above}）");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // Q の構成要素そのもの
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// `docs/core/economy.md` §4.5 の重みが**`docs/core/balance-sheet.md` §1.3 行 41 と一致する**こと。
        /// **値が動いたら落ちる**（設計書の写しであることの固定）。
        /// </summary>
        [Fact]
        public void QualityWeights_MatchTheCalibrationTable()
        {
            Assert.Equal(40, QualityIndex.WCovNum);
            Assert.Equal(35, QualityIndex.WHeadNum);
            Assert.Equal(25, QualityIndex.WGenNum);
            Assert.Equal(100, QualityIndex.WDen);
            Assert.Equal(100, QualityIndex.WCovNum + QualityIndex.WHeadNum + QualityIndex.WGenNum);

            // 3 項が満点なら Q = 100
            Assert.Equal(Fx.OneRaw, QualityIndex.Combine(Fx.One, Fx.One, Fx.One).Raw);
            Assert.Equal(0, QualityIndex.Combine(Fx.Zero, Fx.Zero, Fx.Zero).Raw);
        }

        /// <summary>
        /// **`headroom` は負荷が増えると下がる**（`docs/core/economy.md` §4.5.1 (3): 都市型は容量が先に拘束する）。
        /// **`cap_base = 1,000 加入者／セル`（`docs/core/balance-sheet.md` §1.10 #8）が実際に効いていること**も併せて測る ——
        /// `C_new(G_0)` ちょうどの設備 1 セル分は**ちょうど 1,000 人**を収容する。
        /// </summary>
        [Fact]
        public void Headroom_FallsWithLoad_AndCapBaseIsWired()
        {
            var s = Level();
            Place(s, Player, 0, NetworkPhysics.CNewG0 * 10);        // 10 セル ＝ 10,000 人ぶん
            Assert.Equal(10_000, QualityIndex.Capacity(s, Player, 0));

            Fx empty = QualityIndex.Headroom(0, 10_000);
            Fx half = QualityIndex.Headroom(5_000, 10_000);
            Fx full = QualityIndex.Headroom(10_000, 10_000);
            Fx over = QualityIndex.Headroom(12_000, 10_000);

            _o.WriteLine($"headroom: 0 人 {empty.Raw} / 5,000 人 {half.Raw} / 10,000 人 {full.Raw} / 12,000 人 {over.Raw}");
            Assert.True(empty > half && half > full, "負荷が増えても headroom が下がっていない");
            Assert.Equal(Fx.OneRaw, empty.Raw);
            Assert.Equal(Fx.OneRaw / 2, half.Raw);
            Assert.Equal(0, full.Raw);
            Assert.Equal(0, over.Raw);          // clamp(·, 0, 1)
            Assert.Equal(0, QualityIndex.Headroom(0, 0).Raw);       // 設備なし ⇒ 空き容量なし
        }

        [Fact]
        public void GenMix_MovesWithTheGenerationOfTheEquipmentBought()
        {
            var s = Level();
            s.CurrentGen = 2;                                        // 現行世代を 3 代目に置く
            long unit = NetworkPhysics.CNewG0 * 100;

            s.Stations[WorldState.IdxCMG(Player, 0, 0)] = new Money(unit);   // 旧世代だけ（局の物量・r6）
            Fx oldOnly = QualityIndex.GenMix(s, Player, 0);

            s.Stations[WorldState.IdxCMG(Player, 0, 0)] = Money.Zero;
            s.Stations[WorldState.IdxCMG(Player, 0, 2)] = new Money(unit);   // 現行世代だけ
            Fx current = QualityIndex.GenMix(s, Player, 0);

            _o.WriteLine($"genmix: 旧世代のみ {oldOnly.Raw} ／ 現行世代のみ {current.Raw}"
                       + $"（perf_0={s.GenPerf[0].Raw} perf_2={s.GenPerf[2].Raw}）");
            Assert.True(current > oldOnly,
                "現行世代だけを保有しても genmix が旧世代保有を上回らない —— FR-204 が成立しない");
            Assert.Equal(Fx.OneRaw, current.Raw);        // 現行世代のみ ⇒ perf 比 = 1
            Assert.True(oldOnly.Raw > 0 && oldOnly.Raw < Fx.OneRaw);
        }

        [Fact]
        public void AbsurdPrice_DoesNotThrow_AndWinsNobody()
        {
            var s = Level();
            for (int m = 0; m < Dim.Markets; m++)
            {
                Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
                for (int c = 1; c < 3; c++) Place(s, c, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
                for (int seg = 0; seg < Dim.Segments; seg++)
                    s.P[WorldState.IdxCMS(Player, m, seg)] = new Money(1_000_000_000_000_000_000L);
            }
            RefreshCoverage(s);
            long before = BusinessEconomy.SubscriberTotal(s, Player);

            SubscriberChoice.Step(s);              // 例外が出ればここで落ちる

            long after = BusinessEconomy.SubscriberTotal(s, Player);
            _o.WriteLine($"料金 10^18 CU: 加入者 {before} → {after}");
            Assert.True(after < before, "常識外の料金でも加入者が減っていない —— 価格項が飽和していない");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // 出荷経路の世界（`NewGameWorld`）—— **交絡を潰した世界では測れないこと**
        // ══════════════════════════════════════════════════════════════════════════

        [Fact]
        public void ShippedWorld_EveryActiveAi_IsAboveThePresenceThreshold_AndDoesNotBleedOut()
        {
            var s = NewGameWorld.Create(4242L, Difficulty.Standard);
            long thresholdRaw = Fx.OneRaw * 5 / 100;                 // cov = 0.05

            long[] before = new long[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++) before[c] = BusinessEconomy.SubscriberTotal(s, c);

            SubscriberChoice.Step(s);

            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long after = BusinessEconomy.SubscriberTotal(s, c);
                long covMin = long.MaxValue;
                for (int m = 0; m < Dim.Markets; m++)
                    covMin = Math.Min(covMin, s.Cov[WorldState.IdxCM(c, m)].Raw);

                _o.WriteLine($"{s.CompaniesArr[c].Kind} slot{c}: cov_min={covMin * 10000 / Fx.OneRaw}bp "
                           + $"加入者 {before[c]} → {after}");

                if (before[c] == 0) continue;                        // 創業期のプレイヤー（設備 0・客 0）
                Assert.True(covMin >= thresholdRaw,
                    $"slot{c} は加入者を持つのに被覆 {covMin * 10000 / Fx.OneRaw}bp が 5% 未満 —— "
                    + "出荷される世界で競合が 1 ティック目から出血する");
                Assert.True(after > 0, $"slot{c} の加入者が消えた");
            }
        }

        [Fact]
        public void T4_Cost_IsRecordedAgainstThePerformanceBudget()
        {
            var s = NewGameWorld.Create(7L, Difficulty.Standard);
            for (int i = 0; i < 20; i++) SubscriberChoice.Step(s);    // JIT を温める

            const int Reps = 200;
            var sw = System.Diagnostics.Stopwatch.StartNew();
            for (int i = 0; i < Reps; i++) SubscriberChoice.Step(s);
            sw.Stop();

            double perStepMs = sw.Elapsed.TotalMilliseconds / Reps;

            // 1 ティック全体（T0〜T18）も測る —— §1.1.2 の判定はこちらである。
            var w = NewGameWorld.Create(7L, Difficulty.Standard);
            for (int i = 0; i < 5; i++) w = StepTick(w);
            var sw2 = System.Diagnostics.Stopwatch.StartNew();
            const int TickReps = 40;
            for (int i = 0; i < TickReps; i++) w = StepTick(w);
            sw2.Stop();
            double perTickMs = sw2.Elapsed.TotalMilliseconds / TickReps;

            _o.WriteLine($"T4（SubscriberChoice.Step）1 回あたり {perStepMs:F4} ms"
                       + $"（contracts/performance-budget §1.2 の T4 予算 **0.30 ms**）");
            _o.WriteLine($"1 ティック全体（T0〜T18） {perTickMs:F4} ms"
                       + $"（同 §1.1.2［本契約］ヘッドレス中央値 **≦ 3 ms**）");
            _o.WriteLine($"→ T4 が 1 ティックに占める割合 約 {perStepMs / perTickMs * 100:F0}%");

            Assert.True(perStepMs > 0 && perTickMs > 0, "計測できていない");
        }

        private static WorldState StepTick(WorldState s) => StepTickVerified(s).Next;

        private static (WorldState Next, Carrier.Verification.VerifyResult Verify) StepTickVerified(WorldState s)
        {
            Carrier.Verification.VerifyResult? captured = null;
            var ctx = new TickCtx
            {
                S = s.Clone(),
                Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = Array.Empty<ICommand>(),
                VerificationHook = c => captured = Carrier.Verification.Verify.Run(c),
            };
            Tick.RunOn(ctx);
            return (ctx.S, captured!);
        }

        [Fact]
        public void ShippedWorld_25TickSweep_AllInvariantsHoldEveryTick()
        {
            var s = NewGameWorld.Create(20260820L, Difficulty.Standard);
            for (int t = 0; t < 25; t++)
            {
                var (next, verify) = StepTickVerified(s);
                Assert.True(verify.Ok, $"出荷経路の世界が t={t} で常設検査に落ちた:\n{verify}");
                s = next;
            }
            long player = BusinessEconomy.SubscriberTotal(s, 0);
            long ai1 = BusinessEconomy.SubscriberTotal(s, 1);
            _o.WriteLine($"出荷経路 25 ティック後: プレイヤー {player} ／ AI-1 {ai1}");
        }

        [Fact]
        public void ShippedWorld_WithThePlayerActuallyInvesting_HoldsEveryInvariant()
        {
            var s = NewGameWorld.Create(20260820L, Difficulty.Standard);
            var player = new EntityId(1);
            long placedTotal = 0;

            for (int t = 0; t < 40; t++)
            {
                int m = t % Dim.Markets;
                Money cap = Tick.CapexCap(s, player);
                // 目安: 当該マーケットを満被覆にする額の 1/8 を毎ティック。上限に当たれば上限。
                long want = NetworkPhysics.CoverageDenominatorRaw(m) / 8;
                long amount = Math.Min(want, Math.Max(0, cap.Raw));

                var cmds = amount > 0
                    ? new ICommand[] { new PlaceCapex(player, m, 0, new Money(amount)) }
                    : Array.Empty<ICommand>();

                Carrier.Verification.VerifyResult? captured = null;
                var ctx = new TickCtx
                {
                    S = s.Clone(),
                    Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = cmds,
                    VerificationHook = c => captured = Carrier.Verification.Verify.Run(c),
                };
                Tick.RunOn(ctx);
                Assert.True(captured!.Ok,
                    $"出荷経路で<u>プレイヤーが投資している</u>世界が t={t} で落ちた:\n{captured}");
                if (ctx.Rejected.Count == 0) placedTotal += amount;
                s = ctx.S;
            }

            long covCore = s.Cov[WorldState.IdxCM(0, 0)].Raw;
            _o.WriteLine($"40 ティック・累計発注 {placedTotal} CU:"
                       + $" CORE 被覆 {covCore * 10000 / Fx.OneRaw}bp"
                       + $" ／ プレイヤー加入者 {BusinessEconomy.SubscriberTotal(s, 0)}"
                       + $" ／ AI-1 {BusinessEconomy.SubscriberTotal(s, 1)}");

            // **投資が実際に届いたことを確かめる** —— 届いていなければ上の掃引と同じ空虚である。
            Assert.True(covCore > 0, "プレイヤーの被覆が 0 のまま —— 掃引がまた空虚になっている");
            Assert.True(BusinessEconomy.SubscriberTotal(s, 0) > 0,
                "被覆を買ったのに加入者が 1 人も付かない —— PT-18 の連鎖が繋がっていない");
        }

        /// <summary>
        /// **`DC-11` の証拠**: `M2Fixture` は<u>均衡ではない</u>世界であり、選択関数を入れると強く動く。
        ///
        /// **`M2Fixture` は `N_{m,seg} = 2,000,000` を 18 セル全部に置く ＝ 総需要 36,000,000 人**
        /// （`docs/core/economy.md` §15.2 の全国 20,000,000 の 1.8 倍）**に対し、加入者は 7 社合計 11,000,000 人**
        /// ＝ **浸透率 31%**。`u0_g`（非加入の効用）は −1.6〜−2.8 と低い ∴
        /// **選択関数は「この市場はもっと埋まるはずだ」と言い、`λ_in = 0.35` で毎ティック 35% ずつ詰める。**
        ///
        /// **これはモデルの誤りではなく、fixture が均衡から遠いことの帰結である。**
        /// **`T4` が加入者を動かさなかった頃に組まれた検査は、この成長を見ていない**
        /// （→ 判定記録 88 `DC-11`）。**数値を記録に残すのが本検査の役目である。**
        /// </summary>
        [Fact]
        public void M2Fixture_IsFarFromTheLogitEquilibrium_AndTheChoiceFunctionPullsItHard()
        {
            var s = M2Fixture.Create(33);
            long t0Player = BusinessEconomy.SubscriberTotal(s, 0);
            var t0 = new long[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++) t0[c] = BusinessEconomy.SubscriberTotal(s, c);
            long demand = 0;
            for (int i = 0; i < s.N.Length; i++) demand += s.N[i];

            _o.WriteLine($"総需要 N = {demand}（docs/core/economy.md §15.2 の全国 20,000,000 に対し {demand * 100 / 20_000_000}%）");
            _o.WriteLine($"t=0: プレイヤー {t0Player}");

            for (int t = 0; t < 6; t++)
            {
                var (next, _, _) = M2Fixture.Step(s);
                s = next;
                _o.WriteLine($"t={t + 1}: プレイヤー {BusinessEconomy.SubscriberTotal(s, 0)}"
                           + $" ／ AI-1 {BusinessEconomy.SubscriberTotal(s, 1)}");
            }

            long end = BusinessEconomy.SubscriberTotal(s, 0);
            // 向きは問わない。被覆の効用の飽和（economy.md §4.3 の k(cov)・20261210-a2d1a51a k23）の後は、全国 25% から始まる
            // プレイヤーは均衡より上にいて減る。均衡から遠いことの証拠は、どこかの社が 6 ティックで 5% 以上動くこと
            long moved = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (t0[c] > 0) moved = Math.Max(moved, Math.Abs(BusinessEconomy.SubscriberTotal(s, c) - t0[c]) * 100 / t0[c]);
            _o.WriteLine($"6 ティックで最も動いた社の動き {moved}%");
            Assert.True(moved >= 5,
                "均衡から遠い fixture で加入者がほとんど動かない —— 選択関数が効いていない");
            // 需要総量 N を超えることはない（`docs/core/economy.md` L493 の clamp）
            Assert.True(end < demand, "加入者が総需要を超えた —— clamp(·, 0, N) が効いていない");
        }

        /// <summary>
        /// **広告費を多く出した事業者のほうが加入者を多く獲得する**（`docs/core/economy.md` §4.3 の `ω·brand`）。
        /// **`brand` はストックである** ∴ 1 ティックでは差が小さい。**蓄積させて測る。**
        /// **他の条件（被覆・料金・初期加入者）は完全に対称**にしてあるので、差の出所は広告費しかない。
        /// </summary>
        [Fact]
        public void DC1_MoreAdvertising_WinsMoreSubscribers_ThanLess()
        {
            long Run(long playerAdBps)
            {
                var s = Level();
                for (int m = 0; m < Dim.Markets; m++)
                for (int c = 0; c < 3; c++)
                    Place(s, c, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
                RefreshCoverage(s);
                s.AdBudget[Player] = new Money(playerAdBps);
                for (int c = 1; c < 3; c++) s.AdBudget[c] = new Money(BusinessEconomy.AdBudgetDefaultBps);

                for (int t = 0; t < 24; t++)   // 24 ティック: 純増の上限 0.8pt で 8 ティックでは 4% と 40% が同じ上限に当たる（20261210-5ecd0448）
                {
                    SubscriberChoice.StepAdStock(s, ReadOnlyRevenue(s));
                    SubscriberChoice.Step(s);
                }
                return BusinessEconomy.SubscriberTotal(s, Player);
            }

            long low = Run(0);                                          // 広告ゼロ
            long mid = Run(BusinessEconomy.AdBudgetDefaultBps);         // 既定 4.0%
            long high = Run(4_000);                                     // 40%

            _o.WriteLine($"24 ティック後の加入者: 広告 0% {low} ／ 4% {mid} ／ 40% {high}");
            Assert.True(mid > low, $"広告を出しても加入者が増えない（0% {low} → 4% {mid}）—— ω·brand が効いていない");
            Assert.True(high > mid, $"広告を増やしても加入者が増えない（4% {mid} → 40% {high}）");
        }

        [Fact]
        public void DC1_AdStock_ConvergesToTheClosedFormSteadyState()
        {
            var s = Level();
            s.AdBudget[Player] = new Money(BusinessEconomy.AdBudgetDefaultBps);   // 400bp = 4.0%
            for (int m = 0; m < Dim.Markets; m++) Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
            RefreshCoverage(s);

            Assert.Equal(0, s.AdStock[Player].Raw);                      // t=0 は 0
            for (int t = 0; t < 120; t++) SubscriberChoice.StepAdStock(s, ReadOnlyRevenue(s));

            // 広告を出すのが自社だけ ⇒ 業界平均との比 1 ⇒ 定常 0.15 / 0.30 = 0.5（r7）。丸めの累積を許して 0.1% 以内で見る。
            long expected = Fx.OneRaw / 2;
            long got = s.AdStock[Player].Raw;
            Fx brand = SubscriberChoice.Brand(s.AdStock[Player]);
            _o.WriteLine($"AdStock 定常値: 実測 {got} ／ 閉形式 {expected}"
                       + $" ／ brand = {brand.Raw} (= {brand.Raw * 10000 / Fx.OneRaw}bp)");
            Assert.True(Math.Abs(got - expected) * 1000 < expected,
                $"AdStock が閉形式の定常値に収束しない（実測 {got} ／ 期待 {expected}）");
            long brandBp = brand.Raw * 10_000 / Fx.OneRaw;
            Assert.InRange(brandBp, 4_995, 5_000);
        }

        [Fact]
        public void DC1_AdStock_SurvivesTheRoundTrip()
        {
            var s = NewGameWorld.Create(99L, Difficulty.Standard);
            for (int c = 0; c < Dim.Companies; c++) s.AdStock[c] = new Fx(1_234_567 + c * 1_000);

            byte[] blob = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(blob);

            for (int c = 0; c < Dim.Companies; c++)
                Assert.Equal(s.AdStock[c].Raw, back.AdStock[c].Raw);

            // Clone も参照を共有しない（#106 は配列 ＝ 参照型）
            var cl = s.Clone();
            cl.AdStock[0] = new Fx(-1);
            Assert.NotEqual(-1, s.AdStock[0].Raw);
        }

        /// <summary>
        /// **部長発注 3: 「押したら何か起きる」ことを数字で出す。**
        /// **同じ額を `area_m` の違う 2 つのマーケットに投じ、被覆・加入者・売上がどう変わるかを表にする。**
        /// 出力をそのまま `docs/phase4/88-demand-chain.md` §12 へ載せる。
        ///
        /// **6 マーケットすべてに同額を入れて横並びで見せる**（`area_m` は 1,600〜8,000 km² の 5 倍差）。
        /// 交絡を外すため `N` は全マーケット同一・料金も同一にした世界を使う。
        /// </summary>
        [Fact]
        public void DecisionTable_SameSpend_AcrossAreas_MovesCoverageSubscribersAndRevenue()
        {
            string[] names = { "CORE", "RING", "PORT", "BELT", "VALE", "FARN" };
            // 同額 ＝ CORE を満被覆にする額の 30%（全マーケットで同じ CU）
            long spend = NetworkPhysics.CoverageDenominatorRaw(0) * 30 / 100;

            var s = Level();
            for (int m = 0; m < Dim.Markets; m++)
            {
                Place(s, Player, m, spend);
                for (int c = 1; c < 3; c++) Place(s, c, m, spend);      // 競合も同額（対称）
            }
            RefreshCoverage(s);

            long[] before = new long[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++) before[m] = Subs(s, Player, m);

            for (int t = 0; t < 4; t++) SubscriberChoice.Step(s);        // 4 ティック ＝ 1 年

            _o.WriteLine("| マーケット | area_m [km²] | 必要セル数 | 被覆 | 加入者（4T 後） | 純増 | 売上/ティック [CU] |");
            _o.WriteLine("|---|---|---|---|---|---|---|");
            long prevGain = long.MaxValue;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long after = Subs(s, Player, m);
                long gain = after - before[m];
                long rev = 0;
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(Player, m, seg);
                    rev += s.SubN[k] * s.P[k].Raw;
                }
                long covBp = s.Cov[WorldState.IdxCM(Player, m)].Raw * 10_000 / Fx.OneRaw;
                _o.WriteLine($"| {names[m]} | {NetworkPhysics.AreaOf(m)} | {NetworkPhysics.RequiredCells(m)}"
                           + $" | {covBp / 100}.{covBp % 100:D2}% | {after} | +{gain} | {rev} |");

                // **同額なら面積の小さいほうが必ず有利**（単調。表が主張どおりであることを固定する）
                Assert.True(gain <= prevGain,
                    $"{names[m]} の純増 {gain} が前のマーケット {prevGain} を上回った —— "
                    + "area_m の単調性が崩れている");
                prevGain = gain;
            }
            _o.WriteLine($"（同額投資 {spend} CU ／ 市場規模 N は 6 マーケット同一 ／ 料金も同一）");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // `SF-8` —— 技術世代が進む（#22 current_gen ／ #23 gen_ann_tick ／ #24 gen_sw_tick）
        // ══════════════════════════════════════════════════════════════════════════

        [Fact]
        public void SF8_GenerationAdvances_AndUsedEquipmentValueFalls()
        {
            var s = NewGameWorld.Create(4242L, Difficulty.Standard);
            Assert.Equal(0, s.CurrentGen);                       // 初代から始まる

            // 切替表が敷かれていること（初代 = 添字 0 は告知も切替も持たない）
            Assert.Equal(0, s.GenSwTick[0].Value);
            for (int g = 1; g < Dim.Gens; g++)
            {
                Assert.True(s.GenAnnTick[g].Value > 0, $"世代 {g + 1} の告知ティックが敷かれていない（SF-8）");
                Assert.Equal(s.GenAnnTick[g].Value + NewGameWorld.LAnn, s.GenSwTick[g].Value);
                int phase = s.GenAnnTick[g].Value % NewGameWorld.AuctionCycle;
                Assert.False(phase >= NewGameWorld.GenPhaseForbiddenLo && phase <= NewGameWorld.GenPhaseForbiddenHi,
                    $"世代 {g + 1} の告知位相 {phase} が C-GEN の禁止帯 [10,18] にある");
                if (g >= 2)
                {
                    int gap = s.GenAnnTick[g].Value - s.GenAnnTick[g - 1].Value;
                    Assert.InRange(gap, NewGameWorld.GenGapMin, NewGameWorld.GenGapMax);
                    Assert.True(gap > 7, $"FR-210 違反: 隣接世代の間隔 {gap} が W+K = 7 以下");
                }
            }

            int swTick = s.GenSwTick[1].Value;
            var book = new Money(1_000_000_000);
            Money before = BusinessEconomy.UsedEquipmentValue(s, book, 0);   // 初代設備・現行世代 = 初代
            Assert.Equal(book.Raw, before.Raw);                              // φ_gen(0) = 1.00

            // 切替ティックを跨ぐまで回す
            var run = s;
            for (int t = 0; t < swTick + 2; t++) run = StepTick(run);

            _o.WriteLine($"世代切替表: ann={string.Join(",", Array.ConvertAll(s.GenAnnTick, a => a.Value))}"
                       + $" sw={string.Join(",", Array.ConvertAll(s.GenSwTick, a => a.Value))}");
            _o.WriteLine($"t={run.Tick.Value}: CurrentGen {s.CurrentGen} → {run.CurrentGen}");

            Assert.True(run.CurrentGen > s.CurrentGen,
                $"切替ティック {swTick} を越えても current_gen が {run.CurrentGen} のまま —— SF-8 の再発");

            Money after = BusinessEconomy.UsedEquipmentValue(run, book, 0);
            _o.WriteLine($"中古評価（初代設備・簿価 {book.Raw}）: {before.Raw} → {after.Raw}");
            Assert.True(after < before,
                $"世代が進んだのに中古設備の評価額が下がらない（{before.Raw} → {after.Raw}）—— φ_gen が効いていない");
            Assert.Equal(book.Raw * 55 / 100, after.Raw);        // φ_gen(1) = 0.55

            // ★対照★ `CurrentGen` を据え置いた世界では評価額が動かない（＝ 上の差は世代交代が作った）
            var frozen = run.Clone();
            frozen.CurrentGen = s.CurrentGen;
            Assert.Equal(before.Raw, BusinessEconomy.UsedEquipmentValue(frozen, book, 0).Raw);
        }

        /// <summary>
        /// **世代交代は決定的**（同じ種 → 同じ切替表）かつ **単調に進むだけで戻らない**。
        /// `#22` が後退すると `docs/core/economy.md` §5.3 の `k = G_current − G` が負になり、中古評価が跳ね上がる。
        /// </summary>
        [Fact]
        public void SF8_Schedule_IsDeterministic_AndCurrentGenNeverRegresses()
        {
            var a = NewGameWorld.Create(777L, Difficulty.Standard);
            var b = NewGameWorld.Create(777L, Difficulty.Standard);
            for (int g = 0; g < Dim.Gens; g++)
            {
                Assert.Equal(a.GenAnnTick[g].Value, b.GenAnnTick[g].Value);
                Assert.Equal(a.GenSwTick[g].Value, b.GenSwTick[g].Value);
            }

            var run = a;
            int prev = run.CurrentGen;
            int advances = 0;
            for (int t = 0; t < 140; t++)
            {
                // **常設検査も通すこと** —— 世代交代は `AuctionCalendar.GenOf` 経由でロットの `gen` に効き、
                // `CHK-02`（INV-BAND）が同一帯域のロットの `gen` 一致を要求する。
                // **`current_gen` が動くようになって初めて、この経路が検査される。**
                var (next, verify) = StepTickVerified(run);
                Assert.True(verify.Ok, $"t={t}: 世代交代が動く世界で常設検査に落ちた:\n{verify}");
                run = next;
                Assert.True(run.CurrentGen >= prev, $"t={t}: current_gen が {prev} → {run.CurrentGen} と後退した");
                if (run.CurrentGen > prev) advances++;
                prev = run.CurrentGen;
            }
            _o.WriteLine($"140 ティックで世代交代 {advances} 回・最終 current_gen = {run.CurrentGen}");
            Assert.True(advances >= 3, $"140 ティックで世代交代が {advances} 回しか起きない（間隔 20〜40 なら 3 回以上）");
            Assert.True(run.CurrentGen < Dim.Gens, "current_gen が世代数を超えた");
        }

        [Fact]
        public void DC16_CarriedLotsAreRefrozenToTheCurrentGeneration_SoInvBandHolds()
        {
            var run = NewGameWorld.Create(777L, Difficulty.Standard);
            string? firstFailure = null;
            int failTick = -1;

            // **帯域は 20×6 = 120 ティックで 1 周する** ∴ **1 周を跨いで見なければ意味が無い。**
            for (int t = 0; t < 140 && firstFailure is null; t++)
            {
                var (next, verify) = StepTickVerified(run);
                if (!verify.Ok) { firstFailure = verify.ToString(); failTick = t; }
                run = next;
            }

            _o.WriteLine($"140 ティック（帯域 1 周超）: 違反 {(firstFailure is null ? "なし" : $"t={failTick}")}"
                       + $" ／ 最終 current_gen = {run.CurrentGen}");
            Assert.True(firstFailure is null,
                $"t={failTick} で常設検査に落ちた（DC-16 の再発。gen を引き継ぎに戻していないか）:\n{firstFailure}");

            // **対照が成立していること** —— 世代が実際に進んでいなければ、この検査は何も測っていない
            Assert.True(run.CurrentGen > 0,
                "140 ティックで世代が 1 度も進んでいない —— INV-BAND が試されていない（空虚な緑）");
        }

        [Fact]
        public void D2_62_NationalQualityIsPopulationWeighted_SoDeadZonesStayVisible()
        {
            // 全マーケットに十分な設備を置いた世界
            var full = Level();
            for (int m = 0; m < Dim.Markets; m++)
            {
                Place(full, Player, m, NetworkPhysics.CoverageDenominatorRaw(m));
                for (int c = 1; c < 3; c++) Place(full, c, m, NetworkPhysics.CoverageDenominatorRaw(m));
            }
            RefreshCoverage(full);
            Fx qFull = QualityIndex.NationalPopWeightedQuality(full);

            // FARN（最大面積）だけを不感地帯にする
            var dead = Level();
            for (int m = 0; m < Dim.Markets; m++)
            {
                long amt = m == 5 ? NetworkPhysics.CoverageDenominatorRaw(m) / 100 : NetworkPhysics.CoverageDenominatorRaw(m);
                Place(dead, Player, m, amt);
                for (int c = 1; c < 3; c++) Place(dead, c, m, amt);
            }
            RefreshCoverage(dead);
            Fx qDead = QualityIndex.NationalPopWeightedQuality(dead);

            _o.WriteLine($"SR-B1n: 全マーケット健全 {qFull.Raw * 10000 / Fx.OneRaw}bp"
                       + $" ／ FARN が不感地帯 {qDead.Raw * 10000 / Fx.OneRaw}bp");
            Assert.True(qDead < qFull,
                "不感地帯を作っても全国品質指数が下がらない —— 重みが人口加重になっていない（D2-62 の二乗問題）");

            // **人口が 0 のマーケットは寄与しない**（分母が Σpop_m であることの確認）
            var noPop = dead.Clone();
            for (int seg = 0; seg < Dim.Segments; seg++) noPop.N[WorldState.IdxMS(5, seg)] = 0;
            Fx qNoPop = QualityIndex.NationalPopWeightedQuality(noPop);
            _o.WriteLine($"FARN の人口を 0 にすると {qNoPop.Raw * 10000 / Fx.OneRaw}bp（不感地帯が分母から外れる）");
            Assert.True(qNoPop > qDead, "人口 0 のマーケットが全国平均を押し下げ続けている");
        }

        /// <summary>
        /// **`SR-B1n` が履歴リング（`#85 hist`）へ実際に書かれること。**
        /// **群 B は「品質指数の実装待ち」で 1 度も書かれていなかった**（`T17` のコメント）。
        /// `O_cover` はここから読む ∴ **書かれていなければ世論は永久に動かない。**
        /// </summary>
        [Fact]
        public void SrB1n_IsWrittenToTheHistoryRing_ByT17()
        {
            var s = NewGameWorld.Create(31L, Difficulty.Standard);
            for (int m = 0; m < Dim.Markets; m++)
                Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
            RefreshCoverage(s);

            var next = StepTick(s);
            long b1n = Sr.Read(next, Sr.B1n, 1);   // back=1 が最新（Sr.Read は 1..20）
            _o.WriteLine($"SR-B1n（リング）= {b1n} ({b1n * 10000 / Fx.OneRaw}bp)"
                       + $" ／ 直接計算 = {QualityIndex.NationalPopWeightedQuality(next).Raw}");
            Assert.True(b1n > 0, "SR-B1n が履歴リングに書かれていない —— O_cover の入力が届かない");
            Assert.Equal(QualityIndex.NationalPopWeightedQuality(next).Raw, b1n);
        }

        /// <summary>
        /// **`q_ref` 裁定後、`O_cover` が<u>実際に動く</u>ことを出荷経路で測る。**
        ///
        /// ### なぜこの検査が要るか〔全数 707 件が緑でも足りない〕
        /// **`QRef = Fx.One` はフィールド初期化子であり、`CoverCalibrated` が
        /// <u>すべての</u> `PoliticsParams` で真になる** ∴ `O_cover` は毎ティック更新され、
        /// **`IssueWeight` → 選挙 → レジーム → `t_corp`／`θ_access`／`τ_USO`** へ波及する。
        /// **にもかかわらず全数は 1 件も落ちなかった** —— **`O_cover` に主張している検査が 1 本も無い**からである。
        /// **「緑だから安全」ではなく「誰も見ていない」**〔`vacuously-true-checks` の形〕∴ ここで直接測る。
        ///
        /// ### 部長裁定の根拠値の読み方を正す
        /// **裁定表の 0.475 は `TargetCover` の出力（＝ 目標値 `O_cover*`）であって、状態の値ではない。**
        /// `PL-3` は `O ← O + α(O* − O)`（`α = 0.25`）で**慣性を持って目標へ寄る** ∴
        /// **状態は初期値 0.5 から数ティックかけて目標へ近づく。**裁定の向き（開始時に不満が高く、
        /// 被覆を広げると下がる）は変わらないが、**「t=1 に 0.475 になる」ではない。**
        /// </summary>
        [Fact]
        public void QRef_Ruling_MakesOCoverActuallyMove_AndFallAsCoverageRises()
        {
            int ICover = Carrier.Core.Politics.OpinionModel.ICover;

            // ① 何も建てない世界（AI だけが被覆を持つ）
            var idle = NewGameWorld.Create(5150L, Difficulty.Standard);
            long idleStart = idle.Opinion[ICover].Raw;
            for (int t = 0; t < 12; t++) idle = StepTick(idle);
            long idleEnd = idle.Opinion[ICover].Raw;

            // ② プレイヤーが毎ティック建てる世界
            var build = NewGameWorld.Create(5150L, Difficulty.Standard);
            var player = new EntityId(1);
            for (int t = 0; t < 12; t++)
            {
                int m = t % Dim.Markets;
                Money cap = Tick.CapexCap(build, player);
                long amount = Math.Min(NetworkPhysics.CoverageDenominatorRaw(m) / 4, Math.Max(0, cap.Raw));
                var cmds = amount > 0
                    ? new ICommand[] { new PlaceCapex(player, m, 0, new Money(amount)) }
                    : Array.Empty<ICommand>();
                var ctx = new TickCtx
                {
                    S = build.Clone(),
                    Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                    Ev = new EventBuffer(),
                    Commands = cmds,
                    VerificationHook = c => { },
                };
                Tick.RunOn(ctx);
                build = ctx.S;
            }
            long buildEnd = build.Opinion[ICover].Raw;

            Fx qIdle = QualityIndex.NationalPopWeightedQuality(idle);
            Fx qBuild = QualityIndex.NationalPopWeightedQuality(build);
            _o.WriteLine($"O_cover: 初期 {idleStart * 1000 / Fx.OneRaw}‰"
                       + $" → 12T 放置 {idleEnd * 1000 / Fx.OneRaw}‰ (Q_nat {qIdle.Raw * 1000 / Fx.OneRaw}‰)"
                       + $" ／ 12T 建設 {buildEnd * 1000 / Fx.OneRaw}‰ (Q_nat {qBuild.Raw * 1000 / Fx.OneRaw}‰)");

            // **全 6 マーケットに加入者がいること** —— MarketQuality は加入者 0 のマーケットを 0 と返す ∴
            // 構造的なゼロが SR-B1n を押し下げているだけ、という読み違いを潰す。
            for (int m = 0; m < Dim.Markets; m++)
            {
                long n = 0;
                for (int c = 0; c < Dim.Companies; c++) n += Subs(idle, c, m);
                Assert.True(n > 0, $"マーケット {m} に加入者が 1 人もいない —— SR-B1n が構造的ゼロで沈む");
            }

            Assert.NotEqual(idleStart, idleEnd);                 // ① 凍っていない
            Assert.True(qBuild > qIdle, "建設したのに全国品質が上がっていない");
            Assert.True(buildEnd < idleEnd,
                $"被覆を広げたのに不満 O_cover が下がらない（放置 {idleEnd} / 建設 {buildEnd}）"
                + " —— q_ref 裁定の配線が効いていない");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // `DC-17` / `DC-18` —— O_industry（業界 capex の 8 ティック成長率）
        // ══════════════════════════════════════════════════════════════════════════

        /// <summary>
        /// ★**単位換算の固定**★〔部長の拘束的指示: 「8 ティック（＝2 年）の成長率と年率の換算を明示すること」〕
        ///
        /// `g* = 2.00%／年`（`docs/core/economy.md` L368［確定］）。本作の年率→ティック率は **線形（÷400）**
        /// （`GDPI`・`N`・名目料金がすべてそう畳んでいる）∴
        /// **8 ティック ＝ 8 × 2.00/400 ＝ 0.04 ＝ 4.00%。**
        /// **複利で畳むと `(1.02)² − 1 = 4.04%` になり 4bp ずれる。ここで固定する。**
        /// </summary>
        [Fact]
        public void DC18_GRef_IsGStarConvertedLinearlyToEightTicks()
        {
            Assert.Equal(4, IndustryAggregate.GRefNum);
            Assert.Equal(100, IndustryAggregate.GRefDen);

            // 換算を式で再現する: g* = 2.00%/年 → /400 が 1 ティック → ×8 が 2 年
            const long GStarPctTimes100 = 200;                 // 2.00% を 1/100 %pt で
            long perTickNum = GStarPctTimes100, perTickDen = 400 * 100;   // 0.005
            long eightNum = perTickNum * 8, eightDen = perTickDen;        // 0.04
            Assert.Equal(IndustryAggregate.GRefNum * eightDen, eightNum * IndustryAggregate.GRefDen);

            // 複利で畳んだ値（4.04%）とは**一致しない**ことも固定する（取り違えの検出）
            Assert.NotEqual(404L * IndustryAggregate.GRefDen, IndustryAggregate.GRefNum * 10_000L);

            var g = new Carrier.Core.Politics.PoliticsParams();
            Assert.True(g.IndustryCalibrated);
            _o.WriteLine($"g_ref = {IndustryAggregate.GRefNum}/{IndustryAggregate.GRefDen}"
                       + $" = {g.GRef!.Value.Raw * 10000 / Fx.OneRaw}bp（8 ティック ＝ 2 年）");
        }

        // AI は毎期、網の維持（セルの当期の償却予定）を発注するので、業界 capex の向きがそれで決まる（answer-w3 の W3）。
        // 自社の発注の向きだけを見るため、AI の償却予定を空ける
        private static WorldState WithoutAiMaintenance(WorldState s)
        {
            for (int c = 1; c < Dim.Companies; c++) DepreciationSchedule.Reset(s, c);
            return s;
        }

        /// <summary>
        /// **`#107` が積まれ、業界 capex の成長率が出ること。**
        /// **`back = 5..8` の合計が 0 の間は `null`**（0 で割らない ＝ 履歴が溜まるまで世論は据え置き）。
        /// **capex を増やすと成長率が正になり、減らすと負になる**（方向で書く）。
        /// </summary>
        [Fact]
        public void DC17_IndustryCapexHistory_YieldsAGrowthRate_WithTheRightSign()
        {
            var s = WithoutAiMaintenance(NewGameWorld.Create(6060L, Difficulty.Standard));
            Assert.Null(IndustryAggregate.Growth8(s));          // 履歴 0 ⇒ 定義できない

            var player = new EntityId(1);
            long baseAmt = NetworkPhysics.CoverageDenominatorRaw(0) / 40;

            WorldState Run(WorldState w, int ticks, long amt)
            {
                for (int t = 0; t < ticks; t++)
                {
                    Money cap = Tick.CapexCap(w, player);
                    long a = Math.Min(amt, Math.Max(0, cap.Raw));
                    var cmds = a > 0
                        ? new ICommand[] { new PlaceCapex(player, t % Dim.Markets, 0, new Money(a)) }
                        : Array.Empty<ICommand>();
                    var ctx = new TickCtx
                    {
                        S = w.Clone(),
                        Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                        Ev = new EventBuffer(),
                        Commands = cmds,
                        VerificationHook = c => { },
                    };
                    Tick.RunOn(ctx);
                    w = ctx.S;
                }
                return w;
            }

            // 前半 4 ティックは控えめ、後半 4 ティックは 4 倍 ⇒ 成長率は正
            var up = Run(Run(s, 4, baseAmt), 4, baseAmt * 4);
            Fx? gUp = IndustryAggregate.Growth8(up);
            // 前半 4 ティックは多く、後半 4 ティックは止める ⇒ 成長率は負
            var down = Run(Run(s, 4, baseAmt * 4), 4, 0);
            Fx? gDown = IndustryAggregate.Growth8(down);

            _o.WriteLine($"業界 capex 成長率: 増やした {gUp?.Raw * 10000 / Fx.OneRaw}bp"
                       + $" ／ 止めた {gDown?.Raw * 10000 / Fx.OneRaw}bp");
            Assert.NotNull(gUp);
            Assert.NotNull(gDown);
            Assert.True(gUp!.Value.Raw > 0, "capex を増やしたのに成長率が正にならない");
            Assert.True(gDown!.Value.Raw < 0, "capex を止めたのに成長率が負にならない");
            Assert.True(gUp.Value.Raw > gDown.Value.Raw);
        }

        /// <summary>
        /// **`O_industry` が実際に動くこと。**〔`q_ref` のときと同じ規律 ——
        /// 全数が緑でも、その変数に主張する検査が無ければ「誰も見ていない」だけである〕
        /// **capex を増やした世界のほうが産業への不満が小さい**（方向で書く）。
        /// </summary>
        [Fact]
        public void DC17_OIndustry_ActuallyMoves_AndFallsWhenCapexGrows()
        {
            int IIndustry = Carrier.Core.Politics.OpinionModel.IIndustry;
            var player = new EntityId(1);
            long baseAmt = NetworkPhysics.CoverageDenominatorRaw(0) / 40;

            long Run(long earlyAmt, long lateAmt)
            {
                var w = WithoutAiMaintenance(NewGameWorld.Create(6161L, Difficulty.Standard));
                for (int t = 0; t < 12; t++)
                {
                    long want = t < 6 ? earlyAmt : lateAmt;
                    Money cap = Tick.CapexCap(w, player);
                    long a = Math.Min(want, Math.Max(0, cap.Raw));
                    var cmds = a > 0
                        ? new ICommand[] { new PlaceCapex(player, t % Dim.Markets, 0, new Money(a)) }
                        : Array.Empty<ICommand>();
                    var ctx = new TickCtx
                    {
                        S = w.Clone(),
                        Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                        Ev = new EventBuffer(),
                        Commands = cmds,
                        VerificationHook = c => { },
                    };
                    Tick.RunOn(ctx);
                    w = ctx.S;
                }
                return w.Opinion[IIndustry].Raw;
            }

            long accelerating = Run(baseAmt, baseAmt * 5);   // 後半で投資を増やす
            long stalling = Run(baseAmt * 5, 0);             // 後半で投資を止める

            _o.WriteLine($"O_industry: 加速 {accelerating * 1000 / Fx.OneRaw}‰"
                       + $" ／ 失速 {stalling * 1000 / Fx.OneRaw}‰");
            Assert.NotEqual(accelerating, stalling);          // 凍っていない
            Assert.True(accelerating < stalling,
                $"投資を増やしたのに産業への不満が減らない（加速 {accelerating} / 失速 {stalling}）");
        }

        [Fact]
        public void DC17_IndustryCapexHist_SurvivesTheRoundTrip()
        {
            var s = NewGameWorld.Create(70L, Difficulty.Standard);
            for (int i = 0; i < Dim.IndustryCapexHistLen; i++) s.IndustryCapexHist[i] = new Money(1_000 + i);

            byte[] blob = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(blob);
            for (int i = 0; i < Dim.IndustryCapexHistLen; i++)
                Assert.Equal(s.IndustryCapexHist[i].Raw, back.IndustryCapexHist[i].Raw);

            var cl = s.Clone();
            cl.IndustryCapexHist[0] = new Money(-1);
            Assert.NotEqual(-1, s.IndustryCapexHist[0].Raw);
        }

        /// <summary>当ティックの料金収入（`StepAdStock` の入力）。記帳はしない。</summary>
        private static Money[] ReadOnlyRevenue(WorldState s)
        {
            var rev = new Money[Dim.Companies];
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money acc = Money.Zero;
                for (int m = 0; m < Dim.Markets; m++)
                for (int seg = 0; seg < Dim.Segments; seg++)
                {
                    int k = WorldState.IdxCMS(c, m, seg);
                    if (s.SubN[k] > 0) acc += new Money(s.SubN[k]) * s.P[k].Raw;
                }
                rev[c] = acc;
            }
            return rev;
        }

        [Theory]
        [InlineData(0, true)]           // 広告費ゼロ ＝ 正当な意思決定
        [InlineData(400, true)]         // 既定（4.0%）
        [InlineData(10_000, true)]      // 形式的な天井（売上の 100%）
        [InlineData(-1, false)]
        [InlineData(10_001, false)]
        [InlineData(long.MaxValue, false)]
        public void M6_33_SetAdBudget_AcceptsOnlyTheContractDomain(long bps, bool accepted)
        {
            var s = M2Fixture.Create(Seed);
            long before = s.AdBudget[0].Raw;
            var (next, _, ctx) = M2Fixture.Step(s, new SetAdBudget(new EntityId(1), bps));

            bool rejected = false;
            for (int i = 0; i < ctx.Rejected.Count; i++)
                if (ctx.Rejected[i].Reason == ReasonCode.AdBudgetOutOfRange) rejected = true;

            _o.WriteLine($"bps={bps}: 受理={!rejected} ad_budget {before} → {next.AdBudget[0].Raw}");
            if (accepted)
            {
                Assert.False(rejected, $"bps={bps} は C-04 の定義域内なのに拒否された");
                Assert.Equal(bps, next.AdBudget[0].Raw);
            }
            else
            {
                Assert.True(rejected, $"bps={bps} が定義域外なのに受理された（M6-33 の再発）");
                Assert.Equal(before, next.AdBudget[0].Raw);   // 状態を 1 ビットも汚していない
            }
        }

        [Fact]
        public void M6_33_FiringProof_WithoutTheUpperBound_TheTickWouldThrow()
        {
            var revenue = new Money(5_000_000L * EconParams.ArpuBase);   // 現実的な売上高

            // 上限の内側（10,000 bp）は落ちない
            Money ok = Round.Ceil(revenue, GameConstants.AdBudgetMaxBps, 10_000);
            Assert.Equal(revenue.Raw, ok.Raw);                            // 100% ＝ 売上高そのもの

            // 上限の外側は `NarrowToInt64` で落ちる ＝ 検証が無ければティックが落ちていた
            var ex = Assert.Throws<OverflowException>(
                () => Round.Ceil(revenue, long.MaxValue, 10_000));
            _o.WriteLine($"上限なしの帰結: {ex.GetType().Name}（P-04 とオークション入札余力の 2 経路で発生する）");

            // 負値は今日は計上されない（消費点の `adBps > 0` ガード）。**事実として記録する。**
            Assert.True(Round.Ceil(revenue, -1, 10_000).Raw < 0,
                "負の bps は負の金額を作る —— 計上点のガードが外れた瞬間に現金の湧き出しになる");
        }

        // ══════════════════════════════════════════════════════════════════════════
        // Phase C① `C-07 SwitchGeneration`（判定記録 92）
        // ══════════════════════════════════════════════════════════════════════════

        [Theory]
        [InlineData(0, true)]            // 目標なし ＝ 正当な意思決定
        [InlineData(8_500, true)]        // A-19 の目安（genmix ≥ 0.85）
        [InlineData(10_000, true)]       // 上限（genmix 100%）
        [InlineData(-1, false)]
        [InlineData(10_001, false)]
        [InlineData(int.MaxValue, false)]   // `TargetGenMix` は `int`（`long.MaxValue` は代入できない）
        public void SwitchGeneration_AcceptsOnlyTheContractDomain_GenMixBps(int bps, bool accepted)
        {
            var s = M2Fixture.Create(Seed);
            long before = s.TargetGenMix[0];
            var (next, _, ctx) = M2Fixture.Step(s, new SwitchGeneration(new EntityId(1), bps));

            bool rejected = false;
            for (int i = 0; i < ctx.Rejected.Count; i++)
                if (ctx.Rejected[i].Reason == ReasonCode.GenMixOutOfRange) rejected = true;

            _o.WriteLine($"bp={bps}: 受理={!rejected} target_gen_mix {before} → {next.TargetGenMix[0]}");
            if (accepted)
            {
                Assert.False(rejected, $"bp={bps} は C-07 の定義域内なのに拒否された");
                Assert.Equal(bps, next.TargetGenMix[0]);
            }
            else
            {
                Assert.True(rejected, $"bp={bps} が定義域外なのに受理された");
                Assert.Equal(before, next.TargetGenMix[0]);   // 状態を 1 ビットも汚していない
            }
        }

        [Fact]
        public void SwitchGeneration_IsDispatched_NotImplementedIsNotReturned()
        {
            var s = M2Fixture.Create(Seed);
            var (_, _, ctx) = M2Fixture.Step(s, new SwitchGeneration(new EntityId(1), 8_500));

            bool notImplemented = false;
            for (int i = 0; i < ctx.Rejected.Count; i++)
                if (ctx.Rejected[i].Reason == ReasonCode.NotImplemented) notImplemented = true;

            Assert.False(notImplemented,
                "SwitchGeneration が NotImplemented で棄却された —— Tick.cs T1 の case が失われている（M6-8 の再発）");
        }

        [Fact]
        public void SubscriberStep_IsDeterministic_AndSeedIndependent()
        {
            long[] Run(long seed)
            {
                var s = Level(seed);
                for (int m = 0; m < Dim.Markets; m++)
                    Place(s, Player, m, NetworkPhysics.CoverageDenominatorRaw(m) / 2);
                RefreshCoverage(s);
                // 世代の乱数だけは seed 依存 ∴ 比較のため初代に揃える
                for (int g = 0; g < Dim.Gens; g++) s.GenPerf[g] = Fx.One;
                SubscriberChoice.Step(s);
                return (long[])s.SubN.Clone();
            }

            long[] a = Run(1), b = Run(1), c = Run(999_983);
            Assert.Equal(a, b);
            Assert.Equal(a, c);
            _o.WriteLine($"126 セルが seed 1 と 999983 で完全一致（先頭 {a[0]}）");
        }
    }
}

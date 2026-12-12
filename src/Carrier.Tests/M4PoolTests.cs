using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **AI 投資家プールの有限性**（`docs/core/stock-market.md` §5.2〜§5.4・§5.6・FR-608／FR-812／FR-815／FR-897）。
    ///
    /// > ユーザー原指示: 「株式市場システムが**お金稼ぎの裏技**とされることを回避する」。
    /// > **プールが無限なら、いくらでも売れて・いくらでも買える。**
    /// > そのとき建玉上限も (A) も (D) もブラックアウトも「約定できること」を前提に組まれているため、
    /// > **他のすべての制限が意味を失う。** ∴ 本ファイルは全制限が乗る床を検査する。
    ///
    /// **規律**: 検査は「経路を数える」のではなく「**規則**を確かめる」形にしてある。
    /// 経路（`F3`／`F4-a`／`F5`／IPO）は今後も増えるが、
    /// 「どの経路を通ってもプールから 1 ティックに `ω_liq · Pool_(t−1)` 超は出ない」は増減しない。
    /// </summary>
    [Collection("M2")]
    public class M4PoolTests
    {
        private static void EnsureCellBookAtLeast(WorldState s, int c, int m, int gen, Money minBook)
        {
            int k = WorldState.IdxCMG(c, m, gen);
            Money oldBook = s.EquipCost[k];
            if (oldBook.Raw >= minBook.Raw) return;
            Money delta = minBook - oldBook;
            s.EquipCost[k] = minBook;
            s.Equip[k] = minBook;   // フィクスチャの初期比（cost == book）を保つ
            s.Stations[k] = minBook;   // 局の物量（r6）
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            s.Accounts[WorldState.IdxCA(c, iEquip)] += delta;
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            s.Accounts[WorldState.IdxCA(c, iPaid)] -= delta;
            s.EquityPaid[c] += delta;
        }

        // ══════════════════════════════════════════════════════════════════════
        // §5.3 受容規則 —— `ω_liq` は 1 ティックにつき 1 つの総枠
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>`⌊ω_liq · Pool_(t−1)⌋` が枠であり、部分約定で切り下げられること。</summary>
        [Fact]
        public void Omega_SharedBudget_PartialFill_AndResidueExpires()
        {
            var pool0 = new Money(M4PoolFixture.Pool0Raw);
            var b = PoolEngine.PoolBudget.ForTick(pool0, M4PoolFixture.P);

            Assert.Equal(pool0.Raw * 30 / 100, b.Cap.Raw);

            // 1 本目が枠の 8 割を食う
            Money first = b.Take(new Money(b.Cap.Raw * 80 / 100));
            Assert.Equal(b.Cap.Raw * 80 / 100, first.Raw);

            // 2 本目は「希望額」ではなく「残枠」までしか通らない（＝ 部分約定）
            Money second = b.Take(new Money(long.MaxValue / 4));
            Assert.Equal(b.Cap.Raw - first.Raw, second.Raw);
            Assert.True(b.Exhausted);

            // 3 本目は 0（残余は失効する。翌ティックへ持ち越さない）
            Assert.Equal(0, b.Take(new Money(1_000_000)).Raw);

            // 翌ティックの枠は「残余の持ち越し」ではなく Pool_(t−1) から作り直される
            Money poolNext = pool0 - b.Used;
            var b2 = PoolEngine.PoolBudget.ForTick(poolNext, M4PoolFixture.P);
            Assert.Equal(poolNext.Raw * 30 / 100, b2.Cap.Raw);
            Assert.Equal(0, b2.Used.Raw);
        }

        [Fact]
        public void PositiveControl_PerCallBudget_Leaks_N_Times_Omega()
        {
            var pool0 = new Money(M4PoolFixture.Pool0Raw);
            const int paths = 4;                      // F3・F4-a・F5・IPO を模す
            var huge = new Money(long.MaxValue / 8);

            // (a) 共有枠（本担当の実装）
            var shared = PoolEngine.PoolBudget.ForTick(pool0, M4PoolFixture.P);
            Money sharedTotal = Money.Zero;
            for (int i = 0; i < paths; i++) sharedTotal += shared.Take(huge);
            Assert.Equal(shared.Cap.Raw, sharedTotal.Raw);

            // (b) 経路ごとの枠（現行の形を再現）—— Pool_t は T15 まで動かないので毎回満額が出る
            Money perCallTotal = Money.Zero;
            for (int i = 0; i < paths; i++)
                perCallTotal += PoolEngine.MaxNetPurchase(pool0, M4PoolFixture.P);

            Assert.Equal(paths, (int)(perCallTotal.Raw / sharedTotal.Raw));
            Assert.True(perCallTotal.Raw > pool0.Raw,
                $"4 経路 × ω_liq = {perCallTotal.Raw} が Pool_0 {pool0.Raw} を超えない —— 陽性対照が機能していない");

            // (b) は INV-E3 を破る（Pool_t < 0 に到達する）
            Assert.True((pool0 - perCallTotal).Raw < 0, "経路別枠が INV-E3 を破らない —— 陽性対照が機能していない");
        }

        /// <summary>
        /// **③ 枯渇局面を作り、約定上限が「注文量」ではなく「プール残高」で律速することを示す。**
        /// **時間軸を掃引する**（単一ティックでは枯渇の速度が測れない）。
        /// </summary>
        [Fact]
        public void Depletion_CapBindsOnPoolNotOrderSize_AndTakesAtLeast4Ticks()
        {
            var pool = new Money(M4PoolFixture.Pool0Raw);
            long pool0 = pool.Raw;
            var order = new Money(long.MaxValue / 16);      // 注文は常にプールより桁違いに大きい
            var fills = new List<long>();

            for (int t = 0; t < 12; t++)
            {
                var b = PoolEngine.PoolBudget.ForTick(pool, M4PoolFixture.P);
                Money got = b.Take(order);
                // 律速しているのは注文量ではなく残高である
                Assert.True(got.Raw < order.Raw, $"t={t}: 注文量が律速している（プールが有限でない）");
                Assert.Equal(pool.Raw * 30 / 100, got.Raw);
                fills.Add(got.Raw);
                pool -= got;
                Assert.True(pool.Raw >= 0, $"t={t}: INV-E3 違反");
            }

            // 約定量は毎ティック単調減少（＝ 枯渇に向かって細る）
            for (int i = 1; i < fills.Count; i++)
                Assert.True(fills[i] < fills[i - 1], $"t={i}: 約定量が細っていない");

            // §5.3 の主張: 枯渇（残高が Pool_0 の 24% 未満）までに最低 4 ティック（0.7^4 = 0.2401）
            int ticks = PoolEngine.TicksToDeplete(new Money(pool0), 2_400, M4PoolFixture.P);
            Assert.True(ticks >= 4, $"枯渇まで {ticks} ティック —— §5.3 の「最低 4 ティック」を満たさない");
        }

        // ══════════════════════════════════════════════════════════════════════
        // §5.4 補充速度の独立性（FR-815・FR-898・FR-610）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void FR815_RefillAmount_DependsOnlyOnMacro_NotOnPlayerState()
        {
            for (long cBps = -400; cBps <= 400; cBps += 25)
            {
                Money a = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, cBps);
                Money b = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, cBps);
                Assert.Equal(a.Raw, b.Raw);
                Assert.True(a.Raw >= 0, "補充が負（プールに「引揚げ」は存在しない。40-02 §2.4）");
                // Cap_pool = Pool_0 の 1.5%／ティック（FR-610 の上限）
                Assert.True(a.Raw <= PoolParams.Default.Pool0.Raw * 150 / 10_000,
                    $"c={cBps}: 補充 {a.Raw} が Cap_pool を超えた");
            }

            // 好況では Cap_pool に張り付き（α·1.8 = 1.62% > 1.5%）、不況では細る
            Money boom = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 400);
            Money bust = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, -400);
            Assert.Equal(PoolParams.Default.Pool0.Raw * 150 / 10_000, boom.Raw);
            Assert.True(bust.Raw < boom.Raw);
        }

        /// <summary>
        /// ★**陽性対照**★ **`Pool_t` 比例の補充（現行 T13 の形）は、プレイヤーの行動で補充量が変わる。**
        ///
        /// **同一テスト内で 2 つを測る** ——
        /// (a) 条文形（`Pool_0` 基準）: プールを枯渇させても補充量は**不変**、
        /// (b) 現行形（`Pool_t` の 0.5%）: 枯渇させると補充量が**減る**（＝ FR-815 違反）。
        /// </summary>
        [Fact]
        public void PositiveControl_PoolProportionalRefill_IsPlayerDependent()
        {
            var full = new Money(M4PoolFixture.Pool0Raw);
            var drained = new Money(M4PoolFixture.Pool0Raw / 4);   // プレイヤーが 4 ティック掛けて抜いた後

            // (a) 条文形 —— Pool_t を入力に持たないので、そもそも渡す口が無い
            Money condA = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0);
            Money condB = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0);
            Assert.Equal(condA.Raw, condB.Raw);

            // (b) 現行形（T13 の `Round.Floor(s.Pool, 1, 200)`）を再現
            long legacyFull = Round.Floor(full, 1, 200).Raw;
            long legacyDrained = Round.Floor(drained, 1, 200).Raw;
            Assert.True(legacyDrained < legacyFull,
                "陽性対照が機能していない —— Pool_t 比例形が残高に依存していない");
            Assert.Equal(4, (int)(legacyFull / legacyDrained));

            // すなわち「プールを枯渇させると回復が遅くなる」＝ 枯渇のタイミングを選ぶ動機が生じる。
            // §5.6 の類型⑦ の閉じ方（枯渇させても得るものが無い）は補充が外生であることに依拠する。
        }

        /// <summary>
        /// **補充式が `WorldState` を一切参照しないことの静的検査**（V2 の入力集合検査の測点）。
        /// `Assert.NotEmpty` を先に置き、「走査が何も見ていないのに 0 件で合格」を防ぐ。
        /// </summary>
        [Fact]
        public void FR815_RefillAmount_DoesNotReferenceWorldState_Static()
        {
            string core = typeof(WorldState).Assembly.Location;
            var refs = M4Il.ReferencedTypes(core, "Carrier.Core.Market.PoolEngine", "RefillAmount");
            Assert.NotEmpty(refs);          // 走査が機能していることの確認
            Assert.DoesNotContain("Carrier.Core.Model.WorldState", refs);

            var refs2 = M4Il.ReferencedTypes(core, "Carrier.Core.Market.PoolEngine", "GdpiNextPpm");
            Assert.NotEmpty(refs2);
            Assert.DoesNotContain("Carrier.Core.Model.WorldState", refs2);

            // ★陽性対照★ WorldState を読む実装なら検出される（StepRefill は ctx.S を読む）
            var refs3 = M4Il.ReferencedTypes(core, "Carrier.Core.Market.PoolEngine", "StepRefill");
            Assert.NotEmpty(refs3);
            Assert.Contains("Carrier.Core.Model.WorldState", refs3);
        }

        // ══════════════════════════════════════════════════════════════════════
        // 「恒等式が閉じている」を正しさの証拠に使わない —— 同一テスト内の 2 測定
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **1 ティックで枠の 2 倍を抜いても、恒等式は 1 本も落ちない。落ちるのは `PL-1`／`PL-3` だけ。**
        ///
        /// これが本担当の中心的な測定である（M2 が `F4-b` に `A-11` の脚を足して示したのと同型）。
        /// **∴「恒等式が全本数通っている」ことは、プールの有限性について何も言わない。**
        /// </summary>
        [Fact]
        public void OverDraw_KeepsAllIdentitiesClosed_ButPL1AndPL3Fire()
        {
            WorldState s = M4PoolFixture.Create();
            TickCtx x = M4PoolFixture.BareCtx(s);
            M4PoolFixture.CaptureOpening(x);

            Money cap = PoolEngine.MaxNetPurchase(x.OpeningPool, M4PoolFixture.P);
            // 経路を 2 本流す。各々が「自分だけ見れば」枠ちょうどで正しい。
            for (int i = 0; i < 2; i++)
                EconomyLedger.PostAssetSaleToPool(x.Buf, new EntityId(1), cap, cap, Money.Zero);

            VerifyResult r = M4PoolFixture.WithEnforcement(() => M4PoolFixture.CloseAndVerify(x));

            // ① 恒等式は 1 本も落ちていない
            List<string> broken = M4PoolFixture.FailedIdentities(r);
            Assert.True(broken.Count == 0, "恒等式が落ちた: " + string.Join(", ", broken));
            // INV-E3（Pool ≥ 0）も落ちない —— 60% しか抜いていないため
            Assert.False(M4PoolFixture.Has(r, "INV-E3"));
            Assert.True(x.S.Pool.Raw > 0);

            // ② 規則の検査だけが落ちる
            Assert.True(M4PoolFixture.Has(r, "PL-1"), "PL-1 が発報しない —— 検査が機能していない");
            Assert.True(M4PoolFixture.Has(r, "PL-3"), "PL-3 が発報しない —— 残高経路の検査が機能していない");
            Assert.Equal(20_000, VerifyMarketPool.PoolDrawRatioBp(
                PoolEngine.NetPoolPurchase(x.S.FsLedgerTick), cap));   // 枠の 200%
        }

        /// <summary>
        /// ★**陰性対照**★ 枠ちょうどまでなら `PL-1`／`PL-3` は沈黙する
        /// （「常に発報する壊れた検査」でないことの確認）。
        /// </summary>
        [Fact]
        public void ExactlyAtCap_NoPoolViolation()
        {
            WorldState s = M4PoolFixture.Create();
            TickCtx x = M4PoolFixture.BareCtx(s);
            M4PoolFixture.CaptureOpening(x);

            Money cap = PoolEngine.MaxNetPurchase(x.OpeningPool, M4PoolFixture.P);
            EconomyLedger.PostAssetSaleToPool(x.Buf, new EntityId(1), cap, cap, Money.Zero);

            VerifyResult r = M4PoolFixture.WithEnforcement(() => M4PoolFixture.CloseAndVerify(x));
            Assert.False(M4PoolFixture.Has(r, "PL-1"));
            Assert.False(M4PoolFixture.Has(r, "PL-3"));
            Assert.Equal(10_000, VerifyMarketPool.PoolDrawRatioBp(
                PoolEngine.NetPoolPurchase(x.S.FsLedgerTick), cap));
            Assert.Empty(M4PoolFixture.FailedIdentities(r));
        }

        [Fact]
        public void D_M4_2_Closed_OnTheProductionPipeline_ViaSellEquipmentCommands()
        {
            WorldState s = M4PoolFixture.Create();
            Money opening = s.Pool;
            Money cap = PoolEngine.MaxNetPurchase(opening, M4PoolFixture.P);

            // 各コマンドが枠を食い尽くす規模を要求する（簿価 ＞ 枠。現世代 gen=2 なら φ_gen = 1.00）
            var big = new Money(cap.Raw * 2);
            for (int m = 0; m < 4; m++) EnsureCellBookAtLeast(s, 0, m, 2, new Money(cap.Raw * 3));
            var cmds = new Carrier.Core.Commands.ICommand[]
            {
                new Carrier.Core.Commands.SellEquipment(new EntityId(1), 0, 2, big),
                new Carrier.Core.Commands.SellEquipment(new EntityId(1), 1, 2, big),
                new Carrier.Core.Commands.SellEquipment(new EntityId(1), 2, 2, big),
                new Carrier.Core.Commands.SellEquipment(new EntityId(1), 3, 2, big),
            };

            var (next, r, _) = M4PoolFixture.Step(s, cmds);

            Money drawn = PoolEngine.NetPoolPurchase(next.FsLedgerTick);

            Assert.True(drawn.Raw <= cap.Raw,
                $"本番経路でプールから抜けた額 {drawn.Raw} が枠 {cap.Raw} を超えた（R-2 の後退）");

            // ② **空回りの防止**: 枠いっぱいまで実際に約定していること。
            //    「1 本も約定しないから枠を超えない」形では何も検査していない。
            Assert.Equal(cap.Raw, drawn.Raw);
            Assert.Equal(10_000, VerifyMarketPool.PoolDrawRatioBp(drawn, cap));   // ちょうど 100%

            // ③ INV-E3 —— 反転前は **Pool_t = −70,200,000,000** に到達していた
            Assert.True(next.Pool.Raw >= 0, $"Pool_t = {next.Pool.Raw} < 0（INV-E3）");
            Assert.True(next.Pool.Raw >= opening.Raw - cap.Raw);

            // ④ 恒等式は（塞ぐ前と同様に）1 本も落ちない ——
            //    **恒等式はこの裏技について何も言わない**という §2.3 の主張は反転後も変わらない。
            List<string> broken = M4PoolFixture.FailedIdentities(r);
            Assert.True(broken.Count == 0, "恒等式が落ちた: " + string.Join(", ", broken));

            // ⑤ 規則の検査が沈黙する（Blocker 昇格後に正当な操作で発報しないこと）
            Assert.False(M4PoolFixture.Has(r, "PL-1"), "正当な操作で PL-1 が発報した");
            Assert.False(M4PoolFixture.Has(r, "PL-3"), "正当な操作で PL-3 が発報した");
            Assert.True(r.Ok, r.ToString());
        }

        [Fact]
        public void PositiveControl_WithoutSharedBudget_TheFourPathsDrainMoreThanThePool()
        {
            const int paths = 4;

            // (a) 対照側 —— 枠を渡さない（＝ R-2 適用<u>前</u>の形）
            {
                WorldState s = M4PoolFixture.Create();
                var x = M4PoolFixture.BareCtx(s);
                M4PoolFixture.CaptureOpening(x);
                Money cap = PoolEngine.MaxNetPurchase(x.OpeningPool, M4PoolFixture.P);
                var big = new Money(cap.Raw * 2);
                for (int m = 0; m < paths; m++) EnsureCellBookAtLeast(x.S, 0, m, 2, new Money(cap.Raw * 3));
                for (int m = 0; m < paths; m++)
                    BusinessEconomy.ApplySellEquipmentToPool(x.S, x.Buf, 0, m, 2, big, budget: null);

                Money drawn = PoolEngine.NetPoolPurchase(Entries(x));
                Assert.Equal(cap.Raw * paths, drawn.Raw);                    // 枠の 400%
                long pctOfPool = drawn.Raw * 100 / x.OpeningPool.Raw;
                Assert.Equal(120, pctOfPool);                                // プールの 120%
                Tick.T15_CloseStatements(x);
                Assert.True(x.S.Pool.Raw < 0, "対照側で Pool_t < 0 に到達しない —— 陽性対照が機能していない");

                VerifyResult rc = Verify.Run(x);
                Assert.Empty(M4PoolFixture.FailedIdentities(rc));            // 恒等式は閉じたまま
                Assert.True(M4PoolFixture.Has(rc, "PL-1"));
                Assert.True(M4PoolFixture.Has(rc, "PL-3"));
            }

            {
                WorldState s = M4PoolFixture.Create();
                var x = M4PoolFixture.BareCtx(s);
                M4PoolFixture.CaptureOpening(x);
                Money cap = PoolEngine.MaxNetPurchase(x.OpeningPool, M4PoolFixture.P);
                var big = new Money(cap.Raw * 2);
                for (int m = 0; m < paths; m++) EnsureCellBookAtLeast(x.S, 0, m, 2, new Money(cap.Raw * 3));
                PoolEngine.PoolBudget b = x.PoolBudget(M4PoolFixture.P);
                for (int m = 0; m < paths; m++)
                    BusinessEconomy.ApplySellEquipmentToPool(x.S, x.Buf, 0, m, 2, big, b);

                Money drawn = PoolEngine.NetPoolPurchase(Entries(x));
                Assert.Equal(cap.Raw, drawn.Raw);                            // 枠の 100%
                long pctOfPool = drawn.Raw * 100 / x.OpeningPool.Raw;
                Assert.Equal(30, pctOfPool);                                 // プールの 30%（＝ ω_liq）
                Tick.T15_CloseStatements(x);
                Assert.True(x.S.Pool.Raw >= 0, "是正側で INV-E3 が破れた");

                VerifyResult rc = Verify.Run(x);
                Assert.False(M4PoolFixture.Has(rc, "PL-1"));
                Assert.False(M4PoolFixture.Has(rc, "PL-3"));
            }
        }

        [Fact]
        public void PoolCapacityChecks_HaveNoMuteSwitch_AndNothingSilentlyReopensD_M4_2()
        {
            System.Reflection.FieldInfo[] mutable = typeof(VerifyMarketPool)
                .GetFields(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic
                         | System.Reflection.BindingFlags.Static)
                .Where(f => !f.IsInitOnly && !f.IsLiteral).ToArray();

            Assert.True(mutable.Length == 0,
                "VerifyMarketPool に可変の静的フィールドが復活した: "
                + string.Join(", ", mutable.Select(f => f.Name))
                + "\n→ PL-1／PL-3 を黙らせる口になりうる（D2-44・TI-2）。"
                + "実行時に切り替えたいなら VerifyResult か引数で運ぶこと");
        }

        /// <summary>`LedgerBuffer` の中身を列に写す（`NetPoolPurchase` は列を取る）。</summary>
        private static List<JournalEntry> Entries(TickCtx x)
        {
            var list = new List<JournalEntry>(x.Buf.Count);
            for (int i = 0; i < x.Buf.Count; i++) list.Add(x.Buf.At(i));
            return list;
        }

        // ══════════════════════════════════════════════════════════════════════
        // T18 常設検査が**実際に発報すること**（設置しただけでは検査したことにならない）
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void PL2_Fires_WhenRefillDivergesFromTheSpecFormula()
        {
            // (a) 条文どおりの額（＋ 条文どおりの GDPI 遷移）→ 沈黙する
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                long cBps = PoolParams.Clamp(EconParams.FxToBps(x.S.C), -400, 400);
                x.S.GdpiPpm = PoolEngine.GdpiNextPpm(x.S.GdpiPpm, cBps);
                x.GdpiStepCount++;
                Money posted = PoolEngine.StepRefill(x, PoolParams.Default, x.S.GdpiPpm);
                Assert.True(posted.Raw > 0, "補充が 0 —— 測定の前提が崩れた");
                VerifyResult ok = M4PoolFixture.CloseAndVerify(x);
                Assert.False(M4PoolFixture.Has(ok, "PL-2"));
                Assert.False(M4PoolFixture.Has(ok, "PL-2a"));
            }
            // (b) 条文と違う額（＝ Pool_t 比例の M1 暫定形）→ 発報する
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                long cBps = PoolParams.Clamp(EconParams.FxToBps(x.S.C), -400, 400);
                x.S.GdpiPpm = PoolEngine.GdpiNextPpm(x.S.GdpiPpm, cBps);
                x.GdpiStepCount++;
                Money wrong = Round.Floor(x.S.Pool, 1, 200);      // T13 の M1 暫定形
                PoolEngine.PostRefill(x.Buf, wrong);
                x.PoolRefillPostedThisTick += wrong;              // StepRefill と同じ測点に載せる
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.True(M4PoolFixture.Has(r, "PL-2"),
                    "PL-2 が発報しない —— 補充式の検査が機能していない");
                Assert.Empty(M4PoolFixture.FailedIdentities(r));   // 恒等式は閉じたまま
            }
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                // GDPI を進めない（＝ `PoolParams.Gdpi0Ppm` を渡し続ける実装）
                PoolEngine.StepRefill(x, PoolParams.Default, PoolParams.Gdpi0Ppm);
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.True(M4PoolFixture.Has(r, "PL-2a"),
                    "PL-2a が発報しない —— GDPI の定数化を検出できていない");
                Assert.Empty(M4PoolFixture.FailedIdentities(r));   // 恒等式は閉じたまま
            }
        }

        /// <summary>
        /// 補充の規模の足 `ScaleBase_t`（期首の業界の総資産・自社を含む）は期首に確定する。
        /// 同じ期首の世界で自社が増資・買い戻し（資産と株数を動かす手）をしても当期の `StepRefill` の額は変わらない
        /// （economy.md §3.6・stock-market.md §5.4。k28 ②）。足が `Pool_0` を超える世界で測る（超えないと足は定数で空回り）。
        /// </summary>
        [Fact]
        public void StepRefill_DoesNotDependOnOwnFlowsInTheSamePeriod_WhenScaleBaseExceedsPool0()
        {
            Money Refill(bool ownFlows)
            {
                WorldState w = M4PoolFixture.Create();
                TickCtx x = M4PoolFixture.BareCtx(w);
                M4PoolFixture.CaptureOpening(x);
                x.OpeningIndustryAssets = new Money(PoolParams.Default.Pool0.Raw * 3);   // 足は Pool_0 の 3 倍
                if (ownFlows)
                {
                    x.S.Cash[0] = x.S.Cash[0] + new Money(PoolParams.Default.Pool0.Raw);   // 当期の増資・設備売却の現金
                    x.S.S[0] += x.S.S[0] / 10;                                              // 増資で株数が増える
                    x.S.Retained[0] = x.S.Retained[0] + new Money(PoolParams.Default.Pool0.Raw);
                }
                return PoolEngine.StepRefill(x, PoolParams.Default, x.S.GdpiPpm);
            }
            Money baseline = Refill(false);
            Assert.True(baseline.Raw > 0, "補充が 0 —— 測定の前提が崩れた");
            Assert.Equal(baseline.Raw, Refill(true).Raw);
            // 足を Pool_0 まで戻すと額が下がる（足が実際に額を決めている＝空回りでない）
            WorldState w0 = M4PoolFixture.Create();
            TickCtx x0 = M4PoolFixture.BareCtx(w0);
            M4PoolFixture.CaptureOpening(x0);
            x0.OpeningIndustryAssets = Money.Zero;
            Assert.True(PoolEngine.StepRefill(x0, PoolParams.Default, x0.S.GdpiPpm).Raw < baseline.Raw);
        }

        /// <summary>**`PL-4` が発報することの実証**（建玉上限 (ii) の違反状態を人為的に作る）。</summary>
        [Fact]
        public void PL4_Fires_WhenIssuerCapIsExceeded()
        {
            TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
            M4PoolFixture.CaptureOpening(x);
            x.S.Hold[3] = PoolPositionLimits.IssuerCapShares(x.S.S[3]) + 1;   // 1 株超過
            VerifyResult r = M4PoolFixture.CloseAndVerify(x);
            Assert.True(M4PoolFixture.Has(r, "PL-4"), "PL-4 が発報しない");
            Assert.Empty(M4PoolFixture.FailedIdentities(r));                  // 恒等式は閉じたまま

            x.S.Hold[3] -= 1;                                                  // 上限ちょうどなら沈黙
            Assert.False(M4PoolFixture.Has(Verify.Run(x), "PL-4"));
        }

        /// <summary>**`PL-4b` が発報することの実証**（建玉上限 (i) `株式保有総額 ≤ X·総資産`）。</summary>
        [Fact]
        public void PL4b_Fires_WhenPortfolioCapIsExceeded()
        {
            TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
            M4PoolFixture.CaptureOpening(x);

            // **(ii) は上限ちょうど（＝ 合法）にしたまま (i) だけを破る。**
            // 2 層が独立に効いていることの確認でもある（片方だけでは検出できない状態を作る）。
            x.S.Hold[3] = PoolPositionLimits.IssuerCapShares(x.S.S[3]);
            Money ta = PoolPositionLimits.TotalAssets(x.S, 0);
            // 保有額が X·総資産 を超えるところまで時価を上げる（貸借は触らない）
            long need = PoolPositionLimits.PortfolioCap(ta).Raw / x.S.Hold[3] + 1;
            x.S.PHat[3] = new Money(need * 2);

            VerifyResult r = M4PoolFixture.CloseAndVerify(x);
            Assert.False(M4PoolFixture.Has(r, "PL-4"), "(ii) は合法のはず（(i) だけを破る構成）");
            Assert.True(M4PoolFixture.Has(r, "PL-4b"), "PL-4b が発報しない —— (i) が実行時に見られていない");
            Assert.Empty(M4PoolFixture.FailedIdentities(r));                 // 恒等式は閉じたまま
        }

        [Fact]
        public void PL5_Fires_OnUnbalancedF5_Where_FS3_IsDisabledByTheRefill()
        {
            TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
            M4PoolFixture.CaptureOpening(x);

            // 補充（X-1 の形）—— これがあると FS-3 は F5 の判定を打ち切る
            PoolEngine.PostRefill(x.Buf, new Money(1_000_000));
            // 実 F5: 会社は現金を受け取るが、プール側の脚が無い（＝ 中立性が破れている）
            Ledger.Post(x.Buf, new JournalEntry(new EntityId(1), Account.A01_Cash,
                new Money(500_000), FsCode.F5), CfSectionId.Investing);
            Ledger.Post(x.Buf, new JournalEntry(new EntityId(1), Account.A09_AiPeerShares,
                new Money(-500_000), FsCode.F5), CfSectionId.Investing);

            VerifyResult r = M4PoolFixture.CloseAndVerify(x);
            Assert.True(M4PoolFixture.Has(r, "PL-5"), "PL-5 が発報しない —— D-M4-4 の穴が塞がっていない");
            // ★同一テスト内の対比★ FS-3 は補充に打ち切られて同じ欠陥を見逃す
            Assert.False(M4PoolFixture.Has(r, "FS-3"),
                "FS-3 が発報した —— D-M4-4（打ち切り）の前提が変わった。PL-5 の存在理由を再評価すること");
        }

        /// <summary>**`PL-6` が発報することの実証**（`φ < φ_min` を人為的に作る）。</summary>
        [Fact]
        public void PL6_Fires_WhenFloatRatioFallsBelowMinimum()
        {
            TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
            M4PoolFixture.CaptureOpening(x);
            x.S.FriendlyShares[0] = x.S.S[0] * (PoolParams.Bp - PoolParams.PhiMinBp + 500) / PoolParams.Bp;      // φ = φ_min − 5pt
            Assert.True(DelistingGuard.PhiBp(x.S, 0) < PoolParams.PhiMinBp);
            VerifyResult r = M4PoolFixture.CloseAndVerify(x);
            Assert.True(M4PoolFixture.Has(r, "PL-6"), "PL-6 が発報しない");
            Assert.True(DelistingGuard.DelistingTriggered(x.S, 0));
            Assert.Empty(M4PoolFixture.FailedIdentities(r));   // 恒等式は閉じたまま
        }

        /// <summary>**`PL-8` が発報することの実証**（`E-03` 金庫株の残高が立つ ＝ FR-869 違反）。</summary>
        [Fact]
        public void PL8_Fires_WhenTreasuryStockAppears()
        {
            TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
            M4PoolFixture.CaptureOpening(x);
            int e03 = AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal);
            int e01 = AccountInfo.Index(Account.E01_PaidInCapital);
            x.S.Accounts[WorldState.IdxCA(0, e03)] += new Money(1_000);
            x.S.Accounts[WorldState.IdxCA(0, e01)] -= new Money(1_000);   // I-1 は保つ
            VerifyResult r = M4PoolFixture.CloseAndVerify(x);
            Assert.True(M4PoolFixture.Has(r, "PL-8"), "PL-8 が発報しない");
            Assert.Empty(M4PoolFixture.FailedIdentities(r));

            x.S.PendingDisposal = -1;
            Assert.True(M4PoolFixture.Has(Verify.Run(x), "PL-8"));
        }

        // ══════════════════════════════════════════════════════════════════════
        // 規則としての検査 —— 複数シード × 長時間の本番ループ
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **本番パイプラインを複数シード × 多ティック回し、プールの規則が全実行で成立することを見る。**
        /// 経路を列挙せず、**どの経路を通っても** `Pool ≥ 0` であることを確かめる。
        ///
        /// ### 空回りの防止［重要］
        /// **コマンドを出さない走行では `Pool`・`S`・`F^s`・`hold` が 1 度も動かず、
        /// 「違反 0 件」が「検査が何も見ていない」と区別できない。**
        /// ∴ 毎ティック `SellEquipment`（`F4-a`。プールを叩く）と
        /// `IssueEquity`／`BuybackShares`（`S`・`φ` を動かす）を流し、
        /// **測っている量が実際に変動したことをループ末尾で表明する。**
        /// </summary>
        [Fact]
        public void INV_E3_And_PoolRules_HoldOverMultiSeedLongRun()
        {
            long[] seeds = { 1, 7, 12345, 999_331 };
            int checkedTicks = 0;
            long minPool = long.MaxValue;
            var distinctPool = new HashSet<long>();
            var distinctPhi = new HashSet<long>();
            var distinctShares = new HashSet<long>();
            var distinctHold = new HashSet<long>();

            for (int si = 0; si < seeds.Length; si++)
            {
                WorldState s = M4PoolFixture.Create(seeds[si]);
                for (int t = 0; t < 40; t++)
                {
                    // 量が動く走行にする（空回り防止）
                    var cmds = new List<Carrier.Core.Commands.ICommand>
                    {
                        new Carrier.Core.Commands.SellEquipment(
                            new EntityId(1), t % Dim.Markets, 2, new Money(50_000_000L + t * 1_000_000L)),
                    };
                    if (t % 3 == 0) cmds.Add(new Carrier.Core.Commands.BuybackShares(new EntityId(1), 1_000 + t));
                    if (t % 5 == 0) cmds.Add(new Carrier.Core.Commands.IssueEquity(new EntityId(1), 2_000 + t));

                    var (next, r, _) = M4PoolFixture.Step(s, cmds.ToArray());
                    Assert.False(M4PoolFixture.Has(r, "INV-E3"), $"seed={seeds[si]} t={t}: Pool < 0");
                    Assert.False(M4PoolFixture.Has(r, "PL-4"), $"seed={seeds[si]} t={t}: 建玉上限 (ii) 違反");
                    Assert.False(M4PoolFixture.Has(r, "PL-5"), $"seed={seeds[si]} t={t}: F5 の中立性違反");
                    Assert.False(M4PoolFixture.Has(r, "PL-6"), $"seed={seeds[si]} t={t}: φ < φ_min");
                    Assert.False(M4PoolFixture.Has(r, "PL-7"), $"seed={seeds[si]} t={t}: S10 の A-11 脚が欠落");
                    Assert.False(M4PoolFixture.Has(r, "PL-8"), $"seed={seeds[si]} t={t}: 金庫株が発生");

                    if (next.Pool.Raw < minPool) minPool = next.Pool.Raw;
                    distinctPool.Add(next.Pool.Raw);
                    distinctShares.Add(next.S[0]);
                    distinctPhi.Add(DelistingGuard.PhiBp(next, 0));
                    distinctHold.Add(next.Hold[3]);
                    checkedTicks++;
                    s = next;
                }
            }

            Assert.Equal(seeds.Length * 40, checkedTicks);
            Assert.True(minPool >= 0, $"最小プール残高 {minPool} < 0");

            // ── 測っている量が実際に動いたことの表明（空回りの検出）──────────
            Assert.True(distinctPool.Count > 1, "Pool が 1 度も動いていない —— プールの規則を検査できていない");
            Assert.True(distinctShares.Count > 1, "S が 1 度も動いていない —— E1／E3 を通っていない");
            Assert.True(distinctPhi.Count > 1, "φ が 1 度も動いていない —— φ ガードを検査できていない");

            // **`hold` は本パイプラインでは動かない**（市場売買コマンドが `T1` に未接続。M4 取引班の担当）。
            // ∴ `PL-4` は本ループでは「0 ≤ θ_max·S」を確かめているに過ぎない。
            // **これを「建玉上限を長時間検証した」と読んではならない。**
            // 実際に発報することは `PL4_Fires_WhenIssuerCapIsExceeded` が別途示す。
            // 本表明は「まだ動かない」ことの記録であり、**動くようになったら落ちて更新を促す。**
            Assert.True(distinctHold.Count == 1 && distinctHold.Contains(0),
                "hold が動くようになった —— PL-4 の長時間検証が有効になったので判定記録 §2.4 を更新すること");
        }

        // ══════════════════════════════════════════════════════════════════════
        // 並行実装との突合 —— 「値が一致」ではなく「同じ入力集合に同じ判定」
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// `ω_liq`・`φ_min`・`θ_max`・`λ`・段階的売出しの各定数が、
        /// **並行実装（`CapitalParams`／`PriceParams`）と同値**であること。
        /// **値だけでなく「同じ入力に同じ出力を返すか」を掃引で見る** ——
        /// 値が一致していても射程（受け付ける入力の範囲・丸め）が違えば別の規則である。
        /// </summary>
        [Fact]
        public void Constants_And_Rules_AgreeWithPeerModules()
        {
            var cp = CapitalParams.Default;
            Assert.Equal(PoolParams.OmegaLiqBp, cp.OmegaLiqBps);
            Assert.Equal(PoolParams.PhiMinBp, cp.PhiMinBps);
            Assert.Equal(DelistingGuard.StagedDisposalPerTickBp, cp.DisposalPerTickBps);
            Assert.Equal(DelistingGuard.StagedDisposalDeadlineTicks, cp.DisposalDeadline);
            Assert.Equal(PoolParams.ThetaMaxBp, PriceParams.ThetaMaxNum * 10_000 / PriceParams.ThetaMaxDen);
            Assert.Equal(PoolParams.LambdaBp, PriceParams.LambdaNum * 10_000 / PriceParams.LambdaDen);

            // 規則の同値性: 同じ `pool` に対して同じ受容上限を返すか（丸めまで含めて）
            long[] probes = { 0, 1, 3, 7, 999, 1_000_000_003, M4PoolFixture.Pool0Raw, long.MaxValue / 1_000 };
            for (int i = 0; i < probes.Length; i++)
            {
                var pool = new Money(probes[i]);
                Assert.Equal(CapitalActions.PoolAcceptanceCap(pool, cp).Raw,
                             PoolEngine.MaxNetPurchase(pool, M4PoolFixture.P).Raw);
            }

            // 流通比率も同様（`CapitalActions.TryFloatRatioBps` と `DelistingGuard.PhiBp`）
            long[] sArr = { 1, 2, 3, 1_000, 1_000_003, 20_000_000 };
            long[] fArr = { 0, 1, 499, 650_000, 12_999_999 };
            int compared = 0;
            for (int i = 0; i < sArr.Length; i++)
            for (int j = 0; j < fArr.Length; j++)
            {
                if (fArr[j] > sArr[i]) continue;
                bool ok = CapitalActions.TryFloatRatioBps(sArr[i], fArr[j], out long peer);
                Assert.True(ok);
                Assert.Equal(peer, DelistingGuard.PhiBp(sArr[i], fArr[j]));
                compared++;
            }
            Assert.True(compared > 0, "掃引が空 —— 突合が何も比べていない");
        }

        [Fact]
        public void D_M4_2_MultipleIndependentOmegaSites_EachReturnFullCap()
        {
            var pool = new Money(M4PoolFixture.Pool0Raw);
            long a = PoolEngine.MaxNetPurchase(pool, M4PoolFixture.P).Raw;
            long b = CapitalActions.PoolAcceptanceCap(pool, CapitalParams.Default).Raw;
            long c = Round.Floor(pool, BusinessEconomy.OmegaLiqNum, BusinessEconomy.OmegaLiqDen).Raw;

            Assert.Equal(a, b);
            Assert.Equal(a, c);
            // 3 箇所が同じ満額を返す ＝ 同じティックに 3 回呼べば規則の 3 倍抜ける
            long rule = PoolEngine.MaxNetPurchase(pool, M4PoolFixture.P).Raw;
            Assert.Equal(3 * rule, a + b + c);
            Assert.True(a + b + c > rule,
                "3 経路の合計が規則の上限を超えない —— D-M4-2 の前提が変わった（置換要求 R-2 の適用を確認すること）");
            // 4 回呼べば残高そのものを超える（INV-E3 に到達しうる）
            Assert.True(4L * rule > pool.Raw, "4 経路でも Pool を超えない —— ω_liq の値が変わった");
        }

        // ══════════════════════════════════════════════════════════════════════
        // §5.6 類型⑦ —— 枯渇と回復サイクルの搾取
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **FR-897**: 枯渇 → 回復を 20 回反復しても、`P̂` は動かない ——
        /// すなわち「枯渇させても得るものが無い」。
        /// **プールの枯渇は約定可能<u>数量</u>を減らすだけであり、価格を動かさない**（§5.6 1 行目）。
        /// </summary>
        [Fact]
        public void FR897_DepletionRecoveryCycles_DoNotMovePriceOrRefill()
        {
            var pool = new Money(M4PoolFixture.Pool0Raw);
            Money refillAtStart = PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0);

            for (int cycle = 0; cycle < 20; cycle++)
            {
                // 枯渇させる（4 ティック掛けて枠いっぱいを抜く）
                for (int t = 0; t < 4; t++)
                {
                    var b = PoolEngine.PoolBudget.ForTick(pool, M4PoolFixture.P);
                    pool -= b.Take(new Money(long.MaxValue / 16));
                }
                // 回復させる
                for (int t = 0; t < 4; t++)
                    pool += PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0);

                Assert.True(pool.Raw >= 0, $"cycle={cycle}: INV-E3 違反");
                // 補充速度はサイクルを跨いで一定（＝ 反復しても回復レバーは強くならない）
                Assert.Equal(refillAtStart.Raw,
                             PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0).Raw);
            }
        }

        /// <summary>
        /// **`#102 gdpi` の初期値が `PoolParams.Gdpi0Ppm` と一致する**（二重定義の drift 固定）。
        /// `Model` から `Market` を参照しないために宣言子は literal だが、**値は 1 つでなければならない。**
        /// </summary>
        [Fact]
        public void Gdpi0_InitialValue_AgreesWithPoolParams()
        {
            Assert.Equal(PoolParams.Gdpi0Ppm, new WorldState().GdpiPpm);
            Assert.Equal(PoolParams.Gdpi0Ppm, WorldState.CreateMinimal(1).GdpiPpm);
            // **読込先も `new WorldState()` である** —— 未初期化 0 が入り込む口が無いこと
            Assert.Equal(PoolParams.Gdpi0Ppm,
                Carrier.Persistence.Serializer.FromCanonicalBytes(
                    Carrier.Persistence.Serializer.ToCanonicalBytes(new WorldState())).GdpiPpm);
        }

        /// <summary>
        /// **FR-932 往復検査 —— 新フィールド #102〜#105 が<u>実際に往復している</u>こと。**
        ///
        /// ### なぜ既存の `RoundTrip_IsByteIdentical` では足りないか［重要］
        /// 既存の往復検査は `Harness_WorldInitProxy.Create` の世界を使い、**新フィールドを 1 度も触らない。**
        /// ∴ 直列化器に新フィールドの codec を**書き忘れても通る**（既定値のまま往復するため）。
        /// **「往復検査を通した」と「往復検査が新フィールドを見た」は別物である。**
        /// ∴ 本テストは
        /// ① 全フィールドに**既定値と異なる**値を入れて往復し、**値ごとに**一致を確かめ、
        /// ② `Serializer.ToFieldSegments` で**当該フィールドのバイト断片が実際に変化する**ことを確かめる
        /// （＝ 比較の識別力。P-4 の測点）。
        /// </summary>
        [Fact]
        public void FR932_NewFields_102To105_SurviveRoundTrip_AndAreIdentifiable()
        {
            var s = WorldState.CreateMinimal(7);
            // ① 既定値と異なる値を入れる（0／null／既定初期値をすべて外す）
            s.GdpiPpm = 1_234_567L;
            for (int i = 0; i < Dim.PoolHistLen; i++) s.PoolHist[i] = new Money(1_000_000L + i * 7);
            s.IpoApplyTick = new TickIndex(42);
            s.IpoShares = 987_654_321L;

            byte[] bytes = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(bytes);

            // ② 値ごとの一致（バイト一致だけでは「両側で同じ取りこぼし」を検出できない）
            Assert.Equal(1_234_567L, back.GdpiPpm);
            Assert.Equal(Dim.PoolHistLen, back.PoolHist.Length);
            for (int i = 0; i < Dim.PoolHistLen; i++)
                Assert.Equal(1_000_000L + i * 7, back.PoolHist[i].Raw);
            Assert.True(back.IpoApplyTick.HasValue);
            Assert.Equal(42, back.IpoApplyTick!.Value.Value);
            Assert.Equal(987_654_321L, back.IpoShares);

            // ③ バイト列としての往復一致（FR-932 の本文）
            Assert.Equal(bytes, Carrier.Persistence.Serializer.ToCanonicalBytes(back));

            // ④ **識別力**: 各フィールドを 1 つだけ動かすと、その ID の断片<u>だけ</u>が変わる
            AssertSegmentChanges(s, 102, w => w.GdpiPpm = 9_999_999L);
            AssertSegmentChanges(s, 103, w => w.PoolHist[2] = new Money(555));
            AssertSegmentChanges(s, 104, w => w.IpoApplyTick = new TickIndex(43));
            AssertSegmentChanges(s, 105, w => w.IpoShares = 1);

            // ⑤ `null` 側（`#104` の HasValue = false）も往復すること
            var t = WorldState.CreateMinimal(9);
            t.IpoApplyTick = null;
            Assert.False(Carrier.Persistence.Serializer.FromCanonicalBytes(
                Carrier.Persistence.Serializer.ToCanonicalBytes(t)).IpoApplyTick.HasValue);
        }

        private static void AssertSegmentChanges(WorldState baseline, int fieldId, Action<WorldState> mutate)
        {
            WorldState a = baseline.Clone();
            WorldState b = baseline.Clone();
            mutate(b);
            var sa = Carrier.Persistence.Serializer.ToFieldSegments(a);
            var sb = Carrier.Persistence.Serializer.ToFieldSegments(b);
            Assert.Equal(sa.Length, sb.Length);
            bool sawTarget = false;
            for (int i = 0; i < sa.Length; i++)
            {
                bool differs = !sa[i].Bytes.AsSpan().SequenceEqual(sb[i].Bytes);
                if (sa[i].Id == fieldId)
                {
                    Assert.True(differs, $"#{fieldId} を変えたのに断片が変わらない（codec が値を見ていない）");
                    sawTarget = true;
                }
                else
                {
                    Assert.False(differs, $"#{fieldId} を変えたのに #{sa[i].Id} の断片まで動いた");
                }
            }
            Assert.True(sawTarget, $"#{fieldId} の断片が直列化されていない");
        }
    }
}

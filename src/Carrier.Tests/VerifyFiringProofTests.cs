using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class VerifyFiringProofTests
    {
        // ══ 共通の仕掛け ═══════════════════════════════════════════════════

        /// <summary>
        /// 検証世界を作り、`mutate` を適用し、**変異後の状態から**期首値を採取して `Verify.Run` を評価する。
        /// </summary>
        private static (VerifyResult R, List<string> Broken) Fire(
            Action<WorldState> mutate, Action<TickCtx>? afterCapture = null)
        {
            WorldState s = M4PoolFixture.Create();
            mutate(s);
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            M4PoolFixture.CaptureOpening(x);
            afterCapture?.Invoke(x);        // 期首採取<u>後</u>にしか作れない欠陥（差分そのものの誤り）
            VerifyResult r = Verify.Run(x);
            return (r, M4PoolFixture.FailedIdentities(r));
        }

        /// <summary>
        /// **恒等式そのものの発報実証。**
        /// 恒等式 `id` が立ち、**残る 8 本が閉じたまま**であること
        /// （`id` 自身に「閉じたまま」を課すのは自己矛盾であるため、補集合に課す）。
        /// `expectAlso` は**代数的に同時発報が避けられない** ID を明示的に宣言させる枠であり、
        /// 「たまたま一緒に落ちた」を黙って通さないために置く。
        /// </summary>
        private static VerifyResult ProvesIdentity(
            string id, Action<WorldState> mutate, Action<TickCtx>? afterCapture = null,
            params string[] expectAlso)
        {
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.Empty(cleanBroken);

            var (r, broken) = Fire(mutate, afterCapture);
            Assert.True(M4PoolFixture.Has(r, id), $"{id} が発報しない。実際に立った違反:\n{r}");

            var allowed = new HashSet<string>(expectAlso) { id };
            var unexpected = new List<string>();
            for (int i = 0; i < broken.Count; i++)
                if (!allowed.Contains(broken[i])) unexpected.Add(broken[i]);
            Assert.True(unexpected.Count == 0,
                $"{id} の注入で、宣言していない恒等式が巻き込まれた: {string.Join(", ", unexpected)}\n{r}");
            return r;
        }

        /// <summary>
        /// **発報実証の本体** —— 当該 ID が立ち、かつ恒等式 9 本が 1 本も落ちていないこと。
        /// 併せて**陰性対照**（変異しなければ当該 ID は立たない）を測る。
        /// </summary>
        private static VerifyResult Proves(string id, Action<WorldState> mutate)
        {
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.False(M4PoolFixture.Has(clean, id),
                $"陰性対照が成立しない: 無変異の世界で {id} が既に立っている:\n{clean}");
            Assert.Empty(cleanBroken);

            var (r, broken) = Fire(mutate);
            Assert.True(M4PoolFixture.Has(r, id),
                $"{id} が発報しない —— 注入した欠陥をこの検査は捕まえていない。実際に立った違反:\n{r}");
            Assert.Empty(broken);       // ← 恒等式 9 本が閉じたまま落ちたことの証明
            return r;
        }

        /// <summary>
        /// **`PL-*` を除いた違反 ID の集合。**
        ///
        /// **`PL-*`（`VerifyMarketPool`）は本監査の対象外である** —— 別担当 `m4-state-close` が
        /// `PL-1`／`PL-3` を Blocker へ昇格中であり、**その判断を本担当は下さないと宣言した。**
        /// ∴ **本ファイルの assert は `PL-*` の挙動に依存させない。**
        /// 依存させると、他担当の正当な昇格で本ファイルが赤くなる ——
        /// **赤が正当なら人は検査を無効化する**（knowhow 常設運用 ②）。落ちるべきは相手ではなく無い。
        /// </summary>
        private static string[] IdsExcludingPool(VerifyResult r)
        {
            var set = new SortedSet<string>();
            for (int i = 0; i < r.Violations.Count; i++)
            {
                string id = r.Violations[i].Id;
                if (id.StartsWith("PL-", StringComparison.Ordinal)) continue;
                set.Add(id);
            }
            var a = new string[set.Count];
            set.CopyTo(a);
            return a;
        }

        /// <summary>
        /// 素の検証世界が（`PL-*` を除く 44 件について）1 件も違反を出さないこと。
        /// **すべての陰性対照の土台**である。
        /// </summary>
        [Fact]
        public void Baseline_TheFixtureWorldRaisesNoViolationAtAll()
        {
            var (r, broken) = Fire(_ => { });
            Assert.Empty(broken);
            Assert.Empty(IdsExcludingPool(r));
        }

        [Fact]
        public void TableClaim_OnlyTRn_IsExclusive_ForTheRowsAddedByThisAudit()
        {
            // **`PL-*` は除いて測る** —— 排他性の判定を、本監査が対象外と宣言した検査に依存させない。
            static string[] Ids(VerifyResult r) => IdsExcludingPool(r);

            // 表 3 行目「`#53 buyback_recent` の古い数量が窓に残る（`t` 依存）」→ 主張「`TR-3` のみ」
            var (r3, _) = Fire(s =>
            {
                s.Tick = new TickIndex(4); s.Phase = new Phase(4);
                for (int i = 0; i < s.BuybackRecent.Length; i++) s.BuybackRecent[i] = 40_000;
            });
            Assert.Equal(new[] { "TR-3" }, Ids(r3));

            // 表 4 行目「失効した発行承認枠の残枠が繰り越される」→ 主張「`TR-4` のみ」
            var (r4, _) = Fire(s =>
            {
                s.Tick = new TickIndex(50); s.Phase = new Phase(10);
                s.AuthPendingTick = new TickIndex(30);
                s.AuthExpiry = new TickIndex(40);
                s.AuthRemaining = 70_000;
            });
            Assert.Equal(new[] { "TR-4" }, Ids(r4));

            Assert.Equal(Dim.BlackoutLen, TradingBlackout.Period);
            var (r6, _) = Fire(s => s.BlackoutSet = new bool[Dim.BlackoutLen - 1]);
            Assert.Equal(new[] { "FR-847" }, Ids(r6));
        }

        [Fact]
        public void TR6_BlackoutIndexedByPositionInsteadOfPhase_Fires_WhileIdentitiesHold()
        {
            // 陰性対照: 素の世界（`blackout_set` が全 false）では立たない
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.False(M4PoolFixture.Has(clean, "TR-6"));
            Assert.Empty(cleanBroken);

            // **`s.Tick ≡ 0 (mod 20)` では絶対と相対が一致する** —— この位相では対照が成立しない。
            // まず「塞がれた位相を持つ集合」を t ≡ 0 で載せ、沈黙することを測る。
            static Action<WorldState> Mask(int tick) => s =>
            {
                s.Tick = new TickIndex(tick);
                s.Phase = new Phase(tick % Dim.BlackoutLen);
                for (int i = 0; i < s.BlackoutSet.Length; i++) s.BlackoutSet[i] = (i % 4) == 1;
            };
            var (r0, broken0) = Fire(Mask(20));
            Assert.False(M4PoolFixture.Has(r0, "TR-6"));
            Assert.Empty(broken0);

            static bool RelativeReader(WorldState w, TickIndex t)
                => w.BlackoutSet[(((t.Value - w.Tick.Value) % Dim.BlackoutLen) + Dim.BlackoutLen)
                                 % Dim.BlackoutLen];

            int firedAt = 0, silentAt = 0;
            for (int tick = 0; tick < Dim.BlackoutLen; tick++)
            {
                WorldState s = M4PoolFixture.Create();
                Mask(tick)(s);

                // 本番の読み手では沈黙する（誤発報 0）
                var ok = new VerifyResult();
                VerifyMarket.CheckBlackoutPhaseIndexing(s, ok);
                Assert.DoesNotContain(ok.Violations, v => v.Id == "TR-6");

                // 相対実装では落ちる —— ただし **`t ≡ 0 (mod 20)` では一致するので落ちない**
                var bad = new VerifyResult();
                VerifyMarket.CheckBlackoutPhaseIndexing(s, bad, RelativeReader);
                bool fired = false;
                for (int i = 0; i < bad.Violations.Count; i++)
                    if (bad.Violations[i].Id == "TR-6") fired = true;
                if (fired) firedAt++; else silentAt++;
            }

            Assert.True(firedAt > 0, "相対実装（旧実装）で TR-6 が 1 件も落ちない —— 検出力が無い");
            // **かつ、落ちない位相が実在する** —— これが「単一時点の検査では見逃す」の実証である。
            // `t ≡ 0 (mod 20)` では絶対と相対が一致するため、
            // **`t = 0` の fixture だけで対照を組んだ担当は 3 世代にわたって何も落とせなかった。**
            Assert.True(silentAt > 0,
                "相対実装が全位相で落ちた —— 位相依存性（九つ子）の主張を見直すこと");

            // **長さ違いでは黙って空振りする**（`FR-847` が所有する述語を重ねない）。
            var rShort = new VerifyResult();
            WorldState sShort = M4PoolFixture.Create();
            sShort.BlackoutSet = new bool[Dim.BlackoutLen - 1];
            VerifyMarket.CheckBlackoutPhaseIndexing(sShort, rShort);
            Assert.Empty(rShort.Violations);
        }

        // ══ 発端の 3 件 —— `TR-3` `TR-4` `TR-6` ════════════════════════════════

        /// <summary>
        /// **`TR-3`（`#53 buyback_recent` の窓）**。
        /// リングの次スロットを空け損ねると 4 ティック前の数量が窓に残り、
        /// **期間あたりの自己株式取得上限（`32` §9.4）が緩む。**
        ///
        /// **`t` 依存の壊れ方であることに注意**（`VerifyMarket.cs` L101 が明記）。
        /// ∴ **`t = 0` と `t = 4` の両方で測る** —— 窓が一巡した後にしか差が出ない形を、
        /// `t = 0` の fixture だけで見て「対照が成立した」と誤認しないため。
        /// </summary>
        [Fact]
        public void TR3_StaleQuantityLeftInTheBuybackWindow_Fires_WhileIdentitiesHold()
        {
            // `cap = 0.02 · (S + 窓内消却)`。S = 1,000,000 ⇒ 窓合計が cap を超える量を残す。
            var r = Proves("TR-3", s =>
            {
                s.Tick = new TickIndex(4);
                s.Phase = new Phase(4);
                // 4 ティック前のスロットを空け損ねた世界（古い数量が窓に残っている）
                for (int i = 0; i < s.BuybackRecent.Length; i++) s.BuybackRecent[i] = 40_000;
            });
            Assert.Contains(r.Violations, v => v.Id == "TR-3");

            // **`t = 0` でも同じ状態は落ちる**ことを併せて測る（窓は tick 印を持たないため）。
            var (r0, broken0) = Fire(s =>
            {
                for (int i = 0; i < s.BuybackRecent.Length; i++) s.BuybackRecent[i] = 40_000;
            });
            Assert.True(M4PoolFixture.Has(r0, "TR-3"));
            Assert.Empty(broken0);

            // 負の残数量（リングの巻き戻し誤り）も同じ ID が捕まえる。
            var (rNeg, brokenNeg) = Fire(s => s.BuybackRecent[2] = -1);
            Assert.True(M4PoolFixture.Has(rNeg, "TR-3"));
            Assert.Empty(brokenNeg);
        }

        /// <summary>
        /// **`TR-4`（発行承認枠の繰り越し）**。
        /// **失効した発行承認枠の残枠が繰り越される**と、株主総会を経ずに新株を出せる。
        ///
        /// **これは `t` 依存の検査である** —— 条件が `s.Tick >= s.AuthExpiry` であるため
        /// **`t = 0` の fixture では失効そのものが起こせない。**
        /// ∴ `t` を進めた世界で測る（`t = 0` の対照は不成立になる型）。
        /// </summary>
        [Fact]
        public void TR4_ExpiredAuthorizationCarriedOver_Fires_WhileIdentitiesHold()
        {
            var r = Proves("TR-4", s =>
            {
                s.Tick = new TickIndex(50);
                s.Phase = new Phase(10);
                s.AuthPendingTick = new TickIndex(30);
                s.AuthExpiry = new TickIndex(40);      // t = 50 ≥ 40 ⇒ 失効済み
                s.AuthRemaining = 70_000;              // なのに残枠がある
            });
            Assert.Contains(r.Violations, v => v.Id == "TR-4");

            // **`t = 0` では同じ状態が正しく見える**ことを明示的に測る
            // （`t = 0` の fixture だけで対照を組むと成立しない型の実例）。
            var (r0, _) = Fire(s =>
            {
                s.AuthPendingTick = new TickIndex(30);
                s.AuthExpiry = new TickIndex(40);
                s.AuthRemaining = 70_000;
            });
            Assert.False(M4PoolFixture.Has(r0, "TR-4"),
                "t = 0 では失効が起こせない —— この検査は t を進めないと対照が成立しない");

            // 残枠が負（二重消費）も同じ ID。
            var (rNeg, brokenNeg) = Fire(s => s.AuthRemaining = -1);
            Assert.True(M4PoolFixture.Has(rNeg, "TR-4"));
            Assert.Empty(brokenNeg);

            // 枠が g_max·S の 2 倍超（都度の発行承認の枠として過大）。
            var (rBig, brokenBig) = Fire(s => s.AuthRemaining = s.S[0]);   // 100% ≫ 2·7%
            Assert.True(M4PoolFixture.Has(rBig, "TR-4"));
            Assert.Empty(brokenBig);
        }

        [Fact]
        public void TR6_OldLengthPredicate_WasADuplicateOfFR847_AndIsGone()
        {
            Assert.Equal(Dim.BlackoutLen, TradingBlackout.Period);   // 述語が同一である根拠
            var (r, broken) = Fire(s => s.BlackoutSet = new bool[Dim.BlackoutLen - 1]);
            Assert.True(M4PoolFixture.Has(r, "FR-847"));
            Assert.False(M4PoolFixture.Has(r, "TR-6"), $"重複が残っている:\n{r}");
            Assert.Empty(broken);
        }

        // ══ 恒等式そのもの（`I-3` 撤去後は 8 本）═══════════════════════════════
        // **`I-2c` を除く 7 本は「落ちていないこと」しか主張されていなかった。**
        // 他担当の報告が「恒等式 9 本が閉じている」を根拠に引用してきたのはこの群である
        // —— **`I-3` は `I-2` の移項であり、9 本という数字自体が過大だった**（`VA-1`）。

        /// <summary>`I-1`: 資産 ＝ 負債 ＋ 純資産（試算表合計 0）。</summary>
        [Fact]
        public void I1_TrialBalanceOffByOne_Fires()
        {
            // `accounts` だけを 1 CU 動かす。`cash`／`retained`／`pool` は別配列なので他の恒等式は動かない。
            ProvesIdentity("I-1", s =>
                s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] += new Money(1));
        }

        [Fact]
        public void I2_Fires_AndI3IsGone_BecauseItWasTheSameCheckTransposed()
        {
            // プール CF を +1、プール期首を −1 —— `I-2p` は閉じたまま `netCf` だけが 1 になる。
            var r = ProvesIdentity("I-2", _ => { }, x =>
            {
                x.PoolCf[0] += new Money(1);
                x.OpeningPool -= new Money(1);
            });
            Assert.Contains(r.Violations, v => v.Id == "I-2");

            // **`I-3` はもう発報経路を持たない**（撤去の実証。ID は 1 件も立たない）。
            Assert.DoesNotContain(r.Violations, v => v.Id == "I-3");

            var r3 = ProvesIdentity("I-2", _ => { }, x =>
            {
                x.PoolCf[0] -= new Money(1);
                x.OpeningPool += new Money(1);
            });
            Assert.DoesNotContain(r3.Violations, v => v.Id == "I-3");

            var (r5, broken5) = Fire(_ => { }, x => x.OpeningCashTotal += new Money(1));
            Assert.Equal(new[] { "I-2", "I-5" }, broken5.ToArray());
        }

        /// <summary>`I-2c`: **会社別**の期首現金 ＋ CF ＝ 期末現金（社をまたぐ誤帰属）。</summary>
        [Fact]
        public void I2c_PerCompanyCashMisattribution_Fires()
        {
            // 全社合計は動かさず、会社 0 と 1 の間でだけ帰属を入れ替える
            // —— **`I-2`（合計）は素通りし、`I-2c` だけが落ちる**のが本検査の存在理由。
            ProvesIdentity("I-2c", _ => { }, x =>
            {
                x.OpeningCashByCompany[0] += new Money(1);
                x.OpeningCashByCompany[1] -= new Money(1);
            });
        }

        /// <summary>`I-2p`: プールの期首残高 ＋ プール CF ＝ 期末残高。</summary>
        [Fact]
        public void I2p_PoolCashFlowMismatch_Fires()
        {
            ProvesIdentity("I-2p", _ => { }, x => x.OpeningPool += new Money(1));
        }

        /// <summary>`I-4`: 当期純利益 ＝ 利益剰余金の増減 ＋ 配当。</summary>
        [Fact]
        public void I4_NetIncomeNotReconciledToRetainedEarnings_Fires()
        {
            // 全社合計の NI だけを動かす（会社別は動かさないので `I-4c` は巻き込まれない）。
            ProvesIdentity("I-4", _ => { }, x => x.NetIncomeThisTick += new Money(1));
        }

        /// <summary>`I-4c`: **会社別**の当期純利益 ＝ 利益剰余金の増減 ＋ 配当。</summary>
        [Fact]
        public void I4c_PerCompanyNetIncomeMisattribution_Fires()
        {
            // 合計は 0 のまま会社間で入れ替える —— `I-4` は素通りする。
            ProvesIdentity("I-4c", _ => { }, x =>
            {
                x.NetIncomeByCompany[0] += new Money(1);
                x.NetIncomeByCompany[1] -= new Money(1);
            });
        }

        [Fact]
        public void I4_I4c_EquityWriteOffAddBack_IsLoadBearing()
        {
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.Empty(cleanBroken);

            var (red, redBroken) = Fire(_ => { }, x => x.S.Retained[0] -= new Money(1_000));
            Assert.Contains("I-4", redBroken);
            Assert.Contains("I-4c", redBroken);

            // 緑: 同じ利益剰余金の消滅に対し、加算項を正しく計上する
            // （`Tick.T15_CloseStatements` が `MergerSettled.RetainedEarningsWrittenOff` から
            // 行うのと同じ計上）。
            var (green, greenBroken) = Fire(_ => { }, x =>
            {
                x.S.Retained[0] -= new Money(1_000);
                x.EquityWriteOffThisTick += new Money(1_000);
                x.EquityWriteOffByCompany[0] += new Money(1_000);
            });
            Assert.Empty(greenBroken);
        }

        /// <summary>
        /// `I-5`: 全主体の現金増減の合計 ＝ faucet 合計 − sink 合計。
        /// **現金が動いていないのに faucet が記帳された**状態（＝ 蛇口の記録と残高の乖離）。
        /// </summary>
        [Fact]
        public void I5_FaucetRecordedWithoutMovingCash_Fires()
        {
            ProvesIdentity("I-5", s =>
                s.FsLedgerTick.Add(new JournalEntry(
                    s.CompaniesArr[0].Id, Account.A01_Cash, new Money(1_000), FsCode.F3)));
        }

        /// <summary>`I-6`: すべての現金仕訳に `fs_code` が付与されている（未帰属の現金移動の禁止）。</summary>
        [Fact]
        public void I6_CashJournalWithoutFaucetSinkId_Fires()
        {
            ProvesIdentity("I-6", s =>
                s.FsLedgerTick.Add(new JournalEntry(
                    s.CompaniesArr[0].Id, Account.A01_Cash, new Money(1_000), null)));
        }

        // ══ `FS-*` 財務諸表の構造検査 ═══════════════════════════════════════

        /// <summary>`FS-1`: 全仕訳の (経路, 科目) が `42` §7.6 の写像表にある。</summary>
        [Fact]
        public void FS1_LegNotInTheMappingTable_Fires_WhileIdentitiesHold()
        {
            // 非現金科目を選ぶ（現金脚にすると `I-5` を巻き込み、この検査の必要性を示せない）。
            Proves("FS-1", s => s.FsLedgerTick.Add(new JournalEntry(
                s.CompaniesArr[0].Id, Account.P17_ShortSwingDisgorgement, new Money(1_000), FsCode.F3)));
        }

        /// <summary>`FS-2`: `A-11`（プール現金）の脚は会社 ID を持たない（プールは会社ではない）。</summary>
        [Fact]
        public void FS2_PoolLegCarryingACompanyId_Fires_WhileIdentitiesHold()
        {
            // 金額 0 —— **金額を入れると `I-5`／`TR-2` が先に落ち、`FS-2` が要る証明にならない。**
            Proves("FS-2", s => s.FsLedgerTick.Add(new JournalEntry(
                s.CompaniesArr[0].Id, Account.A11_AiInvestorPoolCash, Money.Zero, FsCode.F3)));
        }

        /// <summary>`FS-4`: `XFER` は同一会社内の `A-01` ↔ `A-02` 振替であり現金脚の総和は 0。</summary>
        [Fact]
        public void FS4_UnbalancedInternalTransfer_Fires_WhileIdentitiesHold()
        {
            // **`I-5` は `XFER` を集計から除外する**（42 v1.2 裁定 C-3）ため、
            // 振替の片脚落ちは恒等式を 1 本も動かさない —— `FS-4` だけが見ている。
            Proves("FS-4", s => s.FsLedgerTick.Add(new JournalEntry(
                s.CompaniesArr[0].Id, Account.A01_Cash, new Money(1_000), FsCode.XFER)));
        }

        /// <summary>`FS-5`: `#32 retained`／`#33 equity_paid` と試算表（`E-02`／`E-01`）の二重管理の検出。</summary>
        [Fact]
        public void FS5_MirrorFieldDivergedFromTheTrialBalance_Fires_WhileIdentitiesHold()
        {
            // **変異は期首採取<u>前</u>に置く** —— 期首も同じ値を採るので `I-4`／`I-4c` は閉じたまま、
            // 「合計は合っているが二重管理がずれている」状態だけが残る。
            Proves("FS-5", s => s.Retained[0] += new Money(1));

            var (rPaid, brokenPaid) = Fire(s => s.EquityPaid[0] += new Money(1));
            Assert.True(M4PoolFixture.Has(rPaid, "FS-5"));
            Assert.Empty(brokenPaid);
        }

        /// <summary>`FS-6`: 減価償却累計額が取得原価を超えない（`A-04` は `A-03` の控除科目）。</summary>
        [Fact]
        public void FS6_AccumulatedDepreciationExceedingCost_Fires_WhileIdentitiesHold()
        {
            Proves("FS-6", s =>
            {
                int iCost = AccountInfo.Index(Account.A03_EquipmentCost);
                int iAcc = AccountInfo.Index(Account.A04_EquipmentAccumDep);
                int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
                Money cost = s.Accounts[WorldState.IdxCA(0, iCost)];
                Money accum = cost + new Money(1);              // 原価を 1 CU 超える
                s.Accounts[WorldState.IdxCA(0, iAcc)] = -accum;
                // **試算表を釣り合わせて `I-1` を閉じたままにする**（釣り合わせないと I-1 が先に落ちる）。
                s.Accounts[WorldState.IdxCA(0, iDebt)] += accum;
            });
        }

        // ══ `I-7*` 健全性 ═══════════════════════════════════════════════════

        /// <summary>`I-7b`: プレイヤー支配法人が常に 1。</summary>
        [Fact]
        public void I7b_TwoPlayerCompanies_Fires_WhileIdentitiesHold()
        {
            Proves("I-7b", s =>
            {
                Company c1 = s.CompaniesArr[1];
                c1.Kind = CompanyKind.Player;
                s.CompaniesArr[1] = c1;
            });
        }

        /// <summary>`I-7c`: 株式数・加入者数・設備基数が非負。</summary>
        [Fact]
        public void I7c_NegativeCounts_Fire_WhileIdentitiesHold()
        {
            Proves("I-7c", s => s.SubN[0] = -1);
            foreach (var m in new Action<WorldState>[]
            {
                s => s.S[0] = -1,
                s => s.FriendlyShares[0] = -1,
                s => s.Hold[0] = -1,
                s => s.Equip[0] = new Money(-1),
            })
            {
                var (r, broken) = Fire(m);
                Assert.True(M4PoolFixture.Has(r, "I-7c"), "I-7c が発報しない:\n" + r);
                Assert.Empty(broken);
            }
        }

        /// <summary>`I-7d`: `next_entity_id` が単調増加で再利用が無い。</summary>
        [Fact]
        public void I7d_EntityIdAllocatorRewound_Fires_WhileIdentitiesHold()
        {
            Proves("I-7d", s => s.NextEntityId = 1);
        }

        /// <summary>`I-7f`: 生涯フラグの単調性（true → false に戻らない）。</summary>
        [Fact]
        public void I7f_LifetimeFlagRegressed_Fires_WhileIdentitiesHold()
        {
            // 期首は true、期末は false —— 差分そのものが欠陥なので期首採取後に作る。
            var (r, broken) = Fire(_ => { }, x => x.PrevEverPositiveOcf[0] = true);
            Assert.True(M4PoolFixture.Has(r, "I-7f"), "I-7f が発報しない:\n" + r);
            Assert.Empty(broken);

            var (r2, b2) = Fire(_ => { }, x => x.PrevEverPositiveEbit[0] = true);
            Assert.True(M4PoolFixture.Has(r2, "I-7f"));
            Assert.Empty(b2);

            var (r3, b3) = Fire(_ => { }, x => x.PrevEverHeldLicense[0] = true);
            Assert.True(M4PoolFixture.Has(r3, "I-7f"));
            Assert.Empty(b3);
        }

        /// <summary>`I-7g`: `delegation_log` の健全性（窓・項目番号・委任可能 6 コマンド）。</summary>
        [Fact]
        public void I7g_DelegationLogOutOfShape_Fires_WhileIdentitiesHold()
        {
            // 委任可能 6 コマンド（C-01・C-03・C-04・C-05・C-06・C-12）の外
            Proves("I-7g", s => s.DelegationLog[0] = new DelegationExec
            { Tick = s.Tick, Item = 0, CommandId = 99, Amount = Money.Zero });

            // 窓 [t−7, t] の外
            var (rWin, bWin) = Fire(s =>
            {
                s.Tick = new TickIndex(100);
                s.DelegationLog[0] = new DelegationExec
                { Tick = new TickIndex(1), Item = 0, CommandId = 1, Amount = Money.Zero };
            });
            Assert.True(M4PoolFixture.Has(rWin, "I-7g"));
            Assert.Empty(bWin);

            // 項目番号が 0..5 の外
            var (rIt, bIt) = Fire(s => s.DelegationLog[0] = new DelegationExec
            { Tick = s.Tick, Item = 9, CommandId = 1, Amount = Money.Zero });
            Assert.True(M4PoolFixture.Has(rIt, "I-7g"));
            Assert.Empty(bIt);
        }

        /// <summary>`I-7h`: `deferred_events` の健全性（要素数 ≤ 30・(market, family) 一意）。</summary>
        [Fact]
        public void I7h_DuplicateDeferredEvent_Fires_WhileIdentitiesHold()
        {
            Proves("I-7h", s =>
            {
                var ev = new MinorEvent
                {
                    Id = new EntityId(9_001), Kind = default, Target = new EntityId(2),
                    RaisedTick = s.Tick, Resolved = false,
                };
                s.DeferredEvents.Add(ev);
                s.DeferredEvents.Add(ev);     // (market, family) の重複
            });
        }

        // ══ 兄弟不変条件 ════════════════════════════════════════════════════

        /// <summary>
        /// `INV-E3`: `Pool_t ≥ 0`。
        /// **これまで `Assert.False(Has(r, "INV-E3"))`（不在の主張）しか無かった。**
        /// </summary>
        [Fact]
        public void INVE3_NegativePool_Fires_WhileIdentitiesHold()
        {
            Proves("INV-E3", s => s.Pool = new Money(-1));
        }

        /// <summary>
        /// `参入上限`: `entrants_used ≤ 2`。
        /// **日本語 ID であるため、`[A-Z]+-\d+` 型の機械的な洗い出しから常に漏れてきた 1 件。**
        /// </summary>
        [Fact]
        public void EntrantCap_ThirdEntrantAdmitted_Fires_WhileIdentitiesHold()
        {
            var r = Proves("参入上限", s => s.EntrantsUsed = 3);
            Assert.Contains(r.Violations, v => v.Id == "参入上限");
        }

        // ══ `INV-M-*` 価格形成 ═══════════════════════════════════════════════

        /// <summary>`INV-M-POS`: 上場社の `P̂` は正。</summary>
        [Fact]
        public void INVMPOS_ListedCompanyWithNonPositivePrice_Fires_WhileIdentitiesHold()
        {
            Proves("INV-M-POS", s => s.PHat[0] = Money.Zero);

            var (rNeg, bNeg) = Fire(s => s.PHat[0] = new Money(-1));
            Assert.True(M4PoolFixture.Has(rNeg, "INV-M-POS"));
            Assert.Empty(bNeg);
        }

        // ══ `CHK-*` オークション ═══════════════════════════════════════════════

        /// <summary>
        /// **`CHK-06` ＝ `INV-BOND`**（保証金の二重ロック・二重解放）。
        /// **`VerifyAuction` 冒頭は「恒等式では 1 本も落ちない欠陥の唯一の検出経路」と主張している**が、
        /// その ID が発報することを主張するテストは存在しなかった。
        /// 二重ロックは `FsCode.XFER`（`A-01` → `A-02` の振替）なので現金写像を動かさない
        /// —— **本テストはまさにその状況（恒等式 9 本が閉じたまま `CHK-06` が立つ）を固定する。**
        /// </summary>
        [Fact]
        public void CHK06_BondLockedOutsideTheWindow_Fires_WhileIdentitiesHold()
        {
            // (i) 拘束区間の外（t = 0 ⇒ phase 0）で保証金が残っている ＝ 二重解放の失敗
            var r = Proves("CHK-06", s => s.BidBondLocked[0] = new Money(1));
            Assert.Contains(r.Violations, v => v.Id == "CHK-06");

            // (ii) 拘束区間の内で `ceil(γ_bond × bids)` と一致しない ＝ 二重ロック
            var (r2, broken2) = Fire(s =>
            {
                s.Tick = new TickIndex(AuctionInvariants.NormalBidPhase);   // phase 18
                s.Phase = new Phase(AuctionInvariants.NormalBidPhase);
                s.Bids[0] = new Money(1_000_000);
                Money bond = AuctionBidding.Bond(AuctionParams.Default, s.Bids[0]);
                s.BidBondLocked[0] = bond + bond;                            // 二重ロック
            });
            Assert.True(M4PoolFixture.Has(r2, "CHK-06"), "CHK-06(ii) が発報しない:\n" + r2);
            Assert.Empty(broken2);
        }

        /// <summary>`CHK-01` ＝ `INV-LOT`: `N_open ≤ max(1, 開放適格者 − 1)`。</summary>
        [Fact]
        public void CHK01_TooManyOpenLotsForTheEligibleCount_Fires_WhileIdentitiesHold()
        {
            Proves("CHK-01", s =>
            {
                for (int i = 0; i < 3; i++)
                    s.ActiveLots.Add(new Lot
                    {
                        Id = EntityIdAllocator.Next(ref s.NextEntityId),
                        Band = 0, Gen = 2, PoolKind = PoolKind.Normal, Tier = 1,
                        VPub = new Money(1_000_000), Reserve = new Money(500_000),
                        KBuildout = Money.Zero,
                    });
            });
        }

        /// <summary>
        /// `CHK-02` ＝ `INV-BAND`: 同一帯域のロットは `gen`／`tier` が同一。
        /// **`PoolKind.SetAside` を使う** —— `Normal` にすると `CHK-01` も同時に立ち、
        /// この検査が独立に要ることを示せなくなる。
        /// </summary>
        [Fact]
        public void CHK02_SameBandLotsWithDifferentGeneration_Fires_WhileIdentitiesHold()
        {
            Proves("CHK-02", s =>
            {
                for (int i = 0; i < 2; i++)
                    s.ActiveLots.Add(new Lot
                    {
                        Id = EntityIdAllocator.Next(ref s.NextEntityId),
                        Band = 1, Gen = 2 + i, PoolKind = PoolKind.SetAside, Tier = 1,
                        VPub = new Money(1_000_000), Reserve = new Money(500_000),
                        KBuildout = Money.Zero,
                    });
            });
        }

        [Fact]
        public void CHK08_IsUnreachableFromAnyState_TheRuleIsUnconditional()
        {
            // 免許保有の有無・Active の別・入札の有無を掃引しても、プレイヤーは set-aside 適格にならない。
            foreach (bool ever in new[] { false, true })
            foreach (bool active in new[] { false, true })
            {
                WorldState s = M4PoolFixture.Create();
                Company p = s.CompaniesArr[AuctionValuation.PlayerSlot];
                p.EverHeldLicense = ever;
                p.Active = active;
                s.CompaniesArr[AuctionValuation.PlayerSlot] = p;

                Assert.False(AuctionBidding.IsEligible(s, AuctionValuation.PlayerSlot, PoolKind.SetAside),
                    $"ever_held_license={ever} active={active} でプレイヤーが set-aside 適格になった");

                var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                M4PoolFixture.CaptureOpening(x);
                var r = new VerifyResult();
                VerifyAuction.Run(x, r);
                Assert.False(M4PoolFixture.Has(r, "CHK-08"));
            }
        }

        // ══ `I-7a` 桁溢れ境界 ═══════════════════════════════════════════════

        /// <summary>
        /// `I-7a`: `cash` が `Int64` 境界に達している。
        ///
        /// **他社の現金とプールを 0 にしないと発報させられない** ——
        /// `Verify.Run` は `I-7a` より **44 行前**に `Tick.CashTotal(s)`（`Money` の `checked` 加算）を
        /// 評価するため、他に非 0 の現金があると**検査に到達する前に `OverflowException` が飛ぶ。**
        /// **∴ この検査が発報しうるのは「桁溢れが起きていない唯一の境界状態」だけである**（→ ④ に注記）。
        /// </summary>
        [Fact]
        public void I7a_CashAtTheInt64Boundary_Fires_WhileIdentitiesHold()
        {
            Proves("I-7a", s =>
            {
                for (int c = 0; c < Dim.Companies; c++)
                {
                    s.Cash[c] = Money.Zero;
                    s.BidBondLocked[c] = Money.Zero;
                }
                s.Pool = Money.Zero;
                s.Cash[0] = new Money(long.MaxValue);
            });

            Assert.Throws<OverflowException>(() =>
            {
                WorldState s = M4PoolFixture.Create();
                s.Cash[0] = new Money(long.MaxValue);      // 他社の現金・プールはそのまま
                var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                M4PoolFixture.CaptureOpening(x);
                Verify.Run(x);
            });
        }

        // ══ 到達不能を実証する検査 ═════════════════════════════════════════
        // **「発報させられない」ことは、発報実証と同じだけ報告に値する。**
        // これらは合格し続けるが、その合格は**検査が働いている証拠ではない**（knowhow 三つ子・四つ子）。

        [Fact]
        public void FR709_TheDerivedOrderingCheck_IsVacuouslyTrue_ByConstruction()
        {
            var ratings = new[]
            {
                Rating.AAA, Rating.AA, Rating.A, Rating.BBB,
                Rating.BB, Rating.B, Rating.CCC, Rating.D,
            };
            int cases = 0;
            for (long cBps = -3_000; cBps <= 3_000; cBps += 250)
            for (long piBps = -3_000; piBps <= 3_000; piBps += 250)
            for (long zBps = -3_000; zBps <= 3_000; zBps += 500)
            {
                WorldState s = M4PoolFixture.Create();
                s.C = EconParams.BpsToFx(cBps);
                s.Pi = EconParams.BpsToFx(piBps);
                s.Z = EconParams.BpsToFx(zBps);
                for (int ri = 0; ri < ratings.Length; ri++)
                {
                    for (int c = 0; c < Dim.Companies; c++) s.RatingArr[c] = ratings[ri];
                    MacroRates m = MacroRates.Compute(s);
                    Assert.True(m.RfBps < m.ReBps, $"c={cBps} pi={piBps} z={zBps}: r_f {m.RfBps} >= r_e {m.ReBps}");
                    for (int c = 0; c < Dim.Companies; c++)
                        Assert.True(m.RfBps < m.BorrowRateBps(s, c),
                            $"rating={ratings[ri]}: r_f {m.RfBps} >= r_b {m.BorrowRateBps(s, c)}");
                    cases++;
                }
            }
            Assert.True(cases > 5_000, $"掃引が薄い（{cases} 通り）");

            // `Verify.Run` を通しても 1 度も立たない。
            var (r, _) = Fire(s =>
            {
                s.C = EconParams.BpsToFx(-3_000);
                s.Pi = EconParams.BpsToFx(3_000);
                s.Z = EconParams.BpsToFx(3_000);
                for (int c = 0; c < Dim.Companies; c++) s.RatingArr[c] = Rating.D;
            });
            Assert.False(M4PoolFixture.Has(r, "FR-709"),
                "FR-709 が立った —— 派生値の序列は恒真という結論を見直すこと");
        }

        [Fact]
        public void FR709_O1_FiresUnderTheGeneratingFormulaMutation()
        {
            WorldState s = M4PoolFixture.Create();

            // 陰性対照: 宣言値では 1 件も立たない
            var clean = new VerifyResult();
            Verify.CheckRateOrdering(s, clean);
            Assert.DoesNotContain(clean.Violations, v => v.Id == "FR-709");

            // O1: ERP0 を 0 にする変異 —— **ERP の生成式が非正**になる
            var o1 = new VerifyResult();
            Verify.CheckRateOrdering(s, o1, 0, EconParams.PhiENum, EconParams.PhiEDen);
            Assert.Contains(o1.Violations, v => v.Id == "FR-709" && v.Detail.Contains("ERP の生成式"));

            MacroRates m = MacroRates.Compute(s);
            Assert.True(m.RfBps < m.ReBps);
            for (int c = 0; c < Dim.Companies; c++) Assert.True(m.RfBps < m.BorrowRateBps(s, c));
        }

        [Fact]
        public void GVal_BandIsInsideTheRawBand_IsAStaticRule()
        {
            // `ĝ^val` の帯が生値の帯の内側にあること（`INV-M-GVAL` 規則 G2 の静的側）
            Assert.True(PriceFormation.GValMinBps < PriceFormation.GValMaxBps);
            Assert.True(PriceFormation.GValMaxBps <= PriceFormation.GRawMaxBps);
        }

        [Fact]
        public void INVMGVAL_TheOldPredicateOnTheClampedValueIsVacuouslyFalse()
        {
            long hi = PriceFormation.GValMaxBps, lo = PriceFormation.GValMinBps;
            int cases = 0;
            for (long raw = -1_000_000; raw <= 1_000_000; raw += 997)
            {
                long v = PriceFormation.GValBps(raw);
                Assert.True(v <= hi && v >= lo, $"GValBps({raw}) = {v} が [{lo}, {hi}] の外");
                cases++;
            }
            Assert.True(cases > 2_000, $"掃引が薄い（{cases} 通り）");
            Assert.Equal(hi, PriceFormation.GValBps(long.MaxValue));
            Assert.Equal(lo, PriceFormation.GValBps(long.MinValue));

            foreach (long piBps in new[] { -1_000L, 0L, 600L, 1_900L })
            {
                var (r, _) = Fire(s => s.Pi = EconParams.BpsToFx(piBps));
                Assert.False(M4PoolFixture.Has(r, "INV-M-GVAL"),
                    $"π = {piBps}bps（帯の内側）で INV-M-GVAL が立った —— 誤発報である:\n{r}");
            }
        }

        /// <summary>
        /// **`INV-M-PBR`（`PBR ≤ 3.60`）**。
        /// `PBR = 1 + (κ − 1)·(IC/E)`。**`IC/E ≤ 4.00` の内側で `κ` を上げれば立つ。**
        /// `IC = Debt + Equity − (現金 + 金融資産)` なので、現金 0・`Debt = 3·Equity` で `IC/E = 4`。
        /// `κ` は `ROIC` の増加関数であり、`ROIC` は `#95 ebit_ma4` から導かれる。
        ///
        /// **試算表を釣り合わせたまま `E-01` を動かす**（`L-01` で打ち消す）ため `I-1` は閉じたままである。
        /// </summary>
        [Fact]
        public void INVMPBR_HighRoicOnAThinEquityBase_Fires_WhileIdentitiesHold()
        {
            const long Equity = 1_000_000_000L;

            static Action<WorldState> Setup(long ebitPerTick) => s =>
            {
                const int c = 0;
                int iE01 = AccountInfo.Index(Account.E01_PaidInCapital);
                int iL01 = AccountInfo.Index(Account.L01_InterestBearingDebt);
                int iE02 = AccountInfo.Index(Account.E02_RetainedEarnings);
                int iE03 = AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal);

                s.Accounts[WorldState.IdxCA(c, iE02)] = Money.Zero;
                s.Accounts[WorldState.IdxCA(c, iE03)] = Money.Zero;
                Money oldE01 = s.Accounts[WorldState.IdxCA(c, iE01)];
                var newE01 = new Money(-Equity);                    // Equity = +Equity
                s.Accounts[WorldState.IdxCA(c, iE01)] = newE01;
                // **試算表合計を不変に保つ**（保たないと `I-1` が先に落ち、この検査が要る証明にならない）
                s.Accounts[WorldState.IdxCA(c, iL01)] -= newE01 - oldE01;

                s.Cash[c] = Money.Zero;                             // 現金 0 ⇒ IC = Debt + Equity
                s.BidBondLocked[c] = Money.Zero;
                s.Debt[c] = new Money(3 * Equity);                  // ⇒ IC/E = 4.00（宣言上界ちょうど）
                for (int i = 0; i < Dim.EbitMa4Len; i++)
                    s.EbitMa4[c * Dim.EbitMa4Len + i] = new Money(ebitPerTick);
            };

            // κ を上げる向きに EBIT を掃引し、最初に立つ水準を探す（値を決め打ちしない）。
            long found = 0;
            VerifyResult? hit = null;
            for (long ebit = 1_000_000L; ebit <= 100_000_000_000L; ebit *= 10)
            {
                var (r, broken) = Fire(Setup(ebit));
                if (M4PoolFixture.Has(r, "INV-M-PBR")) { found = ebit; hit = r; Assert.Empty(broken); break; }
            }
            Assert.True(found > 0, "掃引した全 EBIT 水準で INV-M-PBR が立たなかった");
            Assert.Contains(hit!.Violations, v => v.Id == "INV-M-PBR");

            // 陰性対照: EBIT が小さければ立たない（＝ 正当な局面で誤発火しない）。
            var (rLow, brokenLow) = Fire(Setup(0));
            Assert.False(M4PoolFixture.Has(rLow, "INV-M-PBR"));
            Assert.Empty(brokenLow);
        }

        /// <summary>
        /// **`INV-M-RT`（往復非収穫性）・`INV-M-SPLIT`（分割非有利性）の発報実証。**
        ///
        /// ### 当初の見立ては誤りだった［記録として残す］
        /// `ImpactFunction.CashDelta` は `Rounding.Ceiling` で 1 度だけ丸めるため
        /// 往復は `−⌈Ψ⌉ − ⌈−Ψ⌉ ∈ {0, −1}` にしかならない、と**構造から結論しかけた。**
        /// **掃引したら 1,840 通り中 46 通りで往復が正になった。**
        /// 固定小数点の指数部の量子化により `f(A→A+q)` と `f(A+q→A)` が厳密な符号反転にならないためである
        /// （knowhow 十四番目「量子化の残り」）。
        /// **∴ 構造からの推論を検査の代わりにしてはならない。掃引が反証した。**
        ///
        /// ### これは Core の裏技ではない —— 検査が本番と**別の関数**を測っている［→ ⑤-R6］
        /// 本番の約定（`CapitalActions.ConvexWalk`）は **スプレッド適用済みの `basePrice`** を
        /// `CashDelta` へ渡す（同 L64-65。`ApplySpread(…, HSpreadBps, up:true/false)`）。
        /// `h_spread = 80bps`・`c_rt = 2.40%` であり、**本番の往復は必ず 2.40% を失う** ——
        /// 想定元本 2.5×10¹⁵ に対する +15 CU の残差は桁で埋没する。
        /// **一方この検査は両脚とも同じ `pHat`（`β = 1`）で呼ぶ** ——
        /// **∴ スプレッドの適用を誤る実装変更は、この検査を 1 件も動かさずに通る。**
        /// （knowhow 十三番目: 突合は値ではなく**射程**で行う。入力の定義域が比較に入っていない。）
        ///
        /// **発報の実体は `P̂·q` に比例する量子化残差であり、許容値は絶対値で固定されている**
        /// （`INV-M-RT` は 0 CU、`INV-M-SPLIT` は 1 CU）。**両者はいずれ必ず交差する。**
        /// **なお本テストは「実際のプレイがこの規模に達する」ことは測っていない**（掃引の端である）。
        /// </summary>
        [Fact]
        public void INVMRT_HasTheSpreadInScope_FiresUnderTheHZeroMutation()
        {
            Fx lambda = PriceParams.Lambda;
            Fx bBuy = ImpactFunction.MarketBeta(isBuy: true);
            Fx bSell = ImpactFunction.MarketBeta(isBuy: false);

            // ── ① 本番の `β` が退化していない（`h` が生きている）─────────────
            // これが無いと ② は「β を退化させたら落ちた」だけの主張になり、
            // **本番の検査に `h` が入っている証拠にならない。**
            Assert.True(bBuy > Fx.One, $"β_buy = {bBuy.Raw} が 1 以下（h が死んでいる）");
            Assert.True(bSell < Fx.One, $"β_sell = {bSell.Raw} が 1 以上（h が死んでいる）");

            // ── 掃引 —— 本番の β と、`h = 0` の変異（β = 1）を**同じ判定関数**へ与える ──
            // 対照が叩くのは常設側の `VerifyMarketPrice.CheckRoundTripAndSplit` そのものである
            // （テスト側に判定式の写しを持たない。knowhow 常設運用 ③）。
            static int Fires(string id, Money p, long S, long a, long q, Fx lam, Fx bb, Fx bs)
            {
                var rr = new VerifyResult();
                VerifyMarketPrice.CheckRoundTripAndSplit(0, p, S, a, q, lam, bb, bs, rr);
                int n = 0;
                for (int i = 0; i < rr.Violations.Count; i++) if (rr.Violations[i].Id == id) n++;
                return n;
            }

            int evaluated = 0, prodRt = 0, prodSplit = 0, mutRt = 0, mutSplit = 0;
            long worstCostBp = long.MaxValue;                  // min(−net / 支払額) を bp で測る
            (long S, long P, long A) mutHit = default;

            foreach (long shares in new[] { 1_000L, 10_000L, 1_000_000L, 100_000_000L, 5_000_000_000L })
            foreach (long pHat in new[] { 1L, 97L, 10_648L, 1_000_000L, 1_000_000_000L })
            {
                long q = ImpactFunction.QTick(shares);
                if (q <= 0) continue;
                for (long a = -shares; a <= shares; a += (shares / 37) + 1)
                {
                    if (!ImpactFunction.InDomain(lambda, a, shares)) continue;
                    if (!ImpactFunction.InDomain(lambda, a + q, shares)) continue;
                    var p = new Money(pHat);
                    evaluated++;

                    // 本番の β —— **1 件も落ちてはならない**（誤発報は常設検査で最悪の壊れ方）
                    prodRt += Fires("INV-M-RT", p, shares, a, q, lambda, bBuy, bSell);
                    prodSplit += Fires("INV-M-SPLIT", p, shares, a, q, lambda, bBuy, bSell);

                    long paid = -ImpactFunction.CashDelta(p, shares, a, a + q, lambda, bBuy).Raw;
                    long net = ImpactFunction.CashDelta(p, shares, a, a + q, lambda, bBuy).Raw
                             + ImpactFunction.CashDelta(p, shares, a + q, a, lambda, bSell).Raw;
                    if (paid > 0)
                    {
                        long bp = (long)((System.Int128)(-net) * 10_000 / paid);
                        if (bp < worstCostBp) worstCostBp = bp;
                    }

                    // `h = 0` の変異（＝ β を 1 に潰す。**閾値は宣言値のままである**）
                    int m = Fires("INV-M-RT", p, shares, a, q, lambda, Fx.One, Fx.One);
                    if (m > 0) { mutRt++; if (mutHit == default) mutHit = (shares, pHat, a); }
                    mutSplit += Fires("INV-M-SPLIT", p, shares, a, q, lambda, Fx.One, Fx.One);
                }
            }

            Assert.True(evaluated > 1_000, $"掃引が薄い（{evaluated} 通り）");

            // ── ② `h` を 0 にする変異で検査が落ちる ＝ **スプレッドが射程に入った** ──
            Assert.True(mutRt > 0,
                "h = 0 の変異で INV-M-RT が 1 件も落ちない —— スプレッドはまだ検査の射程外である");

            // ── ③ 本番の β では 1 件も落ちない（誤発報 0）───────────────────
            Assert.Equal(0, prodRt);
            Assert.Equal(0, prodSplit);

            Assert.True(worstCostBp >= PriceParams.HalfSpreadNum,
                $"往復コストの実測下限 {worstCostBp}bp が閾値 {PriceParams.HalfSpreadNum}bp を下回る "
                + "—— 誤発報を生む閾値である");

            // ── ⑤ 配線 —— **`Verify.Run` は β = 1 を使っていない** ────────────
            // 変異でだけ落ちる状態を世界へ載せ、本番経路が沈黙することを示す。
            var (rQuiet, brokenQuiet) = Fire(s =>
            {
                s.S[0] = mutHit.S; s.PHat[0] = new Money(mutHit.P); s.CumAbsorb[0] = mutHit.A;
            });
            Assert.False(M4PoolFixture.Has(rQuiet, "INV-M-RT"),
                $"本番経路が β = 1 の変異状態で落ちた —— Run が MarketBeta を通していない:\n{rQuiet}");
            Assert.Empty(brokenQuiet);

            // ── ⑥ 陰性対照 —— 素の検証世界では沈黙する ───────────────────────
            var (rSmall, _) = Fire(_ => { });
            Assert.False(M4PoolFixture.Has(rSmall, "INV-M-RT"));
            Assert.False(M4PoolFixture.Has(rSmall, "INV-M-SPLIT"));
        }

        /// <summary>
        /// **`INV-M-RT` 規則 R3（スプレッド倍率の非退化）の発報実証。**
        /// **`h = 0` は「往復コストが足りない」だけでなく「倍率が退化している」として名指しで落ちる**
        /// —— knowhow 十番目「禁止側を名前で固定する」。
        /// **R2 と R3 を分けているのは、原因（丸め残差 か スプレッドの消失 か）を切り分けるためである。**
        /// </summary>
        [Fact]
        public void INVMRT_R3_DegenerateSpreadMultiplier_IsNamedDirectly()
        {
            var r = new VerifyResult();
            VerifyMarketPrice.CheckRoundTripAndSplit(
                0, new Money(10_648), 1_000_000, 0, ImpactFunction.QTick(1_000_000),
                PriceParams.Lambda, Fx.One, Fx.One, r);

            Assert.Contains(r.Violations, v => v.Id == "INV-M-RT" && v.Detail.Contains("退化"));
            // 符号を逆にした（買いに 1−h・売りに 1+h を当てた）変異も同じ規則で落ちる
            var rFlip = new VerifyResult();
            VerifyMarketPrice.CheckRoundTripAndSplit(
                0, new Money(10_648), 1_000_000, 0, ImpactFunction.QTick(1_000_000),
                PriceParams.Lambda, ImpactFunction.MarketBeta(false), ImpactFunction.MarketBeta(true), rFlip);
            Assert.Contains(rFlip.Violations, v => v.Id == "INV-M-RT" && v.Detail.Contains("退化"));
        }

        [Fact]
        public void INVMGVAL_FiresWhenTheRawGrowthLeavesTheBand_AfterTheClampFix()
        {
            // 陰性対照: 素の世界では立たない
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.False(M4PoolFixture.Has(clean, "INV-M-GVAL"));
            Assert.Empty(cleanBroken);

            var (r, broken) = Fire(s => s.Pi = EconParams.BpsToFx(3_000));   // π = 30%
            Assert.True(M4PoolFixture.Has(r, "INV-M-GVAL"),
                $"INV-M-GVAL が発報しない —— clamp 前が射程に入っていない:\n{r}");
            Assert.Empty(broken);

            long gRaw = PriceFormation.GRawBps(0, 3_000);
            long gVal = PriceFormation.GValBps(gRaw);
            Assert.InRange(gVal, PriceFormation.GValMinBps, PriceFormation.GValMaxBps);
        }
    }
}

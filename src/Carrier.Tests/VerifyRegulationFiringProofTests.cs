using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Politics;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class VerifyRegulationFiringProofTests
    {
        private readonly ITestOutputHelper _o;
        public VerifyRegulationFiringProofTests(ITestOutputHelper o) { _o = o; }

        /// <summary>検証世界を作り、変異を適用し、**変異後の状態から**期首値を採って `Verify.Run` する。</summary>
        private static (VerifyResult R, List<string> Broken) Fire(Action<WorldState> mutate)
        {
            WorldState s = M4PoolFixture.Create();
            mutate(s);
            var x = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            M4PoolFixture.CaptureOpening(x);
            VerifyResult r = Verify.Run(x);
            return (r, M4PoolFixture.FailedIdentities(r));
        }

        /// <summary>当該 ID が立ち、かつ**恒等式が 1 本も落ちていない**こと。陰性対照つき。</summary>
        private static VerifyResult Proves(string id, Action<WorldState> mutate)
        {
            var (clean, cleanBroken) = Fire(_ => { });
            Assert.False(M4PoolFixture.Has(clean, id),
                $"陰性対照が成立しない: 無変異の世界で {id} が既に立っている:\n{clean}");
            Assert.Empty(cleanBroken);

            var (r, broken) = Fire(mutate);
            Assert.True(M4PoolFixture.Has(r, id),
                $"{id} が発報しない —— 注入した欠陥をこの検査は捕まえていない。実際に立った違反:\n{r}");
            Assert.Empty(broken);                 // ← 恒等式が閉じたまま落ちたことの証明
            return r;
        }

        /// <summary>
        /// **陰性対照の土台** —— 素の検証世界は規制側の 4 検査すべてについて無言である。
        /// **`M2Fixture` は免許を 6 枚（`band = 0..5`・`gen = 2`・`holder = 1..6`）持つ**ため、
        /// `REG-LIC` は空回りではなく**実際に判定している。**
        /// </summary>
        [Fact]
        public void Baseline_TheFixtureWorldRaisesNoRegulationViolation()
        {
            WorldState s = M4PoolFixture.Create();
            Assert.True(s.Licenses.Count > 0, "免許が 0 枚では REG-LIC の陰性対照が空虚になる");

            var (r, broken) = Fire(_ => { });
            Assert.Empty(broken);
            foreach (string id in new[] { "REG-LIC", "REG-LADDER", "REG-S7", "REG-USO" })
                Assert.False(M4PoolFixture.Has(r, id), $"{id} が素の世界で立っている:\n{r}");
            _o.WriteLine($"[陰性対照] 免許 {s.Licenses.Count} 枚・違反 0 件");
        }

        // ══ REG-LIC ═══════════════════════════════════════════════════════════

        [Fact]
        public void REGLIC_RevokedLicenseStillAttachedToItsHolder_Fires_WhileIdentitiesHold()
        {
            var r = Proves("REG-LIC", s =>
            {
                License l = s.Licenses[0];
                l.Status = LicenseStatus.Revoked;      // 剥奪したのに…
                s.Licenses[0] = l;                     // …holder は据え置き（Revoke が clear し忘れた形）
            });
            Assert.Contains(r.Violations, v => v.Id == "REG-LIC" && v.Detail.Contains("Revoked"));

            // 返上（AT-15）でも同じ規則が捕まえる
            var (rSur, brokenSur) = Fire(s =>
            {
                License l = s.Licenses[1];
                l.Status = LicenseStatus.Returned;
                s.Licenses[1] = l;
            });
            Assert.True(M4PoolFixture.Has(rSur, "REG-LIC"));
            Assert.Empty(brokenSur);
        }

        /// <summary>
        /// **`REG-LIC` L2** —— 有効な免許に保有者がいない。
        /// **破れると年次免許料（`LIC-2`・`S6`）を誰も払わず、USO 義務（`REG-7`）と
        /// カバレッジ義務（`LIC-3`）が誰にも係らない** ——**義務なしで帯域を占有できる。**
        /// </summary>
        [Fact]
        public void REGLIC_ActiveLicenseWithNoHolder_Fires_WhileIdentitiesHold()
        {
            var r = Proves("REG-LIC", s =>
            {
                License l = s.Licenses[2];
                l.Holder = EntityId.None;              // Active のまま保有者だけ落とす
                s.Licenses[2] = l;
            });
            Assert.Contains(r.Violations, v => v.Id == "REG-LIC" && v.Detail.Contains("保有者が無い"));
        }

        /// <summary>
        /// **`REG-LIC` L3 廃止（DEC-075）** —— lot モデルでは同一 `(band, gen)` に**異なる保有者**の
        /// `Active` が複数あってよい。一意性は `Licensing.Grant` が**同一保有者についてのみ**守る
        /// （per-holder key）。REG-LIC はこの状態に発報しない（陰性対照）。
        /// </summary>
        [Fact]
        public void REGLIC_SameBandAndGenActiveForDifferentHolders_DoesNotFire_UnderPerHolderKey()
        {
            var (r, broken) = Fire(s =>
            {
                License dup = s.Licenses[0];
                dup.Id = EntityIdAllocator.Next(ref s.NextEntityId);   // I-7d を巻き込まない採番
                dup.Holder = new EntityId(999);                        // 別保有者
                s.Licenses.Add(dup);                                    // 同じ (band, gen) で 2 枚目
            });
            Assert.False(M4PoolFixture.Has(r, "REG-LIC"), $"別保有者の複数保有で誤発報した:\n{r}");
            Assert.Empty(broken);
        }

        [Fact]
        public void REGLIC_DoesNotMisfire_OnTheProductionRegrantPath_AndEnforcesPerHolderKey()
        {
            // ── 正当な再供給: 返上 → 同一 (band, gen) へ再付与 を 5 巡 ──────────
            WorldState s = M4PoolFixture.Create();
            EntityId licId = s.Licenses[0].Id;
            int band = s.Licenses[0].Band, gen = s.Licenses[0].Gen;
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();

            for (int k = 0; k < 5; k++)
            {
                RemedyPlanner.SurrenderLicense(s, licId, buf, ev);
                // 返上直後も検査は沈黙する（Holder は clear 済み・Active は 0 枚）
                AssertNoRegLic(s, $"返上直後（{k} 巡目）");

                EntityId again = LicenseGrant.Grant(s, band, gen, 0, new Money(1_000_000),
                                                    new EntityId(1), ev);
                Assert.Equal(licId, again);                 // **同一の免許が再利用される**（LIC-13c）
                AssertNoRegLic(s, $"再付与直後（{k} 巡目）");
            }
            Assert.Equal(6, s.Licenses.Count);              // 免許が増殖していない

            // ── オークション側の経路（`AuctionSettlement.GrantLicense`）でも同じ ────
            // **2 つの付与経路は別々の再利用述語を持つ**（→ 起票 `VR-7`）ため、両方を通す。
            RemedyPlanner.SurrenderLicense(s, licId, buf, ev);
            var lot = new Lot { Band = band, Gen = gen, Tier = 0, VPub = new Money(1_000_000) };
            AuctionSettlement.GrantLicense(s, in lot, new EntityId(2), ev);
            Assert.Equal(6, s.Licenses.Count);
            AssertNoRegLic(s, "AuctionSettlement 経由の再付与");

            // ★DEC-074 witness: 同一保有者（現保有者 EntityId(2)）の 2 枚目は拒否される
            EntityId sameHolderAgain = LicenseGrant.Grant(s, band, gen, 0,
                                                          new Money(1_000_000), new EntityId(2), ev);
            Assert.False(sameHolderAgain.IsValid, "同一保有者が同一 (band, gen) の 2 枚目を得た —— per-holder key が破れている");
            AssertNoRegLic(s, "同一保有者への 2 枚目拒否の後");

            // ★DEC-075 witness: 別保有者への付与は拒否されず、REG-LIC も発報しない（多重保有は正常）
            int beforeCount = s.Licenses.Count;
            EntityId otherHolder = LicenseGrant.Grant(s, band, gen, 0,
                                                       new Money(1_000_000), new EntityId(3), ev);
            Assert.True(otherHolder.IsValid, "別保有者への付与が拒否された —— DEC-075 の複数保有が実装されていない");
            Assert.Equal(beforeCount + 1, s.Licenses.Count);
            AssertNoRegLic(s, "別保有者への付与の後（多重保有は正常）");
            _o.WriteLine("[per-holder key 実測] 同一保有者の 2 枚目は拒否・別保有者は許可・REG-LIC は発報 0");
        }

        private static void AssertNoRegLic(WorldState s, string where)
        {
            var r = new VerifyResult();
            VerifyRegulation.CheckLicenseHolding(s, r);
            Assert.True(r.Violations.Count == 0, $"{where} で REG-LIC が誤発報した:\n{r}");
        }

        // ══ REG-LADDER ════════════════════════════════════════════════════════

        [Fact]
        public void REGLADDER_AllFiveRules_FireIndependently_WhileIdentitiesHold()
        {
            // S1: 段が範囲外 —— switch のどの分岐にも当たらずラダーが停止する
            var s1 = Proves("REG-LADDER", s =>
            {
                License l = s.Licenses[0];
                l.SanctionStep = LawParams.SanctionStepMax + 1; l.CurrentSanctionStep = LawParams.SanctionStepMax + 1;
                l.Violations = 99;                       // S2 を巻き込まない
                s.Licenses[0] = l;
            });
            Assert.Contains(s1.Violations, v => v.Id == "REG-LADDER" && v.Detail.Contains("sanction_step"));

            // S2: violations が段数を下回る —— 裁定の不利度指数 a が段の前進に反応しなくなる
            var s2 = Proves("REG-LADDER", s =>
            {
                License l = s.Licenses[0];
                l.SanctionStep = 3; l.CurrentSanctionStep = 3;
                l.Violations = 1;                        // 3 段進んだのに違反 1 件（REG-16b 根拠 1 の空文化）
                l.SanctionEnteredTick = new TickIndex(0);
                s.Licenses[0] = l;
            });
            Assert.Contains(s2.Violations, v => v.Id == "REG-LADDER" && v.Detail.Contains("n_violation"));

            // S3: 第 4 段のスナップショットが違反件数を上回る —— 第 5 段（剥奪）が到達不能になる
            var s3 = Proves("REG-LADDER", s =>
            {
                License l = s.Licenses[0];
                l.SanctionStep = 4; l.CurrentSanctionStep = 4;
                l.Violations = 4;
                l.ViolationsAtStep4Entry = 5;            // 永久に violations > entry にならない
                l.SanctionEnteredTick = new TickIndex(0);
                s.Licenses[0] = l;
            });
            Assert.Contains(s3.Violations, v => v.Id == "REG-LADDER" && v.Detail.Contains("到達不能"));

            // S4: 時刻印が未来 —— GracePeriodExpired が永久に偽になりラダーが前進しない
            // **`t` 依存の規則である**（`t = 0` では「未来」を作るのに正の値で足りるが、
            //  現実の壊れ方は t を進めた世界で起きる）。∴ t を進めて測る。
            var s4 = Proves("REG-LADDER", s =>
            {
                s.Tick = new TickIndex(40);
                s.Phase = new Phase(0);
                License l = s.Licenses[0];
                l.SanctionStep = 2; l.CurrentSanctionStep = 2;
                l.Violations = 2;
                l.SanctionEnteredTick = new TickIndex(41);   // t = 40 より未来
                s.Licenses[0] = l;
            });
            Assert.Contains(s4.Violations, v => v.Id == "REG-LADDER" && v.Detail.Contains("前進しない"));

            var s5 = Proves("REG-LADDER", s =>
            {
                s.Tick = new TickIndex(40);
                s.Phase = new Phase(0);
                License l = s.Licenses[0];
                l.SanctionStep = 4; l.CurrentSanctionStep = 4;
                l.SanctionEnteredTick = new TickIndex(30);
                l.ViolationsAtStep4Entry = 4;
                l.Violations = 6;                             // 進入後 2 件計上 ＝ 毎ティック +1 の兆候
                s.Licenses[0] = l;
            });
            Assert.Contains(s5.Violations, v => v.Id == "REG-LADDER" && v.Detail.Contains("空文化"));

            // **S5 の境界の陰性対照**: 正規の計上（1 件）では立たない
            var (one, oneBroken) = Fire(s =>
            {
                s.Tick = new TickIndex(40);
                s.Phase = new Phase(0);
                License l = s.Licenses[0];
                l.SanctionStep = 4; l.CurrentSanctionStep = 4;
                l.SanctionEnteredTick = new TickIndex(30);
                l.ViolationsAtStep4Entry = 4;
                l.Violations = 5;
                s.Licenses[0] = l;
            });
            Assert.False(M4PoolFixture.Has(one, "REG-LADDER"),
                $"正規の再違反 1 件で誤発報した —— 是正そのものが赤くなる:\n{one}");
            Assert.Empty(oneBroken);

            // **S5 の第 5 段側の陰性対照**: 剥奪時は「再違反 1 ＋ 前進 1」で 2 件が正しい
            var (five, fiveBroken) = Fire(s =>
            {
                s.Tick = new TickIndex(40);
                s.Phase = new Phase(0);
                License l = s.Licenses[0];
                l.SanctionStep = LawParams.SanctionStepMax; l.CurrentSanctionStep = LawParams.SanctionStepMax;
                l.Status = LicenseStatus.Revoked;
                l.Holder = EntityId.None;                     // REG-LIC の L1 を巻き込まない
                l.SanctionEnteredTick = new TickIndex(38);
                l.ViolationsAtStep4Entry = 4;
                l.Violations = 6;
                s.Licenses[0] = l;
            });
            Assert.False(M4PoolFixture.Has(five, "REG-LADDER"),
                $"剥奪の正規の姿（再違反 1 ＋ 前進 1 ＝ 2 件）で誤発報した:\n{five}");
            Assert.Empty(fiveBroken);

            // **陰性対照**: 正しく整合した段（step ≤ violations・snapshot ≤ violations・過去の時刻印）は通る
            var (ok, okBroken) = Fire(s =>
            {
                s.Tick = new TickIndex(40);
                s.Phase = new Phase(0);
                License l = s.Licenses[0];
                l.SanctionStep = 4; l.CurrentSanctionStep = 4; l.Violations = 4; l.ViolationsAtStep4Entry = 4;
                l.SanctionEnteredTick = new TickIndex(36);
                s.Licenses[0] = l;
            });
            Assert.False(M4PoolFixture.Has(ok, "REG-LADDER"), $"正当なラダー状態で誤発報した:\n{ok}");
            Assert.Empty(okBroken);
        }

        // ══ REG-S7 ════════════════════════════════════════════════════════════

        /// <summary>
        /// **`REG-S7`** —— 制裁が「主体間の移転」になる欠陥。
        ///
        /// ### 注入する形［重要］
        /// **`+X`（会社 A へ）と `−X`（会社 B へ）の<u>対</u>を `S7` で記帳する。**
        /// 合計は 0 なので、**合計だけを見る検査はすべて素通りする** ——
        /// それがまさに `REG-17`「どの主体の現金も増やさない」が名指しで禁じた形である。
        /// ∴ **`REG-S7` は各脚の符号を見る。**
        ///
        /// ### 既存の検査がなぜ落ちないか（**一次資料で確認済み**）
        /// | 検査 | 素通りする理由 |
        /// |---|---|
        /// | `I-5` | `IsFaucet ⇔ 1 ≤ fs ≤ 7`。**`S7 = 17` は sink 側**であり、正の脚も `sink` に加算されるだけ。対の合計 0 で `deltaCash == faucet + sink` は成立 |
        /// | `FS-3` | `IsExternalCounterpartyLeg(S7, a)` が **A-11 以外すべて `true`** ⇒ `anyExternal` が立ち **`S7` は判定から除外** |
        /// | `TR-1` | 見るのは `P-17 ⇒ S7` と `S7` に `A-11` 脚が無いこと。**符号は見ていない** |
        /// | `I-1` | 相手脚が同額動けば釣り合う（ここでは現金脚のみを足すので試算表は無傷） |
        /// </summary>
        [Fact]
        public void REGS7_SanctionBecomingATransferBetweenParties_Fires_WhileIdentitiesHold()
        {
            const long amt = 1_000_000;
            var r = Proves("REG-S7", s =>
            {
                // 合計 0 の対 —— **I-5 の faucet/sink 集計は動かない**
                s.FsLedgerTick.Add(new JournalEntry(
                    new EntityId(1), Account.A01_Cash, new Money(+amt), FsCode.S7));   // 誰かが受け取る
                s.FsLedgerTick.Add(new JournalEntry(
                    new EntityId(2), Account.A01_Cash, new Money(-amt), FsCode.S7));   // 誰かが払う
            });
            Assert.Contains(r.Violations, v => v.Id == "REG-S7" && v.Detail.Contains("移転"));

            // ── 陰性対照: 正当な課徴金（純粋な sink）では立たない ─────────────
            // **判定関数を直接叩く。**この harness は期首を変異<u>後</u>に採るため `deltaCash` が恒に 0 で、
            // **片側だけの現金脚は必ず `I-5` を落とす** ——
            // ∴「恒等式を閉じたまま」を課せるのは<u>陽性側だけ</u>である。
            // **陰性対照に無関係な恒等式を巻き込むと、何を測ったのか分からなくなる。**
            WorldState sunk = M4PoolFixture.Create();
            sunk.FsLedgerTick.Add(new JournalEntry(
                new EntityId(1), Account.A01_Cash, new Money(-amt), FsCode.S7));       // 払うだけ
            sunk.FsLedgerTick.Add(new JournalEntry(
                new EntityId(1), Account.P15_FinesAndFees, new Money(+amt), FsCode.S7));
            var okR = new VerifyResult();
            VerifyRegulation.CheckSanctionCashIsPureSink(sunk, okR);
            Assert.Empty(okR.Violations);

            // **同じ関数へ、符号だけを反転した脚を与えると落ちる**（対で示す）
            AssertReceivingLegFires(amt);
        }

        /// <summary>`REG-S7` の符号感度 —— 受取側の脚を 1 本置くだけで落ちる。</summary>
        private static void AssertReceivingLegFires(long amt)
        {
            WorldState bad = M4PoolFixture.Create();
            bad.FsLedgerTick.Add(new JournalEntry(
                new EntityId(1), Account.A01_Cash, new Money(+amt), FsCode.S7));
            var r = new VerifyResult();
            VerifyRegulation.CheckSanctionCashIsPureSink(bad, r);
            Assert.Contains(r.Violations, v => v.Id == "REG-S7");
        }

        // ══ REG-USO ═══════════════════════════════════════════════════════════

        [Fact]
        public void REGUSO_BreachClockOutOfRange_Fires_WhileIdentitiesHold()
        {
            // U1: 未来の時刻印 —— `t − since ≥ 2` が永久に偽 ⇒ REG-8 の制裁ラダー移行が起きない
            var u1 = Proves("REG-USO", s =>
            {
                s.Tick = new TickIndex(30);
                s.Phase = new Phase(10);
                s.UsoBreachSince[0] = new TickIndex(31);
            });
            Assert.Contains(u1.Violations, v => v.Id == "REG-USO" && v.Detail.Contains("未来"));

            // U2: 負の時刻印 —— 継続判定が即座に成立し、割り込んでいないのに処分される
            var u2 = Proves("REG-USO", s =>
            {
                s.Tick = new TickIndex(30);
                s.Phase = new Phase(10);
                s.UsoBreachSince[3] = new TickIndex(-1);
            });
            Assert.Contains(u2.Violations, v => v.Id == "REG-USO" && v.Detail.Contains("負の時刻印"));

            // **`t = 0` では U1 の対照が成立しない**ことを明示的に測る
            // —— `t = 0` の fixture だけで対照を組むと「未来」を作れず検査が生きて見えない型。
            var (r0, _) = Fire(s => s.UsoBreachSince[0] = new TickIndex(0));
            Assert.False(M4PoolFixture.Has(r0, "REG-USO"),
                "since = 0（未割り込みの既定値）で発報した —— 正常系で誤発報している");

            // **陰性対照**: 過去の正当な時刻印は通る
            var (ok, okBroken) = Fire(s =>
            {
                s.Tick = new TickIndex(30);
                s.Phase = new Phase(10);
                s.UsoBreachSince[0] = new TickIndex(28);
            });
            Assert.False(M4PoolFixture.Has(ok, "REG-USO"), $"正当な割り込み時刻で誤発報した:\n{ok}");
            Assert.Empty(okBroken);
        }

        [Fact]
        public void VR1_Closed_ContinuingSameBreach_DoesNotReachStepFive_Measured()
        {
            WorldState s = M4PoolFixture.Create();
            LawParams p = LawParams.ForDifficulty(Difficulty.Standard);

            // 期限 0・未達のマイルストーンを置く ⇒ `HasUnresolvedBreach` が恒に真（LIC-5）
            License seed = s.Licenses[0];
            seed.Milestones = new[]
            {
                new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false },
            };
            seed.SanctionStep = 0; seed.CurrentSanctionStep = 0;
            seed.Violations = 0;
            seed.SanctionEnteredTick = new TickIndex(0);
            s.Licenses[0] = seed;

            int maxStep = 0, ticks = 0, atStep4 = 0;
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = 0; t < 400; t++)
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, p, buf, ev);
                License l = s.Licenses[0];
                if (l.Status != LicenseStatus.Active) break;      // 剥奪されたら抜ける
                if (l.SanctionStep > maxStep) maxStep = l.SanctionStep;
                if (l.SanctionStep == 4)
                {
                    atStep4++;
                    // **新しい違反は 1 件も発生していない**（発生時点が進入時点より後の事由が無い）
                    Assert.False(SanctionLadder.NewBreachOnsetDuringCure(s, in l),
                        $"t={t}: 継続しているだけの違反を「さらに違反が発生した」に数えている"
                        + " —— LIC-10 の連言が空文化する（L196-198 が潰した恒真の再発）");
                    // ∴ 述語 ④ の入力は動かず、剥奪も起きない
                    Assert.Equal(l.Violations, l.ViolationsAtStep4Entry);
                    Assert.False(SanctionLadder.ReoffendedDuringCure(s, in l), $"t={t}");
                }
                ticks++;
            }

            _o.WriteLine($"[VR-1 対照 実測] {ticks} ティック駆動・到達した最大の段 = {maxStep}"
                       + $"・第 4 段に居た回数 = {atStep4}");

            Assert.True(atStep4 > 0, "第 4 段に到達しなかった —— 対照そのものが成立していない");
            Assert.Equal(4, maxStep);
            Assert.Equal(LicenseStatus.Active, s.Licenses[0].Status);   // **剥奪されない**
        }
    }
}

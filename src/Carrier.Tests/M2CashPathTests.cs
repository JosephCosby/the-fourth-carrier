using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M2CashPathTests
    {
        private const int Ticks = 200;
        private const bool MEASURE = false;

        /// <summary>本業 11 経路と、複合取引で併発する非本業経路を毎ティック発火させる走行。</summary>
        private static List<ICommand> CommandsFor(int tick)
        {
            var cmds = new List<ICommand>();
            var player = new EntityId(1);
            // F2 借入 ／ S3 元本返済（交互）
            cmds.Add(new DrawOrRepayLoan(player, new Money(1_000_000_000), tick % 2 == 1));
            // S11 国債の購入 ／ F6 途中売却（4 ティックに 1 度売る）
            cmds.Add(new TradeGovBond(player, tick % 4 != 3, new Money(500_000_000)));
            // S4 配当
            cmds.Add(new DeclareDividend(player, new Money(200_000_000)));
            // S1 設備投資（発注 → T2 が 50/30/20% で支払う）
            cmds.Add(new PlaceCapex(player, tick % Dim.Markets, 2, new Money(2_000_000_000)));
            // F4-a 設備の市場売却（相手方 ＝ AI 投資家プール）
            cmds.Add(new SellEquipment(player, 0, 1, new Money(1_000_000_000)));
            return cmds;
        }

        private static WorldState RunAndAssertClean(int ticks, Action<WorldState, Carrier.Verification.VerifyResult, TickCtx, int>? onTick = null)
        {
            WorldState s = M2Fixture.Create(20260818);
            for (int t = 0; t < ticks; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, CommandsFor(t).ToArray());
                Assert.True(verify.Ok, $"t={t} 不変条件違反:\n{verify}");
                onTick?.Invoke(next, verify, ctx, t);
                s = next;
            }
            return s;
        }

        // ══ FR-702／NFR-013 ═══════════════════════════════════════════════

        /// <summary>
        /// **FR-702**: 一覧に無い経路でゲーム内の現金が増減しない。
        /// 全ティックの全現金仕訳について ①`fs_code` を持つ ②(経路, 科目) が 42 §7.6 の写像表にある。
        /// </summary>
        [Fact]
        public void Fr702_EveryCashEntry_HasFsCode_AndIsInTheChartOfAccountsMap()
        {
            int cashEntries = 0;
            RunAndAssertClean(Ticks, (s, v, ctx, t) =>
            {
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = s.FsLedgerTick[i];
                    if (!AccountInfo.IsCashAccount(e.Account)) continue;
                    cashEntries++;
                    Assert.True(e.Fs.HasValue, $"t={t} 現金仕訳 #{i}（{e.Account}）に fs_code が無い");
                    // 例外 X-1（プールの定期補充。設計書に経路が存在しない。欠陥 D-2）だけを許す
                    if (Carrier.Verification.Verify.IsUnattributedPoolRefill(e)) continue;
                    Assert.True(CashPaths.IsLegAllowed(e.Fs.Value, e.Account),
                        $"t={t} 写像表に無い脚 {e.Fs.Value} → {e.Account}");
                }
            });
            Assert.True(cashEntries > 1000, $"現金仕訳が {cashEntries} 件しかない（走行が痩せている）");
            Assert.False(MEASURE, $"MEASURE cashEntries={cashEntries} over {Ticks} ticks");
        }

        /// <summary>
        /// **FR-703 の「1 対 1 対応」の逆向き**: 本業 11 経路が**すべて**実際に発火していること。
        /// 片方向（実装 → 一覧）だけでは、実装されていない経路の欠落を検出できない。
        /// </summary>
        [Fact]
        public void Fr703_AllElevenBusinessPaths_AreExercised()
        {
            var seen = new bool[CashPaths.All.Length];
            RunAndAssertClean(Ticks, (s, v, ctx, t) => M2Fixture.CollectPaths(s, seen));

            var missing = new List<string>();
            for (int i = 0; i < CashPaths.BusinessPaths.Length; i++)
            {
                FsCode fs = CashPaths.BusinessPaths[i];
                if (!seen[CashPaths.Index(fs)]) missing.Add(fs.ToString());
            }
            Assert.True(missing.Count == 0, "未発火の本業経路: " + string.Join(", ", missing));
            Assert.Equal(11, CashPaths.BusinessPaths.Length);
        }

        /// <summary>
        /// **NFR-013**: 各ティックの現金増減がすべて F/S に帰属する。**許容誤差ゼロ**。
        /// 「全主体」＝ プレイヤー ＋ AI キャリア ＋ **AI 投資家プール**（42 裁定 C-4）。
        /// </summary>
        [Fact]
        public void Nfr013_CashDelta_EqualsFaucetMinusSink_EveryTick_ExactZeroTolerance()
        {
            WorldState s = M2Fixture.Create(20260818);
            for (int t = 0; t < Ticks; t++)
            {
                Money before = Tick.CashTotal(s);
                var (next, verify, ctx) = M2Fixture.Step(s, CommandsFor(t).ToArray());
                Assert.True(verify.Ok, $"t={t}:\n{verify}");

                Money attributed = Money.Zero;
                for (int i = 0; i < next.FsLedgerTick.Count; i++)
                {
                    JournalEntry e = next.FsLedgerTick[i];
                    if (!AccountInfo.IsCashAccount(e.Account)) continue;
                    if (e.Fs is null || e.Fs == FsCode.XFER) continue;
                    attributed += e.Amount;
                }
                Money after = Tick.CashTotal(next);
                Assert.Equal((after - before).Raw, attributed.Raw);   // 厳密一致
                s = next;
            }
        }

        /// <summary>
        /// **中立性の分類**（31 §8.3）。**I-5 では検出できない誤りをここで落とす。**
        /// 「合計を動かす」のは F1・F2・F6・F7 と S1〜S4・S6〜S9 のみであり、
        /// F4（a・b とも）は主体間の移転であって合計に中立でなければならない。
        /// </summary>
        [Fact]
        public void Nfr013_NeutralPaths_DoNotMoveTheAggregate_AndMoversAccountForAllOfIt()
        {
            WorldState s = M2Fixture.Create(20260818);
            bool exercisedNeutral = false;
            for (int t = 0; t < 40; t++)
            {
                Money before = Tick.CashTotal(s);
                var (next, verify, ctx) = M2Fixture.Step(s, CommandsFor(t).ToArray());
                Assert.True(verify.Ok, $"t={t}:\n{verify}");

                // 経路ごとに「外部（国庫・銀行・供給者・加入者）の脚を持つか」を判定し、
                // 持たない経路（＝ モデル内の移転）は現金合計に中立でなければならない。
                Money moverSum = Money.Zero;
                for (int p = 0; p < CashPaths.All.Length; p++)
                {
                    FsCode fs = CashPaths.All[p];
                    if (fs == FsCode.XFER) continue;
                    bool anyExternal = false, any = false, exception = false;
                    Money net = Money.Zero;
                    for (int i = 0; i < next.FsLedgerTick.Count; i++)
                    {
                        JournalEntry e = next.FsLedgerTick[i];
                        if (e.Fs != fs) continue;
                        if (Carrier.Verification.Verify.IsUnattributedPoolRefill(e))
                        { exception = true; if (AccountInfo.IsCashAccount(e.Account)) net += e.Amount; continue; }
                        any = true;
                        if (AccountInfo.IsCashAccount(e.Account)) net += e.Amount;
                        else if (CashPaths.IsExternalCounterpartyLeg(fs, e.Account)) anyExternal = true;
                    }
                    if (exception) { moverSum += net; continue; }        // 例外 X-1（プール補充。欠陥 D-2）
                    if (!any) continue;
                    if (anyExternal) { moverSum += net; continue; }
                    Assert.Equal(0, net.Raw);                            // 中立の分類が守られている
                    exercisedNeutral = true;
                }

                // 合計の増減は「外部との取引」だけで完全に説明できる
                Assert.Equal((Tick.CashTotal(next) - before).Raw, moverSum.Raw);
                s = next;
            }
            Assert.True(exercisedNeutral, "中立経路（F4-a・S11）が 1 度も発火していない —— 検査が空振りしている");
        }

        // ══ 陽性対照（検査そのものが機能していることの証明）═════════════════

        /// <summary>★陽性対照★ 写像表に無い脚は記帳の時点で拒否される（FR-703 の静的／実行時検査）。</summary>
        [Fact]
        public void Fr703_PostingALegOutsideTheMap_IsRejected()
        {
            var buf = new LedgerBuffer();
            // S8（法人税）に P-01（営業収益）の脚は無い
            Assert.Throws<InvalidOperationException>(() =>
                EconomyLedger.PostCash(buf, new EntityId(1), Account.P01_Revenue, new Money(-100), FsCode.S8));
            Assert.Equal(0, buf.Count);
        }

        /// <summary>★陽性対照★ 現金系勘定に `fs_code` を欠く仕訳は拒否される（34 §4.3）。</summary>
        [Fact]
        public void Fr702_CashEntryWithoutFsCode_IsRejected()
        {
            var buf = new LedgerBuffer();
            Assert.Throws<InvalidOperationException>(() =>
                Ledger.Post(buf, new JournalEntry(new EntityId(1), Account.A01_Cash, new Money(100), null)));
        }

        /// <summary>★陽性対照★ A-11（プール現金）に会社 ID を付けた仕訳は T15 が拒否する。</summary>
        [Fact]
        public void PoolLegWithCompanyId_IsRejectedAtClose()
        {
            WorldState s = M2Fixture.Create(1);
            var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Ledger.Post(ctx.Buf,
                new JournalEntry(new EntityId(1), Account.A11_AiInvestorPoolCash, new Money(10), FsCode.F4),
                CfSectionId.Investing);
            Assert.Throws<InvalidOperationException>(() => Tick.T15_CloseStatements(ctx));
        }

        // ══ 設計書の欠陥 2 件が実装で正しく処理されていること ═══════════════

        [Fact]
        public void S7_UsoContribution_PostsToP23_WithFsCodeS7()
        {
            WorldState s = M2Fixture.Create(7);
            var (next, verify, ctx) = M2Fixture.Step(s);
            Assert.True(verify.Ok, verify.ToString());

            bool found = false;
            for (int i = 0; i < next.FsLedgerTick.Count; i++)
            {
                JournalEntry e = next.FsLedgerTick[i];
                if (e.Account != Account.P23_UsoFundContribution) continue;
                found = true;
                Assert.Equal(FsCode.S7, e.Fs);
            }
            Assert.True(found, "P-23 USO 基金拠出が記帳されていない");

            // 写像表が P-23 を S7 の脚として受け入れる（42 §7.6 の表は落としている＝欠陥 D-1）
            Assert.True(CashPaths.IsLegAllowed(FsCode.S7, Account.P23_UsoFundContribution));
            // 金額 ＝ 売上高 × τ_USO（政権×難易度・切り上げ）
            Money rev = ctx.RevenueThisTick[0];
            Money expected = Round.Ceil(rev, Carrier.Core.Law.LawModule.ParamsFor(next.Difficulty).TauUso(next.Regime), Carrier.Core.Law.Scale.Bp);
            Money actual = next.PlAcc[0 * Dim.PlItems + ChartOfAccounts.PlIndex(Account.P23_UsoFundContribution)];
            Assert.Equal(expected.Raw, actual.Raw);
        }

        /// <summary>
        /// **F4 の粒度**（31 §8.1／§8.3・cash-paths §1.3）。
        /// **F4-a はプール残高を対価ぶん減らす。F4-b はプールを 1 円も動かさず、買い手 AI の現金が減る。**
        /// 恒等式 I-1〜I-5 はどちらの帰属でも成立するため、**この検査でしか区別できない。**
        /// </summary>
        [Fact]
        public void F4a_SettlesAgainstThePool_F4b_SettlesAgainstTheAiPeer()
        {
            const long proceeds = 1_000_000;
            const long cost = 1_200_000;

            // ── F4-a: 相手方 ＝ AI 投資家プール ──────────────────────────
            {
                WorldState s = M2Fixture.Create(4);
                var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                Money poolBefore = ctx.S.Pool;
                Money peerCashBefore = ctx.S.Cash[1];
                EconomyLedger.PostAssetSaleToPool(ctx.Buf, new EntityId(1),
                    new Money(proceeds), new Money(cost), Money.Zero);
                Tick.T15_CloseStatements(ctx);

                Assert.Equal(poolBefore.Raw - proceeds, ctx.S.Pool.Raw);          // プールが対価ぶん減る
                Assert.Equal(peerCashBefore.Raw, ctx.S.Cash[1].Raw);              // AI 競合は動かない
                Assert.Equal(s.Cash[0].Raw + proceeds, ctx.S.Cash[0].Raw);        // 売主に入る
            }

            // ── F4-b: 相手方 ＝ AT-13 の AI 競合（プールは代替しない）────────
            {
                WorldState s = M2Fixture.Create(4);
                var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                Money poolBefore = ctx.S.Pool;
                Money peerCashBefore = ctx.S.Cash[1];
                EconomyLedger.PostAssetSaleToPeer(ctx.Buf, new EntityId(1), new EntityId(2),
                    new Money(proceeds), new Money(cost), Money.Zero);
                Tick.T15_CloseStatements(ctx);

                Assert.Equal(poolBefore.Raw, ctx.S.Pool.Raw);                     // **プールは 1 円も動かない**
                Assert.Equal(peerCashBefore.Raw - proceeds, ctx.S.Cash[1].Raw);   // 買い手の現金が減る
                Assert.Equal(s.Cash[0].Raw + proceeds, ctx.S.Cash[0].Raw);

                // A-11 の脚が 1 本も無いこと（42 §7.6 の未細分表に従うと付いてしまう）
                for (int i = 0; i < ctx.Buf.Count; i++)
                    Assert.NotEqual(Account.A11_AiInvestorPoolCash, ctx.Buf.At(i).Account);
            }
        }

        /// <summary>
        /// ★陽性対照★ **42 §7.6 の未細分表どおりに `F4-b` へ `A-11` の脚を与えると FS-3 が落ちる。**
        /// **恒等式 I-1〜I-5 はこの誤りでは 1 本も落ちない** —— それが本検査を置いた理由である。
        /// （cash-paths §5 判断事項 (5)「恒等式が閉じていることを本件の反証に使ってはならない」）
        /// </summary>
        [Fact]
        public void PositiveControl_F4bWithAPoolLeg_PassesTheIdentitiesButFailsFs3()
        {
            const long proceeds = 1_000_000;
            WorldState s = M2Fixture.Create(5);
            var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T0_ValidateCommands(ctx);

            // 正しい F4-b の脚
            EconomyLedger.PostAssetSaleToPeer(ctx.Buf, new EntityId(1), new EntityId(2),
                new Money(proceeds), new Money(proceeds), Money.Zero);
            // **誤り**: 42 §7.6 の未細分表を字義どおりに読み、F4 に A-11 の脚も足してしまう
            Ledger.Post(ctx.Buf,
                new JournalEntry(EntityId.None, Account.A11_AiInvestorPoolCash, new Money(-proceeds), FsCode.F4),
                CfSectionId.Investing);

            Tick.T15_CloseStatements(ctx);
            var r = Carrier.Verification.Verify.Run(ctx);

            // 恒等式 5 本（I-1〜I-5）は 1 本も落ちない
            for (int i = 0; i < r.Violations.Count; i++)
                Assert.DoesNotContain(r.Violations[i].Id, new[] { "I-1", "I-2", "I-3", "I-4", "I-5" });
            // FS-3（中立性）だけが誤りを捕まえる
            Assert.Contains(r.Violations, v => v.Id == "FS-3");
        }

        /// <summary>
        /// ★陰性対照★ **F4-b をプール宛（F4-a の形）で記帳すると、恒等式も FS-3 も<u>すべて通る</u>。**
        /// **差は `Pool_t` の水準にしか現れない** —— これが cash-paths §5 判断事項 (5) が
        /// 「恒等式が閉じていることを反証に使ってはならない」と警告した破れ方そのものである。
        /// ∴ 帳簿からは検出できず、**呼び分けを構成上分ける（PostAssetSaleToPool ／ ToPeer）以外に防ぎようがない。**
        /// 本テストはその事実を固定し、将来の実装がこの区別を消したときに気づけるようにする。
        /// </summary>
        [Fact]
        public void NegativeControl_MisroutingF4bThroughThePool_IsInvisibleToEveryLedgerCheck()
        {
            const long proceeds = 1_000_000;

            WorldState s = M2Fixture.Create(5);
            var wrong = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T0_ValidateCommands(wrong);
            EconomyLedger.PostAssetSaleToPool(wrong.Buf, new EntityId(1),
                new Money(proceeds), new Money(proceeds), Money.Zero);       // ← 誤った相手方
            Tick.T15_CloseStatements(wrong);
            var rw = Carrier.Verification.Verify.Run(wrong);

            var right = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T0_ValidateCommands(right);
            EconomyLedger.PostAssetSaleToPeer(right.Buf, new EntityId(1), new EntityId(2),
                new Money(proceeds), new Money(proceeds), Money.Zero);       // ← 正しい相手方
            Tick.T15_CloseStatements(right);
            var rr = Carrier.Verification.Verify.Run(right);

            Assert.True(rw.Ok, "誤帰属でも検査は通ってしまう（この事実の確認）:\n" + rw);
            Assert.True(rr.Ok, rr.ToString());
            // 現金合計は同じ。**プール残高だけが対価ぶんずれる。**
            Assert.Equal(Tick.CashTotal(right.S).Raw, Tick.CashTotal(wrong.S).Raw);
            Assert.Equal(right.S.Pool.Raw - proceeds, wrong.S.Pool.Raw);
        }

        /// <summary>
        /// ★陽性対照★ **プールの現金移動をプレイヤーの資金繰り表に混ぜると会社別 I-2 が落ちる。**
        /// M1 の T15 は `EntityId.None` の仕訳を先頭社の欄へ寄せており、この形になっていた。
        /// </summary>
        [Fact]
        public void PositiveControl_PoolCashFlowChargedToACompany_FailsPerCompanyI2()
        {
            WorldState s = M2Fixture.Create(6);
            var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T0_ValidateCommands(ctx);
            EconomyLedger.PostAssetSaleToPool(ctx.Buf, new EntityId(1),
                new Money(1_000_000), new Money(1_000_000), Money.Zero);
            Tick.T15_CloseStatements(ctx);

            // 正しい状態では通る
            Assert.True(Carrier.Verification.Verify.Run(ctx).Ok);

            // プールの CF をプレイヤーの欄へ移す（M1 の挙動）
            for (int k = 0; k < Dim.CfSections; k++)
            {
                ctx.S.CfAcc[0 * Dim.CfSections + k] += ctx.PoolCf[k];
                ctx.PoolCf[k] = Money.Zero;
            }
            var r = Carrier.Verification.Verify.Run(ctx);
            Assert.Contains(r.Violations, v => v.Id == "I-2c");
        }

        /// <summary>F4-b は買い手不在（AT-14 の不成立分岐）では記帳しない。プールで代替しない。</summary>
        [Fact]
        public void F4b_WithNoBuyer_IsNotPostedAtAll()
        {
            var buf = new LedgerBuffer();
            Assert.Throws<ArgumentException>(() =>
                EconomyLedger.PostAssetSaleToPeer(buf, new EntityId(1), EntityId.None,
                    new Money(100), new Money(100), Money.Zero));
            Assert.Equal(0, buf.Count);
        }

        /// <summary>
        /// **INV-E3**（`Pool_t ≥ 0`）が構造的に保証されること。
        /// `ω_liq = 30%` を F4-a にも適用するため、大量売却でもプールは正のまま。
        /// </summary>
        [Fact]
        public void InvE3_PoolStaysNonNegative_UnderRepeatedLargeSales()
        {
            WorldState s = M2Fixture.Create(3);
            var huge = new SellEquipment(new EntityId(1), 0, 1, new Money(long.MaxValue / (1L << 20)));
            for (int t = 0; t < 60; t++)
            {
                var (next, verify, ctx) = M2Fixture.Step(s, huge);
                Assert.True(verify.Ok, $"t={t}:\n{verify}");
                Assert.True(next.Pool.Raw >= 0, $"t={t} Pool = {next.Pool.Raw} < 0");
                s = next;
            }
        }

        // ══ 経路 → CF 三区分（設計書が明示する 3 点の再現）═══════════════════

        [Fact]
        public void CfSection_FollowsTheLegNotJustThePathCode()
        {
            Assert.Equal(CfSectionId.Investing, CashPaths.Section(FsCode.S6, Account.A05_LicenseIntangible));
            Assert.Equal(CfSectionId.Operating, CashPaths.Section(FsCode.S6, Account.P18_LicenseAnnualFee));
            Assert.Equal(CfSectionId.Investing, CashPaths.Section(FsCode.S1, Account.A03_EquipmentCost));
            Assert.Equal(CfSectionId.Investing, CashPaths.Section(FsCode.F4, Account.A03_EquipmentCost));
            Assert.Equal(CfSectionId.Operating, CashPaths.Section(FsCode.F6, Account.P09_InterestIncomeBond));
            Assert.Equal(CfSectionId.Investing, CashPaths.Section(FsCode.F6, Account.A07_GovBond));
            Assert.Equal(CfSectionId.Operating, CashPaths.Section(FsCode.S3, Account.P11_InterestExpense));
            Assert.Equal(CfSectionId.Financing, CashPaths.Section(FsCode.S3, Account.L01_InterestBearingDebt));
            Assert.Equal(CfSectionId.Operating, CashPaths.Section(FsCode.F1, Account.P01_Revenue));
            Assert.Equal(CfSectionId.Financing, CashPaths.Section(FsCode.F2, Account.L01_InterestBearingDebt));
            Assert.Equal(CfSectionId.Financing, CashPaths.Section(FsCode.S4, Account.E02_RetainedEarnings));
        }

        [Fact]
        public void PathDomains_ArePartitioned_WithNoUnassignedPaths()
        {
            var unassigned = new List<string>();
            for (int i = 0; i < CashPaths.All.Length; i++)
            {
                FsCode fs = CashPaths.All[i];
                if (fs == FsCode.XFER) continue;
                if (CashPaths.Domain(fs) == PathDomain.Unassigned) unassigned.Add(fs.ToString());
            }
            Assert.Empty(unassigned);
        }
    }
}

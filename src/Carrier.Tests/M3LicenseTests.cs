using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Mono.Cecil;
using Mono.Cecil.Cil;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>`docs/core/politics-law.md` §7（免許制度）の検査。</summary>
    public class M3LicenseTests
    {
        // ── LIC-1・LIC-2 ─────────────────────────────────────────────────────

        [Fact]
        public void LIC1_Grant_SetsExpiryToFortyTicks_FromGrantTick()
        {
            WorldState s = M3Fixture.New();
            s.Tick = new TickIndex(7);
            M3Fixture.Grant(s, 0, 1, 0, 1, 1_000_000);
            Assert.Equal(47, s.Licenses[0].Expiry.Value);
            Assert.Equal(7, s.Licenses[0].GrantedTick.Value);
            Assert.True(s.CompaniesArr[0].EverHeldLicense);          // I-7f
        }

        /// <summary>
        /// **LIC-2 ＋ 欠陥 F-24**: 年次免許料は **4 ティックごと**であり毎ティックではない。
        /// 40 ティックの保有で発生回数は **10 回**（現行の `Tick.T8` は 40 回請求している）。
        /// </summary>
        [Fact]
        public void LIC2_AnnualFee_IsChargedEveryFourTicks_NotEveryTick()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            License lic = s.Licenses[0];

            int due = 0;
            for (int t = 0; t <= 40; t++)
                if (LicenseFees.AnnualFeeDue(in lic, new TickIndex(t))) due++;
            Assert.Equal(10, due);                                   // 4, 8, ..., 40
            Assert.False(LicenseFees.AnnualFeeDue(in lic, new TickIndex(0)));   // 取得ティックには課さない
            Assert.False(LicenseFees.AnnualFeeDue(in lic, new TickIndex(1)));
            Assert.True(LicenseFees.AnnualFeeDue(in lic, new TickIndex(4)));
        }

        /// <summary>LIC-2: `ceil(0.02 × v_pub_frozen)`。**凍結値**であり再計算しない（AUC-19b）。</summary>
        [Fact]
        public void LIC2_AnnualFee_UsesFrozenVpub_AndCeils()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_051);
            License lic = s.Licenses[0];
            Assert.Equal(20_002, LicenseFees.AnnualFeeAmount(in lic).Raw);     // ceil(20001.02)

            // 相場が動いても凍結値は変わらない
            lic.VPubFrozen = new Money(1_000_051);
            Assert.Equal(20_002, LicenseFees.AnnualFeeAmount(in lic).Raw);
        }

        /// <summary>LIC-2: 記帳は **P-18／S6**（期間費用）。</summary>
        [Fact]
        public void LIC2_AnnualFee_PostsToP18_S6()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(4);
            License lic = s.Licenses[0];
            Money fee = LicenseFees.PostAnnualFee(s, in lic, buf, ev);
            Assert.Equal(20_000, fee.Raw);
            Assert.Equal(20_000, M3Fixture.Sum(buf, Account.P18_LicenseAnnualFee).Raw);
            Assert.Equal(-20_000, M3Fixture.CashSum(buf, FsCode.S6).Raw);
        }

        // ── LIC-3 マイルストーン ─────────────────────────────────────────────

        /// <summary>LIC-3: ティア表（低 5/45/60・中 7.5/60/78・高 10/72/90。+8 は開局の率）と期限 +8/+16/+24。</summary>
        [Fact]
        public void LIC3_Milestones_MatchTheTierTable()
        {
            var expected = new long[,] { { 500, 4_500, 6_000 }, { 750, 6_000, 7_800 }, { 1_000, 7_200, 9_000 } };
            for (int tier = 0; tier < 3; tier++)
            {
                Milestone[] ms = LicenseRules.MakeMilestones(new TickIndex(10), tier);
                Assert.Equal(3, ms.Length);
                for (int i = 0; i < 3; i++)
                {
                    Assert.Equal(10 + LawParams.MilestoneDeadlineOffsets[i], ms[i].Deadline.Value);
                    Assert.Equal(LicenseRules.BpToFx(expected[tier, i]).Raw, ms[i].TargetCov.Raw);
                    Assert.False(ms[i].Met);
                }
            }
        }

        /// <summary>LIC-5: 期限到来済みの未達は制裁ラダーの起点（未解消の違反）。</summary>
        [Fact]
        public void LIC5_MissedMilestone_IsAnUnresolvedBreach()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            License lic = s.Licenses[0];
            s.Tick = new TickIndex(7);
            Assert.False(SanctionLadder.HasUnresolvedBreach(s, in lic));   // 期限前
            s.Tick = new TickIndex(8);
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic));    // 期限到来で未達
        }

        /// <summary>達成判定は決定的（全国人口カバレッジと目標値の比較のみ）。</summary>
        [Fact]
        public void LIC3_MilestoneEvaluation_IsDeterministic()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 3_000);                 // 30% ≥ 25%
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);
            Assert.True(s.Licenses[0].Milestones[0].Met);
            Assert.False(s.Licenses[0].Milestones[1].Met);    // 45% には届かない
        }

        // ── LIC-6〜LIC-8 更新 ────────────────────────────────────────────────

        [Fact]
        public void LIC6_RenewalWindow_OpensFourTicksBeforeExpiry()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);        // expiry = 40
            License lic = s.Licenses[0];
            Assert.False(LicenseFees.InRenewalWindow(in lic, new TickIndex(35)));
            Assert.True(LicenseFees.InRenewalWindow(in lic, new TickIndex(36)));
            Assert.True(LicenseFees.InRenewalWindow(in lic, new TickIndex(40)));
            Assert.False(LicenseFees.InRenewalWindow(in lic, new TickIndex(41)));
        }

        [Fact]
        public void LIC6_RenewalFee_IsFifteenPercentCeil_AndCapitalisedToA05_S6()
        {
            Assert.Equal(150_001, LicenseFees.RenewalFee(new Money(1_000_005)).Raw);   // ceil(150000.75)

            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_000);
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);
            s.Tick = new TickIndex(38);
            Assert.True(LicenseFees.Renew(s, id, new Money(1_000_000), M3Fixture.P(), false, buf, ev));
            Assert.Equal(150_000, M3Fixture.Sum(buf, Account.A05_LicenseIntangible).Raw);
            Assert.Equal(-150_000, M3Fixture.CashSum(buf, FsCode.S6).Raw);
        }

        /// <summary>
        /// 更新料は A-05 に資産計上して P-18 に入れず、更新後の T_lic にわたり P-07 で償却し、満了で簿価 0 になる
        /// （economy.md §7.2.2・balance-sheet.md §8.1・§8.2。PL 裁定 answer-l3 の O1）。
        /// </summary>
        [Fact]
        public void LIC6_RenewalFee_IsNotP18_AmortizesOverTLic_AndReachesZeroAtExpiry()
        {
            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_000);
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);
            s.Tick = new TickIndex(38);
            Assert.True(LicenseFees.Renew(s, id, new Money(1_000_000), M3Fixture.P(), false, buf, ev));
            Assert.Equal(0, M3Fixture.Sum(buf, Account.P18_LicenseAnnualFee).Raw);

            // 帳簿を更新料だけにして（旧簿価は満了で 0）、次の期の償却を見る
            int a05 = WorldState.IdxCA(0, AccountInfo.Index(Account.A05_LicenseIntangible));
            int a06 = WorldState.IdxCA(0, AccountInfo.Index(Account.A06_LicenseAccumAmort));
            s.Accounts[a05] = new Money(150_000);
            s.Accounts[a06] = Money.Zero;
            var revenue = new Money[Dim.Companies];
            var amort = new LedgerBuffer();
            Carrier.Core.Economy.BusinessEconomy.OperatingCostsAndDepreciation(s, amort, revenue);
            Assert.Equal(150_000 / LawParams.TLic, M3Fixture.Sum(amort, Account.P07_AmortizationLicense).Raw);

            // 満了（保有中の免許が無い）なら残りの簿価をその期に全額償却して 0 にする
            int i = LicenseRules.IndexOf(s, id);
            License lic = s.Licenses[i];
            lic.Status = LicenseStatus.Expired;
            s.Licenses[i] = lic;
            var last = new LedgerBuffer();
            Carrier.Core.Economy.BusinessEconomy.OperatingCostsAndDepreciation(s, last, revenue);
            Assert.Equal(150_000, M3Fixture.Sum(last, Account.P07_AmortizationLicense).Raw);
        }

        /// <summary>
        /// **LIC-7**: 更新は**確率過程ではなく決定的な適格判定**。
        /// 同一状態を何度評価しても同じ結果になり、乱数ストリームを 1 本も消費しない。
        /// </summary>
        [Fact]
        public void LIC7_Renewal_IsDeterministic_NotADraw()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_000);
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);
            s.Tick = new TickIndex(38);
            License lic = s.Licenses[0];
            RenewalDenial first = LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false);
            for (int i = 0; i < 50; i++)
                Assert.Equal(first, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            Assert.Equal(RenewalDenial.None, first);

            // シードを変えても結果が変わらない（＝ 乱数に依存していない）
            s.MasterSeed = 987654321;
            Assert.Equal(first, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
        }

        [Fact]
        public void LIC7_ThreeConditions_EachDeniesRenewal()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            s.Tick = new TickIndex(38);
            License lic = s.Licenses[0];

            // 条件 1: マイルストーン未達
            Assert.Equal(RenewalDenial.MilestonesUnmet,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            // ロビイング成功で 1 件まで不問 —— 未達 3 件では救済されない
            Assert.Equal(RenewalDenial.MilestonesUnmet,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), true));

            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }
            // 条件 2: 直近 16 ティックに第 3 段以上
            lic.SanctionStep = 3; lic.CurrentSanctionStep = 3; lic.SanctionEnteredTick = new TickIndex(30);
            Assert.Equal(RenewalDenial.RecentSanction,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            lic.SanctionEnteredTick = new TickIndex(10);          // 16 ティックより前
            Assert.Equal(RenewalDenial.None, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            // 条件 3: 更新料を払えない
            s.Cash[0] = new Money(1);
            Assert.Equal(RenewalDenial.CannotPayFee,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
        }

        /// <summary>LIC-7 条件 1 のロビイング救済は**未達 1 件のとき**に効く。</summary>
        [Fact]
        public void LIC7_LobbyForgivesExactlyOneUnmetMilestone()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            s.Tick = new TickIndex(38);
            License lic = s.Licenses[0];
            for (int i = 0; i < 2; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }
            Assert.Equal(RenewalDenial.MilestonesUnmet,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            Assert.Equal(RenewalDenial.None,
                LicenseFees.CanRenew(s, in lic, new Money(1_000_000), true));
        }

        /// <summary>LIC-8: 更新でティアはレジーム値・マイルストーンは再起算・更新回は +1。</summary>
        [Fact]
        public void LIC8_Renew_UpdatesTierAndRestartsMilestones_AndIncrementsCount()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;                              // tier_cov = 中（1）
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_500);
            var (buf, ev) = M3Fixture.Buffers();
            LicenseRules.EvaluateMilestones(s, 0, ev);
            s.Tick = new TickIndex(37);
            Assert.True(LicenseFees.Renew(s, id, new Money(1_000_000), M3Fixture.P(), false, buf, ev));

            License lic = s.Licenses[0];
            Assert.Equal(1, lic.Tier);
            Assert.Equal(77, lic.Expiry.Value);                 // 37 + 40
            Assert.Equal(37 + 8, lic.Milestones[0].Deadline.Value);
            Assert.Equal(1, lic.RenewalCount);
        }

        // ── LIC-12〜LIC-13c 移転・生涯値 ───────────────────────────────────────

        /// <summary>LIC-13: 移転で 5 項目が引き継がれる。書込集合は `holder` のみ。</summary>
        [Fact]
        public void LIC13_Transfer_PreservesAllFiveItems()
        {
            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            License before = s.Licenses[0];
            before.RenewalCount = 3; before.Violations = 5; before.SanctionStep = 2; before.CurrentSanctionStep = 2;
            before.SanctionEnteredTick = new TickIndex(11); before.ViolationsAtStep4Entry = 4;
            s.Licenses[0] = before;

            var ev = new EventBuffer();
            Assert.True(LicenseTransfer.Transfer(s, id, M3Fixture.Id(s, 2), ev));
            License after = s.Licenses[0];

            Assert.Equal(M3Fixture.Id(s, 2), after.Holder);      // 唯一変わるもの
            Assert.Equal(before.Expiry, after.Expiry);           // ① 有効期間の残余
            Assert.Equal(before.Tier, after.Tier);               // ② 義務ティア
            Assert.Same(before.Milestones, after.Milestones);    // ③ マイルストーンの起算点
            Assert.Equal(before.Violations, after.Violations);   // ④ 違反履歴
            Assert.Equal(before.RenewalCount, after.RenewalCount);   // ⑤ 更新回
            Assert.Equal(before.SanctionStep, after.SanctionStep);
            Assert.Equal(before.VPubFrozen, after.VPubFrozen);
            Assert.Equal(before.GrantedTick, after.GrantedTick);
        }

        /// <summary>
        /// **CHK-11・CHK-17**: `renewal_count` と `sanction_step` が
        /// **4 経路すべて**（① M&amp;A 移転 ② 返上 ③ 剥奪 ④ 再オークションによる再取得）で
        /// リセットも後退もしないこと。**免許 ID も不変。**
        /// </summary>
        [Fact]
        public void CHK11_17_LifetimeValues_SurviveAllFourPaths()
        {
            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 3, 1, 0, 1_000_000);
            License l = s.Licenses[0];
            l.RenewalCount = 7; l.Violations = 9; l.SanctionStep = 3; l.CurrentSanctionStep = 3;
            s.Licenses[0] = l;
            var (buf, ev) = M3Fixture.Buffers();

            // ① M&A 移転
            LicenseTransfer.Transfer(s, id, M3Fixture.Id(s, 1), ev);
            AssertLifetime(s, id, 7, 9, 3);

            // ② 返上（AT-15）
            RemedyPlanner.SurrenderLicense(s, id, buf, ev);
            Assert.Equal(LicenseStatus.Returned, s.Licenses[0].Status);
            Assert.False(s.Licenses[0].Holder.IsValid);
            AssertLifetime(s, id, 7, 9, 3);

            // ④ 再オークションによる再取得（AUC-17。同一 (band, gen) の免許を再利用する）
            EntityId regranted = LicenseGrant.Grant(s, 3, 1, 2, new Money(2_000_000), M3Fixture.Id(s, 2), ev);
            Assert.Equal(id, regranted);                            // 免許 ID は不変（LIC-13b）
            Assert.Single(s.Licenses);                              // 実体は増えない
            AssertLifetime(s, id, 7, 9, 3);
            Assert.Equal(2, s.Licenses[0].Tier);                    // 付与ごとの値はリセットされる
            Assert.Equal(s.Tick + LawParams.TLic, s.Licenses[0].Expiry);

            // ③ 剥奪（LIC-10 第 5 段）
            LicenseRevocation.Revoke(s, 0, buf, ev);
            Assert.Equal(LicenseStatus.Revoked, s.Licenses[0].Status);
            AssertLifetime(s, id, 7, 9, 3);
            Assert.Single(s.Licenses);                              // LIC-13c: 実体を削除しない
        }

        private static void AssertLifetime(WorldState s, EntityId id, int renewals, int violations, int step)
        {
            int i = LicenseRules.IndexOf(s, id);
            Assert.True(i >= 0, "免許の実体が消えている（LIC-13c 違反）");
            Assert.Equal(renewals, s.Licenses[i].RenewalCount);
            Assert.Equal(violations, s.Licenses[i].Violations);
            Assert.Equal(step, s.Licenses[i].SanctionStep);
        }

        /// <summary>★陽性対照★ 生涯値の検査に検出力があること（付与でリセットしたら落ちる）。</summary>
        [Fact]
        public void CHK17_PositiveControl_ResetWouldBeDetected()
        {
            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 3, 1, 0, 1_000_000);
            License l = s.Licenses[0];
            l.SanctionStep = 3; l.CurrentSanctionStep = 3; l.RenewalCount = 7;
            s.Licenses[0] = l;
            // 「付与で生涯値を洗い流す」誤実装を模す
            l = s.Licenses[0]; l.SanctionStep = 0; l.CurrentSanctionStep = 0; l.RenewalCount = 0; s.Licenses[0] = l;
            Assert.Throws<Xunit.Sdk.EqualException>(() => AssertLifetime(s, id, 7, 3, 3));
        }

        /// <summary>AT-15／LIC-10: 返上・剥奪はいずれも免許除却損（P-13。**非現金**）を立てる。</summary>
        [Fact]
        public void LicenseWriteOff_IsNonCash_AndHitsP13()
        {
            WorldState s = M3Fixture.New();
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A05_LicenseIntangible))] = new Money(500_000);
            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.SurrenderLicense(s, id, buf, ev);

            Assert.Equal(500_000, M3Fixture.Sum(buf, Account.P13_LicenseWriteOff).Raw);
            Assert.Equal(-500_000, M3Fixture.Sum(buf, Account.A05_LicenseIntangible).Raw);
            for (int i = 0; i < buf.Count; i++) Assert.Null(buf.At(i).Fs);      // 非現金（fs_code = null）
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LotReturnedToRegulator>(ev));   // AUC-17 へ
        }

        // ── CHK-A／CHK-B／CHK-C 静的検査 ─────────────────────────────────────

        /// <summary>
        /// **CHK-B**: `LicenseGrant.Grant` が **M&amp;A 経路（`Antitrust`・`RemedyPlanner`）から到達不能**、
        /// `LicenseTransfer.Transfer` が**オークション経路から到達不能**であること。
        /// </summary>
        [Fact]
        public void CHKB_GrantAndTransfer_AreMutuallyUnreachable()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            var graph = BuildCallGraph(asm);

            string grant = "Carrier.Core.Law.LicenseGrant::Grant";
            string transfer = "Carrier.Core.Law.LicenseTransfer::Transfer";

            foreach (string root in Roots(graph, "Carrier.Core.Law.Antitrust", "Carrier.Core.Law.RemedyPlanner"))
                Assert.False(Reaches(graph, root, grant),
                    $"CHK-B 違反: M&A 経路 {root} から GrantLicense に到達する");

            foreach (string root in Roots(graph, "Carrier.Core.Politics"))
                Assert.False(Reaches(graph, root, transfer),
                    $"CHK-B 違反: オークション経路 {root} から TransferLicense に到達する");
        }

        /// <summary>★陽性対照★ 呼び出しグラフの到達判定に検出力があること。</summary>
        [Fact]
        public void CHKB_PositiveControl_ReachabilityDetectsRealEdges()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            var graph = BuildCallGraph(asm);
            // LawModule.StepT8 → SanctionLadder.Step は実在する辺であり、検出できなければ検査が壊れている
            Assert.True(Reaches(graph, "Carrier.Core.Law.LawModule::StepT8",
                                "Carrier.Core.Law.SanctionLadder::Step"),
                "陽性対照が検出されなかった —— 呼び出しグラフ検査が機能していない");
        }

        /// <summary>
        /// **CHK-C**: `License.SanctionStep` に書き込む型は `SanctionLadder` **だけ**、
        /// `License.RenewalCount` に書き込む型は `LicenseFees` **だけ**であること。
        /// </summary>
        [Fact]
        public void CHKC_LifetimeFields_HaveASingleWriter()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            Assert.Equal(new[] { "Carrier.Core.Law.SanctionLadder" }, WritersOf(asm, "SanctionStep"));
            Assert.Equal(new[] { "Carrier.Core.Law.LicenseFees" }, WritersOf(asm, "RenewalCount"));
            // 免許 ID を書くのは**生成点のみ**（オブジェクト初期化子）。書き換える経路は無い。
            Assert.Equal(new[] { "Carrier.Core.Law.LicenseGrant" }, WritersOf(asm, "Id"));
        }

        private static bool LeadsToIndirectStore(Instruction start)
        {
            Instruction? cur = start.Next;
            for (int k = 0; k < 8 && cur is not null; k++, cur = cur.Next)
            {
                string n = cur.OpCode.Name ?? "";
                if (n.StartsWith("stind", StringComparison.Ordinal)) return true;
                if (n == "dup" || n.StartsWith("ldind", StringComparison.Ordinal)
                    || n.StartsWith("ldc.", StringComparison.Ordinal)
                    || n == "add" || n == "sub" || n.StartsWith("conv.", StringComparison.Ordinal)) continue;
                return false;
            }
            return false;
        }

        private static string[] WritersOf(AssemblyDefinition asm, string fieldName)
        {
            var set = new SortedSet<string>(StringComparer.Ordinal);
            foreach (ModuleDefinition mod in asm.Modules)
                foreach (TypeDefinition t in mod.GetTypes())
                {
                    if (!t.FullName.StartsWith("Carrier.Core.Law.", StringComparison.Ordinal)) continue;
                    foreach (MethodDefinition m in t.Methods)
                    {
                        if (!m.HasBody) continue;
                        foreach (Instruction ins in m.Body.Instructions)
                        {
                            bool isStore = ins.OpCode == OpCodes.Stfld;
                            bool isAddrStore = ins.OpCode == OpCodes.Ldflda && LeadsToIndirectStore(ins);
                            if (!isStore && !isAddrStore) continue;
                            if (ins.Operand is not FieldReference fr) continue;
                            if (fr.DeclaringType.FullName != "Carrier.Core.Model.License") continue;
                            if (fr.Name != fieldName) continue;
                            set.Add(t.FullName);
                        }
                    }
                }
            return set.ToArray();
        }

        [Fact]
        public void D2_26_AuctionGrantPath_IsWiredToLawAndHasNoSecondImplementation()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            var graph = BuildCallGraph(asm);

            const string auctionGrant = "Carrier.Core.Politics.AuctionSettlement::GrantLicense";
            const string lawGrant = "Carrier.Core.Law.LicenseGrant::Grant";

            // ① オークション決済は法規制側の付与を呼ぶ（配線が生きている）
            Assert.True(Reaches(graph, auctionGrant, lawGrant),
                "D2-26 違反: オークション決済が `Law.LicenseGrant.Grant` を呼んでいない");
            Assert.True(Reaches(graph, "Carrier.Core.Politics.AuctionSettlement::Settle", lawGrant),
                "D2-26 違反: 決済の実経路から法規制側の付与へ到達しない");

            // ② 付与の数表がオークション側に**復活していない**
            //    （`AuctionLicenseTerms.MakeMilestones`／`TLicTicks` を付与経路が読んだら F-30 の再演）
            Assert.False(Reaches(graph, auctionGrant,
                                 "Carrier.Core.Politics.AuctionLicenseTerms::MakeMilestones"),
                "F-30 の再演: 付与経路がオークション側のマイルストーン表を読んでいる");

            // ③ 逆向き（法規制側がオークション側の表を読む）も禁じる —— 統合先は Law の表である
            Assert.False(Reaches(graph, lawGrant, "Carrier.Core.Politics.AuctionLicenseTerms::MakeMilestones"),
                "F-30 の再演: 法規制側の付与がオークション側の表を読んでいる");

            // ④ 陽性対照 —— この到達判定に検出力があること（実在する辺を必ず拾う）
            Assert.True(Reaches(graph, lawGrant, "Carrier.Core.Law.LicenseRules::MakeMilestones"),
                "陽性対照が検出されなかった —— 到達判定が機能していない");
        }

        [Fact]
        public void LIC7_RenewalReview_IsReachableFromTheTickPipeline()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            var graph = BuildCallGraph(asm);

            const string tick = "Carrier.Core.TickPipeline.Tick::T8_LicensingAuction";
            Assert.True(graph.ContainsKey(tick), $"段の入口 {tick} が見つからない（段の名前が変わった？）");

            Assert.True(Reaches(graph, tick, "Carrier.Core.Law.LicenseRenewalReview::Review"),
                "LIC-7 の更新審査がティックから到達不能 —— 純関数が在るだけでは実装ではない");
            Assert.True(Reaches(graph, tick, "Carrier.Core.Law.LicenseRenewalReview::Expire"),
                "`Expired` を書く経路がティックから到達不能 —— AUC-17 の 3 経路目が構造的に開かない");
            Assert.True(Reaches(graph, tick, "Carrier.Core.Politics.LobbyEffect::RenewalRelief"),
                "LOB-8 の免許更新分岐が未接続 —— 読み手 0 の API になっている");
        }

        private static Dictionary<string, List<string>> BuildCallGraph(AssemblyDefinition asm)
        {
            var g = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            foreach (ModuleDefinition mod in asm.Modules)
                foreach (TypeDefinition t in mod.GetTypes())
                    foreach (MethodDefinition m in t.Methods)
                    {
                        string key = $"{t.FullName}::{m.Name}";
                        if (!g.TryGetValue(key, out var outs)) { outs = new List<string>(); g[key] = outs; }
                        if (!m.HasBody) continue;
                        foreach (Instruction ins in m.Body.Instructions)
                        {
                            if (ins.OpCode != OpCodes.Call && ins.OpCode != OpCodes.Callvirt) continue;
                            if (ins.Operand is not MethodReference mr) continue;
                            string callee = $"{mr.DeclaringType.FullName}::{mr.Name}";
                            if (!outs.Contains(callee)) outs.Add(callee);
                        }
                    }
            return g;
        }

        private static List<string> Roots(Dictionary<string, List<string>> g, params string[] typePrefixes)
        {
            var roots = new List<string>();
            foreach (string k in g.Keys.OrderBy(x => x, StringComparer.Ordinal))
                foreach (string p in typePrefixes)
                    if (k.StartsWith(p + "::", StringComparison.Ordinal)
                        || k.StartsWith(p + ".", StringComparison.Ordinal))
                    { roots.Add(k); break; }
            return roots;
        }

        private static bool Reaches(Dictionary<string, List<string>> g, string from, string to)
        {
            var seen = new HashSet<string>(StringComparer.Ordinal) { from };
            var stack = new Stack<string>();
            stack.Push(from);
            while (stack.Count > 0)
            {
                string cur = stack.Pop();
                if (!g.TryGetValue(cur, out var outs)) continue;
                for (int i = 0; i < outs.Count; i++)
                {
                    if (outs[i] == to) return true;
                    if (seen.Add(outs[i])) stack.Push(outs[i]);
                }
            }
            return false;
        }
    }
}

using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M3SanctionLadderTests
    {
        private readonly ITestOutputHelper _o;
        public M3SanctionLadderTests(ITestOutputHelper o) => _o = o;

        // ══ 観測用の共通部品 ══════════════════════════════════════════════════

        /// <summary>ラダーだけを駆動する（`SanctionLadder.Step` のみ。他段の干渉を排する）。</summary>
        private sealed record LadderTrace(int Ticks, int MaxStep, int AtStep4, int Violations,
                                          LicenseStatus Status, int RevokedAtTick);

        private LadderTrace DriveLadder(WorldState s, LawParams p, int ticks, int startTick = 0)
        {
            int maxStep = 0, atStep4 = 0, revokedAt = -1, n = 0;
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            for (int t = startTick; t < startTick + ticks; t++)
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, p, buf, ev);
                License l = s.Licenses[0];
                if (l.SanctionStep > maxStep) maxStep = l.SanctionStep;
                if (l.SanctionStep == 4) atStep4++;
                n++;
                if (l.Status != LicenseStatus.Active) { revokedAt = t; break; }
            }
            License f = s.Licenses[0];
            return new LadderTrace(n, maxStep, atStep4, f.Violations, f.Status, revokedAt);
        }

        /// <summary>ティア 2・期限到来済みのマイルストーンを持つ免許を 1 枚置く。</summary>
        private static WorldState WorldWithBreachingLicense(int tier = 2)
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, tier, 1_000_000);
            return s;
        }

        /// <summary>第 4 段に居る免許を組み立てる（進入時点 `entered`・スナップショット整合）。</summary>
        private static void PutAtStep4(WorldState s, int entered, params (int Deadline, bool Met)[] milestones)
        {
            License lic = s.Licenses[0];
            var ms = new Milestone[milestones.Length];
            for (int i = 0; i < milestones.Length; i++)
                ms[i] = new Milestone
                {
                    Deadline = new TickIndex(milestones[i].Deadline),
                    TargetCov = Fx.One,
                    Met = milestones[i].Met,
                };
            lic.Milestones = ms;
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(entered);
            lic.Violations = 4;
            lic.ViolationsAtStep4Entry = 4;          // 進入時に計上済み（L199 と同じ形）
            s.Licenses[0] = lic;
        }

        [Fact]
        public void Reach_Step5_IsReachable_Over400Ticks_ThroughTheShippedTickPipeline()
        {
            WorldState s = M3Fixture.New(5);
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++) M3Fixture.SetEquip(s, 0, m, g, 0, 0);

            int maxStep = 0, atStep4 = 0, revokedAt = -1, ticks = 0;
            var firstAt = new Dictionary<int, int>();
            for (int t = 0; t < 400; t++)
            {
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                ticks++;
                License l = s.Licenses[0];
                if (l.SanctionStep > maxStep) maxStep = l.SanctionStep;
                if (!firstAt.ContainsKey(l.SanctionStep)) firstAt[l.SanctionStep] = s.Tick.Value;
                if (l.SanctionStep == 4) atStep4++;
                if (l.Status == LicenseStatus.Revoked) { revokedAt = s.Tick.Value; break; }
            }

            License f = s.Licenses[0];
            _o.WriteLine($"[到達 実測] {ticks} ティック駆動・最大段 = {maxStep}・第 4 段滞在 = {atStep4}"
                       + $"・剥奪 t = {revokedAt}・violations = {f.Violations}"
                       + $"（進入時 {f.ViolationsAtStep4Entry}）・status = {f.Status}"
                       + $"・ScoreAcc.LicenseRevokedCount = {s.ScoreAcc.LicenseRevokedCount}");
            foreach (var kv in firstAt) _o.WriteLine($"  段 {kv.Key} に初到達したティック = {kv.Value}");

            Assert.Equal(LawParams.SanctionStepMax, maxStep);          // 第 5 段に到達した
            Assert.False(LicenseRules.IsActive(f.Status));
            Assert.Equal(LicenseStatus.Revoked, f.Status);
            Assert.True(revokedAt > 0, "剥奪ティックが記録されていない");
            Assert.True(f.Violations > f.ViolationsAtStep4Entry,
                "述語 ④ の入力が動いていない —— 是正期間中の再違反が計数されていない");
            Assert.Equal(1, s.ScoreAcc.LicenseRevokedCount);           // ★スコアが初めて動く
        }

        [Fact]
        public void Reach_NewMilestoneDeadlineDuringCure_IsCountedAsReoffence_ThenRevokes()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 20;
            PutAtStep4(s, E, (Deadline: E, Met: false),        // 進入の原因（発生時点 == E ⇒ 再違反ではない）
                             (Deadline: E + 3, Met: false));
            var (buf, ev) = M3Fixture.Buffers();

            var viol = new List<(int T, int V, int Step)>();
            for (int t = E; t <= E + 10; t++)
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, p, buf, ev);
                License l = s.Licenses[0];
                viol.Add((t, l.Violations, l.SanctionStep));
                if (l.Status != LicenseStatus.Active) break;
            }
            foreach (var v in viol) _o.WriteLine($"  t={v.T} violations={v.V} step={v.Step}");

            License f = s.Licenses[0];
            Assert.Equal(5, f.SanctionStep);
            Assert.Equal(LicenseStatus.Revoked, f.Status);
            Assert.Equal(6, f.Violations);
            Assert.Equal(5, viol.Find(v => v.T == E + 3).V);
            Assert.Equal(4, viol.Find(v => v.T == E + 2).V);
            // 剥奪は**満了後**（elapsed >= 8）に初めて起きる
            Assert.Equal(4, viol.Find(v => v.T == E + 7).Step);
            Assert.Equal(5, viol.Find(v => v.T == E + 8).Step);
        }

        [Fact]
        public void Reach_NewUsoBreachOnsetDuringCure_IsCountedAsReoffence_ThenRevokes()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 30;
            PutAtStep4(s, E, (Deadline: E, Met: false));       // 進入の原因のみ（新しい期限は無い）
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(E + 1);
            var (buf, ev) = M3Fixture.Buffers();

            for (int t = E; t <= E + 10; t++)
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, p, buf, ev);
                if (t == E + 2) Assert.Equal(4, s.Licenses[0].Violations);   // まだ 2 ティック継続していない
                if (t == E + 3) Assert.Equal(5, s.Licenses[0].Violations);   // 発生 ＝ since + 2
                if (s.Licenses[0].Status != LicenseStatus.Active) break;
            }

            License f = s.Licenses[0];
            _o.WriteLine($"[USO 経路] step={f.SanctionStep} status={f.Status} violations={f.Violations}");
            Assert.Equal(5, f.SanctionStep);
            Assert.Equal(LicenseStatus.Revoked, f.Status);
        }

        [Fact]
        public void NoReach_CompliantLicense_IsNeverSanctioned_Over400Ticks()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            License lic = s.Licenses[0];
            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }
            s.Licenses[0] = lic;                               // 全マイルストーン達成・USO 割り込み無し

            LadderTrace tr = DriveLadder(s, p, 400);
            _o.WriteLine($"[遵守 実測] {tr.Ticks} ティック駆動・最大段 = {tr.MaxStep}"
                       + $"・第 4 段滞在 = {tr.AtStep4}・violations = {tr.Violations}・status = {tr.Status}");

            Assert.Equal(0, tr.MaxStep);
            Assert.Equal(0, tr.Violations);
            Assert.Equal(LicenseStatus.Active, tr.Status);
            Assert.Equal(0, s.ScoreAcc.LicenseRevokedCount);
        }

        [Fact]
        public void NoReach_SameBreachContinuing_IsNotAReoffence_Over400Ticks()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            PutAtStep4(s, 10, (Deadline: 10, Met: false));     // 進入の原因だけが継続する
            LadderTrace tr = DriveLadder(s, p, 400, startTick: 10);

            _o.WriteLine($"[継続のみ 実測] {tr.Ticks} ティック駆動・最大段 = {tr.MaxStep}"
                       + $"・第 4 段滞在 = {tr.AtStep4}・violations = {tr.Violations}（進入時 4）"
                       + $"・status = {tr.Status}");

            Assert.Equal(4, tr.MaxStep);
            Assert.Equal(400, tr.AtStep4);
            Assert.Equal(4, tr.Violations);                    // 1 件も計上されない
            Assert.Equal(LicenseStatus.Active, tr.Status);
            Assert.False(SanctionLadder.NewBreachOnsetDuringCure(s, s.Licenses[0]));
        }

        [Fact]
        public void NoReach_OnsetOutsideCureWindow_IsNotCountedAsReoffence()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 50;
            PutAtStep4(s, E, (Deadline: E, Met: false),
                             (Deadline: E + LawParams.DeploymentHaltCureTicks, Met: false));  // 窓の 1 つ外
            LadderTrace tr = DriveLadder(s, p, 200, startTick: E);

            _o.WriteLine($"[窓の外 実測] 発生 = E+{LawParams.DeploymentHaltCureTicks}"
                       + $"・最大段 = {tr.MaxStep}・violations = {tr.Violations}・status = {tr.Status}");
            Assert.Equal(4, tr.MaxStep);
            Assert.Equal(4, tr.Violations);
            Assert.Equal(LicenseStatus.Active, tr.Status);
        }

        /// <summary>**述語 `OnsetIsDuringCure` の境界表**（`(entered, entered + 8)` の開区間）。</summary>
        [Fact]
        public void OnsetIsDuringCure_IsTheOpenIntervalBetweenEntryAndCureExpiry()
        {
            var lic = new License { SanctionStep = 4, SanctionEnteredTick = new TickIndex(100) };
            Assert.False(SanctionLadder.OnsetIsDuringCure(in lic, 99));    // 進入前
            Assert.False(SanctionLadder.OnsetIsDuringCure(in lic, 100));   // ★進入そのものは再違反でない
            Assert.True(SanctionLadder.OnsetIsDuringCure(in lic, 101));
            Assert.True(SanctionLadder.OnsetIsDuringCure(in lic, 107));    // 100 + 8 − 1
            Assert.False(SanctionLadder.OnsetIsDuringCure(in lic, 108));
            Assert.False(SanctionLadder.OnsetIsDuringCure(in lic, 200));
        }

        [Fact]
        public void Reoffence_IsCountedAtMostOncePerStep4Spell()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 70;
            PutAtStep4(s, E, (Deadline: E, Met: false), (Deadline: E + 1, Met: false));
            var (buf, ev) = M3Fixture.Buffers();

            for (int t = E; t < E + LawParams.DeploymentHaltCureTicks; t++)   // 満了前だけ回す
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, p, buf, ev);
            }
            License f = s.Licenses[0];
            _o.WriteLine($"[冪等 実測] 是正期間 {LawParams.DeploymentHaltCureTicks} ティックで"
                       + $" violations = {f.Violations}（進入時 {f.ViolationsAtStep4Entry}）");
            Assert.Equal(4, f.SanctionStep);                   // まだ満了していない
            Assert.Equal(5, f.Violations);                     // +1 ちょうど
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.ViolationRecorded>(ev));
        }

        [Fact]
        public void Sweep_SittingAtStep4_HasNoCashCost_AndIsTerminatedOnlyByRevocationOrRenewalRefusal()
        {
            LawParams p = M3Fixture.P();
            int freeRideCells = 0, revokedCells = 0, deniedCells = 0, cells = 0;
            var report = new List<string>();

            for (int gap = 1; gap <= 12; gap++)
            for (int noFurtherDeadline = 0; noFurtherDeadline <= (gap == 1 ? 1 : 0); noFurtherDeadline++)
            {
                const int E = 12;
                WorldState s = WorldWithBreachingLicense();
                if (noFurtherDeadline == 1) PutAtStep4(s, E, (Deadline: E, Met: false));
                else PutAtStep4(s, E, (Deadline: E, Met: false), (Deadline: E + gap, Met: false));

                var buf = new LedgerBuffer();
                var ev = new EventBuffer();
                int revokedAt = -1;
                for (int t = E; t < E + 400; t++)
                {
                    s.Tick = new TickIndex(t);
                    SanctionLadder.Step(s, 0, p, buf, ev);
                    if (!LicenseRules.IsActive(s.Licenses[0].Status)) { revokedAt = t; break; }
                }

                // 第 4 段の居座りが生んだ現金制裁（S7）。**課徴金は段 1・2 でしか打たれない**
                Money s7 = M3Fixture.CashSum(buf, FsCode.S7);
                License f = s.Licenses[0];

                // 剥奪されなかったセルは、有効期間の満了で LIC-7 の更新審査に掛かる
                RenewalDenial denial = RenewalDenial.None;
                if (revokedAt < 0)
                {
                    s.Tick = f.Expiry;
                    denial = LicenseFees.CanRenew(s, in f, f.VPubFrozen, milestoneForgiven: false);
                }

                cells++;
                if (revokedAt >= 0) revokedCells++;
                else if (denial != RenewalDenial.None) deniedCells++;
                else freeRideCells++;

                report.Add($"  gap={(noFurtherDeadline == 1 ? "無し" : gap.ToString()),4}"
                         + $" 剥奪 t={revokedAt,4}（elapsed {(revokedAt < 0 ? -1 : revokedAt - E),3}）"
                         + $" violations={f.Violations} S7 現金={s7.Raw}"
                         + $" 更新審査={(revokedAt < 0 ? denial.ToString() : "—")}");
            }

            foreach (string line in report) _o.WriteLine(line);
            _o.WriteLine($"[掃引 A] {cells} セル: 剥奪 {revokedCells}／更新拒否 {deniedCells}／"
                       + $"**どちらも起きない（＝居座りが完全に無償）{freeRideCells}**");

            Assert.Equal(0, freeRideCells);
            Assert.True(revokedCells > 0, "剥奪されるセルが 1 つも無い —— 掃引の対照が成立していない");
            Assert.True(deniedCells > 0, "更新拒否だけで終わるセルが 1 つも無い —— 軸が効いていない");
        }

        [Fact]
        public void Sweep_SittingCellsThatEscapeRevocation_AreStillTerminatedByRenewalRefusal_InPipeline()
        {
            WorldState s = M3Fixture.New(5);
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++) M3Fixture.SetEquip(s, 0, m, g, 0, 0);

            int enteredStep4 = -1, expiredAt = -1, revokedAt = -1;
            long expiry = 0;
            for (int t = 0; t < 120; t++)
            {
                License l = s.Licenses[0];
                if (LicenseRules.IsActive(l.Status))
                {
                    for (int i = 0; i < l.Milestones.Length; i++)
                    {
                        Milestone ms = l.Milestones[i];
                        ms.Met = s.Tick.Value < 24 || i > 0;   // t ≥ 24 で第 1 マイルストーンだけ未達に戻す
                        l.Milestones[i] = ms;
                    }
                    if (s.Tick.Value == 24)                    // 全期限が過ぎた後で第 4 段の直前に置く
                    {
                        l.SanctionStep = 3; l.CurrentSanctionStep = 3;
                        l.SanctionEnteredTick = new TickIndex(24);
                        l.Violations = 3;
                        l.ViolationsAtStep4Entry = 0;          // まだ第 4 段に入っていない
                    }
                    s.Licenses[0] = l;
                }
                for (int k = 0; k < s.UsoBreachSince.Length; k++) s.UsoBreachSince[k] = new TickIndex(0);

                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                License c = s.Licenses[0];
                expiry = c.Expiry.Value;
                if (enteredStep4 < 0 && c.SanctionStep == 4) enteredStep4 = s.Tick.Value;
                if (revokedAt < 0 && c.Status == LicenseStatus.Revoked) revokedAt = s.Tick.Value;
                if (expiredAt < 0 && c.Status == LicenseStatus.Expired) expiredAt = s.Tick.Value;
            }

            License f = s.Licenses[0];
            _o.WriteLine($"[掃引 A 後段・パイプライン実測] 第 4 段到達 t = {enteredStep4}"
                       + $"・有効期限 = {expiry}・**Expired t = {expiredAt}**・Revoked t = {revokedAt}"
                       + $"・最終 status = {f.Status}・段 = {f.SanctionStep}"
                       + $"・violations = {f.Violations}"
                       + $"・ScoreAcc.LicenseRevokedCount = {s.ScoreAcc.LicenseRevokedCount}");

            Assert.True(enteredStep4 > 0, "第 4 段に到達しなかった —— 対照が成立していない");
            Assert.Equal(-1, revokedAt);                      // ★このセルは剥奪されない（gap 無し）
            Assert.True(expiredAt > 0,
                "**更新拒否が出荷パイプラインで発火しない** —— 第 4 段の居座りを終わらせる機構が"
                + "剥奪しか無いことになり、SL-2 は『恒久的に無償の居座り』へ格上げされる");
            Assert.Equal(LicenseStatus.Expired, f.Status);
            Assert.Equal(0, s.ScoreAcc.LicenseRevokedCount);
            Assert.False(LicenseRules.IsActive(f.Status));
        }

        [Fact]
        public void Sweep_CuringStrictlyDominatesSitting_OnTheThreeNonCashLegs()
        {
            LawParams p = M3Fixture.P();
            const int E = 40;
            int checkedPairs = 0;

            for (int cureAt = 1; cureAt < LawParams.DeploymentHaltCureTicks; cureAt++)
            {
                // ── 居座り側 ───────────────────────────────────────────────
                WorldState sit = WorldWithBreachingLicense();
                PutAtStep4(sit, E, (Deadline: E, Met: false));
                M3Fixture.SetCovBp(sit, 0, 1, M3Fixture.Bp);
                var (b1, e1) = M3Fixture.Buffers();
                for (int t = E; t <= E + 20; t++)
                { sit.Tick = new TickIndex(t); SanctionLadder.Step(sit, 0, p, b1, e1); }

                WorldState cure = WorldWithBreachingLicense();
                PutAtStep4(cure, E, (Deadline: E, Met: false));
                M3Fixture.SetCovBp(cure, 0, 1, M3Fixture.Bp);
                var (b2, e2) = M3Fixture.Buffers();
                for (int t = E; t <= E + 20; t++)
                {
                    if (t == E + cureAt)
                    {
                        License l = cure.Licenses[0];
                        for (int i = 0; i < l.Milestones.Length; i++)
                        { Milestone ms = l.Milestones[i]; ms.Met = true; l.Milestones[i] = ms; }
                        cure.Licenses[0] = l;
                    }
                    cure.Tick = new TickIndex(t); SanctionLadder.Step(cure, 0, p, b2, e2);
                }

                EntityId holder = M3Fixture.Id(sit, 0);
                Func<WorldState, EntityId, int, int, bool> deploy =
                    Carrier.Core.TickPipeline.Licensing.CanDeployGeneration;

                Assert.Equal(4, sit.Licenses[0].CurrentSanctionStep);
                Assert.Equal(3, cure.Licenses[0].CurrentSanctionStep);
                Assert.Equal(4, cure.Licenses[0].SanctionStep);          // ★記録は 4 のまま残る

                Assert.True(deploy(sit, holder, 0, 0), $"是正の枝が消えている cureAt={cureAt}");
                Assert.False(deploy(sit, holder, 0, 1), $"要求水準に達した m=1 へ伸ばせている cureAt={cureAt}");

                Assert.True(deploy(cure, holder, 0, 0), $"cureAt={cureAt}");
                Assert.True(deploy(cure, holder, 0, 1), $"cureAt={cureAt}");

                Assert.Equal(4, cure.Licenses[0].Violations);
                checkedPairs++;
            }

            _o.WriteLine($"[掃引 B] 是正時点 1..{LawParams.DeploymentHaltCureTicks - 1} の"
                       + $" {checkedPairs} 対すべてで、**是正側だけが「要求水準に達したマーケット」へ"
                       + "敷設できる。**居座り側は不足を埋めるところに限られる（D2-37 の最小限）");
            Assert.Equal(LawParams.DeploymentHaltCureTicks - 1, checkedPairs);
        }

        // ══════════════════════════════════════════════════════════════════════
        // ④ **`ScoreAcc.LicenseRevokedCount` が動き始めたことの帰結**
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void ScoreAcc_LicenseRevokedCount_MovesAndSurvivesRoundTrip_ButHasNoReader()
        {
            WorldState s = M3Fixture.New(5);
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++) M3Fixture.SetEquip(s, 0, m, g, 0, 0);
            for (int t = 0; t < 40 && s.ScoreAcc.LicenseRevokedCount == 0; t++)
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

            Assert.Equal(1, s.ScoreAcc.LicenseRevokedCount);          // ★恒に 0 ではなくなった
            Assert.True(s.ScoreAcc.SanctionGe2Count > 0);

            byte[] a = Carrier.Persistence.Serializer.ToCanonicalBytes(s);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(a);
            Assert.Equal(s.ScoreAcc.LicenseRevokedCount, back.ScoreAcc.LicenseRevokedCount);
            Assert.Equal(s.ScoreAcc.SanctionGe2Count, back.ScoreAcc.SanctionGe2Count);
            Assert.Equal(a, Carrier.Persistence.Serializer.ToCanonicalBytes(back));
            _o.WriteLine($"[ScoreAcc 実測] LicenseRevokedCount = {s.ScoreAcc.LicenseRevokedCount}"
                       + $"・SanctionGe2Count = {s.ScoreAcc.SanctionGe2Count}"
                       + $"・往復 {a.Length} バイトが一致");
        }

        [Fact]
        public void SL3_Closed_RegrantedRevokedLicense_IsSubjectToTheLadderAgain()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 12;
            PutAtStep4(s, E, (Deadline: E, Met: false), (Deadline: E + 2, Met: false));
            var (buf, ev) = M3Fixture.Buffers();
            for (int t = E; t <= E + 10 && LicenseRules.IsActive(s.Licenses[0].Status); t++)
            { s.Tick = new TickIndex(t); SanctionLadder.Step(s, 0, p, buf, ev); }

            License revoked = s.Licenses[0];
            Assert.Equal(LicenseStatus.Revoked, revoked.Status);
            Assert.Equal(LawParams.SanctionStepMax, revoked.SanctionStep);

            // ── AUC-17 の再供給 → 別の事業者が落札して再付与（同一 band/gen を再利用する経路）──
            int before = s.Licenses.Count;
            s.Tick = new TickIndex(E + 20);
            LicenseGrant.Grant(s, revoked.Band, revoked.Gen, 0, new Money(1_000_000),
                               M3Fixture.Id(s, 1), ev);
            License re = s.Licenses[0];
            Assert.Equal(before, s.Licenses.Count);                     // 同一の免許を再利用している
            Assert.Equal(revoked.Id, re.Id);
            Assert.True(LicenseRules.IsActive(re.Status));
            Assert.Equal(LawParams.SanctionStepMax, re.SanctionStep);   // ★段は生涯値として残る（LIC-13c）

            Assert.Equal(LawParams.RecidivistEntryStep, re.CurrentSanctionStep);
            Assert.Equal(new TickIndex(E + 20).Value, re.SanctionEnteredTick.Value);   // 時計（`LR2-1`）
            Assert.Equal(re.Violations, re.ViolationsAtStep4Entry);                    // 基準値（`LR2-1`）

            // ── 再取得した免許は**ラダーの制裁を受ける**（旧: あらゆる違反に対して無処分）─────
            var (buf2, ev2) = M3Fixture.Buffers();
            License brk = s.Licenses[0];
            brk.Milestones = new[] { new Milestone { Deadline = new TickIndex(E + 20), TargetCov = Fx.One, Met = false } };
            s.Licenses[0] = brk;
            int violBefore = s.Licenses[0].Violations;
            for (int t = E + 21; t < E + 421; t++)                      // 400 ティック違反し続ける
            { s.Tick = new TickIndex(t); SanctionLadder.Step(s, 0, p, buf2, ev2); }

            License f = s.Licenses[0];
            int orders = M3Fixture.CountEvents<LawEvent.CorrectionOrder>(ev2);
            int advances = M3Fixture.CountEvents<LawEvent.SanctionStepAdvanced>(ev2);
            _o.WriteLine($"[`SL-3` 塞がった・実測] 再取得後 400 ティック違反継続 —— "
                       + $"記録段 = {f.SanctionStep}・**当期段 = {f.CurrentSanctionStep}**"
                       + $"・violations = {violBefore} → {f.Violations}"
                       + $"・是正命令 {orders} 件・段の前進 {advances} 回"
                       + $"・status = {f.Status}"
                       + $"・敷設可能 = {Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, M3Fixture.Id(s, 1), 0, 0)}"
                       + $"（旧: violations 6→6・是正命令 0 件・Active・敷設可能 True）");

            Assert.True(f.Violations > violBefore, "**違反が 1 件も計上されない —— ラダーがまだ死んでいる**");
            Assert.True(orders > 0, "**是正命令が 1 件も出ない —— 第 0 段すら作動していない**");
            Assert.True(advances > 0, "**段が 1 度も前進しない**");
            Assert.Equal(4, f.CurrentSanctionStep);
            Assert.False(Carrier.Core.TickPipeline.Licensing
                           .CanDeployGeneration(s, M3Fixture.Id(s, 1), 1, 0),
                "免許を持たない世代へ敷設できている");
            // ★記録は生涯値として残り続ける（LIC-13c。分離しても記録は消えない）
            Assert.Equal(LawParams.SanctionStepMax, f.SanctionStep);
        }

        [Fact]
        public void D2_37_DeploymentHaltNowLeavesAReachableCureBranch_ButOnlyTheMinimum()
        {
            WorldState s = WorldWithBreachingLicense();
            PutAtStep4(s, 20, (Deadline: 20, Met: false));
            s.Tick = new TickIndex(20);                                  // ★期限を到来させる（旧 fixture は 0）
            EntityId holder = M3Fixture.Id(s, 0);

            int licenses = 0;
            for (int i = 0; i < s.Licenses.Count; i++) if (s.Licenses[i].Holder == holder) licenses++;
            Assert.Equal(1, licenses);                                   // 免許 1 枚の事業者（世代 0）

            var blocked = new List<int>();
            for (int g = 0; g < Dim.Gens; g++)
                if (!Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, holder, g, 0)) blocked.Add(g);

            _o.WriteLine($"[D2-37 実測] 免許 1 枚（世代 0）・第 4 段・期限到来済み。"
                       + $"敷設できない世代 = [{string.Join(",", blocked)}] / 全 {Dim.Gens} 世代"
                       + $"（旧実測は [0,1,2,3,4] ＝ 全世代）");

            Assert.DoesNotContain(0, blocked);
            Assert.Equal(Dim.Gens - 1, blocked.Count);
        }

        [Fact]
        public void KI354_CuringAtOrAfterCureExpiry_NowRegressesToStep3_InsteadOfHaltingForever()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 60;
            PutAtStep4(s, E, (Deadline: E, Met: false));
            var (buf, ev) = M3Fixture.Buffers();

            for (int t = E; t < E + LawParams.DeploymentHaltCureTicks; t++)
            { s.Tick = new TickIndex(t); SanctionLadder.Step(s, 0, p, buf, ev); }

            License l = s.Licenses[0];
            for (int i = 0; i < l.Milestones.Length; i++)
            { Milestone ms = l.Milestones[i]; ms.Met = true; l.Milestones[i] = ms; }
            s.Licenses[0] = l;

            for (int t = E + LawParams.DeploymentHaltCureTicks; t < E + 200; t++)
            { s.Tick = new TickIndex(t); SanctionLadder.Step(s, 0, p, buf, ev); }

            License f = s.Licenses[0];
            _o.WriteLine($"[KI-354 実測] elapsed == {LawParams.DeploymentHaltCureTicks} で是正 —— "
                       + $"192 ティック後 現段 = {f.CurrentSanctionStep}・生涯最高段 = {f.SanctionStep}"
                       + $"・status = {f.Status}"
                       + $"・後退事象 {M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev)} 件"
                       + $"・敷設可能 = {Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, M3Fixture.Id(s, 0), 0, 0)}");

            Assert.False(SanctionLadder.HasUnresolvedBreach(s, in f));   // 違反は解消している
            Assert.Equal(3, f.CurrentSanctionStep);                     // ★もう固着しない: 第 3 段へ後退
            Assert.Equal(4, f.SanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
            Assert.True(Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, M3Fixture.Id(s, 0), 0, 0));
        }

        [Fact]
        public void Cure_WithinPeriod_RegressesToStep3_AndNoReoffenceIsCounted()
        {
            WorldState s = WorldWithBreachingLicense();
            LawParams p = M3Fixture.P();
            const int E = 90;
            PutAtStep4(s, E, (Deadline: E, Met: false), (Deadline: E + 3, Met: false));
            var (buf, ev) = M3Fixture.Buffers();

            s.Tick = new TickIndex(E + 1);
            SanctionLadder.Step(s, 0, p, buf, ev);
            License lic = s.Licenses[0];
            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }
            s.Licenses[0] = lic;

            s.Tick = new TickIndex(E + 2);
            SanctionLadder.Step(s, 0, p, buf, ev);

            License f = s.Licenses[0];
            Assert.Equal(3, f.CurrentSanctionStep);
            Assert.Equal(4, f.SanctionStep);                   // ★生涯記録は残る（LIC-13c）
            Assert.Equal(4, f.Violations);                     // 再違反は計上されない
            Assert.Equal(LicenseStatus.Active, f.Status);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
        }

        // ══════════════════════════════════════════════════════════════════════
        // `docs/89`§5.3: プレイヤー限定の制裁イベント（演出トリガの前提。Core側事前作業）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **プレイヤー保有免許の制裁進行では`PlayerSanctionStepAdvanced`が既存`SanctionStepAdvanced`と
        /// 並行して発行される**（`docs/89`§5.3・`SanctionLadder.cs`の`lic.Holder == Antitrust.PlayerId(s)`
        /// 判定を再利用）。`REG16b_LadderIsRatchet_FreeStepIsConsumedOnce`と同じ最小構成
        /// （tier=2・tick=9で第0段から第1段へ無条件前進）を流用する。
        /// </summary>
        [Fact]
        public void Docs89_PlayerSanctionStepAdvanced_FiresForPlayerLicense()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);           // slot 0 = プレイヤー（M3Fixture.New）
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(9);

            SanctionLadder.Step(s, 0, p, buf, ev);

            Assert.Equal(1, s.Licenses[0].CurrentSanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepAdvanced>(ev));
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.PlayerSanctionStepAdvanced>(ev));
            EntityId licId = s.Licenses[0].Id;
            Assert.Contains(ev.Items, e => e is LawEvent.PlayerSanctionStepAdvanced a
                                         && a.LicenseId == licId && a.NewStep == 1);
        }

        [Fact]
        public void Docs89_PlayerSanctionStepAdvanced_DoesNotFireForAiCompetitorLicense()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 1, 1, 0, 2, 1_000_000);           // slot 1 = AI 競合（M3Fixture.New）
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(9);

            SanctionLadder.Step(s, 0, p, buf, ev);

            Assert.Equal(1, s.Licenses[0].CurrentSanctionStep);                            // ラダー自体は作動する
            Assert.NotEqual(Antitrust.PlayerId(s), s.Licenses[0].Holder);                  // 前提の確認: AI 保有
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepAdvanced>(ev));      // 既存イベントは変わらず発火
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.PlayerSanctionStepAdvanced>(ev)); // ★誤発火しない
        }
    }
}

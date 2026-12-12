using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M3LawRemediationTests
    {
        private readonly ITestOutputHelper _o;
        public M3LawRemediationTests(ITestOutputHelper o) => _o = o;

        // ══ 共通部品 ══════════════════════════════════════════════════════════

        /// <summary>免許 1 枚（band 0・gen 0）を持ち、第 4 段に居る世界。期限は到来済み。</summary>
        /// <summary>`L_capex`（`docs/core/economy.md` §13.3.1）。`DeploymentHalt.CapexLagTicks` と同値であることは既存検査が固定する。</summary>
        private const long LawCapexLag = DeploymentHalt.CapexLagTicks;

        private static WorldState Step4World(long targetBp, int entered = 20, int tick = 20)
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            {
                new Milestone { Deadline = new TickIndex(entered), TargetCov = LicenseRules.BpToFx(targetBp), Met = false },
            };
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(entered);
            lic.Violations = 4;
            lic.ViolationsAtStep4Entry = 4;
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(tick);
            for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetCovBp(s, 0, m, 0);
            return s;
        }

        private static bool LegacyCanDeploy(WorldState s, EntityId company, int gen)
        {
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License lic = s.Licenses[i];
                if (lic.Holder != company) continue;
                if (lic.Status != LicenseStatus.Active) continue;
                if (lic.Gen != gen) continue;
                if (lic.SanctionStep == 4) continue;      // deployment_halted（旧・無条件）
                return true;
            }
            return false;
        }

        // ══════════════════════════════════════════════════════════════════════
        // ① **第 4 段以外の挙動が 1 ビットも変わっていないこと**
        //    〔部長の条件 2・拘束的〕「既存テストが通る」は必要条件であって十分条件ではない。
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void D2_37_BehaviourIsBitwiseUnchanged_ForEveryStateOtherThanStep4()
        {
            const long TargetBp = 6_000;
            long[] covLevels = { 0, TargetBp - 1, TargetBp, M3Fixture.Bp };
            int cells = 0, step4Cells = 0;

            foreach (int step in new[] { 0, 1, 2, 3, 5 })
            foreach (LicenseStatus st in new[]
                     { LicenseStatus.Active, LicenseStatus.Returned, LicenseStatus.Revoked, LicenseStatus.Expired })
            foreach (long cov in covLevels)
            {
                WorldState s = Step4World(TargetBp);
                License lic = s.Licenses[0];
                lic.SanctionStep = step; lic.CurrentSanctionStep = step;
                lic.Status = st;
                // L1/L2（REG-LIC）を破らないよう holder を status に合わせる
                if (!LicenseRules.IsActive(st)) lic.Holder = EntityId.None;
                s.Licenses[0] = lic;
                for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetCovBp(s, 0, m, cov);
                EntityId holder = M3Fixture.Id(s, 0);

                for (int g = 0; g < Dim.Gens; g++)
                for (int m = 0; m < Dim.Markets; m++)
                {
                    bool now = Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, holder, g, m);
                    bool legacy = LegacyCanDeploy(s, holder, g);
                    Assert.True(now == legacy,
                        $"第 4 段以外で挙動が変わった: step={step} status={st} cov={cov} gen={g} market={m}"
                        + $" 新={now} 旧={legacy}");
                    cells++;
                }
            }

            // ★対照が空虚でないこと: 第 4 段では**実際に差が出る**（差の出ない述語なら等価性は無意味）
            {
                WorldState s = Step4World(TargetBp);
                EntityId holder = M3Fixture.Id(s, 0);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    bool now = Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, holder, 0, m);
                    bool legacy = LegacyCanDeploy(s, holder, 0);
                    if (now != legacy) step4Cells++;
                }
            }

            _o.WriteLine($"[等価性] `sanction_step != 4` の {cells} セルで新旧が完全一致。"
                       + $"第 4 段では {step4Cells}/{Dim.Markets} マーケットで**差が出る**（対照は空虚でない）");
            Assert.Equal(2_400, cells);
            Assert.True(step4Cells > 0, "第 4 段でも差が出ない —— D2-37 が何も変えていない（対照が空虚）");
        }

        [Fact]
        public void D2_37_PermissionClosesExactlyAtTheBreachedRequirement_Sweep()
        {
            var boundaries = new List<string>();
            int cells = 0, permitted = 0;

            foreach (long targetBp in new long[] { 2_500, 4_500, 6_000, 9_000 })
            {
                bool? prev = null;
                for (long covBp = 0; covBp <= M3Fixture.Bp; covBp += 100)
                {
                    WorldState s = Step4World(targetBp);
                    M3Fixture.SetCovBp(s, 0, 0, covBp);
                    bool ok = Carrier.Core.TickPipeline.Licensing
                                .CanDeployGeneration(s, M3Fixture.Id(s, 0), 0, 0);

                    Assert.True(ok == covBp < targetBp,
                        $"target={targetBp} cov={covBp} で 許可={ok}（期待 {covBp < targetBp}）");
                    if (prev is not null && prev != ok) boundaries.Add($"target={targetBp}: {covBp} で {prev}→{ok}");
                    prev = ok; cells++; if (ok) permitted++;
                }
            }

            foreach (string b in boundaries) _o.WriteLine("  " + b);
            _o.WriteLine($"[掃引 C] {cells} セル・許可 {permitted} —— 許可は要求水準でぴたりと閉じる");
            Assert.Equal(404, cells);
            Assert.Equal(4, boundaries.Count);        // 要求水準ごとに境界はちょうど 1 本
        }

        [Fact]
        public void D2_37_PermittedSetIsNeverEmpty_WhileTheCureIsStillNeeded_Sweep()
        {
            const long TargetBp = 6_000;
            int cells = 0, needCure = 0, minPermitted = int.MaxValue;
            ulong r = 0x9E3779B97F4A7C15UL;

            for (int trial = 0; trial < 300; trial++)
            {
                WorldState s = Step4World(TargetBp);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    r = r * 6364136223846793005UL + 1442695040888963407UL;
                    M3Fixture.SetCovBp(s, 0, m, (long)(r >> 40) % (M3Fixture.Bp + 1));
                }

                long national = LicenseRules.NationalCoverageBp(s, 0);
                int n = 0;
                for (int m = 0; m < Dim.Markets; m++)
                    if (Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, M3Fixture.Id(s, 0), 0, m)) n++;

                cells++;
                if (national < TargetBp)
                {
                    needCure++;
                    if (n < minPermitted) minPermitted = n;
                    Assert.True(n > 0,
                        $"**是正が必要なのに敷設できるマーケットが 1 つも無い** —— `SL-5` が再生している"
                        + $"（全国 {national} bp < 要求 {TargetBp} bp）");
                }
                else
                {
                    Assert.True(n < Dim.Markets || national < TargetBp,
                        "要求水準を満たしているのに全マーケットが開いている");
                }
            }

            _o.WriteLine($"[掃引 D] {cells} 通り・是正が必要なセル {needCure}・"
                       + $"そのうち許可マーケット数の最小 = {minPermitted}（0 なら `SL-5` の再生）");
            Assert.True(needCure > 0, "是正が必要なセルが 1 つも無い —— 掃引の対照が成立していない");
            Assert.True(minPermitted >= 1);
        }

        [Fact]
        public void D2_37_FutureMilestoneDoesNotOpenPermission()
        {
            WorldState s = Step4World(6_000, entered: 20, tick: 20);
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            {
                new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(2_500), Met = true },
                new Milestone { Deadline = new TickIndex(40), TargetCov = LicenseRules.BpToFx(9_000), Met = false },
            };
            s.Licenses[0] = lic;
            M3Fixture.SetCovBp(s, 0, 0, 3_000);       // 到来済み(2500)は達成・未到来(9000)には遠く及ばない

            bool ok = Carrier.Core.TickPipeline.Licensing.CanDeployGeneration(s, M3Fixture.Id(s, 0), 0, 0);
            _o.WriteLine($"[未到来の期限] cov=3000bp・到来済み要求 2500bp（達成）・未到来要求 9000bp"
                       + $" ⇒ 許可 = {ok}");
            Assert.False(ok);                          // ★先取りの成長は許さない
        }

        // ══════════════════════════════════════════════════════════════════════
        // ③ **出荷パイプラインで確かめる**〔部長の条件 4・拘束的〕
        //    述語の単体呼び出しだけで閉じない。`T0_Validate` → 実際の敷設まで通す。
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void D2_37_CureDeployment_IsAcceptedByTheShippedPipeline_AndGrowthIsRejected()
        {
            WorldState s = Step4World(6_000, entered: 20, tick: 20);
            M3Fixture.SetCovBp(s, 0, 0, 1_000);
            M3Fixture.SetCovBp(s, 0, 1, M3Fixture.Bp); // m=1: 要求水準を超えている（成長）
            EntityId holder = M3Fixture.Id(s, 0);

            var cmds = new ICommand[]
            {
                new PlaceCapex(holder, 0, 0, new Money(100_000)),
                new PlaceCapex(holder, 1, 0, new Money(100_000)),   // 成長
            };

            var res = Carrier.Core.TickPipeline.Tick.Run(s, cmds);
            var reasons = new Dictionary<int, ReasonCode>();
            foreach (Rejection rj in res.Rejected) reasons[rj.CommandIndex] = rj.Reason;

            foreach (Rejection rj in res.Rejected)
                _o.WriteLine($"  棄却 cmd#{rj.CommandIndex} 理由 = {rj.Reason}");

            int orders = 0;
            for (int i = 0; i < res.Next.CapexOrders.Count; i++)
                if (res.Next.CapexOrders[i].Company == holder) orders++;
            _o.WriteLine($"[パイプライン実測] 是正展開(m=0) 棄却 = {reasons.ContainsKey(0)}"
                       + $"・成長展開(m=1) 棄却 = {reasons.ContainsKey(1)}"
                       + $"・受理された capex 発注 = {orders} 件");

            Assert.False(reasons.ContainsKey(0), "是正展開が出荷パイプラインで棄却された");
            Assert.True(reasons.ContainsKey(1), "要求水準を超える展開が受理された ＝ 罰が成長の手段になる");
            Assert.Equal(ReasonCode.CapexDeploymentHalted, reasons[1]);
            Assert.Equal(1, orders);
        }

        [Fact]
        public void LR2_2_DefectWitness_TheHaltCostsAlmostNothing_AndOvershootsTheRequirement()
        {
            const long TargetBp = 6_000;
            var rows = new List<string>();
            int cells = 0, freeCells = 0;
            long worstOvershootBp = 0, worstRatioPct = 0;

            long dCore = NetworkPhysics.CoverageDenominatorRaw(0);
            foreach (long order in new long[] { dCore / 16, dCore / 64 })
            {
                long cash = long.MaxValue / 16;
                var got = new Dictionary<string, (long Book, long Cov, int Halted, int Steps)>();

                foreach (var arm in new (string Name, int Step)[] { ("居座り", 4), ("是正", 4), ("無処分", 0) })
                {
                    WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                    License lic = s.Licenses[0];
                    lic.SanctionStep = arm.Step; lic.CurrentSanctionStep = arm.Step;
                    s.Licenses[0] = lic;
                    for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(cash);
                    EntityId holder = M3Fixture.Id(s, 0);

                    int haltedTicks = 0;
                    for (int t = 0; t < LawParams.DeploymentHaltCureTicks; t++)
                    {
                        if (DeploymentHalt.IsHalted(s.Licenses[0])) haltedTicks++;
                        var cmds = new List<ICommand>();
                        if (arm.Name != "居座り")
                            for (int m = 0; m < Dim.Markets; m++)      // 攻撃者の最適応答: 打てるだけ打つ
                                cmds.Add(new PlaceCapex(holder, m, 0, new Money(order)));
                        s = Carrier.Core.TickPipeline.Tick.Run(s, cmds).Next;
                    }

                    long book = 0;
                    for (int m = 0; m < Dim.Markets; m++)
                        for (int g = 0; g < Dim.Gens; g++) book += s.Equip[WorldState.IdxCMG(0, m, g)].Raw;
                    got[arm.Name] = (book, LicenseRules.NationalCoverageBp(s, 0), haltedTicks,
                                     s.Licenses[0].SanctionStep);
                }

                var cure = got["是正"]; var free = got["無処分"]; var sit = got["居座り"];
                cells++;
                if (cure.Book >= free.Book && cure.Cov >= free.Cov) freeCells++;
                long overshoot = cure.Cov - TargetBp;
                if (overshoot > worstOvershootBp) worstOvershootBp = overshoot;
                if (free.Book > 0)
                {
                    long pct = cure.Book * 100 / free.Book;      // 停止下で到達できた割合
                    if (pct > worstRatioPct) worstRatioPct = pct;
                }

                rows.Add($"  発注/市場/t={order,20}"
                       + $" | 居座り book={sit.Book,20} cov={sit.Cov,7} 停止 {sit.Halted}t 段{sit.Steps}"
                       + $" | 是正 book={cure.Book,20} cov={cure.Cov,7} 停止 {cure.Halted}t 段{cure.Steps}"
                       + $" | 無処分 book={free.Book,20} cov={free.Cov,7}");
            }

            foreach (string row in rows) _o.WriteLine(row);
            _o.WriteLine($"[掃引 E] {cells} セル・要求水準 = {TargetBp} bp");
            _o.WriteLine($"  **停止が完全に無コストだったセル = {freeCells}/{cells}**"
                       + "（是正腕が無処分腕に並んだ ＝ 機会費用 0）");
            _o.WriteLine($"  **停止下で到達できた割合の最大 = {worstRatioPct}%**（無処分腕を 100% として）");
            _o.WriteLine($"  **要求水準の超過（オーバーシュート）の最大 = {worstOvershootBp} bp**"
                       + $"（要求 {TargetBp} bp に対し {worstOvershootBp * 100 / TargetBp}% 超過）");

            Assert.True(freeCells > 0,
                "停止が無コストになるセルが 1 つも無い —— 掃引の対照が成立していない（尺度を疑うこと）");

            _o.WriteLine($"  （超過は D2-49 ① で閉じた。本掃引では {worstOvershootBp} bp）");
        }

        [Fact]
        public void D2_44_TheInverseAgreesWithTheShippedForwardMapping()
        {
            var rows = new List<string>();
            for (int m = 0; m < Dim.Markets; m++)
            foreach (long covBp in new long[] { 500, 2_500, 4_500, 6_000, 7_800, 9_000, 10_000 })
            {
                long covRaw = LicenseRules.BpToFx(covBp).Raw;
                long needRaw = DeploymentHalt.RequiredEquipRawFor(covRaw, m);

                // ★出荷物の順写像を**そのまま**通す: 設備を needRaw だけ置いて `Tick.Run` を 1 回。
                WorldState s = Step4World(covBp, entered: 20, tick: 20);
                License l = s.Licenses[0]; l.CurrentSanctionStep = 0; s.Licenses[0] = l;   // 停止は無関係
                s.Equip[WorldState.IdxCMG(0, m, 0)] = new Money(needRaw);
                s.Stations[WorldState.IdxCMG(0, m, 0)] = new Money(needRaw);   // 局の物量（r6）
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

                long got = DeploymentHalt.CoverageBpIn(s, 0, m);
                var probe = new Milestone { TargetCov = LicenseRules.BpToFx(covBp) };
                long gateTarget = LicenseRules.MilestoneTargetBp(in probe);
                rows.Add($"  m={m} 要求 {covBp,6} bp（門の閾値 {gateTarget,6}）→ 必要簿価 {needRaw,16}"
                       + $" → 順写像の実測 {got,6} bp");
                Assert.True(got >= gateTarget,
                    $"逆写像が順写像に届かない（m={m}）: 門の閾値 {gateTarget} bp に対し実測 {got} bp"
                    + " —— `Tick.cs` T5 の順写像が変わった可能性がある");
            }
            foreach (string r in rows) _o.WriteLine(r);
            _o.WriteLine("[D2-44 ①] 逆写像 `RequiredEquipRawFor` は出荷物の順写像と 6 マーケット全数で整合している");
        }

        [Fact]
        public void PT12_SameCapexBuysLessCoverageInLargerMarkets_AndTheOrderIsStrict()
        {
            // **同額**を 6 マーケットへ置く。CORE の満被覆分の 1/2 を選ぶ
            // —— どのマーケットでも `min(1, ·)` の飽和に当たらない額であること
            //    （飽和すると 2 マーケットが 1.0 で並び、狭義単調性の主張が測れない）。
            long same = NetworkPhysics.CoverageDenominatorRaw(0) / 2;

            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            for (int m = 0; m < Dim.Markets; m++)
            {
                s.Equip[WorldState.IdxCMG(0, m, 0)] = new Money(same);
                s.Stations[WorldState.IdxCMG(0, m, 0)] = new Money(same);   // 局の物量（r6）
            }
            s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

            var bp = new long[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++)
            {
                bp[m] = DeploymentHalt.CoverageBpIn(s, 0, m);
                _o.WriteLine($"  m={m} area={NetworkPhysics.AreaOf(m),5} km²"
                           + $"・必要セル {NetworkPhysics.RequiredCells(m),5}"
                           + $"・同額 {same} CU → **被覆 {bp[m],5} bp**");
            }

            // ★★ 本検査の主張 ★★
            // ① CORE(1600) < RING(3200) < PORT(4800) < BELT(6400) の順に**狭義**に下がる
            for (int m = 0; m + 1 < 4; m++)
                Assert.True(bp[m] > bp[m + 1],
                    $"m={m}（area {NetworkPhysics.AreaOf(m)}）と m={m + 1}（area {NetworkPhysics.AreaOf(m + 1)}）で"
                    + $" 被覆が狭義に下がっていない: {bp[m]} → {bp[m + 1]}"
                    + " —— 被覆率の式から `area_m` が落ちた可能性がある（`PT-12`）");
            // ② BELT(6400) > VALE(8000)。VALE と FARN は `area_m` が等しいので**等値**であること
            //    （面積以外の何かが紛れ込んでいたら、ここが崩れる）
            Assert.True(bp[3] > bp[4], $"BELT {bp[3]} ≤ VALE {bp[4]}");
            Assert.Equal(bp[4], bp[5]);
            Assert.Equal(NetworkPhysics.CoverageDenominatorRaw(0) * 5,
                         NetworkPhysics.CoverageDenominatorRaw(5));
            Assert.InRange(bp[0] - bp[5] * 5, 0, 5);   // 2 段の切り捨ての上界（マーケットあたり 1 bp）
            _o.WriteLine("[`PT-12`] 同額投資の被覆は `area_m` に反比例する"
                       + $"（CORE {bp[0]} bp : FARN {bp[5]} bp ≒ 5 : 1。分母比は厳密に 5）");
        }

        [Fact]
        public void D2_44_OvershootIsRejected_ButTheExactCureAmountIsAccepted_InPipeline()
        {
            const long TargetBp = 6_000;
            WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 8);
            EntityId holder = M3Fixture.Id(s, 0);

            long need = DeploymentHalt.RemainingCureCapacity(s, in s.Licenses.ToArray()[0], 0);
            Assert.True(need > 0, "是正の残量が 0 —— 対照が空虚");

            // ① ちょうど必要量 → 受理
            var okRes = Carrier.Core.TickPipeline.Tick.Run(s, new ICommand[]
                { new PlaceCapex(holder, 0, 0, new Money(need)) });
            bool okRejected = false;
            foreach (Rejection rj in okRes.Rejected)
                if (rj.Reason == ReasonCode.CapexDeploymentHalted) okRejected = true;

            var bigRes = Carrier.Core.TickPipeline.Tick.Run(s, new ICommand[]
                { new PlaceCapex(holder, 0, 0, new Money(need * 4)) });
            bool bigRejected = false;
            foreach (Rejection rj in bigRes.Rejected)
                if (rj.Reason == ReasonCode.CapexDeploymentHalted) bigRejected = true;

            _o.WriteLine($"[D2-44 ① 実測] 是正の残量 = {need}"
                       + $"・ちょうど必要量 棄却 = {okRejected}・4 倍 棄却 = {bigRejected}");

            Assert.False(okRejected, "**必要量ちょうどが棄却された** —— 是正の枝が量の次元で潰れている");
            Assert.True(bigRejected, "**要求水準を大きく超える敷設が受理された** —— 超過が閉じていない");
        }

        [Fact]
        public void D2_49_TheInstallmentScheduleAgreesWithTheShippedOne()
        {
            Assert.Equal(Carrier.Core.TickPipeline.GameConstants.LCapex, DeploymentHalt.CapexLagTicks);
            foreach (long amt in new long[] { 1, 7, 100, 999, 1_000_000, 123_456_789 })
            {
                var o = new CapexOrder { Amount = new Money(amt), OrderTick = new TickIndex(0) };
                long total = 0;
                for (int k = 0; k <= DeploymentHalt.CapexLagTicks; k++)
                {
                    long mine = DeploymentHalt.InstallmentRaw(new Money(amt), k);
                    long ship = Carrier.Core.TickPipeline.Tick.Installment(in o, new TickIndex(k)).Raw;
                    Assert.True(mine == ship, $"分割が食い違う amt={amt} k={k} 自={mine} 出荷={ship}");
                    total += mine;
                }
                Assert.Equal(amt, total);              // 総和は発注額そのもの（取りこぼしが無い）
            }
            _o.WriteLine("[D2-49 ①] 50/30/20 の分割表は出荷物と一致（総和 ＝ 発注額）");
        }

        [Fact]
        public void D2_49_OvershootIsZero_WhenInFlightOrdersAreCounted()
        {
            const long TargetBp = 6_000;
            long worstOvershoot = long.MinValue;
            var rows = new List<string>();

            long dCore = NetworkPhysics.CoverageDenominatorRaw(0);
            foreach (long order in new long[] { dCore * 2, dCore / 2 })
            {
                WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 16);
                EntityId holder = M3Fixture.Id(s, 0);

                // 攻撃者の最適応答: **毎ティック、打てるだけ打つ**
                for (int t = 0; t < 16; t++)
                {
                    var cmds = new List<ICommand>();
                    for (int m = 0; m < Dim.Markets; m++)
                        cmds.Add(new PlaceCapex(holder, m, 0, new Money(order)));
                    s = Carrier.Core.TickPipeline.Tick.Run(s, cmds).Next;
                }

                long cov = LicenseRules.NationalCoverageBp(s, 0);
                long over = cov - TargetBp;
                if (over > worstOvershoot) worstOvershoot = over;
                rows.Add($"  発注/市場/t={order,20} → 全国被覆 {cov,7} bp（要求 {TargetBp} bp・超過 {over,7} bp）");
            }

            foreach (string r in rows) _o.WriteLine(r);
            _o.WriteLine($"[D2-49 ①] **超過の最大 = {worstOvershoot} bp**"
                       + "（旧: 可否のみ +3714 bp / 量のみ +938 bp）");

            // ★超過が無いこと。**発注残を数えたので、同じ不足に二度払えない。**
            Assert.True(worstOvershoot <= 0,
                $"**要求水準を {worstOvershoot} bp 超過している** —— 発注残の計上が漏れている");

            {
                WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 16);
                EntityId holder = M3Fixture.Id(s, 0);
                long peak = 0;
                for (int t = 0; t < 24; t++)
                {
                    var cmds = new List<ICommand>();
                    for (int m = 0; m < Dim.Markets; m++)
                    {
                        long remain = DeploymentHalt.RemainingCureCapacity(s, in s.Licenses.ToArray()[0], m);
                        if (remain > 0) cmds.Add(new PlaceCapex(holder, m, 0, new Money(remain)));
                    }
                    s = Carrier.Core.TickPipeline.Tick.Run(s, cmds).Next;
                    long now = LicenseRules.NationalCoverageBp(s, 0);
                    if (now > peak) peak = now;
                }
                long reached = peak;
                long terminal = LicenseRules.NationalCoverageBp(s, 0);
                _o.WriteLine($"[D2-49 ① 到達性] 残量ちょうどで発注 → 全国被覆の到達点 {reached} bp"
                           + $"（要求 {TargetBp} bp・終端 {terminal} bp）");
                Assert.True(reached >= TargetBp,
                    $"是正が要求水準に到達しない（到達点 {reached} bp / 要求 {TargetBp} bp）"
                    + " —— `LR2-11` が再発した。下限添字か `DecayDuringLandingWindow` を疑うこと");

                long overshootCap = (LawCapexLag * TargetBp + EconParams.LDepTicks - 1) / EconParams.LDepTicks;
                Assert.True(reached - TargetBp <= overshootCap,
                    $"要求水準を {reached - TargetBp} bp 超過した（導出上界 {overshootCap} bp）"
                    + " —— 発注残の計上が緩んだか、補正項が窓より長く積んでいる");

                Assert.True(terminal < TargetBp,
                    $"終端で要求水準を維持している（{terminal} bp）—— 発注を止めたのに減衰していない（`SF-1` の再発）");
            }
        }

        [Fact]
        public void D2_41_Step4_CannotBidInNewAuctions_ButTheCureBranchIsUntouched()
        {
            var P = Carrier.Core.Politics.AuctionParams.Default;
            var results = new List<(int Step, ReasonCode Rc, bool CanDeploy)>();

            foreach (int step in new[] { 0, 1, 2, 3, 4 })
            {
                WorldState s = M3AuctionFixture.Create();
                var buf = new LedgerBuffer();
                var ev = new EventBuffer();
                s.Tick = new TickIndex(11);
                Carrier.Core.Politics.AuctionEngine.Step(s, P, buf, ev);
                Lot lot = s.ActiveLots[0];
                s.BidCap[0] = new Money(long.MaxValue / 4);
                s.Tick = new TickIndex(18);                       // AUC-3 の受理窓

                // 会社 0 に第 `step` 段の免許を持たせる（違反は成立させておく）
                EntityId holder = M3Fixture.Id(s, 0);
                EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, ev);
                int li = LicenseRules.IndexOf(s, lid);
                Assert.True(li >= 0);
                License lic = s.Licenses[li];
                lic.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(18), TargetCov = Fx.One, Met = false } };
                lic.SanctionStep = step; lic.CurrentSanctionStep = step;
                lic.SanctionEnteredTick = new TickIndex(18);
                lic.Violations = step; lic.ViolationsAtStep4Entry = step;
                s.Licenses[li] = lic;

                ReasonCode rc = Carrier.Core.Politics.AuctionBidding
                                  .CanSubmitBid(s, P, 0, in lot, lot.Reserve);
                bool canDeploy = Carrier.Core.TickPipeline.Licensing
                                   .CanDeployGeneration(s, holder, 0, 0);
                results.Add((step, rc, canDeploy));
                _o.WriteLine($"  段 {step}: 入札 = {rc}・是正展開(gen0,m0) = {canDeploy}");
            }

            // (a) 第 4 段では棄却される
            Assert.Equal(ReasonCode.BidDeploymentHalted, results[4].Rc);
            for (int i = 0; i < 4; i++)
                Assert.True(results[i].Rc != ReasonCode.BidDeploymentHalted,
                    $"段 {results[i].Step} で裁量凍結が誤発報した —— 正当なプレイを止めている");
            Assert.True(results[4].CanDeploy,
                "第 4 段で是正展開まで止まった —— D2-41 が D2-37 を壊している");

            _o.WriteLine("[D2-41] 第 4 段だけが入札を止められ、是正展開は全段で生きている");
        }

        [Fact]
        public void D2_41_TheFreezeIsOnBidAcceptance_NotOnSupplySizing_SoInvLotHolds()
        {
            var P = Carrier.Core.Politics.AuctionParams.Default;
            WorldState s = M3AuctionFixture.Create();
            var buf = new LedgerBuffer();
            var ev = new EventBuffer();
            s.Tick = new TickIndex(11);
            Carrier.Core.Politics.AuctionEngine.Step(s, P, buf, ev);
            Lot lot = s.ActiveLots[0];
            s.Tick = new TickIndex(18);
            for (int c = 0; c < Dim.Companies; c++) s.BidCap[c] = new Money(long.MaxValue / 4);

            int Eligible()
            {
                int n = 0;
                for (int c = 0; c < Dim.Companies; c++)
                    if (Carrier.Core.Politics.AuctionBidding.IsEligible(s, c, PoolKind.Normal)) n++;
                return n;
            }

            int before = Eligible();

            // 会社 1 を第 4 段に落とす（違反成立・敷設停止）
            EntityId victim = M3Fixture.Id(s, 1);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), victim, ev);   // ★TI-6: 空き帯域
            int li = LicenseRules.IndexOf(s, lid);
            Assert.True(li >= 0);
            License lic = s.Licenses[li];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(18), TargetCov = Fx.One, Met = false } };
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(18);
            lic.Violations = 4; lic.ViolationsAtStep4Entry = 4;
            s.Licenses[li] = lic;

            int after = Eligible();
            ReasonCode rc = Carrier.Core.Politics.AuctionBidding
                              .CanSubmitBid(s, P, 1, in lot, lot.Reserve);
            bool invLot = Carrier.Core.Politics.AuctionInvariants
                            .CheckInvLot(s, lot.Band, out string detail);

            _o.WriteLine($"[D2-41 測点] 供給サイズの適格者数 {before} → {after}（**動かない**）"
                       + $"・第 4 段の社の入札 = {rc}・INV-LOT = {invLot} {detail}");

            Assert.Equal(before, after);
            // ★入札受理の側だけが止まる
            Assert.Equal(ReasonCode.BidDeploymentHalted, rc);
            // ★**INV-LOT は破れない**（これが `IsEligible` に置かなかった理由そのもの）
            Assert.True(invLot, $"CHK-01 が破れた: {detail}");
        }

        [Fact]
        public void LR2_7_SanctionStrength_IsNotMonotoneInBreachSeverity_Sweep()
        {
            LawParams p = M3Fixture.P();
            const long TargetBp = 6_000;
            var rows = new List<string>();
            long prevFine = -1; int inversions = 0, cells = 0;

            // 不足が**大きい**ほうから小さいほうへ（＝ 違反が重い順）
            foreach (long covBp in new long[] { 0, 1_000, 2_000, 3_000, 4_000, 5_000, 5_900 })
            {
                WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                // 被覆率に比例して加入者が立つ世界（`33` の因果: 被覆 → 加入者 → 売上）
                for (int m = 0; m < Dim.Markets; m++)
                {
                    M3Fixture.SetCovBp(s, 0, m, covBp);
                    M3Fixture.SetSubs(s, 0, m, 1_000_000 * covBp / M3Fixture.Bp);
                    M3Fixture.SetPrice(s, 0, m, 3_000);
                }
                License lic = s.Licenses[0];
                long shortfall = TargetBp - covBp;
                long fine = SanctionLadder.FineAmount(s, in lic, p, 1).Raw;
                long rev4 = RevenueBase.Revenue4(s, 0).Raw;

                cells++;
                // 違反が重い（不足が大きい）ほど制裁が**強い**べき。前セルより弱ければ逆行。
                if (prevFine >= 0 && fine > prevFine) inversions++;
                prevFine = fine;
                rows.Add($"  不足 {shortfall,5} bp（cov {covBp,5}）| 売上4T {rev4,14} | **課徴金(×1) {fine,14}**");
            }

            foreach (string r in rows) _o.WriteLine(r);
            _o.WriteLine($"[`LR2-7` 掃引] {cells} セル —— **違反が重いほど制裁が弱くなる向きの逆行 = "
                       + $"{inversions} 箇所**（0 なら単調非減少）");

            Assert.True(inversions == 0,
                $"**制裁が違反の重さに対して逆行した（{inversions} 箇所）** —— "
                + "`SanctionLadder.FineAmount` の算定基礎が違反者の成績に依存する量に戻った疑い（D2-46）");
        }

        [Fact]
        public void REGSEVERITY_FiresOnTheCurrentBasis_AndIsSatisfiableOnACorrectedOne()
        {
            LawParams p = M3Fixture.P();

            // ── 陽性: 2 社を同じ段に置き、**被覆が低い会社ほど加入者（＝売上）が少ない** ──
            WorldState bad = Step4World(6_000, entered: 20, tick: 20);
            for (int c = 0; c < 2; c++)
            {
                if (c == 1) LicenseGrant.Grant(bad, 4, 0, 2, new Money(1_000_000), M3Fixture.Id(bad, 1), new EventBuffer());
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long covBp = c == 0 ? 500 : 5_500;                 // 会社 0 のほうが違反が重い
                    M3Fixture.SetCovBp(bad, c, m, covBp);
                    M3Fixture.SetSubs(bad, c, m, 1_000_000 * covBp / M3Fixture.Bp);
                    M3Fixture.SetPrice(bad, c, m, 3_000);
                }
            }
            for (int i = 0; i < bad.Licenses.Count; i++)
            {
                License l = bad.Licenses[i];
                l.CurrentSanctionStep = 2; l.SanctionStep = 2;
                l.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
                bad.Licenses[i] = l;
            }
            var rb = new Carrier.Verification.VerifyResult();
            Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(
                bad, p, rb, (ws, lic) => M3SanctionLadderFormulaTests.BaseZ_LegacyRevenue(ws, in lic));

            WorldState good = Step4World(6_000, entered: 20, tick: 20);
            LicenseGrant.Grant(good, 4, 0, 2, new Money(1_000_000), M3Fixture.Id(good, 1), new EventBuffer());
            for (int c = 0; c < 2; c++)
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long covBp = c == 0 ? 500 : 5_500;
                    M3Fixture.SetCovBp(good, c, m, covBp);
                    M3Fixture.SetSubs(good, c, m, 1_000_000 * (M3Fixture.Bp - covBp) / M3Fixture.Bp);
                    M3Fixture.SetPrice(good, c, m, 3_000);
                }
            for (int i = 0; i < good.Licenses.Count; i++)
            {
                License l = good.Licenses[i];
                l.CurrentSanctionStep = 2; l.SanctionStep = 2;
                l.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
                good.Licenses[i] = l;
            }
            var rg = new Carrier.Verification.VerifyResult();
            Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(good, p, rg);

            var rs = new Carrier.Verification.VerifyResult();
            Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(bad, p, rs);

            _o.WriteLine($"[REG-SEVERITY 発報実証] 旧基礎（売上比例）→ 発報 {rb.Violations.Count} 件"
                       + $"／売上を揃えた世界 → 発報 {rg.Violations.Count} 件"
                       + $"／**同じ世界に出荷中の基礎（案 A）→ 発報 {rs.Violations.Count} 件**");
            foreach (var v in rb.Violations) _o.WriteLine("  " + v.Detail);

            Assert.True(rb.Violations.Count > 0, "**旧式で発報しない** —— 規則が空振りしている（検出力の対照）");
            Assert.Empty(rg.Violations);            // ★充足可能（＝「常に発報する検査」ではない）
            Assert.Empty(rs.Violations);
        }

        [Fact]
        public void D2_35_Ruling3_Sweep_SittingVersusCuring_NetOnTheMeasurableBalanceSheet()
        {
            const long TargetBp = 6_000;
            var rows = new List<string>();
            int cells = 0, sittingWins = 0;

            foreach (long cash in new long[] { 200_000_000_000_000_000L, 20_000_000_000_000_000L,
                                               2_000_000_000_000_000L })
            foreach (int horizon in new[] { LawParams.DeploymentHaltCureTicks, 20, LawParams.TLic + 2 })
            {
                var got = new Dictionary<string, (long Cash, long Book, long Net, string St, int Step)>();

                foreach (string arm in new[] { "居座り", "是正" })
                {
                    WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                    for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(cash);
                    for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetPrice(s, 0, m, 3_000);
                    EntityId holder = M3Fixture.Id(s, 0);

                    for (int t = 0; t < horizon; t++)
                    {
                        for (int k = 0; k < s.UsoBreachSince.Length; k++)
                            s.UsoBreachSince[k] = new TickIndex(0);

                        var cmds = new List<ICommand>();
                        if (arm == "是正")
                            for (int m = 0; m < Dim.Markets; m++)
                                cmds.Add(new PlaceCapex(holder, m, 0, new Money(cash / 32)));
                        s = Carrier.Core.TickPipeline.Tick.Run(s, cmds).Next;
                    }

                    long book = 0;
                    for (int m = 0; m < Dim.Markets; m++)
                        for (int g = 0; g < Dim.Gens; g++) book += s.Equip[WorldState.IdxCMG(0, m, g)].Raw;
                    long cashEnd = s.Cash[0].Raw;
                    got[arm] = (cashEnd, book, cashEnd + book, s.Licenses[0].Status.ToString(),
                                s.Licenses[0].SanctionStep);
                }

                var sit = got["居座り"]; var cure = got["是正"];
                cells++;
                long net = sit.Net - cure.Net;                 // **居座りの正味（正なら居座りが得）**
                if (net > 0) sittingWins++;

                rows.Add($"  cash={cash,19} H={horizon,3}"
                       + $" | 居座り 現金+簿価={sit.Net,20} {sit.St,8} 段{sit.Step}"
                       + $" | 是正 現金+簿価={cure.Net,20} {cure.St,8} 段{cure.Step}"
                       + $" | **居座りの正味 = {net,20}**");
            }

            foreach (string row in rows) _o.WriteLine(row);
            _o.WriteLine($"[D2-35 裁定 3] {cells} セル —— **居座りの正味が正だったセル = {sittingWins}**"
                       + "（測ったのは 現金＋設備簿価 のみ。**免許の価値は入っていない** —— 較正値が無い）");
            Assert.True(cells > 0);
        }

        [Fact]
        public void D2_40_Rebase_BothDirections_NoInstantDeath_AndNoImmunity()
        {
            {
                WorldState s = M3Fixture.New();
                M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
                License lic = s.Licenses[0];
                lic.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(4), TargetCov = Fx.One, Met = false } };
                lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
                lic.SanctionEnteredTick = new TickIndex(4);
                lic.Violations = 5;                       // 前期に再違反を 1 件計上済み
                lic.ViolationsAtStep4Entry = 4;           // ★これが残ると即時剥奪になる
                s.Licenses[0] = lic;
                var (buf, ev) = M3Fixture.Buffers();

                // AT-15 の返上 → 再オークションで再取得（`SL-3` を経由しない<u>独立の</u>経路）
                s.Tick = new TickIndex(60);
                RemedyPlanner.SurrenderLicense(s, lic.Id, buf, ev);
                Assert.Equal(LicenseStatus.Returned, s.Licenses[0].Status);
                LicenseGrant.Grant(s, 0, 0, 2, new Money(1_000_000), M3Fixture.Id(s, 1), ev);

                License re = s.Licenses[0];
                Assert.Equal(4, re.SanctionStep);                      // 段位は生涯値として残る（LIC-13c）
                Assert.Equal(60, re.SanctionEnteredTick.Value);        // ★時計が当期へ再基準化された
                Assert.Equal(re.Violations, re.ViolationsAtStep4Entry); // ★基準値も

                License brk = s.Licenses[0];
                brk.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(60), TargetCov = Fx.One, Met = false } };
                s.Licenses[0] = brk;
                LawParams p = M3Fixture.P();
                int revokedAt = -1;
                for (int t = 60; t < 100; t++)
                {
                    s.Tick = new TickIndex(t);
                    SanctionLadder.Step(s, 0, p, buf, ev);
                    if (!LicenseRules.IsActive(s.Licenses[0].Status)) { revokedAt = t; break; }
                }
                _o.WriteLine($"[D2-40 向き①・`LR2-1`] 再取得 t=60・以後連続違反 ⇒ 剥奪 t = {revokedAt}"
                           + $"（是正期間 {LawParams.DeploymentHaltCureTicks} ティック）");
                Assert.True(revokedAt < 0 || revokedAt - 60 >= LawParams.DeploymentHaltCureTicks,
                    $"再取得直後に是正期間を与えずに剥奪された（t={revokedAt}）—— N-4 違反");
            }

            {
                WorldState s = M3Fixture.New();
                M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
                License lic = s.Licenses[0];
                lic.SanctionStep = LawParams.SanctionStepMax; lic.CurrentSanctionStep = LawParams.SanctionStepMax;      // 剥奪済みの記録
                lic.Violations = 6; lic.ViolationsAtStep4Entry = 4;
                lic.Status = LicenseStatus.Revoked; lic.Holder = EntityId.None;
                s.Licenses[0] = lic;
                var (buf, ev) = M3Fixture.Buffers();

                s.Tick = new TickIndex(30);
                LicenseGrant.Grant(s, 0, 0, 2, new Money(1_000_000), M3Fixture.Id(s, 1), ev);
                License re = s.Licenses[0];
                brkMilestones(s, 30);
                Assert.Equal(LawParams.SanctionStepMax, re.SanctionStep);        // 記録は残る（LIC-13c）
                Assert.Equal(LawParams.RecidivistEntryStep, re.CurrentSanctionStep);  // ★当期段位は再基準化

                LawParams p = M3Fixture.P();
                var (buf2, ev2) = M3Fixture.Buffers();
                int violBefore = s.Licenses[0].Violations;
                for (int t = 31; t < 431; t++)          // 400 ティック違反し続ける
                { s.Tick = new TickIndex(t); SanctionLadder.Step(s, 0, p, buf2, ev2); }

                License f = s.Licenses[0];
                int orders = M3Fixture.CountEvents<LawEvent.CorrectionOrder>(ev2);
                _o.WriteLine($"[D2-40 向き②・`SL-3`【閉じた】] 再取得後 400 ティック違反継続 ⇒ "
                           + $"記録段 = {f.SanctionStep}・当期段 = {f.CurrentSanctionStep}"
                           + $"・violations = {violBefore} → {f.Violations}"
                           + $"・是正命令 {orders} 件・status = {f.Status}");

                Assert.True(f.Violations > violBefore, "ラダーがまだ死んでいる");
                Assert.True(orders > 0, "是正命令が 1 件も出ない");
                // **剥奪までは行かない。それが正しい**（LIC-10 の連言。同一違反の継続は再違反ではない）。
                // 本検査が主張するのは「**免責されない**」であって「必ず剥奪される」ではない。
                Assert.Equal(4, f.CurrentSanctionStep);
            }
        }

        [Fact]
        public void SF1_CoverageDecaysWithoutReinvestment_AndThePhysicalStockTracksTheLedger()
        {
            const long TargetBp = 6_000;
            // ★**制裁とは無関係の、健全に付与された世界で測る**〔測点の規律〕——
            //   本件の主張は「減価が被覆の経路に効くか」だけであり、ラダーの状態は無関係である。
            //   （第 4 段の fixture を流用したら `REG-LADDER` を踏んだ。**それは別件**。→ `SF-5`）
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            {
                for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 16);
                EntityId h = M3Fixture.Id(s, 0);
                var place = new List<ICommand>();
                for (int m = 0; m < Dim.Markets; m++)
                    place.Add(new PlaceCapex(h, m, 0,
                        new Money(DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(TargetBp).Raw, m))));
                s = Carrier.Core.TickPipeline.Tick.Run(s, place).Next;
                // 分割 50/30/20 が着地しきるまで回す
                for (int t = 0; t < DeploymentHalt.CapexLagTicks; t++)
                    s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
            }

            var rows = new List<string>();
            long first = -1, last = -1, firstBook = -1, lastBook = -1;
            long accumDep = 0;
            for (int t = 0; t < 8; t++)
            {
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                long nat = LicenseRules.NationalCoverageBp(s, 0);
                long book = 0, cost = 0;
                for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Gens; g++)
                    {
                        int k = WorldState.IdxCMG(0, m, g);
                        book += s.Equip[k].Raw; cost += s.EquipCost[k].Raw;
                    }
                // ★★**④ 勘定側と物量側が同じ 1 つの量であること**★★（最も強い主張・総和保存）
                long a03 = s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A03_EquipmentCost))].Raw;
                accumDep = -s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A04_EquipmentAccumDep))].Raw;
                Assert.True(book == a03 - accumDep,
                    $"+{t}t で `Σ #17 equip`({book}) ≠ `A-03 − A-04`({a03 - accumDep})"
                    + " —— **1 つの名前に 2 つの量**ができた（`ApplyPhysicalDepreciation` の配分が総和保存を破った）");

                if (first < 0) { first = nat; firstBook = book; }
                else
                {
                    // ★★**① 物量が狭義に減る**★★（新規 capex 0）
                    Assert.True(book < lastBook,
                        $"+{t}t で `#17 equip` が減っていない: {lastBook} → {book}"
                        + " —— **減価が物量側に届いていない**（`SF-1` の再発）");
                    // ★★**② 被覆が狭義に減る**★★（① が `T5` を通って被覆に届いている）
                    Assert.True(nat < last,
                        $"+{t}t で全国被覆が減っていない: {last} → {nat} bp"
                        + " —— 物量は減ったのに `T5` の被覆に届いていない");
                }
                // ★**③ `#17` と `#18` が分離した**（物量側に償却累計が生まれた ＝ `41` L577 の定義どおり）
                if (t > 0)
                    Assert.True(book < cost,
                        $"+{t}t で `#17 equip`({book}) が `#18 equip_cost`({cost}) と恒等のまま"
                        + " —— 物量側に償却累計が存在しない（`SF-1` そのもの）");

                last = nat; lastBook = book;
                rows.Add($"  +{t}t: 全国被覆 {nat,7} bp・**#17 equip {book,22}**"
                       + $"・#18 equip_cost {cost,22}・A-04 償却累計 {accumDep,20}");
            }
            foreach (string r in rows) _o.WriteLine(r);
            _o.WriteLine($"[`SF-1`] 8 ティック無操作 —— **被覆 {first} → {last} bp**"
                       + $"・物量 {firstBook} → {lastBook}・勘定側の償却累計 {accumDep}"
                       + "（**減価が物量に届き、被覆が単調に減衰する**）");

            // ★**勘定側でも減価が走っている**（「そもそも減価が無い」ではないことの対照）
            Assert.True(accumDep > 0,
                "勘定側でも償却が走っていない —— 対照が空虚（`T9` が動いていない世界を測っている）");
            // ★**8 ティックで実際に目に見える幅の減衰であること**（1 bp の揺れを「減衰」と呼ばない）
            Assert.True(first - last >= 100,
                $"8 ティックで被覆が {first - last} bp しか落ちていない —— `L_dep = 40` なら約 20% 落ちるはず");
        }

        [Fact]
        public void SF2_Instrumented_ExactRemainderOrdering_ReachesTheRequirement()
        {
            const long TargetBp = 6_000;
            WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 16);
            EntityId holder = M3Fixture.Id(s, 0);

            long peak = 0;
            var rows = new List<string>();
            for (int t = 0; t < 24; t++)
            {
                License l0 = s.Licenses.ToArray()[0];
                var cmds = new List<ICommand>();
                long remainSum = 0, haveSum = 0, inflSum = 0, needSum = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long remain = DeploymentHalt.RemainingCureCapacity(s, in l0, m);
                    long have = 0;
                    for (int g = 0; g < Dim.Gens; g++) have += s.Equip[WorldState.IdxCMG(0, m, g)].Raw;
                    long infl = DeploymentHalt.InFlightEquipRaw(s, in l0, m);
                    haveSum += have; inflSum += infl; remainSum += remain;
                    needSum += remain + have + infl;
                    if (remain > 0) cmds.Add(new PlaceCapex(holder, m, 0, new Money(remain)));
                }
                int ordersBefore = s.CapexOrders.Count;
                var res = Carrier.Core.TickPipeline.Tick.Run(s, cmds);
                s = res.Next;
                long now = LicenseRules.NationalCoverageBp(s, 0);
                if (now > peak) peak = now;
                rows.Add($"  t{t,2}: 発注 {cmds.Count} 件（棄却 {res.Rejected.Count}）"
                       + $"・列 {ordersBefore}→{s.CapexOrders.Count}"
                       + $" | need Σ {needSum,20} have Σ {haveSum,20} InFlight Σ {inflSum,20}"
                       + $" remain Σ {remainSum,20} | **全国被覆 {now,7} bp**");
                // ★**打ち切らない** —— `remain == 0` は「もう発注が要らない」であって
                //   「もう届いた」ではない。**発注済みの分割払いが着地するまで回す。**
                //   （前任の witness はここで `break` しており、**着地前の値を到達点として記録していた。**）
            }

            foreach (string r in rows) _o.WriteLine(r);
            long terminal = LicenseRules.NationalCoverageBp(s, 0);
            _o.WriteLine($"[`LR2-11` 計器] 残量ちょうどで発注 → **到達点 {peak} bp・終端 {terminal} bp**"
                       + $"（要求 {TargetBp} bp）");

            Assert.True(peak >= TargetBp,
                $"是正が要求水準に届かない: 到達点 {peak} bp / 要求 {TargetBp} bp");
            Assert.True(terminal < TargetBp,
                $"終端で要求水準を維持している: {terminal} bp —— 発注を止めたのに減衰していない（`SF-1` の再発）");
        }

        [Fact]
        public void D2_51_InFlightPlusCapitalisedIsConserved_AgainstTheShippedPipeline()
        {
            const long TargetBp = 9_000;                 // 1 本では届かない水準（門に弾かれないため）
            long large = NetworkPhysics.CoverageDenominatorRaw(0) / 2;
            foreach (long amount in new long[] { 1_000_000, 123_456_789, large })
            {
                WorldState s = Step4World(TargetBp, entered: 20, tick: 20);
                for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 16);
                EntityId holder = M3Fixture.Id(s, 0);

                // 1 本だけ発注し、以後は無操作で分割の着地を追う
                int orderTick = s.Tick.Value;
                s = Carrier.Core.TickPipeline.Tick.Run(s, new ICommand[]
                    { new PlaceCapex(holder, 0, 0, new Money(amount)) }).Next;

                for (int j = 1; j <= DeploymentHalt.CapexLagTicks + 1; j++)
                {
                    // ★**「まだ払っていない分割」を出荷物の分割表から直接作る**〔`SF-1` 後の再導出〕
                    //   `k ≥ t − orderTick` の分割の総和 —— これが `InFlightEquipRaw` の主張そのものである。
                    var probe = new CapexOrder { Amount = new Money(amount), OrderTick = new TickIndex(orderTick) };
                    long unpaid = 0;
                    for (int k = s.Tick.Value - orderTick; k <= DeploymentHalt.CapexLagTicks; k++)
                        if (k >= 0)
                            unpaid += Carrier.Core.TickPipeline.Tick.Installment(in probe, new TickIndex(orderTick + k)).Raw;

                    long infl = DeploymentHalt.InFlightEquipRaw(s, in s.Licenses.ToArray()[0], 0);

                    _o.WriteLine($"  発注 {amount,20} / +{j}t: 未払分割 {unpaid,20} = InFlight {infl,20}");
                    // ★★**総和保存**（§0.5 X-5）★★ —— 添字が 1 ずれると必ずここで破れる
                    Assert.True(unpaid == infl,
                        $"発注 {amount} の +{j}t で InFlight が分割表と食い違う: 未払 {unpaid} ≠ InFlight {infl}"
                        + " —— `InFlightEquipRaw` の下限添字か `Tick.cs` の分割表が変わった");

                    s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                }
            }
            _o.WriteLine("[D2-51] `InFlight` は出荷物の分割表（`Tick.Installment`）と厳密に一致する（自由度 0 の導出）");
        }

        [Fact]
        public void SF5_RecidivistRegrant_DoesNotFalselyTripRegLadder_ButRealDoubleCountingStillDoes()
        {
            // ── 陰性: `Grant` の再基準化が作る状態から 12 ティック回す ──
            {
                WorldState s = Step4World(6_000, entered: 20, tick: 20);
                License l = s.Licenses[0];
                l.CurrentSanctionStep = LawParams.RecidivistEntryStep;   // = 0
                l.ViolationsAtStep4Entry = l.Violations;                 // = 4
                l.SanctionEnteredTick = s.Tick;
                s.Licenses[0] = l;                                       // `SanctionStep`(生涯) は 4 のまま
                Assert.Equal(4, s.Licenses[0].SanctionStep);             // 対照が空虚でないこと

                var res = new Carrier.Verification.VerifyResult();
                for (int t = 0; t < 12; t++)
                {
                    // ★出荷パイプラインで回す（`T18` が `VerifyRegulation.Run` を叩く）
                    s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                }
                Carrier.Verification.VerifyRegulation.CheckSanctionLadder(s, res);
                License f = s.Licenses[0];
                _o.WriteLine($"[`SF-5` 陰性] 12 ティック後 —— 生涯段 {f.SanctionStep}・当期段 {f.CurrentSanctionStep}"
                           + $"・violations {f.Violations}・entry {f.ViolationsAtStep4Entry}"
                           + $" → **REG-LADDER 発報 {res.Violations.Count} 件**");
                foreach (var v in res.Violations) _o.WriteLine("  " + v.Detail);
                Assert.Empty(res.Violations);
            }

            // ── 陽性: **本当に第 4 段で二重計上**したら発報する（規則を殺していない）──
            {
                WorldState s = Step4World(6_000, entered: 20, tick: 20);
                License l = s.Licenses[0];
                l.CurrentSanctionStep = 4;                 // ★**当期段位が 4**
                l.ViolationsAtStep4Entry = 4;
                l.Violations = 6;                          // ★差 2 > 許容 1 ＝ 毎ティック計上の症状
                s.Licenses[0] = l;

                var res = new Carrier.Verification.VerifyResult();
                Carrier.Verification.VerifyRegulation.CheckSanctionLadder(s, res);
                _o.WriteLine($"[`SF-5` 陽性] 当期段 4・violations−entry = 2 → 発報 {res.Violations.Count} 件");
                foreach (var v in res.Violations) _o.WriteLine("  " + v.Detail);
                Assert.True(res.Violations.Count > 0,
                    "**第 4 段の二重計上を検出できない** —— `S5` を無効化してしまっている");
            }
        }

        [Fact]
        public void D2_56_WiredSeverityRuleStaysSilentAcrossALongRun()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000_000_000L);
            M3Fixture.Grant(s, 1, 1, 0, 2, 1_000_000_000_000L);
            s.Tick = new TickIndex(20);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                l.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
                s.Licenses[i] = l;
            }
            // **違反の重さが違う 2 社**（会社 0 が重い）。売上は被覆に比例 ＝ 旧基礎なら逆行する世界。
            for (int m = 0; m < Dim.Markets; m++)
            {
                foreach (int c in new[] { 0, 1 })
                {
                    long cov = c == 0 ? 500 : 5_500;
                    M3Fixture.SetCovBp(s, c, m, cov);
                    s.Equip[WorldState.IdxCMG(c, m, 0)] =
                        new Money(DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(cov).Raw, m));
                    M3Fixture.SetSubs(s, c, m, 1_000_000 * cov / M3Fixture.Bp);
                    M3Fixture.SetPrice(s, c, m, 3_000);
                }
            }
            for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(long.MaxValue / 64);

            int ticks = 0;
            for (; ticks < 60; ticks++)
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

            _o.WriteLine($"[D2-56 ①] **{ticks} ティック完走**（`T18` が毎ティック `REG-SEVERITY` を叩いている）"
                       + $" —— 生涯段 {s.Licenses[0].SanctionStep}/{s.Licenses[1].SanctionStep}"
                       + $"・当期段 {s.Licenses[0].CurrentSanctionStep}/{s.Licenses[1].CurrentSanctionStep}");
            Assert.Equal(60, ticks);
            // ★対照が空虚でないこと: ラダーが実際に動いた（＝ 違反が実在する世界を回した）
            Assert.True(s.Licenses[0].SanctionStep >= 1,
                "ラダーが 1 段も上がっていない —— 違反の無い世界で沈黙を測っている");
        }

        private static void brkMilestones(WorldState s, int deadline)
        {
            License l = s.Licenses[0];
            l.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(deadline), TargetCov = Fx.One, Met = false } };
            s.Licenses[0] = l;
        }
    }
}

using System;
using System.Collections.Generic;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M3SanctionLadderFormulaTests
    {
        private readonly ITestOutputHelper _o;
        public M3SanctionLadderFormulaTests(ITestOutputHelper o) => _o = o;

        private const long TargetBp = 6_000;

        // ══════════════════════════════════════════════════════════════════════
        //  候補の算定基礎（**3 案**）——**いずれも既存量だけで書く**
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **案 A: 回避された遵法費用**（＝ 要求水準に届かせるために<u>払わなかった</u>設備投資）。
        ///
        /// `Base_A = Σ_m max(0, RequiredEquipRawFor(target) − Σ_g Equip[c,m,g])`
        ///
        /// **既存量のみ**: `DeploymentHalt.RequiredEquipRawFor`（`T5` 順写像の逆。既存検査が固定）と
        /// `#17 equip`。**新しい較正定数は 0。**率は既存の `FineBaseBp`(8%)・`ψ_fine` を流用する。
        /// </summary>
        private static long BaseA_AvoidedComplianceCost(WorldState s, in License lic)
        {
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return 0;
            long target = WorstBreachedTargetRaw(s, in lic);
            if (target <= 0) return 0;
            long total = 0;
            for (int m = 0; m < Dim.Markets; m++)
            {
                long need = DeploymentHalt.RequiredEquipRawFor(target, m);
                long popM = 0;
                for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(m, g)];
                if (popM <= 0) continue;                       // 人口 0 のマーケットに義務は無い
                long have = 0;
                for (int g = 0; g < Dim.Gens; g++) have += s.Equip[WorldState.IdxCMG(slot, m, g)].Raw;
                long gap = need - have;
                if (gap > 0) total += gap;
            }
            return total;
        }

        /// <summary>
        /// **案 B: 免許の帯域価値 × 不足率。**
        ///
        /// `Base_B = VPubFrozen × (不足 bp / 要求 bp)`
        ///
        /// **既存量のみ**: `#12 v_pub_frozen`（**AUC-19b により凍結値。再計算しない**）と
        /// マイルストーンの `target_cov`。**新しい較正定数は 0。**
        /// **`VPubFrozen` は既に年次免許料(2%)・更新料(15%)の基数**であり、料率の器も既にある。
        /// </summary>
        private static long BaseB_BandValueTimesShortfallRatio(WorldState s, in License lic)
        {
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return 0;
            long targetBp = WorstBreachedTargetBp(s, in lic);
            if (targetBp <= 0) return 0;
            long cov = LicenseRules.NationalCoverageBp(s, slot);
            long gap = targetBp - cov;
            if (gap <= 0) return 0;
            if (gap > targetBp) gap = targetBp;
            return Round.Floor(lic.VPubFrozen, gap, targetBp).Raw;
        }

        private const long KappaPerBp = 1_000_000_000L;        // ★仮値。**値の提案ではない**
        private static long BaseC_ShortfallTimesUnitPrice(WorldState s, in License lic)
        {
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0) return 0;
            long targetBp = WorstBreachedTargetBp(s, in lic);
            if (targetBp <= 0) return 0;
            long gap = targetBp - LicenseRules.NationalCoverageBp(s, slot);
            return gap <= 0 ? 0 : gap * KappaPerBp;
        }

        internal static long BaseZ_LegacyRevenue(WorldState s, in License lic)
        {
            int c = Concentration.SlotOf(s, lic.Holder);
            if (c < 0) return 0;
            LawParams p = M3Fixture.P();
            return Round.Ceil(RevenueBase.Revenue4(s, c),
                              LawParams.FineBaseBp * p.PsiFine(s.Regime),
                              Scale.Bp * Scale.Bp).Raw;
        }

        // ── 共通部品（**既存の述語と同じ読み口**）────────────────────────────

        /// <summary>**いま破っている**マイルストーンのうち最も重い要求水準（bp）。REG-SEVERITY と同じ軸。</summary>
        private static long WorstBreachedTargetBp(WorldState s, in License lic)
        {
            int slot = Concentration.SlotOf(s, lic.Holder);
            if (slot < 0 || lic.Milestones is null) return 0;
            long cov = LicenseRules.NationalCoverageBp(s, slot);
            long worstTarget = 0, worstGap = 0;
            for (int i = 0; i < lic.Milestones.Length; i++)
            {
                Milestone ms = lic.Milestones[i];
                if (ms.Met || ms.Deadline.Value > s.Tick.Value) continue;
                long t = LicenseRules.MilestoneTargetBp(in ms);
                long gap = t - cov;
                if (gap > worstGap) { worstGap = gap; worstTarget = t; }
            }
            return worstTarget;
        }

        private static long WorstBreachedTargetRaw(WorldState s, in License lic)
        {
            long bp = WorstBreachedTargetBp(s, in lic);
            return bp <= 0 ? 0 : LicenseRules.BpToFx(bp).Raw;
        }

        /// <summary>**料率の適用は 3 案で共通**（既存の `FineBaseBp` × `ψ_fine` × 倍率・切り上げ 1 回）。</summary>
        private static long Levy(WorldState s, long baseRaw, long multiple)
        {
            if (baseRaw <= 0) return 0;
            LawParams p = M3Fixture.P();
            return Round.Ceil(new Money(baseRaw),
                              LawParams.FineBaseBp * p.PsiFine(s.Regime) * multiple,
                              Scale.Bp * Scale.Bp).Raw;
        }

        private delegate long Basis(WorldState s, in License lic);

        private static readonly (string Name, string Note)[] Cands =
        {
            ("Z 旧式（売上比例）", "**壊れていた式の標本**"),
            ("A 回避遵法費用", "**D2-56 で採用・出荷中**"),
            ("B 帯域価値×不足率", "会社間で逆行（§2.5.1）"),
            ("C 不足量×単価",     "A と同一（κ は導出可能）"),
        };

        private static long Eval(int k, WorldState s, in License lic) => k switch
        {
            0 => BaseZ_LegacyRevenue(s, in lic),
            1 => SanctionLadder.FineAmount(s, in lic, M3Fixture.P(), 1).Raw,
            2 => Levy(s, BaseB_BandValueTimesShortfallRatio(s, in lic), 1),
            _ => Levy(s, BaseC_ShortfallTimesUnitPrice(s, in lic), 1),
        };

        // ── 掃引用の世界（**被覆と設備を整合させる**）────────────────────────

        private static WorldState SweepWorld(long covBp, long vPub = 1_000_000_000_000L, int slot = 0)
        {
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, slot, slot, 0, 2, vPub);
            int li = s.Licenses.Count - 1;
            License lic = s.Licenses[li];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(TargetBp), Met = false } };
            lic.SanctionStep = 2; lic.CurrentSanctionStep = 2;
            lic.SanctionEnteredTick = new TickIndex(20);
            s.Licenses[li] = lic;
            s.Tick = new TickIndex(20);
            SetCell(s, slot, covBp);
            return s;
        }

        private static void SetCell(WorldState s, int slot, long covBp)
        {
            for (int m = 0; m < Dim.Markets; m++)
            {
                long equipRaw = DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(covBp).Raw, m);
                M3Fixture.SetCovBp(s, slot, m, covBp);
                s.Equip[WorldState.IdxCMG(slot, m, 0)] = new Money(equipRaw);
                s.Stations[WorldState.IdxCMG(slot, m, 0)] = new Money(equipRaw);   // 局の物量（r6）
                M3Fixture.SetSubs(s, slot, m, 1_000_000 * covBp / M3Fixture.Bp);
                M3Fixture.SetPrice(s, slot, m, 3_000);
            }
        }

        /// <summary>
        /// **`LR2-7` の掃引を 3 案 ＋ 現行式で同時に走らせる。**
        ///
        /// **軸は `LR2_7_..._Sweep` と同一**（要求 6000 bp・被覆に比例して加入者が立つ世界）。
        /// **主張**: **現行式（Z）は逆行し、案 A・B・C は逆行 0。**
        /// </summary>
        [Fact]
        public void LR2_7_CandidateBases_AreMonotoneInBreachSeverity_Sweep()
        {
            long[] covLevels = { 0, 1_000, 2_000, 3_000, 4_000, 5_000, 5_900 };
            var inversions = new int[Cands.Length];

            for (int k = 0; k < Cands.Length; k++)
            {
                long prev = -1;
                var rows = new List<string>();
                foreach (long covBp in covLevels)      // 重い違反 → 軽い違反
                {
                    WorldState s = SweepWorld(covBp);
                    long fine = Eval(k, s, in s.Licenses.ToArray()[0]);
                    // 違反が重い（不足が大きい）ほど強いべき。**前セルより強くなったら逆行。**
                    if (prev >= 0 && fine > prev) inversions[k]++;
                    prev = fine;
                    rows.Add($"    不足 {TargetBp - covBp,5} bp（cov {covBp,5}）→ **課徴金 {fine,22}**");
                }
                _o.WriteLine($"  【{Cands[k].Name}】{Cands[k].Note} —— **逆行 {inversions[k]}/{covLevels.Length - 1}**");
                foreach (string r in rows) _o.WriteLine(r);
            }

            // ★**現行式は逆行する**（対照が空虚でないこと）
            Assert.True(inversions[0] > 0, "現行式が逆行しない —— 対照が成立していない（D2-46 の前提）");
            // ★★**3 案とも単調非減少**★★
            for (int k = 1; k < Cands.Length; k++)
                Assert.True(inversions[k] == 0,
                    $"案『{Cands[k].Name}』が逆行した（{inversions[k]} 箇所）—— D2-46 を満たさない");
        }

        // ══════════════════════════════════════════════════════════════════════
        //  ⑤ **`REG-SEVERITY` が沈黙するか**〔報告要件 5〕
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void REGSEVERITY_IsSilentOnEveryCandidateBasis_ButFiresOnTheCurrent()
        {
            LawParams p = M3Fixture.P();
            // 2 社: 会社 0 のほうが違反が重い（被覆 500 bp）・会社 1 は軽い（5500 bp）
            WorldState World()
            {
                WorldState s = SweepWorld(500, slot: 0);
                M3Fixture.Grant(s, 1, 1, 0, 2, 1_000_000_000_000L);
                License l1 = s.Licenses[1];
                l1.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(TargetBp), Met = false } };
                l1.SanctionStep = 2; l1.CurrentSanctionStep = 2;
                s.Licenses[1] = l1;
                SetCell(s, 1, 5_500);
                return s;
            }

            var counts = new int[Cands.Length];
            for (int k = 0; k < Cands.Length; k++)
            {
                WorldState s = World();
                var r = new Carrier.Verification.VerifyResult();
                int kk = k;
                Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(
                    s, p, r, (ws, lic) => Eval(kk, ws, in lic));
                counts[k] = r.Violations.Count;
                _o.WriteLine($"  【{Cands[k].Name}】REG-SEVERITY 発報 = {counts[k]} 件");
                foreach (var v in r.Violations) _o.WriteLine("      " + v.Detail);
            }

            // ★**現行式では発報する**（規則の検出力。空振りではない）
            Assert.True(counts[0] > 0, "現行式で発報しない —— 規則が空振りしている");
            // ★★**候補 3 案では沈黙する**★★
            for (int k = 1; k < Cands.Length; k++)
                Assert.Equal(0, counts[k]);
        }

        [Fact]
        public void REGSEVERITY_WithUnequalBandValues_SeparatesTheCandidates()
        {
            LawParams p = M3Fixture.P();
            WorldState World()
            {
                WorldState s = M3Fixture.New();
                // 会社 0: 重い違反・**安い**免許 ／ 会社 1: 軽い違反・**高い**免許
                M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000_000L);
                M3Fixture.Grant(s, 1, 1, 0, 2, 10_000_000_000_000L);
                s.Tick = new TickIndex(20);
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    l.Milestones = new[]
                    { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(TargetBp), Met = false } };
                    l.SanctionStep = 2; l.CurrentSanctionStep = 2;
                    l.SanctionEnteredTick = new TickIndex(20);
                    s.Licenses[i] = l;
                }
                SetCell(s, 0, 500);        // 不足 5500 bp（重い）
                SetCell(s, 1, 5_500);      // 不足  500 bp（軽い）
                return s;
            }

            var counts = new int[Cands.Length];
            for (int k = 0; k < Cands.Length; k++)
            {
                WorldState s = World();
                var r = new Carrier.Verification.VerifyResult();
                int kk = k;
                Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(
                    s, p, r, (ws, lic) => Eval(kk, ws, in lic));
                counts[k] = r.Violations.Count;
                long f0 = Eval(k, s, in s.Licenses.ToArray()[0]);
                long f1 = Eval(k, s, in s.Licenses.ToArray()[1]);
                _o.WriteLine($"  【{Cands[k].Name,-18}】重い違反×安い免許 {f0,22}"
                           + $" / 軽い違反×高い免許 {f1,22} → **発報 {counts[k]} 件**");
            }

            _o.WriteLine("  ※ 帯域価値をそろえた掃引では 3 案とも沈黙した。**そろえないと分かれる。**");
            Assert.True(counts[0] > 0, "現行式で発報しない —— 対照が空虚");
            // ★**A と C は帯域価値に依存しないので沈黙し続ける**
            Assert.Equal(0, counts[1]);
            Assert.Equal(0, counts[3]);
            // ★★**案 B はここで発報する** —— 沈黙は帯域価値を等しく置いた fixture の産物だった ★★
            Assert.True(counts[2] > 0,
                "**案 B が発報しなかった** —— 帯域価値の非対称が効いていない疑い。掃引を疑うこと");
        }

        [Fact]
        public void LR2_7_CandidateA_IsCandidateC_WithADerivedUnitPrice()
        {
            foreach (long covBp in new long[] { 0, 1_000, 3_000, 5_000, 5_900 })
            {
                WorldState s = SweepWorld(covBp);
                License lic = s.Licenses.ToArray()[0];
                long baseA = BaseA_AvoidedComplianceCost(s, in lic);

                // κ_m ＝ 当該マーケットで被覆 1 bp を買う設備簿価（**`T5` 逆写像から導出。発明していない**）
                long kappaSum = 0;
                for (int m = 0; m < Dim.Markets; m++)
                {
                    long popM = 0;
                    for (int g = 0; g < Dim.Segments; g++) popM += s.N[WorldState.IdxMS(m, g)];
                    if (popM <= 0) continue;
                    kappaSum += DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(M3Fixture.Bp).Raw, m)
                              / M3Fixture.Bp;
                }
                long derived = (TargetBp - covBp) * kappaSum;

                // 丸め（`BpToFx` は最近接・`<<23` は厳密）で 1 bp 分ずれうる。**相対 0.1% 以内**で突き合わせる。
                long diff = baseA > derived ? baseA - derived : derived - baseA;
                _o.WriteLine($"  不足 {TargetBp - covBp,5} bp | 案A {baseA,22}"
                           + $" | 導出 κ から {derived,22} | 差 {diff,14}");
                Assert.True(diff * 1000 <= (baseA > 0 ? baseA : 1),
                    $"案 A と『不足 × 導出 κ』が一致しない: {baseA} vs {derived}"
                    + " —— `T5` の順写像が変わったか、案 A の集約次元がずれた");
            }
            for (int m = 0; m < Dim.Markets; m++)
                _o.WriteLine($"[恒等式] m={m} **κ_m ＝ "
                           + $"{DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(M3Fixture.Bp).Raw, m) / M3Fixture.Bp}"
                           + " CU/bp**（`T5` 逆写像から導出。**較正値ではない**）");
        }

        /// <summary>
        /// ### **被覆が<u>マーケットごとに不均一</u>でも `REG-SEVERITY` が沈黙する**〔`SF-6` の 1 段下〕
        ///
        /// **これまでの掃引は `SetCell` で 6 マーケットすべてを同じ被覆に置いていた。**
        /// **均一性が沈黙を作っていた可能性がある。**
        ///
        /// **反例になりうる形**（マーケットごとに `max(0, need − have)` を足す基礎だと壊れる）:
        /// | | 各マーケット | 全国 | 不足 | マーケット別和 |
        /// |---|---|---|---|---|
        /// | 会社 A | 全部 4900 bp | 4900 | **1100 bp（重い）** | 1100 × 6 ＝ 6600κ |
        /// | 会社 B | 3 つが 10000・3 つが 0 | 5000 | **1000 bp（軽い）** | 6000 × 3 ＝ **18000κ** |
        ///
        /// **∴ 重い違反者のほうが基礎が小さくなり `REG-SEVERITY` が発報する。**
        /// **出荷実装は<u>全国</u>の不足で測るのでこれが起きない**（`FineAmount` の doc）。
        /// **本検査はそれを固定する** —— マーケット別和に戻したら落ちる。
        /// </summary>
        [Fact]
        public void SEVERITY_NonUniformCoverage_TheShippedBasisStaysMonotone()
        {
            LawParams p = M3Fixture.P();
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000_000_000L);
            M3Fixture.Grant(s, 1, 1, 0, 2, 1_000_000_000_000L);
            s.Tick = new TickIndex(20);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                l.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(TargetBp), Met = false } };
                l.SanctionStep = 2; l.CurrentSanctionStep = 2;
                l.SanctionEnteredTick = new TickIndex(20);
                s.Licenses[i] = l;
            }
            // 会社 0: 全マーケット 4900 bp（全国 4900・不足 1100 ＝ **重い**）
            SetCell(s, 0, 4_900);
            // 会社 1: 3 マーケット 10000・3 マーケット 0（全国 5000・不足 1000 ＝ **軽い**）
            for (int m = 0; m < Dim.Markets; m++)
            {
                long cov = m < 3 ? 10_000 : 0;
                M3Fixture.SetCovBp(s, 1, m, cov);
                s.Equip[WorldState.IdxCMG(1, m, 0)] =
                    new Money(DeploymentHalt.RequiredEquipRawFor(LicenseRules.BpToFx(cov).Raw, m));
                M3Fixture.SetSubs(s, 1, m, 1_000_000 * cov / M3Fixture.Bp);
                M3Fixture.SetPrice(s, 1, m, 3_000);
            }

            long cov0 = LicenseRules.NationalCoverageBp(s, 0);
            long cov1 = LicenseRules.NationalCoverageBp(s, 1);
            long f0 = SanctionLadder.FineAmount(s, in s.Licenses.ToArray()[0], p, 1).Raw;
            long f1 = SanctionLadder.FineAmount(s, in s.Licenses.ToArray()[1], p, 1).Raw;
            _o.WriteLine($"  会社0 均一 4900 → 全国 {cov0} bp（不足 {TargetBp - cov0}）課徴金 {f0}");
            _o.WriteLine($"  会社1 3×10000/3×0 → 全国 {cov1} bp（不足 {TargetBp - cov1}）課徴金 {f1}");

            // 対照が空虚でないこと: 不足の大小が実際に逆転している組になっている
            Assert.True(TargetBp - cov0 > TargetBp - cov1,
                "会社 0 のほうが不足が大きい組になっていない —— 反例の設定が崩れている");
            // ★★**重い違反者の課徴金が軽い違反者を下回らない**★★
            Assert.True(f0 >= f1,
                $"不均一な被覆で逆行した: 不足 {TargetBp - cov0} bp で {f0}、"
                + $"不足 {TargetBp - cov1} bp で {f1} —— 基礎がマーケット別和に戻っている疑い");

            var r = new Carrier.Verification.VerifyResult();
            Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(s, p, r);
            foreach (var v in r.Violations) _o.WriteLine("  " + v.Detail);
            Assert.Empty(r.Violations);
        }

        [Fact]
        public void SEVERITY_OneCompanyTwoLicences_DoesNotFire()
        {
            LawParams p = M3Fixture.P();
            WorldState s = M3Fixture.New();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000_000_000L);   // 会社 0 に 1 枚目
            M3Fixture.Grant(s, 0, 1, 0, 2, 1_000_000_000_000L);   // 会社 0 に 2 枚目（別 band）
            M3Fixture.Grant(s, 1, 2, 0, 2, 1_000_000_000_000L);   // 会社 1
            s.Tick = new TickIndex(20);
            long[] targets = { 4_500, 9_000, 6_000 };
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                l.Milestones = new[]
                { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(targets[i]), Met = false } };
                l.SanctionStep = 2; l.CurrentSanctionStep = 2;
                l.SanctionEnteredTick = new TickIndex(20);
                s.Licenses[i] = l;
            }
            SetCell(s, 0, 1_000);      // 会社 0: 重い違反
            SetCell(s, 1, 5_000);      // 会社 1: 軽い違反

            var r = new Carrier.Verification.VerifyResult();
            Carrier.Verification.VerifyRegulation.CheckSanctionSeverityIsMonotone(s, p, r);
            _o.WriteLine($"  2 枚保有・発報 {r.Violations.Count} 件"
                       + $"（会社0 免許2枚 目標 {targets[0]}/{targets[1]} bp・会社1 目標 {targets[2]} bp）");
            foreach (var v in r.Violations) _o.WriteLine("  " + v.Detail);
            Assert.Empty(r.Violations);
        }

        /// <summary>
        /// ### **両端**: 序盤の小さな会社が 1 回で潰れないか／大きな会社が払って済ませられないか
        ///
        /// | 端 | 測る量 | 悪い結果 |
        /// |---|---|---|
        /// | **小**（序盤・小さな免許・現金薄い） | 課徴金 / 現金 | **1 回で 100% 超 ＝ 即死** |
        /// | **大**（終盤・大きな免許・現金厚い） | 課徴金 / 4T 売上 | **数 % ＝ 払って済む** |
        ///
        /// **「潰れない」と「効く」は同じ軸の両端であり、片方だけ測っても意味がない。**
        /// </summary>
        [Fact]
        public void LR2_7_CandidateBases_GameFeel_AtBothEnds()
        {
            // 小: 帯域価値 10^9・現金 10^13・被覆 1000 bp（要求 6000 に対し不足 5000）
            // 大: 帯域価値 10^13・現金 10^17・被覆 1000 bp（同じ違反の重さ・規模だけ違う）
            var ends = new (string Name, long VPub, long Cash, long CovBp)[]
            {
                ("小（序盤）", 1_000_000_000L,     10_000_000_000_000L,     1_000),
                ("大（終盤）", 10_000_000_000_000L, 100_000_000_000_000_000L, 1_000),
            };

            foreach (var e in ends)
            {
                _o.WriteLine($"  ── {e.Name}: 帯域価値 {e.VPub}・現金 {e.Cash}・被覆 {e.CovBp} bp ──");
                for (int k = 0; k < Cands.Length; k++)
                {
                    WorldState s = SweepWorld(e.CovBp, vPub: e.VPub);
                    for (int c = 0; c < Dim.Companies; c++) s.Cash[c] = new Money(e.Cash);
                    long fine = Eval(k, s, in s.Licenses.ToArray()[0]);
                    long rev4 = RevenueBase.Revenue4(s, 0).Raw;
                    long pctCash = e.Cash <= 0 ? -1 : (long)((Int128)fine * 100 / e.Cash);
                    long pctRev = rev4 <= 0 ? -1 : (long)((Int128)fine * 100 / rev4);
                    _o.WriteLine($"    【{Cands[k].Name,-18}】課徴金 {fine,22}"
                               + $" | 現金比 {pctCash,8}% | 4T売上比 {(pctRev < 0 ? "n/a" : pctRev + "%"),10}");
                }
            }
            _o.WriteLine("  ※ 判定は部長が行う。本検査は**両端の数字を出す**ことが仕事である。");
            Assert.True(true);
        }

        [Fact]
        public void SF4_RevenueProportionalCap_ReintroducesTheInversion_AtTheBottomEnd()
        {
            long[] covLevels = { 0, 1_000, 2_000, 3_000, 4_000, 5_000, 5_900 };
            long prevUncapped = -1, prevCapped = -1;
            int invUncapped = 0, invCapped = 0;

            foreach (long covBp in covLevels)
            {
                WorldState s = SweepWorld(covBp);
                License lic = s.Licenses.ToArray()[0];
                long raw = Levy(s, BaseA_AvoidedComplianceCost(s, in lic), 1);
                long cap = Round.Floor(RevenueBase.Revenue4(s, 0), 1_000, Scale.Bp).Raw;   // 10%
                long capped = raw < cap ? raw : cap;

                if (prevUncapped >= 0 && raw > prevUncapped) invUncapped++;
                if (prevCapped >= 0 && capped > prevCapped) invCapped++;
                prevUncapped = raw; prevCapped = capped;

                _o.WriteLine($"  不足 {TargetBp - covBp,5} bp | 案A 上限なし {raw,22}"
                           + $" | 4T売上10% 上限 {cap,20} | **上限後 {capped,22}**");
            }

            _o.WriteLine($"[`SF-4`] 逆行 —— 上限なし {invUncapped} 箇所 / **売上比例の上限つき {invCapped} 箇所**");
            _o.WriteLine("  ※ EU・Ofcom はいずれも売上 10% を**法定上限**として置く。"
                       + "**現実の企業は売上 0 にならないが、本ゲームの最悪の違反者はなりうる。**");

            Assert.Equal(0, invUncapped);                     // 基礎そのものは健全
            // ★★**上限の側から逆行が戻る**★★ —— これが `SF-4` の主張
            Assert.True(invCapped > 0,
                "売上比例の上限をかけても逆行しなかった —— 掃引の下端（売上 0）が効いていない疑い");
        }
    }
}

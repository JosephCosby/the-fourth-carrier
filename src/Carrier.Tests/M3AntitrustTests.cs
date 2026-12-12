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
    public class M3AntitrustTests
    {
        // ── 局面の構成 ────────────────────────────────────────────────────────

        /// <summary>全社に免許と 50% のカバレッジを与える（presence の免許・cov 条件を満たす）。</summary>
        private static WorldState World(long seed = 1)
        {
            WorldState s = M3Fixture.New(seed);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            return s;
        }

        /// <summary>セーフハーバー: 買収社・被買収社が小さく ΔHHI &lt; 150。</summary>
        private static WorldState SafeWorld()
        {
            WorldState s = World();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 100);
                M3Fixture.SetSubs(s, 1, m, 100);
                for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_360);
            }
            return s;
        }

        /// <summary>精査ゾーン: 7 社均等（HHI_post 1836・ΔHHI 408）。</summary>
        private static WorldState ScrutinyWorld()
        {
            WorldState s = World();
            for (int m = 0; m < Dim.Markets; m++)
                for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_000);
            return s;
        }

        /// <summary>ハードブロック（n_m 経路）: マーケット 0 に 3 社しかいない。</summary>
        private static WorldState HardBlockByOperatorCount()
        {
            WorldState s = ScrutinyWorld();
            for (int c = 3; c < Dim.Companies; c++) M3Fixture.SetCovBp(s, c, 0, 400);   // 4% < 5%
            return s;
        }

        private static MergerPair Pair(WorldState s) => new MergerPair(M3Fixture.Id(s, 0), M3Fixture.Id(s, 1));

        private static WorldState RemediableWorld()
        {
            WorldState s = World();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 3_000);
                M3Fixture.SetSubs(s, 1, m, 2_500);
                for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 900);
            }
            return s;
        }

        // ── AT-1〜AT-4 集中度指標 ────────────────────────────────────────────

        /// <summary>AT-1: HHI の判定は丸めを持ち込まない厳密比較。境界（ちょうど 1500）は「未満」でない。</summary>
        [Fact]
        public void AT1_Hhi_ExactComparison_AtTheBoundary()
        {
            WorldState s = World();
            // 2 社が 1:3 → HHI = 10000 × (1² + 3²) / 16 = 6250
            M3Fixture.SetSubs(s, 0, 0, 100);
            M3Fixture.SetSubs(s, 1, 0, 300);
            for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, 0, 0);
            Assert.False(Concentration.HhiPostLessThan(s, 0, MergerPair.None, 6_250));
            Assert.True(Concentration.HhiPostLessThan(s, 0, MergerPair.None, 6_251));
        }

        /// <summary>AT-2: ΔHHI の閉形式（20000·n_a·n_t/N²）が素朴な差分と一致する。</summary>
        [Fact]
        public void AT2_DeltaHhi_ClosedForm_MatchesNaiveDifference()
        {
            WorldState s = ScrutinyWorld();
            MergerPair p = Pair(s);
            long total = Concentration.MarketTotalSubs(s, 0);      // 7000
            Int128 pre = Concentration.SumSqPre(s, 0);
            Int128 post = Concentration.SumSqPost(s, 0, in p);
            long naive = (long)((post - pre) * 10_000 / ((Int128)total * total));
            Assert.Equal(408, naive);
            Assert.True(Concentration.DeltaHhiLessThan(s, 0, in p, 409));
            Assert.False(Concentration.DeltaHhiLessThan(s, 0, in p, 408));
        }

        /// <summary>AT-4: n_m は「免許を持ち商用サービスを提供している」事業者だけを数える。</summary>
        [Fact]
        public void AT4_OperatorCount_RequiresBothLicenceAndPresence()
        {
            WorldState s = World();
            Assert.Equal(7, Concentration.OperatorCount(s, 0, in PresenceRule.Default));
            M3Fixture.SetCovBp(s, 6, 0, 400);                       // cov 4% → 提供していない
            Assert.Equal(6, Concentration.OperatorCount(s, 0, in PresenceRule.Default));
            Company co = s.CompaniesArr[5]; co.Active = false; s.CompaniesArr[5] = co;
            Assert.Equal(5, Concentration.OperatorCount(s, 0, in PresenceRule.Default));
        }

        // ── §6.2.2 3 ゾーン ──────────────────────────────────────────────────

        [Fact]
        public void Zone_SafeHarbour_IsClassified()
        {
            WorldState s = SafeWorld();
            MergerPair p = Pair(s);
            Assert.Equal(MergerZone.SafeHarbor, Antitrust.Classify(s, in p, in PresenceRule.Default));
            Assert.Equal(3, Antitrust.ReviewTicks(MergerZone.SafeHarbor));   // 短縮 2 を W=3 に切り上げる（stock-market.md §8.2）
        }

        [Fact]
        public void Zone_Scrutiny_IsClassified()
        {
            WorldState s = ScrutinyWorld();
            MergerPair p = Pair(s);
            Assert.Equal(MergerZone.Scrutiny, Antitrust.Classify(s, in p, in PresenceRule.Default));
            Assert.Equal(4, Antitrust.ReviewTicks(MergerZone.Scrutiny));
        }

        [Fact]
        public void Zone_HardBlock_ByOperatorCount()
        {
            WorldState s = HardBlockByOperatorCount();
            MergerPair p = Pair(s);
            Assert.Equal(2, Concentration.OperatorCountPost(s, 0, in p, in PresenceRule.Default));
            Assert.Equal(MergerZone.HardBlock, Antitrust.Classify(s, in p, in PresenceRule.Default));
        }

        [Fact]
        public void Zone_HardBlock_ByNationalShare()
        {
            WorldState s = World();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 3_000);
                M3Fixture.SetSubs(s, 1, m, 3_000);
                for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 800);
            }
            MergerPair p = Pair(s);
            Assert.True(Concentration.SnatPostAtLeast(s, in p, 5_500));
            Assert.Equal(MergerZone.HardBlock, Antitrust.Classify(s, in p, in PresenceRule.Default));
        }

        /// <summary>
        /// **欠陥 F-01 の実在証明**: セーフハーバーとハードブロックが同時に成立する局面がある。
        /// 本実装はハードブロックを優先する（逆にすると AT-8 が空文化する）。
        /// </summary>
        [Fact]
        public void F01_SafeHarbourAndHardBlock_CanBothHold_HardBlockWins()
        {
            WorldState s = SafeWorld();
            for (int c = 3; c < Dim.Companies; c++) M3Fixture.SetCovBp(s, c, 0, 400);   // n_0^post = 2
            MergerPair p = Pair(s);
            Assert.True(Antitrust.MeetsSafeHarbor(s, in p));                    // 両立している
            Assert.True(Antitrust.MeetsHardBlock(s, in p, in PresenceRule.Default));
            Assert.Equal(MergerZone.HardBlock, Antitrust.Classify(s, in p, in PresenceRule.Default));
        }

        // ── §6.4 3 分岐 ──────────────────────────────────────────────────────

        /// <summary>**AT-19**: a ＝ 0.5 で (c₁, c₂) ＝ (0.375, 0.850)。3 区間すべてが正の幅を持つ。</summary>
        [Fact]
        public void AT19_ThreeBranches_AllHavePositiveWidth()
        {
            long c1 = Antitrust.C1Ppm(MergerZone.Scrutiny, 500_000);
            long c2 = Antitrust.C2Ppm(c1, 500_000);
            Assert.Equal(375_000, c1);
            Assert.Equal(850_000, c2);
            Assert.True(c1 > 0 && c2 - c1 > 0 && Scale.Ppm - c2 > 0);

            // a を 0 → 1 に動かしても条件付き許可の幅は常に正である
            // （a ＝ 0 では c₂ が 1.0 でクランプされるため「不許可」の幅は 0 になる。
            //  AT-19 の主張は a ＝ 0.5 の局面についてのものであり、これと矛盾しない）
            for (long a = 0; a <= 1_000_000; a += 25_000)
            {
                long x1 = Antitrust.C1Ppm(MergerZone.Scrutiny, a);
                long x2 = Antitrust.C2Ppm(x1, a);
                Assert.True(x2 - x1 > 0, $"a={a} で条件付き許可の幅が消えた");
            }
            // 中間帯では 3 区間すべてが正の幅を持つ
            // （c₂ &lt; 1 となるのは a &gt; 0.375、c₁ &gt; 0 となるのは a &lt; 0.8947。AT-19 の a ＝ 0.5 はこの内側）
            for (long a = 400_000; a <= 850_000; a += 25_000)
            {
                long x1 = Antitrust.C1Ppm(MergerZone.Scrutiny, a);
                long x2 = Antitrust.C2Ppm(x1, a);
                Assert.True(x1 > 0 && x2 - x1 > 0 && Scale.Ppm - x2 > 0, $"a={a} で 3 区間が揃わない");
            }
        }

        /// <summary>3 分岐がすべて実際に起きる（u の全域を掃く）。</summary>
        [Fact]
        public void ThreeBranches_AllOccur_OverTheDrawRange()
        {
            long c1 = Antitrust.C1Ppm(MergerZone.Scrutiny, 500_000);
            long c2 = Antitrust.C2Ppm(c1, 500_000);
            var seen = new HashSet<MergerOutcome>();
            for (long u = 0; u < Scale.Ppm; u += 1_000) seen.Add(Antitrust.Branch(u, c1, c2));
            Assert.Equal(3, seen.Count);
        }

        /// <summary>ハードブロックでは c₁ ＝ 0 ＝ 許可が構造的に起きない。</summary>
        [Fact]
        public void HardBlock_MakesApprovalImpossible()
        {
            for (long a = 0; a <= 1_000_000; a += 50_000)
            {
                long c1 = Antitrust.C1Ppm(MergerZone.HardBlock, a);
                Assert.Equal(0, c1);
                long c2 = Antitrust.C2Ppm(c1, a);
                for (long u = 0; u < Scale.Ppm; u += 50_000)
                    Assert.NotEqual(MergerOutcome.Approved, Antitrust.Branch(u, c1, c2));
            }
        }

        /// <summary>§6.4.1: a_merger は b₁〜b₄・σ_AT を用い、ℓ_merger は上限 0.15 でクランプされる。</summary>
        [Fact]
        public void AMerger_UsesCoefficients_AndClampsLobbyAtFifteenPercent()
        {
            WorldState s = ScrutinyWorld();
            LawParams p = M3Fixture.P();
            MergerPair pair = Pair(s);
            long a0 = Antitrust.AMergerPpm(s, in pair, p, 0);
            long aCapped = Antitrust.AMergerPpm(s, in pair, p, 999_999);
            long aAtCap = Antitrust.AMergerPpm(s, in pair, p, LawParams.LobbyMergerCapPpm);
            Assert.Equal(aAtCap, aCapped);                       // 上限を超える申告は効かない
            Assert.True(a0 >= aCapped);                          // ロビイングは a を下げる向き
            Assert.InRange(a0, 0, Scale.Ppm);

            // σ_AT のレジーム差が a に現れる（SOC +0.35 / IND −0.25）
            s.Regime = Regime.SOC; long aSoc = Antitrust.AMergerPpm(s, in pair, p, 0);
            s.Regime = Regime.IND; long aInd = Antitrust.AMergerPpm(s, in pair, p, 0);
            Assert.True(aSoc > aInd);
        }

        // ── AT-5〜AT-7・AT-17・AT-17b 申請 ────────────────────────────────────

        [Fact]
        public void AT5_OnlyListedAiCompetitorsAreEligibleTargets()
        {
            WorldState s = ScrutinyWorld();
            Assert.True(Antitrust.IsEligibleTarget(s, M3Fixture.Id(s, 1)));      // 上場 AI
            Assert.False(Antitrust.IsEligibleTarget(s, M3Fixture.Id(s, 4)));     // 非上場 AI
            Assert.False(Antitrust.IsEligibleTarget(s, M3Fixture.Id(s, 0)));     // プレイヤー自身
        }

        /// <summary>AT-6b: 手数料 ＝ ceil(0.5% × 市場価格 × 持分)。**P-15／S7** で即時支出・不返還。</summary>
        [Fact]
        public void AT6b_FilingFee_IsHalfPercent_PostedAsS7_AndNotRefunded()
        {
            WorldState s = ScrutinyWorld();
            s.PHat[1] = new Money(1_001);
            Assert.Equal(5_005, Antitrust.FilingFee(s, M3Fixture.Id(s, 1), 1_000).Raw);   // ceil(5005.0)

            var (buf, ev) = M3Fixture.Buffers();
            Assert.Equal(MergerFilingRejection.None,
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 1_000, M3Fixture.P(), buf, ev));
            Assert.Equal(5_005, M3Fixture.Sum(buf, Account.P15_FinesAndFees).Raw);
            Assert.Equal(-5_005, M3Fixture.CashSum(buf, FsCode.S7).Raw);
            Assert.Single(s.MergerPending);
            Assert.Equal(MergerState.Filed, s.MergerPending[0].State);
        }

        /// <summary>AT-7: 審査期間中は対象企業への追加の買い集めが実行不能。</summary>
        [Fact]
        public void AT7_AdditionalAcquisitionIsBlockedDuringReview()
        {
            WorldState s = ScrutinyWorld();
            s.PHat[1] = new Money(100);
            var (buf, ev) = M3Fixture.Buffers();
            Assert.False(Antitrust.IsAdditionalAcquisitionBlocked(s, M3Fixture.Id(s, 1)));
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            Assert.True(Antitrust.IsAdditionalAcquisitionBlocked(s, M3Fixture.Id(s, 1)));
            Assert.False(Antitrust.IsAdditionalAcquisitionBlocked(s, M3Fixture.Id(s, 2)));
        }

        /// <summary>**AT-17**: 取り下げ・再申請は event_key を前進させない（同一エポックで同じ u）。</summary>
        [Fact]
        public void AT17_WithdrawAndRefile_DrawsTheSameU_WithinAnEpoch()
        {
            WorldState s = ScrutinyWorld();
            EntityId target = M3Fixture.Id(s, 1);
            long first = Antitrust.UMergerPpm(s, target, new TickIndex(0));
            for (int t = 0; t < LawParams.TEpoch; t++)
                Assert.Equal(first, Antitrust.UMergerPpm(s, target, new TickIndex(t)));
            Assert.NotEqual(first, Antitrust.UMergerPpm(s, target, new TickIndex(LawParams.TEpoch)));
        }

        /// <summary>★陽性対照★ 通し番号を鍵にすると再抽選が可能になる（採ってはならない形）。</summary>
        [Fact]
        public void AT17_PositiveControl_SerialNumberKeyWouldAllowReRolling()
        {
            WorldState s = ScrutinyWorld();
            var seen = new HashSet<long>();
            for (int serial = 0; serial < 8; serial++)            // 禁止形: 申請ごとに鍵を進める
                seen.Add(Scale.UnitToPpm(Carrier.Core.Rng.Rng.Draw(
                    (ulong)s.MasterSeed, Carrier.Core.Rng.StreamId.MergerReview, 2, serial, 0, 0, 0)));
            Assert.True(seen.Count >= 6, "陽性対照が働いていない —— 通し番号鍵なら値が動くはず");
        }

        /// <summary>**AT-17b**: 同一エポック内に申請できる対象会社は 1 社に限る。</summary>
        [Fact]
        public void AT17b_OnlyOneFilingPerEpoch()
        {
            WorldState s = ScrutinyWorld();
            s.PHat[1] = new Money(100); s.PHat[2] = new Money(100);
            var (buf, ev) = M3Fixture.Buffers();
            Assert.Equal(MergerFilingRejection.None,
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev));
            // 別の対象会社へ切り替えても同一エポックでは受理されない（3 つの u を観測する経路の封鎖）
            Assert.Equal(MergerFilingRejection.OnePerEpoch,
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 2), 10, M3Fixture.P(), buf, ev));
            s.Tick = new TickIndex(LawParams.TEpoch);
            Assert.Equal(MergerFilingRejection.None,
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 2), 10, M3Fixture.P(), buf, ev));
        }

        /// <summary>AT-18: 確定事象に不利度・分岐点・乱数値が載っていない。`MergerCase` にも保存しない。</summary>
        [Fact]
        public void AT18_NoUndisclosedValueLeaksIntoEventsOrState()
        {
            WorldState s = ScrutinyWorld();
            s.PHat[1] = new Money(100);
            var (buf, ev) = M3Fixture.Buffers();
            Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
            Assert.Equal(Fx.Zero.Raw, s.MergerPending[0].A.Raw);
            Assert.Equal(Fx.Zero.Raw, s.MergerPending[0].C.Raw);
            foreach (var e in ev.Items)
                foreach (var pr in e.GetType().GetProperties())
                    Assert.True(pr.PropertyType != typeof(Fx),
                        $"事象 {e.GetType().Name} が Fx（不利度・確率）を運んでいる");
        }

        [Fact]
        public void AT9_RemedyPlan_IsDeterministic_AndUsesFivePercentSteps()
        {
            WorldState s = HardBlockByOperatorCount();
            MergerPair p = Pair(s);
            RemedyPlan a = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            RemedyPlan b = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            for (int m = 0; m < Dim.Markets; m++)
            {
                Assert.Equal(a.DivestBp[m], b.DivestBp[m]);
                Assert.Equal(a.Buyer[m], b.Buyer[m]);
                Assert.True(a.DivestBp[m] % LawParams.RemedyStepBp == 0, "5% 刻みでない");
            }
            Assert.Equal(a.Feasible, b.Feasible);
        }

        [Fact]
        public void AT10_RemedyPlan_ContainsNoUndisclosedValue()
        {
            foreach (var f in typeof(RemedyPlan).GetFields())
                Assert.True(f.FieldType == typeof(long[]) || f.FieldType == typeof(EntityId[])
                         || f.FieldType == typeof(bool) || f.FieldType == typeof(EntityId)
                         || f.FieldType == typeof(int),
                    $"RemedyPlan に非開示になりうる値がある: {f.Name}:{f.FieldType.Name}");
        }

        [Fact]
        public void Remedy_Branch1_NoDivestitureNeeded()
        {
            WorldState s = ScrutinyWorld();
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            Assert.True(plan.Feasible);
            Assert.Equal(0, plan.MarketsWithDivestiture());
            Assert.False(plan.RequiresLicenseSurrender);
        }

        [Fact]
        public void Remedy_Branch2_DivestitureRestoresTheConditions()
        {
            WorldState s = RemediableWorld();
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            Assert.True(plan.Feasible);
            Assert.True(plan.MarketsWithDivestiture() > 0);
            for (int m = 0; m < Dim.Markets; m++)
                if (plan.DivestBp[m] > 0)
                {
                    Assert.True(plan.Buyer[m].IsValid);
                    int slot = Concentration.SlotOf(s, plan.Buyer[m]);
                    Assert.Equal(CompanyKind.Ai, s.CompaniesArr[slot].Kind);      // AT-13
                    Assert.True(RemedyPlanner.Satisfied(s, m, in p, in PresenceRule.Default,
                                                        plan.DivestBp[m], plan.Buyer[m]));
                }
        }

        [Fact]
        public void Remedy_Branch3_LicenceSurrenderIsAddedWhenSnatRemainsHigh()
        {
            // 買収社が既に 60% を持ち、被買収社が極小（ΔHHI ＝ 120 &lt; 150 なのでマーケット条件は成立）。
            // それでも S_nat^post ＝ 61% ≥ 55% が残るため、AT-15 の免許返上が追加で課される。
            WorldState s = World();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 6_000);
                M3Fixture.SetSubs(s, 1, m, 100);
                for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 780);
            }
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            Assert.True(plan.Feasible);
            Assert.Equal(0, plan.MarketsWithDivestiture());      // マーケット条件は既に成立
            Assert.True(plan.RequiresLicenseSurrender, "S_nat が 55% 以上のまま残るのに返上が課されていない");
            Assert.True(plan.SurrenderedLicense.IsValid);

            // 返上は無償・免許は Returned になり AUC-17 へ再供給される（AT-15・AT-16）
            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in p, in plan, M3Fixture.P(), buf, ev);
            int i = LicenseRules.IndexOf(s, plan.SurrenderedLicense);
            Assert.Equal(LicenseStatus.Returned, s.Licenses[i].Status);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.LicenseSurrendered>(ev));
            Assert.Equal(Money.Zero.Raw, M3Fixture.CashSum(buf, FsCode.F4).Raw);   // 無償
        }

        [Fact]
        public void AT14_NoBuyer_MakesTheRemedyInfeasible_AndTheMergerFails()
        {
            WorldState s = RemediableWorld();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetPrice(s, 0, m, 1_000);
                M3Fixture.SetPrice(s, 1, m, 1_000);
            }
            for (int c = 2; c < Dim.Companies; c++) s.Cash[c] = Money.Zero;    // 誰も対価を払えない
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            Assert.False(plan.Feasible);
            Assert.InRange(plan.InfeasibleMarket, 0, Dim.Markets - 1);

            // 履行不能なら記帳は 1 本も出ない（対価の支払いは発生しない）
            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in p, in plan, M3Fixture.P(), buf, ev);
            Assert.Equal(0, buf.Count);
        }

        [Fact]
        public void AT13_PoolIsNeverTheCounterparty_F4bOnly()
        {
            using var asm = AssemblyDefinition.ReadAssembly(typeof(LawParams).Assembly.Location);
            var calls = new List<string>();
            foreach (ModuleDefinition mod in asm.Modules)
                foreach (TypeDefinition t in mod.GetTypes())
                {
                    if (!t.FullName.StartsWith("Carrier.Core.Law.", StringComparison.Ordinal)) continue;
                    foreach (MethodDefinition m in t.Methods)
                    {
                        if (!m.HasBody) continue;
                        foreach (Instruction ins in m.Body.Instructions)
                            if ((ins.OpCode == OpCodes.Call || ins.OpCode == OpCodes.Callvirt)
                                && ins.Operand is MethodReference mr)
                                calls.Add(mr.Name);
                    }
                }
            Assert.DoesNotContain("PostAssetSaleToPool", calls);        // F4-a を呼ばない
            Assert.Contains("PostAssetSaleToPeer", calls);              // F4-b を呼ぶ
        }

        [Fact]
        public void Remedy_Execution_PostsF4b_WithoutAnyPoolLeg()
        {
            WorldState s = RemediableWorld();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetPrice(s, 0, m, 10);
                M3Fixture.SetEquip(s, 0, m, 0, 100_000, 80_000);
            }
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            Assert.True(plan.Feasible);
            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in p, in plan, M3Fixture.P(), buf, ev);

            Assert.True(buf.Count > 0);
            for (int i = 0; i < buf.Count; i++)
                Assert.NotEqual(Account.A11_AiInvestorPoolCash, buf.At(i).Account);
            Assert.True(M3Fixture.CountEvents<LawEvent.RemedyTranche>(ev) >= LawParams.RemedyTranches);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.RemedyAssetsFrozen>(ev));      // AT-9c
        }

        /// <summary>AT-9b／§0.5 X-5: 4 分割の総和は分割前の対価に厳密一致する（経路独立）。</summary>
        [Fact]
        public void AT9b_TrancheAmounts_SumExactlyToTheConsideration()
        {
            WorldState s = RemediableWorld();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetPrice(s, 0, m, 7);                    // 端数が出る値
                M3Fixture.SetEquip(s, 0, m, 0, 100_003, 80_003);
            }
            MergerPair p = Pair(s);
            RemedyPlan plan = RemedyPlanner.Plan(s, in p, in PresenceRule.Default);
            var expected = new Money[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++)
                expected[m] = RemedyPlanner.Consideration(s, in p, m, plan.DivestBp[m]);

            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.Order(s, in p, in plan, M3Fixture.P(), buf, ev);
            var byMarket = new Money[Dim.Markets];
            foreach (var e in ev.Items)
                if (e is LawEvent.RemedyTranche rt) byMarket[rt.Market] += rt.Consideration;
            for (int m = 0; m < Dim.Markets; m++)
                if (plan.DivestBp[m] > 0) Assert.Equal(expected[m].Raw, byMarket[m].Raw);
        }

        /// <summary>AT-11／AT-12: 対価は決定的（乱数を含まない）で、買収時評価と同じ中古設備関数を用いる。</summary>
        [Fact]
        public void AT11_12_Consideration_IsDeterministic_AndSharesTheValuationFunction()
        {
            WorldState s = World();
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 100);
            M3Fixture.SetEquip(s, 0, 0, 0, 100_000, 60_000);
            MergerPair p = Pair(s);

            Money a = RemedyPlanner.Consideration(s, in p, 0, 5_000);
            s.MasterSeed = 424242;                                   // 乱数に依存しない
            Money b = RemedyPlanner.Consideration(s, in p, 0, 5_000);
            Assert.Equal(a.Raw, b.Raw);

            Money equip = RemedyPlanner.EquipmentComponent(s, 0, 0, 5_000);
            Money expected = Carrier.Core.Economy.BusinessEconomy.UsedEquipmentValue(
                s, Round.Floor(new Money(60_000), 5_000, 10_000), 0);
            Assert.Equal(expected.Raw, equip.Raw);
        }

        /// <summary>AT-11: 加入者基盤成分 ＝ 加入者数 × ARPU × (1−churn)^4 × 6.0（**切り捨て**）。</summary>
        [Fact]
        public void AT11_SubscriberBaseValue_MatchesTheFormula()
        {
            WorldState s = World();
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 100);                        // ARPU_0 = 100
            // churn = 0 → 100 × 500 × 1 × 6 = 300,000
            Assert.Equal(300_000, RemedyPlanner.SubscriberBaseValue(s, 0, 0, 500).Raw);
        }

        // ── 3 分岐の確定（`Resolve`）─────────────────────────────────────────

        /// <summary>3 分岐が実際の `Resolve` で観測できること（シードを掃いて 3 種すべて出す）。</summary>
        [Fact]
        public void Resolve_ProducesAllThreeOutcomes_AcrossSeeds()
        {
            var seen = new HashSet<MergerOutcome>();
            for (long seed = 1; seed <= 400 && seen.Count < 3; seed++)
            {
                WorldState s = World(seed);
                s.Regime = Regime.SOC;                              // σ_AT = +0.35 → a ≈ 0.76
                for (int m = 0; m < Dim.Markets; m++)
                {
                    M3Fixture.SetSubs(s, 0, m, 2_000);
                    M3Fixture.SetSubs(s, 1, m, 1_500);
                    for (int c = 2; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_300);
                    M3Fixture.SetPrice(s, 0, m, 10);
                }
                s.PHat[1] = new Money(10);
                var (buf, ev) = M3Fixture.Buffers();
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
                s.Tick = new TickIndex(LawParams.TReview);
                seen.Add(Antitrust.Resolve(s, 0, M3Fixture.P(), 0, buf, ev));
            }
            Assert.Equal(3, seen.Count);
        }

        /// <summary>確定は決定的: 同じ状態・同じシードなら何度でも同じ分岐になる。</summary>
        [Fact]
        public void Resolve_IsDeterministic_ForTheSameStateAndSeed()
        {
            MergerOutcome? first = null;
            for (int k = 0; k < 5; k++)
            {
                WorldState s = ScrutinyWorld();
                s.PHat[1] = new Money(10);
                var (buf, ev) = M3Fixture.Buffers();
                Antitrust.File(s, M3Fixture.Id(s, 0), M3Fixture.Id(s, 1), 10, M3Fixture.P(), buf, ev);
                s.Tick = new TickIndex(LawParams.TReview);
                MergerOutcome o = Antitrust.Resolve(s, 0, M3Fixture.P(), 0, buf, ev);
                if (first is null) first = o; else Assert.Equal(first, o);
            }
        }
    }
}

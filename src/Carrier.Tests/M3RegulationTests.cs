using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>`docs/core/politics-law.md` §4（規制当局）の検査。</summary>
    public class M3RegulationTests
    {
        // ── REG-3・REG-4 接続義務 ────────────────────────────────────────────

        /// <summary>REG-3: 発動は `share &gt; θ`、解除は `share &lt; θ − 5%pt`（ヒステリシス）。</summary>
        [Fact]
        public void REG3_Hysteresis_ActivateAboveTheta_ReleaseFivePointsBelow()
        {
            const long theta = 4_200;   // IND
            Assert.False(AccessRules.NextActive(false, theta, theta));           // 等しいだけでは発動しない
            Assert.True(AccessRules.NextActive(false, theta + 1, theta));
            Assert.True(AccessRules.NextActive(true, theta - 499, theta));       // 解除帯に届かない
            Assert.False(AccessRules.NextActive(true, theta - 501, theta));      // −5%pt 未満で解除
        }

        [Fact]
        public void REG4_EtaEff_IsLinearRamp_NotStepFunction()
        {
            const long theta = 3_000, eta = 6_000;      // SOC
            Assert.Equal(0, AccessRules.EtaEffBp(theta, theta, eta));
            // 崖が無い —— 0.01%pt 超過での効果は全量の 1/1000 に留まる（v1.0 は全量が立っていた）
            Assert.InRange(AccessRules.EtaEffBp(theta + 1, theta, eta), 1, eta / 1_000);
            Assert.Equal(eta / 2, AccessRules.EtaEffBp(theta + 500, theta, eta));    // 半分の地点
            Assert.Equal(eta, AccessRules.EtaEffBp(theta + 1_000, theta, eta));      // 10%pt で全量
            Assert.Equal(eta, AccessRules.EtaEffBp(theta + 5_000, theta, eta));      // 以降は飽和

            // 単調非減少（崖が 1 箇所も無いこと）
            long prev = 0;
            for (long over = 0; over <= 1_500; over += 10)
            {
                long v = AccessRules.EtaEffBp(theta + over, theta, eta);
                Assert.True(v >= prev, $"η_eff が非単調（over={over}）");
                prev = v;
            }
        }

        /// <summary>★陽性対照★ 階段関数だったなら本検査は検出する（v1.0 の欠陥の再現）。</summary>
        [Fact]
        public void REG4_PositiveControl_StepFunctionWouldBeDetected()
        {
            const long theta = 3_000, eta = 6_000;
            long StepFn(long share) => share > theta ? eta : 0;    // v1.0 の実装
            Assert.Equal(eta, StepFn(theta + 1));                  // 0.1%pt 超過で全量 ＝ 崖
            Assert.NotEqual(StepFn(theta + 1), AccessRules.EtaEffBp(theta + 1, theta, eta));
        }

        /// <summary>REG-4: 品質は「自社との差の η_eff 倍」だけ他事業者へ移る。</summary>
        [Fact]
        public void REG4_QualityTransfer_MovesOtherTowardSelf()
        {
            // Q32.32 で厳密に表現できる値を使う（0.75 / 0.25 / 0.5）
            Fx self = LicenseRules.BpToFx(7_500), other = LicenseRules.BpToFx(2_500);
            Fx moved = AccessRules.TransferredQuality(self, other, 5_000);   // η_eff = 0.5
            Assert.Equal(LicenseRules.BpToFx(5_000).Raw, moved.Raw);
            Assert.Equal(other.Raw, AccessRules.TransferredQuality(self, other, 0).Raw);
            // 自社が劣位なら移転しない
            Assert.Equal(self.Raw, AccessRules.TransferredQuality(other, self, 10_000).Raw);
        }

        /// <summary>
        /// **DM-17**: 義務者は**全事業者**。プレイヤー限定にしない。
        /// AI 最大手が閾値を超える局面で `access_active` が AI 側に立つ。
        /// </summary>
        [Fact]
        public void REG3_ObligationAppliesToEveryOperator_NotOnlyThePlayer()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;                       // θ = 30%
            M3Fixture.SetSubs(s, 3, 0, 900);             // AI 最大手（スロット 3）が支配的
            M3Fixture.SetSubs(s, 0, 0, 100);
            var (buf, ev) = M3Fixture.Buffers();
            AccessRules.Step(s, M3Fixture.P(), ev);

            Assert.True(s.AccessActive[3]);              // AI に義務が立つ
            Assert.False(s.AccessActive[0]);             // プレイヤーには立たない
            Assert.Equal(0, buf.Count);                  // 本段は記帳しない（F-16）
        }

        [Fact]
        public void REG5_NoWholesaleCashTransfer()
        {
            Assert.False(AccessRules.WholesaleCashTransferImplemented);
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;
            M3Fixture.SetSubs(s, 0, 0, 1000);
            var (buf, ev) = M3Fixture.Buffers();
            AccessRules.Step(s, M3Fixture.P(), ev);
            Assert.Equal(0, buf.Count);                  // 仕訳が 1 本も出ない
        }

        // ── REG-6〜REG-9 USO ─────────────────────────────────────────────────

        /// <summary>REG-6: 指定数はレジームの n_USO に一致し、指定は決定的（2 回呼んで同じ）。</summary>
        [Fact]
        public void REG6_Designation_CountMatchesRegime_AndIsDeterministic()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 100 * (m + 1));
                M3Fixture.SetPrice(s, 0, m, 10);
            }
            Span<bool> a = stackalloc bool[Dim.Markets];
            Span<bool> b = stackalloc bool[Dim.Markets];
            foreach (var (regime, expected) in new[] { (Regime.LIB, 0), (Regime.SOC, 3), (Regime.IND, 2) })
            {
                s.Regime = regime;
                UsoRules.Designate(s, p, a);
                UsoRules.Designate(s, p, b);
                int n = 0;
                for (int m = 0; m < Dim.Markets; m++) { Assert.Equal(a[m], b[m]); if (a[m]) n++; }
                Assert.Equal(expected, n);
            }
        }

        /// <summary>REG-7・REG-8: 最低水準（cov 60%・品質ティア 2）と「2 ティック継続」。</summary>
        [Fact]
        public void REG7_8_UsoBreach_RequiresTwoConsecutiveTicks()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.SOC;
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);
            for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetCovBp(s, 0, m, 1_000);   // 10% < 60%
            var (buf, ev) = M3Fixture.Buffers();

            // **欠陥 F-27**: #96 `uso_breach_since` は 0 を「違反なし」の標識に使うため
            // 「t ＝ 0 に始まった違反」と区別できない。∴ 検査は t ＝ 1 から始める。
            s.Tick = new TickIndex(1);
            UsoRules.Step(s, p, ev);                                         // since ← 1
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.UsoBreach>(ev));
            s.Tick = new TickIndex(2);
            UsoRules.Step(s, p, ev);                                         // 経過 1 ティック
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.UsoBreach>(ev));
            s.Tick = new TickIndex(3);
            UsoRules.Step(s, p, ev);                                         // 経過 2 ティックで違反
            Assert.True(M3Fixture.CountEvents<LawEvent.UsoBreach>(ev) > 0);
        }

        /// <summary>REG-7: カバレッジ 60% ちょうどは違反にならない（境界）。</summary>
        [Fact]
        public void REG7_SixtyPercentExactly_IsNotABreach()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.SetCovBp(s, 0, 0, 6_000);
            M3Fixture.SetEquip(s, 0, 0, 4, 100, 100);            // 最新世代 ＝ 品質ティア 4 ≥ 2
            Assert.True(UsoRules.MeetsMinimum(s, 0, 0, UsoRules.QualityTier(s, 0, 0)));
            M3Fixture.SetCovBp(s, 0, 0, 5_999);
            Assert.False(UsoRules.MeetsMinimum(s, 0, 0, UsoRules.QualityTier(s, 0, 0)));
        }

        [Fact]
        public void REG9_Levy_IsRegimeDependent_AndLegacyConstantMatchesOnlyInd()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);                     // 売上高 1,000,000
            Money legacy = Round.Ceil(RevenueBase.TickRevenue(s, 0), 6, 1_000);   // EconParams.TauUso*

            s.Regime = Regime.LIB; Assert.Equal(0, UsoRules.Levy(s, p, 0).Raw);
            s.Regime = Regime.SOC; Assert.Equal(12_000, UsoRules.Levy(s, p, 0).Raw);
            s.Regime = Regime.IND; Assert.Equal(6_000, UsoRules.Levy(s, p, 0).Raw);

            s.Regime = Regime.IND; Assert.Equal(legacy.Raw, UsoRules.Levy(s, p, 0).Raw);
            s.Regime = Regime.SOC; Assert.NotEqual(legacy.Raw, UsoRules.Levy(s, p, 0).Raw);   // F-19 の証拠
            s.Regime = Regime.LIB; Assert.NotEqual(legacy.Raw, UsoRules.Levy(s, p, 0).Raw);
        }

        // ── REG-10〜REG-15 重要規制裁定 ───────────────────────────────────────

        /// <summary>REG-10: 重要性の閾値は直近 4 ティック売上高の 3%。</summary>
        [Fact]
        public void REG10_Materiality_IsThreePercentOfFourTickRevenue()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);       // 当ティック 1,000,000 → 4 ティック 4,000,000
            Assert.Equal(4_000_000, RevenueBase.Revenue4(s, 0).Raw);
            Assert.True(MaterialityGate.IsMaterial(s, 0, new Money(120_000)));
            Assert.False(MaterialityGate.IsMaterial(s, 0, new Money(119_999)));
            Assert.True(MaterialityGate.IsMaterial(s, 0, new Money(-120_000)));   // 絶対値
        }

        /// <summary>
        /// **REG-12・REG-14 ＋ 欠陥 F-20**: 確定は phase 0 と 4、判定・公示はその 4 ティック前（16 と 0）。
        /// `docs/core/detailed-design-03` §5.4 のとおり phase{0,4} で判定すると確定が phase 8 になり REG-12 に無いスロットになる。
        /// </summary>
        [Fact]
        public void REG12_14_SlotPhasesAreZeroAndFour_DecisionIsFourTicksEarlier()
        {
            for (int t = 0; t < 60; t++)
            {
                int ph = t % 20;
                Assert.Equal(ph == 0 || ph == 4, RulingEngine.IsSlotTick(new TickIndex(t)));
                Assert.Equal(ph == 16 || ph == 0, RulingEngine.IsDecisionTick(new TickIndex(t)));
            }
            // F-20 の証拠: 40-03 の式（判定 phase{0,4} ＋ 4）は phase 8 を生む
            Assert.False(RulingEngine.IsSlotTick(new TickIndex(4 + 4)));
        }

        /// <summary>REG-13: 開催判定は**抽選ではなく決定的**（同一状態で何度呼んでも同じ）。</summary>
        [Fact]
        public void REG13_OpenCondition_IsDeterministic_NotADraw()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);
            s.Tick = new TickIndex(16);                            // 判定ティック
            bool first = RulingEngine.OpenConditionMet(s, p);
            for (int i = 0; i < 20; i++) Assert.Equal(first, RulingEngine.OpenConditionMet(s, p));
        }

        [Fact]
        public void REG13_Condition2_UsoShortfall_OpensTheSlot()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            s.Tick = new TickIndex(16);
            Assert.False(RulingEngine.OpenConditionMet(s, p));
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(12);
            Assert.True(RulingEngine.OpenConditionMet(s, p));
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);
            Assert.True(RulingEngine.OpenConditionMet(s, p));
        }

        /// <summary>§4.2.3: 4 値の分岐点。a ＝ 0 で棄却が最も広く、a ＝ 1 で棄却が消える。</summary>
        [Fact]
        public void REG_RulingBranch_FourOutcomes_AllReachable()
        {
            long a = 500_000;                       // a = 0.5
            long c1 = RulingEngine.C1Ppm(a);        // 0.75 − 0.40 = 0.35
            long c2 = RulingEngine.C2Ppm(c1, a);    // + 0.45 − 0.10 = 0.70
            long c3 = RulingEngine.C3Ppm(c2);       // + 0.35 = 1.05 → clamp 1.00
            Assert.Equal(350_000, c1);
            Assert.Equal(700_000, c2);
            Assert.Equal(1_000_000, c3);
            Assert.Equal(RulingOutcome.Dismissed, RulingEngine.Branch(0, c1, c2, c3));
            Assert.Equal(RulingOutcome.CorrectionOrder, RulingEngine.Branch(c1, c1, c2, c3));
            Assert.Equal(RulingOutcome.Fine, RulingEngine.Branch(c2, c1, c2, c3));

            long aMax = 1_000_000;
            long d1 = RulingEngine.C1Ppm(aMax);                       // clamp(0.75 − 0.80) = 0
            long d2 = RulingEngine.C2Ppm(d1, aMax);                   // 0 + 0.45 − 0.20 = 0.25
            long d3 = RulingEngine.C3Ppm(d2);                         // 0.60
            Assert.Equal(0, d1);
            Assert.Equal(RulingOutcome.ObligationTierRaised, RulingEngine.Branch(d3, d1, d2, d3));
        }

        /// <summary>REG-15 相当: 裁定の結果事象に不利度・分岐点・乱数値が載っていない。</summary>
        [Fact]
        public void REG15_ResolvedEvent_CarriesOnlyTheOutcome()
        {
            var e = new LawEvent.RulingResolved(new EntityId(9), RulingOutcome.Fine);
            var props = typeof(LawEvent.RulingResolved).GetProperties();
            foreach (var pr in props)
                Assert.True(pr.PropertyType == typeof(EntityId) || pr.PropertyType == typeof(RulingOutcome)
                            || pr.Name == "EqualityContract",
                    $"裁定事象に非開示値が載っている: {pr.Name}:{pr.PropertyType.Name}");
            Assert.Equal(RulingOutcome.Fine, e.Outcome);
        }

        // ── REG-16 制裁ラダー ────────────────────────────────────────────────

        /// <summary>REG-16: 段の飛ばしは無い。0 → 1 → 2 → 3 → 4 を猶予つきで昇る。</summary>
        [Fact]
        public void REG16_Ladder_ClimbsWithoutSkipping_AndRespectsGrace()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            EntityId lic = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);   // 高ティア（未達を作りやすい）
            var (buf, ev) = M3Fixture.Buffers();

            s.Tick = new TickIndex(9);                                   // 第 1 マイルストーン期限 8 を過ぎている
            var steps = new System.Collections.Generic.List<int>();
            for (int k = 0; k < 40; k++)
            {
                SanctionLadder.Step(s, 0, p, buf, ev);
                steps.Add(s.Licenses[0].SanctionStep);
                s.Tick = new TickIndex(s.Tick.Value + 1);
            }
            // 単調非減少・1 ずつ・0..5 の範囲内
            for (int i = 1; i < steps.Count; i++)
            {
                Assert.True(steps[i] >= steps[i - 1], "段が後退した");
                Assert.True(steps[i] - steps[i - 1] <= 1, "段を飛ばした");
                Assert.InRange(steps[i], 0, LawParams.SanctionStepMax);   // CHK-21
            }
            Assert.Contains(1, steps);
            Assert.Contains(2, steps);
            Assert.Contains(3, steps);
            Assert.Contains(4, steps);
        }

        /// <summary>CHK-21: 猶予期間中は前進しない（4 ティック未満では段が動かない）。</summary>
        [Fact]
        public void CHK21_GracePeriod_BlocksAdvance()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(9);

            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(1, s.Licenses[0].SanctionStep);
            for (int k = 1; k <= 3; k++)                     // 猶予 4 ティック未満
            {
                s.Tick = new TickIndex(9 + k);
                SanctionLadder.Step(s, 0, p, buf, ev);
                Assert.Equal(1, s.Licenses[0].SanctionStep);
            }
            s.Tick = new TickIndex(13);
            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(2, s.Licenses[0].SanctionStep);
        }

        [Fact]
        public void LIC10_Step5_RequiresBothUncuredAndReoffence()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            var (buf, ev) = M3Fixture.Buffers();

            License lic = s.Licenses[0];
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(0);
            lic.Violations = 4;
            lic.ViolationsAtStep4Entry = 4;
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(20);

            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(4, s.Licenses[0].SanctionStep);                       // 剥奪されない
            Assert.Equal(LicenseStatus.Active, s.Licenses[0].Status);

            lic = s.Licenses[0]; lic.Violations = 5; s.Licenses[0] = lic;      // 再違反
            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(5, s.Licenses[0].SanctionStep);
            Assert.Equal(LicenseStatus.Revoked, s.Licenses[0].Status);
        }

        [Fact]
        public void LIC10_Step4_RegressesToStep3_WhenCured()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            var (buf, ev) = M3Fixture.Buffers();
            License lic = s.Licenses[0];
            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }   // 違反解消
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(5);
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(9);                                          // 8 ティック以内

            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(3, s.Licenses[0].CurrentSanctionStep);
            Assert.Equal(4, s.Licenses[0].SanctionStep);          // ★生涯記録は残る（LIC-13c）
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
        }

        [Fact]
        public void REG16b_LadderIsRatchet_FreeStepIsConsumedOnce()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(9);
            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(1, s.Licenses[0].SanctionStep);
            Assert.Equal(1, s.Licenses[0].Violations);
            Assert.Equal(Money.Zero.Raw, M3Fixture.CashSum(buf, FsCode.S7).Raw);   // 現金コストが無い

            License lic = s.Licenses[0];
            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = true; lic.Milestones[i] = ms; }
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(20);
            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(1, s.Licenses[0].SanctionStep);           // ラチェット
            Assert.Equal(1, s.Licenses[0].Violations);             // 生涯値は消えない

            // 次の違反は段 2（課徴金）から始まる ＝ 無償の段は戻らない
            lic = s.Licenses[0];
            for (int i = 0; i < lic.Milestones.Length; i++)
            { Milestone ms = lic.Milestones[i]; ms.Met = false; lic.Milestones[i] = ms; }
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(30);
            SanctionLadder.Step(s, 0, p, buf, ev);
            Assert.Equal(2, s.Licenses[0].SanctionStep);
        }

        /// <summary>REG-17: 課徴金は S7。**どの主体の現金も増えない**（現金脚の合計が負）。</summary>
        [Fact]
        public void REG17_FinesAreSinkOnly_NoOneReceivesCash()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);
            var (buf, ev) = M3Fixture.Buffers();

            License lic = s.Licenses[0];
            lic.SanctionStep = 1; lic.CurrentSanctionStep = 1; lic.SanctionEnteredTick = new TickIndex(0);
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(9);
            SanctionLadder.Step(s, 0, p, buf, ev);

            Money s7 = M3Fixture.CashSum(buf, FsCode.S7);
            Assert.True(s7.Raw < 0, "課徴金の現金脚が流出になっていない");
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Fs == FsCode.S7 && AccountInfo.IsCashAccount(e.Account))
                    Assert.True(e.Amount.Raw < 0, "S7 で現金が増える主体がいる（FR-511 違反）");
            }
        }

        [Fact]
        public void REG16_FineAmount_UsesPsiFineAndDoublesWhenAggravated()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            // ★**被覆義務を破っている状態を作る**（基礎が 0 だと比が測れない）
            s.Tick = new TickIndex(20);
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(20), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
            s.Licenses[0] = lic;
            for (int m = 0; m < Dim.Markets; m++) M3Fixture.SetCovBp(s, 0, m, 1_000);   // 不足 5000 bp
            lic = s.Licenses[0];

            long basis = SanctionLadder.AvoidedComplianceCostRaw(s, in lic);
            Assert.True(basis > 0, "基礎が 0 —— 対照が空虚（被覆義務違反が成立していない）");

            s.Regime = Regime.IND;                       // ψ = 1.0
            long ind = SanctionLadder.FineAmount(s, in lic, p, 1).Raw;
            Assert.Equal(Round.Ceil(new Money(basis), LawParams.FineBaseBp * 10_000, Scale.Bp * Scale.Bp).Raw, ind);
            // ★加重は 2 倍
            Assert.Equal(Round.Ceil(new Money(basis), LawParams.FineBaseBp * 10_000 * 2, Scale.Bp * Scale.Bp).Raw,
                         SanctionLadder.FineAmount(s, in lic, p, 2).Raw);
            s.Regime = Regime.SOC;                       // ψ = 1.4
            Assert.Equal(Round.Ceil(new Money(basis), LawParams.FineBaseBp * 14_000, Scale.Bp * Scale.Bp).Raw,
                         SanctionLadder.FineAmount(s, in lic, p, 1).Raw);
            s.Regime = Regime.LIB;                       // ψ = 0.8
            Assert.Equal(Round.Ceil(new Money(basis), LawParams.FineBaseBp * 8_000, Scale.Bp * Scale.Bp).Raw,
                         SanctionLadder.FineAmount(s, in lic, p, 1).Raw);
        }

        [Fact]
        public void SF7_UsoOnlyBreach_StillProducesAFine_AtLadderSteps1And2()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);
            s.Tick = new TickIndex(30);

            // ★**マイルストーンは 1 つも破っていない**（期限が未到来）
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(900), TargetCov = LicenseRules.BpToFx(6_000), Met = false } };
            // ★**USO 割り込みだけを記録する**（REG-8 の 2 ティック継続を満たす）
            lic.CurrentSanctionStep = 1; lic.SanctionStep = 1;
            lic.SanctionEnteredTick = new TickIndex(20);
            s.Licenses[0] = lic;
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(20);

            lic = s.Licenses[0];
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic), "USO 違反が成立していない —— 対照が空虚");
            Assert.Equal(0, SanctionLadder.AvoidedComplianceCostRaw(s, in lic));   // 被覆義務の不足は 0

            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, 0, p, buf, ev);              // 第 1 段 → 課徴金
            int fines = M3Fixture.CountEvents<LawEvent.FineImposed>(ev);
            Money s7 = M3Fixture.CashSum(buf, FsCode.S7);

            // ★★**USO のみの違反でも課徴金が出る**★★
            Assert.True(fines > 0,
                "**USO 割り込みのみの違反で課徴金が 1 件も出ない** —— "
                + "`FineAmount` の基礎が被覆義務の不足しか読まないため、REG-8／LIC-2 の執行が死んでいる（`SF-7`）");
            Assert.True(s7.Raw < 0, "S7 の現金流出が無い —— 制裁が記帳されていない");
        }

        [Fact]
        public void D2_56_ConductFineAmount_KeepsTheRevenueBasis_ForRulings()
        {
            WorldState s = M3Fixture.New();
            LawParams p = M3Fixture.P();
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);          // 4 ティック売上高 4,000,000
            License lic = s.Licenses[0];

            s.Regime = Regime.IND;                       // ψ = 1.0
            // 基準率 0.35%（実在の 0.1〜1% の帯・realism-telecom R-1）。加重（×2）でも ψ 1.4 で 0.98% を超えない
            Assert.Equal(14_000, SanctionLadder.ConductFineAmount(s, in lic, p, 1).Raw);
            Assert.Equal(28_000, SanctionLadder.ConductFineAmount(s, in lic, p, 2).Raw);
            s.Regime = Regime.SOC;                       // ψ = 1.4
            Assert.Equal(19_600, SanctionLadder.ConductFineAmount(s, in lic, p, 1).Raw);
            Assert.Equal(39_200, SanctionLadder.ConductFineAmount(s, in lic, p, 2).Raw);
            Assert.True(39_200 * 100 <= 4_000_000, "加重の最大でも売上の 1% 以内");
            s.Regime = Regime.LIB;                       // ψ = 0.8
            Assert.Equal(11_200, SanctionLadder.ConductFineAmount(s, in lic, p, 1).Raw);

            // ★**被覆義務を 1 つも破っていない会社でも 0 にならない**（この経路が死んでいないこと）
            Assert.Equal(0, SanctionLadder.AvoidedComplianceCostRaw(s, in lic));
        }

        // ── CHK-14 難易度不変性 ──────────────────────────────────────────────

        /// <summary>
        /// **CHK-14**: 3 難易度で τ_USO・tier_cov・ψ_fine 以外が完全一致すること（PL-8）。
        /// </summary>
        [Fact]
        public void CHK14_OnlyThreeFieldsMayVaryByDifficulty()
        {
            LawParams a = LawParams.ForDifficulty(Difficulty.Standard);
            LawParams b = LawParams.ForDifficulty(Difficulty.Challenge);
            LawParams c = LawParams.ForDifficulty(Difficulty.Harsh);
            foreach (var f in typeof(LawParams).GetFields(
                System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance))
            {
                bool variable = Array.IndexOf(LawParams.DifficultyVariableFields, f.Name) >= 0;
                if (variable) continue;
                Assert.Equal(Describe(f.GetValue(a)), Describe(f.GetValue(b)));
                Assert.Equal(Describe(f.GetValue(a)), Describe(f.GetValue(c)));
            }
        }

        /// <summary>★陽性対照★ 難易度で σ_AT を動かしたら CHK-14 の比較は差を検出する。</summary>
        [Fact]
        public void CHK14_PositiveControl_DetectsForbiddenVariation()
        {
            LawParams a = LawParams.ForDifficulty(Difficulty.Standard);
            LawParams b = LawParams.ForDifficulty(Difficulty.Harsh);
            b.SigmaAtPpm[1] += 1;                                   // PL-8 が禁じる変更を故意に入れる
            var f = typeof(LawParams).GetField(nameof(LawParams.SigmaAtPpm))!;
            Assert.False(Array.IndexOf(LawParams.DifficultyVariableFields, f.Name) >= 0);
            Assert.NotEqual(Describe(f.GetValue(a)), Describe(f.GetValue(b)));
            b.SigmaAtPpm[1] -= 1;
        }

        [Fact]
        public void ForDifficulty_MatchesDocs30Section91_ForTheThreeRegulationParameters()
        {
            LawParams std = LawParams.ForDifficulty(Difficulty.Standard);
            LawParams cha = LawParams.ForDifficulty(Difficulty.Challenge);
            LawParams har = LawParams.ForDifficulty(Difficulty.Harsh);

            // τ_USO（bp）: ×1.00／×1.25／×1.55。基準値 {0, 120, 60}（LIB/SOC/IND）。
            Assert.Equal(new long[] { 0, 120, 60 }, std.TauUsoBp);
            Assert.Equal(new long[] { 0, 150, 75 }, cha.TauUsoBp);
            Assert.Equal(new long[] { 0, 186, 93 }, har.TauUsoBp);

            // ψ_fine（bp）: ×1.00／×1.30／×1.70。基準値 {8000, 14000, 10000}。
            Assert.Equal(new long[] { 8_000, 14_000, 10_000 }, std.PsiFineBp);
            Assert.Equal(new long[] { 10_400, 18_200, 13_000 }, cha.PsiFineBp);
            Assert.Equal(new long[] { 13_600, 23_800, 17_000 }, har.PsiFineBp);

            // tier_cov: 標準・挑戦は変更なし {0,1,2}。過酷は全レジーム +1・上限 2（「高」）。
            Assert.Equal(new[] { 0, 1, 2 }, std.TierCov);
            Assert.Equal(new[] { 0, 1, 2 }, cha.TierCov);
            Assert.Equal(new[] { 1, 2, 2 }, har.TierCov);
        }

        private static string Describe(object? v)
        {
            if (v is null) return "null";
            if (v is long[] la) return string.Join(",", la);
            if (v is int[] ia) return string.Join(",", ia);
            return v.ToString() ?? "";
        }
    }

    /// <summary>本担当の段を `Tick` に接続した状態での統合検査。</summary>
    public class M3IntegrationTests
    {
        private static WorldState Seeded(long seed)
        {
            WorldState s = M3Fixture.New(seed);
            M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);           // 高ティア ＝ 未達が起きる
            M3Fixture.Grant(s, 1, 1, 0, 0, 500_000);
            for (int c = 0; c < Dim.Companies; c++)
            {
                M3Fixture.SetCovAll(s, c, 2_000);
                for (int m = 0; m < Dim.Markets; m++)
                {
                    M3Fixture.SetSubs(s, c, m, 1_000 + 37 * c + 11 * m);
                    M3Fixture.SetPrice(s, c, m, 100);
                }
            }
            return s;
        }

        /// <summary>60 ティック回して例外が出ず、`sanction_step` が 0..5 を出ない（CHK-21）。</summary>
        [Fact]
        public void Integration_SixtyTicks_RunsAndKeepsSanctionStepInRange()
        {
            WorldState s = Seeded(4242);
            for (int t = 0; t < 60; t++)
            {
                var r = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;
                for (int i = 0; i < s.Licenses.Count; i++)
                    Assert.InRange(s.Licenses[i].SanctionStep, 0, LawParams.SanctionStepMax);
            }
        }

        /// <summary>同一シードなら 60 ティック後の状態が**バイト同一**（FR-114／FR-821）。</summary>
        [Fact]
        public void Integration_IsDeterministic_ByteIdenticalAfterSixtyTicks()
        {
            WorldState a = Seeded(99), b = Seeded(99);
            for (int t = 0; t < 60; t++)
            {
                a = Carrier.Core.TickPipeline.Tick.Run(a, Array.Empty<ICommand>()).Next;
                b = Carrier.Core.TickPipeline.Tick.Run(b, Array.Empty<ICommand>()).Next;
            }
            Assert.Equal(Carrier.Persistence.Serializer.ToCanonicalBytes(a),
                         Carrier.Persistence.Serializer.ToCanonicalBytes(b));
        }

        /// <summary>
        /// **LIC-13b を<u>規則</u>として検査する（経路の列挙に依存しない形）。**
        /// `renewal_count`・`violations` は免許 ID に紐づく生涯値であり**単調非減少**。
        /// **`Tick.Run` の全段を通して毎ティック確かめる**ため、
        /// **CHK-17 が列挙する 4 経路（①M&amp;A 移転 ②返上 ③剥奪 ④再オークション）に加えて、
        /// 将来 5 番目の経路が増えても本検査が捕まえる。**
        /// （4 経路の個別検査は `M3LicenseTests.CHK11_17_LifetimeValues_SurviveAllFourPaths` ＋
        ///  `F30_AuctionRegrantPath_AlsoPreservesLifetimeValues` にある。両方を持つ。）
        /// </summary>
        [Fact]
        public void Integration_LifetimeValues_AreMonotoneOverSixtyTicks()
        {
            WorldState s = Seeded(7);
            var lastRenewal = new Dictionary<int, int>();
            var lastViolations = new Dictionary<int, int>();
            for (int t = 0; t < 60; t++)
            {
                s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                for (int i = 0; i < s.Licenses.Count; i++)
                {
                    License l = s.Licenses[i];
                    if (lastRenewal.TryGetValue(l.Id.Value, out int r))
                        Assert.True(l.RenewalCount >= r, "renewal_count が後退した");
                    if (lastViolations.TryGetValue(l.Id.Value, out int v))
                        Assert.True(l.Violations >= v, "violations が後退した");
                    lastRenewal[l.Id.Value] = l.RenewalCount;
                    lastViolations[l.Id.Value] = l.Violations;
                }
            }
        }

        [Fact]
        public void SF11_AnnualFeeIsChargedOnTheLic2Period_NotEveryTick()
        {
            WorldState s = M3Fixture.New(5);
            M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            M3Fixture.SetCovAll(s, 0, 9_500);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++) M3Fixture.SetEquip(s, 0, m, g, 0, 0);
            License lic0 = s.Licenses[0];

            int posted = 0, observed = 0, correct = 0;
            for (int t = 0; t < 40; t++)
            {
                bool activeAtTickStart = LicenseRules.IsActive(s.Licenses[0].Status);
                TickIndex tickSeenByT8 = s.Tick;
                var r = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;
                for (int i = 0; i < s.FsLedgerTick.Count; i++)
                    if (s.FsLedgerTick[i].Account == Account.P18_LicenseAnnualFee) posted++;
                if (activeAtTickStart && LicenseFees.AnnualFeeDue(in lic0, tickSeenByT8)) correct++;
                observed++;
                // 剥奪・返上・失効の後は保有者がいない ⇒ 以後は請求されない（区間を閉じる）
                if (!LicenseRules.IsActive(s.Licenses[0].Status)) break;
            }

            Assert.True(observed > LawParams.AnnualFeePeriod,
                $"観測区間が {observed} ティックしかない —— 頻度を区別できない（対照が成立していない）");
            Assert.True(correct > 0, "観測区間に年次免許料の支払日が 1 つも無い");
            Assert.Equal(correct, posted);
        }

        /// <summary>
        /// **REG-16b のラチェットを<u>規則</u>として検査する（経路の列挙に依存しない形）。**
        /// ラダーの状態機械を全数掃引し、**どの遷移でも `RatchetRespected` が成立する**ことを示す。
        /// 「今のところ他の経路が減算を書いていない」ではなく「後退の形が 1 通りしかない」を固定する。
        /// </summary>
        [Fact]
        public void REG16b_Ratchet_HoldsOverTheWholeLadderStateMachine()
        {
            int regressions = 0;
            for (int step = 0; step <= LawParams.SanctionStepMax; step++)
            for (int enteredAgo = 0; enteredAgo <= 12; enteredAgo++)
            for (int viol = 0; viol <= 2; viol++)
            for (int breach = 0; breach <= 1; breach++)
            {
                WorldState s = M3Fixture.New(11);
                LawParams p = M3Fixture.P();
                M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
                s.Tick = new TickIndex(40);
                License l = s.Licenses[0];
                l.SanctionStep = step; l.CurrentSanctionStep = step;
                l.SanctionEnteredTick = new TickIndex(40 - enteredAgo);
                l.Violations = 10;
                l.ViolationsAtStep4Entry = 10 - viol;
                if (breach == 0)                                  // 違反を解消した状態にする
                    for (int k = 0; k < l.Milestones.Length; k++)
                    { Milestone ms = l.Milestones[k]; ms.Met = true; l.Milestones[k] = ms; }
                s.Licenses[0] = l;

                int before = s.Licenses[0].CurrentSanctionStep;
                int recordBefore = s.Licenses[0].SanctionStep;
                var (buf, ev) = M3Fixture.Buffers();
                SanctionLadder.Step(s, 0, p, buf, ev);
                int after = s.Licenses[0].CurrentSanctionStep;
                int recordAfter = s.Licenses[0].SanctionStep;
                bool regressed = M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev) > 0;

                // ★**生涯記録は単調非減少**（LIC-13c・REG-16b 根拠 2）。当期段位が後退しても記録は残る。
                Assert.True(recordAfter >= recordBefore,
                    $"生涯記録が後退した: {recordBefore} → {recordAfter} —— LIC-13c 違反");
                Assert.True(recordAfter >= after, "記録が当期段位を下回った（記録は最大値である）");

                Assert.True(SanctionLadder.RatchetRespected(before, after, regressed),
                    $"ラチェット違反: step {before} → {after}（regressed={regressed}・"
                    + $"enteredAgo={enteredAgo}・viol={viol}・breach={breach}）");
                if (after < before) { regressions++; Assert.Equal(4, before); Assert.Equal(3, after); }
            }
            Assert.True(regressions > 0, "後退が 1 度も観測されない —— 掃引が第 4 段の是正に届いていない");
        }

        /// <summary>
        /// **ラチェットをパイプライン全体の不変条件として検査する。**
        /// `Tick.Run` を 120 ティック回し、**毎ティック・全免許**について規則を確かめる。
        /// **本担当以外の段（オークション・政治・M&amp;A）が後退させても落ちる。**
        /// </summary>
        [Fact]
        public void REG16b_Ratchet_HoldsAcrossTheWholePipeline()
        {
            foreach (long seed in new long[] { 1, 17, 4242 })
            {
                WorldState s = Seeded(seed);
                var before = new Dictionary<int, int>();
                for (int i = 0; i < s.Licenses.Count; i++) before[s.Licenses[i].Id.Value] = s.Licenses[i].SanctionStep;

                for (int t = 0; t < 120; t++)
                {
                    var r = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>());
                    s = r.Next;
                    var regressed = new HashSet<int>();
                    for (int e = 0; e < r.Events.Count; e++)
                        if (r.Events[e] is LawEvent.SanctionStepRegressed sr) regressed.Add(sr.LicenseId.Value);

                    for (int i = 0; i < s.Licenses.Count; i++)
                    {
                        License l = s.Licenses[i];
                        int prev = before.TryGetValue(l.Id.Value, out int v) ? v : 0;
                        Assert.True(
                            SanctionLadder.RatchetRespected(prev, l.SanctionStep, regressed.Contains(l.Id.Value)),
                            $"seed={seed} t={t} 免許 {l.Id.Value}: sanction_step {prev} → {l.SanctionStep}");
                        before[l.Id.Value] = l.SanctionStep;
                    }
                }
            }
        }

        /// <summary>★陽性対照★ 第 2 段からの後退はラチェット規則が検出する。</summary>
        [Fact]
        public void REG16b_PositiveControl_AnyOtherRegressionIsDetected()
        {
            Assert.True(SanctionLadder.RatchetRespected(4, 3, true));       // 唯一の合法な後退
            Assert.False(SanctionLadder.RatchetRespected(4, 3, false));     // 事象を伴わない後退は不可
            Assert.False(SanctionLadder.RatchetRespected(2, 1, true));      // 第 2 段からの後退は不可
            Assert.False(SanctionLadder.RatchetRespected(5, 3, true));      // 剥奪からの復帰は不可
            Assert.False(SanctionLadder.RatchetRespected(1, 0, true));      // 無償の段の再取得は不可
            Assert.False(SanctionLadder.RatchetRespected(4, 2, true));      // 2 段飛ばしの後退は不可
            Assert.True(SanctionLadder.RatchetRespected(3, 4, false));      // 前進は常に可
        }

        [Fact]
        public void F30_TwoGrantPaths_ProduceIdenticalMilestones()
        {
            for (int tier = 0; tier <= 2; tier++)
            {
                Milestone[] law = LicenseRules.MakeMilestones(new TickIndex(13), tier);
                Milestone[] auc = Carrier.Core.Politics.AuctionLicenseTerms.MakeMilestones(new TickIndex(13), tier);
                Assert.Equal(law.Length, auc.Length);
                for (int k = 0; k < law.Length; k++)
                {
                    Assert.Equal(law[k].Deadline.Value, auc[k].Deadline.Value);
                    Assert.Equal(law[k].TargetCov.Raw, auc[k].TargetCov.Raw);
                    Assert.False(law[k].Met);
                }
            }
            Assert.Equal(LawParams.TLic, Carrier.Core.Politics.AuctionLicenseTerms.TLicTicks);
        }

        [Fact]
        public void F30_AuctionRegrantPath_AlsoPreservesLifetimeValues()
        {
            WorldState s = M3Fixture.New(3);
            EntityId id = M3Fixture.Grant(s, 0, 2, 1, 0, 1_000_000);
            int i = LicenseRules.IndexOf(s, id);
            License l = s.Licenses[i];
            l.RenewalCount = 4; l.Violations = 6; l.SanctionStep = 2; l.CurrentSanctionStep = 2;
            s.Licenses[i] = l;

            var (buf, ev) = M3Fixture.Buffers();
            RemedyPlanner.SurrenderLicense(s, id, buf, ev);      // 返上（保有者不在）

            // オークション担当の付与経路を直接叩く（実経路。本担当の Grant は通らない）
            var lot = new Lot { Id = new EntityId(999), Band = 2, Gen = 1, Tier = 2, VPub = new Money(7_000_000) };
            Carrier.Core.Politics.AuctionSettlement.GrantLicense(s, in lot, M3Fixture.Id(s, 3), ev);

            Assert.Single(s.Licenses);
            License after = s.Licenses[0];
            Assert.Equal(id, after.Id);                          // 免許 ID 不変
            Assert.Equal(4, after.RenewalCount);                 // 生涯値が保存されている
            Assert.Equal(6, after.Violations);
            Assert.Equal(2, after.SanctionStep);
            Assert.Equal(LicenseStatus.Active, after.Status);
            Assert.Equal(2, after.Tier);                         // 付与ごとの値はリセットされる
        }
    }
}

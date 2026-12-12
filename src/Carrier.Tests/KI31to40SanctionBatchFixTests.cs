using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class KI31to40SanctionBatchFixTests
    {
        private const long Seed = 20260830;

        /// <summary>
        /// USO 割り込みが 1 マーケットだけで起きている場合、課徴金の基数は
        /// REG-16 §4.4「当該マーケットの直近 4 ティック売上高」に限定されるべきであり、
        /// 割り込みの無い他マーケットの売上高を含めてはならない。
        /// </summary>
        [Fact]
        public void KI31_NonMilestoneFine_UsesOnlyTheBreachingMarketsRevenue()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = null;                       // マイルストーン起因ではないことを固定する
            s.Licenses[0] = lic;

            // マーケット 0 だけ USO 割り込み（2 ティック継続）。マーケット 1 は無関係だが売上を持つ。
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);           // マーケット 0: 4 ティック売上高 4,000,000
            M3Fixture.SetSubs(s, 0, 1, 1_000);
            M3Fixture.SetPrice(s, 0, 1, 1_000);           // マーケット 1: 4 ティック売上高 4,000,000（無関係）
            s.Tick = new TickIndex(10);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);   // elapsed = 9 ≥ UsoBreachTicks(2)

            lic = s.Licenses[0];
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic), "対照が空虚 —— USO 違反が成立していない");
            Assert.Equal(0, SanctionLadder.AvoidedComplianceCostRaw(s, in lic));   // マイルストーン起因ではない

            s.Regime = Regime.IND;                        // ψ = 1.0
            long fine = SanctionLadder.FineAmount(s, in lic, p, 1).Raw;

            long marketOnlyRevenue = RevenueBase.Revenue4InMarket(s, 0, 0).Raw;    // 4,000,000
            long companyWideRevenue = RevenueBase.Revenue4(s, 0).Raw;              // 8,000,000（バグ時の基数）
            Assert.True(marketOnlyRevenue < companyWideRevenue, "対照が空虚 —— 2 マーケット目が効いていない");

            long expected = Round.Ceil(new Money(marketOnlyRevenue), LawParams.FineBaseBp * p.PsiFine(s.Regime), Scale.Bp * Scale.Bp).Raw;
            Assert.Equal(expected, fine);
            Assert.Equal(14_000, fine);   // marketOnlyRevenue(4,000,000) × 0.35% = 14,000
        }

        /// <summary>対照（回帰防止）: 全マーケットで割り込んでいれば、全マーケット分が基数に入る。</summary>
        [Fact]
        public void KI31_NonMilestoneFine_SumsAllBreachingMarkets()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = null;
            s.Licenses[0] = lic;

            for (int m = 0; m < 2; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 1_000);
                M3Fixture.SetPrice(s, 0, m, 1_000);
                s.UsoBreachSince[WorldState.IdxCM(0, m)] = new TickIndex(1);
            }
            s.Tick = new TickIndex(10);
            s.Regime = Regime.IND;

            lic = s.Licenses[0];
            long fine = SanctionLadder.FineAmount(s, in lic, p, 1).Raw;
            long sumTwoMarkets = (RevenueBase.Revenue4InMarket(s, 0, 0) + RevenueBase.Revenue4InMarket(s, 0, 1)).Raw;
            long expected = Round.Ceil(new Money(sumTwoMarkets), LawParams.FineBaseBp * p.PsiFine(s.Regime), Scale.Bp * Scale.Bp).Raw;
            Assert.Equal(expected, fine);
        }

        /// <summary>対照（回帰防止）: 未払いのみ（LIC-2。マーケットに紐づかない全国一律の義務）は従前どおり全社売上を基数にする。</summary>
        [Fact]
        public void KI31_UnpaidFeeOnlyBreach_StillUsesCompanyWideRevenue()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = null;
            s.Licenses[0] = lic;

            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);
            M3Fixture.SetSubs(s, 0, 1, 1_000);
            M3Fixture.SetPrice(s, 0, 1, 1_000);
            // USO 割り込みは無し。未払いだけを成立させる。
            s.Tick = new TickIndex(LawParams.AnnualFeePeriod);   // 支払日
            s.Cash[0] = Money.Zero;                              // 払えない ＝ 未払い成立

            lic = s.Licenses[0];
            Assert.True(SanctionLadder.HasUnresolvedBreach(s, in lic), "対照が空虚 —— 未払いが成立していない");
            Assert.Equal(0, SanctionLadder.AvoidedComplianceCostRaw(s, in lic));

            s.Regime = Regime.IND;
            long fine = SanctionLadder.FineAmount(s, in lic, p, 1).Raw;
            long companyWide = RevenueBase.Revenue4(s, 0).Raw;
            long expected = Round.Ceil(new Money(companyWide), LawParams.FineBaseBp * p.PsiFine(s.Regime), Scale.Bp * Scale.Bp).Raw;
            Assert.Equal(expected, fine);
        }

        [Fact]
        public void KI33_HasSanctionAtLeastStepWithin_ReadsCurrentStep_NotLifetimeMax()
        {
            WorldState s = M3Fixture.New(Seed);
            License lic = default;
            lic.SanctionStep = 3;                 // 生涯値: 過去に第 3 段まで達したことがある
            lic.CurrentSanctionStep = 1;           // 作動側: 現在は第 1 段
            s.Tick = new TickIndex(10);
            lic.SanctionEnteredTick = new TickIndex(9);   // 直近（lookback 内）

            Assert.False(LicenseFees.HasSanctionAtLeastStepWithin(
                s, in lic, LawParams.RenewalSanctionBlockingStep, LawParams.RenewalSanctionLookback),
                "現在の段位ではなく生涯最大値を読んでいる —— 累犯の誤拒否（KI-33）");
        }

        /// <summary>対照（回帰防止）: 現在も第 3 段以上に留まっていれば、引き続き `True`。</summary>
        [Fact]
        public void KI33_HasSanctionAtLeastStepWithin_StillTrueWhenCurrentlyAtStep3()
        {
            WorldState s = M3Fixture.New(Seed);
            License lic = default;
            lic.SanctionStep = 3;
            lic.CurrentSanctionStep = 3;
            s.Tick = new TickIndex(10);
            lic.SanctionEnteredTick = new TickIndex(9);

            Assert.True(LicenseFees.HasSanctionAtLeastStepWithin(
                s, in lic, LawParams.RenewalSanctionBlockingStep, LawParams.RenewalSanctionLookback));
        }

        /// <summary>
        /// 再現条件を `CanRenew` を通して固定する: 累犯者（生涯 `SanctionStep`=3）が、
        /// 同一免許期の内側で軽い違反（第 1 段）を直近に起こしただけの場合、LIC-7 条件 2 で
        /// 更新拒否されてはならない（他の 2 条件は満たされているものとする）。
        /// </summary>
        [Fact]
        public void KI33_CanRenew_DoesNotFalselyDenyOnStaleLifetimeStep()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = null;                         // 条件 1 は満たす
            lic.SanctionStep = 3;                          // 生涯値: 過去に第 3 段まで達した
            lic.CurrentSanctionStep = 1;                   // 作動側: 直近は第 1 段（軽い違反）のみ
            s.Tick = new TickIndex(lic.Expiry.Value - LawParams.RenewalWindowTicks);   // 36
            lic.SanctionEnteredTick = new TickIndex(s.Tick.Value - 1);                 // elapsed = 1 < 16
            s.Licenses[0] = lic;
            s.Cash[0] = new Money(10_000_000);             // 条件 3 は満たす

            lic = s.Licenses[0];
            Assert.Equal(RenewalDenial.None, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
        }

        /// <summary>AI 免許の制裁ラダー前進は `ScoreAcc.SanctionGe2Count` に算入されないはず。</summary>
        [Fact]
        public void KI37_SanctionLadderStep_DoesNotCountAiLicenseSanction()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId aiHolder = M3Fixture.Id(s, 1);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), aiHolder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            lic.CurrentSanctionStep = 1; lic.SanctionStep = 1;
            lic.SanctionEnteredTick = new TickIndex(0);
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(LawParams.CorrectionGraceTicks);   // 猶予満了 → 第 2 段へ前進する

            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, 0, p, buf, ev);

            Assert.Equal(2, s.Licenses[0].CurrentSanctionStep);   // 前提: 実際に第 2 段まで前進した
            Assert.Equal(0, s.ScoreAcc.SanctionGe2Count);
        }

        /// <summary>対照（回帰防止）: 自社（プレイヤー）の制裁ラダー前進は引き続き算入される。</summary>
        [Fact]
        public void KI37_SanctionLadderStep_StillCountsPlayerLicenseSanction()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            License lic = s.Licenses[0];
            lic.Milestones = new[]
            { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            lic.CurrentSanctionStep = 1; lic.SanctionStep = 1;
            lic.SanctionEnteredTick = new TickIndex(0);
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(LawParams.CorrectionGraceTicks);

            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, 0, p, buf, ev);

            Assert.Equal(2, s.Licenses[0].CurrentSanctionStep);
            Assert.Equal(1, s.ScoreAcc.SanctionGe2Count);
        }

        /// <summary>AI 免許の剥奪は `ScoreAcc.LicenseRevokedCount` に算入されないはず。</summary>
        [Fact]
        public void KI37_LicenseRevocation_DoesNotCountAiLicense()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId aiHolder = M3Fixture.Id(s, 1);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), aiHolder, new EventBuffer());
            var (buf, ev) = M3Fixture.Buffers();

            LicenseRevocation.Revoke(s, 0, buf, ev);

            Assert.Equal(LicenseStatus.Revoked, s.Licenses[0].Status);   // 前提: 実際に剥奪された
            Assert.Equal(0, s.ScoreAcc.LicenseRevokedCount);
        }

        /// <summary>対照（回帰防止）: 自社（プレイヤー）の免許剥奪は引き続き算入される。</summary>
        [Fact]
        public void KI37_LicenseRevocation_StillCountsPlayerLicense()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId holder = M3Fixture.Id(s, 0);
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), holder, new EventBuffer());
            var (buf, ev) = M3Fixture.Buffers();

            LicenseRevocation.Revoke(s, 0, buf, ev);

            Assert.Equal(LicenseStatus.Revoked, s.Licenses[0].Status);
            Assert.Equal(1, s.ScoreAcc.LicenseRevokedCount);
        }

        /// <summary>
        /// 買収社（統合後の存続主体）自身は免許を持たないが、被買収社の免許を承継する場合、
        /// 買収社は「マーケット m で免許を持つ事業者」として presence に数えられるべき
        /// （`Concentration.IsPresentPost` の `IsPresent(a) || IsPresent(t)` と同じ規約）。
        /// n が 2 → 3 に変わることで AT-9 の `n_m^post ≥ 3` 判定が反転するように仕組む。
        /// </summary>
        [Fact]
        public void KI39_Satisfied_CountsAcquirerThroughInheritedTargetLicense()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId acquirer = M3Fixture.Id(s, 0);   // 買収社: 自身は免許を持たない
            EntityId target = M3Fixture.Id(s, 1);     // 被買収社: 免許を持つ
            LicenseGrant.Grant(s, 4, 3, 0, new Money(1_000_000), target, new EventBuffer());
            M3Fixture.SetCovBp(s, 1, 0, 5_000);        // 被買収社: マーケット 0 で 50% 被覆

            // 他 2 社は無関係に「マーケット 0 で presence あり」を成立させる（n の残り 2 枠）。
            LicenseGrant.Grant(s, 4, 4, 0, new Money(1_000_000), M3Fixture.Id(s, 2), new EventBuffer());
            LicenseGrant.Grant(s, 4, 5, 0, new Money(1_000_000), M3Fixture.Id(s, 3), new EventBuffer());
            M3Fixture.SetCovBp(s, 2, 0, 5_000);
            M3Fixture.SetCovBp(s, 3, 0, 5_000);
            // 加入者は全社 0 のまま（HHI 判定を自明に真にし、n の効果だけを見る）。

            var pair = new MergerPair(acquirer, target);
            bool satisfied = RemedyPlanner.Satisfied(s, 0, in pair, in PresenceRule.Default, 0, EntityId.None);

            Assert.True(satisfied,
                "買収社が被買収社の免許を承継した presence を数えていない —— n が過小カウントされている（KI-39）");
        }

        /// <summary>対照（回帰防止）: 被買収社の免許が無ければ、買収社は presence に数えられない（3 社目にならない）。</summary>
        [Fact]
        public void KI39_Satisfied_StillExcludesAcquirerWhenNeitherSideHasALicense()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId acquirer = M3Fixture.Id(s, 0);
            EntityId target = M3Fixture.Id(s, 1);       // 被買収社も免許を持たない

            LicenseGrant.Grant(s, 4, 4, 0, new Money(1_000_000), M3Fixture.Id(s, 2), new EventBuffer());
            LicenseGrant.Grant(s, 4, 5, 0, new Money(1_000_000), M3Fixture.Id(s, 3), new EventBuffer());
            M3Fixture.SetCovBp(s, 2, 0, 5_000);
            M3Fixture.SetCovBp(s, 3, 0, 5_000);

            var pair = new MergerPair(acquirer, target);
            bool satisfied = RemedyPlanner.Satisfied(s, 0, in pair, in PresenceRule.Default, 0, EntityId.None);

            Assert.False(satisfied, "対照が空虚 —— 免許が無いのに presence が成立している");
        }
    }
}

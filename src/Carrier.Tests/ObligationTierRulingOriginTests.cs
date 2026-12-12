using System;
using System.Linq;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// 重要規制裁定（ObligationTierRaised）の加重（LIC-8）: 未達の項目の目標を段の差だけ上げ、期限・達成・未達を消さない。
    /// 全項目が達成済みでも項目は作り直さず段だけ上げる（新しい段の項目は次の更新で作る）。
    /// 作り直すと期限切れの未達が消え、制裁ラダーと裁定の開催条件 1 が止まった（不利な裁定が違反を帳消しにした）。
    /// </summary>
    public sealed class ObligationTierRulingOriginTests
    {
        private static readonly LawParams P = M3Fixture.P();

        /// <summary>裁定が ObligationTierRaised になるスロットを探して、その時点の世界を返す。</summary>
        private static (WorldState S, int Slot) WorldAtTierRaisedRuling(Action<WorldState> setup, int fromSlot)
        {
            for (int slot = fromSlot; slot < fromSlot + 5000; slot++)
            {
                WorldState s = M3Fixture.New(7);
                s.Tick = new TickIndex(slot);
                M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
                License l = s.Licenses[0];
                l.GrantedTick = new TickIndex(0);
                s.Licenses[0] = l;
                s.Opinion[OpinionIndex.Afford] = Fx.One;      // a を 1 に寄せて重い分岐（c3 以上）を出やすくする
                s.Opinion[OpinionIndex.BigBiz] = Fx.One;
                setup(s);

                long a = RulingEngine.ARulingPpm(s, P, 0);
                long c1 = RulingEngine.C1Ppm(a), c2 = RulingEngine.C2Ppm(c1, a), c3 = RulingEngine.C3Ppm(c2);
                if (RulingEngine.Branch(RulingEngine.UPpm(s, new TickIndex(slot)), c1, c2, c3) != RulingOutcome.ObligationTierRaised) continue;
                s.RulingActive.Add(new RulingCase { Id = new EntityId(990_000 + slot), SlotTick = new TickIndex(slot) });
                return (s, slot);
            }
            throw new InvalidOperationException("ObligationTierRaised になるスロットが見つからない");
        }

        private static Fx Bp(long bp) => LicenseRules.BpToFx(bp);

        /// <summary>加重後の目標（raw）。元の目標（bp）に段の差（bp）を足してから 1 回だけ Fx にする。</summary>
        private static long Raised(long oldBp, int oldTier, int idx)
            => Bp(oldBp + LawParams.MilestoneCoverageBp[oldTier + 1, idx] - LawParams.MilestoneCoverageBp[oldTier, idx]).Raw;

        private static void SetMilestones(WorldState s, params Milestone[] ms)
        {
            License lic = s.Licenses[0];
            lic.Milestones = ms;
            s.Licenses[0] = lic;
        }

        private static Milestone Ms(int deadline, long targetBp, bool met = false)
            => new Milestone { Deadline = new TickIndex(deadline), TargetCov = Bp(targetBp), Met = met };

        /// <summary>第 4 段に入る。是正期間（8 期）の内側に裁定の時点が来るよう、入った時点は裁定の 1 期前。</summary>
        private static void PutAtStep4(WorldState s)
        {
            License lic = s.Licenses[0];
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(s.Tick.Value - 1);
            lic.Violations = 4; lic.ViolationsAtStep4Entry = 4;
            s.Licenses[0] = lic;
        }

        private static void Resolve(WorldState s)
        {
            var (buf, ev) = M3Fixture.Buffers();
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
        }

        // (a) 期限切れの未達 1 件の第 4 段の免許は、加重を受けても項目が残り、ラダーは第 4 段のまま（不利な裁定が罰を解かない）。
        [Fact]
        public void TierRaisedOnStep4LicenseWithOverdueMilestone_KeepsIt_RaisesTarget_AndLadderStaysStep4()
        {
            var (s, _) = WorldAtTierRaisedRuling(w =>
            {
                SetMilestones(w, Ms(8, LawParams.MilestoneCoverageBp[1, 0]));
                PutAtStep4(w);
            }, 20);
            Resolve(s);

            License lic = s.Licenses[0];
            Assert.Equal(2, lic.Tier);
            Assert.Single(lic.Milestones);
            Assert.Equal(8, lic.Milestones[0].Deadline.Value);
            Assert.False(lic.Milestones[0].Met);
            Assert.Equal(Raised(LawParams.MilestoneCoverageBp[1, 0], 1, 1), lic.Milestones[0].TargetCov.Raw);

            var (buf, ev) = M3Fixture.Buffers();
            SanctionLadder.Step(s, 0, P, buf, ev);
            Assert.Equal(4, s.Licenses[0].CurrentSanctionStep);
            Assert.Equal(4, s.Licenses[0].Violations);
            Assert.Equal(LicenseStatus.Active, s.Licenses[0].Status);
        }

        // 加重の後も裁定の開催条件 1（期限の来た未達）が続く。
        [Fact]
        public void TierRaised_OpenCondition1_StaysTrue()
        {
            var (s, _) = WorldAtTierRaisedRuling(w => SetMilestones(w, Ms(8, LawParams.MilestoneCoverageBp[1, 0])), 20);
            Assert.True(RulingEngine.OpenConditionMet(s, P));
            Resolve(s);
            Assert.True(RulingEngine.OpenConditionMet(s, P));
            Assert.Equal(RulingKind.Spectrum, RulingEngine.OpenCause(s, P));
        }

        // (b) 全項目が達成済みでも項目は作り直さない（期限・達成・目標はそのまま）。段だけ上がる。
        [Fact]
        public void TierRaisedWithAllMilestonesMet_KeepsMilestones_AndOnlyRaisesTier()
        {
            var (s, _) = WorldAtTierRaisedRuling(w => SetMilestones(w,
                Ms(8, 3_500, met: true), Ms(16, 6_000, met: true), Ms(24, 7_800, met: true)), 20);
            Resolve(s);

            License lic = s.Licenses[0];
            Assert.Equal(2, lic.Tier);
            Assert.Equal(0, lic.GrantedTick.Value);
            Assert.Equal(new[] { 8, 16, 24 }, lic.Milestones.Select(m => m.Deadline.Value).ToArray());
            Assert.Equal(new[] { Bp(3_500).Raw, Bp(6_000).Raw, Bp(7_800).Raw }, lic.Milestones.Select(m => m.TargetCov.Raw).ToArray());
            Assert.All(lic.Milestones, m => Assert.True(m.Met));
        }

        // 段が上限（2）の免許は加重を受けても段も目標も変わらない。
        [Fact]
        public void TierAtCeiling_StaysAndLeavesMilestonesAlone()
        {
            var (s, _) = WorldAtTierRaisedRuling(w =>
            {
                License l = w.Licenses[0]; l.Tier = 2; w.Licenses[0] = l;
                SetMilestones(w, Ms(8, 4_500));
            }, 20);
            Resolve(s);
            Assert.Equal(2, s.Licenses[0].Tier);
            Assert.Equal(Bp(4_500).Raw, s.Licenses[0].Milestones[0].TargetCov.Raw);
        }

        // 0 段→1 段: 2 番目の目標は 4,500 + 1,500 = 6,000bp ちょうど（差を Fx にして足すと 1bp 低くなった）。1 番目（開局）は 500 + 250 = 750bp。
        [Fact]
        public void Tier0To1_SecondMilestone_IsExactly6000()
        {
            var (s, _) = WorldAtTierRaisedRuling(w =>
            {
                License l = w.Licenses[0]; l.Tier = 0; w.Licenses[0] = l;
                SetMilestones(w, Ms(8, 500), Ms(16, 4_500), Ms(24, 6_000));
            }, 20);
            Resolve(s);
            Milestone[] ms = s.Licenses[0].Milestones;
            Assert.Equal(1, s.Licenses[0].Tier);
            Assert.Equal(Bp(750).Raw, ms[0].TargetCov.Raw);
            Assert.Equal(Bp(6_000).Raw, ms[1].TargetCov.Raw);
            Assert.Equal(Bp(7_800).Raw, ms[2].TargetCov.Raw);
        }

        // (c) 創業の免許（1 項目・Tier 1・45%）は全国の段なので、開局の列ではなく全国の列（添字 1）の差（中 60% → 高 72% の +12pt）で 57% になる（新しい段の同じ添字の値への置換だと空振りする）。
        [Fact]
        public void FoundingSingleMilestone_45Becomes57_ByTheNationalColumn()
        {
            var (s, _) = WorldAtTierRaisedRuling(w => SetMilestones(w, Ms(44, 4_500)), 20);
            Resolve(s);
            Assert.Equal(Raised(4_500, 1, 1), s.Licenses[0].Milestones[0].TargetCov.Raw);
            Assert.Equal(Bp(5_700).Raw, s.Licenses[0].Milestones[0].TargetCov.Raw);
            Assert.Equal(44, s.Licenses[0].Milestones[0].Deadline.Value);
        }

        // 達成済みの項目は変えず、未達の項目だけが同じ添字の段の差だけ上がる。上限は 100%。
        [Fact]
        public void OnlyUnmetMilestonesAreRaised_ByTheTierDifference_AndCappedAtOne()
        {
            var (s, _) = WorldAtTierRaisedRuling(w => SetMilestones(w,
                Ms(8, 3_500, met: true),
                new Milestone { Deadline = new TickIndex(16), TargetCov = Bp(9_500), Met = false },
                Ms(40, 7_800)), 20);
            Resolve(s);

            Milestone[] ms = s.Licenses[0].Milestones;
            Assert.Equal(Bp(3_500).Raw, ms[0].TargetCov.Raw);                       // 達成済み: そのまま
            Assert.True(ms[0].Met);
            Assert.Equal(Fx.One.Raw, ms[1].TargetCov.Raw);                          // 9,500 + 1,200 → 100% で頭打ち
            Assert.Equal(Raised(7_800, 1, 2), ms[2].TargetCov.Raw);
            Assert.Equal(new[] { 8, 16, 40 }, ms.Select(m => m.Deadline.Value).ToArray());
        }

        // (d) 期限の来ていなかった未達の項目は、加重で期限が変わらず、是正期間の内側に来て未達なら再違反として数える。
        [Fact]
        public void MilestoneDeadlineReachedInsideCure_StillCountsAsReoffence()
        {
            var (s, slot) = WorldAtTierRaisedRuling(w =>
            {
                SetMilestones(w, Ms(w.Tick.Value + 6, LawParams.MilestoneCoverageBp[1, 0]));   // 期限の来ていない未達
                License l = w.Licenses[0];
                l.SanctionStep = 3; l.CurrentSanctionStep = 3;
                l.SanctionEnteredTick = w.Tick;
                w.Licenses[0] = l;
            }, 20);
            Resolve(s);
            Assert.Equal(slot + 6, s.Licenses[0].Milestones[0].Deadline.Value);        // 期限は変えない（前のコードは作り直して slot + 8 にした）

            int entered = slot + 2;               // 裁定のあとで第 4 段に入る。期限（slot + 6）は是正期間（8 期）の内側
            License lic = s.Licenses[0];
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(entered);
            lic.Violations = 4; lic.ViolationsAtStep4Entry = 4;
            s.Licenses[0] = lic;

            var (buf, ev) = M3Fixture.Buffers();
            for (int t = entered; t <= slot + 8; t++)   // 期限のあとも数え続けないことまで見る
            {
                s.Tick = new TickIndex(t);
                SanctionLadder.Step(s, 0, P, buf, ev);
                Assert.Equal(t < slot + 6 ? 4 : 5, s.Licenses[0].Violations);
            }
        }

        // LIC-7 の 1: 期限の来ていない未達だけを持つ免許は満了で更新される／期限の来た未達があれば MilestonesUnmet。
        [Fact]
        public void Renewal_CountsOnlyMilestonesPastDeadline()
        {
            WorldState s = M3Fixture.New(7);
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
            s.Tick = new TickIndex(38);
            SetMilestones(s, Ms(10, 3_500, met: true), Ms(40, 6_000), Ms(48, 7_800));
            License lic = s.Licenses[0];
            Assert.Equal(RenewalDenial.None, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));

            SetMilestones(s, Ms(10, 3_500, met: true), Ms(38, 6_000), Ms(48, 7_800));
            lic = s.Licenses[0];
            Assert.Equal(RenewalDenial.MilestonesUnmet, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), false));
            Assert.Equal(RenewalDenial.None, LicenseFees.CanRenew(s, in lic, new Money(1_000_000), true));   // 期限の来た未達 1 件はロビイングで不問
        }
    }
}

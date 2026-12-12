using System;
using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>k94: 是正命令の帰結（regulation.md §4.2.3）・世代ごとの稼働（LIC-10d）・第 4→3 の是正で更新の時計を戻さない（LIC-7）。</summary>
    public sealed class K94LawFixesTests
    {
        private static readonly LawParams P = M3Fixture.P();
        private readonly ITestOutputHelper _o;
        public K94LawFixesTests(ITestOutputHelper o) => _o = o;

        // ── 1. 是正命令 ────────────────────────────────────────────────────────

        private static WorldState SpectrumWorld(int slot, bool met)
        {
            WorldState s = M3Fixture.New(7);
            s.Tick = new TickIndex(slot);
            s.Opinion[OpinionIndex.Afford] = Fx.One;
            s.Opinion[OpinionIndex.BigBiz] = Fx.One;
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
            License l = s.Licenses[0];
            l.Milestones = new[] { new Milestone { Deadline = new TickIndex(8), TargetCov = Fx.One, Met = met } };
            s.Licenses[0] = l;
            M3Fixture.SetSubs(s, 0, 0, 100_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);
            return s;
        }

        private static int SlotWithCorrectionOrder()
        {
            for (int slot = 20; slot < 5000; slot++)
            {
                WorldState s = SpectrumWorld(slot, false);
                long a = RulingEngine.ARulingPpm(s, P, 0);
                long c1 = RulingEngine.C1Ppm(a), c2 = RulingEngine.C2Ppm(c1, a), c3 = RulingEngine.C3Ppm(c2);
                if (RulingEngine.Branch(RulingEngine.UPpm(s, new TickIndex(slot)), c1, c2, c3) == RulingOutcome.CorrectionOrder) return slot;
            }
            throw new InvalidOperationException("是正命令になるスロットが無い");
        }

        private static (WorldState S, int Slot) OrderedWorld(bool metAtDeadline)
        {
            int slot = SlotWithCorrectionOrder();
            WorldState s = SpectrumWorld(slot, false);
            s.RulingActive.Add(new RulingCase { Id = new EntityId(990_000 + slot), SlotTick = new TickIndex(slot), Kind = RulingKind.Spectrum });
            var (buf, ev) = M3Fixture.Buffers();
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.CorrectionOrder>(ev));
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.FineImposed>(ev));   // 期限までは無償
            if (metAtDeadline)
            {
                License l = s.Licenses[0];
                l.Milestones[0].Met = true;
                s.Licenses[0] = l;
            }
            return (s, slot);
        }

        [Fact]
        public void CorrectionOrder_ReasonStillHoldsAtDeadline_ImposesTheConductFine()
        {
            var (s, slot) = OrderedWorld(false);
            var (buf, ev) = M3Fixture.Buffers();

            s.Tick = new TickIndex(slot + 7);
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.FineImposed>(ev));   // 期限の前は何も起きない

            s.Tick = new TickIndex(slot + 8);
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
            Money expect = SanctionLadder.ConductFineAmount(s, s.Licenses[0], P, 1);
            _o.WriteLine($"[k94 件1] 期限の課徴金={expect.Raw} 事象={M3Fixture.CountEvents<LawEvent.FineImposed>(ev)} 件");
            Assert.True(expect.Raw > 0);
            var fine = ev.Items.OfType<LawEvent.FineImposed>().Single();
            Assert.Equal(expect, fine.Amount);
            Assert.Empty(s.RulingActive);                                         // 期限で事案を閉じる
        }

        [Fact]
        public void CorrectionOrder_FixedByTheDeadline_ImposesNothingAndReportsIt()
        {
            var (s, slot) = OrderedWorld(true);
            var (buf, ev) = M3Fixture.Buffers();

            s.Tick = new TickIndex(slot + 8);
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.FineImposed>(ev));
            Assert.Contains(ev.Items, e => e.GetType().Name == "RulingCorrectionCured");
            Assert.Empty(s.RulingActive);
        }

        [Fact]
        public void CorrectionOrder_OtherKindsReasonDoesNotCountForTheOrderedKind()
        {
            // 命じた理由は免許の義務。USO の割り込みがあっても、義務が直っていれば罰しない
            var (s, slot) = OrderedWorld(true);
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(slot - 3);
            var (buf, ev) = M3Fixture.Buffers();
            s.Tick = new TickIndex(slot + 8);
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.FineImposed>(ev));
        }

        [Fact]
        public void RetainedCorrectionCase_DoesNotExtendTheBlackout()
        {
            var (s, slot) = OrderedWorld(false);
            var set = new bool[Dim.BlackoutLen];
            RegulatoryBlackout.Contribute(set, s);
            Assert.DoesNotContain(true, set);
        }

        // ── 2. 世代ごとの稼働（LIC-10d） ──────────────────────────────────────

        private static WorldState GenWorld(bool gen1Active)
        {
            WorldState s = M3Fixture.New(3);
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);
            EntityId lid1 = M3Fixture.Grant(s, 0, 1, 1, 1, 1_000_000);
            if (!gen1Active)
            {
                int i = LicenseRules.IndexOf(s, lid1);
                License l = s.Licenses[i];
                l.Status = LicenseStatus.Revoked;
                l.Holder = EntityId.None;          // LicenseRevocation.Revoke と同じ
                s.Licenses[i] = l;
            }
            long half = NetworkPhysics.CoverageDenominatorRaw(0) / 4;
            M3Fixture.SetEquip(s, 0, 0, 0, half, half);
            M3Fixture.SetEquip(s, 0, 0, 1, half, half);
            s.GenPerf[0] = Fx.One; s.GenPerf[1] = Fx.One;
            s.CurrentGen = 1;
            return s;
        }

        private static (long Cov, long Cap) AfterT5(WorldState s)
        {
            Tick.T5_EquipmentGenerations(new TickCtx { S = s, Buf = new Carrier.Core.Ledger.LedgerBuffer(), Ev = new Carrier.Core.Commands.EventBuffer() });
            return (s.Cov[WorldState.IdxCM(0, 0)].Raw, QualityIndex.Capacity(s, 0, 0));
        }

        [Fact]
        public void RevokedGeneration_StationsAreNotCounted_OtherGenerationStays()
        {
            var (covBoth, capBoth) = AfterT5(GenWorld(true));
            var (covRevoked, capRevoked) = AfterT5(GenWorld(false));
            long half = NetworkPhysics.CoverageDenominatorRaw(0) / 4;
            _o.WriteLine($"[k94 件2] 被覆 両方={covBoth} 剥奪後={covRevoked}（世代 0 だけ={NetworkPhysics.Coverage(half, 0).Raw}）・容量 {capBoth} → {capRevoked}");
            Assert.Equal(NetworkPhysics.Coverage(half * 2, 0).Raw, covBoth);
            Assert.Equal(NetworkPhysics.Coverage(half, 0).Raw, covRevoked);
            Assert.True(capRevoked > 0 && capRevoked < capBoth);
        }

        [Fact]
        public void RevokedGeneration_GenMixAndNationalCoverageFromGenIgnoreIt()
        {
            WorldState s = GenWorld(false);
            AfterT5(s);
            Assert.Equal(0, LicenseRules.StationsRawFromGen(s, 0, 0, 1));
            Assert.True(LicenseRules.StationsRawFromGen(s, 0, 0, 0) > 0);
        }

        [Fact]
        public void CompanyWithNoActiveLicense_KeepsItsStationsCounted_Lic10c()
        {
            WorldState s = GenWorld(true);
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i]; l.Status = LicenseStatus.Returned; l.Holder = EntityId.None; s.Licenses[i] = l;
            }
            long half = NetworkPhysics.CoverageDenominatorRaw(0) / 4;
            var (cov, _) = AfterT5(s);
            Assert.Equal(NetworkPhysics.Coverage(half * 2, 0).Raw, cov);
        }

        // ── 3. 第 4→3 の是正で更新の時計を戻さない ─────────────────────────────

        [Fact]
        public void Regression4To3_KeepsTheEntryClock_SoCureDoesNotExtendTheRenewalBlock()
        {
            WorldState s = M3Fixture.New();
            EntityId lid = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(90), TargetCov = Fx.One, Met = true } };
            lic.SanctionStep = 4; lic.CurrentSanctionStep = 4;
            lic.SanctionEnteredTick = new TickIndex(100);
            lic.Violations = 4; lic.ViolationsAtStep4Entry = 4;
            s.Licenses[li] = lic;
            var (buf, ev) = M3Fixture.Buffers();

            s.Tick = new TickIndex(105);
            SanctionLadder.Step(s, li, P, buf, ev);
            License f = s.Licenses[li];
            Assert.Equal(3, f.CurrentSanctionStep);
            Assert.Equal(1, M3Fixture.CountEvents<LawEvent.SanctionStepRegressed>(ev));
            _o.WriteLine($"[k94 件3] 後退後の入段の時計={f.SanctionEnteredTick.Value}（第 4 段に入ったのは 100）");
            Assert.Equal(100, f.SanctionEnteredTick.Value);

            // 是正しないまま居続けた場合の更新の禁止は 100 + 16 まで。是正してもそれより延びない
            s.Tick = new TickIndex(116);
            Assert.False(LicenseFees.HasSanctionAtLeastStepWithin(s, in f, LawParams.RenewalSanctionBlockingStep, LawParams.RenewalSanctionLookback));
        }
    }
}

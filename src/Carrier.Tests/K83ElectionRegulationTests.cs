using System;
using System.Linq;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>k83: 得票率の見込み（PL-5）・裁定の対象の免許（regulation.md §4.2.3）・更新の段の下限（LIC-8）。</summary>
    public sealed class K83ElectionRegulationTests
    {
        private static readonly LawParams P = M3Fixture.P();

        // ① 選挙の前の画面の見込みと、選挙の tick の公開が同じ式・同じ入力を通る。
        [Fact]
        public void PollNow_EqualsPublishedPollAtElectionTick()
        {
            WorldState s = M3Fixture.New(11);
            s.Tick = new TickIndex(19);
            s.Opinion[OpinionIndex.Afford] = new Fx(Fx.OneRaw * 7 / 10);
            s.Opinion[OpinionIndex.BigBiz] = new Fx(Fx.OneRaw * 4 / 10);
            var shares = new Fx[3];
            ElectionEngine.Poll(s, PoliticsStep.Params, shares, new Fx[3]);
            Assert.InRange(shares.Sum(v => v.Raw), Fx.OneRaw - 3, Fx.OneRaw + 3);

            var x = new TickCtx { S = s, Ev = new Carrier.Core.Commands.EventBuffer() };
            PoliticsStep.Election(x, PoliticsStep.Params);
            var poll = x.Ev.Items.OfType<PollPublished>().Single();
            Assert.Equal(shares[0].Raw, poll.VoteLib.Raw);
            Assert.Equal(shares[1].Raw, poll.VoteSoc.Raw);
            Assert.Equal(shares[2].Raw, poll.VoteInd.Raw);
        }

        // ⑤ 審理が免許の義務で開いたとき、処分は未達を持つ免許に付く（Id 最小の達成済みの免許ではない）。
        private static (WorldState S, int Old, int Overdue) TwoLicenses(int slot)
        {
            WorldState s = M3Fixture.New(7);
            s.Tick = new TickIndex(slot);
            s.Opinion[OpinionIndex.Afford] = Fx.One;
            s.Opinion[OpinionIndex.BigBiz] = Fx.One;
            M3Fixture.Grant(s, 0, 0, 0, 1, 1_000_000);   // 創業の免許（Id 最小・達成済み）
            M3Fixture.Grant(s, 0, 1, 1, 1, 1_000_000);   // 競りで取った免許（未達）
            License a = s.Licenses[0];
            a.Milestones = new[] { new Milestone { Deadline = new TickIndex(8), TargetCov = Fx.One, Met = true } };
            s.Licenses[0] = a;
            License b = s.Licenses[1];
            b.Milestones = new[] { new Milestone { Deadline = new TickIndex(8), TargetCov = Fx.One, Met = false } };
            s.Licenses[1] = b;
            Assert.True(s.Licenses[0].Id.Value < s.Licenses[1].Id.Value);
            return (s, 0, 1);
        }

        private static int SlotWith(RulingOutcome want)
        {
            for (int slot = 20; slot < 5000; slot++)
            {
                WorldState s = TwoLicenses(slot).S;
                long a = RulingEngine.ARulingPpm(s, P, 0);
                long c1 = RulingEngine.C1Ppm(a), c2 = RulingEngine.C2Ppm(c1, a), c3 = RulingEngine.C3Ppm(c2);
                if (RulingEngine.Branch(RulingEngine.UPpm(s, new TickIndex(slot)), c1, c2, c3) == want) return slot;
            }
            throw new InvalidOperationException("スロットが見つからない");
        }

        private static void Resolve(WorldState s, int slot, RulingKind kind)
        {
            s.RulingActive.Add(new RulingCase { Id = new EntityId(990_000 + slot), SlotTick = new TickIndex(slot), Kind = kind });
            var (buf, ev) = M3Fixture.Buffers();
            RulingEngine.ResolveDue(s, P, 0, buf, ev);
        }

        [Fact]
        public void TierRaised_FromSpectrumRuling_LandsOnTheOverdueLicense()
        {
            int slot = SlotWith(RulingOutcome.ObligationTierRaised);
            var (s, old, overdue) = TwoLicenses(slot);
            Resolve(s, slot, RulingKind.Spectrum);
            Assert.Equal(1, s.Licenses[old].Tier);
            Assert.Equal(2, s.Licenses[overdue].Tier);
        }

        [Fact]
        public void TierRaised_FromOtherKind_StillLandsOnTheLowestIdLicense()
        {
            int slot = SlotWith(RulingOutcome.ObligationTierRaised);
            var (s, old, overdue) = TwoLicenses(slot);
            Resolve(s, slot, RulingKind.Tariff);
            Assert.Equal(2, s.Licenses[old].Tier);
            Assert.Equal(1, s.Licenses[overdue].Tier);
        }

        [Fact]
        public void TierRaised_SpectrumRulingWithNothingOverdueAnymore_FallsBackToLowestId()
        {
            int slot = SlotWith(RulingOutcome.ObligationTierRaised);
            var (s, old, overdue) = TwoLicenses(slot);
            License b = s.Licenses[overdue];
            b.Milestones[0].Met = true;   // 確定までに達成した
            s.Licenses[overdue] = b;
            Resolve(s, slot, RulingKind.Spectrum);
            Assert.Equal(2, s.Licenses[old].Tier);
            Assert.Equal(1, s.Licenses[overdue].Tier);
        }

        // ⑤ 更新は加重で上がった段（と前の政権の段）を、今の政権の tier_cov が低くても下げない。
        [Fact]
        public void Renewal_KeepsTheRaisedTier_WhenRegimeTierCovIsLower()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.LIB;
            Assert.Equal(0, P.TierCovOf(Regime.LIB));
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 2, 1_000_000);
            License lic = s.Licenses[0];
            for (int k = 0; k < lic.Milestones.Length; k++) lic.Milestones[k].Met = true;
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(38);
            var (buf, ev) = M3Fixture.Buffers();
            Assert.True(LicenseFees.Renew(s, id, new Money(1_000_000), P, false, buf, ev));
            Assert.Equal(2, s.Licenses[0].Tier);
        }

        [Fact]
        public void Renewal_RaisesTierToTheRegimeTierCov_WhenHigher()
        {
            WorldState s = M3Fixture.New();
            s.Regime = Regime.IND;
            Assert.Equal(2, P.TierCovOf(Regime.IND));
            EntityId id = M3Fixture.Grant(s, 0, 0, 0, 0, 1_000_000);
            License lic = s.Licenses[0];
            for (int k = 0; k < lic.Milestones.Length; k++) lic.Milestones[k].Met = true;
            s.Licenses[0] = lic;
            s.Tick = new TickIndex(38);
            var (buf, ev) = M3Fixture.Buffers();
            Assert.True(LicenseFees.Renew(s, id, new Money(1_000_000), P, false, buf, ev));
            Assert.Equal(2, s.Licenses[0].Tier);
        }
    }
}

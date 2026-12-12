using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>政治・法の仕様と実装の食い違いの直し（タスク 20261116-f68e427a の #5・#29・#32）。</summary>
    public sealed class F68PoliticsLawGapTests
    {
        // #5: REG-13 条件 4 は「直近 8 ティックの発覚」。一度の発覚で以後ずっと開催されない
        [Fact]
        public void RulingCondition4_ExposureCountsOnlyWhileComplianceFlagIsUp()
        {
            WorldState s = M3Fixture.New(20260828);
            LawParams p = M3Fixture.P();
            s.Tick = new TickIndex(50);
            Assert.False(RulingEngine.OpenConditionMet(s, p));

            s.LobbyCampaigns.Add(new LobbyCampaign { Exposed = true });
            s.ComplianceFlagUntil = new TickIndex(50 + 8);
            Assert.True(RulingEngine.OpenConditionMet(s, p));

            s.Tick = new TickIndex(50 + 8);
            Assert.False(RulingEngine.OpenConditionMet(s, p));
        }

        // #29: 裁定の課徴金でも SCANDAL +0.15（elections-and-opinion.md:87）。課徴金の事象と SCANDAL の事象は同じ数
        [Fact]
        public void EveryFine_IncludingRulingFines_RaisesScandal()
        {
            int rulingFines = 0;
            for (long seed = 1; seed <= 40 && rulingFines == 0; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                for (int i = 0; i < 41; i++)
                {
                    var r = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>());
                    int fines = r.Events.Count(e => e is LawEvent.FineImposed);
                    int scandals = r.Events.Count(e => e is LawEvent.ScandalRaised);
                    Assert.Equal(fines, scandals);
                    rulingFines += r.Events.Count(e => e is LawEvent.RulingResolved rr && rr.Outcome == RulingOutcome.Fine);
                    s = r.Next;
                }
            }
            Assert.True(rulingFines > 0, "裁定の課徴金が 1 件も出ず、確かめていない");
        }

        // #32: AT-17b が止めるのは同じエポックで別の会社への申請だけ。同じ会社への再申請は通る（AT-17 で同じ u）
        [Fact]
        public void AT17b_SameTargetRefilingIsAllowed_OtherTargetIsNot()
        {
            WorldState s = M3Fixture.New(1);
            M3Fixture.GrantAll(s);
            for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetCovAll(s, c, 5_000);
            for (int m = 0; m < Dim.Markets; m++)
                for (int c = 0; c < Dim.Companies; c++) M3Fixture.SetSubs(s, c, m, 1_000);
            for (int c = 1; c <= 3; c++) s.PHat[c] = new Money(10);
            var (buf, ev) = M3Fixture.Buffers();
            EntityId me = M3Fixture.Id(s, 0), t1 = M3Fixture.Id(s, 1), t2 = M3Fixture.Id(s, 2);

            Assert.Equal(MergerFilingRejection.None, Antitrust.File(s, me, t1, 10, M3Fixture.P(), buf, ev));
            Assert.Equal(MergerFilingRejection.OnePerEpoch, Antitrust.File(s, me, t1, 10, M3Fixture.P(), buf, ev));   // 審査中は二重に受けない
            MergerCase mc = s.MergerPending[0]; mc.State = MergerState.Withdrawn; s.MergerPending[0] = mc;
            Assert.Equal(MergerFilingRejection.None, Antitrust.File(s, me, t1, 10, M3Fixture.P(), buf, ev));
            Assert.Equal(MergerFilingRejection.OnePerEpoch, Antitrust.File(s, me, t2, 10, M3Fixture.P(), buf, ev));
        }
    }
}

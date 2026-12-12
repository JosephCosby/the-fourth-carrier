using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;
using static Carrier.Tests.PresidentFixture;

namespace Carrier.Tests
{
    // 政権待ち（elections-and-opinion.md §3.9 PL-13〜15・ringi-spec §4.2 の保留の表）
    public class RegimeWaitTests
    {

        private static RegimeWaitRecord Mark(WorldState s, long e0, long e1, long e2, int electionAhead = 2) => new RegimeWaitRecord
        {
            SeriesId = s.Governance.Proposals[0].SeriesId, ProposalId = s.Governance.Proposals[0].Id, MarkTick = s.Tick.Value, ElectionTick = s.Tick.Value + electionAhead, Regime0 = (int)Regime.LIB, E0 = e0, E1 = e1, E2 = e2,
        };

        private static WorldState Marked(long e0 = 1000, long e1 = 100, long e2 = 1000, int electionAhead = 2)
        {
            WorldState s = Create(0);
            s.Regime = Regime.LIB;
            s.Governance.RegimeWaits.Add(Mark(s, e0, e1, e2, electionAhead));
            return s;
        }

        // ---- PL-14: 選挙の後に回す ----
        [Fact]
        public void Hold_ForRegimeWait_NeedsNoReturnCount_DoesNotLowerMoraleOrReserve_AndOnlyMarkedProposals()
        {
            WorldState s = Marked();
            int morale = s.Governance.Departments[0].Morale;
            // 印があれば差し戻しの回数が 0 でも回せる。通常の保留は 3 回の後だけのまま
            Assert.Equal(DecisionOutcome.BelowReturnLimit, ProposalDecisionService.HoldAfterReturnLimit(s, Request(), false));
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.HoldForRegimeWait(s, Request()));
            GovernanceState g = s.Governance;
            Assert.Equal(morale, g.Departments[0].Morale);
            Assert.Empty(g.Reservations);
            Assert.Equal(ProposalStatus.Returned, g.Proposals[0].Status);
            Assert.Equal(ProposalDecisionKind.Held, g.DecisionStates.Single().Kind);
            Assert.Equal((RegimeWait.PhaseWaiting, s.Tick.Value), (g.RegimeWaits[0].Phase, g.RegimeWaits[0].HoldTick));
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));
            // 回した後はもう選べない
            Assert.False(RegimeWait.CanWait(s, g.Proposals[0]));

            // 印の無い稟議・選挙の確定のティックを過ぎた印は選べない
            WorldState none = Create(0);
            Assert.Equal(DecisionOutcome.InvalidRequest, ProposalDecisionService.HoldForRegimeWait(none, Request()));
            WorldState late = Marked(electionAhead: -1);
            Assert.Equal(DecisionOutcome.InvalidRequest, ProposalDecisionService.HoldForRegimeWait(late, Request()));
        }

        [Fact]
        public void Resume_WaitsUntilTheQuarterAfterTheElection_ThenShiftsTheForecastToTheResultRegime()
        {
            WorldState s = Marked(e0: 1000, e1: 100, e2: 1000, electionAhead: 2);   // 選挙の確定は tick 7・回すのは tick 5
            s.Governance.Proposals[0].Forecast.CashFlowDelta = new Money(900);
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.HoldForRegimeWait(s, Request()));
            // 翌期（tick 6）・選挙の確定の期（tick 7）は再開しない
            s.Tick = new TickIndex(6);
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));
            s.Tick = new TickIndex(7);
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));
            Assert.Single(s.Governance.Proposals);
            // 選挙の確定の翌期（tick 8）に再開する。結果の政権は SOC
            s.Tick = new TickIndex(8);
            s.Regime = Regime.SOC;
            Assert.Equal(1, ProposalDecisionService.ResumeHeldProposals(s));
            GovernanceState g = s.Governance;
            ProposalState np = g.Proposals[1];
            Assert.Equal((1, 2, ProposalStatus.Consulted), (np.SeriesId, np.Version, np.Status));
            // 見込みの営業 CF は結果の政権の E_r に替わる（E_r* − E_r0 = −900 だけ動く・束と期限は据え置き）
            Assert.Equal(0, np.Forecast.CashFlowDelta.Raw);
            Assert.Equal(g.Proposals[0].DueTick, np.DueTick);
            RegimeWaitRecord r = g.RegimeWaits.Single();
            Assert.Equal((RegimeWait.PhaseSettled, (int)Regime.SOC, 1, np.Id), (r.Phase, r.ResultRegime, r.Resumed, r.ProposalId));
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));   // 2 回目は再開しない
            Assert.Equal(2, g.Proposals.Count);
            // 画面が読む見込みは結果の政権の E_r
            Assert.Equal(100, RegimeWait.DisplayedEffect(r, out Regime shown));
            Assert.Equal(Regime.SOC, shown);
        }

        [Fact]
        public void Resume_ClosesAnExpiredWait_ButStillReturnsTheVerdict()
        {
            WorldState s = Marked();
            s.Governance.Proposals[0].DueTick = new TickIndex(7);
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.HoldForRegimeWait(s, Request()));
            s.Tick = new TickIndex(8);
            s.Regime = Regime.SOC;
            var expired = new List<int>();
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s, expired));
            Assert.Single(expired);
            RegimeWaitReturn ret = RegimeWait.Returns(s).Single();
            Assert.True(ret.Expired);
            Assert.Equal(RegimeWait.VerdictCorrect, ret.Verdict);
        }

        // ---- PL-15: 判定の 3 通り ----
        [Theory]
        [InlineData(Regime.SOC, RegimeWait.VerdictCorrect)]   // E_r* = 100 < E_r0 − D（D = 1000 × 3 ÷ 4 = 750・1000 − 750 = 250）
        [InlineData(Regime.LIB, RegimeWait.VerdictLoss)]      // E_r* = 1000 ≥ E_r0
        [InlineData(Regime.IND, RegimeWait.VerdictSame)]      // E_r* = 800 は 250 以上 1000 未満
        public void Settle_JudgesCorrectLossOrSame_FromTheResultRegimeOnly(Regime result, int verdict)
        {
            WorldState s = Marked(e0: 1000, e1: 100, e2: 800, electionAhead: 2);
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.HoldForRegimeWait(s, Request()));
            s.Regime = result;
            s.Tick = new TickIndex(8);   // 遅れた期数 = 8 − 5 = 3
            RegimeWait.Settle(s);
            RegimeWait.Settle(s);        // 何度呼んでも同じ
            RegimeWaitReturn ret = RegimeWait.Returns(s).Single();
            Assert.Equal(7, ret.ElectionTick);
            Assert.Single(RegimeWait.Returns(s, 7));
            Assert.Empty(RegimeWait.Returns(s, 17));
            Assert.Equal(verdict, ret.Verdict);
            Assert.Equal((Regime.LIB, result, 1000L, 750L, 3), (ret.Before, ret.Result, ret.EffectBefore, ret.WaitCost, ret.DelayPeriods));
            Assert.Equal(s.Governance.RegimeWaits[0].EffectOf((int)result), ret.EffectResult);
        }

        [Fact]
        public void Settle_DoesNothingBeforeTheElectionTickIsPassed_AndForUnheldMarks()
        {
            WorldState s = Marked();
            s.Tick = new TickIndex(9);
            RegimeWait.Settle(s);
            Assert.Empty(RegimeWait.Returns(s));
            Assert.Equal(RegimeWait.PhaseMarked, s.Governance.RegimeWaits[0].Phase);
            WorldState h = Marked();
            ProposalDecisionService.HoldForRegimeWait(h, Request());
            h.Tick = new TickIndex(7);
            RegimeWait.Settle(h);
            Assert.Empty(RegimeWait.Returns(h));
        }

        [Fact]
        public void ExpectedShortfall_WeighsTheDropsByTheCurrentVoteShares()
        {
            WorldState s = Marked(e0: 1000, e1: 100, e2: 1000);
            RegimeWaitRecord r = s.Governance.RegimeWaits[0];
            long shortfall = RegimeWait.ExpectedShortfall(s, r);
            Fx[] v = RegimeWait.Shares(s);
            long expected = (long)((System.Int128)v[(int)Regime.SOC].Raw * 900 / Fx.OneRaw);
            Assert.Equal(expected, shortfall);
            Assert.Equal(750, RegimeWait.WaitCost(r, RegimeWait.DelayIfHeldNow(s, r)));   // 遅れる期数 3 → 1000 × 3 ÷ 4
        }

        // ---- 保存（#153・版 48） ----
        [Fact]
        public void Save_RoundTripsTheRecords_AndAnOldVersionSaveReadsAsEmpty()
        {
            WorldState s = Marked(e0: 1234, e1: -56, e2: 789);
            ProposalDecisionService.HoldForRegimeWait(s, Request());
            s.Tick = new TickIndex(8);
            s.Regime = Regime.SOC;
            RegimeWait.Settle(s);
            RegimeWaitRecord before = s.Governance.RegimeWaits.Single();
            SaveFile.DecodeResult res = SaveFile.Decode(SaveFile.Encode(s));
            Assert.True(res.ChecksumOk && res.Error is null);
            Assert.Equal(before, res.State!.Governance.RegimeWaits.Single());
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(res.State!));

            // 空のときは書かず、版 47 のセーブは空のリストで読む
            WorldState empty = WorldState.CreateMinimal(1);
            byte[] v47 = Rewrite(SaveFile.Encode(empty), 47);
            SaveFile.DecodeResult old = SaveFile.Decode(v47);
            Assert.True(old.ChecksumOk && old.Error is null, old.Error);
            Assert.Equal(47, old.FileSchemaVersion);
            Assert.Empty(old.State!.Governance.RegimeWaits);
        }

        private static byte[] Rewrite(byte[] encoded, int version)
        {
            byte[] copy = (byte[])encoded.Clone();
            BitConverter.GetBytes(version).CopyTo(copy, 6);
            var mac = (byte[])typeof(SaveFile).GetMethod("ComputeMac", BindingFlags.NonPublic | BindingFlags.Static)!.Invoke(null, new object[] { copy })!;
            Buffer.BlockCopy(mac, 0, copy, 38, 32);
            return copy;
        }

        // ---- PL-13: 印（創業の世界で選挙の 3〜1 期前に起案する） ----
        private static WorldState FoundingAt(long seed, int tick)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            while (s.Tick.Value < tick) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            return s;
        }

        private static long Revenue4(WorldState s)
        {
            long sum = 0;
            for (int k = 1; k <= ProposalEstimator.Horizon; k++) sum += Sr.Read(s, Sr.C7_Revenue, k);
            return sum;
        }

        private static long Spread(RegimeWaitRecord r) => Math.Max(r.E0, Math.Max(r.E1, r.E2)) - Math.Min(r.E0, Math.Min(r.E1, r.E2));

        [Fact]
        public void Mark_OnlyThreeToOneQuartersBeforeTheElection_AtMostTwoPerElection_AtOrAboveTheThreshold()
        {
            // 最初の選挙の確定は tick 19。4 期前・当期（距離 0）は印を付けない
            Assert.Empty(FoundingAt(1, 15).Governance.RegimeWaits);
            Assert.Empty(FoundingAt(1, 19).Governance.RegimeWaits);
            Assert.Empty(FoundingAt(1, 20).Governance.RegimeWaits);

            // 3 期前（tick 16）・2 期前（17）・1 期前（18）と続けて起案し、1 回の選挙で 2 件までにとどまる
            WorldState s = FoundingAt(1, 16);
            var all = new List<RegimeWaitRecord>(s.Governance.RegimeWaits);
            long revenue = Revenue4(s);
            foreach (RegimeWaitRecord r in s.Governance.RegimeWaits)
                Assert.True(Spread(r) * 10_000 >= revenue * GovernanceConstants.RegimeWaitThresholdBp, "差が閾値未満の印");
            for (int t = 17; t <= 18; t++)
            {
                s = Tick.Run(s, Array.Empty<ICommand>()).Next;
                GovernanceFlow.OpenPeriod(s);
                revenue = Revenue4(s);
                foreach (RegimeWaitRecord r in s.Governance.RegimeWaits)
                    if (r.MarkTick == t) Assert.True(Spread(r) * 10_000 >= revenue * GovernanceConstants.RegimeWaitThresholdBp);
            }

            Assert.InRange(s.Governance.RegimeWaits.Count, 1, GovernanceConstants.RegimeWaitMaxMarks);
            Assert.All(s.Governance.RegimeWaits, r => Assert.Equal(19, r.ElectionTick));
            Assert.All(s.Governance.RegimeWaits, r => Assert.Equal((int)s.Regime, r.Regime0));
            // 印は起案した稟議の系列に付く
            Assert.All(s.Governance.RegimeWaits, r => Assert.Contains(s.Governance.Proposals, p => p.SeriesId == r.SeriesId));
            Assert.True(all.Count <= GovernanceConstants.RegimeWaitMaxMarks);
        }

        // 1 回の選挙で 2 件まで: 同じ選挙の印が先に 2 件あれば増えず、1 件なら 1 件だけ増える（tick 16 は何も置かなければ印が付く世界）
        [Theory]
        [InlineData(2, 2)]
        [InlineData(1, 2)]
        public void Mark_CountsMarksAlreadyOnTheSameElection_TowardTheCapOfTwo(int existing, int expectedTotal)
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            while (s.Tick.Value < 16) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            for (int i = 0; i < existing; i++) s.Governance.RegimeWaits.Add(new RegimeWaitRecord { SeriesId = 9000 + i, ProposalId = 9000 + i, MarkTick = 15, ElectionTick = 19, Regime0 = (int)s.Regime });
            GovernanceFlow.OpenPeriod(s);
            Assert.Equal(expectedTotal, s.Governance.RegimeWaits.Count);
            Assert.Equal(existing, s.Governance.RegimeWaits.Count(r => r.SeriesId >= 9000));
        }

        [Fact]
        public void Mark_IsNotAttachedInAShowcaseTerm_WhereThereIsNoElection()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            while (s.Tick.Value < 16) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            s.ShowcaseTerm = new ShowcaseTermState();
            GovernanceFlow.OpenPeriod(s);
            Assert.Empty(s.Governance.RegimeWaits);
        }
    }
}

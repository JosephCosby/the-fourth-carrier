using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    // 却下した稟議と同じ鍵（部署×型×地域×客層×起因）の案は、却下の翌期から 4 期は起案されず、5 期目から戻る（ringi-spec §4.1・20261114-e6c35f3a k1）
    public sealed class RejectionSuppressionTests
    {
        private static (int, ProposalKind, int, int, int) Key(ProposalSeriesKey k) => (k.DepartmentId, k.Kind, k.RegionId, k.SegmentId, k.CauseId);

        private static HashSet<(int, ProposalKind, int, int, int)> KeysOf(WorldState s, IEnumerable<ProposalState> ps)
        {
            var series = new HashSet<int>(ps.Select(p => p.SeriesId));
            return new HashSet<(int, ProposalKind, int, int, int)>(s.Governance.SeriesKeys.Where(k => series.Contains(k.SeriesId)).Select(Key));
        }

        [Fact]
        public void RejectedKeys_AreNotDraftedForFourQuarters()
        {
            WorldState s = GovernanceScenario.Start(2);
            List<ProposalState> open = GovernanceScenario.Open(s);
            Assert.NotEmpty(open);
            foreach (ProposalState p in open) Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Rejected));
            var rejected = KeysOf(s, s.Governance.Proposals.Where(p => p.Status == ProposalStatus.Rejected));
            Assert.NotEmpty(rejected);
            int q = s.Tick.Value;
            bool back = false;
            for (int k = 1; k <= 6; k++)
            {
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                var drafted = KeysOf(s, GovernanceScenario.NewThisPeriod(s));
                if (s.Tick.Value <= q + 4) Assert.DoesNotContain(drafted, x => rejected.Contains(x) && Need(s, x) < 20 + NeedAtRejection(s, x));
                else back |= drafted.Overlaps(rejected);
                foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            }

            Assert.True(back, "抑止が明けても却下した鍵の案が 1 件も戻らない");
        }

        // 抑止の期間に同じ鍵が出たら、それは必要度が却下の時より 20 以上上がったときだけ
        private static int Need(WorldState s, (int, ProposalKind, int, int, int) key) => s.Governance.SeriesKeys.Where(k => Key(k).Equals(key) && GovernanceScenario.NewThisPeriod(s).Exists(p => p.SeriesId == k.SeriesId)).Select(k => k.Need).DefaultIfEmpty(0).Max();
        private static int NeedAtRejection(WorldState s, (int, ProposalKind, int, int, int) key) => s.Governance.RejectionSuppressions.Where(r => s.Governance.SeriesKeys.Exists(k => k.SeriesId == r.SeriesId && Key(k).Equals(key))).Select(r => r.NeedAtRejection).DefaultIfEmpty(0).Max();

        // 却下の後に会議で確定した方針の札が型に当たれば、4 期を待たずに出直す（方針変更での解除）
        [Fact]
        public void PolicyConfirmedAfterRejection_LiftsTheSuppression()
        {
            WorldState s = GovernanceScenario.Start(2);
            foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Rejected);
            var rejected = KeysOf(s, s.Governance.Proposals.Where(p => p.Status == ProposalStatus.Rejected));
            int id = 1000;
            foreach (ProposalKind kind in rejected.Select(x => x.Item2).Distinct())
                s.Governance.Meeting.ConfirmedPolicies.Add(new PolicyCard { Id = id++, PolicyKind = (int)kind, RegionId = -1, Strength = 1, EffectiveTick = new TickIndex(s.Tick.Value + 1), ExpiresTick = new TickIndex(s.Tick.Value + 8) });
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            Assert.True(KeysOf(s, GovernanceScenario.NewThisPeriod(s)).Overlaps(rejected), "方針の札が確定しても却下した鍵の案が戻らない");
        }

        // 束（地域だけ違う似た案）を却下したら、先頭以外の地域も同じく 4 期出ない。鍵の表でなく稟議の命令の地域で確かめる
        [Fact]
        public void RejectedBundle_SuppressesEveryRegionOfTheBundle()
        {
            for (int seed = 1; seed <= 8; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                for (int period = 0; period < 3; period++)
                {
                    ProposalState? bundle = GovernanceScenario.Open(s).Find(p => ProposalGenerator.BundleRegions(p).Count > 1);
                    if (bundle == null)
                    {
                        foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
                        s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                        continue;
                    }

                    var regions = ProposalGenerator.BundleRegions(bundle);
                    Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, bundle, ProposalDecisionKind.Rejected));
                    foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
                    int q = s.Tick.Value;
                    while (s.Tick.Value < q + 4)
                    {
                        s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                        // 出てよいのは必要度が却下の時より 20 以上上がった案だけ
                        int needAtRejection = s.Governance.RejectionSuppressions.Find(r => r.SeriesId == bundle.SeriesId).NeedAtRejection;
                        Assert.DoesNotContain(GovernanceScenario.NewThisPeriod(s), p => p.Kind == bundle.Kind && p.LeadDepartmentId == bundle.LeadDepartmentId && p.SegmentId == bundle.SegmentId && ProposalGenerator.BundleRegions(p).Exists(regions.Contains) && s.Governance.SeriesKeys.Find(k => k.SeriesId == p.SeriesId).Need < needAtRejection + 20);
                        foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
                    }

                    return;
                }
            }

            Assert.Fail("8 シード × 3 期で束の稟議が 1 件も出ない");
        }

        [Fact]
        public void RejectedLiquidityDefense_ComesBackWhenCashWorsensByTwentyPoints()
        {
            WorldState s = GovernanceScenario.Start(4, false);
            long safe = AuctionBidding.CashOpexPerTick(s, 0).Raw * GovernanceConstants.SafeCashQuarters;
            GovernanceScenario.SetCashByRepaying(s, safe / 2);
            GovernanceFlow.OpenPeriod(s);
            ProposalState? liquidity = GovernanceScenario.Open(s).Find(p => p.Kind == ProposalKind.LiquidityDefense);
            Assert.NotNull(liquidity);
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, liquidity!, ProposalDecisionKind.Rejected));
            int needAtRejection = Assert.Single(s.Governance.RejectionSuppressions, r => r.SeriesId == liquidity!.SeriesId).NeedAtRejection;
            Assert.InRange(needAtRejection, 1, 79);

            // 次の期: 必要度が同じ程度なら出ない
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
            safe = AuctionBidding.CashOpexPerTick(s, 0).Raw * GovernanceConstants.SafeCashQuarters;
            long same = safe - safe * needAtRejection / 100;
            if (s.Cash[0].Raw > same) GovernanceScenario.SetCashByRepaying(s, same);
            GovernanceFlow.OpenPeriod(s);
            Assert.DoesNotContain(GovernanceScenario.NewThisPeriod(s), p => p.Kind == ProposalKind.LiquidityDefense);

            // その次の期: 現金が安全資金の 1 割まで落ちると必要度が 20 以上上がり、4 期を待たずに出直す
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
            safe = AuctionBidding.CashOpexPerTick(s, 0).Raw * GovernanceConstants.SafeCashQuarters;
            GovernanceScenario.SetCash(s, safe / 10);
            GovernanceFlow.OpenPeriod(s);
            Assert.Contains(GovernanceScenario.NewThisPeriod(s), p => p.Kind == ProposalKind.LiquidityDefense);
        }
    }
}

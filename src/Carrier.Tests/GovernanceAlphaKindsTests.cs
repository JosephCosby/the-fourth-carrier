using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class GovernanceAlphaKindsTests
    {
        internal static WorldState Opened(int seed, bool allWork)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            var none = Array.Empty<ICommand>();
            for (int t = 0; t < 4; t++) s = Tick.Run(s, none).Next;
            GovernanceBootstrap.RefreshBudgetGuides(s);
            if (allWork)
            {
                for (int i = 0; i < s.Governance.Departments.Count; i++)
                {
                    DepartmentState d = s.Governance.Departments[i];
                    d.ProposalWorkPoints = 1800 * 40;
                    s.Governance.Departments[i] = d;
                }
            }
            return s;
        }

        [Fact]
        public void AlphaKinds_AreGeneratedWithExpectedCommands()
        {
            var kinds = new Dictionary<ProposalKind, int[]>
            {
                { ProposalKind.LowPriceService, new[] { 3, 4 } },
                { ProposalKind.ValueUpgrade, new[] { 3, 1 } },
                { ProposalKind.CompetitorCounter, new[] { 3, 4 } },
                { ProposalKind.OutOfCoverageExpansion, new[] { 1, 4 } },
                { ProposalKind.ChurnPrevention, new[] { 3, 1 } },
            };
            var seen = new HashSet<ProposalKind>();
            // 机に出るかは得点と作業点で決まるので、作業点で切る前の候補（Drafts）で種類と命令の組を見る
            for (int seed = 1; seed <= 12; seed++)
            {
                WorldState s = Opened(seed, true);
                // 安い料金の案は自社が相場より高い市場でだけ出る。AI は最適反応で値上げしていくので（4d0b4fae）、市場 0 の基本の料金だけ自社を 2 倍にして局面を作る（20261119-466982b5）
                int low = WorldState.IdxCMS(0, 0, 0);
                s.P[low] = new Money(s.P[low].Raw * 2);
                foreach (ScoredDraft d in ProposalGenerator.Drafts(s, null))
                {
                    ProposalState p = d.Proposal;
                    seen.Add(p.Kind);
                    int[] expected;
                    if (!kinds.TryGetValue(p.Kind, out expected)) continue;
                    // 歪み（組合せ不良）で広告の無い束になることはあるが、命令は期待の部分集合に収まる。
                    foreach (ProposalAction a in p.Actions) Assert.Contains(a.CommandId, expected);
                    Assert.NotEmpty(p.Actions);
                }
            }
            foreach (ProposalKind k in kinds.Keys) Assert.Contains(k, seen);
        }

        [Fact]
        public void GeneratedBundles_AreAcceptedByTickRun()
        {
            int checkedBundles = 0;
            for (int seed = 1; seed <= 20; seed++)
            {
                WorldState s = Opened(seed, true);
                ProposalGenerator.Generate(s);
                foreach (ProposalState p in s.Governance.Proposals)
                {
                    List<ICommand>? commands;
                    Assert.True(CommandBundleExecutor.TryBuild(p, out commands));
                    TickResult r = Tick.Run(s, commands!);
                    Assert.True(r.Rejected.Count == 0, "seed " + seed + " " + p.Kind + " rejected " + string.Join(",", r.Rejected));
                    checkedBundles++;
                }
            }
            Assert.True(checkedBundles > 50);
        }

        [Fact]
        public void BundleBuilder_FailsAtomically_WhenAnyActionIsUnknown()
        {
            var p = new ProposalState();
            p.Actions.Add(new ProposalAction { Sequence = 0, CommandId = 3, Target0 = 0, Target1 = 0, Amount = new Money(100) });
            p.Actions.Add(new ProposalAction { Sequence = 1, CommandId = 99 });
            var executor = new CommandBundleExecutor();
            Assert.False(executor.TryExecute(WorldState.CreateMinimal(1), p));
            Assert.Empty(executor.Queue);
            p.Actions.RemoveAt(1);
            Assert.True(executor.TryExecute(WorldState.CreateMinimal(1), p));
            Assert.Single(executor.Queue);
            Assert.Equal(ProposalStatus.Drafted, p.Status);
        }

        [Fact]
        public void Estimator_IsPure_Deterministic_AndMatchesDerivedSeedRun()
        {
            WorldState s = Opened(5, true);
            ProposalGenerator.Generate(s);
            ProposalState p = s.Governance.Proposals[0];
            byte[] before = Serializer.ToCanonicalBytes(s);
            ProposalForecast a = ProposalEstimator.Default.EstimateOne(s, p);
            ProposalForecast b = ProposalEstimator.Default.EstimateOne(s, p);
            Assert.Equal(before, Serializer.ToCanonicalBytes(s));
            Assert.Equal(a, b);

            WorldState fork = s.Clone();
            fork.MasterSeed = ProposalEstimator.ForecastSeed(s.MasterSeed);
            List<ICommand>? commands;
            Assert.True(CommandBundleExecutor.TryBuild(p, out commands));
            WorldState with = Tick.Run(fork, commands!).Next;
            WorldState without = Tick.Run(fork, Array.Empty<ICommand>()).Next;
            for (int k = 1; k < ProposalEstimator.Horizon; k++)
            {
                with = Tick.Run(with, Array.Empty<ICommand>()).Next;
                without = Tick.Run(without, Array.Empty<ICommand>()).Next;
            }
            Assert.Equal(Carrier.Core.Economy.BusinessEconomy.Ocf4TickSum(with, 0).Raw - Carrier.Core.Economy.BusinessEconomy.Ocf4TickSum(without, 0).Raw, a.CashFlowDelta.Raw);
            Assert.Equal((with.Cash[0] + with.Undrawn[0]).Raw - (without.Cash[0] + without.Undrawn[0]).Raw, a.FixedCostDelta.Raw);
        }

        [Fact]
        public void Estimator_DoesNotLeakTheRealFuture_SeedIsDerived()
        {
            Assert.NotEqual(5L, ProposalEstimator.ForecastSeed(5));
            Assert.Equal(ProposalEstimator.ForecastSeed(5), ProposalEstimator.ForecastSeed(5));
            Assert.NotEqual(ProposalEstimator.ForecastSeed(5), ProposalEstimator.ForecastSeed(6));
        }

        [Fact]
        public void EveryAdoptedProposal_HasABenefitAndABurden()
        {
            // 歪んだ案（対象誤認・規模過大）は悪案として机に出てよい（PL 裁定 pl-k29 の 1・answer-v5）ので、得の無い案は 1 割まで許す
            int total = 0, noBenefit = 0;
            string first = "";
            var perKind = new Dictionary<ProposalKind, int>();
            for (int seed = 1; seed <= 12; seed++)
            {
                WorldState s = Opened(seed, true);
                ProposalGenerator.Generate(s);
                foreach (ProposalState p in s.Governance.Proposals)
                {
                    ProposalForecast f = ProposalEstimator.Default.EstimateOne(s, p);
                    int favorable = 0, burden = 0;
                    foreach (long v in new[] { f.ShareDeltaBp, f.QualityDelta, f.CashFlowDelta.Raw, f.FixedCostDelta.Raw, f.ProfitMarginDeltaBp })
                    {
                        if (v > 0) favorable++;
                        if (v < 0) burden++;
                    }
                    Assert.True(favorable >= 1 || burden >= 1 || p.Forecast.CurrentQuarterSpend.Raw > 0, p.Kind + " seed " + seed + " 見込みが全部 0");
                    if (favorable == 0 || (burden == 0 && p.Forecast.CurrentQuarterSpend.Raw <= 0))
                    {
                        noBenefit++;
                        if (first.Length == 0) first = p.Kind + " seed " + seed + " " + f.ShareDeltaBp + "/" + f.QualityDelta + "/" + f.CashFlowDelta.Raw + "/" + f.FixedCostDelta.Raw + "/" + f.ProfitMarginDeltaBp;
                    }
                    total++;
                    perKind[p.Kind] = perKind.ContainsKey(p.Kind) ? perKind[p.Kind] + 1 : 1;
                }
            }
            Assert.True(total >= 40);
            Assert.True(noBenefit * 10 <= total, noBenefit + "/" + total + " 例 " + first);
            Assert.True(perKind.Count >= 4);
        }

        // 予測器は採用の前に作業点のある部署の候補全部へ掛かり（PL 裁定 4fa283bc の 2）、見込みは真の予測に起案者の見立て（§2.4 の b の乗率と、6 成分で同じ ε）を掛けた物（answer-v2 の A）
        [Fact]
        public void Estimate_AppliesToDraftsBeforeAdoption_AndShownForecastIsTheDrafterView()
        {
            WorldState before = Opened(3, false);
            WorldState b = before.Clone();
            ProposalGenerator.Generate(b, ProposalEstimator.Default);
            Assert.NotEmpty(b.Governance.Proposals);
            var working = new HashSet<int>();
            foreach (ProposalState p in b.Governance.Proposals) working.Add(p.LeadDepartmentId);
            long revenue = Sr.Read(before, Sr.C7_Revenue, 1);
            int checkedDrafts = 0;
            foreach (ScoredDraft d in ProposalGenerator.Drafts(before, ProposalEstimator.Default))
            {
                if (!working.Contains(d.Proposal.LeadDepartmentId)) continue;
                ProposalForecast truth = ProposalEstimator.Default.EstimateOne(before, d.Proposal);
                ProposalForecast expected = ProposalEstimator.Subjective(d.Proposal.Forecast, truth, d.Bias, d.ErrorPoints, revenue);
                Assert.Equal(expected.ShareDeltaBp, d.Proposal.Forecast.ShareDeltaBp);
                Assert.Equal(expected.ProfitMarginDeltaBp, d.Proposal.Forecast.ProfitMarginDeltaBp);
                Assert.Equal(expected.QualityDelta, d.Proposal.Forecast.QualityDelta);
                Assert.Equal(expected.CashFlowDelta, d.Proposal.Forecast.CashFlowDelta);
                Assert.Equal(expected.CostDelta, d.Proposal.Forecast.CostDelta);
                Assert.Equal(System.Math.Abs(d.ErrorPoints), d.Proposal.Forecast.Width);
                checkedDrafts++;
            }
            Assert.True(checkedDrafts >= 4);
        }

        // ε は会社得点の点で 6 成分に同じだけ足すので、b＝0 なら会社得点はほぼ ε 動く（成分の単位への丸めで ±1 点）
        [Fact]
        public void Subjective_ErrorMovesCompanyScoreByTheErrorPoints()
        {
            var truth = new ProposalForecast { ShareDeltaBp = 40, ProfitMarginDeltaBp = -30, QualityDelta = 2, CostDelta = new Money(1_000_000), CashFlowDelta = new Money(-500_000), MoraleDelta = 1 };
            var revenue = new Money(1_000_000_000);
            int baseScore = ProposalGenerator.CompanyScoreOf(ProposalEstimator.Subjective(truth, truth, 0, 0, revenue.Raw), revenue);
            foreach (int e in new[] { -12, -5, 5, 12 })
            {
                int moved = ProposalGenerator.CompanyScoreOf(ProposalEstimator.Subjective(truth, truth, 0, e, revenue.Raw), revenue) - baseScore;
                Assert.InRange(moved, e - 1, e + 1);
            }
        }

        [Fact]
        public void CapitalRaise_IsProposedOnlyWhenIpoConditionsHold_AndTickRunAcceptsIt()
        {
            WorldState closed = Opened(2, true);
            ProposalGenerator.Generate(closed);
            Assert.DoesNotContain(closed.Governance.Proposals, x => x.Kind == ProposalKind.CapitalRaise);

            WorldState open = Opened(2, true);
            open.Pool = new Money(100_000_000_000_000L);
            for (int i = 0; i < open.PoolHist.Length; i++) open.PoolHist[i] = open.Pool;
            ProposalGenerator.Generate(open);
            ProposalState ipo = open.Governance.Proposals.Find(x => x.Kind == ProposalKind.CapitalRaise);
            Assert.NotNull(ipo);
            List<ICommand>? commands;
            Assert.True(CommandBundleExecutor.TryBuild(ipo, out commands));
            TickResult r = Tick.Run(open, commands!);
            Assert.DoesNotContain(r.Rejected, x => x.Reason == ReasonCode.IpoPoolTooThin);
            Assert.Empty(r.Rejected);
            Assert.True(r.Next.IpoApplyTick.HasValue);

            WorldState blackout = Opened(2, true);
            blackout.Pool = open.Pool;
            for (int i = 0; i < blackout.PoolHist.Length; i++) blackout.PoolHist[i] = blackout.Pool;
            blackout.IpoApplyTick = blackout.Tick;
            ProposalGenerator.Generate(blackout);
            Assert.DoesNotContain(blackout.Governance.Proposals, x => x.Kind == ProposalKind.CapitalRaise);
        }
    }
}

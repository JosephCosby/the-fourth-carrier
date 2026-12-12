using System;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.Rng;
using Xunit;

namespace Carrier.Tests
{
    public class ProposalGeneratorReviewFixTests
    {
        [Fact]
        public void Review1_UnfinishedProposalWithSameKey_IsNotProposedAgainNextTick()
        {
            WorldState state = CreateState(DepartmentKind.SalesPlanning, 20);
            state.MasterSeed = FindSeed(ProposalKind.CoreRegionAcquisition, IsClean);

            ProposalGenerator.Generate(state);
            state.Tick = new TickIndex(2);
            ProposalGenerator.Generate(state);

            Assert.Single(state.Governance.Proposals);
        }

        [Fact]
        public void Review1_DuplicateCongestionSignalsForOneRegion_MakeOneCandidate()
        {
            WorldState state = CreateState(DepartmentKind.Network, 40);
            state.Governance.CustomerSignals.Add(new CustomerSignal { Kind = SignalKind.Congestion, IsKnown = true, RegionId = 0, Weakness = 60 });
            state.Governance.CustomerSignals.Add(new CustomerSignal { Kind = SignalKind.Congestion, IsKnown = true, RegionId = 0, Weakness = 80 });

            ProposalGenerator.Generate(state);

            Assert.Single(state.Governance.Proposals);
        }

        [Fact]
        public void Review2_StandardSize_IsDividedByProposableCount()
        {
            WorldState state = CreateState(DepartmentKind.SalesPlanning, 36);
            state.MasterSeed = FindSeed(ProposalKind.CoreRegionAcquisition, IsClean);

            ProposalGenerator.Generate(state);

            // シェア 0% の必要度 85（answer-v6 の H1）で X＝425,000。設備は X×50%（設備と広告の配分の標準・予測器が無い世界は 50%。PL 裁定 answer-v3 の C'）
            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(212500, proposal.Actions[1].Amount.Raw);
        }

        [Fact]
        public void Review3_Forecast_MatchesFinalActionBundle()
        {
            AssertForecastMatchesActions(CoreState(10000, IsClean));
            AssertForecastMatchesActions(CoreState(10000, IsOversize));
            WorldState liquidity = CreateState(DepartmentKind.Finance, 20);
            liquidity.MasterSeed = FindSeed(ProposalKind.LiquidityDefense, IsClean);
            ProposalGenerator.Generate(liquidity);
            ProposalState proposal = Assert.Single(liquidity.Governance.Proposals);
            AssertForecastMatchesActions(proposal);
            Assert.Equal(0, proposal.Forecast.CapitalLocked.Raw);
        }

        [Fact]
        public void Review4_DistortionKinds_IncludeBadMixAtExpectedRate()
        {
            // 組合せ不良は広告の設定を、どの型も標準＋100bp にする（タスク 20261116-55a8f399 の『あ』・answer-combo の Y1-2）
            int badMix = 0;
            for (int seed = 0; seed < 1000; seed++)
            {
                WorldState state = CreateState(DepartmentKind.SalesPlanning, 20);
                state.MasterSeed = seed;
                ScoredDraft d = ProposalGenerator.Drafts(state, null)[0];
                if (d.DistortionKind == 3) badMix++;
                Assert.True(d.Proposal.Actions[2].RateBp > state.AdBudget[0].Raw);
            }

            Assert.InRange(badMix, 70, 150);
        }

        [Fact]
        public void Review5_OversizeCorePrice_DoublesDiscountNotPrice()
        {
            ProposalState proposal = CoreState(10000, IsOversize);

            // 必要度 85 で値引き 2×(1+4×85/100)＝8%（必要度 100 なら 10%）
            Assert.Equal(9200, proposal.Actions[0].Amount.Raw);
        }

        [Fact]
        public void Review6_LiquidityDefense_SubtractsReservedCashFromUsableCash()
        {
            WorldState state = CreateState(DepartmentKind.Finance, 20);
            state.MasterSeed = FindSeed(ProposalKind.LiquidityDefense, IsClean);
            long safe = AuctionBidding.CashOpexPerTick(state, 0).Raw * GovernanceConstants.SafeCashQuarters;
            Assert.True(safe >= 5);
            long reserved = safe / 5;
            state.Cash[0] = new Money(safe);
            state.Governance.Reservations.Add(new BudgetReservation { ProposalId = 99, Cash = new Money(reserved) });

            ProposalGenerator.Generate(state);

            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            ProposalAction action = Assert.Single(proposal.Actions);
            Assert.Equal(8, action.CommandId);
            Assert.Equal(reserved, action.Amount.Raw);
        }

        // k36: 財務の作業点が 1 件分に届かなくても、安全資金が不足すれば 15 型の借入の案は出る（22 型と同じ必須対応）。
        // 出ないと、現金が安全の水準を割ったまま借入が起案されず、更新料を払えず免許を失って倒産した（seed 25 m）
        [Fact]
        public void LiquidityDefense_IsDraftedEvenWhenFinanceHasNoWorkPoints()
        {
            WorldState state = CreateState(DepartmentKind.Finance, 0);
            state.MasterSeed = FindSeed(ProposalKind.LiquidityDefense, IsClean);
            Assert.True(AuctionBidding.CashOpexPerTick(state, 0).Raw > 0);

            ProposalGenerator.Generate(state);

            Assert.Equal(0, state.Governance.Departments[0].EmployeeCount);
            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(ProposalKind.LiquidityDefense, proposal.Kind);
            Assert.Contains(proposal.Actions, a => a.CommandId == 8 && a.Amount.Raw > 0);
        }

        [Fact]
        public void Review7_AdBudgetDelta_IsThreeThousandPerMillion()
        {
            WorldState core = CreateState(DepartmentKind.SalesPlanning, 20, 100000);
            core.AdBudget[0] = new Money(300);
            core.MasterSeed = FindSeed(ProposalKind.CoreRegionAcquisition, IsClean);
            ProposalGenerator.Generate(core);
            Assert.Equal(427, Assert.Single(core.Governance.Proposals).Actions[2].RateBp); // 広告の増分は a(X×50%)・X は必要度 85 の分

            WorldState network = CreateState(DepartmentKind.Network, 20, 100000);
            network.AdBudget[0] = new Money(1000);
            network.MasterSeed = FindSeed(ProposalKind.CongestionRelief, IsClean);
            network.Governance.CustomerSignals.Add(new CustomerSignal { Kind = SignalKind.Congestion, IsKnown = true, RegionId = 0, Weakness = 100 });
            ProposalGenerator.Generate(network);
            Assert.Equal(700, Assert.Single(network.Governance.Proposals).Actions[1].RateBp);
        }

        [Fact]
        public void Review8_MechanicallyInvalidCandidates_DoNotConsumeSeriesIds()
        {
            WorldState state = CreateState(DepartmentKind.SalesPlanning, 20);
            state.P[0] = new Money(0);
            state.P[WorldState.IdxCMS(0, 0, 1)] = new Money(1000);

            ProposalGenerator.Generate(state);

            ProposalState proposal = Assert.Single(state.Governance.Proposals);
            Assert.Equal(1, proposal.SeriesId);
            Assert.Equal(2, state.Governance.NextProposalSeriesId);
        }

        private static ProposalState CoreState(long price, Func<ulong, bool> accept)
        {
            WorldState state = CreateState(DepartmentKind.SalesPlanning, 20);
            state.P[0] = new Money(price);
            state.MasterSeed = FindSeed(ProposalKind.CoreRegionAcquisition, accept);
            ProposalGenerator.Generate(state);
            return Assert.Single(state.Governance.Proposals);
        }

        private static void AssertForecastMatchesActions(ProposalState proposal)
        {
            long spend = 0;
            long capital = 0;
            long oneTime = 0;
            long loan = 0;
            bool adRaise = false;
            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                ProposalAction a = proposal.Actions[i];
                spend += a.Amount.Raw;
                capital += a.CommandId == GovernanceConstants.CommandIdPlaceCapex ? a.Amount.Raw : 0;
                // 4 期支出（StarterTemplates.BaseForecast）: 料金の改定・借入・国債の売買は支出でない。広告の引き上げは前期売上 × 幅 × 4 を足す
                bool notSpend = a.CommandId == GovernanceConstants.CommandIdSetPlanPrice || a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond;
                if (a.Amount.Raw > 0 && !notSpend) oneTime += a.Amount.Raw;
                if (a.Amount.Raw > 0 && (a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond)) loan += a.Amount.Raw;
                if (a.CommandId == GovernanceConstants.CommandIdSetAdBudget && a.RateBp > a.Quantity) adRaise = true;
            }

            Assert.Equal(spend, proposal.Forecast.CurrentQuarterSpend.Raw);
            if (adRaise) Assert.True(proposal.Forecast.FourQuarterSpend.Raw >= oneTime);
            else Assert.Equal(oneTime, proposal.Forecast.FourQuarterSpend.Raw);
            // 専決の判定額＝4 期の支出＋借入・国債の元本（値下げの減収が付く束はその分だけ大きい・ringi-spec §7.1・k93）
            Assert.True(proposal.Forecast.AuthorityAmount.Raw >= proposal.Forecast.FourQuarterSpend.Raw + loan);
            if (!adRaise) Assert.True(proposal.Forecast.AuthorityAmount.Raw >= oneTime + loan);
            Assert.Equal(capital, proposal.Forecast.CapitalLocked.Raw);
        }

        private static bool IsClean(ulong draw)
        {
            return draw / 100UL % 10000UL >= 5000UL;
        }

        private static bool IsOversize(ulong draw)
        {
            return draw % 100UL >= 30UL && draw % 100UL < 60UL && draw / 100UL % 10000UL < 5000UL;
        }

        private static int FindSeed(ProposalKind kind, Func<ulong, bool> accept)
        {
            for (int seed = 0; ; seed++)
            {
                if (accept(Rng.Draw((ulong)seed, StreamId.Governance, 1, 1, (int)kind, 1, 0)))
                {
                    return seed;
                }
            }
        }

        private static WorldState CreateState(DepartmentKind kind, int employees, long budgetGuide = 1000000)
        {
            WorldState state = WorldState.CreateMinimal(97);
            state.GovernanceMode = GovernanceMode.Ringi;
            state.Tick = new TickIndex(1);
            state.Governance = new GovernanceState
            {
                GeneratedThroughTick = new TickIndex(0),
                NextProposalId = 1,
                NextProposalSeriesId = 1,
                RuleVersion = 1,
            };
            state.N[0] = 1000;
            state.P[0] = new Money(1000);
            state.AdBudget[0] = new Money(kind == DepartmentKind.Network ? 6000 : 300);
            state.Governance.Departments.Add(new DepartmentState
            {
                Id = 1,
                Kind = kind,
                LeaderOfficerId = 1,
                // 企画担当 employees 人に当たる社員数。切り上げ（切り捨てだと千分率しだいで作業点が件数の境を割る）
                EmployeeCount = (employees * 1000 + ProposalGenerator.DraftPermille(kind) - 1) / ProposalGenerator.DraftPermille(kind),
                Morale = 50,
                BudgetGuide = new Money(budgetGuide),
            });
            state.Governance.Officers.Add(new OfficerState
            {
                Id = 1,
                DepartmentId = 1,
                Execution = 50,
                Optimism = 100,
                Ambition = 100,
            });
            if (kind == DepartmentKind.Finance)
            {
                Company company = state.CompaniesArr[0];
                company.Active = true;
                state.CompaniesArr[0] = company;
                state.Cash[0] = new Money(0);
                state.Undrawn[0] = new Money(100000000);
                state.SubN[0] = 1000;
            }

            return state;
        }
    }
}

using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;
using static Carrier.Tests.PresidentFixture;

namespace Carrier.Tests
{
    public class ProposalRewriteTests
    {
        private const int Price = GovernanceConstants.CommandIdSetPlanPrice;
        private const int Capex = GovernanceConstants.CommandIdPlaceCapex;
        private const int Ad = GovernanceConstants.CommandIdSetAdBudget;

        private static ProposalAction Act(int seq, int cmd, long amount, int rateBp = 0)
        {
            return new ProposalAction { Sequence = seq, CommandId = cmd, Amount = new Money(amount), RateBp = rateBp };
        }

        // 現在の料金 1,000・広告 1,000。束 = 料金 1,000→800（幅 200）、設備 700、広告 1,000→1,500（増額 500）。
        private static WorldState Bundle(int mask = 0, int drafter = 1)
        {
            WorldState s = DecisionFixture.Create(mask, drafter, 0);
            ProposalState p = s.Governance.Proposals[0];
            p.Status = ProposalStatus.Consulted;
            p.Actions.AddRange(new[] { Act(0, Price, 800), Act(1, Capex, 700), Act(2, Ad, 0, 1500) });
            p.Forecast.AuthorityAmount = new Money(1500);
            s.P[WorldState.IdxCMS(0, 0, 0)] = new Money(1000);
            s.AdBudget[0] = new Money(1000);
            return s;
        }

        private static ConditionSelection Card(int seq, ConditionVerb verb, int tenths, int id = 1, int version = 1, int target = 0)
        {
            return new ConditionSelection { ProposalId = id, Version = version, ActionId = seq, TargetId = target, Tenths = tenths, Verb = (int)verb };
        }

        private static ProposalRewriteResult Try(WorldState s, ConditionSelection c) { return ProposalRewrite.TryRewrite(s, s.Governance.Proposals[0], c); }

        [Theory]
        [InlineData(0, RewriteError.InvalidTenths)]
        [InlineData(10, RewriteError.InvalidTenths)]
        [InlineData(-1, RewriteError.InvalidTenths)]
        [InlineData(1, RewriteError.None)]
        [InlineData(9, RewriteError.None)]
        public void Tenths_AreOneToNineOnly(int tenths, RewriteError expected)
        {
            Assert.Equal(expected, Try(Bundle(), Card(1, ConditionVerb.Keep, tenths)).Error);
        }

        [Theory]
        [InlineData(0, ConditionVerb.Keep, 5, 900, 200, 100)]
        [InlineData(0, ConditionVerb.Cut, 3, 860, 200, 140)]
        [InlineData(1, ConditionVerb.Keep, 3, 210, 700, 210)]
        [InlineData(1, ConditionVerb.Cut, 3, 490, 700, 490)]
        [InlineData(2, ConditionVerb.Keep, 4, 1200, 500, 200)]
        [InlineData(2, ConditionVerb.Cut, 4, 1300, 500, 300)]
        public void Quantity_IsTheChangeAmountPerTarget_NotTheSettingItself(int seq, ConditionVerb verb, int tenths, long setting, long baseQuantity, long after)
        {
            WorldState s = Bundle();
            ProposalRewriteResult r = Try(s, Card(seq, verb, tenths));
            Assert.Equal(RewriteError.None, r.Error);
            Assert.Equal(setting, seq == 2 ? r.Actions[seq].RateBp : r.Actions[seq].Amount.Raw);
            Assert.Equal((baseQuantity, after), (r.Base, r.After));
            Assert.Equal(r.Actions.Sum(a => a.Amount.Raw), r.Forecast.CurrentQuarterSpend.Raw);
            Assert.Equal(800, s.Governance.Proposals[0].Actions[0].Amount.Raw);
        }

        [Fact]
        public void AdReduction_ShrinksTheCutWidth_NotTheSetting()
        {
            WorldState s = Bundle();
            s.Governance.Proposals[0].Actions[2] = Act(2, Ad, 0, 700);
            Assert.Equal(850, Try(s, Card(2, ConditionVerb.Keep, 5)).Actions[2].RateBp);
        }

        [Theory]
        [InlineData(5, ConditionVerb.Postpone, 1, RewriteError.NoChange)]
        [InlineData(1, ConditionVerb.Keep, 9, RewriteError.BelowMinimumUnit)]
        [InlineData(1, ConditionVerb.Cut, 9, RewriteError.BelowMinimumUnit)]
        [InlineData(3, ConditionVerb.Keep, 5, RewriteError.None)]
        public void Rounding_RejectsNoChangeAndBelowTheMinimumUnit(long capex, ConditionVerb verb, int tenths, RewriteError expected)
        {
            WorldState s = Bundle();
            s.Governance.Proposals[0].Actions[1] = Act(1, Capex, capex);
            Assert.Equal(expected, Try(s, Card(1, verb, tenths)).Error);
        }

        [Theory]
        [InlineData(2, 0, ConditionVerb.Narrow, RewriteError.RegionOnCompanyWide)]
        [InlineData(1, 0, ConditionVerb.Narrow, RewriteError.NoChange)]
        [InlineData(0, 0, ConditionVerb.Postpone, RewriteError.UnsupportedVerb)]
        [InlineData(1, 0, ConditionVerb.KeepHoldings, RewriteError.UnsupportedVerb)]
        [InlineData(1, 0, (ConditionVerb)9, RewriteError.UnsupportedVerb)]
        [InlineData(9, 0, ConditionVerb.Keep, RewriteError.TargetMissing)]
        [InlineData(1, 5, ConditionVerb.Keep, RewriteError.TargetMissing)]
        public void Rewrite_RejectsRegionOnCompanyWideUnsupportedVerbAndMissingTarget(int seq, int target, ConditionVerb verb, RewriteError expected)
        {
            ProposalRewriteResult r = Try(Bundle(), Card(seq, verb, 5, 1, 1, target));
            Assert.Equal(expected, r.Error);
            Assert.Equal(3, r.Actions.Count);
        }

        [Fact]
        public void EmptyBundle_IsRejected()
        {
            Assert.Equal(RewriteError.EmptyBundle, Try(DecisionFixture.Create(0, 1, 0), Card(0, ConditionVerb.Keep, 5)).Error);
        }

        [Theory]
        [InlineData(ConditionVerb.Postpone, 490, 210)]
        [InlineData(ConditionVerb.Advance, 210, 490)]
        public void FollowUps_AreSplitOff_AndNotInTheBundleOrItsCost(ConditionVerb verb, long now, long later)
        {
            WorldState s = Bundle();
            ProposalRewriteResult r = Try(s, Card(1, verb, 3));
            Assert.Equal((now, later), (r.Actions[1].Amount.Raw, Assert.Single(r.FollowUps).Amount.Raw));
            Assert.Equal(r.Actions.Sum(a => a.Amount.Raw), r.Forecast.CurrentQuarterSpend.Raw);
            s.Governance.Proposals[0].DueTick = s.Tick;
            Assert.Equal(RewriteError.Unsafe, Try(s, Card(1, verb, 3)).Error);
        }

        // 調達不足の判定は CashOpexPerTick × SafeCashQuarters − 使える現金（資金繰り防衛）。国債 5 倍の簿価を持ち、売却 = 不足額。
        [Theory]
        [InlineData(true, RewriteError.None)]
        [InlineData(false, RewriteError.ShortFunding)]
        public void KeepHoldings_LimitsTheSale_AndMovesTheShortfallToALoanOnlyWhenTheBundleHasOne(bool withLoan, RewriteError expected)
        {
            WorldState s = Bundle();
            ProposalState p = s.Governance.Proposals[0];
            s.SubN[WorldState.IdxCMS(0, 0, 0)] = 1000;
            long need = AuctionBidding.CashOpexPerTick(s, 0).Raw * GovernanceConstants.SafeCashQuarters;
            Assert.True(need > 0);
            s.Bonds[0].Add(new BondLot { Face = new Money(need * 5) });
            s.Undrawn[0] = new Money(need * 100);
            p.Kind = ProposalKind.LiquidityDefense;
            p.Actions.Clear();
            p.Actions.Add(Act(0, GovernanceConstants.CommandIdTradeGovBond, need));
            if (withLoan) p.Actions.Add(Act(1, GovernanceConstants.CommandIdDrawOrRepayLoan, 1));
            ProposalRewriteResult r = Try(s, Card(0, ConditionVerb.KeepHoldings, 9));
            Assert.Equal(expected, r.Error);
            if (!withLoan) return;
            Assert.Equal((need / 2, 1 + need / 2), (r.Actions[0].Amount.Raw, r.Actions[1].Amount.Raw));
        }

        [Fact]
        public void PreviewReselectionAndFailedCommit_ChangeNothing()
        {
            WorldState s = Bundle();
            byte[] before = Bytes(s);
            foreach (ConditionSelection c in new[] { Card(1, ConditionVerb.Keep, 5), Card(1, ConditionVerb.Cut, 2), Card(1, ConditionVerb.Postpone, 4), Card(2, ConditionVerb.Narrow, 5) })
                Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.PreviewCondition(s, Request(), c).Outcome);
            Assert.Equal(RewriteError.RegionOnCompanyWide, ProposalDecisionService.CommitCondition(s, Request(), Card(2, ConditionVerb.Narrow, 5)).Error);
            Assert.Equal(RewriteError.NoChange, ProposalDecisionService.CommitCondition(s, Request(), Card(1, ConditionVerb.Narrow, 5)).Error);
            Assert.Equal(DecisionOutcome.VersionMismatch, ProposalDecisionService.CommitCondition(s, Request(), Card(1, ConditionVerb.Keep, 5, 1, 2)).Outcome);
            Assert.Equal(before, Bytes(s));
        }

        [Fact]
        public void Commit_OfTheSameConditionAgain_IsNoChangeAgainstTheCurrentVersion_AndChargesNothing()
        {
            WorldState s = Bundle();
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.CommitCondition(s, Request(), Card(1, ConditionVerb.Keep, 8)).Outcome);
            ProposalDecisionService.CompleteConsultations(s, 2, new Money(0), true);
            byte[] before = Bytes(s);
            ProposalRewriteResult r = ProposalDecisionService.CommitCondition(s, Request(ProposalDecisionKind.None, 2, 2), Card(1, ConditionVerb.Keep, 8, 2, 2));
            Assert.Equal((DecisionOutcome.Ok, RewriteError.NoChange, 0), (r.Outcome, r.Error, r.NewProposalId));
            Assert.Equal(before, Bytes(s));
        }

        [Fact]
        public void Commit_RevalidatesOnTheCurrentState_ChargesOnce_InvalidatesOnlyAffectedMarks_AndAlwaysRewritesFromTheBaseline()
        {
            WorldState s = Bundle(DecisionFixture.Bit(DepartmentKind.Sales) | DecisionFixture.Bit(DepartmentKind.Network) | DecisionFixture.Bit(DepartmentKind.Finance), 6);
            GovernanceState g = s.Governance;
            g.Departments[5] = new DepartmentState { Id = 6, Kind = DepartmentKind.StrategyLegal, LeaderOfficerId = 6, EmployeeCount = 1, ProposalWorkPoints = 3000 };
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), true));
            ProposalRewriteResult r = ProposalDecisionService.CommitCondition(s, Request(), Card(1, ConditionVerb.Postpone, 3));
            Assert.Equal((DecisionOutcome.Ok, 2), (r.Outcome, r.NewProposalId));
            ProposalState old = g.Proposals[0];
            ProposalState np = g.Proposals[1];
            Assert.Equal((ProposalStatus.Returned, ProposalStatus.ReviseAfterCondition, 2, 1), (old.Status, np.Status, np.Version, np.BaselineVersion));
            Assert.Equal((ProposalDecisionKind.ConditionallyApproved, 1), (g.DecisionStates[0].Kind, g.DecisionStates[0].ConditionBaseVersion));
            Assert.Equal(new[] { 1 }, np.Consultations.Select(c => c.DepartmentId).ToArray());
            Assert.Equal((2, 2, 3, 490), (np.ConditionSelections.Single().ProposalId, np.ConditionSelections.Single().Version, np.Actions.Count, np.Actions[1].Amount.Raw));
            Assert.Equal((1200, 0), (g.Departments[5].ProposalWorkPoints, g.Reservations.Count));
            byte[] after = Bytes(s);
            Assert.Equal(DecisionOutcome.InvalidStatus, ProposalDecisionService.CommitCondition(s, Request(), Card(1, ConditionVerb.Postpone, 3)).Outcome);
            Assert.Equal(after, Bytes(s));
            g.ValidateFormat();
            ProposalDecisionService.CompleteConsultations(s, 2, new Money(0), true);
            Assert.Equal(350, ProposalDecisionService.PreviewCondition(s, Request(ProposalDecisionKind.None, 2, 2), Card(1, ConditionVerb.Keep, 5, 2, 2)).Actions[1].Amount.Raw);
        }
    }
}

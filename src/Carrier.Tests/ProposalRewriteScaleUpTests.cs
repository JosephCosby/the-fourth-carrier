using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using static Carrier.Tests.PresidentFixture;

namespace Carrier.Tests
{
    // 条件付き承認「増やして」（ringi-spec §4.3）: 設備の発注額・広告の増額分を 1.25 倍・1.5 倍の 2 段で上げる。資金の安全の線と取締役会事項を超える段は選べない
    public class ProposalRewriteScaleUpTests
    {
        private const int Price = GovernanceConstants.CommandIdSetPlanPrice;
        private const int Capex = GovernanceConstants.CommandIdPlaceCapex;
        private const int Ad = GovernanceConstants.CommandIdSetAdBudget;

        private static ProposalAction Act(int seq, int cmd, long amount, int rateBp = 0) => new ProposalAction { Sequence = seq, CommandId = cmd, Amount = new Money(amount), RateBp = rateBp };

        // 現在の料金 1,000・広告 1,000。束 = 料金 1,000→800、設備 700、広告 1,000→1,500（増額 500）。現金は十分
        private static WorldState Bundle()
        {
            WorldState s = DecisionFixture.Create(0, 1, 0);
            ProposalState p = s.Governance.Proposals[0];
            p.Status = ProposalStatus.Consulted;
            p.Actions.AddRange(new[] { Act(0, Price, 800), Act(1, Capex, 700), Act(2, Ad, 0, 1500) });
            p.Forecast.AuthorityAmount = new Money(1500);
            s.P[WorldState.IdxCMS(0, 0, 0)] = new Money(1000);
            s.AdBudget[0] = new Money(1000);
            s.Cash[0] = new Money(1_000_000);
            return s;
        }

        private static ConditionSelection Card(int seq, int step, int version = 1) => new ConditionSelection { ProposalId = 1, Version = version, ActionId = seq, TargetId = 0, Tenths = step, Verb = (int)ConditionVerb.Raise };

        private static ProposalRewriteResult Try(WorldState s, ConditionSelection c) => ProposalRewrite.TryRewrite(s, s.Governance.Proposals[0], c);

        [Theory]
        [InlineData(1, 875)]
        [InlineData(2, 1050)]
        public void Capex_IsRaisedByTheStepMultiplier_AndTheSpendFollows(int step, long capex)
        {
            WorldState s = Bundle();
            ProposalRewriteResult r = Try(s, Card(1, step));
            Assert.Equal(RewriteError.None, r.Error);
            Assert.Equal((700, capex), (r.Base, r.After));
            Assert.Equal(capex, r.Actions[1].Amount.Raw);
            Assert.Equal(r.Actions.Sum(a => a.Amount.Raw), r.Forecast.CurrentQuarterSpend.Raw);
            // 判定額は 4 期の支出＋借入の元本（k93・ringi-spec §7.1）。料金の行の額は新しい料金で支出でない
            Assert.Equal((capex, capex), (r.Forecast.FourQuarterSpend.Raw, r.Forecast.AuthorityAmount.Raw));
            Assert.Empty(r.FollowUps);
            Assert.Equal(700, s.Governance.Proposals[0].Actions[1].Amount.Raw);
        }

        [Theory]
        [InlineData(1, 1625)]
        [InlineData(2, 1750)]
        public void AdIncrease_IsRaisedFromTheCurrentSetting_AndTheFourQuarterSpendGrows(int step, int setting)
        {
            WorldState s = Bundle();
            ProposalRewriteResult r = Try(s, Card(2, step));
            Assert.Equal(RewriteError.None, r.Error);
            Assert.Equal(setting, r.Actions[2].RateBp);
            Assert.Equal((500, setting - 1000), (r.Base, r.After));
            Assert.Equal(1000, r.Actions[2].Quantity);
        }

        // 前期売上 1,000,000 の世界と 0 の世界で、同じ束の 4 期支出の差が広告の増額幅の差（500→625bp の 125bp × 1bp＝100 × 4 期）になる
        [Fact]
        public void AdIncrease_AddsToTheFourQuarterSpendByTheRaisedWidth()
        {
            WorldState s = Bundle();
            ProposalState p = s.Governance.Proposals[0];
            p.Actions[2] = new ProposalAction { Sequence = 2, CommandId = Ad, RateBp = 1500, Quantity = 1000 };
            p.Forecast.FourQuarterSpend = new Money(5_000_000);
            long without = Try(s, Card(2, 1)).Forecast.FourQuarterSpend.Raw;
            s.Hist[Sr.C7_Revenue * Dim.RingLen + (s.Tick.Value - 1) % Dim.RingLen] = 1_000_000;
            Assert.Equal(without + 125 * 100 * 4, Try(s, Card(2, 1)).Forecast.FourQuarterSpend.Raw);
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(9)]
        public void OnlyTwoSteps_AreSelectable(int step)
        {
            Assert.Equal(RewriteError.InvalidTenths, Try(Bundle(), Card(1, step)).Error);
        }

        [Fact]
        public void PriceAndAdReductionAndPostpone_CannotBeRaised()
        {
            WorldState s = Bundle();
            Assert.Equal(RewriteError.UnsupportedVerb, Try(s, Card(0, 1)).Error);
            s.Governance.Proposals[0].Actions[2] = Act(2, Ad, 0, 700);
            Assert.Equal(RewriteError.UnsupportedVerb, Try(s, Card(2, 1)).Error);
        }

        // 資金の安全の線: 使える現金 − 上げた設備の発注額 ≧ SafeCashLevel の端
        [Fact]
        public void Capex_OverTheSafetyLine_IsRefused_AndTheEdgeIsAccepted()
        {
            WorldState s = Bundle();
            s.Governance.Proposals[0].Actions.RemoveAt(2);
            long safe = ProposalGenerator.SafeCashLevel(s);
            s.Cash[0] = new Money(safe + 875);
            Assert.Equal(RewriteError.None, Try(s, Card(1, 1)).Error);
            Assert.Equal(RewriteError.OverSafety, Try(s, Card(1, 2)).Error);
            s.Cash[0] = new Money(safe + 874);
            Assert.Equal(RewriteError.OverSafety, Try(s, Card(1, 1)).Error);
        }

        [Fact]
        public void AdIncrease_CountsItsCashAgainstTheSafetyLine()
        {
            WorldState s = Bundle();
            s.Governance.Proposals[0].Actions.RemoveRange(0, 2);
            s.Governance.Proposals[0].Actions[0] = Act(2, Ad, 0, 1500);
            long safe = ProposalGenerator.SafeCashLevel(s);
            s.Cash[0] = new Money(safe);
            Assert.Equal(RewriteError.OverSafety, Try(s, Card(2, 1)).Error);
            s.Cash[0] = new Money(safe + 1_000_000_000);
            Assert.Equal(RewriteError.None, Try(s, Card(2, 1)).Error);
        }

        // 決裁の権限: 総資産の 1%（ここでは 1,000）を超えて取締役会事項になる段は選べない。もとから取締役会事項なら上げられる
        [Fact]
        public void Capex_ThatWouldNewlyBecomeABoardMatter_IsRefused()
        {
            WorldState s = Bundle();
            s.Governance.Proposals[0].Actions.RemoveAt(2);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(100_000);
            Assert.Equal(RewriteError.None, Try(s, Card(1, 1)).Error);
            Assert.Equal(RewriteError.OverAuthority, Try(s, Card(1, 2)).Error);
            s.Governance.Proposals[0].Actions[1] = Act(1, Capex, 1100);
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, s.Governance.Proposals[0]));
            Assert.Equal(RewriteError.None, Try(s, Card(1, 2)).Error);
        }

        [Fact]
        public void ListRaiseOptions_GiveBothStepsPerRaisableAction_WithTheReasonWhenRefused()
        {
            WorldState s = Bundle();
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(100_000);
            byte[] before = Bytes(s);
            var options = ProposalRewrite.ListRaiseOptions(s, Request());
            Assert.Equal(new[] { (1, 1), (1, 2), (2, 1), (2, 2) }, options.Select(o => (o.Selection.ActionId, o.Selection.Tenths)).ToArray());
            Assert.Equal(new[] { RewriteError.None, RewriteError.OverAuthority, RewriteError.None, RewriteError.None }, options.Select(o => o.Error).ToArray());
            Assert.Equal(before, Bytes(s));
            Assert.Empty(ProposalRewrite.ListRaiseOptions(s, Request(ProposalDecisionKind.None, 1, 2)));
        }

        [Fact]
        public void ListConditions_IncludesTheFirstStepRaiseCard_AndPreviewCommitUseTheSameRoad()
        {
            WorldState s = Bundle();
            Assert.Contains(ProposalRewrite.ListConditions(s, Request()), c => c.Selection.Verb == (int)ConditionVerb.Raise && c.Selection.ActionId == 1 && c.Selection.Tenths == 1);
            Assert.Equal(1050, ProposalDecisionService.PreviewCondition(s, Request(), Card(1, 2)).Actions[1].Amount.Raw);
            ProposalRewriteResult r = ProposalDecisionService.CommitCondition(s, Request(), Card(1, 2));
            Assert.Equal((DecisionOutcome.Ok, RewriteError.None, 2), (r.Outcome, r.Error, r.NewProposalId));
            ProposalState np = s.Governance.Proposals[1];
            Assert.Equal((ProposalStatus.ReviseAfterCondition, 1050, (int)ConditionVerb.Raise), (np.Status, np.Actions[1].Amount.Raw, np.ConditionSelections.Single().Verb));
            s.Governance.ValidateFormat();
        }

        // 見込みは上げた規模で見積り直す（Reforecast）。起案の見込みから変わる
        [Fact]
        public void RaisedCapex_ReforecastsTheKpiForTheLargerBundle()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            ShortTerm.PrepareShowcase(s);
            for (int i = 0; i < 4; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            s.Cash[0] = new Money(s.Cash[0].Raw * 1000);
            ProposalState? found = s.Governance.Proposals.FirstOrDefault(x => x.Kind == ProposalKind.ValueUpgrade && x.Actions.Any(a => a.CommandId == Capex && a.Amount.Raw >= 100));
            Assert.True(found != null, "seed 1 の期 1 に設備を含む付加価値の案が無い（起案が変わった）");
            ProposalState p = found!;
            ProposalAction capex = p.Actions.First(a => a.CommandId == Capex);
            ProposalRewriteResult r = ProposalRewrite.TryRewrite(s, p, new ConditionSelection { ProposalId = p.Id, Version = p.Version, ActionId = capex.Sequence, TargetId = capex.Target0, Tenths = 2, Verb = (int)ConditionVerb.Raise });
            Assert.True(r.Error == RewriteError.None || r.Error == RewriteError.OverAuthority, $"error {r.Error}");
            if (r.Error != RewriteError.None) return;
            Assert.True(r.Forecast.CurrentQuarterSpend.Raw > p.Forecast.CurrentQuarterSpend.Raw);
            Assert.True(r.Forecast.ShareDeltaBp != p.Forecast.ShareDeltaBp || r.Forecast.QualityDelta != p.Forecast.QualityDelta || r.Forecast.CashFlowDelta.Raw != p.Forecast.CashFlowDelta.Raw,
                $"share {p.Forecast.ShareDeltaBp}->{r.Forecast.ShareDeltaBp} quality {p.Forecast.QualityDelta}->{r.Forecast.QualityDelta}");
        }
    }
}

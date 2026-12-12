using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.People;
using Xunit;

namespace Carrier.Tests
{
    // 中途の課長採用の通しの期（年度の初めの期にだけ起案される・差し戻しの別候補）
    public class ExternalHireYearlyTests
    {
        private static ProposalDecisionRequest Return(WorldState s, ProposalState p, ReturnCardKind card) => new ProposalDecisionRequest
        {
            ProposalId = p.Id, ExpectedVersion = p.Version,
            ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
            ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Returned, ReturnCard = card,
        };

        [Fact]
        public void RealQuarters_DraftOnlyAtTheFirstQuarterOfAYear_AndNeverInTheFirstYear()
        {
            WorldState s = GovernanceScenario.Start(5);
            var drafts = new List<string>();
            var perDraft = new List<(int Year, List<int> Keys)>();
            for (int i = 0; i < 14; i++)
            {
                GovernanceScenario.DecideAlternately(s);
                int tick = s.Tick.Value;
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                if (s.Tick.Value == tick) break;
                foreach (ProposalState p in s.Governance.Proposals)
                {
                    if (p.Kind != ProposalKind.ExternalHire || p.Actions.Count == 0 || p.DraftedTick.Value != s.Tick.Value) continue;
                    drafts.Add("tick " + s.Tick.Value + " year " + s.FiscalPlan.PlanYearIndex + " q " + s.FiscalPlan.PlanQuarter);
                    Assert.Equal(0, s.FiscalPlan.PlanQuarter);
                    Assert.True(s.FiscalPlan.PlanYearIndex >= 1);
                    var group = new List<int>();
                    foreach (ProposalAction a in p.Actions) group.Add(a.OrganizationTargetId);
                    group.Sort();
                    perDraft.Add((s.FiscalPlan.PlanYearIndex, group));
                }
            }
            Assert.True(drafts.Count >= 2, string.Join("; ", drafts));
            // 年度ごとに次の 3 席（年度 y は market-(3y+1)〜(3y+3)）
            foreach (var d in perDraft)
                Assert.Equal(new List<int> { SeatTable.MarketKeyOf(d.Year, 0), SeatTable.MarketKeyOf(d.Year, 1), SeatTable.MarketKeyOf(d.Year, 2) }, d.Keys);
        }

        [Fact]
        public void ReturnCard_RePicksAnotherFixedCandidate_UntilNoneIsLeft()
        {
            WorldState s = GovernanceScenario.Start(2, false);
            AnnualReview.EnsureInitialized(s);
            s.FiscalPlan.PlanYearIndex = 1;
            s.FiscalPlan.PlanQuarter = 0;
            int hr = s.Governance.Departments.FindIndex(d => d.Kind == DepartmentKind.HumanResources);
            DepartmentState dept = s.Governance.Departments[hr];
            dept.ProposalWorkPoints = 3600;
            s.Governance.Departments[hr] = dept;
            GovernanceFlow.OpenPeriod(s);
            ProposalState p = s.Governance.Proposals.Find(x => x.Kind == ProposalKind.ExternalHire)!;
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            var options = ProposalDecisionService.ReturnCardOptions(s, Return(s, p, ReturnCardKind.Cost));
            Assert.Equal(ReturnCardError.None, options.Find(o => o.Card == ReturnCardKind.Cost).Error);
            Assert.Equal(ReturnCardError.None, options.Find(o => o.Card == ReturnCardKind.Evidence).Error);
            Assert.Equal(ReturnCardError.NotApplicable, options.Find(o => o.Card == ReturnCardKind.Quality).Error);
            Assert.Equal(ReturnCardError.NotApplicable, options.Find(o => o.Card == ReturnCardKind.Target).Error);

            var chosen = new List<int> { ExternalHire.SelectedPersonKey(p) };
            ProposalState current = p;
            for (int round = 0; round < 2; round++)
            {
                Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(s, current, ReturnCardKind.Evidence)));
                ProposalState np = s.Governance.Proposals[s.Governance.Proposals.Count - 1];
                Assert.True(np.Version > current.Version);
                int pick = ExternalHire.SelectedPersonKey(np);
                Assert.DoesNotContain(pick, chosen);
                chosen.Add(pick);
                Assert.Equal(3, np.Actions.Count);
                Assert.Equal(np.Actions.Find(a => a.OrganizationTargetId == pick).Amount, np.Forecast.CurrentQuarterSpend);
                Assert.Equal(np.Forecast.CurrentQuarterSpend * 4, np.Forecast.FourQuarterSpend);
                np.Status = ProposalStatus.Consulted;
                ProposalDecisionService.CompleteConsultations(s, np.Id, Money.Zero, false);
                current = np;
            }
            // 3 人とも出尽くした（乱数で補充しない・再抽選は無い）
            Assert.All(ProposalDecisionService.ReturnCardOptions(s, Return(s, current, ReturnCardKind.Cost)).FindAll(o => o.Card == ReturnCardKind.Cost || o.Card == ReturnCardKind.Evidence),
                o => Assert.Equal(ReturnCardError.NoOtherCandidate, o.Error));
            Assert.Equal(3, s.Governance.HireCandidates.Count);
            s.Governance.ValidateFormat();
        }
    }
}

using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;
using static Carrier.Tests.PresidentFixture;

namespace Carrier.Tests
{
    // 97-ringi-design-rev1 §5: 人事の稟議の差し戻し（採用は配属先の変更だけ・部長の増員は固定候補からの再推薦）
    public class PersonnelReturnTests
    {
        private static WorldState Personnel(ProposalKind kind)
        {
            WorldState s = Create(0);
            s.Governance.Proposals[0].Kind = kind;
            AuthorityRule rule = s.Governance.AuthorityRules[0];
            rule.Id = 2;
            rule.Kind = kind;
            s.Governance.AuthorityRules.Add(rule);
            return s;
        }

        private static WorldState Hire(int destinationShortageOn)
        {
            WorldState s = Personnel(ProposalKind.Hire);
            ProposalState p = s.Governance.Proposals[0];
            p.Actions.Clear();
            p.Actions.Add(new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdPayOrganizationCost, Target0 = 1, Target1 = -1, Quantity = 2, Amount = new Money(500), OrganizationEffect = OrganizationEffectKind.Hire, OrganizationTargetId = 1 });
            p.Forecast.CurrentQuarterSpend = new Money(500);
            p.Forecast.AuthorityAmount = new Money(500);
            for (int i = 0; i < s.Governance.Departments.Count; i++)
            {
                DepartmentState d = s.Governance.Departments[i];
                d.RequiredWork = d.Id == destinationShortageOn ? 1000 : d.Id == 1 ? 300 : 100;
                s.Governance.Departments[i] = d;
            }
            return s;
        }

        private static ProposalDecisionRequest Return(ReturnCardKind card)
        {
            ProposalDecisionRequest req = Request(ProposalDecisionKind.Returned);
            req.ReturnCard = card;
            return req;
        }

        [Fact]
        public void Hire_OnlyTheTargetCardIsAvailable_AndMovesTheHiresToTheMostShortDepartment_KeepingHeadsAndCost()
        {
            WorldState s = Hire(3);
            var options = ProposalDecisionService.ReturnCardOptions(s, Request());
            Assert.Equal(new[] { ReturnCardError.Personnel, ReturnCardError.Personnel, ReturnCardError.Personnel, ReturnCardError.None }, options.Select(x => x.Error).ToArray());
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.Target)));
            ProposalState np = s.Governance.Proposals[1];
            Assert.Equal(ReturnCardKind.Target, (ReturnCardKind)np.ReturnCardId);
            ProposalAction a = Assert.Single(np.Actions);
            Assert.Equal((3, 3, 2L, 500L), (a.Target0, a.OrganizationTargetId, a.Quantity, a.Amount.Raw));
            Assert.Equal(500, np.Forecast.CurrentQuarterSpend.Raw);
            Assert.Equal(OrganizationEffectKind.Hire, a.OrganizationEffect);
            Assert.Equal(1, s.Governance.Revisions.Single().ReturnedCount);
            s.Governance.ValidateFormat();
        }

        [Fact]
        public void Hire_OtherCardsAndNoCard_AreRefusedWithoutConsumingAnything_ExceptNoCardWhichNeverShrinksTheHires()
        {
            WorldState s = Hire(3);
            byte[] before = Bytes(s);
            foreach (ReturnCardKind card in new[] { ReturnCardKind.Cost, ReturnCardKind.Evidence, ReturnCardKind.Quality })
                Assert.Equal(DecisionOutcome.ReturnCardInvalid, ProposalDecisionService.DecideByPresident(s, Return(card)));
            Assert.Equal(before, Bytes(s));
            // 札なしは今までどおり費用 8 割の変換だが、採用の行は変換できず、新版は作られない（人数を減らして成立させない）
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.None)));
            Assert.Single(s.Governance.Proposals);
        }

        [Fact]
        public void Hire_TargetCard_IsInvalid_WhenTheDepartmentIsAlreadyTheMostShortOrNoneIsShort()
        {
            WorldState same = Hire(1);
            Assert.Equal(ReturnCardError.AlreadyBest, ProposalDecisionService.ReturnCardOptions(same, Request()).Single(x => x.Card == ReturnCardKind.Target).Error);
            WorldState none = Hire(3);
            for (int i = 0; i < none.Governance.Departments.Count; i++)
            {
                DepartmentState d = none.Governance.Departments[i];
                d.RequiredWork = 0;
                none.Governance.Departments[i] = d;
            }
            byte[] before = Bytes(none);
            Assert.Equal(ReturnCardError.NoTarget, ProposalDecisionService.ReturnCardOptions(none, Request()).Single(x => x.Card == ReturnCardKind.Target).Error);
            Assert.Equal(DecisionOutcome.ReturnCardInvalid, ProposalDecisionService.DecideByPresident(none, Return(ReturnCardKind.Target)));
            Assert.Equal(before, Bytes(none));
        }

        [Fact]
        public void Training_AndRenewal_StayInvalidForEveryCard()
        {
            foreach (ProposalKind kind in new[] { ProposalKind.Training, ProposalKind.Renewal })
                Assert.All(ProposalDecisionService.ReturnCardOptions(Personnel(kind), Request()), x => Assert.Equal(ReturnCardError.Personnel, x.Error));
        }

        // 候補 11・12・13（課長）。推薦は 11（推薦点 900・給与増 300）、12 は 800・200、13 は 700・100
        private static WorldState Promotion()
        {
            WorldState s = Personnel(ProposalKind.Promotion);
            ProposalState p = s.Governance.Proposals[0];
            p.Actions.Clear();
            long[] score = { 900, 800, 700 };
            long[] pay = { 300, 200, 100 };
            for (int i = 0; i < 3; i++)
            {
                s.Governance.Officers.Add(DecisionFixture.Officer(11 + i, 1, OfficerRank.SectionChief));
                p.Actions.Add(new ProposalAction { Sequence = i, Target0 = 1, Target1 = -1, Quantity = score[i], Amount = new Money(pay[i]), RateBp = i == 0 ? 1 : 0, OrganizationEffect = OrganizationEffectKind.Appoint, OrganizationTargetId = 11 + i });
            }
            p.Forecast.CurrentQuarterSpend = new Money(300);
            p.Forecast.FourQuarterSpend = new Money(1200);
            p.Forecast.AuthorityAmount = new Money(300);
            return s;
        }

        private static int Selected(ProposalState p) => OfficerPromotion.SelectedOfficerId(p);

        [Fact]
        public void Promotion_CostCard_RecommendsTheCheapestOtherCandidate_AndRebuildsTheSpend()
        {
            WorldState s = Promotion();
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.Cost)));
            ProposalState np = s.Governance.Proposals[1];
            Assert.Equal((13, 3, 100L, 100L), (Selected(np), np.Actions.Count, np.Forecast.CurrentQuarterSpend.Raw, np.Forecast.AuthorityAmount.Raw));
            Assert.Equal(400, np.Forecast.FourQuarterSpend.Raw);
            Assert.Equal(ReturnCardKind.Cost, (ReturnCardKind)np.ReturnCardId);
            Assert.Equal(3, OfficerPromotion.View(s.Governance, np).Count);
            Assert.Equal(1, s.Governance.Revisions.Single().ReturnedCount);
            s.Governance.ValidateFormat();
        }

        [Fact]
        public void Promotion_EvidenceCard_RecommendsTheHighestScoreOtherCandidate_AndNeverGoesBackToAPreviousRecommender()
        {
            WorldState s = Promotion();
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.Evidence)));
            ProposalState v2 = s.Governance.Proposals[1];
            Assert.Equal(12, Selected(v2));
            v2.Status = ProposalStatus.Consulted;
            ProposalDecisionRequest again = Return(ReturnCardKind.Evidence);
            again.ProposalId = v2.Id;
            again.ExpectedVersion = v2.Version;
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, again));
            Assert.Equal(13, Selected(s.Governance.Proposals[2]));
            Assert.Equal(2, s.Governance.Revisions.Single().ReturnedCount);
        }

        [Fact]
        public void Promotion_WithNoOtherCandidate_TheReturnCardsAreUnavailable_AndRefusedWithoutConsumingAnything()
        {
            WorldState s = Promotion();
            ProposalState p = s.Governance.Proposals[0];
            p.Actions.RemoveRange(1, 2);
            byte[] before = Bytes(s);
            Assert.All(ProposalDecisionService.ReturnCardOptions(s, Request()).Where(x => x.Card == ReturnCardKind.Cost || x.Card == ReturnCardKind.Evidence), x => Assert.Equal(ReturnCardError.NoOtherCandidate, x.Error));
            Assert.Equal(DecisionOutcome.ReturnCardInvalid, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.Cost)));
            Assert.Equal(before, Bytes(s));
        }

        [Fact]
        public void Promotion_SkipsACandidateWhoIsNoLongerASectionChief()
        {
            WorldState s = Promotion();
            int at = s.Governance.Officers.FindIndex(x => x.Id == 13);
            s.Governance.Officers[at] = s.Governance.Officers[at] with { Rank = OfficerRank.Director };
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.Cost)));
            Assert.Equal(12, Selected(s.Governance.Proposals[1]));
        }

        [Fact]
        public void Promotion_QualityTargetAndNoCard_HaveNoCriterionInTheSpec_SoTheyAreInvalid()
        {
            WorldState s = Promotion();
            var options = ProposalDecisionService.ReturnCardOptions(s, Request());
            Assert.Equal(new[] { ReturnCardError.None, ReturnCardError.None, ReturnCardError.NotApplicable, ReturnCardError.NotApplicable }, options.Select(x => x.Error).ToArray());
            // 札なしは費用 8 割の変換で、候補の行は変換できず新版は作られない
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, Return(ReturnCardKind.None)));
            Assert.Single(s.Governance.Proposals);
        }
    }
}

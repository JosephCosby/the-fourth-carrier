using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;
using static Carrier.Tests.PresidentFixture;

namespace Carrier.Tests
{
    internal static class PresidentFixture
    {
        public static ProposalDecisionRequest Request(ProposalDecisionKind kind = ProposalDecisionKind.None, int id = 1, int version = 1) { return new ProposalDecisionRequest { ProposalId = id, ExpectedVersion = version, ActorEmployeeId = 7, ExpectedOfficerId = 7, ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = 1, Requested = kind }; }
        public static DecisionOutcome Decide(WorldState s, ProposalDecisionKind kind = ProposalDecisionKind.None, int id = 1, int version = 1) { return ProposalDecisionService.DecideByPresident(s, Request(kind, id, version)); }
        public static DecisionOutcome Hold(WorldState s, bool external) { return ProposalDecisionService.HoldAfterReturnLimit(s, Request(), external); }
        public static byte[] Bytes(WorldState s) { return Serializer.ToCanonicalBytes(s); }
        public static void AtLimit(WorldState s) { s.Governance.Revisions.Add(new ProposalRevisionState { SeriesId = 1, Quarter = s.Tick, ReturnedCount = 3 }); }
        public static void Hard(WorldState s) { s.Governance.Proposals[0].Actions[0] = new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdSetAdBudget, RateBp = -1 }; }

        // 決裁者は役員 7（執行役員）。合議なし・広告 1,000 → 1,500 の 1 操作、起案部署（1）の士気 50・起案作業点 3,000。
        public static WorldState Create(int score)
        {
            WorldState s = DecisionFixture.Create(0, 1, 0);
            ProposalState p = s.Governance.Proposals[0];
            p.Status = ProposalStatus.Consulted;
            p.SubjectiveCompanyScore = score;
            p.Actions.Add(new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdSetAdBudget, RateBp = 1500 });
            s.AdBudget[0] = new Money(1000);
            s.Governance.Departments[0] = new DepartmentState { Id = 1, Kind = DepartmentKind.Sales, LeaderOfficerId = 1, EmployeeCount = 1, Morale = 50, ProposalWorkPoints = 3000 };
            return s;
        }

        public static void SetOfficer(WorldState s, int id, int boldness, int ambition, int caution)
        {
            int i = s.Governance.Officers.FindIndex(x => x.Id == id);
            s.Governance.Officers[i] = s.Governance.Officers[i] with { Boldness = boldness, Ambition = ambition, Caution = caution };
        }
    }

    public class ProposalPresidentDecisionTests
    {
        private static readonly ConditionSelection AnyCard = new ConditionSelection { ProposalId = 1, Version = 1, ActionId = 0, TargetId = 0, Tenths = 5, Verb = 0 };
        [Theory]
        [InlineData(1, 2, 7, 7, OfficerRank.ExecutiveOfficer, 1, DecisionOutcome.VersionMismatch)]
        [InlineData(1, 1, 6, 7, OfficerRank.ExecutiveOfficer, 1, DecisionOutcome.ActorMismatch)]
        [InlineData(1, 1, 7, 7, OfficerRank.Director, 1, DecisionOutcome.RoleMismatch)]
        [InlineData(1, 1, 7, 7, OfficerRank.ExecutiveOfficer, 2, DecisionOutcome.RuleVersionMismatch)]
        [InlineData(1, 1, 6, 6, OfficerRank.Director, 1, DecisionOutcome.NotQualified)]
        [InlineData(9, 1, 7, 7, OfficerRank.ExecutiveOfficer, 1, DecisionOutcome.NotFound)]
        public void Entries_RejectMismatchedVersionPersonRoleRuleAndUnqualifiedActor_WithoutChangingState(int id, int version, int actor, int officer, OfficerRank role, int rule, DecisionOutcome expected)
        {
            WorldState s = Create(50);
            byte[] before = Bytes(s);
            var req = new ProposalDecisionRequest { ProposalId = id, ExpectedVersion = version, ActorEmployeeId = actor, ExpectedOfficerId = officer, ExpectedRole = role, ExpectedRuleVersion = rule };
            Assert.Equal(expected, ProposalDecisionService.DecideByPresident(s, req));
            Assert.Equal(expected, ProposalDecisionService.HoldAfterReturnLimit(s, req, false));
            Assert.Equal(expected, ProposalDecisionService.PreviewCondition(s, req, AnyCard).Outcome);
            Assert.Equal(expected, ProposalDecisionService.CommitCondition(s, req, AnyCard).Outcome);
            Assert.Equal(before, Bytes(s));
        }

        [Fact]
        public void Decide_IsUndecided_UntilTheRequiredConsultationsAreComplete()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
            s.Governance.Proposals[0].Status = ProposalStatus.Consulted;
            Assert.Equal(DecisionOutcome.Undecided, Decide(s));
        }
        // 懸念 = 合議の印。99 は印なし、0 は留保（懸念に数えない）。
        [Theory]
        [InlineData(-11, 99, 50, false, ProposalDecisionKind.Rejected)]
        [InlineData(-10, 99, 50, false, ProposalDecisionKind.Returned)]
        [InlineData(9, 99, 50, false, ProposalDecisionKind.Returned)]
        [InlineData(10, 99, 50, false, ProposalDecisionKind.Approved)]
        [InlineData(10, GovernanceConstants.VerdictReserve, 50, false, ProposalDecisionKind.Approved)]
        [InlineData(10, GovernanceConstants.VerdictConcern, 70, false, ProposalDecisionKind.Returned)]
        [InlineData(29, GovernanceConstants.VerdictConcern, 70, false, ProposalDecisionKind.Returned)]
        [InlineData(30, GovernanceConstants.VerdictConcern, 70, false, ProposalDecisionKind.Approved)]
        [InlineData(10, 99, 50, true, ProposalDecisionKind.Returned)]
        [InlineData(-11, 99, 50, true, ProposalDecisionKind.Rejected)]
        public void Judge_FixesTheBoundariesAt_MinusEleven_Ten_And_ConcernThirty(int score, int verdict, int boldness, bool hard, ProposalDecisionKind expected)
        {
            WorldState s = Create(score);
            SetOfficer(s, 7, boldness, 0, 50);
            if (verdict != 99) s.Governance.Proposals[0].Consultations.Add(new ConsultationState { DepartmentId = 1, OfficerId = 1, Verdict = verdict });
            if (hard) Hard(s);
            Assert.Equal(DecisionOutcome.Ok, Decide(s));
            Assert.Equal(expected, Assert.Single(s.Governance.DecisionStates).Kind);
            s.Governance.ValidateFormat();
        }

        [Theory]
        [InlineData(60, 0, ProposalDecisionKind.Returned)]
        [InlineData(58, 9, ProposalDecisionKind.Approved)]
        [InlineData(57, 9, ProposalDecisionKind.Returned)]
        [InlineData(66, 1, ProposalDecisionKind.Returned)]
        [InlineData(67, 1, ProposalDecisionKind.Approved)]
        public void ConcernApproval_UsesBoldnessPlusB_WithIdleQuartersCappedAtFour(int boldness, int idleQuarters, ProposalDecisionKind expected)
        {
            WorldState s = Create(30);
            SetOfficer(s, 7, boldness, 100, 0);
            s.Governance.Proposals[0].Consultations.Add(new ConsultationState { DepartmentId = 1, OfficerId = 1, Verdict = GovernanceConstants.VerdictConcern });
            if (idleQuarters > 0) s.Governance.CirculationIdles.Add(new OfficerCirculationIdle { OfficerId = 7, IdleQuarters = idleQuarters });
            Decide(s);
            Assert.Equal(expected, Assert.Single(s.Governance.DecisionStates).Kind);
        }

        [Fact]
        public void Approve_ReservesOnly_AndRefusesHardViolation()
        {
            WorldState s = Create(-50);
            s.Governance.Proposals[0].Forecast.CurrentQuarterSpend = new Money(500);
            Assert.Equal(DecisionOutcome.Ok, Decide(s, ProposalDecisionKind.Approved));
            Assert.Equal(500, Assert.Single(s.Governance.Reservations).Cash.Raw);
            ProposalDecisionState d = Assert.Single(s.Governance.DecisionStates);
            Assert.Equal((ProposalStatus.Approved, ProposalDecisionKind.Approved, 7, 1), (s.Governance.Proposals[0].Status, d.Kind, d.DeciderOfficerId, d.AppliedRuleId));
            WorldState hard = Create(50);
            Hard(hard);
            byte[] before = Bytes(hard);
            Assert.Equal(DecisionOutcome.HardViolation, Decide(hard, ProposalDecisionKind.Approved));
            Assert.Equal(before, Bytes(hard));
        }

        [Fact]
        public void Reject_ReleasesReservation_AndSuppressesTheSameSeriesForFourQuarters()
        {
            WorldState s = Create(0);
            s.Governance.Reservations.Add(new BudgetReservation { ProposalId = 1, Cash = new Money(500) });
            Assert.Equal(DecisionOutcome.Ok, Decide(s, ProposalDecisionKind.Rejected));
            GovernanceState g = s.Governance;
            Assert.Empty(g.Reservations);
            Assert.Equal(ProposalStatus.Rejected, g.Proposals[0].Status);
            bool Suppressed(int series, int tick, int need, int due) { return ProposalPresidentDecision.IsSuppressed(g, series, new TickIndex(tick), need, new TickIndex(due)); }
            Assert.Equal(new[] { false, true, true, true, true, false }, Enumerable.Range(5, 6).Select(t => Suppressed(1, t, 0, 0)).ToArray());
            Assert.False(Suppressed(1, 6, 20, 0));
            Assert.False(Suppressed(1, 6, 0, 6));
            Assert.False(Suppressed(2, 6, 0, 0));
            g.ValidateFormat();
        }

        [Fact]
        public void FourthReturn_RefusesReturnAndCondition_ButAllowsApproveAndReject()
        {
            WorldState s = Create(0);
            AtLimit(s);
            byte[] before = Bytes(s);
            Assert.Equal(DecisionOutcome.ReturnLimit, Decide(s, ProposalDecisionKind.Returned));
            Assert.Equal(DecisionOutcome.ReturnLimit, Decide(s));
            Assert.Equal(DecisionOutcome.ReturnLimit, ProposalDecisionService.PreviewCondition(s, Request(), AnyCard).Outcome);
            Assert.Equal(DecisionOutcome.ReturnLimit, ProposalDecisionService.CommitCondition(s, Request(), AnyCard).Outcome);
            Assert.Equal(DecisionOutcome.InvalidRequest, Decide(s, ProposalDecisionKind.ConditionallyApproved));
            Assert.Equal(before, Bytes(s));
            Assert.Equal(DecisionOutcome.Ok, Decide(s, ProposalDecisionKind.Approved));
            WorldState other = Create(0);
            AtLimit(other);
            Assert.Equal(DecisionOutcome.Ok, Decide(other, ProposalDecisionKind.Rejected));
        }
        [Fact]
        public void Return_CountsPerSeriesAndQuarter_ChargesWork_AndInheritsSeries()
        {
            WorldState s = Create(0);
            s.Governance.Revisions.Add(new ProposalRevisionState { SeriesId = 1, Quarter = new TickIndex(s.Tick.Value - 1), ReturnedCount = 3 });
            s.Governance.Revisions.Add(new ProposalRevisionState { SeriesId = 1, Quarter = s.Tick, ReturnedCount = 2 });
            Assert.Equal(DecisionOutcome.Ok, Decide(s, ProposalDecisionKind.Returned));
            GovernanceState g = s.Governance;
            Assert.Equal(new[] { 3, 3 }, g.Revisions.Select(r => r.ReturnedCount).ToArray());
            Assert.Equal(1200, g.Departments[0].ProposalWorkPoints);
            Assert.Equal((1, 2, ProposalStatus.Drafted, 1400, ProposalStatus.Returned), (g.Proposals[1].SeriesId, g.Proposals[1].Version, g.Proposals[1].Status, g.Proposals[1].Actions[0].RateBp, g.Proposals[0].Status));
            g.ValidateFormat();
            WorldState none = Create(0);
            none.Governance.Proposals[0].Actions[0] = new ProposalAction { Sequence = 0, CommandId = 99 };
            Assert.Equal(DecisionOutcome.Ok, Decide(none, ProposalDecisionKind.Returned));
            Assert.Equal((1, 1), (none.Governance.Proposals.Count, Assert.Single(none.Governance.Revisions).ReturnedCount));
        }

        [Theory]
        [InlineData(0, false, 49)]
        [InlineData(50, false, 48)]
        [InlineData(100, false, 47)]
        [InlineData(100, true, 50)]
        public void Hold_IsAvailableOnlyAtTheLimit_WithoutReservationAndWithMoraleOnce(int ambition, bool externalWait, int morale)
        {
            WorldState s = Create(0);
            SetOfficer(s, 1, 50, ambition, 50);
            s.Governance.Reservations.Add(new BudgetReservation { ProposalId = 1, Cash = new Money(500) });
            Assert.Equal(DecisionOutcome.BelowReturnLimit, Hold(s, externalWait));
            AtLimit(s);
            Assert.Equal(DecisionOutcome.Ok, Hold(s, externalWait));
            GovernanceState g = s.Governance;
            Assert.Empty(g.Reservations);
            Assert.Equal((ProposalDecisionKind.Held, ProposalStatus.Returned, 1), (Assert.Single(g.DecisionStates).Kind, g.Proposals[0].Status, g.Proposals.Count));
            Assert.Equal((morale, s.Tick.Value), (g.Departments[0].Morale, g.Revisions[0].HeldSinceQuarter.Value));
            Assert.Equal(DecisionOutcome.InvalidStatus, Hold(s, externalWait));
            g.ValidateFormat();
        }

        // 54 点の 112: 同じ系列の保留由来の士気の累計は 10 で止まる（野心 100 なら 1 回 3・前に 3 回引いていれば今回は 1）
        [Theory]
        [InlineData(2, 47)]
        [InlineData(3, 49)]
        [InlineData(4, 50)]
        public void Hold_StopsAtTheCumulativeCap(int heldBefore, int morale)
        {
            WorldState s = Create(0);
            SetOfficer(s, 1, 50, 100, 50);
            int series = s.Governance.Proposals[0].SeriesId;
            for (int i = 0; i < heldBefore; i++)
                s.Governance.Revisions.Add(new ProposalRevisionState { SeriesId = series, Quarter = new TickIndex(s.Tick.Value - 1 - i), ReturnedCount = 3, HeldSinceQuarter = new TickIndex(s.Tick.Value - 1 - i), HoldMoraleAppliedQuarter = new TickIndex(s.Tick.Value - 1 - i) });
            AtLimit(s);
            int before = s.Governance.Departments[0].Morale;
            int shown = ProposalPresidentDecision.HoldLoss(s, s.Governance.Proposals[0]).MoraleCut;
            Assert.Equal(DecisionOutcome.Ok, Hold(s, false));
            Assert.Equal(morale, s.Governance.Departments[0].Morale);
            Assert.Equal(before - morale, shown);
        }

        [Fact]
        public void Resume_ReopensHeldProposalFromNextQuarterWithCountZero_AndDoesNotExtendTheDeadline()
        {
            WorldState s = Create(0);
            AtLimit(s);
            Hold(s, true);
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));
            s.Tick = new TickIndex(6);
            Assert.Equal(1, ProposalDecisionService.ResumeHeldProposals(s));
            Assert.Equal(0, ProposalDecisionService.ResumeHeldProposals(s));
            GovernanceState g = s.Governance;
            Assert.Equal((1, 2, ProposalStatus.Consulted), (g.Proposals[1].SeriesId, g.Proposals[1].Version, g.Proposals[1].Status));
            Assert.Equal(new[] { 3, 0 }, g.Revisions.Select(r => r.ReturnedCount).ToArray());
            Assert.Equal(DecisionOutcome.Ok, Decide(s, ProposalDecisionKind.Returned, g.Proposals[1].Id, 2));
            g.ValidateFormat();
            WorldState late = Create(0);
            late.Governance.Proposals[0].DueTick = new TickIndex(5);
            AtLimit(late);
            Hold(late, true);
            // 保留の前に見せる失う物は、保留したときの実際と同じ（design-gap P3-5）
            Assert.True(ProposalPresidentDecision.HoldLoss(late, late.Governance.Proposals[0]).Expires);
            late.Tick = new TickIndex(6);
            var expired = new System.Collections.Generic.List<int>();
            Assert.Equal((0, 1), (ProposalDecisionService.ResumeHeldProposals(late, expired), late.Governance.Proposals.Count));
            // 期限切れは理由つきで閉じて 1 回だけ知らせる（design-gap P2-2）
            Assert.Equal(new[] { late.Governance.Proposals[0].Id }, expired.ToArray());
            Assert.Equal(GovernanceFlow.ReasonExpired, late.Governance.Proposals[0].ReturnReasonCardId);
            expired.Clear();
            ProposalDecisionService.ResumeHeldProposals(late, expired);
            Assert.Empty(expired);
        }

        // ---- 差し戻しの理由の札（ProposalReturnCards） ----
        private static ProposalDecisionRequest CardRequest(WorldState s, ProposalState p, ReturnCardKind card) => new ProposalDecisionRequest { ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Returned, ReturnCard = card };
        // 束（複数地域・32 点の 8）でない 1 地域の圏外の拡大がある世界（種を順に探す）
        private static (WorldState, ProposalState) SingleRegionOutOfCoverage()
        {
            for (int seed = 1; seed <= 40; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                if (!GovernanceScenario.Open(s).Any(x => x.Kind == ProposalKind.OutOfCoverageExpansion && ProposalGenerator.BundleRegions(x).Count == 1)) continue;
                return (s, Consulted(s, x => x.Kind == ProposalKind.OutOfCoverageExpansion && ProposalGenerator.BundleRegions(x).Count == 1));
            }

            throw new System.InvalidOperationException("1 地域の圏外の拡大が出る種が無い");
        }

        private static ProposalState Consulted(WorldState s, System.Func<ProposalState, bool> pick)
        {
            ProposalState p = GovernanceScenario.Open(s).First(pick);
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            return p;
        }
        private static ReturnCardError Reason(WorldState s, ProposalState p, ReturnCardKind card) => ProposalReturnCards.List(s, CardRequest(s, p, ReturnCardKind.None)).Single(x => x.Card == card).Error;
        private static ProposalAction Ad(int rate, long baseBp) => new ProposalAction { Sequence = 0, CommandId = GovernanceConstants.CommandIdSetAdBudget, RateBp = (int)rate, Quantity = baseBp };
        private static ProposalAction Capex(long amount) => new ProposalAction { Sequence = 1, CommandId = GovernanceConstants.CommandIdPlaceCapex, Amount = new Money(amount) };

        [Fact]
        public void ReturnCard_None_IsCostScaleAsBefore_AndCostCardDiffersOnlyInTheRecordedCard()
        {
            WorldState a = Create(0), b = Create(0);
            Assert.Equal(DecisionOutcome.Ok, Decide(a, ProposalDecisionKind.Returned));
            var req = Request(ProposalDecisionKind.Returned);
            req.ReturnCard = ReturnCardKind.Cost;
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(b, req));
            ProposalState na = a.Governance.Proposals[1], nb = b.Governance.Proposals[1];
            Assert.Equal((0, ReturnCardKind.Cost), (na.ReturnCardId, (ReturnCardKind)nb.ReturnCardId));
            Assert.Equal((na.Actions[0].RateBp, na.Forecast.CurrentQuarterSpend), (nb.Actions[0].RateBp, nb.Forecast.CurrentQuarterSpend));
            nb.ReturnCardId = 0;
            Assert.Equal(Bytes(a), Bytes(b));
        }

        [Fact]
        public void ReturnCardOptions_GiveAvailabilityAndReason_PerCard_AndGateOnRequestAndLimit()
        {
            WorldState s = Create(0);
            byte[] before = Bytes(s);
            var list = ProposalDecisionService.ReturnCardOptions(s, Request());
            Assert.Equal(new[] { ReturnCardKind.Cost, ReturnCardKind.Evidence, ReturnCardKind.Quality, ReturnCardKind.Target }, list.Select(x => x.Card).ToArray());
            Assert.Equal(new[] { ReturnCardError.None, ReturnCardError.NoForecaster, ReturnCardError.NoCapex }, list.Take(3).Select(x => x.Error).ToArray());
            Assert.Equal(before, Bytes(s));
            Assert.All(ProposalDecisionService.ReturnCardOptions(s, Request(ProposalDecisionKind.None, 1, 2)), x => Assert.Equal(ReturnCardError.Request, x.Error));
            WorldState hire = Create(0);
            hire.Governance.Proposals[0].Kind = ProposalKind.Training;
            AuthorityRule rule = hire.Governance.AuthorityRules[0];
            rule.Id = 2;
            rule.Kind = ProposalKind.Training;
            hire.Governance.AuthorityRules.Add(rule);
            Assert.All(ProposalDecisionService.ReturnCardOptions(hire, Request()), x => Assert.Equal(ReturnCardError.Personnel, x.Error));
            WorldState limit = Create(0);
            AtLimit(limit);
            Assert.All(ProposalDecisionService.ReturnCardOptions(limit, Request()), x => Assert.Equal(ReturnCardError.LimitReached, x.Error));
        }

        [Fact]
        public void ReturnCard_Invalid_IsRefusedWithoutConsumingCountWorkOrReservation()
        {
            WorldState s = Create(0);
            s.Governance.Reservations.Add(new BudgetReservation { ProposalId = 1 });
            byte[] before = Bytes(s);
            var req = Request(ProposalDecisionKind.Returned);
            req.ReturnCard = ReturnCardKind.Evidence;
            Assert.Equal(DecisionOutcome.ReturnCardInvalid, ProposalDecisionService.DecideByPresident(s, req));
            Assert.Equal(before, Bytes(s));
        }

        [Fact]
        public void ReturnCard_Quality_MovesTwentyPercentOfTheAdIncreaseToTheFirstCapex()
        {
            WorldState s = Create(0);
            ProposalState p = s.Governance.Proposals[0];
            p.Actions[0] = Ad(1500, 1000);
            p.Actions.Add(Capex(10000));
            var req = Request(ProposalDecisionKind.Returned);
            req.ReturnCard = ReturnCardKind.Quality;
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, req));
            ProposalState np = s.Governance.Proposals[1];
            Assert.Equal((ReturnCardKind.Quality, 1400), ((ReturnCardKind)np.ReturnCardId, np.Actions[0].RateBp));
            Assert.Equal(10000 + 100L * 1000000 / 3000, np.Actions[1].Amount.Raw);
            Assert.Equal(np.Actions[1].Amount.Raw, np.Forecast.CurrentQuarterSpend.Raw);
            s.Governance.ValidateFormat();
        }

        [Fact]
        public void ReturnCard_Quality_IsInvalidForAnAdCutOrATooSmallMove()
        {
            WorldState cut = Create(0);
            cut.Governance.Proposals[0].Actions[0] = Ad(900, 1000);
            cut.Governance.Proposals[0].Actions.Add(Capex(10000));
            Assert.Equal(ReturnCardError.NoAdIncrease, Reason(cut, cut.Governance.Proposals[0], ReturnCardKind.Quality));
            WorldState small = Create(0);
            small.Governance.Proposals[0].Actions[0] = Ad(1004, 1000);
            small.Governance.Proposals[0].Actions.Add(Capex(10000));
            Assert.Equal(ReturnCardError.TooSmall, Reason(small, small.Governance.Proposals[0], ReturnCardKind.Quality));
        }

        [Fact]
        public void ReturnCard_Evidence_HalvesTheGapBetweenShownAndTrueForecast_KeepingTheBundle()
        {
            WorldState s = GovernanceScenario.Start(1);
            ProposalState p = Consulted(s, x => x.Kind == ProposalKind.ChurnPrevention);
            ProposalForecast truth = ProposalEstimator.Default.EstimateOne(s, p);
            Assert.Equal(ReturnCardError.None, Reason(s, p, ReturnCardKind.Evidence));
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, CardRequest(s, p, ReturnCardKind.Evidence)));
            ProposalState np = s.Governance.Proposals.Last();
            Assert.Equal((p.Version + 1, ReturnCardKind.Evidence, ProposalStatus.Drafted), (np.Version, (ReturnCardKind)np.ReturnCardId, np.Status));
            Assert.Equal(p.Actions, np.Actions);
            Assert.Equal(truth.ShareDeltaBp + (p.Forecast.ShareDeltaBp - truth.ShareDeltaBp) / 2, np.Forecast.ShareDeltaBp);
            Assert.Equal(truth.ProfitMarginDeltaBp + (p.Forecast.ProfitMarginDeltaBp - truth.ProfitMarginDeltaBp) / 2, np.Forecast.ProfitMarginDeltaBp);
            s.Governance.ValidateFormat();
        }

        [Fact]
        public void ReturnCard_Quality_OnAFullWorld_ShiftsAdToCapexAndRebuildsSpend()
        {
            (WorldState s, ProposalState p) = SingleRegionOutOfCoverage();
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, CardRequest(s, p, ReturnCardKind.Quality)));
            ProposalState np = s.Governance.Proposals.Last();
            ProposalAction ad0 = p.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdSetAdBudget), ad1 = np.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdSetAdBudget);
            ProposalAction cx0 = p.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex), cx1 = np.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex);
            Assert.True(ad1.RateBp < ad0.RateBp && cx1.Amount.Raw > cx0.Amount.Raw);
            Assert.Equal(cx1.Amount.Raw, np.Forecast.CurrentQuarterSpend.Raw);
            Assert.Equal(ReturnCardKind.Quality, (ReturnCardKind)np.ReturnCardId);
        }

        [Fact]
        public void ReturnCard_Target_MovesAMisaimedBundleToTheMaxNeedTarget_AndIsInvalidWhenAlreadyThere()
        {
            (WorldState s, ProposalState p) = SingleRegionOutOfCoverage();
            // 似た案が束になる（32 点の 8）ので、1 地域の案が必要度の最大の地域とは限らない。最大でなければ先に札で最大の地域へ移す
            if (Reason(s, p, ReturnCardKind.Target) == ReturnCardError.None)
            {
                Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, CardRequest(s, p, ReturnCardKind.Target)));
                ProposalState moved = s.Governance.Proposals.Last();
                Assert.NotEqual(p.RegionId, moved.RegionId);
                Assert.Equal(moved.RegionId, moved.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex).Target0);
                return;
            }

            Assert.Equal(ReturnCardError.AlreadyBest, Reason(s, p, ReturnCardKind.Target));
            int best = p.RegionId, other = best == 0 ? 1 : 0;
            int at = p.Actions.FindIndex(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex);
            p.RegionId = other;
            ProposalAction capex = p.Actions[at];
            capex.Target0 = other;
            p.Actions[at] = capex;
            Assert.Equal(ReturnCardError.None, Reason(s, p, ReturnCardKind.Target));
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, CardRequest(s, p, ReturnCardKind.Target)));
            ProposalState np = s.Governance.Proposals.Last();
            Assert.Equal((best, best, ReturnCardKind.Target), (np.RegionId, np.Actions.Single(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex).Target0, (ReturnCardKind)np.ReturnCardId));
        }

        [Fact]
        public void ReturnCardId_SurvivesCloneAndSaveRoundTrip()
        {
            WorldState s = Create(0);
            s.Governance.Proposals[0].ReturnCardId = 3;
            Assert.Equal(3, s.Governance.Clone().Proposals[0].ReturnCardId);
            Assert.Equal(3, Serializer.FromCanonicalBytes(Bytes(s)).Governance.Proposals[0].ReturnCardId);
        }
    }
}

using System;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §6.1〜6.3: 変更（承認済み・未実行の親の全量置換）・訂正（空束）・事後（追認／不承認）・純関数
    public class AmendmentProposalsTests
    {
        private const int President = GovernanceBootstrap.ExecutiveOfficerId;

        private static DecisionOutcome Decide(WorldState s, ProposalState p, ProposalDecisionKind kind)
        {
            return ProposalDecisionService.DecideByPresident(s, new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version, ActorEmployeeId = President, ExpectedOfficerId = President,
                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = kind,
            });
        }

        // 専決を止め（限度 0）、社長の机にある稟議を 1 件承認して「承認済み・未実行」の親にする。誤りの抽選は外す
        private static (WorldState, ProposalState) WorldWithApprovedParent(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed);
            GovernanceState g = s.Governance;
            g.DelegationChiefPct = g.DelegationDirectorPct = g.DelegationExecutivePct = 0;
            foreach (ProposalState x in g.Proposals) { x.HasHiddenError = false; x.HiddenErrorKinds = 0; x.HiddenRevealKind = HiddenRevealKind.None; x.HiddenRevealDelay = 0; }
            foreach (ProposalState p in g.Proposals.Where(x => x.Status == ProposalStatus.Consulted).ToList())
                if (Decide(s, p, ProposalDecisionKind.Approved) == DecisionOutcome.Ok && p.Status == ProposalStatus.Approved && g.Reservations.Exists(r => r.ProposalId == p.Id)
                    && g.DecisionStates.Exists(d => d.ProposalId == p.Id && d.Version == p.Version && d.Kind == ProposalDecisionKind.Approved)) return (s, p);   // 取締役会待ち（総資産の 1% 超）は親にならない
            throw new InvalidOperationException("seed " + seed + ": 承認できる稟議が無い");
        }

        [Fact]
        public void Change_ReplacesTheUnexecutedParentOnApproval_AndOnlyThen()
        {
            var (s, parent) = WorldWithApprovedParent(1);
            GovernanceState g = s.Governance;
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out int id));
            ProposalState change = g.Proposals.Single(x => x.Id == id);
            Assert.Equal(ProposalPurpose.Change, change.Purpose);
            Assert.Equal(parent.Id, change.ParentProposalId);
            Assert.Equal(parent.Version, change.ParentVersion);
            Assert.Equal(AmendmentOutcome.Duplicate, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out _));
            // 起案・却下では親の予約も状態も変えない
            Assert.Equal(ProposalStatus.Approved, parent.Status);
            Assert.Contains(g.Reservations, r => r.ProposalId == parent.Id);
            Assert.Equal(DecisionOutcome.Ok, Decide(s, change, ProposalDecisionKind.Rejected));
            Assert.Equal(ProposalStatus.Approved, parent.Status);
            Assert.Contains(g.Reservations, r => r.ProposalId == parent.Id);

            // 却下の後に新しい変更を起こして承認すると、親の予約・実行対象が外れて変更だけが残る
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out int id2));
            ProposalState second = g.Proposals.Single(x => x.Id == id2);
            Assert.Equal(DecisionOutcome.Ok, Decide(s, second, ProposalDecisionKind.Approved));
            Assert.Equal(ProposalStatus.Returned, parent.Status);
            Assert.Equal(GovernanceFlow.ReasonReplaced, parent.ReturnReasonCardId);
            Assert.DoesNotContain(g.Reservations, r => r.ProposalId == parent.Id);
            Assert.Contains(g.Reservations, r => r.ProposalId == second.Id);
            Assert.Contains(g.Decisions, d => d.ProposalId == parent.Id && d.ExecutionResult == GovernanceFlow.ReasonReplaced);
            Assert.DoesNotContain(GovernanceFlow.PreviewQuarter(s), x => x.ProposalId == parent.Id);
        }

        [Fact]
        public void Change_IsRefusedWhenTheParentIsNoLongerPending_SoNothingExecutesTwice()
        {
            var (s, parent) = WorldWithApprovedParent(1);
            GovernanceState g = s.Governance;
            Assert.Equal(AmendmentOutcome.InvalidRequest, AmendmentProposals.CreateChange(s, parent.Id, new ProposalAction[0], out _));
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out int id));
            ProposalState change = g.Proposals.Single(x => x.Id == id);
            parent.Status = ProposalStatus.Executed;
            Assert.Equal(DecisionOutcome.InvalidStatus, Decide(s, change, ProposalDecisionKind.Approved));
            Assert.Equal(ProposalStatus.Executed, parent.Status);
            Assert.DoesNotContain(g.Reservations, r => r.ProposalId == change.Id);
            Assert.Equal(AmendmentOutcome.NotPending, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out _));
            Assert.Equal(AmendmentOutcome.NotFound, AmendmentProposals.CreateChange(s, 999999, parent.Actions, out _));
        }

        [Fact]
        public void ApprovedChange_RunsInstead_OfTheParent_AtTheQuarterEnd()
        {
            var (s, parent) = WorldWithApprovedParent(1);
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.CreateChange(s, parent.Id, parent.Actions, out int id));
            ProposalState change = s.Governance.Proposals.Single(x => x.Id == id);
            Assert.Equal(DecisionOutcome.Ok, Decide(s, change, ProposalDecisionKind.Approved));
            WorldState next = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            Assert.NotEqual(ProposalStatus.Executed, next.Governance.Proposals.Single(x => x.Id == parent.Id).Status);
            Assert.NotEqual(ProposalStatus.Approved, next.Governance.Proposals.Single(x => x.Id == change.Id).Status);
        }

        [Fact]
        public void ExPost_RatifyOrReject_IsExclusiveAndOnce_AndRatesByCause()
        {
            WorldState s = GovernanceScenario.Start(1);
            GovernanceState g = s.Governance;
            int cash = g.Reservations.Count;

            // 正当な緊急対応を追認: 手続き減点なし
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.SubmitExPost(s, 3, ProposalKind.LiquidityDefense, ExPostCause.Emergency, false, out int emergency));
            Assert.Equal(DecisionOutcome.Ok, AmendmentProposals.ResolveExPost(s, emergency, President, true));
            Assert.Equal(ControlRatingReasons.Initial, AmendmentProposals.ControlRatingOf(g, 3));
            Assert.Equal(DecisionOutcome.InvalidStatus, AmendmentProposals.ResolveExPost(s, emergency, President, false));
            Assert.Equal(ProposalStatus.Executed, g.Proposals.Single(x => x.Id == emergency).Status);

            // 回避可能な失念の追認: −4 が残る。同じ稟議の再解決・自己決裁は拒否
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.SubmitExPost(s, 3, ProposalKind.Renewal, ExPostCause.MissedDeadline, true, out int missed));
            Assert.Equal(DecisionOutcome.ActorMismatch, AmendmentProposals.ResolveExPost(s, missed, 3, true));
            Assert.Equal(DecisionOutcome.Ok, AmendmentProposals.ResolveExPost(s, missed, President, true));
            Assert.Equal(ControlRatingReasons.Initial - 4, AmendmentProposals.ControlRatingOf(g, 3));
            Assert.Equal(DecisionOutcome.InvalidStatus, AmendmentProposals.ResolveExPost(s, missed, President, true));
            Assert.Equal(ControlRatingReasons.Initial - 4, AmendmentProposals.ControlRatingOf(g, 3));

            // 回避可能な不承認: −4 に追加 −6
            Assert.Equal(AmendmentOutcome.Ok, AmendmentProposals.SubmitExPost(s, 4, ProposalKind.Renewal, ExPostCause.PrematureProcessing, true, out int rejected));
            Assert.Equal(DecisionOutcome.Ok, AmendmentProposals.ResolveExPost(s, rejected, President, false));
            Assert.Equal(ControlRatingReasons.Initial - 10, AmendmentProposals.ControlRatingOf(g, 4));
            Assert.Equal(ProposalStatus.Rejected, g.Proposals.Single(x => x.Id == rejected).Status);

            // 元操作は再実行しない（予約も実行の計画も増えない）
            Assert.Equal(cash, g.Reservations.Count);
            Assert.DoesNotContain(GovernanceFlow.PreviewQuarter(s), x => x.ProposalId == emergency || x.ProposalId == missed || x.ProposalId == rejected);
            Assert.Equal(AmendmentOutcome.InvalidRequest, AmendmentProposals.SubmitExPost(s, 3, ProposalKind.Renewal, ExPostCause.None, true, out _));
            Assert.Equal(AmendmentOutcome.InvalidRequest, AmendmentProposals.SubmitExPost(s, 999, ProposalKind.Renewal, ExPostCause.MissedDeadline, true, out _));
            Assert.Equal(DecisionOutcome.InvalidStatus, AmendmentProposals.ResolveExPost(s, g.Proposals.First(x => x.Purpose == ProposalPurpose.New).Id, President, true));
        }

        [Fact]
        public void ControlRating_StaysWithin0To100_AndIsPerOfficer()
        {
            WorldState s = GovernanceScenario.Start(1);
            GovernanceState g = s.Governance;
            for (int i = 0; i < 7; i++)
            {
                AmendmentProposals.SubmitExPost(s, 3, ProposalKind.Renewal, ExPostCause.MissedDeadline, true, out int id);
                AmendmentProposals.ResolveExPost(s, id, President, false);
            }

            Assert.Equal(0, AmendmentProposals.ControlRatingOf(g, 3));
            Assert.Equal(ControlRatingReasons.Initial, AmendmentProposals.ControlRatingOf(g, 4));
            Assert.All(g.ControlRatings, r => Assert.InRange(r.Value, 0, 100));
            g.ValidateFormat();
        }

        [Fact]
        public void ForgetAndEmergencyFormulas_HitTheSpecBoundaries()
        {
            Assert.Equal(90, AmendmentProposals.ForgetCare(100, 70));
            Assert.Equal(200, AmendmentProposals.ForgetBp(0, 0, 100, 0));
            Assert.Equal(6000, AmendmentProposals.ForgetBp(100, 100, 0, 0));
            Assert.Equal(0, AmendmentProposals.ForgetBp(0, 0, 100, 100));
            Assert.Equal(200 + 20 * 10 + 25 * 40 + 15 * 50 - 20 * 3, AmendmentProposals.ForgetBp(10, 40, 50, 3));
            Assert.Equal(80, AmendmentProposals.EmergencyChoicePct(100, 100, 0, 4));
            Assert.Equal(0, AmendmentProposals.EmergencyChoicePct(0, 0, 100, 0));
            Assert.Equal(29, AmendmentProposals.EmergencyChoicePct(50, 50, 50, 0));
        }

        [Fact]
        public void NewFields_SurviveCloneAndValidation_AndBadValuesAreRejected()
        {
            WorldState s = GovernanceScenario.Start(1);
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals[0];
            p.Purpose = ProposalPurpose.Correction; p.ParentProposalId = g.Proposals[1].Id; p.ParentVersion = 1;
            p.HasHiddenError = true; p.HiddenErrorKinds = HiddenErrorKinds.Written; p.HiddenRevealKind = HiddenRevealKind.AfterExecution; p.HiddenRevealDelay = 3; p.HiddenPhase = HiddenPhases.Scheduled;
            p.HiddenRevealQuarter = new TickIndex(9); p.CorrectionDueQuarter = new TickIndex(10); p.CorrectionDone = true; p.ExPostCause = ExPostCause.Emergency; p.ExPostAvoidable = true;
            g.ControlRatings.Clear(); g.RatingApplications.Clear(); g.HiddenChecks.Clear();
            g.ControlRatings.Add(new ControlRating { OfficerId = 1, Value = 70 });
            g.RatingApplications.Add(new ControlRatingApplication { OfficerId = 1, ProposalId = p.Id, Version = p.Version, Reason = 1, Delta = 1 });
            g.HiddenChecks.Add(new HiddenCheckState { ProposalId = p.Id, Version = p.Version, OfficerId = 1, Stage = ProposalReviewStage.Consultation, Confirmers = 3, ChanceBp = 3400 });
            g.EmergencyRules.Add(new EmergencyRule { Id = 1, EventKind = 1, Limit = new Money(5) });
            g.ValidateFormat();
            GovernanceState c = g.Clone();
            ProposalState cp = c.Proposals.Single(x => x.Id == p.Id);
            Assert.Equal((p.Purpose, p.ParentProposalId, p.ParentVersion, p.HasHiddenError, p.HiddenRevealDelay, p.HiddenPhase, p.HiddenRevealQuarter.Value, p.CorrectionDueQuarter.Value, p.CorrectionDone, p.ExPostCause, p.ExPostAvoidable),
                (cp.Purpose, cp.ParentProposalId, cp.ParentVersion, cp.HasHiddenError, cp.HiddenRevealDelay, cp.HiddenPhase, cp.HiddenRevealQuarter.Value, cp.CorrectionDueQuarter.Value, cp.CorrectionDone, cp.ExPostCause, cp.ExPostAvoidable));
            Assert.Single(c.ControlRatings); Assert.Single(c.RatingApplications); Assert.Single(c.HiddenChecks); Assert.Single(c.EmergencyRules);
            c.ControlRatings.Add(new ControlRating { OfficerId = 1, Value = 70 });
            Assert.Throws<InvalidOperationException>(() => c.ValidateFormat());
            GovernanceState d = g.Clone();
            d.HiddenChecks[0] = d.HiddenChecks[0] with { ChanceBp = 10001 };
            Assert.Throws<InvalidOperationException>(() => d.ValidateFormat());
            GovernanceState e = g.Clone();
            e.Proposals[0].ParentProposalId = 424242;
            Assert.Throws<InvalidOperationException>(() => e.ValidateFormat());
        }

        [Fact]
        public void Officers_HaveHonestyAndDiligence_InRange_AndTheOldTraitsAreUnchanged()
        {
            WorldState s = Carrier.Core.Economy.EstablishedStart.CreateFromSeed(3);
            Assert.All(s.Governance.Officers, o => { Assert.InRange(o.Honesty, 0, 100); Assert.InRange(o.Diligence, 0, 100); });
            Assert.Contains(s.Governance.Officers, o => o.Honesty != 0);
            Assert.Contains(s.Governance.Officers, o => o.Diligence != 0);
            Assert.Contains(s.Governance.Officers, o => o.Honesty != o.Diligence);
        }
    }
}

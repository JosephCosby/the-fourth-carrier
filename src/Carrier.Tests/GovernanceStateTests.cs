using System;
using System.Collections.Generic;
using Carrier.Core.Rng;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class GovernanceStateTests
    {
        [Fact]
        public void LegacyMode_SaveLoad_RemainsByteStableAcrossGovernanceAddition()
        {
            WorldState s = WorldState.CreateMinimal(97);
            byte[] before = Serializer.ToCanonicalBytes(s);
            SaveFile.DecodeResult decoded = SaveFile.Decode(SaveFile.Encode(s));
            Assert.NotNull(decoded.State);
            Assert.Equal(GovernanceMode.Legacy, decoded.State.GovernanceMode);
            Assert.Empty(decoded.State.Governance.Departments);
            Assert.Equal(before, Serializer.ToCanonicalBytes(decoded.State));
            Assert.DoesNotContain(Serializer.ToFieldSegments(s), x => x.Id >= 126 && x.Id <= 128);   // 統治の 3 欄だけ書かない（#129〜131 は書く・answer-pbr2 の U2）
        }

        [Fact]
        public void GovernanceState_Clone_DoesNotShareNestedMutableCollections()
        {
            var s = WorldState.CreateMinimal(97);
            s.GovernanceMode = GovernanceMode.Ringi;
            s.Governance.Proposals.Add(new ProposalState { Id = 1, Actions = { new ProposalAction { Sequence = 0 } } });
            s.Governance.Meeting.AgendaVoiceIds.Add(3);
            WorldState copy = s.Clone();
            copy.Governance.Proposals[0].Actions[0] = new ProposalAction { Sequence = 1 };
            copy.Governance.Meeting.AgendaVoiceIds.Add(4);
            Assert.Equal(0, s.Governance.Proposals[0].Actions[0].Sequence);
            Assert.Single(s.Governance.Meeting.AgendaVoiceIds);
        }

        [Fact]
        public void GovernanceState_RoundTrip_PreservesProposalAndMeeting()
        {
            WorldState s = WorldState.CreateMinimal(97);
            GovernanceFixture.ForCoverage(s);
            s.Governance.Proposals[0].SegmentId = 2;
            s.Governance.Proposals[0].Forecast.Width = 7;
            SaveFile.DecodeResult decoded = SaveFile.Decode(SaveFile.Encode(s));
            Assert.NotNull(decoded.State);
            Assert.Equal(GovernanceMode.Ringi, decoded.State.GovernanceMode);
            Assert.Equal(2, decoded.State.Governance.Proposals[0].SegmentId);
            Assert.Equal(7, decoded.State.Governance.Proposals[0].Forecast.Width);
            Assert.True(decoded.State.Governance.Meeting.IsConfirmed);
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(decoded.State));
        }

        [Fact]
        public void GovernanceState_InvalidRangeOrReference_IsRejected()
        {
            var g = new GovernanceState { RuleVersion = 1 };
            g.Departments.Add(new DepartmentState { Id = 1, Kind = DepartmentKind.Sales, Morale = 101 });
            Assert.Throws<InvalidOperationException>(() => g.ValidateFormat());
            g.Departments[0] = new DepartmentState { Id = 1, Kind = DepartmentKind.Sales };
            Assert.Throws<InvalidOperationException>(() => g.ValidateRingiConfiguration());
        }

        [Fact]
        public void DecisionContracts_AllNonDefault_RoundTripWithIdenticalCanonicalBytes()
        {
            WorldState s = WorldState.CreateMinimal(97);
            GovernanceFixture.ForCoverage(s);
            GovernanceState g = s.Governance;
            Assert.NotEmpty(g.DecisionStates);
            Assert.NotEmpty(g.ReviewCapacities);
            Assert.NotEmpty(g.ReviewReceipts);
            Assert.NotEmpty(g.Revisions);
            Assert.NotEmpty(g.BoardApprovals);
            Assert.NotEmpty(g.Circulations);
            Assert.NotEmpty(g.Opinions);
            Assert.NotEmpty(g.CirculationIdles);
            Assert.NotEmpty(g.RejectionSuppressions);
            Assert.NotEmpty(g.Proposals[0].ConsultationSnapshots);
            Assert.NotEmpty(g.Proposals[0].ActionKinds);
            Assert.NotEmpty(g.Proposals[0].ConditionSelections);

            SaveFile.DecodeResult decoded = SaveFile.Decode(SaveFile.Encode(s));

            Assert.NotNull(decoded.State);
            GovernanceState d = decoded.State.Governance;
            Assert.Equal(ProposalDecisionKind.WaitingBoard, d.DecisionStates[0].Kind);
            Assert.Equal(ProposalReviewStage.MandatoryReconsideration, d.ReviewReceipts[0].ReviewStage);
            Assert.Equal(3, d.Revisions[0].ReturnedCount);
            Assert.Equal(-5, d.Opinions[0].Adjustment);
            Assert.Equal(3, d.CirculationIdles[0].IdleQuarters);
            Assert.Equal(5, d.Proposals[0].ConditionSelections[0].Tenths);
            Assert.Equal(Serializer.ToCanonicalBytes(s), Serializer.ToCanonicalBytes(decoded.State));
        }

        [Fact]
        public void LegacyMode_CanonicalBytes_AreIndependentOfDecisionContracts()
        {
            WorldState legacy = WorldState.CreateMinimal(97);
            WorldState ringi = WorldState.CreateMinimal(97);
            GovernanceFixture.ForCoverage(ringi);
            ringi.GovernanceMode = GovernanceMode.Legacy;
            ringi.Governance = new GovernanceState();
            Assert.Equal(Serializer.ToCanonicalBytes(legacy), Serializer.ToCanonicalBytes(ringi));
            // 版 42（法人税の年度計算の欄 #145・#146 を足した後）で測った値と一致する（版 19 からは #129〜131 の会社別の CF・加入者の履歴と #132 の償却予定（版 29 でセルごと）を Legacy でも書くようにした分と、#133 の局の物量（版 31）・#134 の賃料（版 32）・#135 の国の大きさ（版 34）の分だけ変わった・answer-pbr2 の U2）。
            Assert.Equal("64e50efb485ff9c2e0fe2f60c7aea4682f959819fe94d26bd99481f9ae92d8d6", LegacyHash(legacy));
        }

        private static string LegacyHash(WorldState s)
        {
            using (var sha = System.Security.Cryptography.SHA256.Create())
            {
                return BitConverter.ToString(sha.ComputeHash(Serializer.ToCanonicalBytes(s))).Replace("-", "").ToLowerInvariant();
            }
        }

        [Theory]
        [InlineData("duplicate decision state")]
        [InlineData("returned count 4")]
        [InlineData("returned count -1")]
        [InlineData("tenths 0")]
        [InlineData("tenths 10")]
        [InlineData("condition missing action")]
        [InlineData("condition missing target")]
        [InlineData("condition other version")]
        [InlineData("decision state missing version")]
        [InlineData("decision state missing officer")]
        [InlineData("decision state missing rule")]
        [InlineData("decision state bad kind")]
        [InlineData("receipt missing proposal")]
        [InlineData("receipt missing officer")]
        [InlineData("receipt duplicate")]
        [InlineData("receipt bad stage")]
        [InlineData("capacity duplicate")]
        [InlineData("revision duplicate")]
        [InlineData("revision missing series")]
        [InlineData("board duplicate")]
        [InlineData("board missing version")]
        [InlineData("circulation missing officer")]
        [InlineData("circulation duplicate")]
        [InlineData("opinion out of range")]
        [InlineData("opinion duplicate")]
        [InlineData("idle duplicate officer")]
        [InlineData("idle missing officer")]
        [InlineData("idle negative")]
        [InlineData("suppression duplicate")]
        [InlineData("snapshot missing officer")]
        public void DecisionContracts_InvalidState_IsRejectedByValidateFormat(string defect)
        {
            WorldState s = WorldState.CreateMinimal(97);
            GovernanceFixture.ForCoverage(s);
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals[0];
            switch (defect)
            {
                case "duplicate decision state": g.DecisionStates.Add(g.DecisionStates[0]); break;
                case "returned count 4": g.Revisions[0] = With(g.Revisions[0], 4); break;
                case "returned count -1": g.Revisions[0] = With(g.Revisions[0], -1); break;
                case "tenths 0": p.ConditionSelections[0] = Tenths(p.ConditionSelections[0], 0); break;
                case "tenths 10": p.ConditionSelections[0] = Tenths(p.ConditionSelections[0], 10); break;
                case "condition missing action": { ConditionSelection c = p.ConditionSelections[0]; c.ActionId = 99; p.ConditionSelections[0] = c; } break;
                case "condition missing target": { ConditionSelection c = p.ConditionSelections[0]; c.TargetId = 99; p.ConditionSelections[0] = c; } break;
                case "condition other version": { ConditionSelection c = p.ConditionSelections[0]; c.Version = 2; p.ConditionSelections[0] = c; } break;
                case "decision state missing version": { ProposalDecisionState x = g.DecisionStates[0]; x.Version = 9; g.DecisionStates[0] = x; } break;
                case "decision state missing officer": { ProposalDecisionState x = g.DecisionStates[0]; x.DeciderOfficerId = 99; g.DecisionStates[0] = x; } break;
                case "decision state missing rule": { ProposalDecisionState x = g.DecisionStates[0]; x.AppliedRuleId = 99; g.DecisionStates[0] = x; } break;
                case "decision state bad kind": { ProposalDecisionState x = g.DecisionStates[0]; x.Kind = (ProposalDecisionKind)99; g.DecisionStates[0] = x; } break;
                case "receipt missing proposal": { ProposalReviewReceipt x = g.ReviewReceipts[0]; x.ProposalId = 99; g.ReviewReceipts[0] = x; } break;
                case "receipt missing officer": { ProposalReviewReceipt x = g.ReviewReceipts[0]; x.OfficerId = 99; g.ReviewReceipts[0] = x; } break;
                case "receipt duplicate": { ProposalReviewReceipt x = g.ReviewReceipts[0]; x.Points = 9; g.ReviewReceipts.Add(x); } break;
                case "receipt bad stage": { ProposalReviewReceipt x = g.ReviewReceipts[0]; x.ReviewStage = (ProposalReviewStage)99; g.ReviewReceipts[0] = x; } break;
                case "capacity duplicate": g.ReviewCapacities.Add(g.ReviewCapacities[0]); break;
                case "revision duplicate": g.Revisions.Add(g.Revisions[0]); break;
                case "revision missing series": { ProposalRevisionState x = g.Revisions[0]; x.SeriesId = 99; g.Revisions[0] = x; } break;
                case "board duplicate": g.BoardApprovals.Add(g.BoardApprovals[0]); break;
                case "board missing version": { BoardApprovalState x = g.BoardApprovals[0]; x.Version = 9; g.BoardApprovals[0] = x; } break;
                case "circulation missing officer": { CirculationState x = g.Circulations[0]; x.OfficerId = 99; g.Circulations[0] = x; } break;
                case "circulation duplicate": g.Circulations.Add(g.Circulations[0]); break;
                case "opinion out of range": { OpinionState x = g.Opinions[0]; x.Adjustment = 6; g.Opinions[0] = x; } break;
                case "opinion duplicate": g.Opinions.Add(g.Opinions[0]); break;
                case "idle duplicate officer": g.CirculationIdles.Add(g.CirculationIdles[0]); break;
                case "idle missing officer": { OfficerCirculationIdle x = g.CirculationIdles[0]; x.OfficerId = 99; g.CirculationIdles[0] = x; } break;
                case "idle negative": { OfficerCirculationIdle x = g.CirculationIdles[0]; x.IdleQuarters = -1; g.CirculationIdles[0] = x; } break;
                case "suppression duplicate": g.RejectionSuppressions.Add(g.RejectionSuppressions[0]); break;
                case "snapshot missing officer": { ProposalConsultationSnapshot x = p.ConsultationSnapshots[0]; x.OfficerId = 99; p.ConsultationSnapshots[0] = x; } break;
                default: throw new InvalidOperationException(defect);
            }
            Assert.Throws<InvalidOperationException>(() => g.ValidateFormat());
            Assert.Throws<InvalidOperationException>(() => SaveFile.Encode(s));
        }

        private static ProposalRevisionState With(ProposalRevisionState x, int returned)
        {
            x.ReturnedCount = returned;
            return x;
        }

        private static ConditionSelection Tenths(ConditionSelection x, int tenths)
        {
            x.Tenths = tenths;
            return x;
        }

        [Fact]
        public void GovernanceState_RngKeys_AreIsolatedFromExistingStreams()
        {
            ulong before = Rng.Draw(97, StreamId.AiBehavior, 1, 2, 3, 4, 5);
            ulong governance = Rng.Draw(97, StreamId.Governance, 1, 2, 3, 4, 5);
            Assert.Equal(before, Rng.Draw(97, StreamId.AiBehavior, 1, 2, 3, 4, 5));
            Assert.Equal(governance, Rng.Draw(97, StreamId.Governance, 1, 2, 3, 4, 5));
            Assert.NotEqual(before, governance);
        }
    }

    internal static class GovernanceFixture
    {
        public static void ForCoverage(WorldState s)
        {
            GovernanceState g = new GovernanceState { GeneratedThroughTick = new TickIndex(1), Meeting = new MeetingState { IsConfirmed = true, MeetingTick = new TickIndex(1) }, NextDepartmentId = 9, NextOfficerId = 9, NextVoiceId = 2, NextProposalId = 2, NextProposalSeriesId = 2, RuleVersion = 1, DelegationChiefPct = 20, DelegationDirectorPct = 10, DelegationExecutivePct = 30 };
            for (int i = 1; i <= 8; i++)
            {
                int kind = i % 8;
                g.Departments.Add(new DepartmentState { Id = i, Kind = (DepartmentKind)kind, RegionId = kind % 6, ParentDepartmentId = 1, LeaderOfficerId = i, EmployeeCount = 1, Morale = 1, RequiredWork = 1, TrainingCoverage = 1, WorkplaceAging = 1, ProposalWorkPoints = 1, BudgetGuide = new Money(1), ProposalWorkAvailable = 1, ProposalWorkConsumed = 1, ProposalWorkOverdraft = 1, LastCauseAverage = 1 });
                g.Officers.Add(new OfficerState { Id = i, DepartmentId = i, Rank = OfficerRank.Director, Analysis = 1, Execution = 1, Coordination = 1, Management = 1, Listening = 1, SalesExpertise = 1, NetworkExpertise = 1, CustomerCareExpertise = 1, HumanResourcesExpertise = 1, FinanceExpertise = 1, StrategyLegalExpertise = 1, Boldness = 1, Optimism = 1, Empathy = 1, Caution = 1, Loyalty = 1, Ambition = 1, TenureQuarters = 1, Specialist = true, Honesty = 1, Diligence = 1 });
            }
            g.Voices.Add(new EmployeeVoice { Id = 1, DepartmentId = 1, RegionId = 1, Kind = VoiceKind.Understaffed, RaisedTick = new TickIndex(1), Strength = 1, DurationQuarters = 1, UnaddressedQuarters = 1, AgendaUntilTick = new TickIndex(1), RelatedProposalId = 1, TextTemplateId = 1 });
            g.CustomerSignals.Add(new CustomerSignal { RegionId = 1, Kind = SignalKind.Underground, Weakness = 1, PreviousDelta = 1, EvidenceKind = 1, IsEstimated = true, IsKnown = true });
            g.Proposals.Add(new ProposalState { Id = 1, SeriesId = 1, Version = 1, DraftedTick = new TickIndex(1), DrafterOfficerId = 1, LeadDepartmentId = 1, RelatedDepartmentIds = new List<int> { 1 }, Kind = ProposalKind.CoreRegionAcquisition, TitleTemplateId = 1, ReasonTemplateId = 1, VoiceIds = new List<int> { 1 }, ReputationIds = new List<int> { 1 }, RegionId = 1, SegmentId = 1, DueTick = new TickIndex(2), Actions = new List<ProposalAction> { new ProposalAction { Sequence = 1, CommandId = 1, Target0 = 1, Target1 = 1, Quantity = 1, Amount = new Money(1), RateBp = 1, OrganizationEffect = OrganizationEffectKind.Hire, OrganizationTargetId = 1 } }, Forecast = new ProposalForecast { CurrentQuarterSpend = new Money(1), FourQuarterSpend = new Money(1), FixedCostDelta = new Money(1), RevenueLoss = new Money(1), CapitalLocked = new Money(1), AuthorityAmount = new Money(1), ProfitMarginDeltaBp = 1, ShareDeltaBp = 1, QualityDelta = 1, CostDelta = new Money(1), CashFlowDelta = new Money(1), MoraleDelta = 1, Width = 1, AssumptionTemplateId = 1 }, Consultations = new List<ConsultationState> { new ConsultationState { DepartmentId = 1, OfficerId = 2, Score = 1, Verdict = 1, ConcernTemplateId = 1, EvidenceKey = 1 } }, ApprovalRouteOfficerIds = new List<int> { 2 }, Status = ProposalStatus.Approved, ConditionCardId = 1, ReturnReasonCardId = 1, DeciderOfficerId = 2, DecisionReasonTemplateId = 1, DecidedTick = new TickIndex(2) });
            g.AuthorityRules.Add(new AuthorityRule { Id = 1, Kind = ProposalKind.CoreRegionAcquisition, Rank = OfficerRank.Director, Limit = new Money(1), Jurisdiction = DepartmentKind.Network, RequiredConsultationMask = 1, PresidentReserved = true, EffectiveFrom = new TickIndex(1), EffectiveUntil = new TickIndex(2) });
            g.Policies.Add(new PolicyCard { Id = 1, PolicyKind = 1, RegionId = 1, Strength = 1, EffectiveTick = new TickIndex(1), ExpiresTick = new TickIndex(2) });
            g.Decisions.Add(new DecisionHistory { ProposalId = 1, Version = 1, FinalStatus = ProposalStatus.Approved, DeciderOfficerId = 2, AuthorityAmount = new Money(1), AuthorityRuleId = 1, ReasonTemplateId = 1, Tick = new TickIndex(2), ExecutionResult = 1 });
            g.Reservations.Add(new BudgetReservation { ProposalId = 1, Cash = new Money(1), Procurement = new Money(1), DisposalBookValue = new Money(1), ShareAuthorization = 1 });
            g.Meeting.AgendaVoiceIds.Add(1);
            g.Meeting.ConfirmedPolicies.Add(new PolicyCard { Id = 2, PolicyKind = 1, RegionId = 1, Strength = 1, EffectiveTick = new TickIndex(1), ExpiresTick = new TickIndex(2) });
            ProposalState p = g.Proposals[0];
            p.ConsultationSnapshots.Add(new ProposalConsultationSnapshot { OfficerId = 2, Error = -3, EffectiveAnalysis = 4, PolicyAlignment = 5, Risk = 6, EmpathyOtherMorale = 7, Score = -8 });
            p.ActionKinds.Add(9);
            p.BaselineVersion = 1;
            p.SubjectiveCompanyScore = 11;
            p.OriginalProposalId = 1;
            p.RevisionStateId = 12;
            p.ReturnCardId = 3;
            p.ConditionSelections.Add(new ConditionSelection { ProposalId = 1, Version = 1, ActionId = 1, TargetId = 1, Tenths = 5, Verb = 2 });
            // §6 変更・訂正・事後と隠れた誤り（親は同じ版の別の稟議 2）
            g.Proposals.Add(new ProposalState { Id = 2, SeriesId = 2, Version = 1, DraftedTick = new TickIndex(1), DrafterOfficerId = 1, LeadDepartmentId = 1, Kind = ProposalKind.CoreRegionAcquisition, DueTick = new TickIndex(2) });
            p.Purpose = ProposalPurpose.Change; p.ParentProposalId = 2; p.ParentVersion = 1; p.HasHiddenError = true; p.HiddenErrorKinds = HiddenErrorKinds.Written;
            p.HiddenRevealKind = HiddenRevealKind.AfterExecution; p.HiddenRevealDelay = 1; p.HiddenPhase = HiddenPhases.Scheduled; p.HiddenRevealQuarter = new TickIndex(1);
            p.HiddenDiscovererId = 2; p.HiddenDiscoveredQuarter = new TickIndex(1); p.HiddenLossKnown = true; p.HiddenLoss = new Money(1);
            p.CorrectionDueQuarter = new TickIndex(1); p.CorrectionDone = true; p.ExPostCause = ExPostCause.Emergency; p.ExPostAvoidable = true;
            g.ControlRatings.Add(new ControlRating { OfficerId = 2, Value = 50 });
            g.RatingApplications.Add(new ControlRatingApplication { OfficerId = 2, ProposalId = 1, Version = 1, Reason = ControlRatingReasons.Discoverer, Delta = -3 });
            g.HiddenChecks.Add(new HiddenCheckState { ProposalId = 1, Version = 1, OfficerId = 2, Stage = ProposalReviewStage.MandatoryReconsideration, Confirmers = 1, PriorApprovals = 1, Final = true, ChanceBp = 5, Found = true });
            g.EmergencyRules.Add(new EmergencyRule { Id = 1, EventKind = 1, Limit = new Money(1), EffectiveFrom = new TickIndex(1), EffectiveUntil = new TickIndex(2) });
            p.PresidentRequested = true;
            g.PendingRequests.Add(new PresidentRequest { Kind = PresidentRequestKind.Hire, RegionId = 2, DepartmentId = 3, ScalePct = 150 });
            g.DecisionStates.Add(new ProposalDecisionState { ProposalId = 1, Version = 1, Kind = ProposalDecisionKind.WaitingBoard, DeciderOfficerId = 2, AuthorityAmount = new Money(3), AppliedRuleId = 1, DecidedTick = new TickIndex(2), ReviewPointsSpent = 4, ReasonTemplateId = 5, HardViolationKey = 6, ConditionBaseVersion = 7, BoardApprovalId = 8 });
            g.ReviewCapacities.Add(new OfficerReviewCapacity { OfficerId = 2, Quarter = new TickIndex(1), UsedPoints = 3, MandatoryDebt = 4, UsedFraction = 5 });
            g.ReviewReceipts.Add(new ProposalReviewReceipt { ProposalId = 1, Version = 1, OfficerId = 2, ReviewStage = ProposalReviewStage.MandatoryReconsideration, Points = 3, IsMandatory = true });
            g.Revisions.Add(new ProposalRevisionState { SeriesId = 1, Quarter = new TickIndex(1), ReturnedCount = 3, HeldSinceQuarter = new TickIndex(2), HoldReasonId = 4, HoldMoraleAppliedQuarter = new TickIndex(3), OriginalProposalId = 1 });
            g.BoardApprovals.Add(new BoardApprovalState { ProposalId = 1, Version = 1, AuthorityAmount = new Money(5), ConditionDigest = 6, AppliedRuleId = 1, Status = 2 });
            g.Circulations.Add(new CirculationState { ProposalId = 1, Version = 1, OfficerId = 2, CirculatedQuarter = new TickIndex(1), ViewedQuarter = new TickIndex(2), ObjectionDueQuarter = new TickIndex(3), UnreadClosedQuarter = new TickIndex(4) });
            g.Opinions.Add(new OpinionState { ProposalId = 1, OfficerId = 2, Kind = ProposalKind.LiquidityDefense, SubmittedQuarter = new TickIndex(1), Adjustment = -5 });
            g.CirculationIdles.Add(new OfficerCirculationIdle { OfficerId = 2, IdleQuarters = 3, LastEvaluatedQuarter = new TickIndex(4) });
            g.RejectionSuppressions.Add(new RejectionSuppression { SeriesId = 1, RejectedQuarter = new TickIndex(1), NeedAtRejection = 20, DueTickAtRejection = new TickIndex(5) });
            s.GovernanceMode = GovernanceMode.Ringi;
            s.Governance = g;
        }
    }
}

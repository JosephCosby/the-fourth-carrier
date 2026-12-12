using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §6.4: 書面誤りの率・確認の深さ・見落としの監督減点・露見の流れ（実行の後の統制評価と訂正稟議）
    public class HiddenErrorTests
    {
        [Fact]
        public void WrittenErrorRate_MatchesTheSpecExampleAndClips()
        {
            Assert.Equal(1050, HiddenError.WrittenErrorBp(50, 50, 50));
            Assert.Equal(200, HiddenError.WrittenErrorBp(100, 100, 0));
            Assert.Equal(1900, HiddenError.WrittenErrorBp(0, 0, 100));
            Assert.Equal(1900, HiddenError.WrittenErrorBp(0, 0, 500));
        }

        [Fact]
        public void ConfirmationChain_TwoConsultantsThenDecider_Is34_29_10Percent_AndAbout42PercentSurvive()
        {
            int c1 = HiddenError.DetectBp(HiddenError.ConfirmDepthBp(50, 50, 50, 50, 5), 3, 0, 0);
            int c2 = HiddenError.DetectBp(HiddenError.ConfirmDepthBp(50, 50, 50, 50, 5), 3, 1, 0);
            int d = HiddenError.DetectBp(HiddenError.ConfirmDepthBp(50, 50, 50, 50, -5), 3, 2, 2);
            Assert.Equal(3400, c1);
            Assert.Equal(2900, c2);
            Assert.Equal(1000, d);
            double survive = (1 - c1 / 10000.0) * (1 - c2 / 10000.0) * (1 - d / 10000.0);
            Assert.InRange(survive, 0.41, 0.43);
        }

        [Fact]
        public void DetectionChance_IsClippedTo5To90Percent()
        {
            Assert.Equal(500, HiddenError.DetectBp(HiddenError.ConfirmDepthBp(0, 0, 0, 100, -5), 5, 4, 2));
            Assert.Equal(9000, HiddenError.DetectBp(HiddenError.ConfirmDepthBp(100, 100, 100, 0, 5), 1, 0, 0));
        }

        [Fact]
        public void SupervisionPenalty_ThreeStages_IsMinus1_2_4()
        {
            Assert.Equal(1, HiddenError.SupervisionPenalty(0, 3, false));
            Assert.Equal(2, HiddenError.SupervisionPenalty(1, 3, false));
            Assert.Equal(4, HiddenError.SupervisionPenalty(2, 3, true));
            Assert.Equal(4, HiddenError.SupervisionPenalty(9, 2, true));
            Assert.Equal(1, HiddenError.SupervisionPenalty(0, 1, false));
        }

        [Fact]
        public void Utilization_IsTheCumulativeShareOfTheQuarterlyAvailablePoints()
        {
            Assert.Equal(33, HiddenError.Utilization(new DepartmentState { ProposalWorkAvailable = 5400, ProposalWorkConsumed = 1800 }));
            Assert.Equal(66, HiddenError.Utilization(new DepartmentState { ProposalWorkAvailable = 5400, ProposalWorkConsumed = 3600 }));
            Assert.Equal(100, HiddenError.Utilization(new DepartmentState { ProposalWorkAvailable = 1800, ProposalWorkConsumed = 3600 }));
            Assert.Equal(100, HiddenError.Utilization(new DepartmentState()));
        }

        [Fact]
        public void CorrectionTiming_FollowsH_AtTheBoundaries()
        {
            Assert.Equal(0, HiddenError.CorrectionOffset(150));
            Assert.Equal(1, HiddenError.CorrectionOffset(149));
            Assert.Equal(1, HiddenError.CorrectionOffset(50));
            Assert.Equal(2, HiddenError.CorrectionOffset(49));
        }

        [Fact]
        public void Generation_DrawsHiddenErrorsDeterministically_AndFixesTheRevealOnce()
        {
            int total = 0, flagged = 0;
            for (int seed = 1; seed <= 3; seed++)
            {
                WorldState a = GovernanceScenario.Start(seed);
                WorldState b = GovernanceScenario.Start(seed);
                Assert.Equal(a.Governance.Proposals.Select(Signature), b.Governance.Proposals.Select(Signature));
                foreach (ProposalState p in a.Governance.Proposals.Where(x => x.Version == 1 && x.Purpose == ProposalPurpose.New))
                {
                    total++;
                    if (!p.HasHiddenError) { Assert.Equal(HiddenRevealKind.None, p.HiddenRevealKind); continue; }
                    flagged++;
                    Assert.Equal(HiddenErrorKinds.Written, p.HiddenErrorKinds);
                    if (p.HiddenRevealKind == HiddenRevealKind.AtExecution) Assert.Equal(0, p.HiddenRevealDelay);
                    else Assert.InRange(p.HiddenRevealDelay, 1, 4);
                }
            }

            Assert.True(total > 0);
            Assert.True(flagged < total, "全件が誤りありは書面誤りの率（2〜25%）に合わない");
        }

        private static (int, bool, int, int) Signature(ProposalState p) => (p.Id, p.HasHiddenError, (int)p.HiddenRevealKind, p.HiddenRevealDelay);

        // 社長の決裁の段は確かめない: 誤りのある版を最大の確認力で承認しても、必ず承認になり、確認の記録も発見者も作らない
        [Fact]
        public void PresidentApproval_NeverChecks_AndKeepsTheErrorForLater()
        {
            WorldState baseWorld = GovernanceScenario.Start(1);
            ProposalState any = baseWorld.Governance.Proposals.First(x => x.Status == ProposalStatus.Consulted);
            for (int series = 1000; series < 1060; series++)
            {
                WorldState s = baseWorld.Clone();
                GovernanceState g = s.Governance;
                ProposalState p = g.Proposals.Find(x => x.Id == any.Id)!;
                MaxOfficer(g, GovernanceBootstrap.ExecutiveOfficerId);
                p.SeriesId = series; p.HasHiddenError = true; p.HiddenErrorKinds = HiddenErrorKinds.Written; p.HiddenRevealKind = HiddenRevealKind.AfterExecution; p.HiddenRevealDelay = 2;
                int before = g.Proposals.Count;
                Assert.Equal(DecisionOutcome.Ok, Approve(s, p));
                Assert.Equal(ProposalStatus.Approved, p.Status);
                Assert.True(p.HasHiddenError);
                Assert.Equal(0, p.HiddenDiscovererId);
                Assert.Equal(before, g.Proposals.Count);
                Assert.DoesNotContain(g.HiddenChecks, c => c.ProposalId == p.Id && c.Stage == ProposalReviewStage.Decision);
            }
        }

        // 実行された誤りは露見期に処理される: 起案者 −4・見落とした確認者へ監督減点・訂正稟議（空束）。二度目の期首でも評価は重ならない
        [Fact]
        public void ExecutedError_IsRevealedInItsQuarter_RatesPeopleOnce_AndStartsAnEmptyCorrection()
        {
            WorldState s = GovernanceScenario.Start(1);
            GovernanceState g = s.Governance;
            ProposalState p = g.Proposals.First(x => x.Status == ProposalStatus.Consulted);
            OfficerState drafter = g.Officers.First(o => o.Id == p.DrafterOfficerId);
            int di = g.Officers.FindIndex(o => o.Id == drafter.Id);
            g.Officers[di] = drafter with { Honesty = 100, Caution = 50, Ambition = 0 };
            MaxOfficer(g, GovernanceBootstrap.ExecutiveOfficerId, 0);
            p.HasHiddenError = true; p.HiddenErrorKinds = HiddenErrorKinds.Written; p.HiddenRevealKind = HiddenRevealKind.AtExecution; p.HiddenRevealDelay = 0;
            // 合議で見落とした確認者（社長の決裁は確かめないので、見落とした記録は合議の人にだけ残る）
            g.HiddenChecks.Add(new HiddenCheckState { ProposalId = p.Id, Version = p.Version, OfficerId = GovernanceBootstrap.ExecutiveOfficerId, Stage = ProposalReviewStage.Consultation, Confirmers = 3, PriorApprovals = 2, Final = false, ChanceBp = 1000, Found = false });
            p.SeriesId = 5000;
            Assert.Equal(DecisionOutcome.Ok, Approve(s, p));
            Assert.Equal(ProposalStatus.Approved, p.Status);
            BoardApprovesIfWaiting(s, p);
            int quarter = s.Tick.Value;
            WorldState next = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            ProposalState done = next.Governance.Proposals.First(x => x.Id == p.Id);
            Assert.Equal(ProposalStatus.Executed, done.Status);
            Assert.Equal(HiddenPhases.Revealed, done.HiddenPhase);
            Assert.Equal(quarter, done.HiddenDiscoveredQuarter.Value);
            Assert.False(done.HiddenLossKnown);
            GovernanceState ng = next.Governance;
            Assert.Equal(HiddenError.OriginatorPenalty, ng.RatingApplications.Single(a => a.OfficerId == done.DrafterOfficerId && a.Reason == ControlRatingReasons.Originator).Delta);
            Assert.Equal(-HiddenError.SupervisionPenalty(2, 3, false), ng.RatingApplications.Single(a => a.OfficerId == GovernanceBootstrap.ExecutiveOfficerId && a.Reason == ControlRatingReasons.Supervisor).Delta);
            // H=2×100+50−0=250 ≥ 150 は発見期内に提出（+2）。空束の訂正稟議が親に結ばれる
            ProposalState correction = ng.Proposals.Single(x => x.Purpose == ProposalPurpose.Correction && x.ParentProposalId == p.Id);
            Assert.Empty(correction.Actions);
            Assert.False(correction.HasHiddenError);
            Assert.True(done.CorrectionDone);
            Assert.Equal(2, ng.RatingApplications.Single(a => a.ProposalId == p.Id && a.Reason == ControlRatingReasons.SelfCorrection).Delta);
            int applications = ng.RatingApplications.Count;
            HiddenError.Step(next);
            Assert.Equal(applications, ng.RatingApplications.Count);
            Assert.Equal(ng.Proposals.Count(x => x.Purpose == ProposalPurpose.Correction), 1);
            // 空束の訂正は機械検証の違反にならず、承認すると何も実行せず期末に実行済みになる（現金・世界は動かない）
            Assert.Equal(DecisionOutcome.Ok, Approve(next, correction));
            Assert.Equal(ProposalStatus.Approved, correction.Status);
            WorldState after = GovernanceFlow.RunQuarter(next, GovernanceScenario.NoCommands).Next;
            Assert.Equal(ProposalStatus.Executed, after.Governance.Proposals.Single(x => x.Id == correction.Id).Status);
        }

        // 総資産の 1% を超える設備投資は社長の決裁の後に取締役会の議案になる（ProposalPresidentDecision.IsBoardMatter・GovernanceFlowTests と同じ）。
        // 隠れた誤りの露見を見る試験なので、取締役会で承認して実行できる状態にしてから回す
        private static void BoardApprovesIfWaiting(WorldState s, ProposalState p)
        {
            if (s.Governance.DecisionStates.Exists(x => x.ProposalId == p.Id && x.Version == p.Version && x.Kind == ProposalDecisionKind.WaitingBoard))
                Assert.Equal(DecisionOutcome.Ok, GovernanceFlow.ResolveBoard(s, p.Id, true));
        }

        private static void MaxOfficer(GovernanceState g, int id, int management = 100)
        {
            int i = g.Officers.FindIndex(o => o.Id == id);
            g.Officers[i] = g.Officers[i] with { Diligence = 100, Analysis = 100, SalesExpertise = 100, NetworkExpertise = 100, CustomerCareExpertise = 100, HumanResourcesExpertise = 100, FinanceExpertise = 100, StrategyLegalExpertise = 100, Management = management == 0 ? g.Officers[i].Management : management };
        }

        private static DecisionOutcome Approve(WorldState s, ProposalState p)
        {
            return ProposalDecisionService.DecideByPresident(s, new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version,
                ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Approved,
            });
        }
    }
}

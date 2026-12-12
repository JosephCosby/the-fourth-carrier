using System;
using System.Collections.Generic;

namespace Carrier.Core.Model
{
    public enum GovernanceMode { Legacy = 0, Ringi = 1 }
    public enum DepartmentKind { Sales, Network, CustomerCare, HumanResources, Finance, StrategyLegal, SalesPlanning, Secretariat }
    public enum OfficerRank { SectionChief, Director, ExecutiveOfficer }
    public enum ProposalStatus { Drafted, Consulted, WaitingPresident, WaitingDelegated, Approved, Executed, ReviseAfterCondition, Returned, Rejected, WaitingReDecision }
    public enum VoiceKind { Overwork, Understaffed, WorkplaceAging, TrainingGap, ComplaintFatigue }
    public enum SignalKind { Indoor, Underground, Congestion, NoService }
    public enum ProposalKind { CoreRegionAcquisition = 1, LowPriceService = 2, ValueUpgrade = 3, CompetitorCounter = 4, CongestionRelief = 7, Promotion = 20, OutOfCoverageExpansion = 8, ChurnPrevention = 10, LiquidityDefense = 15, CapitalRaise = 17, ShareholderReturn = 18, RegulatoryCompliance = 22, SpectrumAcquisition = 23, CapitalIncrease = 24, PriceRevision = 25, CostReview = 26, Hire = 12, Training = 13, Renewal = 14, ExternalHire = 21, AdIncrease = 27, LoanRepayment = 28 }
    public enum OrganizationEffectKind { None, Hire, Train, Appoint, ChangeAuthority, Renew }

    public struct DepartmentState
    {
        public int Id;
        public DepartmentKind Kind;
        public int RegionId;
        public int ParentDepartmentId;
        public int LeaderOfficerId;
        public int EmployeeCount;
        public int Morale;
        public int RequiredWork;
        public int TrainingCoverage;
        public int WorkplaceAging;
        public int ProposalWorkPoints;
        // 当期の利用可能な起案点（期首持越＋当期付与・上限適用後）と、当期の消費済み（提出・改訂）。書面誤りの U_d の元（ringi-spec §6.4）
        public int ProposalWorkAvailable;
        public int ProposalWorkConsumed;
        // 起案点の借越（差し戻しの改訂の点が足りず先に使った分）。次の期の付与から先に返し、残る間は新規の起案を止める（ringi-spec §4 の「不足」・54 点の 105）
        public int ProposalWorkOverdraft;
        // 前の期の平均原因値（§11.2 の原因改善幅の元・まだ無ければ -1）
        public int LastCauseAverage;
        public Money BudgetGuide;

    }
    public struct OfficerState
    {
        public int Id;
        public int DepartmentId;
        public OfficerRank Rank;
        public int Analysis;
        public int Execution;
        public int Coordination;
        public int Management;
        public int Listening;
        public int SalesExpertise;
        public int NetworkExpertise;
        public int CustomerCareExpertise;
        public int HumanResourcesExpertise;
        public int FinanceExpertise;
        public int StrategyLegalExpertise;
        public int Boldness;
        public int Optimism;
        public int Empathy;
        public int Caution;
        public int Loyalty;
        public int Ambition;
        // 勤続の期数（初期は人物の入社年度から・OrganizationStep.Run が毎期 +1）。部長の増員の候補条件 勤続 4 期（R-041）
        public int TenureQuarters;
        // 主任専門員（専決・審査の枠を持たない専門職・Rank は課長相当）。昇進で部長になると偽に戻る
        public bool Specialist;
        public int Honesty;
        public int Diligence;
    }
    public struct EmployeeVoice
    {
        public int Id;
        public int DepartmentId;
        public int RegionId;
        public VoiceKind Kind;
        public TickIndex RaisedTick;
        public int Strength;
        public int DurationQuarters;
        public int UnaddressedQuarters;
        public TickIndex AgendaUntilTick;
        public int RelatedProposalId;
        public int TextTemplateId;
    }
    // 部署の着任と研修中（ringi-spec §12.1 次期着任・着任期 50%・翌期 100%・研修中 80%）。PendingHires は実行した期の採用でまだ居ない人、NewHires は今の期に着任した人（員数に含む・作業は半分）。
    // 研修を実行した期は TrainingThisQuarter。OrganizationStep.Run が読んで進める。どれも 0 の部署は行を持たない（保存は任意欄 #139・版 35〜38 のセーブは行なしで読む）
    public struct DepartmentStaffing
    {
        public int DepartmentId;
        public int PendingHires;
        public int NewHires;
        public bool TrainingThisQuarter;
    }
    // 中途の課長採用の候補（ringi-spec §12.1 外部管理職採用・候補 3 人を期首固定）。起案の確定で束の Appoint 行から書く（ExternalHire.Record）。
    // PersonKey は市場の席の人物キー（束の OrganizationTargetId）。YearIndex は起案した年度（0 始まり・最初の年度の 1 期目を除いた数え）。配属先は起案時に最も負荷の高かった部署（保存は任意欄 #141）
    public struct ExternalHireCandidate
    {
        public int PersonKey;
        public int YearIndex;
        public int DepartmentId;
        public int Slot;
        public int Score10;
    }
    // 役員 Id → 人物キー（席の表に無い役員の人を引く表・保存は任意欄 #142）。着任の期は採用を実行した期の次
    public struct OfficerPersonRecord
    {
        public int OfficerId;
        public int PersonKey;
        public TickIndex ArrivalTick;
    }
    // 会議に載せた声への人事総務部長の返事（ringi-spec §11.1・97-ringi-design 309 行「起案／調査中／見送り理由」）。載せた次の期の起案の後に 1 回だけ書く（声 1 件に 1 行・後の返事で上書き）
    public struct VoiceReplyRecord
    {
        public int VoiceId;
        public VoiceReplyKind Reply;
        public TickIndex ReplyTick;
        public VoiceDeclineReason DeclineReason;
    }
    public enum VoiceReplyKind { None, Drafted, Investigating, Declined }
    // 見送りの理由: 声がまだ弱い（拾う強度に届かない）／今期は他の声と案件を先にした（拾う抽選に外れた）
    public enum VoiceDeclineReason { None, TooWeak, OtherPriority }
    public struct CustomerSignal
    {
        public int RegionId;
        public SignalKind Kind;
        public int Weakness;
        public int PreviousDelta;
        public int EvidenceKind;
        public bool IsEstimated;
        public bool IsKnown;
    }
    public struct ProposalAction
    {
        public int Sequence;
        public int CommandId;
        public int Target0;
        public int Target1;
        public long Quantity;
        public Money Amount;
        public int RateBp;
        public OrganizationEffectKind OrganizationEffect;
        public int OrganizationTargetId;
    }
    public struct ProposalForecast
    {
        public Money CurrentQuarterSpend;
        public Money FourQuarterSpend;
        public Money FixedCostDelta;
        public Money RevenueLoss;
        public Money CapitalLocked;
        public Money AuthorityAmount;
        public int ProfitMarginDeltaBp;
        public int ShareDeltaBp;
        public int QualityDelta;
        public Money CostDelta;
        public Money CashFlowDelta;
        public int MoraleDelta;
        public int Width;
        public int AssumptionTemplateId;
    }
    public struct ConsultationState
    {
        public int DepartmentId;
        public int OfficerId;
        public int Score;
        public int Verdict;
        public int ConcernTemplateId;
        public int EvidenceKey;
    }
    public sealed class ProposalState
    {
        public int Id;
        public int SeriesId;
        public int Version;
        public TickIndex DraftedTick;
        public int DrafterOfficerId;
        public int LeadDepartmentId;
        public List<int> RelatedDepartmentIds = new List<int>();
        public ProposalKind Kind;
        public int TitleTemplateId;
        public int ReasonTemplateId;
        public List<int> VoiceIds = new List<int>();
        public List<int> ReputationIds = new List<int>();
        public int RegionId;
        public int SegmentId;
        public TickIndex DueTick;
        public List<ProposalAction> Actions = new List<ProposalAction>();
        public ProposalForecast Forecast;
        public List<ConsultationState> Consultations = new List<ConsultationState>();
        public List<int> ApprovalRouteOfficerIds = new List<int>();
        public ProposalStatus Status;
        public int ConditionCardId;
        public int ReturnReasonCardId;
        // §6 変更・訂正・事後と、隠れた誤り。Purpose の既定は New
        public ProposalPurpose Purpose;
        public int ParentProposalId;
        public int ParentVersion;
        public bool HasHiddenError;
        public int HiddenErrorKinds;
        public HiddenRevealKind HiddenRevealKind;
        public int HiddenRevealDelay;
        public int HiddenPhase;
        public TickIndex HiddenRevealQuarter;
        public int HiddenDiscovererId;
        public TickIndex HiddenDiscoveredQuarter;
        public bool HiddenLossKnown;
        public Money HiddenLoss;
        public TickIndex CorrectionDueQuarter;
        public bool CorrectionDone;
        public ExPostCause ExPostCause;
        public bool ExPostAvoidable;
        public int DeciderOfficerId;
        public int DecisionReasonTemplateId;
        public TickIndex DecidedTick;
        public List<ProposalConsultationSnapshot> ConsultationSnapshots = new List<ProposalConsultationSnapshot>();
        public List<int> ActionKinds = new List<int>();
        public int BaselineVersion;
        public int SubjectiveCompanyScore;
        public int OriginalProposalId;
        public int RevisionStateId;
        public List<ConditionSelection> ConditionSelections = new List<ConditionSelection>();

        internal void CopyAmendmentFrom(ProposalState s)
        {
            Purpose = s.Purpose; ParentProposalId = s.ParentProposalId; ParentVersion = s.ParentVersion; HasHiddenError = s.HasHiddenError; HiddenErrorKinds = s.HiddenErrorKinds;
            HiddenRevealKind = s.HiddenRevealKind; HiddenRevealDelay = s.HiddenRevealDelay; HiddenPhase = s.HiddenPhase; HiddenRevealQuarter = s.HiddenRevealQuarter;
            HiddenDiscovererId = s.HiddenDiscovererId; HiddenDiscoveredQuarter = s.HiddenDiscoveredQuarter; HiddenLossKnown = s.HiddenLossKnown; HiddenLoss = s.HiddenLoss;
            CorrectionDueQuarter = s.CorrectionDueQuarter; CorrectionDone = s.CorrectionDone; ExPostCause = s.ExPostCause; ExPostAvoidable = s.ExPostAvoidable; PresidentRequested = s.PresidentRequested;
        }
        // 社長が秘書を通して頼んで書かせた稟議（社長指示）。専決にかけず社長の机に来る。差し戻しの新版にも引き継ぐ（CopyAmendmentFrom）
        public bool PresidentRequested;
        // 社長が差し戻しで選んだ理由の札（ReturnCardKind）。この新版を作った札で、札なしの差し戻し・初版は 0。ReturnReasonCardId（実行時の差し戻し理由）とは別の欄
        public int ReturnCardId;
    }
    public struct AuthorityRule
    {
        public int Id;
        public ProposalKind Kind;
        public OfficerRank Rank;
        public Money Limit;
        public DepartmentKind Jurisdiction;
        public int RequiredConsultationMask;
        public bool PresidentReserved;
        public TickIndex EffectiveFrom;
        public TickIndex EffectiveUntil;
    }
    public struct PolicyCard
    {
        public int Id;
        public int PolicyKind;
        public int RegionId;
        public int Strength;
        public TickIndex EffectiveTick;
        public TickIndex ExpiresTick;
    }
    public struct BudgetReservation
    {
        public int ProposalId;
        public Money Cash;
        public Money Procurement;
        public Money DisposalBookValue;
        public long ShareAuthorization;
    }
    public struct DecisionHistory
    {
        public int ProposalId;
        public int Version;
        public ProposalStatus FinalStatus;
        public int DeciderOfficerId;
        public Money AuthorityAmount;
        public int AuthorityRuleId;
        public int ReasonTemplateId;
        public TickIndex Tick;
        public int ExecutionResult;
    }
    public sealed class MeetingState
    {
        public bool IsConfirmed;
        public TickIndex MeetingTick;
        public List<int> AgendaVoiceIds = new List<int>();
        public List<PolicyCard> ConfirmedPolicies = new List<PolicyCard>();
    }

    // 社長が秘書に頼む稟議の中身（ProposalGenerator.CheckRequest・DraftRequest）。DepartmentId は採用の配属先（ほかは 0）。ScalePct は標準の額に掛ける割合（50・100・150）
    public enum PresidentRequestKind { Congestion = 1, Coverage = 2, Acquisition = 3, Churn = 4, Funding = 5, Hire = 6, Quality = 7, AdIncrease = 8, LoanRepayment = 9 }
    public struct PresidentRequest
    {
        public PresidentRequestKind Kind;
        public int RegionId;
        public int DepartmentId;
        public int ScalePct;
    }

    public sealed class GovernanceState
    {
        public List<DepartmentState> Departments = new List<DepartmentState>();
        public List<OfficerState> Officers = new List<OfficerState>();
        public List<EmployeeVoice> Voices = new List<EmployeeVoice>();
        public List<CustomerSignal> CustomerSignals = new List<CustomerSignal>();
        public List<ProposalState> Proposals = new List<ProposalState>();
        public List<AuthorityRule> AuthorityRules = new List<AuthorityRule>();
        public List<PolicyCard> Policies = new List<PolicyCard>();
        public List<DecisionHistory> Decisions = new List<DecisionHistory>();
        public List<ProposalDecisionState> DecisionStates = new List<ProposalDecisionState>();
        public List<OfficerReviewCapacity> ReviewCapacities = new List<OfficerReviewCapacity>();
        public List<ProposalReviewReceipt> ReviewReceipts = new List<ProposalReviewReceipt>();
        public List<ProposalRevisionState> Revisions = new List<ProposalRevisionState>();
        public List<BoardApprovalState> BoardApprovals = new List<BoardApprovalState>();
        public List<CirculationState> Circulations = new List<CirculationState>();
        public List<OpinionState> Opinions = new List<OpinionState>();
        public List<OfficerCirculationIdle> CirculationIdles = new List<OfficerCirculationIdle>();
        public List<RejectionSuppression> RejectionSuppressions = new List<RejectionSuppression>();
        public List<ProposalSeriesKey> SeriesKeys = new List<ProposalSeriesKey>();
        public List<DepartmentStaffing> Staffing = new List<DepartmentStaffing>();
        public List<VoiceReplyRecord> VoiceReplies = new List<VoiceReplyRecord>();
        public List<ExternalHireCandidate> HireCandidates = new List<ExternalHireCandidate>();
        public List<OfficerPersonRecord> OfficerPeople = new List<OfficerPersonRecord>();
        public List<BudgetReservation> Reservations = new List<BudgetReservation>();
        public List<ControlRating> ControlRatings = new List<ControlRating>();
        public List<ControlRatingApplication> RatingApplications = new List<ControlRatingApplication>();
        public List<HiddenCheckState> HiddenChecks = new List<HiddenCheckState>();
        public List<EmergencyRule> EmergencyRules = new List<EmergencyRule>();
        // 政権待ちの印と回した事（#153・PL-13〜15）。系列ごと
        public List<Carrier.Core.Governance.RegimeWaitRecord> RegimeWaits = new List<Carrier.Core.Governance.RegimeWaitRecord>();
        // 社長が頼んだが部署の起案点が足りず、次の期の起案でほかの候補より先に書かせる稟議（ProposalGenerator.DraftQueuedRequests）
        public List<PresidentRequest> PendingRequests = new List<PresidentRequest>();
        public TickIndex GeneratedThroughTick;
        public MeetingState Meeting = new MeetingState();
        public int NextDepartmentId;
        public int NextOfficerId;
        public int NextVoiceId;
        public int NextProposalId;
        public int NextProposalSeriesId;
        public int RuleVersion;
        // 専決の限度の割合（%・課長・部長・執行役員）。限度額＝ringi-spec §7.1 の表 × U × 割合（ProposalDelegation）。取締役会の改定で変わり、次の期から効く
        public int DelegationChiefPct;
        public int DelegationDirectorPct;
        public int DelegationExecutivePct;
        // 可決した改定（次の期の初めに上の 3 つへ写す・-1 は改定なし）
        public int PendingChiefPct = -1;
        public int PendingDirectorPct = -1;
        public int PendingExecutivePct = -1;

        public GovernanceState Clone()
        {
            var d = (GovernanceState)MemberwiseClone();
            d.Departments = new List<DepartmentState>(Departments);
            d.Officers = new List<OfficerState>(Officers);
            d.Voices = new List<EmployeeVoice>(Voices);
            d.CustomerSignals = new List<CustomerSignal>(CustomerSignals);
            d.AuthorityRules = new List<AuthorityRule>(AuthorityRules);
            d.Policies = new List<PolicyCard>(Policies);
            d.Decisions = new List<DecisionHistory>(Decisions);
            d.DecisionStates = new List<ProposalDecisionState>(DecisionStates);
            d.ReviewCapacities = new List<OfficerReviewCapacity>(ReviewCapacities);
            d.ReviewReceipts = new List<ProposalReviewReceipt>(ReviewReceipts);
            d.Revisions = new List<ProposalRevisionState>(Revisions);
            d.BoardApprovals = new List<BoardApprovalState>(BoardApprovals);
            d.Circulations = new List<CirculationState>(Circulations);
            d.Opinions = new List<OpinionState>(Opinions);
            d.CirculationIdles = new List<OfficerCirculationIdle>(CirculationIdles);
            d.RejectionSuppressions = new List<RejectionSuppression>(RejectionSuppressions);
            d.SeriesKeys = new List<ProposalSeriesKey>(SeriesKeys);
            d.Staffing = new List<DepartmentStaffing>(Staffing);
            d.VoiceReplies = new List<VoiceReplyRecord>(VoiceReplies);
            d.HireCandidates = new List<ExternalHireCandidate>(HireCandidates);
            d.OfficerPeople = new List<OfficerPersonRecord>(OfficerPeople);
            d.Reservations = new List<BudgetReservation>(Reservations);
            d.ControlRatings = new List<ControlRating>(ControlRatings);
            d.RatingApplications = new List<ControlRatingApplication>(RatingApplications);
            d.HiddenChecks = new List<HiddenCheckState>(HiddenChecks);
            d.EmergencyRules = new List<EmergencyRule>(EmergencyRules);
            d.PendingRequests = new List<PresidentRequest>(PendingRequests);
            d.RegimeWaits = new List<Carrier.Core.Governance.RegimeWaitRecord>(RegimeWaits);
            d.Meeting = new MeetingState { IsConfirmed = Meeting.IsConfirmed, MeetingTick = Meeting.MeetingTick, AgendaVoiceIds = new List<int>(Meeting.AgendaVoiceIds), ConfirmedPolicies = new List<PolicyCard>(Meeting.ConfirmedPolicies) };
            d.Proposals = new List<ProposalState>();
            foreach (ProposalState p in Proposals) d.Proposals.Add(new ProposalState { Id = p.Id, SeriesId = p.SeriesId, Version = p.Version, DraftedTick = p.DraftedTick, DrafterOfficerId = p.DrafterOfficerId, LeadDepartmentId = p.LeadDepartmentId, RelatedDepartmentIds = new List<int>(p.RelatedDepartmentIds), Kind = p.Kind, TitleTemplateId = p.TitleTemplateId, ReasonTemplateId = p.ReasonTemplateId, VoiceIds = new List<int>(p.VoiceIds), ReputationIds = new List<int>(p.ReputationIds), RegionId = p.RegionId, SegmentId = p.SegmentId, DueTick = p.DueTick, Actions = new List<ProposalAction>(p.Actions), Forecast = p.Forecast, Consultations = new List<ConsultationState>(p.Consultations), ApprovalRouteOfficerIds = new List<int>(p.ApprovalRouteOfficerIds), Status = p.Status, ConditionCardId = p.ConditionCardId, ReturnReasonCardId = p.ReturnReasonCardId, DeciderOfficerId = p.DeciderOfficerId, DecisionReasonTemplateId = p.DecisionReasonTemplateId, DecidedTick = p.DecidedTick, ConsultationSnapshots = new List<ProposalConsultationSnapshot>(p.ConsultationSnapshots), ActionKinds = new List<int>(p.ActionKinds), BaselineVersion = p.BaselineVersion, SubjectiveCompanyScore = p.SubjectiveCompanyScore, OriginalProposalId = p.OriginalProposalId, RevisionStateId = p.RevisionStateId, ConditionSelections = new List<ConditionSelection>(p.ConditionSelections), ReturnCardId = p.ReturnCardId });
            for (int i = 0; i < Proposals.Count; i++) d.Proposals[i].CopyAmendmentFrom(Proposals[i]);
            return d;
        }

        public void Normalize()
        {
            Departments.Sort((a, b) => a.Id.CompareTo(b.Id));
            Officers.Sort((a, b) => a.Id.CompareTo(b.Id));
            Voices.Sort((a, b) => a.Id.CompareTo(b.Id));
            CustomerSignals.Sort((a, b) => a.RegionId != b.RegionId ? a.RegionId.CompareTo(b.RegionId) : a.Kind.CompareTo(b.Kind));
            Proposals.Sort((a, b) => a.Id.CompareTo(b.Id));
            AuthorityRules.Sort((a, b) => a.Id.CompareTo(b.Id));
            Policies.Sort((a, b) => a.Id.CompareTo(b.Id));
            Decisions.Sort((a, b) => a.ProposalId != b.ProposalId ? a.ProposalId.CompareTo(b.ProposalId) : a.Version.CompareTo(b.Version));
            DecisionStates.Sort((a, b) => a.ProposalId != b.ProposalId ? a.ProposalId.CompareTo(b.ProposalId) : a.Version.CompareTo(b.Version));
            ReviewCapacities.Sort((a, b) => a.OfficerId != b.OfficerId ? a.OfficerId.CompareTo(b.OfficerId) : a.Quarter.Value.CompareTo(b.Quarter.Value));
            ReviewReceipts.Sort(CompareReceipts);
            Revisions.Sort((a, b) => a.SeriesId != b.SeriesId ? a.SeriesId.CompareTo(b.SeriesId) : a.Quarter.Value.CompareTo(b.Quarter.Value));
            BoardApprovals.Sort((a, b) => a.ProposalId != b.ProposalId ? a.ProposalId.CompareTo(b.ProposalId) : a.Version.CompareTo(b.Version));
            Circulations.Sort(CompareCirculations);
            Opinions.Sort((a, b) => a.OfficerId != b.OfficerId ? a.OfficerId.CompareTo(b.OfficerId) : a.Kind.CompareTo(b.Kind));
            CirculationIdles.Sort((a, b) => a.OfficerId.CompareTo(b.OfficerId));
            RejectionSuppressions.Sort((a, b) => a.SeriesId.CompareTo(b.SeriesId));
            SeriesKeys.Sort((a, b) => a.SeriesId != b.SeriesId ? a.SeriesId.CompareTo(b.SeriesId) : a.RegionId.CompareTo(b.RegionId));
            Staffing.Sort((a, b) => a.DepartmentId.CompareTo(b.DepartmentId));
            VoiceReplies.Sort((a, b) => a.VoiceId.CompareTo(b.VoiceId));
            HireCandidates.Sort((a, b) => a.PersonKey.CompareTo(b.PersonKey));
            OfficerPeople.Sort((a, b) => a.OfficerId.CompareTo(b.OfficerId));
            RegimeWaits.Sort((a, b) => a.SeriesId.CompareTo(b.SeriesId));
            Reservations.Sort((a, b) => a.ProposalId.CompareTo(b.ProposalId));
            NormalizeAmendments();
            Meeting.AgendaVoiceIds.Sort();
            Meeting.ConfirmedPolicies.Sort((a, b) => a.Id.CompareTo(b.Id));
            for (int i = 0; i < Proposals.Count; i++)
            {
                ProposalState p = Proposals[i];
                p.RelatedDepartmentIds.Sort();
                p.VoiceIds.Sort();
                p.ReputationIds.Sort();
                p.Actions.Sort((a, b) => a.Sequence.CompareTo(b.Sequence));
                p.Consultations.Sort((a, b) => a.DepartmentId.CompareTo(b.DepartmentId));
                p.ApprovalRouteOfficerIds.Sort();
                p.ConsultationSnapshots.Sort((a, b) => a.OfficerId.CompareTo(b.OfficerId));
                p.ConditionSelections.Sort(CompareSelections);
            }
        }

        private static int CompareReceipts(ProposalReviewReceipt a, ProposalReviewReceipt b)
        {
            if (a.ProposalId != b.ProposalId) return a.ProposalId.CompareTo(b.ProposalId);
            if (a.Version != b.Version) return a.Version.CompareTo(b.Version);
            if (a.OfficerId != b.OfficerId) return a.OfficerId.CompareTo(b.OfficerId);
            return a.ReviewStage.CompareTo(b.ReviewStage);
        }

        private static int CompareCirculations(CirculationState a, CirculationState b)
        {
            if (a.ProposalId != b.ProposalId) return a.ProposalId.CompareTo(b.ProposalId);
            if (a.Version != b.Version) return a.Version.CompareTo(b.Version);
            return a.OfficerId.CompareTo(b.OfficerId);
        }

        private static int CompareSelections(ConditionSelection a, ConditionSelection b)
        {
            if (a.ActionId != b.ActionId) return a.ActionId.CompareTo(b.ActionId);
            if (a.TargetId != b.TargetId) return a.TargetId.CompareTo(b.TargetId);
            if (a.Verb != b.Verb) return a.Verb.CompareTo(b.Verb);
            return a.Tenths.CompareTo(b.Tenths);
        }

        public void ValidateFormat()
        {
            RequireLists();
            Unique(Departments, x => x.Id, "department"); Unique(Officers, x => x.Id, "officer"); Unique(Voices, x => x.Id, "voice"); Unique(Proposals, x => x.Id, "proposal"); Unique(AuthorityRules, x => x.Id, "rule");
            for (int i = 0; i < Departments.Count; i++) { DepartmentState x = Departments[i]; if (x.Id <= 0 || !Enum.IsDefined(typeof(DepartmentKind), x.Kind) || x.RegionId < -1 || x.RegionId >= Dim.Markets || x.EmployeeCount < 0 || x.RequiredWork < 0 || x.ProposalWorkPoints < 0) Bad("department"); Score(x.Morale); Score(x.TrainingCoverage); Score(x.WorkplaceAging); }
            for (int i = 0; i < Officers.Count; i++) { OfficerState x = Officers[i]; if (x.Id <= 0 || !Enum.IsDefined(typeof(OfficerRank), x.Rank) || x.TenureQuarters < 0) Bad("officer"); Score(x.Analysis); Score(x.Execution); Score(x.Coordination); Score(x.Management); Score(x.Listening); Score(x.SalesExpertise); Score(x.NetworkExpertise); Score(x.CustomerCareExpertise); Score(x.HumanResourcesExpertise); Score(x.FinanceExpertise); Score(x.StrategyLegalExpertise); Score(x.Boldness); Score(x.Optimism); Score(x.Empathy); Score(x.Caution); Score(x.Loyalty); Score(x.Ambition); }
            for (int i = 0; i < Voices.Count; i++) { EmployeeVoice x = Voices[i]; if (x.Id <= 0 || !Enum.IsDefined(typeof(VoiceKind), x.Kind) || x.DurationQuarters < 0 || x.UnaddressedQuarters < 0) Bad("voice"); Score(x.Strength); }
            for (int i = 0; i < CustomerSignals.Count; i++) { CustomerSignal x = CustomerSignals[i]; if (x.RegionId < 0 || x.RegionId >= Dim.Markets || !Enum.IsDefined(typeof(SignalKind), x.Kind) || (!x.IsKnown && x.Weakness != 0)) Bad("signal"); Score(x.Weakness); }
            for (int i = 0; i < Proposals.Count; i++) { ProposalState x = Proposals[i]; if (x == null || x.Id <= 0 || x.SeriesId <= 0 || x.Version <= 0 || !Enum.IsDefined(typeof(ProposalKind), x.Kind) || !Enum.IsDefined(typeof(ProposalStatus), x.Status) || x.Forecast.Width < 0 || x.ReturnCardId < 0 || x.ReturnCardId > 4) Bad("proposal"); Require(x.RelatedDepartmentIds, "proposal departments"); Require(x.VoiceIds, "proposal voices"); Require(x.ReputationIds, "proposal reputation"); Require(x.Actions, "proposal actions"); Require(x.Consultations, "proposal consultations"); Require(x.ApprovalRouteOfficerIds, "proposal route"); for (int j = 0; j < x.Actions.Count; j++) if (!Enum.IsDefined(typeof(OrganizationEffectKind), x.Actions[j].OrganizationEffect) || (x.Actions[j].CommandId == 0 && x.Actions[j].OrganizationEffect == OrganizationEffectKind.None)) Bad("action"); }
            for (int i = 0; i < AuthorityRules.Count; i++) { AuthorityRule x = AuthorityRules[i]; if (x.Id <= 0 || !Enum.IsDefined(typeof(ProposalKind), x.Kind) || !Enum.IsDefined(typeof(OfficerRank), x.Rank) || !Enum.IsDefined(typeof(DepartmentKind), x.Jurisdiction) || x.Limit.Raw < 0 || (x.EffectiveUntil.Value != 0 && x.EffectiveFrom.Value > x.EffectiveUntil.Value)) Bad("rule"); }
            for (int i = 0; i < Policies.Count; i++) { PolicyCard x = Policies[i]; if (x.Id <= 0 || x.RegionId < -1 || x.RegionId >= Dim.Markets || x.Strength < 1 || x.Strength > 3 || (x.ExpiresTick.Value != 0 && x.EffectiveTick.Value > x.ExpiresTick.Value)) Bad("policy"); }
            for (int i = 0; i < Reservations.Count; i++) if (Reservations[i].Cash.Raw < 0 || Reservations[i].Procurement.Raw < 0 || Reservations[i].DisposalBookValue.Raw < 0 || Reservations[i].ShareAuthorization < 0) Bad("reservation");
            if (RuleVersion < 1) Bad("RuleVersion");
            if (DelegationChiefPct < 0 || DelegationDirectorPct < 0 || DelegationExecutivePct < 0 || PendingChiefPct < -1 || PendingDirectorPct < -1 || PendingExecutivePct < -1) Bad("delegation");
            ValidateDecisionContracts();
            ValidateAmendments();
        }

        private void NormalizeAmendments()
        {
            ControlRatings.Sort((a, b) => a.OfficerId.CompareTo(b.OfficerId));
            RatingApplications.Sort((a, b) => a.OfficerId != b.OfficerId ? a.OfficerId.CompareTo(b.OfficerId) : a.ProposalId != b.ProposalId ? a.ProposalId.CompareTo(b.ProposalId) : a.Version != b.Version ? a.Version.CompareTo(b.Version) : a.Reason.CompareTo(b.Reason));
            HiddenChecks.Sort((a, b) => a.ProposalId != b.ProposalId ? a.ProposalId.CompareTo(b.ProposalId) : a.Version != b.Version ? a.Version.CompareTo(b.Version) : a.Stage != b.Stage ? a.Stage.CompareTo(b.Stage) : a.OfficerId.CompareTo(b.OfficerId));
            EmergencyRules.Sort((a, b) => a.Id.CompareTo(b.Id));
        }

        private void ValidateAmendments()
        {
            Require(ControlRatings, "ControlRatings"); Require(RatingApplications, "RatingApplications"); Require(HiddenChecks, "HiddenChecks"); Require(EmergencyRules, "EmergencyRules");
            var officers = new HashSet<int>();
            for (int i = 0; i < Officers.Count; i++) { officers.Add(Officers[i].Id); Score(Officers[i].Honesty); Score(Officers[i].Diligence); }
            var proposals = new HashSet<int>(); var versions = new HashSet<long>();
            for (int i = 0; i < Proposals.Count; i++) { proposals.Add(Proposals[i].Id); versions.Add(PairKey(Proposals[i].Id, Proposals[i].Version)); }
            for (int i = 0; i < Departments.Count; i++) if (Departments[i].ProposalWorkAvailable < 0 || Departments[i].ProposalWorkConsumed < 0 || Departments[i].ProposalWorkOverdraft < 0) Bad("department work");
            for (int i = 0; i < Proposals.Count; i++)
            {
                ProposalState x = Proposals[i];
                if (!Enum.IsDefined(typeof(ProposalPurpose), x.Purpose) || !Enum.IsDefined(typeof(HiddenRevealKind), x.HiddenRevealKind) || !Enum.IsDefined(typeof(ExPostCause), x.ExPostCause)) Bad("proposal purpose");
                if (x.ParentProposalId != 0 && (!proposals.Contains(x.ParentProposalId) || x.ParentProposalId == x.Id || x.ParentVersion < 1)) Bad("proposal parent");
                if (x.ParentProposalId == 0 && x.Purpose == ProposalPurpose.Correction) Bad("correction without parent");
                if (x.HiddenErrorKinds < 0 || x.HiddenErrorKinds > 3 || (x.HasHiddenError && x.HiddenErrorKinds == 0) || (!x.HasHiddenError && x.HiddenRevealKind != HiddenRevealKind.None)) Bad("hidden error");
                if (x.HiddenRevealDelay < 0 || x.HiddenRevealDelay > 4 || (x.HiddenRevealKind == HiddenRevealKind.AtExecution && x.HiddenRevealDelay != 0) || x.HiddenPhase < HiddenPhases.Pending || x.HiddenPhase > HiddenPhases.Revealed || x.HiddenLoss.Raw < 0 || (!x.HiddenLossKnown && x.HiddenLoss.Raw != 0)) Bad("hidden error field");
                if (x.HiddenDiscovererId != 0 && !officers.Contains(x.HiddenDiscovererId)) Bad("hidden discoverer");
            }
            var ratings = new HashSet<int>();
            for (int i = 0; i < ControlRatings.Count; i++) if (!officers.Contains(ControlRatings[i].OfficerId) || !ratings.Add(ControlRatings[i].OfficerId) || ControlRatings[i].Value < 0 || ControlRatings[i].Value > 100) Bad("control rating");
            var applied = new HashSet<string>();
            for (int i = 0; i < RatingApplications.Count; i++)
            {
                ControlRatingApplication x = RatingApplications[i];
                if (!officers.Contains(x.OfficerId) || !proposals.Contains(x.ProposalId) || x.Reason < 1 || !applied.Add(x.OfficerId + ":" + x.ProposalId + ":" + x.Version + ":" + x.Reason)) Bad("rating application");
            }
            var checks = new HashSet<string>();
            for (int i = 0; i < HiddenChecks.Count; i++)
            {
                HiddenCheckState x = HiddenChecks[i];
                if (!versions.Contains(PairKey(x.ProposalId, x.Version)) || !officers.Contains(x.OfficerId) || !Enum.IsDefined(typeof(ProposalReviewStage), x.Stage) || x.Confirmers < 1 || x.PriorApprovals < 0 || x.ChanceBp < 0 || x.ChanceBp > 10000 || !checks.Add(x.ProposalId + ":" + x.Version + ":" + (int)x.Stage + ":" + x.OfficerId)) Bad("hidden check");
            }
            var rules = new HashSet<int>();
            for (int i = 0; i < EmergencyRules.Count; i++)
            {
                EmergencyRule x = EmergencyRules[i];
                if (x.Id <= 0 || !rules.Add(x.Id) || x.Limit.Raw < 0 || (x.EffectiveUntil.Value != 0 && x.EffectiveFrom.Value > x.EffectiveUntil.Value)) Bad("emergency rule");
            }
        }

        private static long PairKey(int a, int b) { return ((long)a << 32) | (uint)b; }

        private static bool AddPair(Dictionary<long, HashSet<long>> map, long outer, long inner)
        {
            if (!map.ContainsKey(outer)) map[outer] = new HashSet<long>();
            return map[outer].Add(inner);
        }

        private void ValidateDecisionContracts()
        {
            var officers = new HashSet<int>();
            for (int i = 0; i < Officers.Count; i++) officers.Add(Officers[i].Id);
            var rules = new HashSet<int>();
            for (int i = 0; i < AuthorityRules.Count; i++) rules.Add(AuthorityRules[i].Id);
            var proposalIds = new HashSet<int>();
            var versions = new HashSet<long>();
            var series = new HashSet<int>();
            for (int i = 0; i < Proposals.Count; i++)
            {
                proposalIds.Add(Proposals[i].Id);
                versions.Add(PairKey(Proposals[i].Id, Proposals[i].Version));
                series.Add(Proposals[i].SeriesId);
            }

            for (int i = 0; i < Proposals.Count; i++)
            {
                ProposalState p = Proposals[i];
                Require(p.ConsultationSnapshots, "proposal snapshots");
                Require(p.ActionKinds, "proposal action kinds");
                Require(p.ConditionSelections, "proposal conditions");
                if (p.BaselineVersion < 0 || p.BaselineVersion > p.Version || p.RevisionStateId < 0) Bad("proposal decision fields");
                if (p.OriginalProposalId != 0 && !proposalIds.Contains(p.OriginalProposalId)) Bad("proposal original");
                var snapshotOfficers = new HashSet<int>();
                for (int j = 0; j < p.ConsultationSnapshots.Count; j++)
                {
                    int officerId = p.ConsultationSnapshots[j].OfficerId;
                    if (!officers.Contains(officerId) || !snapshotOfficers.Add(officerId)) Bad("consultation snapshot");
                }
                for (int j = 0; j < p.ConditionSelections.Count; j++)
                {
                    ConditionSelection c = p.ConditionSelections[j];
                    if (c.ProposalId != p.Id || c.Version != p.Version || c.Tenths < 1 || c.Tenths > 9 || c.Verb < 0) Bad("condition selection");
                    bool found = false;
                    for (int k = 0; k < p.Actions.Count; k++)
                        if (p.Actions[k].Sequence == c.ActionId && (p.Actions[k].Target0 == c.TargetId || p.Actions[k].Target1 == c.TargetId)) found = true;
                    if (!found) Bad("condition target");
                }
            }

            for (int i = 0; i < Proposals.Count; i++) Governance.OfficerPromotion.Validate(Proposals[i], officers);
            var hires = new HashSet<int>();
            for (int i = 0; i < HireCandidates.Count; i++)
            {
                ExternalHireCandidate c = HireCandidates[i];
                if (c.PersonKey <= 0 || c.YearIndex < 0 || c.Slot < 0 || !hires.Add(c.PersonKey) || !Departments.Exists(d => d.Id == c.DepartmentId)) Bad("hire candidate");
            }
            var people = new HashSet<int>();
            for (int i = 0; i < OfficerPeople.Count; i++)
            {
                OfficerPersonRecord r = OfficerPeople[i];
                if (r.PersonKey <= 0 || !officers.Contains(r.OfficerId) || !people.Add(r.OfficerId)) Bad("officer person");
            }
            for (int i = 0; i < Proposals.Count; i++) Governance.ExternalHire.Validate(Proposals[i]);

            var seen = new HashSet<long>();
            for (int i = 0; i < DecisionStates.Count; i++)
            {
                ProposalDecisionState x = DecisionStates[i];
                if (!seen.Add(PairKey(x.ProposalId, x.Version)) || !versions.Contains(PairKey(x.ProposalId, x.Version))) Bad("decision state");
                if (!Enum.IsDefined(typeof(ProposalDecisionKind), x.Kind) || x.AuthorityAmount.Raw < 0 || x.ReviewPointsSpent < 0 || x.HardViolationKey < 0 || x.ConditionBaseVersion < 0 || x.BoardApprovalId < 0) Bad("decision state field");
                if ((x.DeciderOfficerId != 0 && !officers.Contains(x.DeciderOfficerId)) || (x.AppliedRuleId != 0 && !rules.Contains(x.AppliedRuleId))) Bad("decision state reference");
            }

            var capacityKeys = new HashSet<long>();
            for (int i = 0; i < ReviewCapacities.Count; i++)
            {
                OfficerReviewCapacity x = ReviewCapacities[i];
                if (!officers.Contains(x.OfficerId) || !capacityKeys.Add(PairKey(x.OfficerId, x.Quarter.Value))) Bad("review capacity");
                if (x.Quarter.Value < 0 || x.UsedPoints < 0 || x.MandatoryDebt < 0 || x.UsedFraction < 0 || x.UsedFraction >= 200) Bad("review capacity field");
            }

            var receiptKeys = new Dictionary<long, HashSet<long>>();
            for (int i = 0; i < ReviewReceipts.Count; i++)
            {
                ProposalReviewReceipt x = ReviewReceipts[i];
                if (!versions.Contains(PairKey(x.ProposalId, x.Version)) || !officers.Contains(x.OfficerId) || !Enum.IsDefined(typeof(ProposalReviewStage), x.ReviewStage) || x.Points < 0) Bad("review receipt");
                if (!AddPair(receiptKeys, PairKey(x.ProposalId, x.Version), PairKey(x.OfficerId, (int)x.ReviewStage))) Bad("duplicate review receipt");
            }

            var revisionKeys = new HashSet<long>();
            for (int i = 0; i < Revisions.Count; i++)
            {
                ProposalRevisionState x = Revisions[i];
                if (!series.Contains(x.SeriesId) || !revisionKeys.Add(PairKey(x.SeriesId, x.Quarter.Value))) Bad("revision state");
                if (x.ReturnedCount < 0 || x.ReturnedCount > 3 || x.Quarter.Value < 0 || x.HeldSinceQuarter.Value < 0 || x.HoldMoraleAppliedQuarter.Value < 0 || x.HoldReasonId < 0) Bad("revision state field");
                if (x.OriginalProposalId != 0 && !proposalIds.Contains(x.OriginalProposalId)) Bad("revision original");
            }

            seen.Clear();
            for (int i = 0; i < BoardApprovals.Count; i++)
            {
                BoardApprovalState x = BoardApprovals[i];
                if (!seen.Add(PairKey(x.ProposalId, x.Version)) || !versions.Contains(PairKey(x.ProposalId, x.Version))) Bad("board approval");
                if (x.AuthorityAmount.Raw < 0 || x.Status < 0 || (x.AppliedRuleId != 0 && !rules.Contains(x.AppliedRuleId))) Bad("board approval field");
            }

            var circulationKeys = new Dictionary<long, HashSet<long>>();
            for (int i = 0; i < Circulations.Count; i++)
            {
                CirculationState x = Circulations[i];
                if (!versions.Contains(PairKey(x.ProposalId, x.Version)) || !officers.Contains(x.OfficerId)) Bad("circulation");
                if (!AddPair(circulationKeys, PairKey(x.ProposalId, x.Version), x.OfficerId)) Bad("duplicate circulation");
                if (x.CirculatedQuarter.Value < 0 || x.ViewedQuarter.Value < 0 || x.UnreadClosedQuarter.Value < 0 || x.ObjectionDueQuarter.Value < x.CirculatedQuarter.Value) Bad("circulation field");
            }

            var opinionKeys = new HashSet<long>();
            for (int i = 0; i < Opinions.Count; i++)
            {
                OpinionState x = Opinions[i];
                if (!proposalIds.Contains(x.ProposalId) || !officers.Contains(x.OfficerId) || !Enum.IsDefined(typeof(ProposalKind), x.Kind)) Bad("opinion");
                if (!opinionKeys.Add(PairKey(x.OfficerId, (int)x.Kind))) Bad("duplicate opinion");
                if (x.SubmittedQuarter.Value < 0 || x.Adjustment < -5 || x.Adjustment > 5) Bad("opinion field");
            }

            var idleOfficers = new HashSet<int>();
            for (int i = 0; i < CirculationIdles.Count; i++)
            {
                OfficerCirculationIdle x = CirculationIdles[i];
                if (!officers.Contains(x.OfficerId) || !idleOfficers.Add(x.OfficerId)) Bad("circulation idle");
                if (x.IdleQuarters < 0 || x.LastEvaluatedQuarter.Value < 0) Bad("circulation idle field");
            }

            var suppressedSeries = new HashSet<int>();
            for (int i = 0; i < RejectionSuppressions.Count; i++)
            {
                RejectionSuppression x = RejectionSuppressions[i];
                if (!series.Contains(x.SeriesId) || !suppressedSeries.Add(x.SeriesId)) Bad("rejection suppression");
                if (x.RejectedQuarter.Value < 0 || x.NeedAtRejection < 0 || x.DueTickAtRejection.Value < 0) Bad("rejection suppression field");
            }

            var keyRows = new HashSet<(int, int)>();
            for (int i = 0; i < SeriesKeys.Count; i++)
            {
                ProposalSeriesKey x = SeriesKeys[i];
                if (x.SeriesId <= 0 || !keyRows.Add((x.SeriesId, x.RegionId)) || x.Need < 0 || !Enum.IsDefined(typeof(ProposalKind), x.Kind)) Bad("series key");
            }
        }

        public void ValidateRingiConfiguration()
        {
            if (Departments.Count != Governance.GovernanceBootstrap.DepartmentCount) Bad("department count");
            var ds = new HashSet<int>(); var os = new HashSet<int>(); var vs = new HashSet<int>(); var ps = new HashSet<int>();
            for (int i = 0; i < Departments.Count; i++) ds.Add(Departments[i].Id); for (int i = 0; i < Officers.Count; i++) os.Add(Officers[i].Id); for (int i = 0; i < Voices.Count; i++) vs.Add(Voices[i].Id); for (int i = 0; i < Proposals.Count; i++) ps.Add(Proposals[i].Id);
            var kinds = new HashSet<DepartmentKind>();
            for (int i = 0; i < Departments.Count; i++) { DepartmentState x = Departments[i]; if (!kinds.Add(x.Kind) || (x.ParentDepartmentId != 0 && !ds.Contains(x.ParentDepartmentId)) || !os.Contains(x.LeaderOfficerId)) Bad("department reference"); }
            for (int i = 0; i < Officers.Count; i++) if (!ds.Contains(Officers[i].DepartmentId)) Bad("officer department");
            for (int i = 0; i < Voices.Count; i++) if (!ds.Contains(Voices[i].DepartmentId) || (Voices[i].RelatedProposalId != 0 && !ps.Contains(Voices[i].RelatedProposalId))) Bad("voice reference");
            for (int i = 0; i < Proposals.Count; i++) { ProposalState x = Proposals[i]; if (!os.Contains(x.DrafterOfficerId) || !ds.Contains(x.LeadDepartmentId)) Bad("proposal reference"); for (int j = 0; j < x.RelatedDepartmentIds.Count; j++) if (!ds.Contains(x.RelatedDepartmentIds[j])) Bad("related department"); for (int j = 0; j < x.VoiceIds.Count; j++) if (!vs.Contains(x.VoiceIds[j])) Bad("proposal voice"); for (int j = 0; j < x.Consultations.Count; j++) if (!ds.Contains(x.Consultations[j].DepartmentId) || !os.Contains(x.Consultations[j].OfficerId)) Bad("consultation"); for (int j = 0; j < x.ApprovalRouteOfficerIds.Count; j++) if (!os.Contains(x.ApprovalRouteOfficerIds[j])) Bad("route"); }
        }

        private void RequireLists() { Require(Departments, "Departments"); Require(Officers, "Officers"); Require(Voices, "Voices"); Require(CustomerSignals, "CustomerSignals"); Require(Proposals, "Proposals"); Require(AuthorityRules, "AuthorityRules"); Require(Policies, "Policies"); Require(Decisions, "Decisions"); Require(DecisionStates, "DecisionStates"); Require(ReviewCapacities, "ReviewCapacities"); Require(ReviewReceipts, "ReviewReceipts"); Require(Revisions, "Revisions"); Require(BoardApprovals, "BoardApprovals"); Require(Circulations, "Circulations"); Require(Opinions, "Opinions"); Require(CirculationIdles, "CirculationIdles"); Require(RejectionSuppressions, "RejectionSuppressions"); Require(SeriesKeys, "SeriesKeys"); Require(Staffing, "Staffing"); Require(VoiceReplies, "VoiceReplies"); Require(HireCandidates, "HireCandidates"); Require(OfficerPeople, "OfficerPeople"); Require(RegimeWaits, "RegimeWaits"); Require(Reservations, "Reservations"); if (Meeting == null) Bad("Meeting"); Require(Meeting.AgendaVoiceIds, "agenda"); Require(Meeting.ConfirmedPolicies, "policies"); }
        private static void Require<T>(List<T> x, string name) { if (x == null) Bad(name); }
        private static void Unique<T, TKey>(List<T> xs, Func<T, TKey> key, string name) { var seen = new HashSet<TKey>(); for (int i = 0; i < xs.Count; i++) if (!seen.Add(key(xs[i]))) Bad("duplicate " + name); }
        private static void Score(int x) { if (x < 0 || x > 100) Bad("score"); }
        private static void Bad(string x) { throw new InvalidOperationException("Invalid governance " + x); }
    }
}

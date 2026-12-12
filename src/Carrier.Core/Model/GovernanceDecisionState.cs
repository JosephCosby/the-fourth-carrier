namespace Carrier.Core.Model
{
    // 数値は保存契約。追加は末尾だけ（docs/governance/core-decision-service.md 保存モデル）。
    public enum ProposalDecisionKind
    {
        None = 0,
        Approved = 1,
        ConditionallyApproved = 2,
        Returned = 3,
        Rejected = 4,
        Held = 5,
        WaitingBoard = 6,
    }

    public enum ProposalReviewStage
    {
        Consultation = 0,
        IntermediateApproval = 1,
        Decision = 2,
        MandatoryReconsideration = 3,
    }

    public struct ProposalDecisionState
    {
        public int ProposalId;
        public int Version;
        public ProposalDecisionKind Kind;
        public int DeciderOfficerId;
        public Money AuthorityAmount;
        public int AppliedRuleId;
        public TickIndex DecidedTick;
        public int ReviewPointsSpent;
        public int ReasonTemplateId;
        public int HardViolationKey;
        public int ConditionBaseVersion;
        public int BoardApprovalId;
    }

    public struct ProposalConsultationSnapshot
    {
        public int OfficerId;
        public int Error;
        public int EffectiveAnalysis;
        public int PolicyAlignment;
        public int Risk;
        public int EmpathyOtherMorale;
        public int Score;
    }

    public struct OfficerReviewCapacity
    {
        public int OfficerId;
        public TickIndex Quarter;
        public int UsedPoints;
        public int MandatoryDebt;
        // 担当部長の部署横断の審査は 点×(1−調整/200) で、点未満の端数を 1/200 点で持ち越す（R-041・UsedPoints は整数のまま）
        public int UsedFraction;
    }

    public struct ProposalReviewReceipt
    {
        public int ProposalId;
        public int Version;
        public int OfficerId;
        public ProposalReviewStage ReviewStage;
        public int Points;
        public bool IsMandatory;
    }

    public struct ProposalRevisionState
    {
        public int SeriesId;
        public TickIndex Quarter;
        public int ReturnedCount;
        public TickIndex HeldSinceQuarter;
        public int HoldReasonId;
        public TickIndex HoldMoraleAppliedQuarter;
        public int OriginalProposalId;
    }

    public struct ConditionSelection
    {
        public int ProposalId;
        public int Version;
        public int ActionId;
        public int TargetId;
        public int Tenths;
        public int Verb;
    }

    public struct BoardApprovalState
    {
        public int ProposalId;
        public int Version;
        public Money AuthorityAmount;
        public int ConditionDigest;
        public int AppliedRuleId;
        public int Status;
    }

    public struct CirculationState
    {
        public int ProposalId;
        public int Version;
        public int OfficerId;
        public TickIndex CirculatedQuarter;
        public TickIndex ViewedQuarter;
        public TickIndex ObjectionDueQuarter;
        public TickIndex UnreadClosedQuarter;
    }

    public struct OpinionState
    {
        public int ProposalId;
        public int OfficerId;
        public ProposalKind Kind;
        public TickIndex SubmittedQuarter;
        public int Adjustment;
    }

    // 現行仕様 §5.2 の L。LastEvaluatedQuarter で再送・保存再開の重複更新を防ぐ。
    public struct OfficerCirculationIdle
    {
        public int OfficerId;
        public int IdleQuarters;
        public TickIndex LastEvaluatedQuarter;
    }

    public struct RejectionSuppression
    {
        public int SeriesId;
        public TickIndex RejectedQuarter;
        public int NeedAtRejection;
        public TickIndex DueTickAtRejection;
    }

    // 系列の起案の鍵（ringi-spec §1 の候補キー・歪みの前の値）。却下の抑止が同じ起因の候補を見分けるのに使う。束は地域ごとに 1 行
    public struct ProposalSeriesKey
    {
        public int SeriesId;
        public int DepartmentId;
        public ProposalKind Kind;
        public int RegionId;
        public int SegmentId;
        public int CauseId;
        public int Need;
    }
}

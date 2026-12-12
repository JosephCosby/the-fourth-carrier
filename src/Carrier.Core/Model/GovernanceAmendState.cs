namespace Carrier.Core.Model
{
    // ringi-spec §6（変更・訂正・事後・確認の深さと隠れた誤り）の保存型。数値は保存契約なので追加は末尾だけ。
    public enum ProposalPurpose { New = 0, Change = 1, Correction = 2, ExPost = 3 }

    // 実行照合型は実行期に露見、事後照合型は実行期＋遅延期（1〜4）に露見する（§6.4）
    public enum HiddenRevealKind { None = 0, AtExecution = 1, AfterExecution = 2 }

    public enum ExPostCause { None = 0, Emergency = 1, MissedDeadline = 2, PrematureProcessing = 3, ApplicationForgotten = 4 }

    // ProposalState.HiddenPhase: 0=未実行（または誤りなし）、1=実行済みで露見待ち、2=露見処理済み
    public static class HiddenPhases
    {
        public const int Pending = 0, Scheduled = 1, Revealed = 2;
    }

    // ProposalState.HiddenErrorKinds のビット。Distortion（§2.4 の歪み）は枠だけ予約し、歪みの種類を保存していないので使わない
    public static class HiddenErrorKinds
    {
        public const int Written = 1, Distortion = 2;
    }

    // 統制評価の評価 ID の理由（ControlRatingApplication.Reason）。同じ（役職者・稟議・版・理由）は一度だけ適用する
    public static class ControlRatingReasons
    {
        public const int Discoverer = 1, Originator = 2, Supervisor = 3, SelfCorrection = 4, ExPostBase = 5, ExPostRejected = 6;
        public const int Initial = 50;
    }

    public struct ControlRating
    {
        public int OfficerId;
        public int Value;
    }

    public struct ControlRatingApplication
    {
        public int OfficerId;
        public int ProposalId;
        public int Version;
        public int Reason;
        public int Delta;
    }

    // 隠れた誤りを持つ版だけが残す、人物×段の確認の結果（§6.4 の監督減点の元）。ChanceBp は D_i を 1/10000 単位にした値
    public struct HiddenCheckState
    {
        public int ProposalId;
        public int Version;
        public int OfficerId;
        public ProposalReviewStage Stage;
        public int Confirmers;
        public int PriorApprovals;
        public bool Final;
        public int ChanceBp;
        public bool Found;
    }

    // §6.3 の緊急先行実行の対象・限度。対象事象と限度の中身は仕様が未定なので初期は空で、型だけを持つ
    public struct EmergencyRule
    {
        public int Id;
        public int EventKind;
        public Money Limit;
        public TickIndex EffectiveFrom;
        public TickIndex EffectiveUntil;
    }
}

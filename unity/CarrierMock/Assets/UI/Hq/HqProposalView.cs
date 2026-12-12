using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UIElements;
using UnityEngine.UIElements.Experimental;

public sealed class HqProposalView
{
    private const int CardLiftMilliseconds = 200;
    private const int PaperPlaceMilliseconds = 300;
    private const int StampDelayMilliseconds = 120;
    private const int ScreenMilliseconds = 200;
    private const int SelectionMilliseconds = 200;
    private const float LineHeight = 17f;
    // 稟議の紙の上端と高さは USS（.hq__proposal-paper--desk）が持つ。読む・判断・結果の頁で同じ位置にそろえるため（撮影 ur15 で頁ごとに 62px 跳ねた）
    // 本文の窓の高さの上限（紙の内側で、固定の見出しの下から紙の下端の少し上まで）。窓は行の整数倍（17）に切り下げる
    private const float DeskBodyHeight = 221f;
    // 頁送りの行に空ける高さ（窓の実際の上端は見込みの欄の下で、34px では最後の行が送りの線に重なった）
    private const float DeskPagerHeight = 51f;
    // 見込みの頁の番号（0 は申請内容）。見込みの行は 4 列で出す（列の幅は USS の .hq__forecast-*）
    private const int ForecastPageIndex = 1;
    private const float DeskBodyTextWidth = 420f;
    // 稟議の題は太字で最大 2 行（紙の内側の幅・番号の札の右）
    private const float PaperTitleWidth = 296f;
    private const int PaperTitleLines = 2;
    private const float ReferenceTextWidth = 180f;
    private const float OutcomeTextWidth = 202f;
    private const float TextMargin = 1.15f;
    private const string NoLineStart = "、。，．）」』】〕〉》！？ゝ々ー…‥・／:;,.)]}%";
    // 符号（＋・−）は直後の数字と離さない（「営業利益率 −／1.6ポイント」で行末に符号だけが残った・掃き出し A12）
    private const string NoLineEnd = "（「『【〔〈《([{＋−－";

    // 短縮の最後の期（期が開いているときも閉じた後も真）。次期・次の期の語と行を出さない（rationale.md の最後の期の行）。決裁は期が開いているあいだに行うので IsLastTermPeriod（閉じた後だけ）は使わない
    private static bool IsTermEnd => GameRun.IsTermEndPeriod(GameRun.PeriodNumber);
    private const int BackdropFrameCount = 54;
    private const float BackdropFps = 48f;
    private const string PoseHiddenClass = "hq__pose-hidden";
    private const string ScrimClass = "hq__right-scrim";
    // 出荷版では稟議の場面（起案者・社長）を出さない。演出は出荷後に見直す
    private const bool PresenterScenes = false;
    private const string ReferenceClass = "hq__right-reference";
    private const string ConsultationClass = "hq__consultation-summary";
    // 台詞の字は 23px（GAG の字幕・台詞 1080p 46px を 540 基準に。判断 20261125-800b7382 の B）。幅は明示の改行の最長行（議長の「今年度は目標の8割未満で、」全角 12 字＋半角 1 字）が、WrapLines の余裕（1.15 倍）を見ても入る 336px
    internal const float DismissalSpeechTextWidth = 336f;
    internal const float DismissalSpeechFontPx = 23f;
    // AddWrapped は 12px の字幅で折る。23px の字は幅を 12/23 にして折る
    private const float DismissalSpeechWrapWidth = DismissalSpeechTextWidth * 12f / DismissalSpeechFontPx;
    private const string DismissalTag = "久世 修｜議長";
    // 社長は画面に映らない話し手（プレイヤー）。起案者の横の吹き出しに出すと起案者の言葉に見えた（ur87 の最終確認）ので、名札に「あなた」を足し、
    // 尾の無い箱を起案者から離した左下に出す（画面外の話し手は尾なし・Blambot／話し手が画面で明らかでないときは補足を付ける・XAG 104。dialogue-box-conventions.md Q3(a)）
    private const string PresidentTag = "朝倉 透｜社長（あなた）";
    private const string PlayerSpeechClass = "hq3d-speech--player";
    private const string PlayerTagClass = "hq3d-name-tag--player";
    private const string NoTailClass = "hq3d-speech--no-tail";
    // pr349-review: 自動の折り返しだと「取締役」が「取締」「役」に割れた（ビルド 349 の検収）。字幕は区切りを編集上自然な所で手動で改行する（Xbox XAG 104・根拠 docs/showcase/rationale.md「pr349-review」）
    private static readonly string[] DismissalSpeechLines =
    {
        L.T("昨年度は目標未達だ。\n取締役の一人が、\n君に失望している。"),
        L.T("今年度は目標の8割未満で、\n過半数が失望すれば、\n解職を審議する。"),
        L.T("両方の目標を達成すれば、警告は取り下げる。")
    };
    private static readonly string[] ChairWarningLines =
    {
        L.T("・未達が残り、不信の取締役がいる"),
        L.T("　→ 予告"),
        L.T("・予告中の年度の第3四半期に、まだ8割未満"),
        L.T("　→ 最終通知"),
        L.T("・解消されていない未達が2回で、予告後の年度末に過半数の取締役が不信"),
        L.T("　→ 解職の議案"),
        L.T("・ぎりぎりは未達の数も予告も残り、達成で解除"),
        L.T("・営業赤字が3年度続く／直近5年度の通算が赤字／使える現金が営業費用の0.75四半期分未満"),
        L.T("　→ 直前に懸念の通知が出ていれば、解職の議案（通知は前の年度末に出る）")
    };

    private readonly Action _returnToMeeting;
    private static readonly List<Proposal> SharedProposals = new List<Proposal>();
    // 今期に決めた判断を決まった順に 1 件ずつ持つ（判断記録の一覧はこの列を読む）。差し戻しは未決箱に戻るので Proposal.Completed では残らない
    private static readonly List<DecisionRecord> SharedDecisionRecords = new List<DecisionRecord>();

    private sealed class DecisionRecord
    {
        public readonly Proposal Proposal;
        public readonly Decision Decision;

        public DecisionRecord(Proposal proposal, Decision decision)
        {
            Proposal = proposal;
            Decision = decision;
        }
    }

    private static readonly CashState SharedState = new();
    private static bool SharedCommitPending;
    private static string SharedCommitDecisionId;
    private static string SharedCommitPeriodId;
    private static bool SharedPeriodClosed;
    private static Action SharedPresenterClose;
    private static readonly Dictionary<string, string> SharedDecisionDrafts = new();
    private static readonly HashSet<string> SharedPresentedProposalVersions = new();
    // 序章の間だけ台本が入る（Script）。机を組んだときの台本を持ち続ける。null のときは本編と同じ動き
    private readonly ScriptDesk _script = Script;
    private readonly List<Proposal> _proposals = Script != null ? Script.Proposals : SharedProposals;
    private readonly CashState _state = Script != null ? new CashState() : SharedState;
    private readonly List<DecisionRecord> _records = Script != null ? new List<DecisionRecord>() : SharedDecisionRecords;
    private readonly VisualElement _root;
    private readonly VisualElement _view;
    private readonly VisualElement _footer;
    private VisualElement _header;
    private Proposal _selected;
    private Proposal _coverProposal;
    private int _trayPage;
    private int _circulationPage;
    private int _circulationReadPage;
    private CirculationView _deskCirculation;
    private VisualElement _circulationLayer;
    private int[] _circulationOrder;
    private int _circulationPosition;
    // 秘書の箱を × で閉じたか。閉じた間は同じ位置の札で開き直す（F11）
    private bool _secretaryClosed;
    private int _paperPage;
    private TrayDetail _trayDetail;
    private PaperContent _paperContent;
    private PaperContent _contentBeforeDecision;
    private Decision _stagedDecision;
    private string _decisionNote = string.Empty;
    private bool _commitNeedsChoice;
    // 条件付き承認で選んだ条件（ProposalBridge.ConditionOptions の添字・未選択は -1）
    private int _conditionIndex = -1;
    // Core が押印を断った理由の一言（ProposalBridge.RefusalText）。押印の理由の箱（hq__table-stamp-reason）に出し、判断を選び直すか札を開き直すと消える
    private string _refusalNotice = string.Empty;
    // 押印した承認が Core で取締役会待ちになったか（Core の DecisionStates を読んだ値）
    private bool _resultWaitsBoard;
    private string _decisionId;
    private float _lastTrayWheelTime = float.NegativeInfinity;
    private MotionFlag _animating;
    private bool _closing;
    private bool _showingResult;
    private bool _filingResult;
    private Decision _resultDecision;
    private ReferenceKind _referenceKind;
    private VisualElement _headerHelpLayer;
    private string _headerHelpKind;
    private int _poseRun;
    private MotionFlag _referenceSwitching;
    private readonly Dictionary<string, float> _proposalScrollOffsets = new();
    private float _referenceScrollY;
    private float _noteScrollY;
    private float _resultCapacityBefore;
    private float _resultCapacityAfter;
    private float _resultReservedBefore;
    private float _resultReservedAfter;
    private ValueAnimation<float> _selectionAnimation;
    private ValueAnimation<float> _stampAnimation;
    private VisualElement _backdrop;
    private Label _nameTag;
    private VisualElement _dismissalSpeech;
    private int _dismissalLine = -1;
    // 台本の議長の行（序章の場面 4 の後）。入っている間は議長の警告の行の代わりにこれを話し、話し終わると _chairDone を呼ぶ
    private string[] _chairLines;
    private Action _chairDone;
    private string[] SpeechLines => _chairLines ?? DismissalSpeechLines;
    private Presenter _presenter;
    private bool _presenterIsDismissal;
    private IVisualElementScheduledItem _presenterReply;
    private Proposal _presenterProposal;
    private string[] _presenterReasons = Array.Empty<string>();
    private bool _presenterReplyShown;
    private readonly Texture2D[] _backdropFrames = new Texture2D[BackdropFrameCount];
    private readonly List<UnityWebRequest> _backdropRequests = new();
    private readonly int[] _backdropAttempts = new int[BackdropFrameCount];
    private int _backdropLoaded;
    private int _backdropShown = -1;
    private bool _backdropDisposed;
    private bool _firstDismissalResolved;
    private IVisualElementScheduledItem _poseTicker;
    private bool _lookingUp;
    private bool _poseAnimating;
    private int _poseDirection;
    private float _poseFrame;
    private float _poseClock;
    // 背景は実行中に演算する 3D の部屋（HqRoomView）。部屋は一度だけ組んで保持する（HQ を開くたびに組まない）。組めないときは _room3DFailed を立てて連番 JPG に戻す
    private static HqRoomView _room3D;
    private static bool _room3DFailed;
    // 部屋を組んだときの種。新しく遊び直して種が変わったら組み直す（席の人の板が前の遊びの顔のままになった・20261127-e2c38b52 k5）
    private static long _room3DSeed;
    private bool _room3DActive;
    private bool _backdropRequested;
    private ReturnScene _returnScene;
    // 秘書を呼ぶ（期中に稟議を頼む・SecretaryTalk）。会話の重ね窓は _root に置く
    private SecretaryTalk _secretaryTalk;

    // 稟議を読む間は、上の帯の下いっぱいの重ね窓で読む・決める・押すを終える（人事情報と同じ広さ・ur87 の最終確認のユーザーの指定）。
    // 左に紙、右に判断・押すとこうなる・相談・決裁欄。机の回覧・判断記録・議長の警告の入口は暗幕の下に隠す
    private const string ReadingClass = "hq__view--reading";
    private bool _reading;
    // 決裁欄の判を自分で押した（結果の紙では判の動きをくり返さない）・押している途中
    private bool _selfStamped;
    private MotionFlag _selfStamping;
    // 起案者の場面の向きの切り替えは議長の 1.5 倍の速さ（1 倍の 1.1 秒は待ちが長く・ur87、2 倍は速すぎた・最終確認 20261117-08de1504）。机へ戻り切るまで続ける
    private const float ReturnPoseSpeed = 1.5f;
    private bool _poseFast;

    public enum Decision
    {
        None,
        Approve,
        Return,
        Reject,
        Hold,
        // 条件付き承認（Core の ProposalRewrite.CommitCondition で条件を付けた新版を作り、続けて承認する）
        Conditional
    }

    private enum TrayDetail
    {
        Cards,
        Ledger
    }

    // 差し戻しの後の起案者の場面。Step 0 は社長の 1 言、1 は起案者の返事（名札・字は議長の警告の吹き出しと同じ箱に出す）
    private sealed class ReturnScene
    {
        public readonly string PersonTag;
        public readonly string PresidentText;
        public readonly string ReplyText;
        public int Step;

        public ReturnScene(string personTag, string presidentText, string replyText)
        {
            PersonTag = personTag;
            PresidentText = presidentText;
            ReplyText = replyText;
        }
    }

    private enum PaperContent
    {
        Summary,
        Decision
    }

    private enum ReferenceKind
    {
        None,
        Consultation,
        Dismissal
    }

    private sealed class CashState
    {
        public float BeginningCash;
        public float OpeningReserved;
        public float Reserved;
        public float Capacity;
    }

    // 序章の台本の口（タスク 20261110-efa93272）。入れると机の稟議の出どころ・決裁・現金の欄・案内を台本の物に替える。Core には書かない。
    // 空のときは本編と 1 行も変わらない。入れるのは PrologueView だけで、終わり・飛ばし・GameRun.ResetAll で空に戻る
    public sealed class ScriptDesk
    {
        public readonly List<Proposal> Proposals = new List<Proposal>();
        // 判断を受けて、null なら通す・文なら断りの文（本編の断りと同じ押印の理由の箱に出す）。引数は稟議・判断・差し戻しの理由の字
        public Func<Proposal, Decision, string, string> Decide;
        // 秘書の箱の一言（稟議・選んだ判断か結果の判断・結果の紙か）。null なら本編の既定の一言
        public Func<Proposal, Decision, bool, string> Speech;
        // 場面が済んだか。済むと帯の右の枠に NextLabel の押せる札が出る
        public Func<bool> IsDone;
        public string NextLabel = L.T("次へ");
        public Action OnNext;
        // 案内の箱の話し手（役の字・名前・顔の class・閉じたときの札の字）。空なら本編の秘書。Name が null なら名前の欄を出さない
        public Func<SpeakerInfo> Speaker;
        // 差し戻しの理由の札（本編の ProposalBridge.ReturnCards と同じ形）。null なら本編の札
        public Func<Proposal, List<ProposalBridge.ReturnCardChoice>> ReturnCards;
        // 稟議書の頁送りで開いた頁（0 始まり）を知らせる。序章の場面 3 が 2 頁目を読んだかを数える
        public Action<Proposal, int> PageShown;
        // 決裁が通った後に議長が話す行（null なら話さない）。序章の場面 4 の上場の準備の承認の後
        public Func<Proposal, Decision, string[]> ChairLinesAfter;
        // 机の回覧の箱に届く台本の回覧（null なら箱を出さない）。序章の場面 4 の承認の後に 1 枚（判断票 20261118-7688a166 の回覧）
        public Func<ScriptCirculation> Circulation;
    }

    public sealed class ScriptCirculation
    {
        public string Title;
        public string[] Lines;
        public bool Read;
        public Action OnRead;
    }

    public sealed class SpeakerInfo
    {
        public string Role;
        public string Name;
        public string PortraitClass;
        public string OpenLabel;
    }

    private const string ScriptDraftPrefix = "序章|";

    // 序章の間だけ入る台本。GameRun.ResetAll でも空に戻す
    public static ScriptDesk Script { get; set; }

    public sealed class Proposal
    {
        public readonly string Number;
        public readonly string Title;
        public readonly string Department;
        public readonly string Proposer;
        public readonly string Face;
        // 差し戻しで新しい版に入れ替わる（ProposalBridge.Fill）
        public string Cost;
        // 1 桁の丸めで 0.0 に見える正の申請額（ProposalBridge が決める）。字は「0.1億ドル未満」。Cost は確保額の計算にも使うので形は変えない
        public bool CostTiny;
        // Core の今期の支出（CU）。紙の申請額を要点の「今四半期の支出」と同じ値から出す（旧い億の float を通すと 1 万ドルずれた・20261208-a2443c5c k2）。序章の稟議は null
        public long? CostCu;
        public readonly string Consensus;
        public string Forecast;
        public int Version;
        public int ReturnCount;
        // 承認すると取締役会待ちになるか（ProposalBridge が Core の同じ手順で決める・fix2-desk #5）
        public bool WaitsBoard;
        // 承認で予約するか。取締役会事項も出る現金は承認の時点で予約し、入る現金（借入・国債売却）だけは予約しない（Core の ProposalPresidentDecision.Approve・人の答え 20261202-6f5d532c）
        public bool ReservesOnApproval;
        // 差し戻すと新版ができるか。Core の試し書き換えは見込みの再計算（4 期ぶんの試算を 2 回）を伴い重いので、札を開いたときに 1 回だけ読む。Build では読まない（GameRunCheck の短縮の通しが 6 分から 40 分超になった）
        private bool? _canReturn;
        public bool CanReturn => _canReturn ??= ProposalBridge.CanReturn(this);
        public void ForgetCanReturn() => _canReturn = null;
        // 台本の稟議は Core の試し書き換えを呼べないので、差し戻せるかを台本が決める
        public void SetCanReturn(bool value) => _canReturn = value;
        // 台本の稟議の文書番号（空のときは期から作る）
        public string DocumentLabel;
        public bool Completed;
        // Core の稟議の識別子（案件 ID・版）。表示の番号とは別に持つ
        public int CoreId;
        public int CoreVersion;
        // 内容の欄（束の命令の行）と見込みの欄（有利・不利の行）。稟議のデータから作る
        public string[] ContentLines = new string[0];
        public string[] ForecastLines = new string[0];
        // 見込みの行の列（名前・評価・値）。ForecastLines はここから作る（ProposalBridge.Build）。画面の 4 列はこれを使う
        public ProposalBridge.ForecastRow[] ForecastRows = new ProposalBridge.ForecastRow[0];
        // 一覧の札の題（行為｜対象・ProposalBridge.ListTitleOf）。空のときは従来の短い題
        public string ListTitle = string.Empty;
        // 要点の 2 行（効果・負担・ProposalBridge.KeyPointsOf）。台本の稟議は空
        public string[] KeyPoints = new string[0];
        // 書類の状態（版・当期の差し戻し・起案・期限・ProposalBridge.StatusLinesOf）。台本の稟議は空
        public string[] StatusLines = new string[0];
        // 起案者の人物の鍵（PersonRoster.KeyOfOfficer）。人事情報の重ね窓を開く。台本の稟議と、顔の無い起案者は null
        public string ProposerKey;
        // 合議の印（部署・人物・賛成／留保／懸念・ProposalBridge.ConsultationLinesOf）。台本の稟議は空
        public string[] ConsultationLines = new string[0];
        // 社長が秘書を通して頼んで書かせた稟議（Core の PresidentRequested）。未決箱の札に「社長指示」を付ける
        public bool Requested;
        // 政権待ちの印があり、選挙の確定の前（Core の RegimeWait.CanWait）。保留の判断が「選挙後に回す」になる（PL-14）
        public bool CanWaitElection;
        // 裏の手の入口の印（Misconduct.MarkOf）の短い名。札の付箋に出す。印が無い稟議は null（紙の 1 行は StatusLines の末尾・ProposalBridge.MarkLineOf）
        public string MarkTag;

        public Proposal(
            string number,
            int version,
            string title,
            string department,
            string proposer,
            string face,
            string cost,
            string consensus,
            int returnCount,
            string forecast = null)
        {
            Number = number;
            Version = version;
            Title = title;
            Department = department;
            Proposer = proposer;
            Face = face;
            Cost = cost;
            Consensus = consensus;
            ReturnCount = returnCount;
            Forecast = forecast;
        }

        // 文書番号の期の数は、この稟議の出る期（GameRun.PeriodNumber）。札の番号は期ごとに 001 から（GameRun.BeginPeriod）
        public string DocumentNumber => DocumentLabel ?? Label ?? L.F("第{0}–{1}号", GameRun.PeriodNumber, Number);
        // 画面に出す番号（本編は「<部署>-<年度>-<年度内の連番>」・ProposalBridge.LabelOf）。Number は期ごとの札の鍵のまま
        public string Label;
        public string Shown => Label ?? Number;
        public string ShortNumber => GameRun.PeriodNumber + "-" + Number;
        public string ReturnText => L.F("差し戻し {0}/3回", ReturnCount);
    }

    public VisualElement Root => _root;
    public static int PendingProposalCount => SharedProposals.FindAll(proposal => !proposal.Completed).Count;
    public static float BeginningCash => SharedState.BeginningCash;
    public static float OpeningReserved => SharedState.OpeningReserved;
    public static float ReservedCash => SharedState.Reserved;
    public static float CashCapacity => SharedState.Capacity;
    public static bool IsDecisionCommitPending => SharedCommitPending;
    public int UndecidedCount => UnhandledProposalCount();

    public static bool TryClosePeriod()
    {
        if (SharedCommitPending || SharedPeriodClosed) return false;
        SharedPeriodClosed = true;
        SharedPresenterClose?.Invoke();
        SharedDecisionDrafts.Clear();
        GameRun.CloseQuarter();
        return true;
    }

    // 机の期の印（一方向の印・決裁の途中・期を閉じた印・下書き）。期が変わるとき（ResetForPeriod）と、対局を捨てるとき（GameRun.ResetAll）に戻す。
    // 戻さないと、期を閉じた後にタイトルへ戻った Editor・standalone の次の対局（序章の机を含む）で判断が黙って戻される（review5-desk #1）
    public static void ResetMarks()
    {
        SharedCommitPending = false;
        SharedCommitDecisionId = null;
        SharedCommitPeriodId = null;
        SharedPeriodClosed = false;
        SharedPresenterClose = null;
        SharedDecisionDrafts.Clear();
        SharedPresentedProposalVersions.Clear();
        ProposalBridge.ForgetConditionOptions();
    }

    // 期が変わるときに戻す（一方向の印・決裁の途中・稟議の一覧）。GameRun.BeginPeriod からだけ呼ぶ
    public static void ResetForPeriod()
    {
        ResetMarks();
        SharedProposals.Clear();
        SharedDecisionRecords.Clear();
        SharedProposals.AddRange(ProposalBridge.Build());
        // 現金の欄は期の始まりの Core の値から作り直す（決裁で変わった値を次の期に残さない）
        ProposalBridge.CashOfPeriod(out var beginning, out var reserved, out var usable);
        SharedState.BeginningCash = beginning;
        SharedState.OpeningReserved = reserved;
        SharedState.Reserved = reserved;
        SharedState.Capacity = usable;
    }

    public sealed class ProposalOutcome
    {
        public readonly string Number;
        public readonly string Judgment;
        public readonly string Version;
        public readonly float RequestedAmount;
        public readonly float ExecutedAmount;
        // 承認したのに Core が実行しなかった（資金不足など）。新聞の「残った課題」に残す
        public readonly bool NotExecuted;
        // 判断の後に起きた事の一言（保留の間に期限が切れた・GameRun の閉期）。新聞の「残った課題」の行に括弧で付ける。無ければ空
        public readonly string Note;

        public ProposalOutcome(string number, string judgment, string version, float requestedAmount, float executedAmount, bool notExecuted = false, string note = "")
        {
            NotExecuted = notExecuted;
            Note = note;
            Number = number;
            Judgment = judgment;
            Version = version;
            RequestedAmount = requestedAmount;
            ExecutedAmount = executedAmount;
        }
    }

    // 閉じた期の稟議の結果（GameRun が閉期時に固定した物）。期中は前期の結果を指す
    public static IReadOnlyList<ProposalOutcome> ProposalOutcomes => GameRun.Outcomes;

    public HqProposalView(Action returnToMeeting)
    {
        _returnToMeeting = returnToMeeting;
        // 序章の下書き（差し戻しの理由）は前の遊びから持ち越さない。決めずに終えた序章の理由が次の序章で外れて見える
        if (_script != null)
            foreach (var key in new List<string>(SharedDecisionDrafts.Keys))
                if (key.StartsWith(ScriptDraftPrefix, StringComparison.Ordinal)) SharedDecisionDrafts.Remove(key);
        _root = Box("hq");
        // 序章の机は序章の札（31）が画面の番号なので、本編の札を重ねない（review5-desk #16）
        if (_script == null) ScreenTag.Mark(_root, 4, "稟議・未決箱");
        _root.name = "hqProposalView";
        _backdrop = Box("hq3d-bg");
        _backdrop.name = "hq3d-bg";
        _backdrop.pickingMode = PickingMode.Ignore;
        _root.Insert(0, _backdrop);
        // 0 枚目は同期で出す。非同期だと、読めるまでの一瞬に 2D の机と人の絵が見えてしまう（3D の部屋は同期で描く）
        _room3DActive = TryEnableRoom3D();
        if (!_room3DActive)
        {
            _backdropFrames[0] = Resources.Load<Texture2D>("Hq/hq3d-f00");
            if (_backdropFrames[0] != null) _backdropLoaded++;
            else Debug.LogWarning("hq3d frame 0 could not be loaded from Resources.");
        }
        ShowBackdropFrame(0);
        _poseTicker = _root.schedule.Execute(StepPose).Every(1);
        _poseTicker.Pause();
        _root.RegisterCallback<DetachFromPanelEvent>(_ => ReleaseBackdrop());
        _root.RegisterCallback<DetachFromPanelEvent>(_ => EndPresenter());
        AppHeader.ReferenceRequested = OpenHeaderReference;
        _root.RegisterCallback<DetachFromPanelEvent>(_ =>
        {
            if (AppHeader.ReferenceRequested == (Action<string>)OpenHeaderReference)
                AppHeader.ReferenceRequested = null;
        });
        BuildChrome();
        _view = Box("hq__view");
        _root.Add(_view);
        _nameTag = Text(DismissalTag, "hq3d-name-tag");
        _nameTag.pickingMode = PickingMode.Ignore;
        _root.Add(_nameTag);
        // Button にすると既定の見た目の :hover が勝って、指を置くと灰色になる（ビルド 336 の撮影）
        _dismissalSpeech = Box("hq3d-speech");
        _dismissalSpeech.AddToClassList("hq__control");
        _root.Add(_dismissalSpeech);
        _footer = Box("hq__footer");
        _root.Add(_footer);
        ShowInbox();
        _live = this;
        _root.schedule.Execute(() =>
        {
            BeginEntry();
        }).StartingIn(1);
        // 3D の部屋は同期で揃っているので、連番 JPG の読み込み完了を待っていた初回の議長の警告を、描画の後（BeginEntry の直後）に出す
        if (_room3DActive) _root.schedule.Execute(TryBeginFirstDismissal).StartingIn(1);
        else RequestBackdropFrames();
        // 経営会議・取締役会の部屋の人の板を、机にいる間に 1 人ずつ組んでおく（序章は会議室を使わない）
        var roomPeople = new List<string>(MeetingRoomBuilder.PersonNames);
        roomPeople.AddRange(BoardView.RoomPeople);
        // 始まりの演出が部品を止めている間は組まない（1 人で 1 コマ近く止まり、社長室の動画が流れなかった・20261205-b6cb1b10）。部品が出終わってから組む
        if (_script == null)
        {
            if (HoldEntry) _warmAfterEntry = roomPeople;
            else WarmRoomPeople(roomPeople);
        }
    }

    private void BuildChrome()
    {
        // 序章の間は上の帯（行き先・現金・年度計画）を置かない。Core の画面へ出る口を塞ぎ、現金の欄を出さない
        if (_script != null) return;
        _header = AppHeader.Build("hq", "proposals");
        _root.Add(_header);
        RefreshCash();
    }

    private void ShowInbox()
    {
        ShowInbox(null);
    }

    private void ShowInbox(Proposal coverProposal)
    {
        if (SharedCommitPending) return;
        _referenceKind = ReferenceKind.None;
        _showingResult = false;
        _filingResult = false;
        _stagedDecision = Decision.None;
        _decisionNote = string.Empty;
        _decisionId = null;
        _paperContent = PaperContent.Summary;
        _refusalNotice = string.Empty;
        _selected = null;
        _coverProposal = coverProposal ?? (PendingProposals().Count == 0 ? null : PendingProposals()[0]);
        ShowDesk();
    }

    private void ShowDesk()
    {
        if (_closing) return;
        CloseCirculationLayer();
        StopSelectionAnimation();
        StopStampAnimation();
        _view.Clear();
        _footer.Clear();
        _reading = _selected != null && !_filingResult;
        _view.EnableInClassList(ReadingClass, _reading);
        AddDesk();
        BuildDeskTray();
        if (_reading) AddReadingFrame();
        BuildDeskPaper();
        BuildRightColumn();
        BuildCirculationTray();
        BuildDeskFooter();
        if (SecretaryCallShown()) _view.Add(SecretaryTalk.CallButton(OpenSecretary));
        if (SecretaryCallShown() && MisconductDrawer.RunningCount(GameRun.World) > 0) _view.Add(MisconductDrawer.Tab(MisconductDrawer.RunningCount(GameRun.World), OpenDrawer));
        KeepPresenterOnTop();
        UpdatePose();
    }

    // 秘書を呼べるのは、本編の机（社長室と稟議の紙の 2 場面・画面の案 版 11）で、押印の途中でない・期を閉じる前・人が話していない間だけ
    private bool SecretaryCallShown() =>
        _script == null && !SharedCommitPending && !SharedPeriodClosed && _returnScene == null && _dismissalLine < 0 && _presenter == null
        && !_showingResult && !_filingResult && GameRun.Phase == GameRun.PhaseKind.Open;

    // 走っている手の一覧の紙（机の引き出しの札）。止める操作は秘書の会話にあり、ここは見るだけ
    private void OpenDrawer()
    {
        if (!SecretaryCallShown()) return;
        Parts.Window window = null;
        window = MisconductDrawer.Paper(GameRun.World, () => window.Overlay.RemoveFromHierarchy());
        _root.Add(window.Overlay);
    }

    private void OpenSecretary()
    {
        if (!SecretaryCallShown()) return;
        _secretaryTalk ??= new SecretaryTalk(_root, AddRequestedProposal, ShowDesk, () => (_selected ?? _coverProposal, _selected != null));
        _secretaryTalk.Open();
    }

    // 秘書に頼んで今期に起案した稟議を未決箱の末尾に足し、その札を机の表紙にする（社長指示の札）
    private void AddRequestedProposal(int coreId)
    {
        // 重なる未決を社長の決裁へ回した（Core の Promoted）稟議は、もう未決箱にあればその札を表紙にする。社長指示の札は Core の版から写し直す
        var shown = SharedProposals.Find(x => x.CoreId == coreId);
        if (shown != null && PendingProposals().Contains(shown))
        {
            shown.Requested = true;
            if (_selected == null) _coverProposal = shown;
            _trayPage = PendingProposals().IndexOf(shown) / TrayPageSize;
            ShowDesk();
            return;
        }
        if (!GameRun.AppendTray(coreId, out var item)) return;
        var proposal = ProposalBridge.BuildOne(item);
        if (proposal == null) return;
        SharedProposals.Add(proposal);
        if (_selected == null) _coverProposal = proposal;
        var index = PendingProposals().IndexOf(proposal);
        if (index >= 0) _trayPage = index / TrayPageSize;
        ShowDesk();
    }

    private string SecretarySpeech()
    {
        // 押印の前は資料を描かないので、資料を指す一言を試算の紙に出さない
        if (_script?.Speech != null)
        {
            var showingResult = _filingResult || _showingResult;
            var scripted = _script.Speech(_selected, showingResult ? _resultDecision : _stagedDecision, showingResult);
            if (scripted != null) return scripted;
        }
        // 秘書の箱の本文は 1 行（15 字＝180px・箱の幅 200）まで。
        if (_filingResult || _showingResult) return ResultSpeech(_resultDecision);
        if (_selected == null) return _coverProposal != null && _trayDetail != TrayDetail.Ledger ? L.F("「{0}の稟議を開く」を押せます。", _coverProposal.Shown) : L.T("左の稟議書を押して読めます。");
        return _stagedDecision switch
        {
            Decision.Approve => L.T("押印すると実施が決まります。"),
            Decision.Conditional => _conditionIndex >= 0 ? L.T("条件を付けて実施が決まります。") : L.T("付ける条件を選べます。"),
            Decision.Return => CanCommitStagedDecision() ? L.T("差し戻すと起案者に返します。") : L.T("理由を選んで差し戻せます。"),
            Decision.Reject => L.T("押印すると実施されません。"),
            Decision.Hold => _selected.CanWaitElection ? L.T("選挙の後に未決箱へ戻ります。") : IsTermEnd ? L.T("保留にすると決裁しません。") : L.T("翌四半期の未決箱に回します。"),
            _ => ReadingSpeech()
        };
    }

    // 判断の 4 ボタンか保留が出ている間だけ「下の判断」と言う。記録済み・記録待ちの書類には判断が無い
    private string ReadingSpeech()
    {
        if (DecisionChoicesShown()) return L.T("読んだら下の判断を選べます。");
        return string.IsNullOrEmpty(_selected.Forecast) ? L.T("今四半期の申請額を見られます。") : L.T("申請額と見込みを見られます。");
    }

    // 秘書の箱の本文（12px・1 行・幅 200px の箱に収める）に収まる文だけ。判断の後は次の一手を名指しで言う（判断待ちが残れば次の札の番号、無ければ会議へ）（F14）
    private string ResultSpeech(Decision decision)
    {
        // 差し戻した札は判断待ちに残るので、先頭を名指すと今決めた札を指す（F14）
        var other = PendingProposals().Find(proposal => _selected == null || proposal.Number != _selected.Number);
        var next = other != null ? L.F("次は「{0}」を押せます。", other.Shown) : L.T("「経営会議を開く」へ進めます。");
        return decision switch
        {
            Decision.Approve => next,
            Decision.Conditional => next,
            Decision.Return => next,
            Decision.Reject => next,
            Decision.Hold => next,
            _ => L.T("記録と実施状況です。")
        };
    }

    private void BuildDeskTray()
    {
        var tray = Box("hq__tray");
        var trayTitle = _trayDetail == TrayDetail.Ledger ? L.T("対応済") : L.T("未決箱");
        tray.Add(Box("hq__tray-heading-band"));
        tray.Add(Text(trayTitle, "hq__tray-title hq__serif"));
        if (!_reading) tray.Add(BuildTrayMode());
        var pending = PendingProposals();
        var ledger = _trayDetail == TrayDetail.Ledger;
        var entries = ledger
            ? _records.ConvertAll(entry => (entry.Proposal, entry.Decision))
            : pending.ConvertAll(proposal => (proposal, Decision.None));
        var entryCount = entries.Count;
        tray.RegisterCallback<WheelEvent>(wheel => ChangeTrayPageFromWheel(wheel, entryCount));
        var start = ClampTrayPage(entryCount) * TrayPageSize;
        for (var index = 0; index < TrayPageSize && start + index < entries.Count; index++)
        {
            var (proposal, decision) = entries[start + index];
            if (_selected == proposal && !_filingResult)
            {
                var open = Box("hq__case-card hq__case-card--" + index + " hq__case-card--open");
                open.Add(Text(proposal.Shown, "hq__case-number"));
                AddTrayTitle(open, proposal);
                if (proposal.Requested) open.Add(RequestedMark());
                if (proposal.MarkTag != null) open.Add(EntryMark(proposal.MarkTag));
                if (ShowsElectionMark(proposal)) open.Add(ElectionMark());
                // 開いていることは札の見た目（hq__case-card--open）で示す。金額は開いている札も出す（段は 130px・字は 12px で収まる）
                open.Add(Text(ledger ? RecordedDecisionLabel(decision) : CardCostText(proposal), "hq__case-cost"));
                tray.Add(open);
            }
            else
            {
                var classes = "hq__case-card hq__case-card--" + index;
                // 机の真ん中に表紙を出している札に選択中の印（frames-azurlane.md:107「選んだ札に選択中の印」・#37 スレッド 62aa2bc1 の A-03）
                if (!ledger && _selected == null && _coverProposal != null && proposal.Number == _coverProposal.Number) classes += " hq__case-card--cover";
                VisualElement card = Button(string.Empty, () => SelectCover(proposal), classes);
                card.name = "proposal-paper-" + proposal.Number;
                card.Add(Text(proposal.Shown, "hq__case-number"));
                AddTrayTitle(card, proposal);
                if (proposal.Requested) card.Add(RequestedMark());
                if (proposal.MarkTag != null) card.Add(EntryMark(proposal.MarkTag));
                if (ShowsElectionMark(proposal)) card.Add(ElectionMark());
                // 判断記録の札は申請額の段に判断の語を置く（段は幅 130px で、判断の語と申請額は並ばない）
                card.Add(Text(ledger ? RecordedDecisionLabel(decision) : CardCostText(proposal), "hq__case-cost"));
                tray.Add(card);
            }
        }
        // 頁送りは箱の下端に固定する（左の矢印・範囲と件数・右の矢印）。端の側の矢印は出さない。案内の間も全件を頁に分ける（開けるのは一番上の札だけ）
        AddTrayPager(tray, entryCount, entries.Count);
        _view.Add(tray);
    }

    // 裏の手の入口の印の付箋（社長指示と同じ置き場。印の付く稟議は社長指示の稟議ではない・Misconduct.MarkOnDraft）
    private static VisualElement EntryMark(string text)
    {
        var mark = Parts.MakeTag(text, Parts.TagTone.Gold);
        Parts.AttachStyle(mark);
        mark.AddToClassList("hq__case-mark");
        mark.pickingMode = PickingMode.Ignore;
        return mark;
    }

    // 社長が秘書に頼んで書かせた稟議の札の印（名詞の「社長指示」・ab4411fc k8・k9）
    private static VisualElement RequestedMark()
    {
        var mark = Parts.MakeTag(L.T("社長指示"), Parts.TagTone.Vermilion);
        Parts.AttachStyle(mark);
        mark.AddToClassList("hq__case-mark");
        mark.pickingMode = PickingMode.Ignore;
        return mark;
    }

    // 政権待ちの印（PL-13）の札の付箋。付箋の置き場（札の右下）は 1 か所なので、社長指示・裏の手の印が無いときだけ出す（印の中身は紙の見込みの内訳にもある）。
    // 状態の札なので色は地味な Plain（警告の金・指示の朱と分ける）
    private static bool ShowsElectionMark(Proposal proposal) => proposal.CanWaitElection && !proposal.Requested && proposal.MarkTag == null;

    private static VisualElement ElectionMark()
    {
        var mark = Parts.MakeTag(L.T("政権次第"), Parts.TagTone.Plain);
        Parts.AttachStyle(mark);
        mark.AddToClassList("hq__case-mark");
        mark.pickingMode = PickingMode.Ignore;
        return mark;
    }

    // 判断待ちの箱の 1 頁の件数。頁の範囲と矢印の有無は下の純関数（画面と GameRunCheck の (z11) が同じ関数を読む）
    public const int TrayPageSize = 5;

    // 範囲と件数の字（例「1–5 / 6件」）。0 件は「0件」だけ。範囲は 1 から数え、最後の頁は件数で止める
    public static string TrayPagerRange(int page, int total, int pageSize)
    {
        if (total <= 0) return L.T("0件");
        var first = page * pageSize + 1;
        // 見本の札だけが載る頁（数える稟議が前の頁で尽きた）は件数だけ
        if (first > total) return L.F("{0}件", total);
        var last = Math.Min(total, (page + 1) * pageSize);
        return L.F("{0}–{1} / {2}件", first, last, total);
    }

    public static bool TrayPagerShowsPrevious(int page) => page > 0;

    public static bool TrayPagerShowsNext(int page, int total, int pageSize) => (page + 1) * pageSize < total;

    // 上の帯の下端（AppHeader の .ah の高さ 80）・下の帯の上端（HqProposals.uss の .hq__footer の top 492）・帯との間の余白。紙・束・既読の一覧の位置はこの 3 つで決まる（GameRunCheck の (z21) も読む）
    public const float HeaderBottom = 80f;
    public const float FooterTop = 492f;
    public const float BandGap = 6f;
    // 稟議の紙の左端と上端（.hq__proposal-paper の left 242・.hq__view の top 80 と .hq__proposal-paper--desk の top 24）と右端 944。左の稟議の箱の右端は .hq__tray の left 12・幅 218
    public const float PaperLeft = 242f;
    public const float PaperTop = 104f;
    public const float PaperRight = 944f;
    public const float PaperBottom = FooterTop - BandGap;
    public const float ProposalTrayRight = 230f;
    // 束（.hq__circ-tray）の上端は .hq__view の上端 80 からの 256。下端は紙と同じ（下の帯の上端の手前）
    public const float ViewTop = 80f;
    public const float TrayTop = 336f;
    public const float TrayLeft = 724f;
    public const float TrayRight = 944f;
    public const float TrayBottom = FooterTop - BandGap;
    // 紙の × の置き場（紙の右上・層の座標）。inline で置く（GameRunCheck の (z23) が読む）
    public const float PaperCloseLeft = PaperRight - 48f;
    public const float PaperCloseTop = PaperTop + 6f;
    public const float PaperCloseWidth = 40f;
    public const float PaperCloseHeight = 32f;
    // 束の 1 頁の札の数（札 2 枚と頁送りが下の帯の上端の手前に収まる高さ）
    private const int CirculationPageSize = 2;
    // 札の字の幅（札 220 から左右の余白 12 ずつを引いた値・撮影で確かめた）
    private const float TrayTabTextWidth = 196f;

    // 題が 1 行に入らないときは、変換前の題の「・」の後ろで 2 行に割る（語の途中で割らない）。字の幅の見積もりは実画面より短く出るので、WrapLinesFor の余裕で判定する（knowhow/unity-ui-pitfalls.md）
    private static string TrayTitle(string title)
    {
        if (WrapLinesFor(title, TrayTabTextWidth, 12f).Count <= 1) return title;
        var cut = title.IndexOf('・');
        if (cut < 0) return title;
        var first = title.Substring(0, cut + 1);
        var second = title.Substring(cut + 1);
        var fits = WrapLinesFor(first, TrayTabTextWidth, 12f).Count == 1 && WrapLinesFor(second, TrayTabTextWidth, 12f).Count == 1;
        return fits ? first + "\n" + second : title;
    }

    private void BuildCirculationTray()
    {
        if (_reading || _referenceKind != ReferenceKind.None || StampShown()) return;
        if (_script != null)
        {
            BuildScriptCirculationTray();
            return;
        }
        var unread = UnreadCirculationIndices();
        var tray = Box("hq__circ-tray");
        tray.style.left = TrayLeft;
        tray.style.width = TrayRight - TrayLeft;
        tray.style.top = TrayTop - ViewTop;
        tray.style.height = TrayBottom - TrayTop;
        // 受け皿の絵（未決箱と同じ木）。札が床に浮かないよう、箱の外へ左右 8・上下 4 はみ出して敷く（ui-policy「操作の部品はその部屋の物として描く」）
        tray.Add(Ignored(Box("hq__circ-tray-art")));
        var heading = Text(L.T("回覧"), "hq__circ-heading");
        tray.Add(heading);
        // 未読の数は見出しの右の印（丸の中の数字）。0 件のときは印を出さない（ui-policy 型 9・20261031-43fe2308）
        var unreadBadge = Parts.MakeCountBadge(unread.Length);
        if (unreadBadge != null)
        {
            PlaceBadgeAfter(heading, unreadBadge);
            tray.Add(unreadBadge);
        }
        var page = ClampCirculationPage(unread.Length);
        var start = page * CirculationPageSize;
        for (var slot = 0; slot < CirculationPageSize && start + slot < unread.Length; slot++)
        {
            var index = unread[start + slot];
            tray.Add(Button(TrayTitle(CirculationBridge.Documents[index].Title), () => OpenCirculationPaper(index), "hq__circ-tab hq__circ-tab--" + slot));
        }
        // 空の束は、回覧が無いのか読み込めていないのかを分けて、何が届く所かを書く（PL 裁定・Nielsen「システム状態の可視性」）
        if (unread.Length == 0)
        {
            tray.Add(Text(L.T("回覧なし"), "hq__circ-empty"));
            tray.Add(Text(EmptyTrayNote, "hq__circ-empty-note"));
        }
        AddCirculationPager(tray, unread.Length);
        _view.Add(tray);
    }

    public const string EmptyTrayNote = "社長の決裁が要らない稟議がここに届きます";

    // 見出しの字の右に未読の印を置く。印を日本語の「回覧」の幅で決めた位置に置くと、訳の長い見出しの途中に重なって字が欠けた（予告の検収 shots-v7 の 6・8 コマ）
    private const float BadgeGap = 4f;
    private const float BadgeTop = 4f;

    private static void PlaceBadgeAfter(Label heading, VisualElement badge)
    {
        badge.style.top = BadgeTop;
        void Place()
        {
            var width = heading.MeasureTextSize(heading.text, 0f, VisualElement.MeasureMode.Undefined, 0f, VisualElement.MeasureMode.Undefined).x;
            badge.style.left = heading.layout.x + width + BadgeGap;
        }
        heading.RegisterCallback<GeometryChangedEvent>(_ => Place());
    }

    // 序章の回覧の箱（台本の 1 枚）。届いていなければ箱を出さない。見た目と置き場は本編の箱と同じ
    private void BuildScriptCirculationTray()
    {
        var document = _script.Circulation?.Invoke();
        if (document == null) return;
        var tray = Box("hq__circ-tray");
        tray.style.left = TrayLeft;
        tray.style.width = TrayRight - TrayLeft;
        tray.style.top = TrayTop - ViewTop;
        tray.style.height = TrayBottom - TrayTop;
        tray.Add(Ignored(Box("hq__circ-tray-art")));
        var heading = Text(L.T("回覧"), "hq__circ-heading");
        tray.Add(heading);
        if (!document.Read)
        {
            var badge = Parts.MakeCountBadge(1);
            if (badge != null)
            {
                PlaceBadgeAfter(heading, badge);
                tray.Add(badge);
            }
            tray.Add(Button(TrayTitle(document.Title), () => OpenScriptCirculation(document), "hq__circ-tab hq__circ-tab--0"));
        }
        else
        {
            tray.Add(Text(L.T("回覧なし"), "hq__circ-empty"));
            tray.Add(Text(EmptyTrayNote, "hq__circ-empty-note"));
        }
        _view.Add(tray);
    }

    // 序章の回覧の紙。読んで「閲」の判を押すと済む（本編の回覧の閲覧の印と同じ・未閲でも期は進むことは本編の紙で読む）
    private void OpenScriptCirculation(ScriptCirculation document)
    {
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = Box("hq__circ-layer");
        _circulationLayer.pickingMode = PickingMode.Ignore;
        HideDeskTray();
        var frame = PlaceCirculationSheet(Box("hq__circ-read-frame"));
        frame.Add(Text(L.T("回覧"), "hq__circ-read-heading"));
        frame.Add(Text(document.Title, "hq__script-circ-title"));
        for (var i = 0; i < document.Lines.Length; i++)
        {
            var line = Text(document.Lines[i], "hq__script-circ-line");
            line.style.top = 96f + 26f * i;
            frame.Add(line);
        }
        frame.Add(Button(L.T("確認印を押す"), () =>
        {
            document.Read = true;
            Sfx.Play(Sfx.Cue.Stamp);
            document.OnRead?.Invoke();
            CloseScriptCirculation();
        }, "hq__table-primary hq__script-circ-stamp " + Sfx.SilentClass));
        _circulationLayer.Add(frame);
        _circulationLayer.Add(PlacePaperClose(PaperClose.MarkSheet(PaperClose.Track(close => Button("×", close, "hq__circ-close"), CloseScriptCirculation))));
        _root.Add(_circulationLayer);
        SyncCirculationWindow();
    }

    private void CloseScriptCirculation()
    {
        CloseCirculationLayer();
        ShowDesk();
    }

    private static int[] UnreadCirculationIndices()
    {
        var documents = CirculationBridge.Documents;
        var indices = new List<int>();
        for (var index = 0; index < documents.Length; index++)
        {
            if (CirculationBridge.InTray(documents[index])) indices.Add(index);
        }
        return indices.ToArray();
    }

    private int ClampCirculationPage(int count)
    {
        var last = Math.Max(0, (count - 1) / CirculationPageSize);
        _circulationPage = Math.Min(Math.Max(_circulationPage, 0), last);
        return _circulationPage;
    }

    private void AddCirculationPager(VisualElement tray, int count)
    {
        if (count <= CirculationPageSize) return;
        var page = ClampCirculationPage(count);
        var last = (count - 1) / CirculationPageSize;
        if (page > 0) tray.Add(Button("‹", () => ChangeCirculationPage(-1), "hq__circ-arrow hq__circ-arrow--prev"));
        tray.Add(Text((page + 1) + " / " + (last + 1), "hq__circ-range"));
        if (page < last) tray.Add(Button("›", () => ChangeCirculationPage(1), "hq__circ-arrow hq__circ-arrow--next"));
    }

    private void ChangeCirculationPage(int delta)
    {
        _circulationPage += delta;
        ShowDesk();
    }

    private void OpenCirculationPaper(int index)
    {
        _circulationOrder = UnreadCirculationIndices();
        _circulationPosition = Array.IndexOf(_circulationOrder, index);
        if (_circulationPosition < 0) return;
        _deskCirculation ??= new CirculationView();
        ShowCirculationLayer();
    }

    private void MoveCirculationPaper(int delta)
    {
        _circulationPosition += delta;
        ShowCirculationLayer();
    }

    // 机の上に回覧の紙を重ねる。紙・読了印・全文の折り目は回覧の紙をそのまま使う。× で机に戻る（束のページ位置は保つ）
    // 回覧の紙・既読の一覧の枠は、稟議の紙と同じ左端・上端・右端と、下の帯の手前の下端に置く（定数を読む・(z21) も読む）
    private static VisualElement PlaceCirculationSheet(VisualElement sheet)
    {
        sheet.style.position = Position.Absolute;
        sheet.style.left = PaperLeft;
        sheet.style.top = PaperTop;
        sheet.style.width = PaperRight - PaperLeft;
        sheet.style.height = PaperBottom - PaperTop;
        return sheet;
    }

    private static Button PlacePaperClose(Button close)
    {
        close.style.position = Position.Absolute;
        close.style.left = PaperCloseLeft;
        close.style.top = PaperCloseTop;
        close.style.width = PaperCloseWidth;
        close.style.height = PaperCloseHeight;
        return close;
    }

    // 回覧の紙・既読の一覧を机の上に重ねるとき、机の束は隠す（紙の右の外に束の札の端が残るため）。束は ShowDesk で作り直される
    // 回覧の窓を机の上に開いた間は、回覧の束と左の判断待ちの箱を隠す。判断待ちの箱の札は窓の下でも hover の枠が付き、窓の後ろに提案が見えるため（F1b・F3）
    private void HideDeskTray()
    {
        var tray = _view.Q<VisualElement>(className: "hq__circ-tray");
        if (tray != null) tray.style.display = DisplayStyle.None;
        var proposals = _view.Q<VisualElement>(className: "hq__tray");
        if (proposals != null) proposals.style.display = DisplayStyle.None;
    }

    // 机の上の回覧の層を捨てる（稟議の札・束の札・頁送りで別の画面に移るとき。残すと新しい画面を覆う）
    private void CloseCirculationLayer()
    {
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = null;
        SyncCirculationWindow();
    }

    // 回覧の窓は机の上の層で画面は変わらないので、第二帯の印を窓の開閉に合わせる（開いている間は「回覧」・閉じたら「稟議」）（F1）
    private void SyncCirculationWindow()
    {
        if (_header != null) AppHeader.SetSub(_header, "proposals");
    }

    private void ShowCirculationLayer()
    {
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = Box("hq__circ-layer");
        _circulationLayer.pickingMode = PickingMode.Ignore;
        HideDeskTray();
        _circulationLayer.Add(PlaceCirculationSheet(_deskCirculation.BuildDeskPaper(_circulationOrder[_circulationPosition])));
        _circulationLayer.Add(PlacePaperClose(PaperClose.MarkSheet(PaperClose.Track(close => Button("×", close, "hq__circ-close"), CloseDeskCirculation))));
        if (_circulationPosition > 0) _circulationLayer.Add(Button("‹", () => MoveCirculationPaper(-1), "hq__circ-paper-prev"));
        if (_circulationPosition < _circulationOrder.Length - 1) _circulationLayer.Add(Button("›", () => MoveCirculationPaper(1), "hq__circ-paper-next"));
        _circulationLayer.Add(Text(L.F("{0} / {1}件", (_circulationPosition + 1), _circulationOrder.Length), "hq__circ-paper-count"));
        _root.Add(_circulationLayer);
        SyncCirculationWindow();
    }

    // 本社の机の回覧の台帳（段 B）。副タブ「回覧」の行き先。閲覧済みと未閲で綴じた回覧を Core から出す。行を押すと同じ枠の中で紙を開く
    private const int ReadPageSize = 5;

    internal void OpenReadCirculations()
    {
        _circulationReadPage = 0;
        ShowReadCirculationList();
    }

    private void ShowReadCirculationList()
    {
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = Box("hq__circ-layer");
        _circulationLayer.pickingMode = PickingMode.Ignore;
        HideDeskTray();
        var frame = PlaceCirculationSheet(Box("hq__circ-read-frame"));
        frame.Add(Text(L.F("回覧の台帳　{0}件", CirculationBridge.LedgerCount), "hq__circ-read-heading"));
        var reads = ReadCirculationIndices();
        if (reads.Length == 0)
        {
            frame.Add(Text(L.T("台帳の回覧はありません"), "hq__circ-read-empty"));
        }
        else
        {
            frame.Add(Text(L.T("件名"), "hq__circ-read-column hq__circ-read-column--title"));
            frame.Add(Text(L.T("確認の期限"), "hq__circ-read-column hq__circ-read-column--deadline"));
            frame.Add(Text(L.T("操作の状態"), "hq__circ-read-column hq__circ-read-column--state"));
            var page = ClampReadPage(reads.Length);
            var start = page * ReadPageSize;
            for (var slot = 0; slot < ReadPageSize && start + slot < reads.Length; slot++)
            {
                var index = reads[start + slot];
                var row = Button(string.Empty, () => ShowReadCirculationPaper(index), "hq__circ-read-row hq__circ-read-row--" + slot);
                var document = CirculationBridge.Documents[index];
                row.Add(Text(document.Title, "hq__circ-read-cell hq__circ-read-cell--title"));
                row.Add(Text(CirculationBridge.DeadlineInline(document), "hq__circ-read-cell hq__circ-read-cell--deadline"));
                row.Add(Text(CirculationBridge.StateText(document), "hq__circ-read-cell hq__circ-read-cell--state"));
                row.Add(Text("›", "hq__circ-read-go"));
                frame.Add(row);
            }
            AddReadPager(frame, reads.Length);
        }
        _circulationLayer.Add(frame);
        // 枠の子にすると位置（left 896・top 110）が枠の左上から効き、画面の外に出る。層の子にして層の座標で置く
        _circulationLayer.Add(PlacePaperClose(PaperClose.MarkSheet(PaperClose.Track(close => Button("×", close, "hq__circ-close"), CloseCirculationPaper))));
        _root.Add(_circulationLayer);
        SyncCirculationWindow();
    }

    // 一覧の行を押した紙。× と Esc は一覧へ戻る（紙の上の「？」の札・全文の幕が開いていれば、それだけ閉じる）
    private void ShowReadCirculationPaper(int index)
    {
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = Box("hq__circ-layer");
        _circulationLayer.pickingMode = PickingMode.Ignore;
        _deskCirculation ??= new CirculationView();
        HideDeskTray();
        _circulationLayer.Add(PlaceCirculationSheet(_deskCirculation.BuildDeskPaper(index)));
        _circulationLayer.Add(PlacePaperClose(PaperClose.MarkSheet(PaperClose.Track(close => Button("×", close, "hq__circ-close"), CloseReadCirculationPaper))));
        _root.Add(_circulationLayer);
        SyncCirculationWindow();
    }

    private static int[] ReadCirculationIndices()
    {
        var documents = CirculationBridge.Documents;
        var indices = new List<int>();
        for (var index = 0; index < documents.Length; index++)
        {
            if (!CirculationBridge.InTray(documents[index])) indices.Add(index);
        }
        return indices.ToArray();
    }

    private int ClampReadPage(int count)
    {
        var last = Math.Max(0, (count - 1) / ReadPageSize);
        _circulationReadPage = Math.Min(Math.Max(_circulationReadPage, 0), last);
        return _circulationReadPage;
    }

    private void AddReadPager(VisualElement frame, int count)
    {
        if (count <= ReadPageSize) return;
        var page = ClampReadPage(count);
        var last = (count - 1) / ReadPageSize;
        if (page > 0) frame.Add(Button("‹", () => ChangeReadPage(-1), "hq__circ-arrow hq__circ-read-arrow--prev"));
        frame.Add(Text((page + 1) + " / " + (last + 1), "hq__circ-read-range"));
        if (page < last) frame.Add(Button("›", () => ChangeReadPage(1), "hq__circ-arrow hq__circ-read-arrow--next"));
    }

    private void ChangeReadPage(int delta)
    {
        _circulationReadPage += delta;
        ShowReadCirculationList();
    }

    private void CloseCirculationPaper()
    {
        Sfx.Play(Sfx.Cue.Place);
        _circulationLayer?.RemoveFromHierarchy();
        _circulationLayer = null;
        ShowDesk();
    }

    // 机の回覧の紙の × と Esc。紙の上の「？」の札・全文の幕を先に閉じ、無ければ机へ戻る（層の × は前順で最後に来るので、閉じ先をここで選ぶ）
    private void CloseDeskCirculation()
    {
        if (!_deskCirculation.CloseTop()) CloseCirculationPaper();
    }

    // 一覧の行の紙の × と Esc。紙の上の「？」の札・全文の幕を先に閉じ、無ければ一覧へ戻る
    private void CloseReadCirculationPaper()
    {
        if (_deskCirculation.CloseTop()) return;
        Sfx.Play(Sfx.Cue.Place);
        ShowReadCirculationList();
    }

    private void AddTrayPager(VisualElement tray, int entryCount, int countedTotal)
    {
        var page = ClampTrayPage(entryCount);
        if (TrayPagerShowsPrevious(page)) tray.Add(Button("‹", () => ChangeTrayPage(-1), "hq__tray-prev hq__tray-arrow hq__tray-arrow--prev"));
        tray.Add(Text(TrayPagerRange(page, countedTotal, TrayPageSize), "hq__tray-range"));
        if (TrayPagerShowsNext(page, entryCount, TrayPageSize)) tray.Add(Button("›", () => ChangeTrayPage(1), "hq__tray-next hq__tray-arrow hq__tray-arrow--next"));
    }

    private void ToggleLedger()
    {
        _trayDetail = _trayDetail == TrayDetail.Ledger ? TrayDetail.Cards : TrayDetail.Ledger;
        _trayPage = 0;
        // 未決箱へ戻ると一覧は 1 頁目なので、表紙も 1 頁目の先頭にする（送った先の頁の稟議が表紙に残り、見えている一覧と食い違った・Sol の検収 monkey-fix）
        if (_selected == null && _trayDetail != TrayDetail.Ledger && PendingProposals().Count > 0) _coverProposal = PendingProposals()[0];
        ShowDesk();
    }

    private void BuildDeskPaper()
    {
        if (_selected == null)
        {
            var empty = Box("hq__empty-paper");
            BuildInvestmentComparison(empty);
            _view.Add(empty);
            return;
        }
        if (_filingResult)
        {
            _view.Add(BuildDecisionReceiptPaper());
            _view.Add(BuildDecisionReportPaper());
            return;
        }
        var paper = Box("hq__proposal-paper");
        paper.AddToClassList("hq__proposal-paper--desk");
        paper.name = "hqProposalPaper";
        // Esc で場面を飛ばした押しで開く紙は、同じ押しの MeetingController の CloseTop に閉じさせない（撮影 ur61b の 007）
        // × は読んでいた案を表紙に残して机へ戻る（先頭に戻すと比べていた束を探し直す・検収 k54b A-04）
        paper.Add(PaperClose.MarkSheet(PaperClose.Create(CloseReadingPaper, escape: !Presenter.SkippingByEscape)));
        BuildDeskBody(paper);
        _view.Add(paper);
        BuildDecisionRow();
    }

    // 判断の 3 択は下の帯（画面 y 492〜）に覆われないよう、帯より上（画面 y 432〜466）に置く。押印は下の帯の右の枠（BuildDeskFooter）
    private void BuildDecisionRow()
    {
        if (!DecisionChoicesShown()) return;
        // 釦が机に浮かないよう、判子置きの皿を先に敷く（ui-policy「操作の部品はその部屋の物として描く」）
        _view.Add(Ignored(Box("hq__stamp-tray")));
        // 並びは横の列。選べない判断を出さないので、無い札の分は詰まり、列の幅いっぱいに札が伸びる（札の幅は字の長さで決まり、「条件付き承認」も枠に収まる・掃き出し A14・A18）
        var decisionRow = Box("hq__decision-row");
        _view.Add(decisionRow);
        AddDeskDecision(decisionRow, Decision.Approve, L.T("承認"), 0);
        // 条件付き承認は Core が条件の候補を返す案だけ（ProposalBridge.ConditionOptions・S01 C10 の 5 判断）
        AddDeskDecision(decisionRow, Decision.Conditional, L.T("条件付き承認"), 1);
        // 当期 3 回差し戻した案は、差し戻しの代わりに次期まで保留を出す（最初から承認・却下・保留を選べる・S01:81・135）。
        // 政権待ちの印のある案は、差し戻しの回数に関わらず保留の札を「選挙後に回す」にして足す（PL-14。士気を下げない外部待ちなので、ただの保留は並べない）
        if (_selected.ReturnCount >= 3 && !_selected.CanWaitElection) AddDeskDecision(decisionRow, Decision.Hold, L.T("翌四半期まで保留"), 2);
        else AddDeskDecision(decisionRow, Decision.Return, L.T("差し戻し"), 2);
        if (_selected.CanWaitElection) AddDeskDecision(decisionRow, Decision.Hold, L.T("選挙後に回す"), 3);
        AddDeskDecision(decisionRow, Decision.Reject, L.T("却下"), _selected.CanWaitElection ? 4 : 3);
        if (_reading && StampShown()) _view.Add(BuildSealBox());
        var reasonText = StampReasonText();
        if (reasonText == null) return;
        var reason = Box("hq__table-stamp-reason");
        // 色の変数（--color-*）は使う所にだけ付ける（机の根に付けると組み直しのたびに全要素で Parts.uss の規則を照合して重い）
        Parts.AttachTokens(reason);
        // 承認を断る理由（期末・承認の断り・同じ料金の競合）は、読む画面でだけ頭に「承認できません」を出す（理由の行だけでは何の注意か分からなかった・検収 reason/terra2.md）。
        // 理由の字は検査が照らすので変えず、頭は別の行にする。机の画面の箱は 1 行なので出さない（Hq の USS）
        var blocksApproval = reasonText == L.T("最後の四半期は取締役会に回せません") || reasonText == ProposalBridge.ApprovalBlockedText(_selected);
        if (blocksApproval) reason.Add(Ignored(Text(L.T("承認できません"), "hq__table-stamp-reason-head")));
        reason.EnableInClassList("hq__table-stamp-reason--headed", blocksApproval);
        reason.Add(Ignored(Text(reasonText, "hq__table-stamp-reason-line hq__table-stamp-reason-line--0")));
        _view.Add(Ignored(reason));
    }

    // 押印の理由の箱の一言（無ければ null）。押せない承認は判断を選ぶ前から一言を出す。箱は 1 つなので、求める字（理由・条件）が要るときはそちらを優先する
    private string StampReasonText()
    {
        if (ProposalBridge.ApprovalBlockedAtTermEnd(_selected) && (_stagedDecision == Decision.None || IsApproval(_stagedDecision)))
            return L.T("最後の四半期は取締役会に回せません");
        // 押す前に承認の断りと同じ料金の競合を出す（design-gap P2-4・P2-7）
        if (_script == null && (_stagedDecision == Decision.None || _stagedDecision == Decision.Approve))
        {
            var blocked = ProposalBridge.ApprovalBlockedText(_selected);
            if (blocked != null) return blocked;
            if (_stagedDecision == Decision.None && ProposalBridge.OpenPriceRivalText(_selected) is { } rival) return rival;
        }
        if (_stagedDecision == Decision.None || !CanChoose(_stagedDecision)) return null;
        // 保留を選んだら押す前に失う物を出す（design-gap P3-5）。断りの一言があればそちらが先
        if (_stagedDecision == Decision.Hold && _refusalNotice.Length == 0 && _script == null) return _selected.CanWaitElection ? ProposalBridge.RegimeWaitText(_selected) : ProposalBridge.HoldLossText(_selected);
        // 関連書類の紙と重なるため（押印の断りの一言は重なっても出す）
        if (_refusalNotice.Length == 0 && (!_commitNeedsChoice || CanCommitStagedDecision() || _referenceKind != ReferenceKind.None)) return null;
        if (_refusalNotice.Length > 0) return _refusalNotice;
        return _stagedDecision == Decision.Return ? L.T("理由を選んでください") : L.T("条件を選んでください");
    }

    // 序章の稟議の申請額は話の数で、今期の予算ではない
    private string CostLabel => _script != null ? L.T("申請額：") : L.T("今四半期の申請額：");

    // 申請額（旧い億）は稟議の Cost（Core の今期の支出）から取る。番号で見本の表を引かない
    private static float RequestedOku(Proposal proposal) => float.Parse(proposal.Cost, CultureInfo.InvariantCulture);

    // 申請額の字（単位を含む）。1 万ドルの丸めで 0 に見える正の額は「1万ドル未満」（ProposalBridge.OkuLabel と同じ規則）
    private static string CostText(Proposal proposal) => ProposalBridge.DisplayCost(proposal);
    // 札の申請額（幅 100px・12px）。全部の行で額だけを出す。「申請 」を付けると最長の「12億3,000万ドル」（93px）に付かず、行ごとに書き方と左端が変わった（画面の掃き出し N2）。何の額かは開いた紙の「今四半期の申請額」が言う
    private static string CardCostText(Proposal proposal) => CostText(proposal);

    // 確保額の字（承認のときだけ確保額になる。同じ規則）
    private static string ReservedText(Proposal proposal, Decision decision) => proposal.CostTiny && IsApproval(decision) ? Money.TinyText : L.F("{0}ドル", Money.Show(ReservedAmount(proposal, decision)));

    private static string DisplayTitle(Proposal proposal)
    {
        return proposal.Title;
    }

    private static string TrayTitle(Proposal proposal)
    {
        var title = proposal.Title;
        var colon = title.IndexOf('：');
        if (colon >= 0) return title.Substring(colon + 1);
        var city = title.IndexOf("市の", StringComparison.Ordinal);
        return city >= 0 ? title.Substring(city + 2) : title;
    }

    private static string TrayShortTitle(Proposal proposal)
    {
        var title = DisplayTitle(proposal);
        var separator = title.IndexOf('／');
        return separator >= 0 ? title.Substring(separator + 1) : TrayTitle(proposal);
    }

    private const int TrayListTitleOneLineChars = 12;
    // 一覧の札の題（行為｜対象）。ProposalBridge が種類ごとに作った題を使い、無いときは従来の短い題。長い題は「｜」の後で 2 行に割る。1 行は 12 字まで（札の幅 168・12px の太字に余裕を見た数。根拠: 撮影 scratch/dec097/shots-desk15/shots/ の未決箱で 16 字の題が「ービス」の行頭に割れた）
    private static string TrayListTitle(Proposal proposal)
    {
        var title = string.IsNullOrEmpty(proposal.ListTitle) ? TrayShortTitle(proposal) : proposal.ListTitle;
        if (TrayEms(title) <= TrayListTitleOneLineChars) return title;
        // 2 行目も 12 字を超えると 3 行に折れて札の上の番号に重なる（検収 k54b A-05「山間ほか1地域・安いサービス」）ので、各行を 12 字に詰めて「…」で切る
        // 訳の題の区切りは半角の「 | 」（英語で 2 行目が出ず 1 行目の途中で切れた）。行を分ければ区切りは要らないので落とす
        var lines = title.Replace("｜", "｜\n").Replace(" | ", "\n").Split('\n');
        for (var i = 0; i < lines.Length; i++)
        {
            if (TrayEms(lines[i]) <= TrayListTitleOneLineChars) continue;
            var cut = lines[i];
            while (cut.Length > 0 && TrayEms(cut) + TrayEms("…") > TrayListTitleOneLineChars) cut = cut.Substring(0, cut.Length - 1);
            lines[i] = cut + "…";
        }
        return string.Join("\n", lines);
    }

    // 字数を全角の字の幅で数える（半角の字は 0.55）。訳の 12px の太字は全角の 0.54（英語）〜0.6（ロシア語）の幅で、字数で切ると英語の題が札に余白を残して「Customer ac…」になった（20261208-8c110ff4・text_width.py の実測）。
    // 0.6 の字でも 12 字ぶんは 157px で札の幅 168 に入る。日本語以外の画面では全角の「｜」は半角になる（Terms.HalfWidth）ので半角で数える
    private static float TrayEms(string text)
    {
        var ems = 0f;
        foreach (var c in text) ems += c >= '⺀' && !(c == '｜' && !L.IsJapanese) ? 1f : 0.55f;
        return ems;
    }

    // 題は 1 行ずつ別の札にし、2 行目の位置を USS（hq__case-title--2）で決める。UI Toolkit は line-height を受け付けず、書体の行の高さ（約 17px）のままでは 2 行目が太い下枠に接した（Sol の検収 sol-play-c）
    private static void AddTrayTitle(VisualElement card, Proposal proposal)
    {
        var lines = TrayListTitle(proposal).Split('\n');
        for (var i = 0; i < lines.Length; i++) card.Add(Text(lines[i], i == 0 ? "hq__case-title" : "hq__case-title hq__case-title--2"));
    }

    public static string TrayShortName(string number) => SharedProposals.Find(proposal => proposal.Number == number) is { } found ? TrayShortTitle(found) : number;

    private void BuildInvestmentComparison(VisualElement paper)
    {
        // 対応済の一覧を開いている間は未決の表紙と「開く」を出さない（0 件の一覧の横に未決の稟議が残って見えた・モンキーテスト B-009）
        if (_trayDetail == TrayDetail.Ledger)
        {
            paper.Add(Text(_records.Count == 0 ? L.T("対応済の稟議はありません。") : L.T("左の稟議書を押して読めます。"), "hq__comparison-empty"));
            return;
        }
        if (_coverProposal == null)
        {
            paper.Add(Text(L.T("未決の稟議はありません。"), "hq__comparison-empty"));
            return;
        }
        paper.Add(Text(_coverProposal.Title, "hq__proposal-cover-title"));
        paper.Add(Text(string.IsNullOrEmpty(_coverProposal.Forecast) ? L.T("記載なし") : _coverProposal.Forecast, "hq__proposal-cover-fact hq__proposal-cover-fact--forecast"));
        paper.Add(Text(CostLabel + CostText(_coverProposal),"hq__proposal-cover-fact hq__proposal-cover-fact--reserved"));
        paper.Add(Button(L.F("{0}の稟議を開く", _coverProposal.Shown), OpenCoveredProposal, "hq__proposal-cover-open"));
    }

    private void SelectCover(Proposal proposal)
    {
        if (_animating || _closing || SharedCommitPending) return;
        CloseCirculationLayer();
        ShowInbox(proposal);
    }

    private void OpenCoveredProposal()
    {
        if (_coverProposal == null || _animating || _closing || SharedCommitPending) return;
        if (!PresenterScenes || _script != null || SharedPresentedProposalVersions.Contains(PresenterKey(_coverProposal)))
        {
            OpenCoveredProposalNow();
            return;
        }
        StartOpeningPresenter(_coverProposal);
    }

    private void OpenCoveredProposalNow(Proposal proposal = null)
    {
        proposal ??= _coverProposal;
        if (proposal == null || _closing || SharedCommitPending) return;
        _selected = proposal;
        _paperPage = 0;
        _paperContent = PaperContent.Summary;
        _showingResult = false;
        _stagedDecision = Decision.None;
        Sfx.Play(Sfx.Cue.Paper);
        ShowProposal(true);
    }

    private static string PresenterKey(Proposal proposal) => proposal.Number + "|" + proposal.Version;

    private void StartOpeningPresenter(Proposal proposal)
    {
        var scene = BuildPresenterScene(L.F("起案者｜{0}", proposal.Proposer), RingiSpeech.Opening(SpeechRequest(proposal, Array.Empty<string>())).Text, false);
        AddPresenterSketch(scene, proposal, besideSpeech: true);
        // 起案者が来る: ノックのあと扉が開く
        Sfx.PlayThen(scene, Sfx.Cue.Knock, Sfx.Cue.Door);
        BeginPresenter(scene, () => FinishOpeningPresenter(proposal), () => FinishOpeningPresenter(proposal));
    }

    private void FinishOpeningPresenter(Proposal proposal)
    {
        SharedPresentedProposalVersions.Add(PresenterKey(proposal));
        EndPresenter();
        OpenCoveredProposalNow(proposal);
    }

    private RingiSpeech.Request SpeechRequest(Proposal proposal, IReadOnlyList<string> reasons)
    {
        var number = int.TryParse(proposal.Number, NumberStyles.Integer, CultureInfo.InvariantCulture, out var parsed) ? parsed : 0;
        var seed = GameRun.MasterSeed == 0 ? GameRun.PlannedSeed : GameRun.MasterSeed;
        return new RingiSpeech.Request(seed, number, proposal.Title, ProposalBridge.DisplayCost(proposal), proposal.ReturnCount, reasons);
    }

    private VisualElement BuildPresenterScene(string speaker, string text, bool rightSide)
    {
        var scene = new VisualElement();
        Parts.AttachStyle(scene);
        PersonSheet.AttachStyle(scene);
        scene.AddToClassList("ringi-presenter__scene");
        if (rightSide) scene.AddToClassList("ringi-presenter__scene--right");
        scene.Add(Parts.MakeTag(speaker, Parts.TagTone.Gold));
        // 話し手は金の名札だけに出す。吹き出しにも同じ名を足すと名札が二重になる。
        scene.Add(Parts.MakeBubble(null, text, rightSide));
        return scene;
    }

    // 起案者の絵の入口はここだけに集め、PersonSheet と同じ person-sketch-* の読み方を使う。
    // 絵は起案者が話すときだけ出す（社長の場面に出すと話し手と食い違う）。絶対配置なので先頭に入れ、吹き出しを絵の上に出す。
    private static void AddPresenterSketch(VisualElement scene, Proposal proposal, bool besideSpeech = false)
    {
        if (proposal?.Face == null || !PersonRoster.HasSketch(proposal.Face)) return;
        var portrait = Box("ringi-presenter__portrait");
        PersonSheet.AddSketch(portrait, proposal.Face, 0f, 28f, 180f);
        scene.Insert(0, portrait);
        if (besideSpeech) scene.AddToClassList("ringi-presenter__scene--left-portrait");
    }

    private void BeginPresenter(VisualElement scene, Action advance, Action skip = null, bool dismissal = false)
    {
        EndPresenter();
        SharedPresenterClose = EndPresenter;
        _presenterIsDismissal = dismissal;
        _presenter = new Presenter(_root, scene, advance, skip ?? (() => { EndPresenter(); }), OnPresenterDetached);
        // 開いている帯の説明の窓は話の層より上に保つ（話の押しの層の裏に隠れて閉じられなくしない）
        _headerHelpLayer?.BringToFront();
    }

    private void EndPresenter()
    {
        _speechTyper?.Stop();
        _presenterReply?.Pause();
        _presenterReply = null;
        _presenter?.Close();
        _presenter = null;
        _presenterIsDismissal = false;
        SharedPresenterClose = null;
        _presenterProposal = null;
        _presenterReplyShown = false;
    }

    private void OnPresenterDetached()
    {
        _presenterReply?.Pause();
        _presenterReply = null;
        _presenter = null;
        _presenterIsDismissal = false;
        SharedPresenterClose = null;
        _presenterProposal = null;
        _presenterReplyShown = false;
    }

    private void KeepPresenterOnTop()
    {
        if (_presenter == null) return;
        if (!_presenter.IsAttached) { EndPresenter(); return; }
        _presenter.BringToFront();
    }

    private void BuildDeskBody(VisualElement paper)
    {
        var body = Box(_showingResult ? "hq__paper-body" : "hq__table-body");
        if (_paperContent == PaperContent.Decision)
        {
            AddPaperHeading(paper, _selected.Shown, TrayShortTitle(_selected));
            // 押す前の判断材料（見込み・今期の申請額）を読む頁と同じ字・位置で頭に出す（H2・根拠: docs/showcase/play-intent.md 機能の優先度 段 1）
            AddProposalFacts(paper);
            body.AddToClassList("hq__table-body--trial");
            BuildDecisionTrial(body);
            paper.Add(body);
            return;
        }
        // 番号と題を固定の見出しに分け、続けて読む紙の順を示す（ui-policy「全画面の型」4）。本文の窓だけがスクロールする
        AddPaperHeading(paper, _selected.Shown, _selected.Title);
        AddProposalFacts(paper);
        var pages = BuildContinuousPaperBody(body, 0);
        paper.Add(body);
        AddDeskPager(paper, pages);
    }

    // 稟議書の頁送り（54 点の 211: 人事情報と同じ左右の釦。ホイールに頼らない・docs/ui/README.md の操作の要件）。頁が 1 枚なら出さない
    private void AddDeskPager(VisualElement paper, int pages)
    {
        if (pages <= 1) return;
        paper.Add(Box("hq__paper-footer-line hq__desk-pager-line"));
        if (_paperPage > 0) paper.Add(Button(L.T("‹ 前の頁"), () => ChangeDeskPage(-1, pages), "hq__paper-prev hq__desk-pager"));
        paper.Add(Text((_paperPage + 1) + " / " + pages, "hq__paper-page-number hq__desk-page-number"));
        if (_paperPage + 1 < pages) paper.Add(Button(L.T("次の頁 ›"), () => ChangeDeskPage(1, pages), "hq__paper-next hq__desk-pager hq__desk-next"));
    }

    private void ChangeDeskPage(int delta, int pages)
    {
        var page = Mathf.Clamp(_paperPage + delta, 0, pages - 1);
        if (page == _paperPage) return;
        _paperPage = page;
        Sfx.Play(Sfx.Cue.Paper);
        _script?.PageShown?.Invoke(_selected, page);
        ShowDesk();
    }

    // 頁の頭の行の番号。1 頁は rowsPerPage 行まで。頁の最後の行が見出しだけなら、見出しごと次の頁へ送る
    private static List<int> PageStarts(IReadOnlyList<bool> headingRows, int rowsPerPage)
    {
        var starts = new List<int>();
        var start = 0;
        while (start < headingRows.Count)
        {
            starts.Add(start);
            var end = Math.Min(start + rowsPerPage, headingRows.Count);
            // 真の行（見出し・塊の途中）で頁を終えない。塊が続く限り戻す（1 頁より長い塊は切る）
            while (end < headingRows.Count && end - 1 > start && headingRows[end - 1]) end--;
            // 頭から塊が 1 頁を超えて続くときは、頭の 1 行だけの頁にせず 1 頁ぶんで切る
            if (end == start + 1 && headingRows[start]) end = Math.Min(start + rowsPerPage, headingRows.Count);
            start = end;
        }
        return starts;
    }

    // 固定の見出しの下の一言・申請額と、その下の区切り線。本文の窓はこの線の下から始まる
    private void AddProposalFacts(VisualElement paper)
    {
        var forecast = string.IsNullOrEmpty(_selected.Forecast) ? L.T("記載なし") : _selected.Forecast;
        paper.Add(Text(forecast, "hq__paper-fact hq__paper-fact--forecast"));
        paper.Add(Text(CostLabel + CostText(_selected),"hq__paper-fact hq__paper-fact--reserved"));
        // 目標の印は申請額の行の右寄せ。有利な見込みの行に並べると、印が 2 つのとき最長の組（338px）と合わせて 443px で紙の内側 442px を超える。根拠: docs/showcase/ui-policy.md 型 9（印は字の札にしない・地と縁を付けない）
        var goalMarks = ProposalBridge.GoalMarksOf(_selected.ForecastRows);
        if (goalMarks.Length > 0) paper.Add(Text(string.Join(" ", goalMarks), "hq__paper-fact hq__paper-goal-mark"));
        paper.Add(PaperRule(1));
    }

    // 固定の見出し: 番号の札（枠つき）・題（太字・最大 2 行・2 行目の末尾を「…」に替えて収める）・下の区切り線。紙の × は PaperClose が右上に付ける
    private static void AddPaperHeading(VisualElement paper, string number, string title)
    {
        paper.Add(Text(number, "hq__paper-number hq__serif"));
        var lines = WrapLines(Terms.Convert(title), PaperTitleWidth);
        if (lines.Count > PaperTitleLines)
        {
            lines = lines.GetRange(0, PaperTitleLines);
            var last = lines[PaperTitleLines - 1];
            lines[PaperTitleLines - 1] = last.Substring(0, Math.Max(0, last.Length - 1)) + "…";
        }
        var heading = Text(string.Join("\n", lines), "hq__paper-title hq__serif");
        heading.AddToClassList(Terms.NoConvertClass);
        paper.Add(heading);
        paper.Add(PaperRule(0));
    }

    // 紙の中の区切り線（0 は題の下・1 は申請額の下）。線は押せない物なので Ignored（押せる見た目にしない・ui-policy 原則 1）
    private static VisualElement PaperRule(int index) => Ignored(Box("hq__paper-rule hq__paper-rule--" + index));

    // 頁の数を返す（結果の頁は 1）
    private int BuildContinuousPaperBody(VisualElement body, int startPage)
    {
        var scroll = NewLineScroll("hq__table-scroll");
        var lastPage = 1;
        // 行ごとの見出しかどうか。窓の最下段が見出しだけにならないよう、窓の高さを決めるときに使う
        var headingRows = new List<bool>();
        if (startPage == 0)
        {
            // 部長の増員は候補を選ぶのが判断の中身なので、1 頁目の頭に置く
            AddPromotionCandidates(scroll, headingRows);
            AddStatusLines(scroll, headingRows);
            AddKeyPoints(scroll, headingRows);
            AddConsultationLines(scroll, headingRows);
        }
        for (var pageIndex = startPage; pageIndex <= lastPage; pageIndex++)
        {
            var page = DeskPageLines(pageIndex);
            if (page.lines.Length == 0) continue;
            var headingCount = AddWrapped(scroll, page.heading, DeskBodyTextWidth, "hq__scroll-heading hq__serif");
            for (var i = 0; i < headingCount; i++) headingRows.Add(true);
            if (pageIndex == ForecastPageIndex)
            {
                AddForecastRows(scroll, _selected.ForecastRows, headingRows);
                continue;
            }
            for (var lineIndex = 0; lineIndex < page.lines.Length; lineIndex++)
            {
                var line = page.lines[lineIndex];
                if (line == _selected.Title) continue;
                var lineCount = AddWrapped(scroll, line, DeskBodyTextWidth, "hq__scroll-line" + ToneOfLine(line));
                for (var i = 0; i < lineCount; i++) headingRows.Add(false);
            }
        }
        // 結果の頁は窓の高さを決めない
        if (_showingResult)
        {
            RestoreScroll(scroll, ProposalScrollOffset(), SetProposalScrollOffset);
            body.Add(scroll);
            return 1;
        }
        var rows = scroll.contentContainer.childCount;
        var whole = PaperWindowHeight(DeskBodyHeight, LineHeight, headingRows);
        // 1 枚に収まるか、行の札と行の数が合わない（頁に切れない）ときは今までどおり 1 枚の窓
        if (rows != headingRows.Count || rows * LineHeight <= whole)
        {
            RestoreScroll(scroll, ProposalScrollOffset(), SetProposalScrollOffset);
            body.style.height = whole;
            scroll.style.height = whole;
            body.Add(scroll);
            return 1;
        }
        var rowsPerPage = Mathf.FloorToInt((DeskBodyHeight - DeskPagerHeight) / LineHeight);
        var starts = PageStarts(headingRows, rowsPerPage);
        _paperPage = Mathf.Clamp(_paperPage, 0, starts.Count - 1);
        var from = starts[_paperPage];
        var to = _paperPage + 1 < starts.Count ? starts[_paperPage + 1] : rows;
        var index = 0;
        foreach (var row in scroll.contentContainer.Children())
        {
            row.style.display = index >= from && index < to ? DisplayStyle.Flex : DisplayStyle.None;
            index++;
        }
        scroll.verticalScrollerVisibility = ScrollerVisibility.Hidden;
        var windowHeight = rowsPerPage * LineHeight;
        body.style.height = windowHeight;
        scroll.style.height = windowHeight;
        body.Add(scroll);
        return starts.Count;
    }

    // 書類の状態を本文の頭に出す（第何版・当期の差し戻し n/3・起案者と起案期・期限）
    private void AddStatusLines(VisualElement scroll, List<bool> headingRows)
    {
        if (_selected.StatusLines.Length == 0) return;
        var count = AddWrapped(scroll, L.T("書類の状態"), DeskBodyTextWidth, "hq__scroll-heading hq__serif");
        for (var i = 0; i < count; i++) headingRows?.Add(true);
        // 起案者の顔を書類の状態の右に置き、押すと人事情報の紙（共通部品・能力の棒）が開く（32 点の 25・U-15）。字は顔の手前で折り返す
        var key = _selected.ProposerKey;
        var hasFace = key != null && PersonRoster.TryFind(key, out _);
        var first = scroll.contentContainer.childCount;
        var statusRows = 0;
        foreach (var line in _selected.StatusLines) statusRows += AddFieldLine(scroll, line, string.Empty, hasFace ? ProposerFaceSize + 8f : 0f);
        // 顔は最後の行に付けて上へずらすので、行が頁の切れ目で分かれると前の頁の分だけ紙の上にはみ出して切れた（人の報告 20261202-8f24f6d7）。
        // 顔がある間は最後の行の手前まで「次の行と同じ頁に置く」印（headingRows の真）にし、頁を塊の途中で切らない
        for (var i = 0; i < statusRows; i++) headingRows?.Add(hasFace && i < statusRows - 1);
        if (!hasFace || scroll.contentContainer.childCount <= first) return;
        var face = new Button(() => PersonSheet.Open(_root, new[] { key }, 0)) { text = string.Empty };
        face.AddToClassList("hq__proposer-face");
        PersonSheet.AttachStyle(face);
        PersonSheet.AddFace(face, key, 0f, 0f, ProposerFaceSize);
        // 後ろの行の字が押しを取らないよう、書類の状態の最後の行に付けて頭の行の高さまで上げる
        var last = scroll.contentContainer.childCount - 1;
        face.style.top = -(last - first) * LineHeight;
        scroll.contentContainer[last].Add(face);
    }

    // 部長の増員（R-041）の候補。Core が起案時に固定した 3 人を推薦の順に並べ、行を押すとその人に選び直す（OfficerPromotion.Choose・未決のあいだだけ）。
    // 能力は人事情報の紙（共通部品）で見比べる（32 点の 25・U-15 の起案者の欄と同じ形）
    private void AddPromotionCandidates(VisualElement scroll, List<bool> headingRows)
    {
        var rows = ProposalBridge.PromotionRowsOf(_selected);
        if (rows.Length == 0) return;
        var choosable = !_showingResult && !_filingResult && !SharedCommitPending && !_selected.Completed;
        // 選べるときは見出しで選べると言う（小さな丸と字だけの行では選べると気づかなかった・人の報告 20261202-d3037c8f）
        var count = AddWrapped(scroll, choosable ? L.T("候補（押して選ぶ）") : L.T("候補"), DeskBodyTextWidth, "hq__scroll-heading hq__serif");
        for (var i = 0; i < count; i++) headingRows?.Add(true);
        var keys = new List<string>();
        Parts.AttachStyle(scroll);
        foreach (var row in rows)
        {
            var officerId = row.OfficerId;
            // 1 人を名前の行と内訳の行の 2 行の札にし、どちらの行を押しても選べる（行は頁送りの数え方のまま 2 行）。選んでいる人は塗った札
            foreach (var head in new[] { true, false })
            {
                var line = Parts.MakeCandidateRow(head ? row.Head : row.Detail, () => ChoosePromotionCandidate(officerId), head, row.Selected, head ? row.Score : null);
                line.AddToClassList("hq__scroll-line");
                // 指で 1 人に絞れるよう名前の行は 2 行分（札全体で 51px）、内訳は 13px（20261202-5c23c528 の B6）
                line.AddToClassList(head ? "hq__candidate-head" : "hq__candidate-detail");
                // 決めた後（結果の紙・押印の途中）は選び直せないので押しを受けない
                if (!choosable) line.pickingMode = PickingMode.Ignore;
                scroll.Add(line);
                // 頁送りは子 1 つを行 1 つと数える（BuildContinuousPaperBody）。2 行分の名前の行の後に高さ 0 の子を置いて数えをそろえる
                if (head) scroll.Add(ScrollSpacer());
            }
            headingRows?.Add(true);
            headingRows?.Add(true);
            headingRows?.Add(false);
            if (row.PersonKey != null && PersonRoster.TryFind(row.PersonKey, out _)) keys.Add(row.PersonKey);
        }
        if (keys.Count == 0) return;
        // 字のリンクでは押せると分からず指で狙えなかった（20261202-5c23c528 の B7）。2 行分の高さのボタンにする
        scroll.Add(Button(L.T("候補の人事情報を見比べる ›"), () => PersonSheet.Open(_root, keys.ToArray(), 0), "hq__scroll-line hq__candidate-compare"));
        scroll.Add(ScrollSpacer());
        // 2 行分のボタンが頁の下で切れないよう、1 行目は見出しと同じく頁の最後に置かせない
        headingRows?.Add(true);
        headingRows?.Add(false);
    }

    private static VisualElement ScrollSpacer()
    {
        var spacer = new VisualElement { pickingMode = PickingMode.Ignore };
        spacer.AddToClassList("hq__scroll-spacer");
        return spacer;
    }

    private void ChoosePromotionCandidate(int officerId)
    {
        if (_closing || SharedCommitPending || !ProposalBridge.ChoosePromotion(_selected, officerId)) return;
        // 選び直すと申請額（人件費の増分）が変わるので、組んだ判断を外して紙を組み直す
        _stagedDecision = Decision.None;
        Sfx.Play(Sfx.Cue.Paper);
        ShowDesk();
    }

    // 要点（効果・負担）を本文の頭に出す。行の数だけ headingRows に見出しでない行を足す（窓の高さの計算用・要らなければ null）
    private void AddKeyPoints(VisualElement scroll, List<bool> headingRows)
    {
        if (_selected.KeyPoints.Length == 0) return;
        var count = AddWrapped(scroll, L.T("要点（承認の有無による1年後の差）"), DeskBodyTextWidth, "hq__scroll-heading hq__serif");
        for (var i = 0; i < count; i++) headingRows?.Add(true);
        foreach (var line in _selected.KeyPoints)
        {
            var lines = AddFieldLine(scroll, line, ToneOfLine(line));
            for (var i = 0; i < lines; i++) headingRows?.Add(false);
        }
    }

    // 合議の印を要点の後に出す（S01 C05「合議印」・C06 合議者欄）。印が無い稟議は見出しも出さない
    private void AddConsultationLines(VisualElement scroll, List<bool> headingRows)
    {
        if (_selected.ConsultationLines.Length == 0) return;
        var count = AddWrapped(scroll, L.T("合議"), DeskBodyTextWidth, "hq__scroll-heading hq__serif");
        for (var i = 0; i < count; i++) headingRows?.Add(true);
        // 「部署 名前 役：賛否」を人・「：」・賛否の札に分け、人の長さが違っても「：」と賛否を縦に揃える（見込みの行と同じ作り・タスク 20261118-73e1fe2c）
        foreach (var line in _selected.ConsultationLines)
        {
            var colon = line.IndexOf('：');
            if (colon < 0)
            {
                var lines = AddWrapped(scroll, line, DeskBodyTextWidth, "hq__scroll-line" + ToneOfLine(line));
                for (var i = 0; i < lines; i++) headingRows?.Add(false);
                continue;
            }
            var row = Box("hq__forecast-row");
            row.Add(ForecastCell(line.Substring(0, colon), "hq__consult-who"));
            row.Add(ForecastCell(L.T("："), "hq__forecast-colon"));
            row.Add(ForecastCell(line.Substring(colon + 1), "hq__consult-verdict" + ToneOfLine(line)));
            scroll.Add(row);
            headingRows?.Add(false);
        }
    }

    // 見込みの行を 4 列に分ける（窓の左から 名前 0〜126・「：」126〜144・評価 144〜198・値 198〜420。列の幅は USS の .hq__forecast-*）。1 行 = 窓の 1 行（17px）
    // 段（得る物・払う物・危うさ・内訳）が替わる所に段の見出しの行を置く（S01・ringi-spec §2.4 の末尾）。headingRows には行ごとに「塊の途中か」を足す:
    // 得る物〜危うさを 1 つの塊、内訳を 1 つの塊にして、頁の境目で割らない（得る物と払う物が別の頁に割れて見比べられず、内訳の 1 行が次の頁に取り残された）
    private static void AddForecastRows(VisualElement scroll, ProposalBridge.ForecastRow[] rows, List<bool> headingRows)
    {
        var section = (Carrier.Core.Governance.ForecastSection)(-1);
        // 中立の行があれば、得る物〜危うさの塊の終わりに「中立」の意味を 1 行で添える（幅の値を行にすると単位が欄ごとに違い読めなかった）
        var hasNeutral = Array.Exists(rows, r => r.Grade == Carrier.Core.Governance.ForecastRating.Neutral && r.Kind != Carrier.Core.Governance.ForecastRowKind.CashSafety);
        for (var i = 0; i < rows.Length; i++)
        {
            var row = rows[i];
            if (row.Section != section)
            {
                section = row.Section;
                // 内訳は頁の頭に来る独立の節なので、ほかの頁の頭と同じ大見出し（得る物・払う物・危うさは段の小見出し）
                var heading = Text(ProposalBridge.SectionTitle(section), section == Carrier.Core.Governance.ForecastSection.Detail ? "hq__scroll-heading hq__serif" : "hq__scroll-line hq__forecast-section");
                scroll.Add(heading);
                headingRows.Add(true);
            }
            var detail = row.Section == Carrier.Core.Governance.ForecastSection.Detail;
            var blockEnds = i + 1 == rows.Length || (rows[i + 1].Section == Carrier.Core.Governance.ForecastSection.Detail) != detail;
            var note = blockEnds && !detail && hasNeutral;
            headingRows.Add(!blockEnds || note);
            var line = Box("hq__forecast-row");
            line.Add(ForecastCell(row.Name + row.Note, "hq__forecast-name"));
            line.Add(ForecastCell(L.T("："), "hq__forecast-colon"));
            // 評価と値に肯定・否定の色を付ける（名前と「：」は中立）
            var tone = ToneOfRating(row.Rating);
            line.Add(ForecastCell(row.Rating, "hq__forecast-rating" + tone));
            line.Add(ForecastCell(row.Value, "hq__forecast-value" + tone));
            scroll.Add(line);
            if (!note) continue;
            scroll.Add(Text(L.T("（中立：起案者の読みの幅の内の差）"), "hq__scroll-line"));
            headingRows.Add(false);
        }
    }

    // 項目名と中身を 2 列に並べた行（「起案 …」「効果：…」）。中身が折り返したら 2 行目からは中身の列にそろえる。項目名の無い行はふつうの行。作った行の数を返す
    private const float FieldLabelWidth = 60f;
    private const float ProposerFaceSize = 52f;

    // reserve は右に空ける幅（書類の状態の起案者の顔）
    private static int AddFieldLine(VisualElement scroll, string line, string tone, float reserve = 0f)
    {
        if (!SplitField(line, out var label, out var value)) return AddWrapped(scroll, line, DeskBodyTextWidth - reserve, "hq__scroll-line" + tone);
        var rows = WrapLines(Terms.Convert(value), DeskBodyTextWidth - FieldLabelWidth - reserve, breakAtDot: true);
        for (var i = 0; i < rows.Count; i++)
        {
            var row = Box("hq__field-row");
            var name = Text(i == 0 ? Terms.Convert(label) : string.Empty, "hq__scroll-line hq__field-label");
            var body = Text(rows[i], "hq__scroll-line hq__field-value" + tone);
            name.AddToClassList(Terms.NoConvertClass);
            body.AddToClassList(Terms.NoConvertClass);
            row.Add(name);
            row.Add(body);
            scroll.Add(row);
        }
        return rows.Count;
    }

    // 「第1版・当期の差し戻し…」は項目名「書類」、ほかは頭の 4 字以内の語と区切り（全角・半角の空白か「：」）で分ける
    private static bool SplitField(string line, out string label, out string value)
    {
        label = value = null;
        if (line.StartsWith("第", StringComparison.Ordinal) && line.Contains("版・"))
        {
            label = L.T("書類");
            value = line;
            return true;
        }
        for (var i = 1; i <= Math.Min(4, line.Length - 2); i++)
        {
            var c = line[i];
            if (c != '：' && c != '　' && c != ' ') continue;
            // 訳の「Sent back: …」「Đã trả lại: …」は項目名が語の間に空白を持つ。後ろに「:」がある半角の空白では割らず 1 行で出す（20261208-a2443c5c k9）
            if (c == ' ' && line.IndexOf(':', i, Math.Min(24, line.Length) - i) > i) return false;
            label = line.Substring(0, i);
            value = line.Substring(i + 1).TrimStart(' ', '　');
            return value.Length > 0;
        }
        return false;
    }

    // 「有利」は肯定・「不利」は否定・ほかは中立（空）。クラス名の前に空白を付けて返す
    private static string ToneOfRating(string rating) => rating == "有利" ? " tone--positive" : rating == "不利" || rating == ProposalBridge.ShortWord ? " tone--negative" : string.Empty;

    // 紙の行の肯定・否定の色。合議の印（「部署 人：賛成」）は賛成が肯定・懸念が否定・留保は中立。要点は「効果」が肯定・「負担」が否定
    private static string ToneOfLine(string line) =>
        line.Contains(L.IsJapanese ? "：賛成" : L.T("賛成")) || line.StartsWith(L.F("効果：{0}", ""), StringComparison.Ordinal) ? " tone--positive"
        : line.Contains(L.IsJapanese ? "：懸念" : L.T("懸念")) || line.StartsWith(L.F("負担：{0}", ""), StringComparison.Ordinal) ? " tone--negative"
        : string.Empty;

    private static Label ForecastCell(string text, string classNames)
    {
        var label = Text(Terms.Convert(text), "hq__forecast-cell " + classNames);
        label.AddToClassList(Terms.NoConvertClass);
        return label;
    }

    // 行の高さは USS で効かないので 1 行ずつ別の札にする。表示の直前の言葉（Terms）に置き換えてから幅を測る。作った行の数を返す
    // 台詞は文（。）ごとに改行してから折り返す（。」の内側では切らない・タスク 20261119-eaed34cb のユーザーの指摘）
    internal static IEnumerable<string> Sentences(string text)
    {
        var start = 0;
        for (var i = 0; i < text.Length - 1; i++)
        {
            if (text[i] != '。' || text[i + 1] == '」') continue;
            yield return text.Substring(start, i + 1 - start);
            start = i + 1;
            // 「。\n」の改行は文の区切りで済んでいる。残すと次の文の頭が空の行になる（序章の議長の 1 本目で 1 行空いた）
            if (text[start] == '\n') { start++; i++; }
        }
        if (start < text.Length) yield return text.Substring(start);
    }

    private static int AddWrapped(VisualElement host, string text, float width, string classNames)
    {
        var count = 0;
        foreach (var line in WrapLines(Terms.Convert(text), width, breakAtDot: true))
        {
            var label = Text(line, classNames);
            label.AddToClassList(Terms.NoConvertClass);
            host.Add(label);
            count++;
        }
        return count;
    }

    private static ScrollView NewLineScroll(string className)
    {
        var scroll = new ScrollView(ScrollViewMode.Vertical) { mouseWheelScrollSize = LineHeight };
        scroll.AddToClassList(className);
        // 紙の本文の肯定・否定の色と項目名の色（var(--color-*)）を届ける
        Parts.AttachTokens(scroll);
        var last = 0f;
        scroll.verticalScroller.valueChanged += value =>
        {
            var high = scroll.verticalScroller.highValue;
            var down = value >= last;
            last = value;
            if (high <= 0f) return;
            // 行の頭へ送る。四捨五入だと半行に満たない送り（ホイールの小さい刻み）が元の行に戻り、動かなくなる（F13）。下へは次の行の頭、上へは前の行の頭
            var lines = value / LineHeight;
            var snapped = Mathf.Min((down ? Mathf.Ceil(lines - 0.001f) : Mathf.Floor(lines + 0.001f)) * LineHeight, high);
            if (Mathf.Approximately(snapped, value)) return;
            last = snapped;
            scroll.verticalScroller.value = snapped;
        };
        return scroll;
    }

    // 紙の中の窓の高さ（稟議の紙と財務の明細で同じ式）。窓は行の整数倍にそろえ、窓の最下段が見出しだけになるなら見出しごと下へ送る（1 行減らす）
    public static float PaperWindowHeight(float regionHeight, float rowHeight, IReadOnlyList<bool> headingRows)
    {
        var rows = Mathf.FloorToInt(regionHeight / rowHeight);
        while (rows > 0 && rows < headingRows.Count && headingRows[rows - 1]) rows--;
        return Mathf.Max(0, rows) * rowHeight;
    }

    private static float GlyphWidth(char c)
    {
        if (c == ' ') return 4f;
        if (c >= '0' && c <= '9') return 7f;
        if (c < 0x80) return ".,:;'!|".IndexOf(c) >= 0 ? 4f : 7.5f;
        if (c >= 0xFF61 && c <= 0xFF9F) return 6f;
        return 12f;
    }

    private static bool InRun(char c)
    {
        return (c < 0x80 && c != ' ') || (c >= '\u30A1' && c <= '\u30FA') || c == '\u30FC';
    }

    // 12px の字を width の 1/1.15 に収める。カタカナ・英数字の続きの途中と、行頭の「、。」・行末の「（」では折らない
    internal static List<string> WrapLines(string text, float width, bool breakAtDot = false)
    {
        var limit = width / TextMargin;
        var result = new List<string>();
        foreach (var paragraph in text.Split('\n'))
        {
            if (paragraph.Length == 0)
            {
                result.Add(string.Empty);
                continue;
            }
            var start = 0;
            while (start < paragraph.Length)
            {
                var end = start;
                var used = 0f;
                while (end < paragraph.Length && (end == start || used + GlyphWidth(paragraph[end]) <= limit))
                {
                    used += GlyphWidth(paragraph[end]);
                    end++;
                }
                if (end < paragraph.Length)
                {
                    var cut = end;
                    // 紙の本文は、区切りの「・」の後ろで折れて続きが 1 行に入るなら語の途中で割らない（「誤りをす／ぐ申し出る」「営業利／益率」・掃き出し A11・A19）
                    var dot = breakAtDot ? DotBreak(paragraph, start, end, limit) : -1;
                    if (dot > 0)
                    {
                        result.Add(paragraph.Substring(start, dot - start).TrimEnd('・', ' '));
                        start = dot;
                        continue;
                    }
                    // 片仮名・英数の続きは割らない。行頭の禁則で戻した後に続きが割れていれば、もう一度戻す（「ド|ル」を防ぐ）。変わらなくなるまで、上限つきで繰り返す
                    for (var pass = 0; pass < 4; pass++)
                    {
                        var previous = cut;
                        if (InRun(paragraph[cut - 1]) && InRun(paragraph[cut]))
                        {
                            var back = cut;
                            while (back > start && InRun(paragraph[back - 1])) back--;
                            if (back > start) cut = back;
                        }
                        while (cut > start + 1 && (NoLineStart.IndexOf(paragraph[cut]) >= 0 || NoLineEnd.IndexOf(paragraph[cut - 1]) >= 0)) cut--;
                        if (cut == previous) break;
                    }
                    end = cut;
                }
                result.Add(paragraph.Substring(start, end - start).TrimEnd());
                start = end;
                while (start < paragraph.Length && paragraph[start] == ' ') start++;
            }
        }
        return result;
    }

    // start..end（end は入らない最初の字）の中で、最後の「・」の後ろの位置。前の行が半分以上埋まり、続き（残り全部）が 1 行に入るときだけ返す。なければ -1
    private static int DotBreak(string paragraph, int start, int end, float limit)
    {
        for (var i = end; i > start; i--)
        {
            if (paragraph[i - 1] != '・') continue;
            var head = 0f;
            for (var k = start; k < i; k++) head += GlyphWidth(paragraph[k]);
            if (head < limit / 2f) return -1;
            var rest = 0f;
            for (var k = i; k < paragraph.Length; k++) rest += GlyphWidth(paragraph[k]);
            return rest <= limit ? i : -1;
        }
        return -1;
    }

    // 字の大きさ fontPx の字を、幅 boxWidth（px）に収めて行に分ける。WrapLines は 12px の字で測るので、幅を 12px の字の幅に直して渡す（余白は WrapLines の TextMargin）。表示の直前の言葉（Terms）に置き換えてから測る（AddWrapped と同じ）
    internal static List<string> WrapLinesFor(string text, float boxWidth, float fontPx) => WrapLines(Terms.Convert(text), boxWidth * 12f / fontPx);

    private void RestoreScroll(ScrollView scroll, float offset, Action<float> save)
    {
        var restorePending = true;
        scroll.verticalScroller.valueChanged += _ => save(scroll.verticalScroller.value);
        scroll.RegisterCallback<GeometryChangedEvent>(_ =>
        {
            if (!restorePending) return;
            scroll.scrollOffset = new Vector2(0f, offset);
            restorePending = false;
        });
    }

    private float ProposalScrollOffset()
    {
        if (_selected == null) return 0f;
        return _proposalScrollOffsets.TryGetValue(ProposalScrollKey(), out var offset) ? offset : 0f;
    }

    private void SetProposalScrollOffset(float offset)
    {
        if (_selected == null) return;
        _proposalScrollOffsets[ProposalScrollKey()] = offset;
    }

    private void CloseReadingPaper()
    {
        ShowInbox(_selected != null && PendingProposals().Contains(_selected) ? _selected : null);
    }

    private string ProposalScrollKey() => _selected.DocumentNumber + "|" + _selected.Version;

    // 押印の後の 2 行目。結果は期末の新聞の「承認の効果」の行に載る（NewspaperView の承認の効果・期末の計算）
    // 幅 212 で自動に折ると「期｜末」で切れた（505c1870）。文の切れ目で改行する（2 行目 204px・text_width.py）
    private const string RejectSuppressionLine = "同じ案は、事情が変わらない限り4四半期は上がってきません。";
    private const string ApprovedRecordedLine = "承認を記録しました。\n実施の結果は四半期末の新聞に載ります。";

    // 資金繰りの防衛の借入・国債は、社長の承認の後に取締役会が決める（Core の WaitingBoard）。確保も実施もまだ（fix2-desk #5・core の ProposalPresidentDecision.Approve）
    private const string BoardWaitingLine = "取締役会で可決されると実施します。";

    private static string[] ResultLines(Decision decision)
    {
        return decision switch
        {
            Decision.Approve => new[] { L.T("実施を指示済み"), ApprovedRecordedLine },
            Decision.Conditional => new[] { L.T("条件を付けて実施を指示済み"), ApprovedRecordedLine },
            Decision.Return => new[] { L.T("起案者に差し戻しました。"), L.T("この案は未決箱に残ります。") },
            Decision.Reject => new[] { L.T("この案は実施されません。") },
            Decision.Hold => new[] { L.T("判断を保留として記録しました。") },
            _ => Array.Empty<string>()
        };
    }


    // 申請内容（束の命令）と見込み（有利・不利）は稟議のデータから作る。番号に結んだ文は持たない
    private (string heading, string[] lines) DeskPageLines(int pageIndex)
    {
        if (pageIndex == 0) return (L.T("申請内容"), _selected.ContentLines);
        // 見込みは起案者の試算（S01 C04「起案者の見込み」）
        return (L.T("見込み（起案者の試算）"), _selected.ForecastLines);
    }

    // 判断控え（画面 (242,276,228,192)）。前後の値は確定の直前・直後に持った値で、ここでは計算しない。変わらない値は出さない
    private VisualElement BuildDecisionReceiptPaper()
    {
        var paper = Box("hq__decision-receipt");
        // 差し戻しは判を押さずに返す（押印は承認・却下の決裁の印・ur87 の最終確認）。判子が無いので押印後の待ちも無く、起案者の場面がすぐ始まる
        var stamped = _resultDecision != Decision.Return && _resultDecision != Decision.Hold;
        // 判子の無い控えは見出しを行の幅いっぱいに使う（判の手前で切ると「差し…」になり判断の語が読めなかった・20261208-bdcc8a6a の撮影）
        paper.Add(Text(_selected.Shown + " " + DecisionLabel(_resultDecision), "hq__receipt-row hq__receipt-row--0 hq__receipt-heading hq__serif" + (stamped ? string.Empty : " hq__receipt-heading--wide")));
        if (stamped) paper.Add(BuildReceiptStamp());
        if (_script != null) return paper;
        var usableBefore = Money.ShownUsable(_resultCapacityBefore, BeginningCash, _resultReservedBefore);
        var usableAfter = Money.ShownUsable(_resultCapacityAfter, BeginningCash, _resultReservedAfter);
        // 見せる値で比べる（生値が違っても見せる値が同じなら「47.6 → 47.6」になる）
        if (Money.ShowOkuFine(usableBefore) != Money.ShowOkuFine(usableAfter))
        {
            paper.Add(Text(L.T("使える額（億ドル）"), "hq__receipt-row hq__receipt-row--1"));
            paper.Add(Text(ChangeText(usableBefore, usableAfter), "hq__receipt-row hq__receipt-row--2"));
        }
        if (Money.ShowOkuFine(_resultReservedBefore) != Money.ShowOkuFine(_resultReservedAfter))
        {
            paper.Add(Text(L.T("確保済み（億ドル）"), "hq__receipt-row hq__receipt-row--3"));
            paper.Add(Text(ChangeText(_resultReservedBefore, _resultReservedAfter), "hq__receipt-row hq__receipt-row--4"));
        }
        if (IsExecuted(_resultDecision) && _resultWaitsBoard && !_selected.ReservesOnApproval)
        {
            // 「取締役会待ち」は実施状況の紙が言う（同じ画面に 2 回出さない・Fable fix4-ui #6）
            paper.Add(Text(L.T("確保はまだです"), "hq__receipt-row hq__receipt-row--5"));
        }
        else if (IsExecuted(_resultDecision))
        {
            paper.Add(Text(L.T("確保済み"), "hq__receipt-row hq__receipt-row--5"));
            paper.Add(Text(ReservedText(_selected, _resultDecision),"hq__receipt-row hq__receipt-row--6"));
            AddPaymentRows(paper);
        }
        StackReceiptRows(paper);
        return paper;
    }

    // 変わらない値の行を出さないと、決まった段（hq__receipt-row--N）の間に空きが残った（ur73）。出した行だけを上から詰めて段を振り直す
    private static void StackReceiptRows(VisualElement paper)
    {
        var row = 0;
        foreach (var child in paper.Children())
        {
            if (!child.ClassListContains("hq__receipt-row")) continue;
            for (var index = 0; index <= 10; index++) child.RemoveFromClassList("hq__receipt-row--" + index);
            child.AddToClassList("hq__receipt-row--" + row++);
        }
    }

    // 払いの予定（判断控え）。新聞の承認の記事の表（NewspaperView.PaymentRowsOf）と同じ式で、同じ値を出す
    private void AddPaymentRows(VisualElement paper)
    {
        var state = GameRun.World?.Governance.Proposals.Find(x => x.Id == _selected.CoreId && x.Version == _selected.CoreVersion);
        if (state == null) return;
        // 入金（資金繰りの防衛・増資＝上場）と額が 0 の稟議には払いが無い。新聞の PaymentRowsOf が表を作らない条件（IsInflow・IsIpoRow・ExecutedAmount）と同じ
        var executedOku = ReservedAmount(_selected, Decision.Approve);
        if (!(executedOku > 0f) || state.Kind == Carrier.Core.Model.ProposalKind.LiquidityDefense || state.Kind == Carrier.Core.Model.ProposalKind.CapitalRaise) return;
        long capexRaw = 0;
        foreach (var action in state.Actions)
            if (action.CommandId == Carrier.Core.Governance.GovernanceConstants.CommandIdPlaceCapex) capexRaw += action.Amount.Raw;
        var (thisOku, nextOku, laterOku) = PaymentOkuOf(capexRaw, state.Forecast.CurrentQuarterSpend.Raw, executedOku);
        if (capexRaw > 0 && !IsTermEnd)
        {
            // 億と万の併記の字は 1 行（幅 204px）に 3 期分が入らない（「翌Q 7,516万ドル／翌々Q 5,010万ドル」は 206px）ので、1 期 1 行にして単位を全部に付ける。「Q」は伝わらないので四半期と書く（20261202-5c23c528 の B5）（tools/text_width.py で測った）
            paper.Add(Text(L.F("払い予定 今四半期 {0}", Money.Dollars(thisOku)), "hq__receipt-row hq__receipt-row--7"));
            paper.Add(Text(L.F("翌四半期 {0}ドル", Money.Show(nextOku)), "hq__receipt-row hq__receipt-row--8"));
            paper.Add(Text(L.F("翌々四半期 {0}ドル", Money.Show(laterOku)), "hq__receipt-row hq__receipt-row--9"));
            paper.Add(Text(ReleaseLine, "hq__receipt-row hq__receipt-row--10"));
            return;
        }
        paper.Add(Text(capexRaw == 0 && !IsTermEnd ? L.T("払い：今Qに全部") : L.F("払い：今Q {0}ドル", Money.Show(thisOku)), "hq__receipt-row hq__receipt-row--7"));
        paper.Add(Text(ReleaseLine, "hq__receipt-row hq__receipt-row--8"));
    }

    private const string ReleaseLine = "今四半期末に確保を解除";

    // 払いの額（億・旧い単位）。設備の額は DeploymentHalt.InstallmentRaw の 50/30/20 で今期・次期・次々期に分け、ほか（広告など）は今期に全部払う。
    // 次々期は表示の足し算を閉じる値（丸めた確保額 − 丸めた今期 − 丸めた次期）。式を変えるときは NewspaperView.PaymentRowsOf と一緒に直す
    internal static (float thisOku, float nextOku, float laterOku) PaymentOkuOf(long capexRaw, long totalRaw, float executedOku)
    {
        var thisRaw = Math.Max(0L, totalRaw - capexRaw) + Carrier.Core.Law.DeploymentHalt.InstallmentRaw(new Carrier.Core.Model.Money(capexRaw), 0);
        var nextRaw = Carrier.Core.Law.DeploymentHalt.InstallmentRaw(new Carrier.Core.Model.Money(capexRaw), 1);
        var thisOku = Money.OkuLegacy(thisRaw);
        var nextOku = Money.OkuLegacy(nextRaw);
        var laterOku = Money.RoundShown(executedOku) - Money.RoundShown(thisOku) - Money.RoundShown(nextOku);
        return (thisOku, nextOku, laterOku);
    }

    private VisualElement BuildReceiptStamp() => BuildReceiptStamp(DecisionLabel(_resultDecision));

    // 判の輪の内側の幅（箱は 72px・輪の絵の余白を除く）と、訳の字の大きさの上下（hq__receipt-stamp-text の 20px・--long の 13px と同じ）
    private const float StampInnerWidth = 48f;
    private const float StampLatinEm = 0.62f;
    private const float StampMinFont = 8f;
    private const float StampFont = 20f;
    private const float StampLongFont = 13f;

    private VisualElement BuildReceiptStamp(string label)
    {
        var stamp = Ignored(Box("hq__receipt-stamp"));
        stamp.name = "hqReceiptStamp";
        stamp.Add(Ignored(Box("hq__receipt-stamp-frame")));
        var text = Ignored(Text(label, "hq__receipt-stamp-text"));
        // 2 行に割るのは日本語の 6 字以上（条件付き承認・翌四半期まで保留）と、訳の 2 語以上だけ。訳の 1 語（Approve は 7 字）を字数で割ると語の途中で折れた（20261208-8c110ff4）
        var wrap = L.IsJapanese ? label.Length >= 6 : label.Contains(" ");
        text.EnableInClassList("hq__receipt-stamp-text--long", wrap);
        // 訳の字は判の輪の内側の幅に入る大きさにする（箱の 72px に合わせると Approve が輪の外へ出た）。いちばん長い語の字数から見積もる（太字の欧文 1 字は約 0.6 字の幅）
        if (!L.IsJapanese)
        {
            var longest = 1;
            foreach (var word in label.Split(' ')) longest = Math.Max(longest, word.Length);
            text.style.fontSize = Mathf.Clamp(StampInnerWidth / (StampLatinEm * longest), StampMinFont, wrap ? StampLongFont : StampFont);
        }
        stamp.Add(text);
        return stamp;
    }

    private static string ChangeText(float before, float after)
    {
        // 使える額と確保済みは億ドルのまま（ユーザーの答え 58597ec2）
        return Money.ShowOkuFine(before) + " → " + Money.ShowOkuFine(after);
    }

    private static bool IsExecuted(Decision decision) => IsApproval(decision);
    // 承認と条件付き承認（どちらも確定すると承認済みの版が残り、予約と実行が同じ）
    private static bool IsApproval(Decision decision) => decision == Decision.Approve || decision == Decision.Conditional;

    // 実施状況（画面 (480,276,228,192)）。見込みは提案者の試算がある案件の承認だけ
    private VisualElement BuildDecisionReportPaper()
    {
        var paper = Box("hq__decision-report");
        paper.Add(Text(L.T("実施状況"), "hq__report-row hq__report-row--0 hq__serif"));
        paper.Add(Text(_selected.Shown + " " + TrayShortTitle(_selected), "hq__report-row hq__report-row--1"));
        paper.Add(Text(L.T("今回決まったこと"), "hq__report-row hq__report-row--state"));
        var lines = IsExecuted(_resultDecision)
            ? (_script != null ? new[] { L.T("実施を指示済み"), L.T("承認を記録しました。") } : _resultWaitsBoard ? new[] { L.T("取締役会待ち"), BoardWaitingLine } : new[] { L.T("実施を指示済み"), ApprovedRecordedLine })
            : ResultLines(_resultDecision);
        // 承認の一文は紙の幅（212px）の中で 2 行に折り返す。その下の見込みの行は折り返しの分だけ下げる（紙の下端に入る範囲）
        for (var index = 0; index < lines.Length && index < 2; index++)
        {
            var wrap = lines[index] == ApprovedRecordedLine || lines[index] == BoardWaitingLine;
            paper.Add(Text(lines[index], "hq__report-row hq__report-row--" + (index + 2) + (wrap ? " hq__report-row--wrap" : "")));
        }
        if (IsExecuted(_resultDecision) && !string.IsNullOrEmpty(_selected.Forecast))
        {
            paper.Add(Text(L.T("見込み（起案者の試算）"), "hq__report-row hq__report-row--4 hq__report-row--shift"));
            paper.Add(Text(ReportForecastText(_selected.Forecast), "hq__report-row hq__report-row--5 hq__report-row--shift"));
        }
        return paper;
    }

    // 実施状況の紙は幅 206 で、表紙の 1 行（有利な見込み：…／不利：…）が入らない。見出し「見込み（起案者の試算）」の下なので、有利と不利を 1 行ずつに分ける（最長 196px・text_width.py）
    private static string ReportForecastText(string forecast)
    {
        return forecast.Replace(" ＋", "＋").Replace("有利な見込み：", "有利：").Replace("／不利：", "\n不利：");
    }

    private void BuildDecisionTrial(VisualElement body)
    {
        var scroll = NewLineScroll("hq__table-scroll");
        if (_stagedDecision == Decision.Conditional)
        {
            BuildConditionOptions(body, scroll);
            return;
        }
        if (_stagedDecision != Decision.Return)
        {
            // 稟議書の本文には操作の説明（「この稟議を通します。印が押され…」）を書かず、お金の増減の行だけを残す
            foreach (var line in DecisionOutcomeLines(_stagedDecision))
                if (line.StartsWith(L.T("使える額"), StringComparison.Ordinal) || line.StartsWith(L.T("確保済み"), StringComparison.Ordinal)) AddWrapped(scroll, line, DeskBodyTextWidth, "hq__scroll-line");
            // 却下は同じ起因の案を 4 四半期止める（ringi-spec §4.1 の却下の行・Core は ProposalGenerator.DropSuppressed）。押す前に知らせる（20261114-e6c35f3a k1）
            if (_stagedDecision == Decision.Reject && _script == null) AddWrapped(scroll, RejectSuppressionLine, DeskBodyTextWidth, "hq__scroll-line");
            // 押印の直前まで判断材料を残す（決定を選ぶと見込みが消え、比べる物が無くなっていた・20261113-c185c4dd）。表の全行は決定を外した頁にある
            AddKeyPoints(scroll, null);
            AddConsultationLines(scroll, null);
            // 序章の紙は要点・合議・お金の行を持たないので、決定を選ぶと紙が空になり申請内容が消えて見えた（版 20 の通しプレイ A・B）。序章は申請内容を残す
            if (_script != null) AddContentLines(scroll);
            body.Add(scroll);
            return;
        }
        BuildReturnCards(body, scroll);
    }

    private void AddContentLines(VisualElement scroll)
    {
        var page = DeskPageLines(0);
        if (page.lines.Length == 0) return;
        AddWrapped(scroll, page.heading, DeskBodyTextWidth, "hq__scroll-heading hq__serif");
        foreach (var line in page.lines) AddWrapped(scroll, line, DeskBodyTextWidth, "hq__scroll-line");
    }

    // 序章も本編と同じ札の形で差し戻す（序章は本編の手ほどき・タスク 20261118-2484f529 の B）。札は台本が渡す
    private List<ProposalBridge.ReturnCardChoice> CurrentReturnCards() =>
        _script?.ReturnCards?.Invoke(_selected) ?? ProposalBridge.ReturnCards(_selected);

    // 差し戻しの理由の札を 1 枚選ぶ（ringi-spec §4.1）。押せない札は理由を添えて押せない見た目にする（ui-policy 原則 1）。選んだ札の名は _decisionNote に 1 つだけ入る
    private void BuildReturnCards(VisualElement body, ScrollView scroll)
    {
        body.Add(Text(L.T("差し戻す理由（1つ）"), "hq__note-label"));
        RestoreScroll(scroll, _noteScrollY, value => _noteScrollY = value);
        foreach (var card in CurrentReturnCards())
        {
            var selected = _decisionNote == card.Label;
            var line = L.F("{0}：{1}", (selected ? "● " : "○ ") + card.Label, (card.Available ? card.Effect : card.Why));
            var label = card.Label;
            var button = Button(line, () => ChooseReturnCard(label), "hq__note-option hq__table-note-option");
            button.EnableInClassList("is-selected", selected);
            button.SetEnabled(card.Available);
            scroll.Add(button);
        }
        body.Add(scroll);
    }

    private void ChooseReturnCard(string label)
    {
        _commitNeedsChoice = false;
        _decisionNote = _decisionNote == label ? string.Empty : label;
        SaveDecisionDraft();
        ShowDesk();
    }

    // 条件の候補（Core の ProposalRewrite.ListConditions）。1 つだけ選ぶ。行は「何をどうするか」と、付けた後の今期の申請額
    private void BuildConditionOptions(VisualElement body, ScrollView scroll)
    {
        var options = ProposalBridge.ConditionOptions(_selected);
        body.Add(Text(options.Count > 0 ? L.T("付ける条件（1つ）") : L.T("この案に付けられる条件はありません"), "hq__note-label"));
        RestoreScroll(scroll, _noteScrollY, value => _noteScrollY = value);
        for (var index = 0; index < options.Count; index++)
        {
            var chosen = index == _conditionIndex;
            var option = options[index];
            var at = index;
            // 選べない段（規模を上げる札）は差し戻しの札と同じく、押せない見た目で理由を添える（ui-policy 原則 7）
            var button = option.Available
                ? Button(L.F("{0}（{1}）", (chosen ? "✓ " : "□ ") + option.Label, option.Effect), () => ChooseCondition(at), "hq__note-option hq__table-note-option")
                : Button(L.F("{0}：{1}", "□ " + option.Label, option.Why), null, "hq__note-option hq__table-note-option");
            button.EnableInClassList("is-selected", chosen);
            button.SetEnabled(option.Available);
            scroll.Add(button);
            // 選んだ札だけ割合を 1 割ずつ変える（ringi-spec §4.3「［対象］を［1～9割］［動詞］」・design-gap P2-1）。変えるたびに Core がその 1 組の見込みを作り直す。
            // 規模を上げる札は 2 段を別の札で並べるので、割合の釦を出さない（同じ所へ行く入口を 2 つ置かない・ui-policy 原則 4）
            if (chosen && option.Selection.Verb != (int)Carrier.Core.Governance.ConditionVerb.Raise)
            {
                var step = Box("hq__condition-step");
                // 余白の変数（--space-*）は Parts.uss の :root にしか無いので、使う要素に付ける
                Parts.AttachTokens(step);
                step.Add(Button(L.F("{0}1割", Delta.Minus), () => StepCondition(at, -1), "hq__note-option hq__condition-step-button"));
                step.Add(Button(L.F("{0}1割", Delta.Plus), () => StepCondition(at, 1), "hq__note-option hq__condition-step-button"));
                scroll.Add(step);
            }
        }
        if (_conditionIndex >= 0 && _conditionIndex < options.Count)
            foreach (var line in options[_conditionIndex].KeyPoints) AddWrapped(scroll, line, DeskBodyTextWidth, "hq__scroll-line");
        body.Add(scroll);
    }

    private void StepCondition(int index, int delta)
    {
        var refusal = ProposalBridge.StepCondition(_selected, index, delta);
        if (refusal != null) Toast.Show(_root, refusal);
        ShowDesk();
    }

    private void ChooseCondition(int index)
    {
        _commitNeedsChoice = false;
        _refusalNotice = string.Empty;
        _conditionIndex = _conditionIndex == index ? -1 : index;
        ShowDesk();
    }

    // 序章の差し戻しの札の名と、RingiSpeech が短い名を引く字（番号によらない共通の 3 つ）。札の可否と効き目は PrologueScript が決める
    internal static (string label, string text)[] DecisionOptions()
    {
        return new[]
        {
            (L.T("費用内訳を足す"), L.T("費用の内訳を示してください。")),
            (L.T("実施内容を示す"), L.T("実施内容を示してください。")),
            (L.T("検証方法を示す"), L.T("効果の確かめ方を示してください。"))
        };
    }

    private string DraftKey(Decision decision)
    {
        // 序章の稟議は番号が場面ごとに 001 から始まるので、場面を含む文書番号で分ける
        return (_script != null ? ScriptDraftPrefix + _selected.DocumentNumber : GameRun.PeriodKey + "|" + _selected.Number) + "|" + _selected.Version + "|" + decision;
    }

    private void LoadDecisionDraft(Decision decision)
    {
        SharedDecisionDrafts.TryGetValue(DraftKey(decision), out _decisionNote);
        _decisionNote ??= string.Empty;
    }

    private void SaveDecisionDraft()
    {
        var key = DraftKey(_stagedDecision);
        if (_decisionNote.Length == 0) SharedDecisionDrafts.Remove(key);
        else SharedDecisionDrafts[key] = _decisionNote;
    }

    private void AddDesk()
    {
        var desk = Button(string.Empty, DismissDeskPaper, "hq__desk");
        _view.Add(desk);
    }

    // 開く動きの間は閉じない。開く押しの直後の 2 度目の押しが幕に落ちて、開いた紙をすぐ閉じていた（k46・scratch/dec097/k46/fable/report.md 2-1）
    private void DismissDeskPaper()
    {
        if (SharedCommitPending || _animating) return;
        if (_selected != null)
        {
            _showingResult = false;
            ShowInbox();
        }
    }

    // 帯の説明の窓（年度計画・財務）は机の状態（_referenceKind・ShowDesk）から切り離し、_root の一番上の層で出し入れする。
    // 机の組み直しで出直す・回覧や人事情報の紙の裏で開く・警告や起案者の場面に割り込むを形として無くす（タスク 20261118-842bdbc2 k46・scratch/dec097/k46/fable/report.md 1-5）
    private void OpenHeaderReference(string kind)
    {
        if (SharedCommitPending) return;
        var reopen = _headerHelpLayer == null || _headerHelpKind != kind;
        CloseHeaderHelp();
        if (!reopen) return;
        _headerHelpKind = kind;
        _headerHelpLayer = BuildHeaderHelpLayer(kind, CloseHeaderHelp, OpenFinancialStatements);
        _root.Add(_headerHelpLayer);
    }

    // 帯の説明の窓の層（幕＋窓・.hq__view と同じ位置）。本社の外の画面では MeetingController が同じ層を出す（ロードマップ 20261116-c8e56420 の k30）
    internal static VisualElement BuildHeaderHelpLayer(string kind, Action close, Action openStatements)
    {
        var layer = Box("hq__header-help-layer");
        layer.name = "hqHeaderHelp";
        layer.pickingMode = PickingMode.Ignore;
        var scrim = Box("hq__right-scrim");
        layer.Add(scrim);
        Scrim.Apply(scrim, close);
        layer.Add(kind == "plan" ? BuildPlanHelp(close) : BuildFinanceHelp(close, openStatements));
        return layer;
    }

    private void CloseHeaderHelp()
    {
        _headerHelpLayer?.RemoveFromHierarchy();
        _headerHelpLayer = null;
        _headerHelpKind = null;
    }

    // 財務諸表の入口（情報・統計の財務の節）。下の帯の行き先と同じ関門を通す（確定の途中は動かさない・行き先の記録）
    private void OpenFinancialStatements()
    {
        if (IsDecisionCommitPending) return;
        CloseHeaderHelp();
        AppHeader.NavigateToInfoSection?.Invoke(1);
    }

    // 財務の説明の窓（層 2・帯の直下の 576×376）。3 語を横に並べ、確保額と単位を下の段に同じ形（語の下に説明）で置く。送りは持たない（100% 表示の 1 枚に全文が入る。倍率の設定は画面に適用先が無いので作らない・MenuView.cs の _textScale）
    // 根拠: scratch/dec097/finance-help/design.md §1・§2（寸法と文面は実測で確かめた）
    private static VisualElement BuildFinanceHelp(Action close, Action openStatements)
    {
        var panel = Box("hq__finance-help");
        panel.name = "hqRightReference";
        Parts.AttachStyle(panel);
        panel.AddToClassList("parts-help");
        // 題字は Text を使わない（hq__label の 12px と折り返しが題字の 20px を負けさせるため）
        var title = new Label(FinanceHelpText.Title);
        title.AddToClassList("hq__finance-help-title");
        title.AddToClassList("parts-help__title");
        panel.Add(title);
        panel.Add(PaperClose.Track(c => Button(FinanceHelpText.Close, c, "hq__finance-help-close parts-help__close"), close));
        panel.Add(FinanceDefinition("hq__finance-cash", FinanceHelpText.Cash, false, FinanceHelpText.CashLines));
        panel.Add(FinanceDefinition("hq__finance-secured", FinanceHelpText.Secured, false, FinanceHelpText.SecuredLines));
        panel.Add(FinanceDefinition("hq__finance-usable", FinanceHelpText.Usable, false, FinanceHelpText.UsableLines));
        panel.Add(FinanceDefinition("hq__finance-amount", FinanceHelpText.Amount, false, FinanceHelpText.AmountLines));
        panel.Add(FinanceDefinition("hq__finance-unit", FinanceHelpText.Unit, false, FinanceHelpText.UnitLines));
        if (AppHeader.NavigateToInfoSection != null && openStatements != null)
        {
            var entry = Parts.MakeButton(FinanceHelpText.Entry, openStatements);
            entry.AddToClassList("hq__finance-entry");
            panel.Add(entry);
        }
        return panel;
    }

    private static VisualElement FinanceDefinition(string placeClass, string term, bool row, string[] lines)
    {
        var definition = Parts.MakeDefinition(term, row, lines);
        definition.AddToClassList(placeClass);
        return definition;
    }

    // 短縮版では使える額＝現金−確保済み（Core の UsableCash と同じ式・PL の決め 20261102-fa49b241）なので、C03 の「等式で言い切らない」は採らない。
    // 財務の説明の文。表示の文字はここにだけ置く（語を差し替えるときはこの 1 か所）。改行は行の区切り（画面では自動で折らない）
    private static class FinanceHelpText
    {
        public const string Title = "財務の説明";
        public const string Close = "×";
        public const string Entry = "財務諸表を見る ›";
        public const string Cash = "現金";
        public static readonly string[] CashLines = { L.T("会社が今持つお金"), L.T("確保済みも含む") };
        public const string Secured = "確保済み";
        public static readonly string[] SecuredLines = { L.T("承認して取り置いたお金") };
        public const string Usable = "使える額";
        public static readonly string[] UsableLines = { L.T("新たな承認に使える"), L.T("現金 − 確保済み") };
        public const string Amount = "確保済み";
        public static readonly string[] AmountLines = { L.T("承認すると取り置くお金") };
        public const string Unit = "単位";
        public static readonly string[] UnitLines = { L.T("本社：万ドル・億ドル"), L.T("財務諸表：百万ドル") };
    }

    private void BuildRightColumn()
    {
        // 予告の立たない期は、警告の紙の中身（解任の条件）を事実として出せないので入口を出さない（ui-policy 原則 7・予告の段は ChairWarning.NoticeStanding）
        if (!_reading && _script == null && ChairWarning.NoticeStanding(AppHeader.Plan?.Stage ?? 0))
            _view.Add(BuildChairWarningEntry());
        if (_script?.Speaker != null) _view.Add(BuildScriptSpeaker(_script.Speaker()));
        if (DecisionOutcomeBoxShown()) _view.Add(BuildDecisionOutcomeBox());
        if (_selected != null && !_showingResult && !_filingResult && HasConsultation())
        {
            var consultation = Box("hq__consultation-summary");
            if (_stagedDecision != Decision.None) BuildStagedConsultation(consultation);
            else
            {
                consultation.Add(Text(L.T("合議の要点"), "hq__consultation-heading"));
                consultation.Add(Text(Pretty(_selected.Consensus), "hq__consultation-line"));
            }
            consultation.Add(Button(_referenceKind == ReferenceKind.Consultation ? L.T("合議を閉じる") : L.T("合議を読む"), () => ToggleReference(ReferenceKind.Consultation), "hq__consultation-open"));
            _view.Add(consultation);
        }
        if (_referenceKind != ReferenceKind.None && !_referenceSwitching) AddRightReference();
    }

    private VisualElement BuildChairWarningEntry()
    {
        var entry = Button(string.Empty, OpenChairWarning, "hq__right-entry hq__right-entry--dismissal");
        entry.Add(Text(L.T("▲！"), "hq__chair-warning-mark"));
        entry.Add(Text(L.T("議長の警告"), "hq__chair-warning-name"));
        return entry;
    }

    private void OpenChairWarning()
    {
        President.ShowResult(_root, null, L.T("議長の警告"), ChairWarningLines, maxLines: 12, slipWidth: 720f);
    }

    // 判断記録の入口は右の材料置き場に 1 つだけ（箱の下端から移した）。一覧を開いている間は同じ入口が「未決箱」になって戻る
    // 判断待ち（時計）と対応済（チェック）の切り替え。箱の見出しの右に置く（右の欄の札は切り替えに見えなかった・タスク 20261118-11f110f2）。初めは判断待ち
    private VisualElement BuildTrayMode()
    {
        var segment = Box("parts-segment hq__tray-mode");
        Parts.AttachTokens(segment);
        segment.name = "hqTrayMode";
        segment.Add(TrayModeItem("pending", _trayDetail != TrayDetail.Ledger));
        segment.Add(TrayModeItem("done", _trayDetail == TrayDetail.Ledger));
        return segment;
    }

    // 名前は tooltip に置かない（docs/ui/README.md 全画面共通の要件）。いま開いている側の名前は隣の見出し（未決箱／対応済）が常設する
    private Button TrayModeItem(string kind, bool on)
    {
        var item = Button(string.Empty, () => { if (!on) ToggleLedger(); }, "parts-segment__item");
        item.name = "hqTrayMode-" + kind;
        item.EnableInClassList("parts-segment__item--on", on);
        item.Add(Ignored(Box("parts-segment__icon parts-segment__icon--" + kind)));
        return item;
    }

    // 差し替えの終わりは右の紙だけを組み直す。画面全体を組み直すと、押印や判子の途中の動きが止まる
    private void RevealRightReference()
    {
        _view.Q<VisualElement>("hqRightScrim")?.RemoveFromHierarchy();
        _view.Q<VisualElement>("hqRightReference")?.RemoveFromHierarchy();
        if (_referenceKind != ReferenceKind.None) AddRightReference();
        UpdatePose();
    }

    // 久世が警告を話している間だけ顔を上げる姿勢（P2）。紙だけを開いた後にコマが揃っても上げない（話さずに顔だけ上がる）。組み直しのたびに _referenceKind から決め、向きが変わったときだけ流す
    private void UpdatePose()
    {
        var lookingUp = (((_referenceKind == ReferenceKind.Dismissal || _chairLines != null) && _dismissalLine >= 0) || _returnScene != null) && _backdropLoaded == BackdropFrameCount;
        if (lookingUp != _lookingUp)
        {
            _lookingUp = lookingUp;
            _poseDirection = lookingUp ? 1 : -1;
            _poseAnimating = true;
            _poseClock = MotionClock.Now;
            _poseTicker.Resume();
            // 刻みが止まっても机を隠したままにしない。動きの長さ＋0.5 秒で着いたことにする（k46・scratch/dec097/k46/fable/report.md 2-4）
            // 着いたかは MotionClock で数える（撮影中は実時間の予定表が先に鳴り、動きの途中で最後のコマへ飛んだ・scratch/tooling-review/report.md 2）
            var run = ++_poseRun;
            var limit = BackdropFrameCount / BackdropFps + 0.5f;
            var due = MotionClock.Now + limit;
            IVisualElementScheduledItem guard = null;
            guard = _root.schedule.Execute(() =>
            {
                if (!_poseAnimating || run != _poseRun) { guard.Pause(); return; }
                if (MotionClock.Now < due) return;
                guard.Pause();
                _poseFrame = _poseDirection > 0 ? BackdropFrameCount - 1 : 0f;
                StepPose();
            }).StartingIn(Mathf.RoundToInt(limit * 1000f)).Every(50);
        }
        ApplyPose();
    }

    private void StepPose()
    {
        var now = MotionClock.Now;
        _poseFrame += _poseDirection * (now - _poseClock) * BackdropFps * (_poseFast ? ReturnPoseSpeed : 1f);
        _poseClock = now;
        var last = BackdropFrameCount - 1;
        var arrived = _poseDirection > 0 ? _poseFrame >= last : _poseFrame <= 0f;
        _poseFrame = Mathf.Clamp(_poseFrame, 0f, last);
        ShowBackdropFrame((int)_poseFrame);
        if (!arrived) return;
        _poseAnimating = false;
        _poseDirection = 0;
        _poseTicker.Pause();
        if (_poseFrame == 0f) _poseFast = false;
        if (_returnScene == null && _poseFrame == 0f) RestoreRoomPerson();
        ApplyPose();
    }

    private void ApplyPose()
    {
        foreach (var child in _view.Children()) child.EnableInClassList(PoseHiddenClass, !ShownInPose(child));
        _nameTag.EnableInClassList(PoseHiddenClass, !_lookingUp || _poseAnimating);
        _dismissalSpeech.EnableInClassList(PoseHiddenClass, !SpeechShown || !_lookingUp || _poseAnimating);
        UpdateDismissalPresenter();
    }

    // 議長の警告か起案者の場面が話している間（姿勢の上げ・話す行がある）
    private bool SpeechShown => _dismissalLine >= 0 || _returnScene != null;

    private void UpdateDismissalPresenter()
    {
        var needsInput = SpeechShown && _lookingUp && !_poseAnimating;
        if (needsInput && _presenter == null)
        {
            var scene = new VisualElement { pickingMode = PickingMode.Ignore };
            // 議長の警告と起案者の場面は、台詞を 1 字ずつ出し、押すと最後まで出す・出終わっていれば次へ（PressSpeech）。Esc の飛ばしは残す
            BeginPresenter(scene, PressSpeech, SkipSpeech, dismissal: true);
            // 吹き出しが見えた今から出し始める（姿勢が上がる間は出さない）
            StartSpeechTyping();
            return;
        }
        if (!needsInput && _presenterIsDismissal) EndPresenter();
    }

    // 動きの間と久世が話す間は、机の上の物をすべて隠して押せなくする。秘書の箱も隠す
    // pr348-review (A): 秘書の一言は押し先の表紙を指すが、表紙はこの間隠れる。一言だけ空にすると「秘書」の札だけが残った（ビルド 349 で実測）ので箱ごと隠す（根拠 docs/showcase/rationale.md「pr348-review」）
    private bool ShownInPose(VisualElement child)
    {
        if (_poseAnimating) return false;
        if (_returnScene != null) return false;
        if (!_lookingUp) return true;
        return child.ClassListContains(ScrimClass) || child.ClassListContains(ReferenceClass) || child.ClassListContains(ConsultationClass);
    }

    private void ShowBackdropFrame(int index)
    {
        if (_room3DActive)
        {
            ShowRoom3DFrame(index);
            return;
        }
        if (_backdropFrames[index] == null || _backdropShown == index) return;
        _backdropShown = index;
        _backdrop.style.backgroundImage = new StyleBackground(_backdropFrames[index]);
    }

    // 部屋を組んで背景を RenderTexture にする。読み込み済みの扱い（_backdropLoaded）にして、姿勢と初回の警告の判定をそのまま使う
    private bool TryEnableRoom3D()
    {
        if (!EnsureRoom3D()) return false;
        _room3DOwner = this;
        _backdrop.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_room3D.Target));
        _backdropLoaded = BackdropFrameCount;
        return true;
    }

    // 置き場を持っている画面（離れたときに放すのはこの画面だけ）
    private static HqProposalView _room3DOwner;

    public static HqRoomView Room3D => _room3D;

    // 本社の画面が部屋の絵を背景に使っている最中（秘書の会話の来客の場面など、本社の上に場面を重ねるとき。場面は終わりに置き場を放さず、背景を休みのコマに戻す）
    public static bool Room3DShared => _room3DOwner != null && _room3D != null;

    // 本社の部屋を 1 回だけ組み、描く置き場を用意する（離れて放した後は作り直す）。組めない・作れないときは false（連番 JPG に戻す）。Editor の RoomRoughParity も同じ道を通る
    public static bool EnsureRoom3D()
    {
        if (_room3DFailed) return false;
        try
        {
            var seed = GameRun.PeekSeed;
            if (_room3D != null && (!_room3D.IsAlive || (_room3DSeed != seed && _room3DOwner == null)))
            {
                _room3D.Dispose();
                _room3D = null;
            }
            if (_room3D == null)
            {
                // 測定用の URL の語（rt3dw）。部屋を作る前にだけ読む。無ければ unityroom 版は公開先と同じ 960、アーリーアクセス版は画面が広い（横 1440 画素以上）とき 1920（解像度の案 1・20261201-5694f1f9）。段の語（rt3daa）は RoomMsaa が読む
                HqRoomView.TargetWidth = LaunchOptions.Has("rt3dw1920") ? 1920 : LaunchOptions.Has("rt3dw960") ? 960 : LaunchOptions.Has("rt3dw640") ? 640 : DefaultRoomWidth();
                // 測定用の URL の語（影・段数・静的な結合）。部屋を作る前にだけ読む。無ければ何も変えない
                HqRoomView.ShadowsOff = LaunchOptions.Has("rt3dnosh");
                HqRoomView.LampShadowOff = LaunchOptions.Has("rt3dlampsh0");
                HqRoomView.OneShadowCascade = LaunchOptions.Has("rt3dcasc1");
                HqRoomView.StaticBatch = !LaunchOptions.Has("rt3dnobatch");
                // 材質の共有・静的な結合・人の絵の透明度のシェーダー化は既定で入る（Editor の画素比較で語なしと実質同じ・ビルド 355）。打ち消す語 rt3dnoshare・rt3dnobatch・rt3dnofade と、測定用の rt3dnofill。部屋を作る前にだけ読む
                HqRoomBuilder.ShareMaterials = !LaunchOptions.Has("rt3dnoshare");
                HqRoomBuilder.FadeByShader = !LaunchOptions.Has("rt3dnofade");
                HqRoomBuilder.FillOff = LaunchOptions.Has("rt3dnofill");
                var room = HqRoomBuilder.Build(HqPreset.P2, HqRoomBuilder.RoomLayer, HqRoomBuilder.LoadRuntimeTag);
                // 実行中のラフ画の処理（発注書 scratch/dec097/soft-room/order-hq2-runtime.md）。rtrough0 で止まる
                _room3D = new HqRoomView(room, HqRoomView.Default, true);
                _room3DSeed = seed;
            }
            _room3D.ExcludeFromScene();
        }
        catch (Exception error)
        {
            Debug.LogError("[rt3d] 部屋を組めない。連番 JPG に戻す: " + error);
            _room3DFailed = true;
            return false;
        }
        if (_room3D.EnsureTargets()) return true;
        Debug.LogError("[rt3d] 本社の部屋の置き場を作れない。連番 JPG に戻す");
        _room3DFailed = true;
        return false;
    }

    // 本社を離れたら部屋の置き場（RT）を全部放す（本部長の返事 honbucho-ok-hq2.md の直し 1）。部屋と表は残し、次に開いたとき置き場だけ作り直す
    private static int DefaultRoomWidth()
    {
#if UNITYROOM && !EARLYACCESS
        return 960;
#else
        return Screen.width >= 1440 ? 1920 : 960;
#endif
    }

    public static void ReleaseRoom3DTargets()
    {
        _room3D?.ReleaseTargets();
    }

    // Editor の RoomRoughParity だけが使う: 部屋ごと捨てて、組めなかった印も消す
    public static void ResetRoom3DForCheck()
    {
        _room3D?.Dispose();
        _room3D = null;
        _room3DFailed = false;
        _room3DOwner = null;
    }

    // 描くのは背景のコマが変わったときだけ。描けなければ連番 JPG に戻す（以後の HQ も JPG で出す）
    private void ShowRoom3DFrame(int index)
    {
        if (_backdropDisposed || _backdropShown == index) return;
        try
        {
            _room3D.SetFrame(index);
        }
        catch (Exception error)
        {
            Debug.LogError("[rt3d] コマ " + index + " を描けない。連番 JPG に戻す: " + error);
            _room3DFailed = true;
            _room3DActive = false;
            if (_returnScene != null)
            {
                // 起案者の場面の途中で JPG に落ちたら、JPG は久世の絵なので場面の姿勢を続けず、机へ戻す（逆再生なし）
                EndReturnScene();
                _lookingUp = false;
                _poseAnimating = false;
                _poseDirection = 0;
                _poseFrame = 0f;
                _poseTicker.Pause();
                FallBackToFrames(0);
                return;
            }
            FallBackToFrames(index);
            return;
        }
        _backdropShown = index;
        _backdrop.MarkDirtyRepaint();
    }

    // 連番 JPG に切り替える。0 枚目は Resources から、1〜53 枚は読み直す（部屋を使っていた間は JPG を読んでいない）
    private void FallBackToFrames(int index)
    {
        _backdropShown = -1;
        _backdropLoaded = 0;
        if (_backdropFrames[0] == null) _backdropFrames[0] = Resources.Load<Texture2D>("Hq/hq3d-f00");
        if (_backdropFrames[0] != null) _backdropLoaded++;
        else Debug.LogWarning("hq3d frame 0 could not be loaded from Resources.");
        RequestBackdropFrames();
        ShowBackdropFrame(index);
        if (_view != null) UpdatePose();
    }

    private void RequestBackdropFrames()
    {
        if (_backdropRequested) return;
        _backdropRequested = true;
        for (var index = 1; index < BackdropFrameCount; index++) RequestBackdropFrame(index);
    }

    // 1 枚ずつ読むと回線の遅い環境で読み終わりが遅れるので、0 枚目を除く 53 枚はいっぺんに要求する。読めなかったコマは 1 回だけ読み直す
    private void RequestBackdropFrame(int index)
    {
        var request = UnityWebRequestTexture.GetTexture(BackdropUrl(index));
        _backdropRequests.Add(request);
        _backdropAttempts[index]++;
        request.SendWebRequest().completed += _ => OnBackdropFrameLoaded(index, request);
    }

    private void OnBackdropFrameLoaded(int index, UnityWebRequest request)
    {
        _backdropRequests.Remove(request);
        var error = request.error;
        var texture = request.result == UnityWebRequest.Result.Success ? DownloadHandlerTexture.GetContent(request) : null;
        request.Dispose();
        if (_backdropDisposed)
        {
            if (texture != null) UnityEngine.Object.Destroy(texture);
            return;
        }
        if (texture == null)
        {
            Debug.LogWarning("hq3d frame " + index + " could not be loaded: " + error);
            if (_backdropAttempts[index] < 2) RequestBackdropFrame(index);
            else TryBeginFirstDismissal();
            return;
        }
        ReleaseCpuCopy(texture);
        _backdropFrames[index] = texture;
        _backdropLoaded++;
        UpdatePose();
        TryBeginFirstDismissal();
    }

    private void TryBeginFirstDismissal()
    {
        if (_firstDismissalResolved || _backdropDisposed || _script != null) return;
        if (ChairWarning.RequestedOff || ChairWarning.FirstPeriodSeen)
        {
            _firstDismissalResolved = true;
            return;
        }
        // 予告が立っていない期では開かず、既読にもしない（予告の立つ期にもう一度判定する）。根拠 docs/core/fiscal-plan.md:24
        if (!ChairWarning.NoticeStanding(AppHeader.Plan?.Stage ?? 0)) return;
        if (_backdropLoaded == BackdropFrameCount)
        {
            // 送信中（SharedCommitPending）は ToggleReference が黙って戻るので、既読にする前に待つ（初回の断りを落とさない・wave3 の守りの副作用）。
            // 期の切り替えの幕の間も待ち、幕が上がってから議長が話し出す（タスク 20261118-58597ec2 のユーザーの指摘）
            // 始まりの演出が本社の部品を止めている間（HoldEntry）も待ち、部品が出てから話し出す
            if (_referenceSwitching || SharedCommitPending || PeriodTransition.Busy || HoldEntry)
            {
                _root.schedule.Execute(TryBeginFirstDismissal).StartingIn(251);
                return;
            }
            _firstDismissalResolved = true;
            ToggleReference(ReferenceKind.Dismissal, true);
            return;
        }
        for (var index = 0; index < BackdropFrameCount; index++)
        {
            if (_backdropFrames[index] == null && _backdropAttempts[index] >= 2)
            {
                _firstDismissalResolved = true;
                return;
            }
        }
    }

    // 圧縮できない環境では展開のままの絵で出す（落ちないことを優先）
    private static void ReleaseCpuCopy(Texture2D texture)
    {
        try
        {
            texture.Compress(false);
        }
        catch (Exception)
        {
        }
        texture.Apply(false, true);
    }

    // 閉じたら絵を捨てる。開くたびに読み直す（0 枚目は Resources のアセットなので Destroy しない）
    private void ReleaseBackdrop()
    {
        _backdropDisposed = true;
        if (_room3DOwner == this)
        {
            _room3DOwner = null;
            ReleaseRoom3DTargets();
        }
        foreach (var request in _backdropRequests.ToArray()) request.Abort();
        _backdrop.style.backgroundImage = new StyleBackground(StyleKeyword.Null);
        for (var index = 0; index < BackdropFrameCount; index++)
        {
            if (index > 0 && _backdropFrames[index] != null) UnityEngine.Object.Destroy(_backdropFrames[index]);
            _backdropFrames[index] = null;
        }
        _backdropLoaded = 0;
        _backdropShown = -1;
    }

    private static string BackdropUrl(int index)
    {
        var file = "hq3d/f" + index.ToString("00", CultureInfo.InvariantCulture) + ".jpg";
#if UNITY_WEBGL && !UNITY_EDITOR
        return Application.streamingAssetsPath + "/" + file;
#else
        return "file://" + Application.streamingAssetsPath + "/" + file;
#endif
    }

    // 幕は右の紙の直前に _view の中へ入れる（上の帯と下の帯は _view の外のため暗くならない）。関連書類は稟議書と並べて読むので幕を掛けない
    private void AddRightReference()
    {
        // 話している間は紙と幕を出さない（吹き出しと紙を同時に出さない）
        if (_referenceKind == ReferenceKind.Dismissal && _dismissalLine >= 0) return;
        if (ScrimmedReference(_referenceKind))
        {
            var scrim = Box("hq__right-scrim");
            scrim.name = "hqRightScrim";
            _view.Add(scrim);
            Scrim.Apply(scrim, () => ToggleReference(_referenceKind));
        }
        _view.Add(BuildRightReference());
    }

    private static bool ScrimmedReference(ReferenceKind kind)
    {
        return kind == ReferenceKind.Dismissal || kind == ReferenceKind.Consultation;
    }

    // 判断の押印が出ている間は右の警告の欄を下の帯まで伸ばさない。BuildDecisionRow と同じ条件
    private bool StampShown() => DecisionChoicesShown() && _stagedDecision != Decision.None && CanChoose(_stagedDecision);

    // 判断を選べる状態（BuildDecisionRow と同じ条件）
    private bool DecisionChoicesShown()
    {
        return !(_selected == null || _showingResult || _filingResult || SharedCommitPending || _selected.Completed);
    }

    // 判断の選択中は、相談の賛否を 1 行残す。押印の前後の値は試算の紙に置く（相談の欄にも置くと同じ値が 2 か所・検収 249 で紙が空に見えた）
    private void BuildStagedConsultation(VisualElement panel)
    {
        panel.name = "hqConsultationPanel";
        panel.Add(Text(L.T("合議の要点"), "hq__consultation-heading"));
        panel.Add(Text(Pretty(_selected.Consensus), "hq__consultation-line"));
    }

    // 秘書の発言の行は押せない。箱は押しを受け止め、下の机（書類を閉じる）へ通さない。
    // 経営会議を開く確認の窓の後ろに残る秘書の箱を隠す（窓を閉じたら戻す）
    public void SetSecretaryShown(bool shown)
    {
        var box = _view?.Q<VisualElement>("hqSecretarySpeech")?.parent;
        if (box != null && _script == null) box.style.display = shown ? DisplayStyle.Flex : DisplayStyle.None;
    }

    // 序章の案内の箱。話し手は台本が決める（序章は対局の名簿が決まる前なので、固定の人だけを出す・review5-desk #17）
    private VisualElement BuildScriptSpeaker(SpeakerInfo speaker)
    {
        if (_secretaryClosed)
            return Button(speaker.OpenLabel, () => { _secretaryClosed = false; ShowDesk(); }, "hq__table-secretary-open");
        var box = Box("hq__table-secretary");
        // 序章では秘書の箱を出さない（案内の一言は下の帯の社長の欄だけ）。箱の中の一言は台本の文を映すので、組んだまま隠す
        box.style.visibility = Visibility.Hidden;
        box.pickingMode = PickingMode.Ignore;
        box.Add(Ignored(FaceArt.Paint(Box("hq__table-secretary-portrait" + (speaker.PortraitClass == null ? string.Empty : " " + speaker.PortraitClass)), speaker.PortraitClass == null ? "miura" : null, FaceArt.Use.Portrait)));
        box.Add(Ignored(Text(speaker.Role, "hq__table-secretary-role")));
        if (speaker.Name != null) box.Add(Ignored(Text(speaker.Name, "hq__table-secretary-name")));
        var speech = Ignored(Text(SecretarySpeech(), "hq__table-secretary-speech"));
        speech.name = "hqSecretarySpeech";
        box.Add(speech);
        box.Add(Button("×", () => { _secretaryClosed = true; ShowDesk(); }, "hq__table-secretary-close"));
        return box;
    }

    // 押すまで確定しない。文と値は DecisionOutcomeLines（承認・却下・保留の紙の試算と同じ関数）
    private bool DecisionOutcomeBoxShown()
    {
        if (!DecisionChoicesShown() || _paperContent != PaperContent.Decision) return false;
        if (_stagedDecision != Decision.Return) return false;
        return CanChoose(_stagedDecision) && _referenceKind == ReferenceKind.None;
    }

    // 押せる物に見せず、押しは箱で受け止める（秘書の箱と同じ作り。押しが後ろの机へ抜けると書類が閉じる）
    private VisualElement BuildDecisionOutcomeBox()
    {
        var box = Box("hq__outcome-box");
        box.Add(Text(L.T("押すとこうなる"), "hq__outcome-row hq__outcome-heading"));
        foreach (var line in DecisionOutcomeLines(_stagedDecision)) AddWrapped(box, line, OutcomeTextWidth, "hq__outcome-row");
        foreach (var row in box.Children()) Ignored(row);
        return box;
    }

    private bool HasConsultation() => _selected != null && _selected.Consensus.Length > 0;

    private void ToggleReference(ReferenceKind kind, bool startDismissalSpeech = false)
    {
        if (_referenceSwitching || SharedCommitPending) return;
        _referenceKind = startDismissalSpeech ? ReferenceKind.Dismissal : _referenceKind == kind ? ReferenceKind.None : kind;
        // 予告の立たない期（慣らしの年）は台詞を出さない。台詞の終わりで既読にするので、ここで出すと予告の立つ期の自動の開きが消える。根拠 docs/core/fiscal-plan.md:24
        _dismissalLine = _referenceKind == ReferenceKind.Dismissal && !ChairWarning.RequestedOff && !ChairWarning.FirstPeriodSeen && ChairWarning.NoticeStanding(AppHeader.Plan?.Stage ?? 0) && _backdropLoaded == BackdropFrameCount ? FirstDismissalLine() : -1;
        if (startDismissalSpeech) RestoreRoomPerson();
        RenderDismissalSpeech();
        _referenceScrollY = 0f;
        _referenceSwitching = true;
        ShowDesk();
        _root.schedule.Execute(() =>
        {
            _referenceSwitching = false;
            RevealRightReference();
        }).StartingIn(250);
    }

    // 台本の議長の行を、議長の警告と同じ舞台（久世の板・顔を上げる姿勢・吹き出し・1 字ずつ出して押すと進む）で話させる。部屋が無いときは話さずに done を呼ぶ
    public void PlayChairLines(string[] lines, Action done)
    {
        if (lines == null || lines.Length == 0 || !_room3DActive || _room3D == null || _backdropLoaded != BackdropFrameCount || _returnScene != null || _dismissalLine >= 0)
        {
            done?.Invoke();
            return;
        }
        RestoreRoomPerson();
        _chairLines = lines;
        _chairDone = done;
        _dismissalLine = 0;
        RenderDismissalSpeech();
        UpdatePose();
    }

    // 1 行目「昨年度は目標未達だ」は前の年度が未達（LastVerdict 2）のときだけ。ぎりぎり（1）の後の予告の段では偽になるので飛ばす（AnnualReview.cs:110–124 は予告を立てる）
    private int FirstDismissalLine() => AppHeader.Plan?.LastVerdict == Carrier.Core.Governance.AnnualReview.VerdictMiss ? 0 : 1;

    // 話し手の名札・行・尾の有無・印を読んで吹き出しを組む。議長の警告と起案者の場面（社長の 1 言は尾なし・起案者の返事は尾あり）が同じ箱を使う
    private void RenderDismissalSpeech()
    {
        _dismissalSpeech.Clear();
        string tag;
        string text;
        bool tail;
        bool last;
        var president = _returnScene != null && _returnScene.Step == 0;
        if (_returnScene != null)
        {
            tag = president ? PresidentTag : _returnScene.PersonTag;
            text = president ? _returnScene.PresidentText : _returnScene.ReplyText;
            tail = !president;
            last = !president;
        }
        else
        {
            if (_dismissalLine < 0) { _speechTyper?.Stop(); _speechLabels = null; return; }
            tag = DismissalTag;
            text = SpeechLines[_dismissalLine];
            tail = true;
            last = _dismissalLine == SpeechLines.Length - 1;
        }
        _nameTag.text = tag;
        _nameTag.EnableInClassList(PlayerTagClass, president);
        _dismissalSpeech.EnableInClassList(PlayerSpeechClass, president);
        _dismissalSpeech.EnableInClassList(NoTailClass, !tail);
        var body = Box("hq3d-speech-body");
        foreach (var sentence in Sentences(text)) AddWrapped(body, sentence, DismissalSpeechWrapWidth, "hq3d-speech-text");
        foreach (var line in body.Children()) Ignored(line);
        _dismissalSpeech.Add(Ignored(body));
        // 出終わるまで印は見えない（背は変わらない）。最後の台詞は ×
        _speechMark = ScenePace.MakeMark(last);
        _dismissalSpeech.Add(_speechMark);
        _dismissalSpeech.Add(Ignored(Box("hq3d-speech-tail")));
        _speechLabels = new List<Label>();
        foreach (var line in body.Children()) if (line is Label label) _speechLabels.Add(label);
        // 話す層が無い間（姿勢が上がる途中）は出し始めない。層を作った所（UpdateDismissalPresenter）が始める
        if (_presenterIsDismissal) StartSpeechTyping();
        else _speechTyper?.Stop();
    }

    private ScenePace _speechTyper;
    private List<Label> _speechLabels;
    private Label _speechMark;

    private void StartSpeechTyping()
    {
        _speechTyper?.Stop();
        if (_speechLabels == null) return;
        _speechTyper = ScenePace.Begin(_root, _speechLabels, _speechMark);
    }

    // 押し: 出ている途中は最後まで出す・出終わっていれば次の 1 言へ
    private void PressSpeech()
    {
        if (_speechTyper != null && _speechTyper.FinishIfTyping()) return;
        AdvanceSpeech();
    }

    private void AdvanceDismissalSpeech()
    {
        if (_dismissalLine < 0) return;
        if (_dismissalLine < SpeechLines.Length - 1)
        {
            _dismissalLine++;
            RenderDismissalSpeech();
            return;
        }
        if (_chairLines != null)
        {
            var done = _chairDone;
            _chairLines = null;
            _chairDone = null;
            _dismissalLine = -1;
            RenderDismissalSpeech();
            UpdatePose();
            ShowDesk();
            done?.Invoke();
            return;
        }
        // 話し終わりは閉じる道を通す（切り替えの守り・逆再生をそのまま使う）
        ChairWarning.MarkFirstPeriodSeen();
        ToggleReference(ReferenceKind.Dismissal);
    }

    // 次の 1 言へ（PressSpeech・出終わった後の押し）。議長は 1 言ずつ進める。起案者の場面は社長の 1 言の後に起案者の返事を出し、返事の後に人が引いて机へ戻る
    private void AdvanceSpeech()
    {
        if (_returnScene == null)
        {
            AdvanceDismissalSpeech();
            return;
        }
        if (_returnScene.Step == 0)
        {
            _returnScene.Step = 1;
            RenderDismissalSpeech();
            return;
        }
        EndReturnScene();
        UpdatePose();
    }

    // Esc（Presenter の skip）。議長は従来どおり 1 言進める。起案者の場面は丸ごと終え、机を組み直す（組み直しの間は SkippingByEscape が真なので、紙の × は同じ押しの Esc を受けない）
    private void SkipSpeech()
    {
        if (_returnScene == null)
        {
            AdvanceDismissalSpeech();
            return;
        }
        EndReturnScene();
        ShowDesk();
    }

    private void EndReturnScene()
    {
        _returnScene = null;
        RenderDismissalSpeech();
    }

    // 差し戻しの押印の後、社長の 1 言と起案者の返事を、議長の警告と同じ舞台（本社の部屋の人の板・姿勢・吹き出し）で出す。出せない条件のときは何もせず、結果の紙だけになる
    private void BeginReturnScene(Proposal proposal, IReadOnlyList<string> reasons)
    {
        if (!ReturnSceneWanted(proposal, Decision.Return)) return;
        if (!PersonRoster.TryFind(proposal.Face, out var person)) return;
        if (!SetRoomPerson(proposal.Face)) return;
        var personTag = string.IsNullOrEmpty(person.Role) ? person.Name : L.F("{0}｜{1}", person.Name, person.Role);
        _poseFast = true;
        Sfx.Play(Sfx.Cue.Door);
        _returnScene = new ReturnScene(personTag, RingiSpeech.PresidentReturnRows(reasons).Text, RingiSpeech.ReplyReturnRows(SpeechRequest(proposal, reasons)).Text);
        RenderDismissalSpeech();
        UpdatePose();
    }

    // 起案者の場面を出す条件。チュートリアル（期 1）・序章・承認・却下・保留・3D の部屋が無い・板が無い起案者・姿勢が休みでないときは出さない
    private bool ReturnSceneWanted(Proposal proposal, Decision decision)
    {
        if (decision != Decision.Return || _script != null || !_room3DActive || _room3D == null) return false;
        if (_returnScene != null || _presenter != null) return false;
        if (_poseFrame != 0f || _poseAnimating || _lookingUp) return false;
        return !string.IsNullOrEmpty(proposal.Face) && HqRoomBuilder.HasRuntimeTag("meeting-person-" + proposal.Face);
    }

    // 部屋の人の板を場面の起案者の絵に替える。姿勢が休みのときだけ（コマ 0 は透明度 0 なので絵は飛ばない）。替えられたら true
    private bool SetRoomPerson(string key)
    {
        if (_poseFrame != 0f || _poseAnimating || _lookingUp)
        {
            Debug.LogWarning("[rt3d] 人の板を替える姿勢ではない（コマ " + _poseFrame + "）。起案者の場面は出さない");
            return false;
        }
        _room3D.SetPerson(key, HqRoomBuilder.LoadRuntimeTag("meeting-person-" + key));
        return true;
    }

    // 議長の警告の入口と、起案者の場面の後に、板を久世に戻す（姿勢が休みのときだけ）
    private void RestoreRoomPerson()
    {
        if (_room3D == null) return;
        if (_poseFrame != 0f || _poseAnimating || _lookingUp)
        {
            Debug.LogWarning("[rt3d] 人の板を久世に戻す姿勢ではない（コマ " + _poseFrame + "）");
            return;
        }
        _room3D.RestoreKuzePerson();
    }

    private VisualElement BuildRightReference()
    {
        var reference = Box("hq__right-reference");
        reference.name = "hqRightReference";
        reference.EnableInClassList("hq__right-reference--tall", _referenceKind == ReferenceKind.Dismissal && !StampShown());
        reference.Add(Text(RightReferenceTitle(), "hq__right-reference-heading hq__serif"));
        reference.Add(PaperClose.Track(c => Button("×", c, "hq__right-reference-close"), () => ToggleReference(_referenceKind)));
        var scroll = NewLineScroll("hq__right-reference-scroll");
        RestoreScroll(scroll, _referenceScrollY, value => _referenceScrollY = value);
        // 警告の紙は字を 14px にする（UI の字は 1080p で 28px 以上・Game Accessibility Guidelines・docs/showcase/rationale.md）。AddWrapped は 12px の字幅で折るので幅を 12/14 にする。字の欄（.hq__right-reference-scroll）は 192px で、縦の棒の分の 8px を残して 184px で折る。WrapLines は幅を TextMargin（1.15）で割って見積もるので、ここでは掛けて戻す（余白は 8px で取る。掛けないと「＆ 取締役の過半数が失望」の「失望」だけが次の行に落ちた・ビルド 339 の撮影）
        var dismissal = _referenceKind == ReferenceKind.Dismissal;
        foreach (var line in RightReferenceLines()) AddWrapped(scroll, line, dismissal ? 184f * 12f / 14f * TextMargin : ReferenceTextWidth, dismissal ? "hq__scroll-line hq__scroll-line--large" : "hq__scroll-line");
        reference.Add(scroll);
        return reference;
    }

    private string RightReferenceTitle()
    {
        return _referenceKind switch
        {
            ReferenceKind.Consultation => L.T("合議"),
            _ => L.T("解職についての通知")
        };
    }

    private IEnumerable<string> RightReferenceLines()
    {
        if (_referenceKind == ReferenceKind.Consultation)
        {
            foreach (var line in _selected.Consensus.Split('／')) if (line.Length > 0) yield return Pretty(line);
            yield break;
        }
        if (_referenceKind == ReferenceKind.Dismissal)
        {
            foreach (var condition in AppHeader.StoryDismissalConditions) yield return condition;
        }
    }

    // 柱ごとに見出しの行（名前と状態の札）・基準→目標の行・今の値の行、最後に判定の時期の 1 行。画面では Terms により「柱」が「目標」と出る（コードは正式な語）
    // 言葉は取締役会の年度計画の板（BoardView.BuildPlan）と同じ「基準・目標・今の値」。出典: docs/governance/goal-system.md・docs/showcase/rationale.md の terra-review (1)(13)
    // 年度計画の窓は財務の説明と同じ説明の窓を画面の真ん中に出す（右下の 220px の紙だと小さく見落とした・ur87 の最終確認）
    private static VisualElement BuildPlanHelp(Action close)
    {
        var panel = Box("hq__plan-help");
        panel.name = "hqRightReference";
        Parts.AttachStyle(panel);
        panel.AddToClassList("parts-help");
        var plan = AppHeader.Plan;
        // 窓の高さは柱の数で決める（柱 1 本の年度で下の 6 割が空いた・USS の hq__plan-help--n*）
        panel.AddToClassList("hq__plan-help--n" + Mathf.Clamp(AppHeader.PlanPillars.Count, 1, 3));
        var title = new Label(AppHeader.PlanNameOf(plan));
        title.AddToClassList("hq__finance-help-title");
        title.AddToClassList("parts-help__title");
        panel.Add(title);
        panel.Add(PaperClose.Track(c => Button("×", c, "hq__finance-help-close parts-help__close"), close));
        var body = Box("hq__plan-help-body");
        var baseLabel = AppHeader.PlanBaseLabel(plan);
        // 字を項目ごとに決まった幅の札に分けて横に並べ、どの柱の行でも同じ位置に揃える（表は使わない・タスク 20261118-73e1fe2c）
        VisualElement Cell(string text, float width, string classes)
        {
            var cell = Text(text, classes);
            cell.style.width = width;
            cell.style.flexShrink = 0;
            return cell;
        }
        foreach (var pillar in AppHeader.PlanPillars)
        {
            var row = Box("hq__plan-help-row");
            row.Add(Cell(pillar.Label + " " + pillar.Name, 220f, "hq__plan-help-name"));
            var level = pillar.State == AppHeader.OnTrackWord ? "ok" : pillar.State == AppHeader.LateWord ? "ng" : "warn";
            row.Add(Cell(pillar.State, 160f, "hq__plan-help-state parts-plan-state--" + level));
            body.Add(row);
            var line = Box("hq__plan-help-cells");
            line.Add(Cell(baseLabel, 84f, "hq__plan-help-line hq__plan-help-key"));
            line.Add(Cell(pillar.With(pillar.BaseText), 144f, "hq__plan-help-line"));
            line.Add(Cell(L.T("→ 目標"), 60f, "hq__plan-help-line hq__plan-help-key"));
            line.Add(Cell(pillar.TargetShown, 164f, "hq__plan-help-line"));
            body.Add(line);
            // 今の値は 2 行目へ。4 項目を 1 行に並べると窓の右端（632 のうち 626）に接した（掃き出し A7）。見出しの語は 1 行目と同じ列にそろえる
            var nowLine = Box("hq__plan-help-cells");
            nowLine.Add(Cell(plan?.IsMidterm == true ? L.T("見込み") : L.T("今の値"), 84f, "hq__plan-help-line hq__plan-help-key"));
            nowLine.Add(Cell(pillar.NowText == "—" ? L.T("—（決算後に出ます）") : pillar.With(pillar.NowText), 300f, "hq__plan-help-line"));
            body.Add(nowLine);
        }
        var road = AppHeader.ShowcaseRoadLines(plan);
        if (road.Length == 0) road = AppHeader.NormalRoadLines();
        foreach (var line in road) body.Add(Text(line, "hq__plan-help-line"));
        if (road.Length > 0) panel.AddToClassList("hq__plan-help--road");
        if (plan != null && plan.LossConcern) body.Add(Text(AppHeader.LossConcernSpeech, "hq__plan-help-line hq__plan-help-wrap"));
        body.Add(Text(plan?.IsMidterm == true ? L.T("最終年度の売上・EBITDAで判定") : AppHeader.PlanJudgement, "hq__plan-help-line hq__plan-help-wrap hq__plan-judgement"));
        panel.Add(body);
        return panel;
    }

    private void BuildDeskFooter()
    {
        AddFooterGoal();
        if (SharedCommitPending)
        {
            _footer.Add(Text(L.T("ほかの決裁の記録完了を待っています。"), "hq__primary-instruction"));
            return;
        }
        // 下の帯の右の枠（主ボタン）は 1 つで、状態ごとに中身だけを替える。次の提案は左の札から開くので帯には置かない（rationale.md の帯の行）
        if (_selected == null || _showingResult || _selected.Completed)
        {
            AddMeetingFooterButton(paperUndecided: false);
            return;
        }
        // 判断を選んだ紙の押印は、紙の外から帯の右の枠へ移す
        if (StampShown() && !_reading)
        {
            _footer.Add(Button(CommitDecisionLabel(_stagedDecision), PressCommitDecision, "hq__footer-main hq__table-primary"));
            return;
        }
        if (_selected.ReturnCount >= 3 && DecisionChoicesShown())
        {
            _footer.Add(Text(L.T("今四半期の差し戻しは3回までです。"), "hq__decision-explanation"));
        }
        else if (_script == null && !_selected.CanReturn && DecisionChoicesShown())
        {
            // 新版が作れない案（資金の手当て・上場・札の効かない人事）の差し戻しは選択肢に出さない。押せないボタンを置かず、理由を 1 行で言う
            _footer.Add(Text(ProposalBridge.NoReturnLine(_selected), "hq__decision-explanation"));
        }
        // 紙を開いて判断が未選択のときは白の副（押印は出さない・押せない物を置かない）
        AddMeetingFooterButton(paperUndecided: true);
    }

    // 下の帯の左に、今年度の目標（年度計画の柱の目標と今の値）を文で出す。上の帯の札は段階と期の語だけで、何を目指すかが机から読めなかった（初見役「目標が分からない」・20261113-c185c4dd）。
    // 柱の X は年度計画では今年度の今の値（中計の間は最終年度の見込み）、B は 3 年度のあいだ固定の基準値（年度初めの値ではない・FiscalPlanView.cs・goal-system.md:23）。ur86 の通しで「年度初め」と書いて 3 年度同じ値が出た
    // 値は年度計画の紙と同じ元（AppHeader.PlanPillars）。稟議の札の「目標① ↑」の番号はこの行の番号。序章は年度計画が無いので出さない
    private void AddFooterGoal()
    {
        if (_script != null) return;
        var plan = AppHeader.Plan;
        var pillars = AppHeader.PlanPillars;
        if (plan == null || pillars.Count == 0) return;
        // 見出しの下の柱の行は、名前・今の値（または基準）・目標を決まった幅の札に分け、行どうしで縦に揃える（タスク 20261118-73e1fe2c「縦のズレ」）
        var goal = Box("hq__footer-goal");
        goal.pickingMode = PickingMode.Ignore;
        if (pillars.Count <= 2) goal.Add(Ignored(Text(plan.IsMidterm ? L.F("中期経営計画の目標（{0}の実績で判定）", GameRun.YearLabelOf(GameRun.PeriodNumber + plan.QuartersToJudgment - 1)) : L.T("今年度の目標（年度末の取締役会で判定）"), "hq__footer-goal-line")));
        foreach (var pillar in pillars)
        {
            var row = Ignored(Box("hq__footer-goal-row"));
            // 単位（「$」など前に付く言語もある）は数だけに付け、「今 」「基準」の札の前に出さない
            var now = pillar.NowText == "—" ? AppHeader.PlanBaseLabel(plan) + " " + pillar.With(pillar.BaseText) : (plan.IsMidterm ? L.T("見込み ") : L.T("今 ")) + pillar.With(pillar.NowText);
            row.Add(Ignored(Text(pillar.Label.Replace("目標", string.Empty) + " " + pillar.Name, "hq__footer-goal-line hq__footer-goal-name")));
            // 達成度（会議の付箋の棒と同じ %）を今の値に添える。目標までの距離がドル・点・% とばらばらで読めなかった（桜井さんレビュー 20261209-dcd364c5 の画面 5・goal-display.md 層 2 の項目別の見え方）
            if (pillar.Achievement.Length > 0) now += " (" + pillar.Achievement + "%)";
            row.Add(Ignored(Text(now, "hq__footer-goal-line hq__footer-goal-now")));
            // 創業から始めた 1 年目は基準が創業時の 0 で目標も 0 になる。慣らしの年は判定に数えないので、そう言う（「目標 0ドル以上」と出て空に見えた・検収 20261208-0bdcbdf0）
            var training = !plan.IsMidterm && AppHeader.PlanBaseLabel(plan) == L.T("創業時");
            row.Add(Ignored(Text(training ? L.T("→ 1年目は慣らし（判定外）") : L.F("→ 目標 {0}", pillar.TargetShown), "hq__footer-goal-line hq__footer-goal-target")));
            goal.Add(row);
        }
        _footer.Add(goal);
    }

    // 経営会議の主ボタン（帯の右の枠・位置は .hq__footer-main で固定）。金は未決が 0 件か判断が 2 件済んだとき、そうでなければ白の副。紙を開いて判断が未選択のときは白
    private void AddMeetingFooterButton(bool paperUndecided)
    {
        if (_script != null)
        {
            // 序章は経営会議へ出さない。場面が済んだときだけ次へ進む札を置く（押せない札は置かない）
            if (!paperUndecided && _script.IsDone != null && _script.IsDone()) _footer.Add(Button(_script.NextLabel, _script.OnNext, "hq__footer-main hq__table-primary"));
            return;
        }
        var gold = !paperUndecided && UnhandledProposalCount() == 0;
        _footer.Add(Button(L.T("経営会議を開く"), _returnToMeeting, "hq__footer-main " + (gold ? "hq__table-primary" : "hq__meeting-secondary")));
    }

    private void AddDeskDecision(VisualElement row, Decision decision, string label, int slot)
    {
        // 選べない判断は出さない（押せないボタンを置かない・rv24 R1）
        if (!CanChoose(decision)) return;
        var selected = _stagedDecision == decision;
        var treatment = decision switch
        {
            Decision.Approve => "hq__decision--approve",
            Decision.Conditional => "hq__decision--approve",
            Decision.Return => "hq__decision--return",
            Decision.Reject => "hq__decision--reject",
            Decision.Hold => "hq__decision--return hq__decision--hold",
            _ => string.Empty
        };
        var button = Button(string.Empty, () => StageDecision(decision), "hq__decision hq__decision-" + slot + " " + treatment);
        button.name = "hqDecision" + decision;
        button.EnableInClassList("is-selected", selected);
        // 判断ごとに記号と文字の色を変えて見分けやすくする（13612efa 9）
        DecisionMark.Kind? mark = decision switch
        {
            Decision.Approve or Decision.Conditional => DecisionMark.Kind.Approve,
            Decision.Return => DecisionMark.Kind.Return,
            Decision.Reject => DecisionMark.Kind.Reject,
            _ => null
        };
        if (mark != null) button.Add(new DecisionMark(mark.Value));
        // 記号のある判断は選んだ印を塗りだけにする（✓ と記号を重ねない）
        button.Add(Ignored(Text(selected && mark == null ? "✓ " + label : label, "hq__decision-name")));
        row.Add(button);
    }

    private static string Pretty(string text) => text.Replace("留保", "中立");

    private void ChangeTrayPage(int delta)
    {
        var count = CurrentTrayEntryCount();
        var pageCount = Math.Max(1, (count + TrayPageSize - 1) / TrayPageSize);
        var page = Mathf.Clamp(_trayPage + delta, 0, pageCount - 1);
        if (page == _trayPage || _animating) return;
        _trayPage = page;
        // 表紙は送った先の頁の先頭にする（全体の先頭のままだと、見えない前の頁の稟議が中央に残った・モンキーテスト b1 007）
        var pending = PendingProposals();
        ShowInbox(_trayDetail != TrayDetail.Ledger && page * TrayPageSize < pending.Count ? pending[page * TrayPageSize] : null);
        var cards = _view.Q<VisualElement>("hqTrayCards");
        if (cards == null) return;
        BeginAnimating(cards, CardLiftMilliseconds);
        cards.style.opacity = 0f;
        cards.style.translate = new Translate(delta > 0 ? 28f : -28f, 0f);
        cards.experimental.animation.Start(0f, 1f, CardLiftMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate((delta > 0 ? 28f : -28f) * (1f - t), 0f);
        }).OnCompleted(() =>
        {
            ClearTurn(cards);
            _animating = false;
        });
    }

    private int CurrentTrayEntryCount()
    {
        if (_trayDetail == TrayDetail.Ledger) return _records.Count;
        return PendingProposals().Count;
    }

    private void ChangeTrayPageFromWheel(WheelEvent wheel, int entryCount)
    {
        if (entryCount <= TrayPageSize || Mathf.Abs(wheel.delta.y) < Mathf.Epsilon) return;
        var now = MotionClock.Now;
        if (now - _lastTrayWheelTime < 0.2f) return;
        var delta = wheel.delta.y > 0f ? 1 : -1;
        var lastPage = (entryCount - 1) / TrayPageSize;
        if ((_trayPage == 0 && delta < 0) || (_trayPage == lastPage && delta > 0)) return;
        _lastTrayWheelTime = now;
        ChangeTrayPage(delta);
        wheel.StopPropagation();
    }

    private int ClampTrayPage(int count)
    {
        var pageCount = Math.Max(1, (count + TrayPageSize - 1) / TrayPageSize);
        _trayPage = Mathf.Clamp(_trayPage, 0, pageCount - 1);
        return _trayPage;
    }

    private void ShowProposal(bool placePaper)
    {
        ShowDesk();
        if (!placePaper) return;
        var paper = _view.Q<VisualElement>("hqProposalPaper");
        if (paper != null) BeginPaperPlacement(paper);
    }


    private (float reserved, float capacity) OutcomeOf(Decision decision)
    {
        if (_selected == null || !IsApproval(decision) || !_selected.ReservesOnApproval)
            return (_state.Reserved, _state.Capacity);
        var executed = ReservedAmount(_selected, decision);
        return (_state.Reserved + executed, _state.Capacity - executed);
    }

    private static float ReservedAmount(Proposal proposal, Decision decision)
    {
        if (!IsApproval(decision)) return 0f;
        return float.Parse(proposal.Cost, CultureInfo.InvariantCulture);
    }

    private List<string> DecisionOutcomeLines(Decision decision)
    {
        var lines = new List<string>();
        var next = OutcomeOf(decision);
        if (decision == Decision.Approve) lines.Add(L.T("この稟議を通します。印が押され、未決箱から消えます。"));
        else if (decision == Decision.Conditional) lines.Add(L.T("条件を付けて通します。起案者が条件どおりに直した版に印が押されます。"));
        // 差し戻しの文は右の列の箱（内側 202px・やさしい言葉で 14 字まで）にだけ出る。
        // 1 文を 14 字以内に分ける（折り返すと「ん。」だけの行ができる）
        else if (decision == Decision.Return)
        {
            lines.Add(L.T("起案者に作り直させます。"));
            // 序章は本編の差し戻しの上限（あと N 回・未決箱に残る）を出さない（fix-after-v3-2 の 2）
            if (_script != null) return lines;
            // 差し戻しの上限は 3 回（CanChoose）。この差し戻しの後に残る回数を言う。案件はすぐ未決箱に戻る（Completed にしない）
            var remaining = 2 - _selected.ReturnCount;
            lines.Add(remaining > 0 ? L.F("あと{0}回差し戻せます。", remaining) : L.T("差し戻しはこれで最後です。"));
            lines.Add(L.T("未決箱に残ります。"));
            lines.Add(L.T("使える額は変わりません。"));
            lines.Add(L.T("確保済みは変わりません。"));
            return lines;
        }
        else if (decision == Decision.Reject) lines.Add(L.T("この稟議は実施されません。印が押され、未決箱から消えます。"));
        else lines.Add(L.F("{0}未決事項が1件減り、保留が1件増えます。", (IsTermEnd ? L.T("保留にします。") : L.T("翌四半期まで保留にします。"))));
        // 序章は現金の欄を出さない（見本の数字を本物の数字のように出さない）
        if (_script != null) return lines;
        lines.Add(ChangeLine(L.T("使える額"), Money.ShownUsable(_state.Capacity, BeginningCash, _state.Reserved), Money.ShownUsable(next.capacity, BeginningCash, next.reserved)));
        lines.Add(ChangeLine(L.T("確保済み"), _state.Reserved, next.reserved));
        return lines;
    }

    // 使える額と確保済みの行（億ドルの小数 1 桁のまま・ユーザーの答え 58597ec2）
    private static string ChangeLine(string name, float before, float after)
    {
        return Mathf.Approximately(before, after)
            ? L.F("{0} {1}ドル（変わりません）", name, Units.Oku(Money.ShowOkuFine(before)))
            : L.F("{0} {1} → {2}ドル", name, Units.OkuNumber(Money.ShowOkuFine(before)), Units.Oku(Money.ShowOkuFine(after)));
    }

    private TextField DecisionInput(string placeholder)
    {
        var input = new TextField
        {
            value = _decisionNote,
            multiline = false
        };
        input.textEdition.placeholder = placeholder;
        input.AddToClassList("hq__decision-input");
        input.RegisterValueChangedCallback(change => _decisionNote = change.newValue);
        return input;
    }

    private static T Ignored<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private bool CanChoose(Decision decision)
    {
        if (_selected == null || _selected.Completed) return false;
        if (IsApproval(decision) && ProposalBridge.ApprovalBlockedAtTermEnd(_selected)) return false;
        // 実行できない・同じ料金を承認済みの案は承認を押せない（条件で額を削れば通る案があるので条件付きは残す）
        if (decision == Decision.Approve && _script == null && ProposalBridge.ApprovalBlockedText(_selected) != null) return false;
        if (decision == Decision.Conditional && _script == null && ProposalBridge.HasApprovedPriceRival(_selected)) return false;
        // 条件は差し戻しと同じ当期 3 回の枠を使う（Core の ProposalRewrite.Prepare が ReturnLimit で断る）
        // 候補は見込みの再計算を伴い重いので、ここでは束に条件を付けられる命令があるかだけを見る（候補は選んだときに作る・ProposalBridge.ConditionOptions）
        if (decision == Decision.Conditional) return _script == null && _selected.ReturnCount < 3 && ProposalBridge.MayCondition(_selected);
        if (decision == Decision.Hold) return _selected.ReturnCount >= 3 || _selected.CanWaitElection;
        if (decision == Decision.Return) return _selected.ReturnCount < 3 && _selected.CanReturn;
        return decision == Decision.Approve || decision == Decision.Reject;
    }

    private void StageDecision(Decision decision)
    {
        if (_animating || _selected.Completed || SharedCommitPending || SharedPeriodClosed) return;
        _noteScrollY = 0f;
        _conditionIndex = -1;
        _commitNeedsChoice = false;
        _refusalNotice = string.Empty;
        if (_stagedDecision == decision)
        {
            _stagedDecision = Decision.None;
            _decisionNote = string.Empty;
            _paperContent = _contentBeforeDecision;
            ShowProposal(false);
            return;
        }
        // 切り替えのとき試算の紙を戻り先にしない（取り消しで何も選んでいない試算に戻るのを防ぐ）
        if (_paperContent != PaperContent.Decision) _contentBeforeDecision = _paperContent;
        _stagedDecision = decision;
        if (decision == Decision.Return) LoadDecisionDraft(decision);
        else _decisionNote = string.Empty;
        _paperContent = PaperContent.Decision;
        ShowProposal(false);
        AnimateSelection(decision);
    }

    // 終わった動きは UI Toolkit が回収し、回収後の Stop は InvalidOperationException になる（ビルド 239 の撮影で実測）。終わった時点で参照を外す
    private void StopSelectionAnimation()
    {
        var animation = _selectionAnimation;
        _selectionAnimation = null;
        animation?.Stop();
    }

    // 状態は押した時点で確定済み。0.20 秒は見た目だけで、別の判断・提案に替わった後の描画は対象を確かめて捨てる
    private void AnimateSelection(Decision decision)
    {
        var proposal = _selected;
        var speech = _view.Q<VisualElement>("hqSecretarySpeech");
        var button = _view.Q<VisualElement>("hqDecision" + decision);
        var panel = _view.Q<VisualElement>("hqConsultationPanel");
        if (speech == null && button == null && panel == null) return;
        if (speech != null) speech.style.opacity = 0f;
        if (panel != null) panel.style.opacity = 0f;
        var animation = _view.experimental.animation.Start(0f, 1f, SelectionMilliseconds, (_, t) =>
        {
            if (_selected != proposal || _stagedDecision != decision) return;
            if (speech != null) speech.style.opacity = t;
            if (panel != null) panel.style.opacity = t;
        });
        _selectionAnimation = animation;
        animation.OnCompleted(() =>
        {
            if (_selectionAnimation == animation) _selectionAnimation = null;
            if (speech != null) speech.style.opacity = StyleKeyword.Null;
            if (panel != null) panel.style.opacity = StyleKeyword.Null;
        });
    }

    private void CommitStagedDecision()
    {
        if (!CanCommitStagedDecision()) return;
        if (SharedCommitPending || SharedPeriodClosed) return;
        var periodId = GameRun.PeriodKey;
        var decisionId = _decisionId ??= Guid.NewGuid().ToString("N");
        var committed = false;
        SharedCommitPending = true;
        SharedCommitPeriodId = periodId;
        SharedCommitDecisionId = decisionId;
        try
        {
            var decision = _stagedDecision;
            var note = _decisionNote;
            _presenterReasons = string.IsNullOrEmpty(note) ? Array.Empty<string>() : note.Split('\n');
            var reservedBefore = _state.Reserved;
            var capacityBefore = _state.Capacity;
            var number = _selected.Number;
            // 決裁は Core の入口で行う。拒否されたら画面の状態を進めず、未決のまま残す
            // 序章は台本が可否を決める（Core を通さない）。断りの文は台本の文をそのまま出す
            string refusal;
            var condition = decision == Decision.Conditional ? ProposalBridge.ConditionOptions(_selected)[_conditionIndex].Selection : default;
            var returnCard = decision == Decision.Return ? ProposalBridge.ReturnCardOf(note) : Carrier.Core.Governance.ReturnCardKind.None;
            var accepted = _script != null ? ScriptAccepts(decision, note, out refusal) : ProposalBridge.Decide(_selected, decision, out refusal, condition, returnCard, decision == Decision.Hold && _selected.CanWaitElection);
            if (!accepted)
            {
                if (_script == null) Debug.LogWarning("決裁を Core が拒否した: " + refusal + "（" + number + "）");
                // try の中の return は後ろの ShowDesk に届かない（fix2-desk D3）。確定の印を先に外して机を組み直す
                SharedCommitPending = false;
                SharedCommitDecisionId = null;
                SharedCommitPeriodId = null;
                RefuseCommit(_script != null ? refusal : ProposalBridge.RefusalText(refusal));
                return;
            }
            _resultWaitsBoard = _script == null && IsApproval(decision) && ProposalBridge.IsWaitingBoard(_selected);
            _records.Add(new DecisionRecord(_selected, decision));
            var outcome = OutcomeOf(decision);
            if (_script != null)
            {
                // 序章は現金の欄を持たない。承認・却下は未決箱から外し、差し戻しは台本が稟議を書き換えて未決に残す
                if (decision != Decision.Return) _selected.Completed = true;
            }
            else if (IsApproval(decision))
            {
                Complete(outcome.reserved, outcome.capacity);
            }
            else if (decision == Decision.Return)
            {
                ProposalBridge.SyncAfterReturn(_selected);
            }
            else if (decision == Decision.Reject)
            {
                Complete(outcome.reserved, outcome.capacity);
            }
            else if (decision == Decision.Hold)
            {
                _selected.Completed = true;
                _state.Reserved = outcome.reserved;
                _state.Capacity = outcome.capacity;
            }
            // 決裁が Core に通ったあとは、現金の欄を Core の予約から読み直す（成功した決裁だけ）
            if (_script == null)
            {
                ProposalBridge.CashOfPeriod(out _, out var reservedNow, out var usableNow);
                _state.Reserved = reservedNow;
                _state.Capacity = usableNow;
            }
            _resultDecision = decision;
            _stagedDecision = Decision.None;
            _decisionNote = string.Empty;
            _decisionId = null;
            SharedDecisionDrafts.Remove(DraftKey(decision));
            _paperContent = _contentBeforeDecision;
            _showingResult = true;
            _filingResult = false;
            _paperPage = 0;
            _resultCapacityBefore = capacityBefore;
            _resultCapacityAfter = _state.Capacity;
            _resultReservedBefore = reservedBefore;
            _resultReservedAfter = _state.Reserved;
            if (_script == null)
            {
                var cashBefore = AppHeader.CashText(capacityBefore, _state.BeginningCash, reservedBefore);
                AppHeader.ShowCashChange(_header, cashBefore, AppHeader.CashText(), reservedBefore != _state.Reserved, capacityBefore != _state.Capacity);
            }
            committed = true;
        }
        // 確定の途中で例外が出たら、記録だけ残して机へ戻す（判子のまま止まらないように・review-v10 P3）
        catch (Exception e)
        {
            Debug.LogException(e);
        }
        finally
        {
            SharedCommitPending = false;
            SharedCommitDecisionId = null;
            SharedCommitPeriodId = null;
        }
        if (committed) ShowResultDesk();
        else ShowDesk();
    }

    // 断りを押印の理由の箱に出し、エラー音を鳴らす（判の演出は出さない）。
    // 序章は判断の選びを外して紙（頁送りつき）へ戻し、理由はトーストで出す。選んだままだと紙が試しの表示になり、断りが言う「費用の欄」「2 頁目」を読めない（20261118-25889b09）
    private void RefuseCommit(string refusal)
    {
        _refusalNotice = refusal;
        _referenceKind = ReferenceKind.None;
        if (_script != null)
        {
            _stagedDecision = Decision.None;
            _paperContent = PaperContent.Summary;
            ShowDesk();
            // 机の組み直しの後に出す（先に出すと組み直しで消えた）
            Toast.Show(_root, refusal);
            return;
        }
        Sfx.Play(Sfx.Cue.Deny);
        ShowDesk();
    }

    private bool ScriptAccepts(Decision decision, string note, out string refusal)
    {
        // 判の演出の前に可否を聞いて通った判断は、演出の後の確定で台本を二度呼ばない（PressSeal）
        if (_scriptPreAccepted && _scriptPreAcceptedDecision == decision)
        {
            _scriptPreAcceptedProposal = null;
            refusal = null;
            return true;
        }
        refusal = _script.Decide?.Invoke(_selected, decision, note);
        if (refusal == null) return true;
        if (refusal.Length == 0) refusal = L.T("この稟議は今は決められません");
        return false;
    }

    // 押した結果で返す（ui-policy.md「画面の文」2）。一言は関連書類の紙に重なるので、紙を閉じて出す（rv30 R1）
    // 重ね窓の暗幕と枠。枠の外の暗幕を押すと紙を閉じる（机を押したときと同じ）
    private void AddReadingFrame()
    {
        var scrim = Box("hq__reading-scrim");
        Scrim.Apply(scrim, DismissDeskPaper);
        _view.Add(scrim);
        // 枠は押しを受け止める（窓の中の空きを押して紙が閉じない）。閉じるのは × と枠の外の幕（k46・report.md 2-1）
        _view.Add(Box("hq__reading-frame"));
    }

    // 決裁欄。承認・却下・保留は枠の判を自分で押す（回覧の既読と同じ押し方・ur87 の最終確認「既読のように押印を自分で押す感じに」）。
    // 差し戻しは判を押さずに返す（「差し戻しは普通押印しない」）
    private VisualElement BuildSealBox()
    {
        var box = Box("hq__seal-box");
        box.Add(Ignored(Text(L.T("決裁欄"), "hq__seal-heading")));
        // 差し戻しと保留は決裁ではないので判を押さない（S01:95・C05:32・ur87 の最終確認「差し戻しは普通押印しない」）
        if (_stagedDecision == Decision.Return || _stagedDecision == Decision.Hold)
        {
            box.Add(Button(CommitDecisionLabel(_stagedDecision), PressCommitDecision, "hq__seal-return hq__table-primary"));
            return box;
        }
        var target = Button(string.Empty, () => PressSeal(), "hq__seal-target");
        target.name = "hqSealTarget";
        target.Add(Ignored(Box("hq__seal-target-frame")));
        box.Add(target);
        // 字の色は選んだ判断のボタン（hq__decision--approve・--reject）と同じ（20261125-00170de6 の答え「色」）
        box.Add(Ignored(Text(CommitDecisionLabel(_stagedDecision), "hq__seal-label " + (_stagedDecision == Decision.Reject ? "hq__seal-label--reject" : "hq__seal-label--approve"))));
        box.Add(Ignored(Text(L.T("枠を押して押印"), "hq__seal-hint")));
        return box;
    }

    // 序章: 判の演出の前に台本が通した稟議と判断（確定でもう一度聞かない）。演出が途中で外れても、同じ稟議と判断でなければ使わない
    private Proposal _scriptPreAcceptedProposal;
    private Decision _scriptPreAcceptedDecision;
    private bool _scriptPreAccepted => _scriptPreAcceptedProposal != null && _scriptPreAcceptedProposal == _selected && _scriptPreAcceptedDecision == _stagedDecision;

    private void PressSeal()
    {
        if (_selfStamping || SharedCommitPending) return;
        var target = _view.Q<VisualElement>("hqSealTarget");
        if (!CanCommitStagedDecision() || target == null)
        {
            PressCommitDecision();
            return;
        }
        var decision = _stagedDecision;
        var proposal = _selected;
        // 序章は判の演出の前に台本へ可否を聞く。断られたら判を出さずにエラー音と理由だけにする（押せてから消えるのは変・20261118-25889b09）
        if (_script != null && !_scriptPreAccepted)
        {
            if (!ScriptAccepts(decision, _decisionNote, out var refusal))
            {
                RefuseCommit(refusal);
                return;
            }
            _scriptPreAcceptedProposal = proposal;
            _scriptPreAcceptedDecision = decision;
        }
        _selfStamping = true;
        var seal = BuildReceiptStamp(DecisionLabel(decision));
        seal.AddToClassList("hq__seal-stamp");
        target.Add(seal);
        // 判が途中で画面から外れると動きの終わりが来ないので、外れたときと 2 秒後にも押せる状態へ戻す（BeginAnimating と同じ理由）
        seal.RegisterCallback<DetachFromPanelEvent>(_ => _selfStamping = false);
        _root.schedule.Execute(() => _selfStamping = false).StartingIn(2000);
        var fall = Parts.StampFall(seal);
        fall.OnCompleted(() =>
        {
            Parts.ClearStampMotion(seal);
            // 自分で押す普段の道にも押印の手応え（止めと、受けた決裁欄ごとの揺れ）を入れる（20261208-e75ac1d7 の k8）
            var slip = target.parent;
            Parts.StampImpact(seal, slip).OnCompleted(() =>
            {
                Parts.ClearPaperMotion(slip);
                _selfStamping = false;
                if (_selected != proposal || _stagedDecision != decision || seal.panel == null) return;
                _selfStamped = true;
                PressCommitDecision();
                _selfStamped = false;
            });
        });
    }

    private void PressCommitDecision()
    {
        if (CanCommitStagedDecision())
        {
            CommitStagedDecision();
            return;
        }
        // 選ばずに押したら断りの一言とエラー音（ユーザーの指示 20261121-f0c011c2「エラー系のメッセージを出した場合はエラー音」）
        Sfx.Play(Sfx.Cue.Deny);
        _commitNeedsChoice = true;
        _referenceKind = ReferenceKind.None;
        ShowDesk();
    }

    // 押印の成功の後、判断控え・実施状況へ直接差し替える。状態と金額は確定済みで、判子の 0.30 秒は見た目だけ（V9B 決定 4）
    private void ShowResultDesk()
    {
        _filingResult = true;
        ShowDesk();
        var proposal = _selected;
        var decision = _resultDecision;
        // 序章: 台本が決裁の後に議長の行を持つなら、判子が落ち着いてから話させる（場面 4 の上場の準備・判断票 20261118-7688a166）
        var chairLines = _script?.ChairLinesAfter?.Invoke(proposal, decision);
        if (chairLines != null) _root.schedule.Execute(() => PlayChairLines(chairLines, null)).StartingIn(900);
        var stamp = _view.Q<VisualElement>("hqReceiptStamp");
        if (stamp == null)
        {
            if (PresenterScenes && _script == null) StartResultPresenter(proposal, decision, _presenterReasons);
            if (ReturnSceneWanted(proposal, decision)) BeginReturnScene(proposal, _presenterReasons);
            return;
        }
        if (_selfStamped)
        {
            _selfStamped = false;
            FinishStamp(stamp, null, proposal, decision);
            return;
        }
        // 決裁の印は回覧の既読と同じ判子の動き（落ちて揺れる・Parts.StampFall と StampShake・タスク 3e7049ee）。
        // 動きは組み直した机が一度描かれてから始める（組み直しと同じフレームで 0.2 秒の動きが済み、スマホでは判子が出た後しか見えなかった・ur87 の最終確認「承認の押印が変わってない」）
        stamp.style.opacity = 0f;
        stamp.schedule.Execute(() =>
        {
            if (stamp.panel == null || _selected != proposal || !_filingResult || _resultDecision != decision) return;
            var fall = Parts.StampFall(stamp);
            _stampAnimation = fall;
            fall.OnCompleted(() =>
            {
                if (_stampAnimation != fall) { Parts.ClearStampMotion(stamp); FinishStamp(stamp, fall, proposal, decision); return; }
                Parts.ClearStampMotion(stamp);
                var paper = stamp.parent;
                var shake = Parts.StampImpact(stamp, paper);
                _stampAnimation = shake;
                shake.OnCompleted(() => { Parts.ClearPaperMotion(paper); FinishStamp(stamp, shake, proposal, decision); });
            });
        }).StartingIn(StampDelayMilliseconds);
    }

    private void FinishStamp(VisualElement stamp, IValueAnimation animation, Proposal proposal, Decision decision)
    {
        {
            // 組み直し（StopStampAnimation）でも完了の口が呼ばれる。止めた動きでは起案者の場面を始めない
            var finished = _stampAnimation == animation;
            if (finished) _stampAnimation = null;
            Parts.ClearStampMotion(stamp);
            Parts.ClearPaperMotion(stamp?.parent);
            if (PresenterScenes && _script == null && _selected == proposal && _resultDecision == decision) StartResultPresenter(proposal, decision, _presenterReasons);
            if (finished && _selected == proposal && _resultDecision == decision && ReturnSceneWanted(proposal, decision)) BeginReturnScene(proposal, _presenterReasons);
        }
    }

    private void StartResultPresenter(Proposal proposal, Decision decision, IReadOnlyList<string> reasons)
    {
        var request = SpeechRequest(proposal, reasons);
        var scene = BuildPresenterScene(L.T("社長｜朝倉 透"), RingiSpeech.President(ToSpeechJudgment(decision), request).Text, true);
        BeginPresenter(scene, () =>
        {
            if (!_presenterReplyShown)
            {
                ShowPresenterReply(scene, proposal, decision, reasons);
                return;
            }
            EndPresenter();
        });
        // BeginPresenter が EndPresenter で対象を消すため、場面を始めた後に入れる
        _presenterProposal = proposal;
        _presenterReplyShown = false;
        _presenterReply = _root.schedule.Execute(() =>
        {
            if (_presenter == null || _presenterProposal != proposal || SharedPeriodClosed) return;
            ShowPresenterReply(scene, proposal, decision, reasons);
        }).StartingIn(600);
    }

    private void ShowPresenterReply(VisualElement scene, Proposal proposal, Decision decision, IReadOnlyList<string> reasons)
    {
        if (_presenterReplyShown || _presenter == null || _presenterProposal != proposal) return;
        _presenterReply?.Pause();
        _presenterReply = null;
        _presenterReplyShown = true;
        var speaker = L.F("起案者｜{0}", proposal.Proposer);
        AddPresenterSketch(scene, proposal, besideSpeech: true);
        var tag = Parts.MakeTag(speaker, Parts.TagTone.Gold);
        tag.AddToClassList("ringi-presenter__reply-tag");
        scene.Add(tag);
        scene.Add(Parts.MakeBubble(null, RingiSpeech.Reply(ToSpeechJudgment(decision), SpeechRequest(proposal, reasons)).Text));
    }

    private static RingiSpeech.Judgment ToSpeechJudgment(Decision decision) => decision switch
    {
        Decision.Approve => RingiSpeech.Judgment.Approve,
        Decision.Conditional => RingiSpeech.Judgment.Approve,
        Decision.Return => RingiSpeech.Judgment.Return,
        Decision.Reject => RingiSpeech.Judgment.Reject,
        _ => RingiSpeech.Judgment.Hold,
    };

    private void StopStampAnimation()
    {
        var animation = _stampAnimation;
        _stampAnimation = null;
        animation?.Stop();
    }

    private bool CanCommitStagedDecision()
    {
        if (_stagedDecision == Decision.None || !CanChoose(_stagedDecision)) return false;
        if (_stagedDecision == Decision.Conditional) return _conditionIndex >= 0 && _conditionIndex < ProposalBridge.ConditionOptions(_selected).Count && ProposalBridge.ConditionOptions(_selected)[_conditionIndex].Available;
        if (_stagedDecision != Decision.Return) return true;
        var card = CurrentReturnCards().Find(c => c.Label == _decisionNote);
        return card != null && card.Available;
    }

    // 保留の字は、政権待ちの印のある案（読んでいる案）だけ「選挙後に回す」（PL-14）
    private string DecisionLabel(Decision decision)
    {
        return decision switch
        {
            Decision.Approve => L.T("承認"),
            Decision.Conditional => L.T("条件付き承認"),
            Decision.Return => L.T("差し戻し"),
            Decision.Reject => L.T("却下"),
            Decision.Hold => _selected != null && _selected.CanWaitElection ? L.T("選挙後に回す") : IsTermEnd ? L.T("保留") : L.T("翌四半期まで保留"),
            _ => string.Empty
        };
    }

    // 判断記録の札の字。保留は期末かどうかで変わる DecisionLabel によらず「保留」と書く（記録の字は今の期の状態で変わらない）
    private string RecordedDecisionLabel(Decision decision) => decision == Decision.Hold ? L.T("保留") : DecisionLabel(decision);

    private string CommitDecisionLabel(Decision decision)
    {
        return decision switch
        {
            Decision.Approve => L.T("承認を押印"),
            Decision.Conditional => L.T("条件付き承認を押印"),
            Decision.Return => L.T("差し戻す"),
            Decision.Reject => L.T("却下を押印"),
            Decision.Hold => _selected != null && _selected.CanWaitElection ? L.T("選挙後に回す") : IsTermEnd ? L.T("保留にする") : L.T("翌四半期まで保留にする"),
            _ => string.Empty
        };
    }

    private void Complete(float reserved, float capacity)
    {
        _selected.Completed = true;
        _state.Reserved = reserved;
        _state.Capacity = capacity;
    }

    private List<Proposal> PendingProposals()
    {
        var result = new List<Proposal>();
        foreach (var proposal in _proposals)
            if (!proposal.Completed) result.Add(proposal);
        return result;
    }

    private int UnhandledProposalCount() => PendingProposals().Count;

    private void RefreshCash()
    {
        if (_header == null) return;
        AppHeader.SetCash(_header, AppHeader.CashText());
    }

    // 動きの間は開く・頁送りを止める（_animating）。動きの終わり（OnCompleted）は、動いている要素が途中で画面から外れる（机の組み直し）と来ないので、
    // 外れたときと、動きの長さを過ぎたときにも戻す。戻さないと _animating が立ったままになり、紙が開かずボタンが明滅するだけになった（最終確認 20261117-08de1504 の k18）
    private void BeginAnimating(VisualElement element, int milliseconds)
    {
        _animating = true;
        element.RegisterCallback<DetachFromPanelEvent>(_ => _animating = false);
        _root.schedule.Execute(() => _animating = false).StartingIn(milliseconds + 200);
    }

    private void BeginPaperPlacement(VisualElement paper)
    {
        BeginAnimating(paper, PaperPlaceMilliseconds);
        PlacePaper(paper, 1f, 0f);
        paper.experimental.animation.Start(0f, 1f, PaperPlaceMilliseconds, (element, t) => PlacePaper(element, 1f - t, t)).OnCompleted(() =>
        {
            ClearTurn(paper);
            _animating = false;
        });
    }

    private static void PlacePaper(VisualElement paper, float offset, float opacity)
    {
        paper.style.translate = new Translate(-64f * offset, 10f * offset);
        paper.style.rotate = new Rotate(-2f * offset);
        paper.style.opacity = opacity;
    }

    private static void ClearTurn(VisualElement paper)
    {
        paper.style.translate = StyleKeyword.Null;
        paper.style.rotate = StyleKeyword.Null;
        paper.style.opacity = StyleKeyword.Null;
    }

    private static void ClearTranslate(VisualElement element)
    {
        element.style.translate = StyleKeyword.Null;
    }

    // 始まりの演出（IntroMovie）は本社を暗転の間に組み、座り終わるまで部品を隠して待たせる（人の指示 20261205-b6cb1b10「社長室を開く準備ができてないのに、座る演出は出さないで」）
    public static bool HoldEntry;
    private static HqProposalView _heldEntry;
    public static bool EntryHeld => _heldEntry != null;
    // 部品が四方から出る秒数。全部を同じ秒数で動かし、遠い部品ほど速く動いて同時に出終わる（人の指示 20261205-b6cb1b10）
    public const float SlideSeconds = 0.32f;
    // 始まりの演出から出すときだけ 0.5 秒長く、薄くせずにすべり込ませる（フェードに見えた・人の最終確認 20261206-a26a7bc6）
    public const float IntroSlideSeconds = SlideSeconds + 0.5f;

    private List<string> _warmAfterEntry;

    private void WarmRoomPeople(List<string> people)
    {
        FaceArt.WarmPlates(_root, people);
        FaceArt.WarmUse(_root, FaceArt.Use.Bust);
    }

    public static void ReleaseEntry()
    {
        HoldEntry = false;
        var held = _heldEntry;
        _heldEntry = null;
        held?.SlideIn(IntroSlideSeconds);
    }

    private IEnumerable<VisualElement> EntryLayers()
    {
        if (_header != null) yield return _header;
        yield return _view;
        yield return _footer;
        yield return _nameTag;
        yield return _dismissalSpeech;
    }

    // 上の帯（行き先と画面の札の 2 段）は上・回覧と秘書を呼ぶは右・下の帯は下・未決箱は左・表紙の紙（「…の稟議を開く」）は下から、画面の外から濃いまま出す。ほかは薄く出す
    private void SlideIn(float seconds) => Slide(seconds, true, null);

    // 本社の上に場面（社員や来客が入ってくる部屋の場面など）を重ねる間は、部品を同じ向きへすべり出させて隠し、終わったら同じ秒数ですべり込ませる（人の最終確認 20261206-a26a7bc6）
    private static HqProposalView _live;
    private static HqProposalView Live => _live != null && !_live._closing && _live._root.panel != null ? _live : null;

    public static void SlideOutLive(Action done)
    {
        var live = Live;
        if (live == null) done?.Invoke();
        else live.Slide(SlideSeconds, false, done);
    }

    // 場面が閉じる前に部品を隠しておき（幕が晴れたときに部品が出たまま見えないように）、幕が晴れたらすべり込ませる
    public static object HideLive()
    {
        var live = Live;
        if (live != null) foreach (var layer in live.EntryLayers()) layer.style.opacity = 0f;
        return live;
    }

    // 隠した本社がまだ同じ画面のときだけすべり込ませる（場面の後に別の画面へ移ったら、その画面の入り方に任せる）
    public static void SlideInLive(object hidden)
    {
        if (hidden != null && ReferenceEquals(hidden, Live)) Live.Slide(SlideSeconds, true, null);
    }

    private void Slide(float seconds, bool inward, Action done)
    {
        if (_closing || _root.panel == null) { done?.Invoke(); return; }
        var parts = new List<(VisualElement Part, Vector2 From)>();
        var fades = new List<VisualElement>();
        var area = _root.worldBound;
        Vector2 Off(VisualElement e, int side)
        {
            var b = e.worldBound;
            switch (side)
            {
                case 0: return new Vector2(0f, area.yMin - b.yMax);
                case 1: return new Vector2(area.xMax - b.xMin, 0f);
                case 2: return new Vector2(0f, area.yMax - b.yMin);
                default: return new Vector2(area.xMin - b.xMax, 0f);
            }
        }
        if (_header != null) parts.Add((_header, Off(_header, 0)));
        parts.Add((_footer, Off(_footer, 2)));
        foreach (var e in _view.Children())
        {
            if (e.ClassListContains("hq__tray")) parts.Add((e, Off(e, 3)));
            else if (e.ClassListContains("hq__circ-tray") || e.ClassListContains("hq__secretary-call")) parts.Add((e, Off(e, 1)));
            else if (e.ClassListContains("hq__empty-paper")) parts.Add((e, Off(e, 2)));
            else fades.Add(e);
        }
        void Show(float k)
        {
            foreach (var (part, from) in parts) part.style.translate = new Translate(from.x * (1f - k), from.y * (1f - k));
            foreach (var e in fades) e.style.opacity = k;
        }
        Show(inward ? 0f : 1f);
        foreach (var layer in EntryLayers()) layer.style.opacity = StyleKeyword.Null;
        var start = MotionClock.Now;
        IVisualElementScheduledItem tick = null;
        tick = _root.schedule.Execute(() =>
        {
            var t = Mathf.Clamp01((MotionClock.Now - start) / seconds);
            // 入るときは動き出しと止まりをゆるめ、途中の動きを見せる（速く出て止まる形は最初の 1/4 で大半が入り、すべり込みに見えなかった・Sol の検収 a26）。出るときはゆっくり動き出して速く抜ける
            Show(inward ? Mathf.SmoothStep(0f, 1f, t) : 1f - t * t * t);
            if (t < 1f) return;
            tick.Pause();
            if (!inward) foreach (var layer in EntryLayers()) layer.style.opacity = 0f;
            foreach (var (part, _) in parts) part.style.translate = StyleKeyword.Null;
            foreach (var e in fades) e.style.opacity = StyleKeyword.Null;
            if (inward && _warmAfterEntry != null) { WarmRoomPeople(_warmAfterEntry); _warmAfterEntry = null; }
            done?.Invoke();
        }).Every(16);
    }

    private void BeginEntry()
    {
        if (_closing) return;
        if (HoldEntry)
        {
            _heldEntry = this;
            foreach (var layer in EntryLayers()) layer.style.opacity = 0f;
            return;
        }
        _root.style.opacity = 0f;
        _root.style.translate = new Translate(0f, -20f);
        _root.experimental.animation.Start(0f, 1f, ScreenMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, -20f * (1f - t));
        }).OnCompleted(() => ClearTurn(_root));
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.AddToClassList("hq__label");
        AddClasses(label, classNames);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, classNames);
        if (classNames != "hq__desk" && !classNames.Contains("-close"))
            button.AddToClassList("hq__control");
        return button;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' ', StringSplitOptions.RemoveEmptyEntries)) element.AddToClassList(className);
    }
}

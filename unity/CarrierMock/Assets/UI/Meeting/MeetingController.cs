using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class MeetingController : MonoBehaviour
{
    public static string PendingMapTopic;
    // 社内で「会議に上げる」を押した声（1 回の会議に 1 件・ui-policy の 95c96295）。形は 番号|階|部署|名前|役目|声|部長（部長がいない階は空）|Core の声の Id
    public static string PendingVoiceTopic;
    // 新聞の 1 面で声の扱いを知らせる（ui-policy の 95c96295）
    public static string DecidedVoiceTopic;
    // 確定した会議の声の答え（0＝重みを回した・1＝回さなかった）。新聞の 1 面で声の扱いを知らせる（ui-policy の 95c96295）
    public static int DecidedVoiceChoice = -1;
    private const int DetailSwapMilliseconds = 200;
    private readonly Policy[] _policies =
    {
        new(() => L.T("利益率"), () => L.T("利益率を高める"), NationScope, 3),
        new(() => L.T("シェア"), () => L.T("シェアを取る"), NationScope, 0),
        new(() => L.T("通信品質"), () => L.T("通信品質を上げる"), NationScope, 2),
        new(() => L.T("コスト削減"), () => L.T("コストを削る"), NationScope, 0),
        new(() => L.T("育成"), () => L.T("人を育てる"), NationScope, 0),
        new(() => L.T("顧客不満の解消"), () => L.T("顧客の不満を減らす"), NationScope, 0)
    };
    private readonly Person[] _people =
    {
        new("takase", () => L.T("方針に沿う案を"), () => L.T("出します")),
        new("nishimura", () => L.T("品質向上は"), () => L.T("回収が遅れます")),
        new("miyamoto", () => L.T("販売を支える"), () => L.T("研修も進めます")),
        new("kobayashi", () => L.T("利益と回収を"), () => L.T("確かめます")),
        new("tanabe", () => L.T("稼働と研修の"), () => L.T("実情を調べます")),
        new("hara", () => L.T("お客様の不満を"), () => L.T("減らします"))
    };

    private VisualElement _root;
    private VisualElement _meetingPage;
    private ScrollView _policyCards;
    private int _paperAgenda = -1;
    private bool _paperRevising;
    // 中身の高さ（px）。-1 は流れで組んだ中身（確認の紙）なので高さを自動にする
    private float _paperContentHeight;
    private VisualElement _agendaFirst;
    private VisualElement _agendaSecond;
    private VisualElement _agendaThird;
    private VisualElement _agendaVoice;
    private VisualElement _agendaConfirm;
    private Label _agendaFirstStatus;
    private Label _agendaSecondStatus;
    private Label _agendaThirdStatus;
    private Label _agendaVoiceStatus;
    private Label _agendaConfirmStatus;
    private VisualElement _side;
    private VisualElement _sideClip;
    private VisualElement _sideContent;
    private int _sideAgendaIndex = -1;
    private VisualElement _remainingBadge;
    private Label _remaining;
    private Button _confirmButton;
    private Button _secondaryButton;
    private Button _policyRuleHelp;
    private Label _footerReason;
    private VisualElement _presidentLine;
    // 序章の案内の一言（今の一手）。序章の入力のときだけ社長の欄に出す（本編は使わない）
    private string _prologueMeetingLine;
    private MotionFlag _policyTransition;
    private MotionFlag _sideTransition;
    private bool _confirmed;
    private NewspaperView _newspaper;
    private HqProposalView _hq;
    private OfficeView _office;
    private MapView _map;
    private RulesView _rules;
    private HrInfoView _hrInfo;
    private InfoView _info;
    private MotionFlag _newspaperOpening;
    private int _agendaIndex;
    private int _planChoice;
    // 議題の最大数（方針・年度計画・地図・声）
    private readonly bool[] _reviseAgenda = new bool[4];
    private List<int> _revisionQueue;
    private int _revisionPosition;
    private string _meetingTopic;
    private string _voiceTopic;

    private sealed class Policy
    {
        private readonly Func<string> _shortName;
        private readonly Func<string> _name;
        // 画面の字は引くときの言語で（MeetingController は表を読み終える前に作られるので、作るときに引くと日本語で凍る）
        public string ShortName => _shortName();
        public string Name => _name();
        public string Scope;
        public int Count;
        // 開いたときの重み（進行役の案）。期が変わるとここへ戻す
        public readonly int InitialCount;

        public Policy(Func<string> shortName, Func<string> name, string scope, int count)
        {
            _shortName = shortName;
            _name = name;
            Scope = scope;
            Count = count;
            InitialCount = count;
        }
    }

    private sealed class Person
    {
        public readonly string Key;
        private readonly Func<string> _firstLine;
        public string FirstLine => _firstLine();
        private readonly Func<string> _secondLine;
        public string SecondLine => _secondLine();

        public Person(string key, Func<string> firstLine, Func<string> secondLine)
        {
            Key = key;
            _firstLine = firstLine;
            _secondLine = secondLine;
        }
    }

    // 経営会議の入力元。画面を組む前に 1 つ選ぶ（本編は GameRun と静的な記録の値を写し、序章は序章の値を写す）。
    // Topic は開いたときの地図の議題。Commit は確定の重み・範囲・選んだ案（方針の札・記録は入力元だけが書く）。Next は確定の後の行き先。
    // Learning は序章の学習条件（重み・案・決め直しを一度ずつ試す）。本編では false。
    // 案内の一言の段（序章だけが受ける。文は入力元が持つ）
    public enum GuideStep { None, Policy, PolicyKeep, Plan, Topic, Summary }

    public sealed class MeetingInput
    {
        public string Topic;
        public Action<int[], string[], int> Commit;
        public Action Next;
        public bool Learning;
        public Action<GuideStep> Guide;
    }

    private void PublishGuide()
    {
        if (Source.Guide == null) return;
        Source.Guide(GuideStepNow());
    }

    private GuideStep GuideStepNow()
    {
        if (_confirmed || _revisionQueue != null) return GuideStep.None;
        if (_agendaIndex == AgendaCount) return GuideStep.Summary;
        if (_agendaIndex == 0) return _policyTouched ? GuideStep.PolicyKeep : GuideStep.Policy;
        return _agendaIndex == 1 ? GuideStep.Plan : GuideStep.Topic;
    }

    private MeetingInput _input;
    private MeetingInput Source => _input ?? MainInput();

    private MeetingInput MainInput() => new MeetingInput { Topic = PendingMapTopic, Commit = CommitMain, Next = () => OpenNewspaper(0) };

    // 本編の確定: 進行役の声の答えを記録し、重みを方針の札へ書く。静的な記録（DecidedVoice*）は本編の入力元だけが書く
    private void CommitMain(int[] counts, string[] scopes, int planChoice)
    {
        // 重みを回した声を Core の議題の声にする（次の期の起案で人事総務部が拾う確率 +25・ringi-spec §11.1）。起案（OpenPendingPeriod）より前に書く
        if (HasVoiceTopic && _voiceTopicChoice == 0 && VoiceCoreId > 0) GameRun.PutVoiceOnAgenda(VoiceCoreId);
        // 議題の無い会議で前の声が新聞に残らないよう、確定のたびに上書きする
        DecidedVoiceTopic = HasVoiceTopic ? _voiceTopic : null;
        DecidedVoiceChoice = HasVoiceTopic ? _voiceTopicChoice : -1;
        // 方針の議題が無い期は札を空にする（前の期の札を残さない）
        WritePolicies(WithPlanRemedy(counts, scopes, planChoice, out var planScopes), planScopes, Array.ConvertAll(_policies, policy => policy.ShortName));
        RememberCounts(counts);
        // 札を書いてから次の期の稟議の起案を始める（札が次の期の起案に効く）。起案は結果の画面を見ている間に毎フレーム少しずつ進み、新聞を開くときに残りを済ませる
        GameRun.BeginPendingOpen();
    }

    // 年度計画の手当て（議題 1）の答えを、その方針の全国の札を重み 3（Core の Pressure が満点で読む強さ）にして起案へ渡す。
    // 会議の重みの記憶（RememberCounts）は手当てを含めない。0＝シェア（_policies[1]）・1＝通信品質（_policies[2]）・2＝札のまま
    public static int[] WithPlanRemedy(int[] counts, string[] scopes, int planChoice, out string[] outScopes)
    {
        var result = (int[])counts.Clone();
        outScopes = (string[])scopes.Clone();
        var index = planChoice == 0 ? 1 : planChoice == 1 ? 2 : -1;
        if (index < 0) return result;
        result[index] = 3;
        outScopes[index] = NationScope;
        return result;
    }

    private void OnEnable()
    {
        StartCoroutine(BuildWhenTextsReady());
    }

    // 画面の字（L）は先読みした表から同期で引く。WebGL は待って止められないので、表を読み終えてから画面を組む（20261201-d623f9db）
    private System.Collections.IEnumerator BuildWhenTextsReady()
    {
#if !UNITYROOM || EARLYACCESS
        // unityroom 版は日本語だけで表を引かない（L が原文を返す）。言語の切り替えはアーリーアクセス版から
        var init = UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation;
        if (!init.IsDone) yield return init;
        // 起動の言葉の指定（WebGL の ?lang=de・エディタ撮影の opts=lang=de）。前に選んだ言語より先に効く。起動の 1 回だけ（言語の切り替えの読み直しでは選んだ言語のまま）
        var lang = LaunchOptions.Value("lang");
#if UNITY_EDITOR
        // Editor の PlayerPrefs は作業コピーをまたいで残る。撮影・検査が前の言語で走らないよう、指定が無ければ日本語で始める
        if (string.IsNullOrEmpty(lang)) lang = "ja";
#endif
        var asked = string.IsNullOrEmpty(lang) ? null : UnityEngine.Localization.Settings.LocalizationSettings.AvailableLocales.GetLocale(lang);
        if (asked != null && !_launchLangApplied && UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale != asked)
        {
            UnityEngine.Localization.Settings.LocalizationSettings.SelectedLocale = asked;
            init = UnityEngine.Localization.Settings.LocalizationSettings.InitializationOperation;
            if (!init.IsDone) yield return init;
        }
        _launchLangApplied = true;
        L.Ready = true;
#endif
        // 場面の読み直しで部屋の物は消えている（静的に持つ _room3D だけが残る）
        if (_room3D != null && !_room3D.Alive) { _room3D = null; _room3DKey = null; }
        Build(GetComponent<UIDocument>().rootVisualElement);
        yield break;
    }

    // 画面のコードが字を書き換えた後に、やさしい言葉への置き換えを当て直す（Terms.cs）
    private void LateUpdate()
    {
        // 表を読み終えて画面を組むまで（BuildWhenTextsReady）は何もしない
        if (_root == null) return;
        Terms.Apply(_root);
        // Esc は紙を閉じる補助だけ（ui-policy.md 原則 3・ユーザー 2026-10-31）。会議の確定・画面遷移には使わない
        if (Input.GetKeyDown(KeyCode.Escape))
        {
            // 札は根の直下の最後に置かれるため、閉じる先（根の直下で最後に見える物）を選ぶ前に外す
            ScreenTag.Detach();
            PaperClose.CloseTop(_root);
        }

        ScreenTag.Refresh(_root);
    }

    private void Build(VisualElement root)
    {
        _root = root;
        HoverTint.Attach(root);
        Sfx.Attach(root);
        ModifierClicks.Attach(root);
        // ロゴと配色（F1／F3）の class を画面の根に当てる（各 USS が .theme--f1 の下で上書きする）
        Theme.Apply(root);
        var themeSheet = Resources.Load<StyleSheet>("Common/ThemeF1");
        if (themeSheet != null) root.styleSheets.Add(themeSheet);
        // 操作の間は顔の先組みを止める（FaceArt.WarmUse）
        root.RegisterCallback<PointerMoveEvent>(_ => FaceArt.NoteInput(), TrickleDown.TrickleDown);
        root.RegisterCallback<PointerDownEvent>(_ => FaceArt.NoteInput(), TrickleDown.TrickleDown);
        root.RegisterCallback<WheelEvent>(_ => FaceArt.NoteInput(), TrickleDown.TrickleDown);
        AppHeader.Navigate = NavigateTo;
        // 情報・統計を節を指定して開く（財務の節は 1）。HQ の財務の読み物から使う（AppHeader.NavigateToInfoSection）
        AppHeader.NavigateToInfoSection = section => NavigateTo("docs", section);
        AppHeader.DefaultReferenceRequested = ToggleHeaderHelp;
        // 読み込み（起動・Editor の LoadScene(0)）ごとにゲーム通しの状態を戻す。次の期へ進む入口を登録する
        GameRun.ResetAll();
        GameRun.ScreensReset = StartNextPeriodScreens;
        GameRun.GameEnded = OnGameEnded;
        GameRun.GateChoice = OpenGateChoice;
        _newspaper = null;
        _newspaperOpening = false;
        _hq = null;
        // 3D の建物・島の絵を解放してから捨てる（レビュー 4d29888e の 1）
        _office?.Dispose();
        _office = null;
        _map?.Dispose();
        _map = null;
        _rules = null;
        _policyTransition = false;
        _sideTransition = false;
        _confirmed = false;
        _agendaIndex = FirstAgendaIndex;
        _planChoice = 2;
        _paperAgenda = -1;
        root.Clear();

        var page = Box("meeting-root meeting-page");
        root.Add(page);
        _meetingPage = page;
        ScreenTag.Mark(page, 14, "経営会議");
        page.Add(BuildBackdrop());
        var workspace = Box("meeting-workspace");
        page.Add(workspace);
        BuildAgenda(workspace);
        BuildRoom(workspace);
        BuildSide(workspace);
        BuildFooter(page);
        OpenTitle();
        // 撮影の口（debugipo）: タイトルの上に上場の式典を出し、終わったらタイトルへ
        if (DebugIpo.Requested) _root.schedule.Execute(() => IpoCeremonyMovie.Play(_root, OpenTitle, !DebugIpo.Postponed)).StartingIn(500);
        if (DebugScene.Value != null) _root.schedule.Execute(() =>
        {
            if (DebugScene.Value == "press") PressConferenceMovie.Play(_root, OpenTitle);
            else HqRoomScene.Play(_root, RestSceneScript.Debug(DebugScene.Value), OpenTitle);
        }).StartingIn(500);
    }

    // 背景は実行中に演算する 3D の部屋（MeetingRoomView）。札の有無は名前のある席で決まるので、その組が変わったときだけ組み直す。組めないときは今の PNG のまま
    private static MeetingRoomView _room3D;
    private static bool _launchLangApplied;

    // タイトルの会議の場面が写す、実行中に描いた部屋の絵（ラフ画つき）。組めていなければ null
    public static Texture Room3DPicture => _room3D?.Target;
    private static string _room3DKey;
    private static bool _room3DFailed;
    private readonly List<VisualElement> _roomNameTags = new List<VisualElement>();
    private Label _facilitatorBadge;
    private VisualElement _meetingPicture;
    // 部屋の絵を背景に付けた要素（組み直したときと、要素が替わったときだけ付け直す）
    private VisualElement _shownOn;

    private VisualElement BuildBackdrop()
    {
        _meetingPicture = Art("meeting-room-3d");
        return _meetingPicture;
    }

    // 部屋を札の有無の組で組み直し（変わったときだけ）、背景をその部屋の絵にする。投げても PNG のまま会議が開く（review-gap-meeting3d.md の P2-2）
    private void SyncRoom3D()
    {
        if (_meetingPicture == null || _room3DFailed) return;
        if (_skipRoomOnce) { _roomDeferred = true; return; }
        _roomDeferred = false;
        var labels = MeetingLabels();
        // 人の板の顔は遊びの種で作る（MeetingRoomView.LoadRuntimeTexture）。序章（種 0）で組んだ部屋は焼き込みの既定の顔なので、種が変わったら組み直す。
        // 席の組だけを見ていたので、序章の後の本編の会議が既定の顔のまま残り、人事情報の顔と食い違った（58597ec2 のユーザーの指摘）
        var key = MeetingRoomBuilder.PresenceKey(labels) + "|" + GameRun.MasterSeed;
        try
        {
            var rebuilt = _room3D == null || key != _room3DKey;
            if (rebuilt)
            {
                _room3D?.Dispose();
                _room3D = null;
                _room3D = new MeetingRoomView(MeetingRoomView.LoadRuntimeTexture, MeetingRoomView.DefaultWidth, SeatLayout.Default, MeetingRoomBuilder.PersonNames, labels, true);
                _room3DKey = key;
                _room3D.ExcludeFromScene();
            }
            _room3D.EnsureRendered();
            if (rebuilt || _shownOn != _meetingPicture)
            {
                _meetingPicture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_room3D.Target));
                _shownOn = _meetingPicture;
            }
        }
        catch (Exception error)
        {
            Debug.LogError("[rt3d] 経営会議の部屋を組めない。PNG に戻す: " + error);
            _room3DFailed = true;
            _room3D?.Dispose();
            _room3D = null;
            _shownOn = null;
            _meetingPicture.style.backgroundImage = StyleKeyword.Null;
        }
    }

    // 経営会議の 6 席の名前（席の順）。序章の経営会議は名前を出さない。札の有無と字に使う
    private string[] MeetingLabels()
    {
        var keys = MeetingRoomBuilder.PersonNames;
        var labels = new string[keys.Length];
        for (var i = 0; i < keys.Length; i++) labels[i] = Source.Learning ? string.Empty : PersonRoster.NameOf(keys[i]);
        return labels;
    }

    // 起動の最初はタイトル。経営会議の頁は隠して残し、本社へ進んでも隠したままにする（NavigateTo）。
    private void OpenTitle()
    {
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
#if UNITYROOM && !NORMAL
        // unityroom 版はオープニング・序章・会社設立を出さず、社名の窓と始まりの演出から本社へ（20261202-16cf1f0a・人の答え: 案 A）
        _root.Add(new TitleView(ContinueGame, OpenIntro, OpenGallery).Root);
#else
        // 通常版（NORMAL・UNITYROOM も付く）は創業の始まりなのでオープニング・序章・設立の画面を通す（normal-edition.md の Unity の定義・N1 ①）
        // 撮影の口 debugintro: エディタで unityroom 版の始まり（社名の窓と演出）を通す
        _root.Add(new TitleView(ContinueGame, LaunchOptions.Has("debugintro") ? (Action)OpenIntro : OpenOpening, OpenGallery).Root);
#endif
        Sfx.EnterMenuMusic();
    }

    private void OpenIntro()
    {
        SceneEntry.Pick(null);
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        Sfx.EnterPlayMusic();
        IntroMovie.Play(_root, PrepareNewGameStages, GameRun.StartStageCount + FaceArt.LoadingMaxPeople, OpenNewGameHqFromIntro, OpenTitle);
    }

    private void OpenOpening()
    {
        SceneEntry.Pick(null);
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(new OpeningView(OpenPrologue).Root);
        // 人事情報の顔をオープニングから先に組んでおく（種は PlannedSeed で本番と同じ）。操作の間は組まない（FaceArt.WarmUse）。
        // ローディング（WarmLoadingStages）は、すぐ画面に出る人のうちまだ組めていない人だけを組む
        FaceArt.WarmUse(_root, FaceArt.Use.Bust);
    }

    // 序章（4 場面・飛ばせる）。終わりと飛ばすは開始の確認へ。途中で抜ける口は飛ばすだけ（rationale.md の「タイトルへ戻るのは終わりの画面だけ」）
    private void OpenPrologue()
    {
        // オープニングの間はタイトルの曲のまま。序章（1 年度の画面）からゲームの曲
        Sfx.EnterPlayMusic();
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(new PrologueView(OpenFounding, new PrologueView.MeetingPort { Show = ShowPrologueMeeting, Hide = HidePrologueMeeting, Leave = LeavePrologueMeeting, Line = SetPrologueMeetingLine, PolicyName = i => _policies[i].Name }).Root);
    }

    // 序章の経営会議（場面 6）。本編と同じ紙を、序章の入力で組み直して見せる。序章の上に重ね、閉じるのは LeavePrologueMeeting（序章の終わり・飛ばしで 1 回）
    // 序章の案内の一言を、経営会議の下の帯の社長の欄へ出す（序章の入力のときだけ）
    public void SetPrologueMeetingLine(string text)
    {
        _prologueMeetingLine = text;
        if (_presidentLine != null && Source.Learning) President.SetLine(_presidentLine, text ?? string.Empty);
    }

    public void ShowPrologueMeeting(MeetingInput input)
    {
        _input = input;
        // 序章の経営会議だけ、議題の箱を序章の年度の札の下へ下げる（Meeting.uss の meeting-page--learning）
        _meetingPage.AddToClassList("meeting-page--learning");
        ResetMeetingState();
        _meetingTopic = input.Topic;
        RebuildRestingSide();
        RebuildPolicies();
        RefreshAgenda();
        RefreshFooter();
        _meetingPage.style.display = DisplayStyle.Flex;
    }

    // 序章の経営会議の紙を隠す。入力は残す（確定の札の「次へ」が後から来ても、本編の既定へ落ちないように）
    public void HidePrologueMeeting() => _meetingPage.style.display = DisplayStyle.None;

    // 序章の経営会議を閉じる。入力と紙の状態を本編の初めの値へ戻す（本編の静的な記録には触れない）
    public void LeavePrologueMeeting()
    {
        _input = null;
        _prologueMeetingLine = null;
        _meetingPage.RemoveFromClassList("meeting-page--learning");
        // 序章で動かした範囲を本編の会議へ残さない（本編の初めの値は全国。ResetMeetingState には入れない・本編の期ごとの挙動を変えないため）
        foreach (var policy in _policies) policy.Scope = NationScope;
        ResetMeetingState();
        RebuildRestingSide();
        RebuildPolicies();
        RefreshAgenda();
        RefreshFooter();
        _meetingPage.style.display = DisplayStyle.None;
    }

    // 序章の学習条件で足りないことの一言（E・押した議題の欄）。null は足りている
    private string MissingLearning() =>
        _agendaIndex == 0 && !_policyTouched ? L.T("方針の重みを選んでください")
        : _agendaIndex == 1 && !_planTouched ? L.T("対策の案を選んでください")
        : null;

    // 説明の字は主ボタンと同じ場所に出るので、出している間は主ボタンを隠す（RefreshFooter が両方を戻す）
    private void ShowFooterReason(string reason)
    {
        Sfx.Play(Sfx.Cue.Deny);
        _confirmButton.style.display = DisplayStyle.None;
        _footerReason.text = reason;
        _footerReason.style.display = DisplayStyle.Flex;
    }

    private void OpenFounding()
    {
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(new FoundingView(OpenTitle, StartNewGame).Root);
    }

    // 続きから・ロード: 進行中の世界があればそこへ、無ければ端末の保存（AutoSave・期の始め）を読んで本社へ進む。保存も無ければ新しく始める
    private void ContinueGame()
    {
        SceneEntry.Pick(null);
        Sfx.EnterPlayMusic();
        if (GameRun.World == null && AutoSave.Exists)
        {
            CloseAllScreens();
            _meetingPage.style.display = DisplayStyle.None;
            _continueFailed = false;
            LoadingCurtain.Run(_root, ContinueTitle, ContinueStages(), 1 + FaceArt.LoadingMaxPeople + 1, () =>
            {
                if (!_continueFailed) return;
                // 読めなかった保存は AutoSave が捨てたので、戻ったタイトルに続きからは出ない。新しく始めるは社名の窓から通す
                OpenTitle();
                Toast.Show(_root, ContinueFailedText);
            });
            return;
        }
        GameRun.EnsureStarted();
        NavigateTo("hq");
    }

    private const string ContinueTitle = "続きから始めます";
    private const string ContinueFailedText = "保存した対局を読めませんでした。新しく始めてください";
    private bool _continueFailed;
    private const string StageLoadSave = "保存した期を読んでいます";

    // 保存を読み、すぐ画面に出る人の顔を組んでから本社を開く。読めなければ（保存は AutoSave が捨てる）幕の後にタイトルへ戻して知らせる
    private IEnumerable<string> ContinueStages()
    {
        yield return StageLoadSave;
        if (!AutoSave.TryLoad())
        {
            _continueFailed = true;
            yield break;
        }
        foreach (var stage in FaceArt.WarmLoadingStages(SoonShownPeople())) yield return stage;
        yield return StageOpenHq;
        OpenNewGameHq();
    }

    // この会社で始める: 世界を作り直して本社へ進む。種は URL の seed か新しい乱数
    // 始めるまでが長く固まったと思われた（20261121-eaea139a）ので、待ち画面の段に分けて進める（LoadingCurtain）
    private void StartNewGame()
    {
        LoadingCurtain.Run(_root, L.F("{0}年度を始めます", GameRun.StartingYear), StartNewGameStages(),
            GameRun.StartStageCount + FaceArt.LoadingMaxPeople + 1, null);
    }

    private IEnumerable<string> StartNewGameStages()
    {
        foreach (var stage in PrepareNewGameStages()) yield return stage;
        yield return StageOpenHq;
        OpenNewGameHq();
    }

    private const string StageOpenHq = "本社を開いています";

    // 始めてすぐ画面に出る人の順（判断 20261123-a3c16106 の問 1）: 1 期目に起案された稟議の起案者（机の稟議の顔）→ 秘書 → 人事情報の取締役会・経営会議の頁の人（HrInfoView の BuildBoard・BuildMeeting）
    private static readonly string[] SoonShownOfficers = { SecretaryTalk.SecretaryKey, "aihara", "miyamoto", "tanabe", "hara" };

    private static List<string> SoonShownPeople()
    {
        var keys = new List<string>();
        var world = GameRun.World;
        if (world != null)
            foreach (var p in world.Governance.Proposals)
                if (p.DraftedTick.Value == world.Tick.Value)
                {
                    var key = PersonRoster.KeyOfOfficer(p.DrafterOfficerId);
                    if (key != null && !keys.Contains(key)) keys.Add(key);
                }
        foreach (var key in SoonShownOfficers)
            if (!keys.Contains(key)) keys.Add(key);
        return keys;
    }

    // 対局を作り、すぐ出る人の顔を組む（始まりの演出の裏でも回す・IntroMovie）。本社を開くのは OpenNewGameHq
    private IEnumerable<string> PrepareNewGameStages()
    {
        GameRun.ResetAll();
        foreach (var stage in GameRun.StartNewStages(GameRun.Start.ForTitle(GameRun.SeedFromLaunch()))) yield return stage;
        foreach (var stage in FaceArt.WarmLoadingStages(SoonShownPeople())) yield return stage;
        // 秘書の立ち姿は「秘書を呼ぶ」を初めて押したときに合成して、出るまで止まって見えた（人の最終確認 20261206-a26a7bc6）。読み込みの間に組んでおく
        foreach (var stage in FaceArt.WarmStandingStage(SecretaryTalk.SecretaryKey)) yield return stage;
    }

    // 始まりの演出から本社へ: 本社に見えない会議室（新しい種の 6 人の板と部屋・エディタで約 12 秒）は暗転の間に組まず、机で手が止まった間か会議を開くときに組む
    // （暗転の Loading がエディタで約 14 秒になった・20261206-c383b84a）
    private bool _skipRoomOnce;
    private bool _roomDeferred;

    private void OpenNewGameHqFromIntro()
    {
        _skipRoomOnce = true;
        try { OpenNewGameHq(); }
        finally { _skipRoomOnce = false; }
        IVisualElementScheduledItem item = null;
        item = _root.schedule.Execute(() =>
        {
            if (!_roomDeferred) { item.Pause(); return; }
            if (_hq == null || _hq.Root.parent == null || HqProposalView.HoldEntry || !FaceArt.Idle) return;
            foreach (var key in MeetingRoomBuilder.PersonNames) if (FaceArt.HasPlate(key) && !FaceArt.PlateReady(key)) return;
            SyncRoom3D();
        }).Every(1000);
    }

    private void OpenNewGameHq()
    {
        // 前の対局の会議の重みを次の対局の既定にしない（同じ種で始め直すと期の番号も合ってしまう・rev-v28e の P2-4）
        _lastCounts = null;
        // 事務室・地図は組んだ時の期の見出しと拠点名を持つ。タイトルから始め直すと Build を通らないので、ここで捨てる（StartNextPeriodScreens と同じ）
        // 3D の建物・島の絵を解放してから捨てる（レビュー 4d29888e の 1）
        _office?.Dispose();
        _office = null;
        _map?.Dispose();
        _map = null;
        // 会議は Build のとき（期の設定の前）の議題の位置を引きずるので、期の始めと同じ順に組み直す（StartNextPeriodScreens と同じ）
        ResetMeetingState();
        RebuildRestingSide();
        RebuildPolicies();
        RefreshAgenda();
        RefreshFooter();
        NavigateTo("hq");
    }

    // 期が変わるときに戻す（会議の議題の持ち越し・委任した声・確定した声）。GameRun.BeginPeriod からだけ呼ぶ
    public static void ResetForPeriod()
    {
        PendingMapTopic = null;
        PendingVoiceTopic = null;
        DecidedVoiceTopic = null;
        DecidedVoiceChoice = -1;
    }

    // 右の紙の「N年度の結果」の塊の有る無し（判定済みの年度）は組んだときの世界で決まる。起動のときは世界が無いので、ゲームを始めた・期が替わったときに組み直す
    private void RebuildRestingSide()
    {
        if (_side == null) return;
        _sideContent?.RemoveFromHierarchy();
        _sideContent = BuildRestingSide();
        _side.Add(_sideContent);
        _sideClip.BringToFront();
    }

    // 次の期の本社を開く。使い回す部屋（事務室・地図・流通）は開き直すため参照を捨て、画面は本社へ進む（NavigateTo が旧い画面を閉じる）
    private void StartNextPeriodScreens()
    {
        // 閉じた期の出来事を、期の切り替えの暗転の続きで流してから本社を開く
        var scenes = Application.isPlaying ? RestSceneScript.AfterPeriod() : null;
        // 期の幕が四半期の数字を送り終えて止まるまで待ってから、黒から場面に入る（すぐ重ねると幕の「N年度 第M四半期」が隠れる・review.md の返し 1）
        if (scenes != null && scenes.Count > 0)
            _root.schedule.Execute(() => RestSceneScript.PlayAll(_root, scenes, 0, StartNextPeriodScreensNow))
                .StartingIn((long)((PeriodTransition.RollDelaySeconds + PeriodTransition.RollSeconds + PeriodTransition.HoldSeconds) * 1000f));
        else StartNextPeriodScreensNow();
    }

    private void StartNextPeriodScreensNow()
    {
        // 3D の建物・島の絵を解放してから捨てる（レビュー 4d29888e の 1）
        _office?.Dispose();
        _office = null;
        _map?.Dispose();
        _map = null;
        // 会議は期ごとに初めから（確定・重み・議題の順を戻す）。前の期の確定が次の期の会議に残らないよう、組み直した紙を見せる
        ResetMeetingState();
        RebuildRestingSide();
        RebuildPolicies();
        RefreshAgenda();
        RefreshFooter();
        NavigateTo("hq");
    }

    // 会議の状態のうち期ごとに戻す物（確定・議題の位置・改定の選び・声・重み）。重みは開いたときの値に戻す
    private void ResetMeetingState()
    {
        _confirmed = false;
        _agendaIndex = FirstAgendaIndex;
        _planChoice = 2;
        _paperAgenda = -1;
        _policyTransition = false;
        _sideTransition = false;
        _revisionQueue = null;
        _revisionPosition = 0;
        Array.Clear(_reviseAgenda, 0, _reviseAgenda.Length);
        _meetingTopic = null;
        _voiceTopic = null;
        _policyTouched = false;
        _planTouched = false;
        _revisionTouched = false;
        _voiceTopicChoice = -1;
        _voiceDonor = -1;
        _voiceDonorFrom = 0;
        _voiceAnswerAsked = false;
        foreach (var policy in _policies) policy.Count = policy.InitialCount;
    }

    // 終わり（GameRun.GameEnded）。解職は社長室を去る（一択の敗北）→ 最終業績録 → タイトルへ（GS §4.2・H10）。短縮の勝ち・準備未了は、取締役会の「業績録へ」が閉じたときに来て、三択は通さず最終業績録へ
    private void OnGameEnded()
    {
        // 解職は、採決の最後の暗転の続きで久世が社長室に来て告げ、去ってから敗北の三択へ（C1・RestSceneScript.Leave）
        if (GameRun.EndedBy == GameRun.EndKind.Dismissed) HqRoomScene.Play(_root, RestSceneScript.Leave(GameRun.LabelOf(GameRun.EndPeriodNumber)), OpenLeaveAfterDismissal, true);
        // 勝ちは上場の式典（特別決議 → 式典 → クリアの言葉）を挟んでから最終業績録へ（判断の紙 fed6d009 の案 A）
        // 17〜40 期の途中で本当に上場した終わり（Listed）も同じ式典を流す（字幕だけ時制を変える・IpoCeremonyMovie）
        else if ((GameRun.EndedBy == GameRun.EndKind.TermWon || GameRun.EndedBy == GameRun.EndKind.Listed) && Application.isPlaying) IpoCeremonyMovie.Play(_root, OpenEnding);
        // 準備の途中は、水野が上場の見送りを告げ、株価を流すチッカーと最後の 2 行を挟む（タスク 20261119-e767ea10 の k17・k20）
        // 最長枠の末の準備未了も 16 期と同じくチッカーを挟む（台詞と最後の文は最長枠の物）
        else if (GameRun.EndedBy == GameRun.EndKind.TermUnfinished && Application.isPlaying) IpoCeremonyMovie.Play(_root, OpenEnding, false);
        else OpenEnding();
    }

    // 期 16 の関所（取締役会の「業績録へ」）。ここで終えるか、最長枠の期 40 まで続けるかを選ぶ。窓の外・×は閉じるだけ（取締役会に戻る）
    private void OpenGateChoice()
    {
        if (_root.Q("gateChoiceWindow") != null) return;
        var window = Parts.MakeWindow(L.F("{0}を終えて", GameRun.YearLabelOf(GameRun.ShortTermPeriods)), () => CloseGateChoice(), Parts.WindowWidth.Narrow, Parts.ScrimSpan.Full);
        window.Overlay.name = "gateChoiceWindow";
        if (GameRun.GateCanEnd)
        {
            window.Body.Add(GateText(L.F("ここで終えると、結果は「{0}」です。", GameRun.GateOutcomeWord)));
#if UNITYROOM
            // 上場までの年数のランキングは上場した対局だけ（20261201-b4028d37・ユーザーの決め「続けるかどうかのとこで明記する」）
            window.Body.Add(GateText("ここで終えると、上場までの年数のランキングには載りません。全国シェアのランキングには載ります。"));
#endif
        }
        // 期の呼び方は上の帯と同じ「N年度 第M四半期」（期の番号だけのボタンが帯の年度と食い違って読めた・Terra の検収 A-01）。
        // 続けると何が替わるか（年度計画→中期経営計画・3 年目の値で判定）を選ぶ前に書く（同 A-02・goal-system.md §1.4）
        window.Body.Add(GateText(L.F("続けると、{0}から中期経営計画（以下、中計）で評価します。上場の期限は{1}末です。", GameRun.YearLabelOf(GameRun.ShortTermPeriods + 1), GameRun.YearLabelOf(GameRun.UnityroomMaxPeriods))));
        // 続けた後の目標の値を選ぶ前に見せる（何を目指すかが分からないまま選ばせない・検収 2 回目 A-02・20261123-bcd05bb0 k5）。
        // 関所では期 16 を閉じた世界（PendingWorld）に中計の目標がもう決まっている（AnnualReview.SetPlan）
        var midterm = GameRun.PendingWorld == null ? null : CoreLoop.PlanOf(GameRun.PendingWorld);
        if (midterm != null && midterm.IsMidterm)
        {
            // 金額の途中で行が折れないよう、柱ごとに 1 行にする
            var goals = AppHeader.PillarsOf(midterm.Pillars, midterm.PillarCount);
            if (goals.Count > 0)
            {
                var year = GameRun.YearLabelOf(GameRun.ShortTermPeriods + midterm.QuartersToJudgment);
                window.Body.Add(GateText(L.F("中計の目標（{0}の実績で判定）", year), true));
                foreach (var goal in goals) window.Body.Add(GateText(L.F("・{0} {1}", goal.Name, goal.TargetShown), true));
            }
        }
        // 続けるを主ボタンにし、終えるは副に下げる（画面の主の操作は 1 つ・ui-policy.md 原則 4。同じ強さで並んで終える方を押し違えやすかった・同 A-03）
        window.Body.Add(GateButton(Parts.MakeButton(L.T("経営を続ける"), GateContinue, Parts.Kind.Primary)));
        if (GameRun.GateCanEnd) window.Body.Add(GateButton(Parts.MakeButton(L.T("ここで終える"), GateEnd)));
        window.Body.Add(GateButton(Parts.MakeButton(L.T("取締役会に戻る"), () => CloseGateChoice(), Parts.Kind.Other)));
        _root.Add(window.Overlay);
    }

    // 縦に並ぶ 3 つのボタンの間を空ける（くっついて見分けにくかった）
    private static Button GateButton(Button button)
    {
        button.AddToClassList("meeting-gate__button");
        return button;
    }

    // 段落は 1 行ぶん空ける（詰まって読みにくかった）。目標の見出しと箇条（tight）は部品の余白 0 のまま詰めて 1 つの塊に見せる
    private static Label GateText(string text, bool tight = false)
    {
        var label = new Label(text);
        label.AddToClassList("parts__text");
        label.AddToClassList(tight ? "meeting-gate__text--tight" : "meeting-gate__text");
        label.style.whiteSpace = WhiteSpace.Normal;
        return label;
    }

    private void CloseGateChoice() => _root.Q("gateChoiceWindow")?.RemoveFromHierarchy();

    // 終える: 既存の判定（申請準備完了／準備の途中）と式典（OnGameEnded）
    private void GateEnd()
    {
        CloseGateChoice();
        GameRun.EndAtGate();
    }

    // 続ける: 関所を外し、期 17 へ進めて画面を組み直す。期の幕は取締役会の通常の「次の期へ」と同じ
    private void GateContinue()
    {
        CloseGateChoice();
        if (PeriodTransition.Busy) return;
        // 次の期の起案は幕のあいだに毎フレーム少しずつ進める（Continue が残りを済ませる）。期 17 へ入るところで固まらないように
        GameRun.BeginPendingOpen();
        PeriodTransition.Play(_root, GameRun.PeriodNumber, () =>
        {
            if (GameRun.Continue()) GameRun.ScreensReset?.Invoke();
        });
    }

    private void OpenLeaveAfterDismissal()
    {
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(new LeaveView(OpenEnding, L.F("{0} 取締役会", GameRun.LabelOf(GameRun.EndPeriodNumber))).Root);
    }

    private void OpenEnding()
    {
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        EndingView view = null;
        view = new EndingView(BoardView.RestartGame, GameRun.EndedBy == GameRun.EndKind.CampaignWon ? () =>
        {
            if (!GameRun.ContinueAfterWin()) return;
            view.Root.RemoveFromHierarchy();
            ShowClosedMeeting();
        } : null);
        _root.Add(view.Root);
    }

    private void OpenGallery()
    {
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(new GalleryView(OpenTitle, name => { SceneEntry.Pick(name); StartNewGame(); }).Root);
    }

    private void BuildRoom(VisualElement workspace)
    {
        foreach (var index in PersonHitOrder)
            workspace.Add(BuildPersonHit(index));
        _facilitatorBadge = BuildFacilitatorBadge();
        workspace.Add(_facilitatorBadge);
        _policyCards = BuildPaper();
        workspace.Add(_policyCards);
        RebuildPolicies();
    }

    // 札の上の名前。新しく始めても画面は組み直さないので、進行役の行と同じく紙を作り直すたびに出し直す。紙の下・人の押せる領域の上に置く。進行の札は進行役の席の札の上に出す
    private void RefreshRoomNames()
    {
        if (_policyCards == null) return;
        var workspace = _policyCards.parent;
        foreach (var tag in _roomNameTags) tag.RemoveFromHierarchy();
        _roomNameTags.Clear();
        if (_room3D == null || workspace == null) return;
        var seats = _room3D.SeatCardRects();
        var tags = Parts.RoomNameTags(seats, key => Source.Learning ? null : PersonRoster.NameOf(key));
        _facilitatorBadge?.RemoveFromHierarchy();
        var at = workspace.IndexOf(_policyCards);
        for (var i = 0; i < tags.Count; i++) workspace.Insert(at + i, tags[i]);
        _roomNameTags.AddRange(tags);
        if (_facilitatorBadge == null) return;
        // 進行役の席の札が無いとき（序章の経営会議は名前を出さない）は、既定の置き場（進行役の頭の上）のまま
        foreach (var seat in seats)
        {
            if (seat.Name != FacilitatorKey) continue;
            var spot = FacilitatorBadgeSpot(seat.Spot);
            _facilitatorBadge.style.left = spot.xMin;
            _facilitatorBadge.style.top = spot.yMin;
            break;
        }
        workspace.Insert(workspace.IndexOf(_policyCards), _facilitatorBadge);
    }

    // 進行役（重みの案の出し手・人の順の先頭）。進行の札と「進行役」の名前の行は、この人の席と名前を使う
    public const string FacilitatorKey = "takase";

    // 進行の札の寸法は Meeting.uss の .meeting-facilitator-badge と同じ（36×16）
    private const float FacilitatorBadgeWidth = 36f;
    private const float FacilitatorBadgeHeight = 16f;

    // 進行の札の置き場（960×540・左上原点）。進行役の席の札の矩形の上の中央。字の高さまで札の地が上へ広がるので（Parts.RoomNameTags）、その上端との間を 4 空ける
    public static Rect FacilitatorBadgeSpot(Rect card) =>
        new Rect(card.center.x - FacilitatorBadgeWidth / 2f, card.yMin - 4f - FacilitatorBadgeHeight, FacilitatorBadgeWidth, FacilitatorBadgeHeight);

    // 期 16（短縮の最後の期）の会議は、次の期が無いので「次の」を「最後の」と言う（rationale.md の最後の期の行）。会議は期が開いているあいだに開くので IsLastTermPeriod（閉じた後だけ）は使わない
    // 方針と声の議題は次の期の起案に効くので、関所の期（続けるかもしれない）では出し、本当の最後の期だけで止める（Opus のレビュー P2-A）
    private static bool LastTermNow => GameRun.IsFinalPeriod(GameRun.PeriodNumber);

    // 左の議題の名（紙の折り方の改行つき）。期 16 は方針の議題を出さない（rationale.md の最後の期の行）
    private const string PolicyAgendaName = "翌四半期に\n力を入れる方針";
    private static string PlanAgendaName => L.F("{0}の\n遅れ対策", AppHeader.PlanWordOf(AppHeader.Plan));
    private const string ConfirmAgendaName = "確認";
    // 議題の問い（本編と序章の右の紙の争点で同じ文を使う）
    private const string PolicyQuestion = "翌四半期に、どの方針に力を入れるか決めます。";
    // 方針の議題の中央の紙の 1 行（控えめ・20261028-126667ad）。争点（PolicyQuestion）とは別に持つ
    private const string PolicyLead = "翌四半期に力を入れる方針を、重みで選んでください";
    private static string PlanQuestion => L.F("{0}の遅れ対策を決めます。", AppHeader.PlanWordOf(AppHeader.Plan));
    private const string VoiceQuestion = "社員の声を扱います。";
    // 年度計画の手当ての案の名（_planChoice の添字）
    private static string[] PlanChoiceNames => new[] { L.T("加入者を伸ばす案を先にする"), L.T("通信品質の投資を先にする"), L.T("どちらも先にしない") };

    // 左の議題の並び（見えている物だけ）。GameRunCheck の (z3) はこの関数を期の状態のまま読む
    public static string[] LeftAgendaTitles() => LastTermNow
        ? new[] { PlanAgendaName, ConfirmAgendaName }
        : new[] { PolicyAgendaName, PlanAgendaName, ConfirmAgendaName };

    private static bool PolicyShown => Array.IndexOf(LeftAgendaTitles(), PolicyAgendaName) >= 0;
    // 社員の声の議題を出せるか。声の議題は方針の重みを動かすので、次の期が無い期 16 は出さない（rationale.md の最後の期の行）。GameRunCheck の (z3) はこの値を期の状態のまま読む
    public static bool VoiceTopicAllowed => !LastTermNow;
    // 議題の位置の最初（方針の議題が無い期は年度計画から）
    private static int FirstAgendaIndex => PolicyShown ? 0 : 1;
    // 見えている議題の番号（方針の議題が無い期は年度計画が 1）
    private static int AgendaNumber(int index) => index + 1 - FirstAgendaIndex;

    private void BuildAgenda(VisualElement workspace)
    {
        var agenda = Box("meeting-agenda");
        agenda.Add(Text(L.T("議題"), "meeting-agenda-heading"));
        _agendaFirst = BuildAgendaItem("meeting-agenda-item--first", out _agendaFirstStatus, PolicyAgendaName);
        _agendaSecond = BuildAgendaItem("meeting-agenda-item--second", out _agendaSecondStatus, PlanAgendaName);
        _agendaThird = BuildAgendaItem("meeting-agenda-item--third", out _agendaThirdStatus, string.Empty);
        _agendaVoice = BuildAgendaItem("meeting-agenda-item--voice", out _agendaVoiceStatus, string.Empty);
        _agendaConfirm = BuildAgendaItem("meeting-agenda-item--confirm", out _agendaConfirmStatus, ConfirmAgendaName);
        agenda.Add(_agendaFirst);
        agenda.Add(_agendaSecond);
        agenda.Add(_agendaThird);
        agenda.Add(_agendaVoice);
        agenda.Add(_agendaConfirm);
        RefreshAgenda();
        workspace.Add(agenda);
    }

    private void RefreshAgenda()
    {
        if (_agendaFirst == null || _agendaSecond == null || _agendaThird == null || _agendaVoice == null || _agendaConfirm == null) return;
        _agendaFirstStatus.text = AgendaStatus(0);
        _agendaSecondStatus.text = AgendaStatus(1);
        // 札は始めに 1 回作るので、16 期の後に中計へ替わった名をここで入れ直す
        _agendaSecond.Q<Label>(className: "meeting-agenda-name").text = PlanAgendaName;
        // 方針の議題が無い期は、見える札を一つ上へ送る（方針の札は display:none にし、残りの札は Translate で札ごと一つ上へ動かす）。期が変われば、ここで毎回組み直す
        var policyShown = PolicyShown;
        _agendaFirst.style.display = policyShown ? DisplayStyle.Flex : DisplayStyle.None;
        var lift = new Translate(0f, policyShown ? 0f : -60f);
        _agendaSecond.style.translate = lift;
        _agendaThird.style.translate = lift;
        _agendaVoice.style.translate = lift;
        _agendaConfirm.style.translate = lift;
        var hasTopic = HasMeetingTopic;
        var hasVoice = HasVoiceTopic;
        _agendaThird.style.display = hasTopic ? DisplayStyle.Flex : DisplayStyle.None;
        _agendaThirdStatus.text = hasTopic ? AgendaStatus(MapAgendaIndex) : string.Empty;
        _agendaThird.Q<Label>(className: "meeting-agenda-name").text = hasTopic ? L.F("{0}の\n扱い", MeetingTopicName) : string.Empty;
        _agendaVoice.style.display = hasVoice ? DisplayStyle.Flex : DisplayStyle.None;
        _agendaVoiceStatus.text = hasVoice ? AgendaStatus(VoiceAgendaIndex) : string.Empty;
        _agendaVoice.Q<Label>(className: "meeting-agenda-name").text = hasVoice ? L.T("社員の\n声") : string.Empty;
        _agendaVoice.EnableInClassList("meeting-agenda-item--after-topic", hasTopic);
        _agendaConfirmStatus.text = _agendaIndex == AgendaCount ? L.T("今") : "　";
        _agendaFirst.EnableInClassList("meeting-agenda-item--current", _agendaIndex == 0);
        _agendaFirst.EnableInClassList("meeting-agenda-item--done", _agendaIndex > 0);
        _agendaSecond.EnableInClassList("meeting-agenda-item--current", _agendaIndex == 1);
        _agendaSecond.EnableInClassList("meeting-agenda-item--done", _agendaIndex > 1);
        _agendaThird.EnableInClassList("meeting-agenda-item--current", hasTopic && _agendaIndex == MapAgendaIndex);
        _agendaThird.EnableInClassList("meeting-agenda-item--done", hasTopic && _agendaIndex > MapAgendaIndex);
        _agendaVoice.EnableInClassList("meeting-agenda-item--current", hasVoice && _agendaIndex == VoiceAgendaIndex);
        _agendaVoice.EnableInClassList("meeting-agenda-item--done", hasVoice && _agendaIndex > VoiceAgendaIndex);
        _agendaConfirm.EnableInClassList("meeting-agenda-item--current", _agendaIndex == AgendaCount);
        _agendaConfirm.EnableInClassList("meeting-agenda-item--with-topic", hasTopic || hasVoice);
        _agendaConfirm.EnableInClassList("meeting-agenda-item--with-two-topics", hasTopic && hasVoice);
        if (_policyRuleHelp != null) _policyRuleHelp.style.display = _agendaIndex == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        if (_side != null && _sideAgendaIndex != RestingSideAgendaIndex) ReplaceSide(BuildRestingSide());
        RefreshFooter();
        PublishGuide();
    }

    private static VisualElement BuildAgendaItem(string placement, out Label status, string name)
    {
        var item = Box("meeting-agenda-item " + placement);
        status = Text(string.Empty, "meeting-agenda-status");
        item.Add(status);
        item.Add(Text(name, "meeting-agenda-name"));
        return item;
    }

    private string AgendaStatus(int index) => _agendaIndex > index ? L.T("済") : _agendaIndex == index ? L.T("今") : "　";

    private bool HasMeetingTopic => !string.IsNullOrEmpty(_meetingTopic);
    private bool HasVoiceTopic => !string.IsNullOrEmpty(_voiceTopic);
    // 議題の並びは 0 方針・1 年度計画・地図（あれば）・声（あれば）・最後に確認。無い議題の番号は -1
    private int MapAgendaIndex => HasMeetingTopic ? 2 : -1;
    private int VoiceAgendaIndex => HasVoiceTopic ? (HasMeetingTopic ? 3 : 2) : -1;
    private int AgendaCount => 2 + (HasMeetingTopic ? 1 : 0) + (HasVoiceTopic ? 1 : 0);
    private string[] MeetingTopicValues => _meetingTopic.Split('|');
    private string MeetingTopicName => MeetingTopicValues[0];
    // 部長の欄は末尾の区切りごと省かれることがあるので、長さで守る
    private string[] VoiceTopicValues => _voiceTopic.Split('|');
    private string VoiceFloorLabel => VoiceTopicValues[1] + "F";
    private string VoiceDepartment => VoiceTopicValues[2];
    private string VoiceName => VoiceTopicValues[3];
    private string VoiceRole => VoiceTopicValues[4];
    private string VoiceQuote => VoiceTopicValues[5];
    private string VoiceSuperior => VoiceTopicValues.Length > 6 ? VoiceTopicValues[6] : string.Empty;

    private string VoiceChoiceName(int index)
    {
        if (index < 0) return string.Empty;
        return index == 1 ? L.T("重みを使わない") : L.T("重み1を使う");
    }

    // 階から役目を決める（部長の欄は名前だけ）。表に無い階は「部長」
    private string VoiceSuperiorRole => VoiceTopicValues[1] switch
    {
        "3" => L.T("ネットワーク部長"),
        "4" => L.T("財務部長"),
        "5" => L.T("営業企画部長"),
        _ => L.T("部長")
    };

    private string VoiceSuperiorLine => L.F("担当：{0}", (VoiceSuperior.Length > 0 ? VoiceSuperiorRole + " " + VoiceSuperior : VoiceDepartment));

    private void DecideAgenda()
    {
        if (_policyTransition || _confirmed) return;
        // 序章の学習条件: 重みと手当ての案を一度ずつ選んでから次の議題へ（押した議題で不足の理由を返す）
        var missing = Source.Learning ? MissingLearning() : null;
        if (missing != null)
        {
            ShowFooterReason(missing);
            return;
        }
        if (_agendaIndex == VoiceAgendaIndex && _voiceTopicChoice < 0)
        {
            _voiceAnswerAsked = true;
            RefreshRemaining();
            return;
        }
        if (_agendaIndex == AgendaCount - 1)
        {
            AdvanceFromAgenda();
            return;
        }

        _policyTransition = true;
        _policyCards.experimental.animation.Start(1f, 0f, DetailSwapMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() =>
            {
                // 組み直しが投げても 2 段目（透明度を戻す）は必ず始める。会議には帯（設定の入口）が無く、紙が透明のまま止まると戻れない（k46・report.md 2-2）
                try
                {
                    if (_revisionQueue != null) AdvanceFromAgenda();
                    else
                    {
                        _agendaIndex++;
                        RebuildPolicies();
                        RefreshAgenda();
                    }
                }
                finally
                {
                    _policyCards.style.opacity = 0f;
                    _policyCards.experimental.animation.Start(0f, 1f, DetailSwapMilliseconds,
                        (element, t) => element.style.opacity = t).OnCompleted(() => _policyTransition = false);
                }
            });
    }

    private void AdvanceFromAgenda()
    {
        if (_revisionQueue != null && _revisionPosition + 1 < _revisionQueue.Count)
        {
            _revisionPosition++;
            _agendaIndex = _revisionQueue[_revisionPosition];
        }
        else
        {
            _revisionQueue = null;
            _agendaIndex = AgendaCount;
        }
        RebuildPolicies();
        RefreshAgenda();
    }

    // 人ごとに押せる領域（960×540・番号は _people と同じ）。頭の上端〜机の天板の上端の外接矩形。算出は scratch/dec097/shots-meeting-d3a/person_regions.py（person-regions.csv）
    private static readonly (int X, int Y, int W, int H)[] PersonSpots =
    {
        (539, 77, 54, 60),
        (203, 107, 114, 112),
        (306, 85, 78, 82),
        (366, 75, 55, 62),
        (647, 109, 105, 110),
        (579, 89, 72, 78)
    };

    // 重なった所は後に足した領域が取るので、奥の人から足して手前の人を上にする（席の奥行き 5.8・4.0・2.3）
    private static readonly int[] PersonHitOrder = { 0, 3, 2, 5, 1, 4 };

    // 人の板そのものを押す入口（2D の名札は出さない）。ふだんは透明で、乗せると枠と白い塗り（Meeting.uss の meeting-person-hit）
    // 根拠: 20261101-cc1c1a5b（「札立てだけで。」・選択肢 1 の「人（顔）を押すと人物の紙が開く」）／docs/ui/screens/S19-hr-info.md「ほかの画面からの入口」
    private Button BuildPersonHit(int index)
    {
        var spot = PersonSpots[index];
        // 序章の経営会議の紙では人の紙を開かない（固定の 4 人以外の名前を出さない・副PL 決定）
        var hit = Button(string.Empty, () => { if (!Source.Learning) OpenPersonSheet(index); }, "meeting-person-hit");
        hit.name = "meeting-person-" + index;
        Place(hit, spot.X, spot.Y);
        hit.style.width = spot.W;
        hit.style.height = spot.H;
        return hit;
    }

    // 根拠: docs/ui/screens/S19-hr-info.md「ほかの画面からの入口」
    private void OpenPersonSheet(int index)
    {
        var keys = new string[_people.Length];
        var notes = new Dictionary<string, string[]>();
        for (var i = 0; i < _people.Length; i++)
        {
            keys[i] = _people[i].Key;
            notes[_people[i].Key] = new[] { _people[i].FirstLine + _people[i].SecondLine };
        }
        PersonSheet.Open(_meetingPage, keys, index, null, notes, scrimTop: 0f, scrimBottom: 492f);
    }

    // 進行役の名前の行。序章の経営会議の紙では名前を出さない（PersonRoster の種を引かない・副PL 決定）。本編の表示は変えない
    private Label FacilitatorLabel() => Text(Source.Learning ? string.Empty : L.F("進行役　{0}", PersonRoster.NameOf(FacilitatorKey)), "meeting-facilitator-name");

    // 進行役の小さな絵。席の板と同じ組んだ顔を当てる（焼き込みの meeting-person-head-0 のままだと、席の人と髪型・服が食い違った・20261125-d456931b k38）。
    // 組めないとき（切替え OFF など）と序章の会議（顔を組むと予定の種が決まってしまう・PrologueCheck の「予定の種」）は USS の焼き込みの絵のまま
    private VisualElement FacilitatorFace()
    {
        var face = Art("meeting-facilitator-face meeting-person-head-0");
        return Source.Learning ? face : FaceArt.Paint(face, FacilitatorKey, FaceArt.Use.Face);
    }

    private static Label BuildFacilitatorBadge()
    {
        var badge = Text(L.T("進行"), "meeting-facilitator-badge");
        badge.pickingMode = PickingMode.Ignore;
        // takase（PersonSpots[0]）の頭の真上（札の幅 36・高さ 16）。右外に置くと、すぐ下の hara の頭の上に見えて hara の札に読めたため（ビルド 364 の撮影）
        var spot = PersonSpots[0];
        Place(badge, spot.X + (spot.W - 36) / 2, spot.Y - 20);
        return badge;
    }

    // 中央の紙の枠。中身が枠より長いときは紙の中だけで縦に送る（議題の中身は contentContainer に入れる）
    private static ScrollView BuildPaper()
    {
        var paper = new ScrollView(ScrollViewMode.Vertical);
        AddClasses(paper, "meeting-policy-cards");
        paper.verticalScrollerVisibility = ScrollerVisibility.Auto;
        paper.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        return paper;
    }

    private void RebuildPolicies()
    {
        if (_policyCards == null) return;
        SyncRoom3D();
        RefreshRoomNames();
        var revising = _revisionQueue != null;
        // 重みを押したときの作り直しで紙の送りが先頭へ戻らないよう、同じ議題のあいだは送りの位置を保つ
        var offset = _paperAgenda == _agendaIndex && _paperRevising == revising ? _policyCards.scrollOffset : Vector2.zero;
        var content = _agendaIndex == 0 ? BuildPolicyAgenda() : _agendaIndex == 1 ? BuildPlanAgenda() : _agendaIndex == MapAgendaIndex ? BuildMapTopicAgenda() : _agendaIndex == VoiceAgendaIndex ? BuildVoiceTopicAgenda() : BuildSummary();
        if (_paperContentHeight >= 0) content.style.height = _paperContentHeight;
        _policyCards.contentContainer.Clear();
        _policyCards.contentContainer.style.height = _paperContentHeight < 0 ? new StyleLength(StyleKeyword.Auto) : new StyleLength(_paperContentHeight);
        _policyCards.contentContainer.Add(content);
        _policyCards.scrollOffset = offset;
        _paperAgenda = _agendaIndex;
        _paperRevising = revising;
        RefreshRemaining();
        RefreshPrologueSide();
        PublishGuide();
    }

    private VisualElement BuildSummary()
    {
        var paper = Box("meeting-current-paper meeting-summary-paper");
        paper.Add(Text(L.T("経営会議の決定内容"), "meeting-summary-title"));
        if (_revisionQueue != null)
            paper.Add(Text(L.T("変えたい議題を選んでください（いくつでも）。"), "meeting-summary-lead"));
        else
            paper.Add(Text(L.T("確定後は、この決定を変更できません。"), "meeting-summary-lead"));
        for (var index = FirstAgendaIndex; index < AgendaCount; index++)
        {
            VisualElement row;
            if (_revisionQueue == null)
            {
                row = Box("meeting-summary-row meeting-summary-row-" + index);
                row.pickingMode = PickingMode.Ignore;
            }
            else
            {
                var agendaIndex = index;
                row = Button(string.Empty, () => ToggleRevision(agendaIndex), "meeting-summary-row meeting-summary-row-" + index);
            }
            // チェックボックスは字（U+2610・U+2611）でなく枠で描く: 同梱の NotoSansJP に無く豆腐になり、書体を絞る工程も止まる
            if (_revisionQueue != null)
            {
                var check = Box("meeting-summary-check");
                if (_reviseAgenda[index]) check.Add(Box("meeting-summary-check-mark"));
                row.Add(check);
            }
            var answer = SummaryAnswer(index);
            var firstLineEnd = answer.IndexOf('\n');
            var title = firstLineEnd < 0 ? answer : answer[..firstLineEnd];
            var details = firstLineEnd < 0 ? string.Empty : answer[(firstLineEnd + 1)..];
            var rowTitle = Text(AgendaNumber(index) + "　" + title, "meeting-summary-row-title");
            if (_revisionQueue != null) rowTitle.AddToClassList("meeting-summary-row-title--checkable");
            row.Add(rowTitle);
            if (details.Length > 0)
            {
                var rowDetails = Text(details, "meeting-summary-row-details");
                if (_revisionQueue != null) rowDetails.AddToClassList("meeting-summary-row-details--checkable");
                row.Add(rowDetails);
            }
            paper.Add(row);
        }
        _paperContentHeight = -1;
        return paper;
    }

    private string SummaryAnswer(int index)
    {
        if (index == 0)
        {
            var lines = new List<string> { L.T("翌四半期に力を入れる方針") };
            foreach (var policy in _policies)
                if (policy.Count > 0) lines.Add(L.F("{0}：{1}・重み{2}", policy.Name, L.T(policy.Scope), policy.Count));
            if (Remaining > 0) lines.Add(L.F("使える重み あと{0}（使わずに進む）", Remaining));
            return string.Join("\n", lines);
        }
        if (index == 1)
            return L.F("{0}の遅れ対策\n{1}", AppHeader.PlanWordOf(AppHeader.Plan), PlanChoiceNames[_planChoice]);
        if (index == VoiceAgendaIndex)
            return L.F("{0}の扱い\n{1}", VoiceDepartment, VoiceChoiceName(_voiceTopicChoice));
        return L.F("{0}の扱い\nこの州の声を会議で取り上げた", MeetingTopicName);
    }

    private void ToggleRevision(int index)
    {
        if (_revisionQueue == null) return;
        _reviseAgenda[index] = !_reviseAgenda[index];
        RebuildPolicies();
        RefreshFooter();
    }

    private VisualElement BuildPolicyAgenda()
    {
        var paper = Box("meeting-current-paper");
        paper.Add(Art("meeting-current-paper-art"));
        paper.Add(FacilitatorFace());
        paper.Add(FacilitatorLabel());
        paper.Add(Text(PolicyLead, "meeting-current-lead"));
        paper.Add(Text(L.T("方針"), "meeting-policy-column meeting-policy-column--name"));
        paper.Add(Text(L.T("対象地域"), "meeting-policy-column meeting-policy-column--scope"));
        paper.Add(Text(L.T("力の入れ具合"), "meeting-policy-column meeting-policy-column--weight"));
        if (!Source.Learning) paper.Add(Text(L.T("届く稟議"), "meeting-policy-column meeting-policy-column--forecast"));
        paper.Add(Box("meeting-policy-rule"));
        paper.Add(Text(L.T("（全部で6　余ってもよい）"), "meeting-policy-column meeting-policy-column--remaining"));
        // 「重み」「届く稟議」が何かが読めなかった（20261202-5c23c528 の B18）。方針の表の見出しの「？」で両方の一言の説明を開く（説明は Terms の表。見出しの間は訳で埋まるので「方針」の列の空きに置く）
        paper.Add(President.HelpButton(L.T("使える重み"), () => _root, 130, 65));
        // 前の期に確定した配りを 1 押しで戻す（203 の答え「前回と同じにする」だけ足す）。前の期の札が無い・同じ配りなら押せない
        if (!Source.Learning)
        {
            var last = LastConfirmedCounts();
            var same = last == null || Enumerable.Range(0, _policies.Length).All(i => PolicyKinds[i].Length == 0 || _policies[i].Count == last[i]);
            var repeat = Button(L.T("前回と同じにする"), () => RepeatLastCounts(last), "meeting-policy-repeat");
            repeat.SetEnabled(!same && !_confirmed && !_policyTransition);
            paper.Add(repeat);
        }
        // Core に対応する稟議の型が無い方針（コスト削減・育成）は重みを置いても何も起きないので出さない（「未接続」が見えた・ur87 の最終確認）。並びと添字は Core の札・序章・検査と同じまま
        var slot = 0;
        for (var index = 0; index < _policies.Length; index++)
            if (PolicyKinds[index].Length > 0) paper.Add(BuildPolicyRow(index, slot++));
        _paperContentHeight = 302;
        return paper;
    }

    // 目標に直接効く方針だけ、行の下に効く先を出す（docs/ui/screens/S06-meeting.md の方針札の方向の説明）
    // シェアの方針は加入者を通して売上（柱①）に効く。品質は柱に無い（案 D・20261122-70a69eed）
    private static string[] PolicyTargetLines => new[] { null, L.T("→ 目標① 売上"), null, null, null, null };

    private VisualElement BuildPolicyRow(int index, int slot)
    {
        var policy = _policies[index];
        var target = PolicyTargetLines[index];
        var row = Box("meeting-policy-row meeting-policy-row-" + slot + (target == null ? string.Empty : " meeting-policy-row--target"));
        row.Add(Text(policy.Name, "meeting-policy-row-name"));
        if (target != null) row.Add(Text(target, "meeting-policy-row-target"));
        // 序章の経営会議では範囲を変えられない（序章の決めは練習で、本編の会議へ残さない）。範囲は字だけ出す
        // 範囲は字だけ。Core の札は全国だけを読み、州を選んでも何も起きない（IsWired）ので選ばせない
        row.Add(Text(L.T(policy.Scope), "meeting-policy-row-scope"));
        for (var dot = 0; dot < 3; dot++)
        {
            var dotIndex = dot;
            // 丸（20px）は指で 1 つに絞れなかった（20261202-5c23c528 の B17）。表の行（23px）と丸の間隔（30px）が詰まっていて 36px の丸は入らないので、
            // 見た目のまま当たりだけを隣とぶつからない広さに広げる（36px の丸は会議の方針の表を組み直すとき）
            var weightDot = new WeightDot(() => SetWeight(index, dotIndex)) { text = (dot + 1).ToString() };
            Style(weightDot, "meeting-weight-dot meeting-weight-dot-" + dot + (dot < policy.Count ? " meeting-weight-dot--on" : string.Empty));
            // 案が来ない方針（届く稟議が「案なし」）には重みを足せないようにする。置いた重みが空振りになった（桜井さんレビュー 20261209-dcd364c5 の画面 9・#015）。置いてある重みは外せるまま
            if (!Source.Learning && dot >= policy.Count && Seedless(index)) weightDot.SetEnabled(false);
            row.Add(weightDot);
        }
        row.Add(Art("meeting-policy-stack meeting-policy-stack-" + (policy.Count + 1)));
        if (!Source.Learning) row.Add(Text(ForecastText(index), "meeting-policy-row-forecast"));
        if (index == QualityPolicyIndex && IsWired(index, policy.Scope) && Seedless(index))
        {
            var reason = QualitySeedlessReason();
            if (reason != null) row.Add(Text(reason, "meeting-policy-row-reason"));
        }
        return row;
    }

    // 有効な候補を作れない札は空振りの理由を残す（policy.md §6 の表の §2 の行・判断 20261120-fed02e76 の 2）。会議は世界を変えず来期の起案はこの世界の候補から作られるので、
    // 今の候補に札の型が 1 つも無ければ札を置いても案は来ない。序章は練習なので出さない
    // この画面は期をまたいで生き続けるので、作った時の世界（参照）と違えば作り直す。世界が無い間・序章の間は保存しない（OnEnable の組み立ては世界より先に来る）
    private bool[] _seedless;
    private WorldState _seedlessWorld;

    private bool Seedless(int index)
    {
        var world = GameRun.PendingWorld;
        if (world == null || Source.Learning) return false;
        if (_seedless == null || _seedlessWorld != world)
        {
            _seedlessWorld = world;
            _seedless = new bool[PolicyKinds.Length];
            List<ProposalKind> kinds;
            // 案の種の判定が落ちても会議の紙の組み立ては止めない（種ありとして出す・rev-v31 #6）
            try { kinds = ProposalGenerator.Drafts(world, null).Select(d => d.Proposal.Kind).ToList(); }
            catch (Exception e) { Debug.LogException(e); return false; }
            for (var i = 0; i < PolicyKinds.Length; i++)
                _seedless[i] = PolicyKinds[i].Length > 0 && !kinds.Any(k => Array.IndexOf(PolicyKinds[i], k) >= 0);
        }
        return _seedless[index];
    }

    // 通信品質の札の空振りの理由。品質の候補は圏外の拡大（被覆 80% 以下の市場）と混雑の解消（混雑の苦情の弱さ 40 以上）だけ（ProposalGenerator.Alpha・ProposalGenerator の型 7）
    private const int QualityPolicyIndex = 2;

    private static string QualitySeedlessReason()
    {
        var world = GameRun.PendingWorld;
        if (world == null) return null;
        for (var m = 0; m < Dim.Markets; m++)
            if (world.Cov[WorldState.IdxCM(0, m)].Raw * 100 / Fx.OneRaw <= 100 - ProposalGenerator.OutOfCoverageMinNeed) return L.T("弱点はあるが案にならない");
        if (world.Governance.CustomerSignals.Any(x => x.Kind == SignalKind.Congestion && x.IsKnown && x.Weakness >= ProposalGenerator.CongestionMinWeakness)) return L.T("弱点はあるが案にならない");
        return L.F("人口カバーはどの市場も{0}%超・混雑の苦情なし", (100 - ProposalGenerator.OutOfCoverageMinNeed));
    }

    // 行の「稟議への効き」（列の見出しは「届く提案」なので「起案が」は書かない。行の右端 450px までに入るのは 12px 太字で 4〜5 字・「起案が少し寄る」は切れた）。Core の起案は札の強さ/3 を読む（ProposalGenerator.Pressure・重み 1・2 も 1/3・2/3 の強さで効く）。対応する型が無い方針と『ベレ州』の指定は書かれない（WritePolicies）
    private string ForecastText(int index)
    {
        var policy = _policies[index];
        if (!IsWired(index, policy.Scope)) return L.T("対象外");
        if (Seedless(index)) return L.T("案なし");
        return policy.Count switch
        {
            3 => L.T("多め"),
            2 => L.T("やや多め"),
            1 => L.T("少し多め"),
            _ => L.T("変わらず")
        };
    }

    // 前の期の会議で確定した重み。方針の札は次の期の起案に使った後に消える（GameRun.OpenPendingPeriod）ので、ここに覚える。
    // 同じ対局（種）の直前の期の確定だけを使う（保存から続けた直後は無い）
    private static int[] _lastCounts;
    private static long _lastCountsSeed;
    private static int _lastCountsTick = -1;

    private static int[] LastConfirmedCounts()
    {
        var world = GameRun.PendingWorld;
        if (_lastCounts == null || world == null || _lastCountsSeed != GameRun.MasterSeed || world.Tick.Value != _lastCountsTick + 1) return null;
        return _lastCounts;
    }

    private static void RememberCounts(int[] counts)
    {
        if (GameRun.PendingWorld == null) return;
        _lastCounts = (int[])counts.Clone();
        _lastCountsSeed = GameRun.MasterSeed;
        _lastCountsTick = GameRun.PendingWorld.Tick.Value;
    }

    private void RepeatLastCounts(int[] last)
    {
        if (last == null || _policyTransition || _confirmed) return;
        for (var index = 0; index < _policies.Length; index++)
            if (PolicyKinds[index].Length > 0) _policies[index].Count = last[index];
        _policyTouched = true;
        _voiceDonor = -1;
        RebuildPolicies();
        RefreshFooter();
    }

    private void SetWeight(int policyIndex, int dotIndex)
    {
        if (_policyTransition || _confirmed) return;
        var target = dotIndex + 1;
        var current = _policies[policyIndex].Count;
        if (current == target) target = 0;
        if (target > current && target - current > Remaining)
        {
            EmphasizeRemaining();
            return;
        }
        _policies[policyIndex].Count = target;
        _policyTouched = true;
        if (policyIndex == _voiceDonor) _voiceDonor = -1;
        RebuildPolicies();
        // 説明（ShowFooterReason）が出ていれば消し、隠した主ボタンを戻す
        RefreshFooter();
    }

    private VisualElement BuildPlanAgenda()
    {
        var paper = Box("meeting-current-paper meeting-current-paper--plan");
        // 案内 2 の枠の目印（議題 3 の紙と同じ・rv31 P2-1）
        paper.AddToClassList("meeting-answer-list");
        paper.Add(Art("meeting-current-paper-art"));
        paper.Add(FacilitatorFace());
        paper.Add(FacilitatorLabel());
        paper.Add(Text(L.F("議題 {0}：{1}", AgendaNumber(1), PlanQuestion), "meeting-current-lead"));
        var choices = new[]
        {
            (L.T("加入者を伸ばす案を先にする"), L.T("翌四半期、シェアを取る案（値下げ・対抗・獲得）を最優先で起案させる")),
            (L.T("通信品質の投資を先にする"), L.T("翌四半期、品質の案（混雑の解消・エリア拡大）を最優先で起案させる")),
            (L.T("どちらも先にしない"), L.T("起案は方針のまま"))
        };
        for (var index = 0; index < choices.Length; index++)
        {
            var choiceIndex = index;
            var choice = Button(string.Empty, () => ChoosePlan(choiceIndex),
                "meeting-plan-choice meeting-plan-choice-" + index + (index == _planChoice ? " meeting-plan-choice--selected" : string.Empty));
            choice.Add(Text(index == _planChoice ? "●" : "○", "meeting-plan-radio"));
            choice.Add(Text(choices[index].Item1, "meeting-plan-choice-name"));
            choice.Add(Text(choices[index].Item2, "meeting-plan-choice-forecast"));
            paper.Add(choice);
        }
        _paperContentHeight = 196;
        return paper;
    }

    // 案を選ぶ（学習の印を立てる）。説明（ShowFooterReason）が出ていれば消し、隠した主ボタンを戻す
    private void ChoosePlan(int choice)
    {
        _planChoice = choice;
        _planTouched = true;
        RebuildPolicies();
        RefreshFooter();
    }

    // -1 は未選択（会議を開くたびに戻す）
    private int _voiceTopicChoice = -1;
    // 答え 0 で残りが無かったときに減らした方針（-1 は無し）。議題 1 で変えたら残りから取った扱いに切り替えるので -1 に戻す
    private int _voiceDonor = -1;
    // 減らす前の重み（見込みの字はこの値で出す）
    private int _voiceDonorFrom;
    private bool _voiceAnswerAsked;
    // 序章の学習条件の印（重みを動かした・手当ての案を押した・決め直しを一度通した）。本編でも数えるが、本編の判定では使わない
    private bool _policyTouched;
    private bool _planTouched;
    private bool _revisionTouched;

    private VisualElement BuildMapTopicAgenda()
    {
        var values = MeetingTopicValues;
        var paper = Box("meeting-current-paper meeting-current-paper--plan");
        paper.AddToClassList("meeting-answer-list");
        paper.Add(Art("meeting-current-paper-art"));
        paper.Add(FacilitatorFace());
        paper.Add(FacilitatorLabel());
        paper.Add(Text(L.F("議題 {0}：{1}の扱い", AgendaNumber(MapAgendaIndex), values[0]), "meeting-current-lead"));
        // 根拠: docs/showcase/ui-policy.md（押せる物を置かない）。扱いの選択は Core に届かないので出さず、取り上げた事実だけを出す
        var taken = Text(L.T("この州の声を会議で取り上げた。"), "meeting-current-lead");
        Place(taken, 44, 44);
        paper.Add(taken);
        _paperContentHeight = 196;
        return paper;
    }

    private VisualElement BuildVoiceTopicAgenda()
    {
        var paper = Box("meeting-current-paper meeting-current-paper--plan meeting-current-paper--voice");
        paper.AddToClassList("meeting-answer-list");
        paper.Add(Art("meeting-current-paper-art"));
        paper.Add(FacilitatorFace());
        paper.Add(FacilitatorLabel());
        paper.Add(Text(L.F("議題 {0}：{1}", AgendaNumber(VoiceAgendaIndex), VoiceQuestion), "meeting-current-lead"));
        paper.Add(Text(L.F("〔{0} {1}〕{2}（{3}）", VoiceFloorLabel, VoiceDepartment, VoiceName, VoiceRole), "meeting-voice-person"));
        paper.Add(Text(VoiceSuperiorLine, "meeting-voice-superior"));
        paper.Add(Text("「" + VoiceQuote + "」", "meeting-voice-quote"));
        var choices = new[]
        {
            (L.T("重み1をこの声に使う"), VoiceTakeForecast()),
            (L.T("重みを使わない"), L.F("重みは方針に残る。\n{0}", VoiceKeepForecast()))
        };
        for (var index = 0; index < choices.Length; index++)
        {
            var choiceIndex = index;
            var choice = Button(string.Empty, () => ChooseVoiceAnswer(choiceIndex),
                "meeting-plan-choice meeting-plan-choice-" + index + (index == _voiceTopicChoice ? " meeting-plan-choice--selected" : string.Empty));
            choice.Add(Text(index == _voiceTopicChoice ? "●" : "○", "meeting-plan-radio"));
            choice.Add(Text(choices[index].Item1, "meeting-plan-choice-name"));
            choice.Add(Text(choices[index].Item2, "meeting-plan-choice-forecast"));
            paper.Add(choice);
        }
        _paperContentHeight = 226;
        return paper;
    }

    // 重みが 1 以上の方針のうち一番小さい物。同じなら後の方針（タスク 20261027-e1192097 の決まり）
    private int VoiceDonorIndex()
    {
        var index = -1;
        for (var policyIndex = 0; policyIndex < _policies.Length; policyIndex++)
        {
            var count = _policies[policyIndex].Count;
            if (count >= 1 && (index < 0 || count <= _policies[index].Count)) index = policyIndex;
        }
        return index;
    }

    private void ChooseVoiceAnswer(int choice)
    {
        if (_confirmed || _policyTransition || choice == _voiceTopicChoice) return;
        if (_voiceTopicChoice == 0) RestoreVoiceDonor();
        if (choice == 0 && Remaining == 0)
        {
            _voiceDonor = VoiceDonorIndex();
            _voiceDonorFrom = _policies[_voiceDonor].Count;
            _policies[_voiceDonor].Count--;
        }
        _voiceTopicChoice = choice;
        _voiceAnswerAsked = false;
        RebuildPolicies();
    }

    // 議題 1 で触ると _voiceDonor は -1 に戻るので、ここでは減らす前の値に戻すだけでよい
    private void RestoreVoiceDonor()
    {
        if (_voiceDonor < 0) return;
        _policies[_voiceDonor].Count = _voiceDonorFrom;
        _voiceDonor = -1;
    }

    // 声の Core の Id（社内が議題の 8 つ目に書く・無ければ 0）
    private int VoiceCoreId => VoiceTopicValues.Length > 7 && int.TryParse(VoiceTopicValues[7], out var id) ? id : 0;

    // 人事総務部がこの声を次の起案で拾う確率（%・ProposalGenerator.PickChance・ringi-spec §11.1）。声が見つからなければ -1
    private int VoicePickChance(bool onAgenda)
    {
        var world = GameRun.ReadWorld;
        if (world?.Governance == null || VoiceCoreId <= 0) return -1;
        var index = world.Governance.Voices.FindIndex(v => v.Id == VoiceCoreId);
        return index < 0 ? -1 : Carrier.Core.Governance.ProposalGenerator.PickChance(world.Governance, world.Governance.Voices[index], onAgenda);
    }

    // 重みを回すと人事総務部が拾う見込みが上がる。拾うと採用・研修・職場の更新の稟議になる
    private string VoiceArrival()
    {
        var off = VoicePickChance(false);
        var on = VoicePickChance(true);
        if (off < 0) return L.T("この声はもう社内にない。");
        if (on == 0) return L.T("まだ稟議にするほど強い声ではない。");
        return L.F("人事総務部が拾う見込み {0}% → {1}%。", off, on);
    }

    private string VoiceKeepForecast()
    {
        var off = VoicePickChance(false);
        if (off < 0) return L.T("この声はもう社内にない。");
        return off == 0 ? L.T("まだ稟議にするほど強い声ではない。") : L.F("人事総務部が拾う見込みは {0}%のまま。", off);
    }

    // 答え 0 を選んだ後は、選んだ時点の値で出す（議題 1 で変えると覚えを外し、残りから取った字に切り替わる）
    private string VoiceTakeForecast()
    {
        var arrival = VoiceArrival();
        if (_voiceTopicChoice == 0 && _voiceDonor < 0) return L.F("使える重み1を使う。\n{0}", arrival);
        if (_voiceTopicChoice != 0 && Remaining >= 1) return L.F("使える重み1を使う。\n{0}", arrival);
        if (_voiceTopicChoice == 0)
            return L.F("{0}の重みが{1} → {2}になる。\n{3}", _policies[_voiceDonor].ShortName, _voiceDonorFrom, (_voiceDonorFrom - 1), arrival);
        var index = VoiceDonorIndex();
        return L.F("{0}の重みが{1} → {2}になる。\n{3}", _policies[index].ShortName, _policies[index].Count, (_policies[index].Count - 1), arrival);
    }

    private int Remaining
    {
        get
        {
            var used = 0;
            foreach (var policy in _policies) used += policy.Count;
            return 6 - used - (HasVoiceTopic && _voiceTopicChoice == 0 ? 1 : 0);
        }
    }

    private void RefreshRemaining()
    {
        if (_remaining == null) return;
        _remaining.text = _confirmed ? L.T("方針は確定した") : L.F("使える重み あと{0}", Remaining);
        President.SetLine(_presidentLine, PresidentText());
        _remainingBadge.EnableInClassList("meeting-remaining--empty", Remaining == 0);
        _remainingBadge.style.display = _agendaIndex == 0 && !_confirmed ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private void EmphasizeRemaining()
    {
        Sfx.Play(Sfx.Cue.Deny);
        if (_remainingBadge == null) return;
        _remainingBadge.experimental.animation.Start(0f, 1f, DetailSwapMilliseconds, (element, t) =>
        {
            element.style.opacity = 1f - 0.28f * Mathf.Sin(t * Mathf.PI);
        }).OnCompleted(() => _remainingBadge.style.opacity = 1f);
    }

    private void BuildSide(VisualElement workspace)
    {
        _side = Box("meeting-side");
        _side.pickingMode = PickingMode.Ignore;
        workspace.Add(_side);
        _sideContent = BuildRestingSide();
        _side.Add(_sideContent);
        _sideClip = Art("meeting-side-clip");
        _side.Add(_sideClip);
    }

    // 右の紙が今出している議題の番号（地図・声の議題のときだけ。それ以外は -1）。序章の右の紙は判断材料の一枚だけ（-1）
    private int RestingSideAgendaIndex => !Source.Learning && (_agendaIndex == MapAgendaIndex || _agendaIndex == VoiceAgendaIndex) ? _agendaIndex : -1;

    // 序章の右の紙を組んでいるか（本編の紙から序章の紙へ、またはその逆へ切り替えるときに使う）
    private bool _sideIsPrologue;

    private VisualElement BuildRestingSide()
    {
        _sideAgendaIndex = RestingSideAgendaIndex;
        _sideIsPrologue = Source.Learning;
        if (_sideIsPrologue) return BuildPrologueSide();
        if (_sideAgendaIndex < 0) return BuildInitialSide();
        return _sideAgendaIndex == MapAgendaIndex ? BuildTopicSide() : BuildVoiceTopicSide();
    }

    private VisualElement BuildTopicSide()
    {
        // 議題は「州の名|市場の番号」（MapView.MeetingTopic）。値は開いた時点の Core の市場から読む
        var values = MeetingTopicValues;
        var v = values.Length > 1 && int.TryParse(values[1], out var market) ? MapRegions.Of(GameRun.ReadWorld, market) : null;
        var page = Box("meeting-side-page meeting-side-page--initial");
        page.Add(Text(values[0], "meeting-side-heading meeting-plan-material-heading"));
        page.Add(Text(L.T("設備"), "meeting-plan-material-label meeting-plan-material-label--first"));
        page.Add(Text(L.F("人口カバー {0}\n設備の使用率 {1}", MapRegions.CoverageText(v), (v == null ? MapRegions.NoValue : v.UtilizationPct + "%")), "meeting-plan-material-value meeting-plan-material-value--first"));
        page.Add(Text(L.T("競争と混雑"), "meeting-plan-material-label meeting-plan-material-label--second"));
        page.Add(Text(L.F("自社シェア {0}\n混雑 {1}", (v == null ? MapRegions.NoValue : MapRegions.ShareText(v.OwnSubs, v.TotalSubs)), (v == null ? MapRegions.NoValue : MapRegions.CongestionWord(v.UtilizationPct))), "meeting-plan-material-value meeting-plan-material-value--second"));
        return page;
    }

    private VisualElement BuildVoiceTopicSide()
    {
        var page = Box("meeting-side-page meeting-side-page--initial");
        page.AddToClassList("meeting-side-page--voice");
        page.Add(Text("〔" + VoiceFloorLabel + " " + VoiceDepartment + "〕", "meeting-side-heading meeting-plan-material-heading"));
        page.Add(Text(L.T("声"), "meeting-plan-material-label meeting-plan-material-label--first"));
        page.Add(Text("「" + VoiceQuote + "」", "meeting-plan-material-value meeting-plan-material-value--first"));
        page.Add(Text(L.T("話を聞いた社員"), "meeting-plan-material-label meeting-plan-material-label--second"));
        page.Add(Text(L.F("{0}（{1}）", VoiceName, VoiceRole), "meeting-plan-material-value meeting-plan-material-value--second"));
        return page;
    }

    // 序章の右上の枠（今回の判断材料）。議題の途中は争点と今の選択だけ、確認の頁は決めた議題の名前と選んだ案だけ。利点と懸念は出さず、本編の年度計画は読まない（前の対局の値を出さない）
    private VisualElement BuildPrologueSide()
    {
        var page = Box("meeting-side-page meeting-side-page--initial meeting-side-page--prologue");
        var body = Box("meeting-prologue-body");
        page.Add(body);
        if (_agendaIndex == AgendaCount)
        {
            body.Add(Text(L.T("決めた議題と選んだ案"), "meeting-prologue-heading"));
            for (var index = FirstAgendaIndex; index < AgendaCount; index++)
            {
                body.Add(Text(SummaryAnswer(index).Split('\n')[0], "meeting-prologue-label"));
                body.Add(Text(PrologueChoiceText(index), "meeting-prologue-value"));
            }
            return page;
        }
        body.Add(Text(L.T("今回の判断材料"), "meeting-prologue-heading"));
        body.Add(Text(L.T("論点"), "meeting-prologue-label"));
        body.Add(Text(PrologueDisputeText(), "meeting-prologue-value"));
        body.Add(Text(L.T("今の選択"), "meeting-prologue-label"));
        body.Add(Text(PrologueChoiceText(_agendaIndex), "meeting-prologue-value"));
        return page;
    }

    // 今の議題の争点（議題の問いの文。地図の議題は州の扱い・声は社員の声）
    private string PrologueDisputeText()
    {
        if (_agendaIndex == 0) return PolicyQuestion;
        if (_agendaIndex == 1) return PlanQuestion;
        return _agendaIndex == VoiceAgendaIndex ? VoiceQuestion : L.F("{0}の扱い", MeetingTopicName);
    }

    // 議題の今の選び（方針は重みを置いた方針の名と重みの数、ほかは案の名）。選んでいなければ「—」
    private string PrologueChoiceText(int index)
    {
        if (index == 0)
        {
            var chosen = _policies.Where(policy => policy.Count > 0).Select(policy => L.F("{0}・重み{1}", policy.Name, policy.Count)).ToList();
            return chosen.Count == 0 ? "—" : string.Join("\n", chosen);
        }
        var answer = SummaryAnswer(index);
        var end = answer.IndexOf('\n');
        var choice = end < 0 ? string.Empty : answer[(end + 1)..];
        return choice.Length == 0 ? "—" : choice;
    }

    // 序章の右の紙を、重み・案・議題・確認が変わるたびに組み直す（同じ位置へ字を入れ直す・切り替えの動きは付けない）。本編の紙は組み直さない
    private void RefreshPrologueSide()
    {
        if (_side == null || _sideTransition) return;
        if (!Source.Learning && !_sideIsPrologue) return;
        _sideContent?.RemoveFromHierarchy();
        _sideContent = BuildRestingSide();
        _side.Insert(0, _sideContent);
        _sideClip.BringToFront();
    }

    // 右の紙の「N年度の結果」の塊（前の年度の柱の結果と判定の規則）を出すか。判定済みの年度が 1 つも無い期（慣らしの年の末より前）は出さない
    // 根拠: docs/core/fiscal-plan.md:24（慣らしの年も年度末に判定し判定の記録に数える。連続未達・予告・議案には数えない）・FiscalPlanView.JudgedYears（慣らしの年を含む判定済みの年度の数）
    public static bool AnnualResultShown(int judgedYears) => judgedYears > 0;

    // 議題 1（柱の議題）の社長の一言。右の紙に結果の塊が無いときは、右の紙の年度計画を指す
    public static string FirstAgendaPresidentText(bool resultShown, string planWord = null) => resultShown ? L.T("目標の結果も見て決めよう。「確認」まで直せる。") : L.F("{0}を見て決めよう。「確認」まで直せる。", planWord ?? L.T("年度計画"));

    private VisualElement BuildInitialSide()
    {
        var page = Box("meeting-side-page meeting-side-page--initial");
        if (_agendaIndex == AgendaCount) page.AddToClassList("meeting-side-page--summary");
        var plan = AppHeader.Plan;
        var resultShown = AnnualResultShown(plan?.JudgedYears ?? 0) && plan.LastVerdict >= 0;
        if (resultShown)
        {
            page.Add(Text(AnnualResultHeading(plan), "meeting-side-heading meeting-plan-material-heading meeting-plan-material-result-heading"));
            var pillars = LastClosedYearPillars();
            const int pillarSpacing = 62;
            var rowCount = Math.Min(pillars?.Length ?? 0, 2);
            for (var slot = 0; slot < rowCount; slot++)
                AddPillarBar(page, pillars[slot], slot, 36f + pillarSpacing * slot);
            var unusedHeight = pillarSpacing * (2 - rowCount);
            page.style.height = 272f - unusedHeight;
            var divider = Box("meeting-plan-material-divider");
            divider.style.top = 152f - unusedHeight;
            page.Add(divider);
            var resultPlan = Text(L.F("{0} あと{1}Q", (plan.IsMidterm ? L.T("中計") : L.F("{0}年度計画", GameRun.YearOfIndex(plan.NextYearIndex))), plan.QuartersToJudgment), "meeting-plan-material-label meeting-plan-material-plan-heading");
            resultPlan.style.top = 160f - unusedHeight;
            page.Add(resultPlan);
            // 判定の決まりは「柱」の「？」で読む（年度計画の行の横）。字の上に重ねないよう、字を足した後に置く。字は 13px 太字で最長「10年度計画 あと4期」118px（左 11px から「？」の 140px の手前に収まる・全角の空白と数字の前後の空白を入れると 134px で「？」に隠れた）
            page.Add(President.HelpButton(L.T("目標"), () => _root, 140, 156 - unusedHeight));
            // 未達の条件（現金の条件を含む）。「柱」の説明（Terms.cs・共通）にまだ現金の条件が無いため、説明へ移すまで紙に残す
            // 式の記号（<・*・≧）のままでは読めなかった（スレッド 358e8cba「年度の結果が見づらい」）。値は FiscalPlanParams（MissBelow 80・AchievedAt 100・現金は営業費用の 0.75 期分）
            var note = Text(AnnualRuleNote, "meeting-plan-material-note");
            note.style.top = 182f - unusedHeight;
            page.Add(note);
        }
        else
        {
            var planHeading = Text(plan?.IsMidterm == true ? L.T("中期経営計画") : plan == null ? L.T("年度計画") : L.F("{0}年度計画", GameRun.YearOfIndex(plan.NextYearIndex)), "meeting-side-heading meeting-plan-material-heading meeting-plan-material-plan-heading");
            var remaining = Text(plan == null ? L.T("判定まで —") : L.F("{0}の判定まで\n来期を含めあと{1}四半期", (plan.IsMidterm ? L.T("最終年度末") : L.T("年度末")), plan.QuartersToJudgment), "meeting-plan-material-remaining meeting-plan-material-plan-remaining");
            // 会議は今期を閉じた後なので、机の帯（今期を含む）より 1 少ない。来期から数えると書く（20261202-5c23c528 の B10）
            // 2 行目の「あと 3 期」は幅 160 に 148px で WebGL で収まらなかった（20261121-eaea139a）。折り返しを「まで」の後にして 2 行目を 141px に
            // 結果の塊が無いときは計画の塊を上へ詰める（Meeting.uss の位置は結果の塊の下に計画を置く。見出し 205→6px・残りの字 222→23px）
            // 計画の 2 行だけのとき、262px の紙の下が空いて「読み込み前か情報が欠けた紙」に見えた（ur75 の Terra 検収）。紙の高さを字に合わせる
            page.AddToClassList("meeting-side-page--plan-only");
            planHeading.style.top = 6f;
            remaining.style.top = 30f;
            page.Add(planHeading);
            page.Add(remaining);
        }
        // 押し方の決まり（重みの数・押し直し・開いたときの案）は右の紙の右上の「？」で読む。方針の議題でだけ見える（RefreshAgenda が出し入れする）。字の後に置き、字の上で押せなくなるのを防ぐ
        var help = PolicyRuleHelp();
        // 年度計画だけの紙では右上の留め具（meeting-side-clip）と重なったので、2 行目の右（字の無い所）へ下ろす
        if (!resultShown) { help.style.left = 148f; help.style.top = 40f; }
        page.Add(help);
        return page;
    }

    // 押し方の決まりの「？」（右の紙の右上）。部品は共通の help の札、説明の窓は共通の President.ShowResult を使う。説明の文は Terms.cs（共通）の表に無いので、ここに置く
    private static string[] PolicyRuleLines => new[]
    {
        L.T("1つの方針の重みは3まで。"),
        L.T("もう一度押すと、重みは0に戻る。"),
        L.T("開いたときの重みは、進行役の案。"),
        L.T("確認まで、重みを直せる。"),
    };

    private Button PolicyRuleHelp()
    {
        var button = Parts.MakeButton(L.T("？"), () => President.ShowResult(_root, null, L.T("方針の重みとは"), PolicyRuleLines));
        // 共通の釦の見た目（parts-button）は札の座標の組みに合わないので外し、help の見た目だけにする
        button.RemoveFromClassList("parts-button");
        button.AddToClassList("help");
        button.AddToClassList("uss-hover");
        var sheet = Resources.Load<StyleSheet>("Common/President");
        if (sheet != null) button.styleSheets.Add(sheet);
        // 結果の塊のある紙では 1 つ目の目標の名の行の右（左 152・上 30）に置く。紙は幅 180 で、留め具は紙の左 163〜195・上 -8〜28 にかかる。
        // 左 146・上 0 では見出しに重なって紙の上の縁からはみ出し留め具に触れ、見出しの右（左 168）では留め具に隠れた。棒（上 57）の上で止まる
        button.style.left = 152f;
        button.style.top = 30f;
        button.name = L.T("help-方針の重み");
        _policyRuleHelp = button;
        button.style.display = _agendaIndex == 0 ? DisplayStyle.Flex : DisplayStyle.None;
        // 押下が下の覆い（右の紙の字の上）まで届いて閉じさせない（President.HelpButton と同じ）
        button.RegisterCallback<PointerDownEvent>(e => e.StopPropagation());
        return button;
    }

    public const string AnnualRuleNote = "未達：どれかが80%未満、\nまたは使える現金が\n営業費用の0.75四半期分未満\n達成：すべて100%以上\nほかは「ぎりぎり」";

    // 最後に閉じた年度の柱（無ければ null）。年度末の期の番号に限らず、次の年度の間はずっと同じ柱を読む
    public static FiscalPillarView[] LastClosedYearPillars() => GameRun.ClosedYearPeriod > 0 ? GameRun.ClosedYearPillars : null;

    // 結果の塊の見出し。判定は年度末の期に閉じた年度に付き、閉じた後の計画は次の年度を指すので、結果の年は次の年度の前の年（docs/core/fiscal-plan.md:20）
    private static string AnnualResultHeading(FiscalPlanView plan)
    {
        var verdict = plan.LastVerdict >= 0 ? AppHeader.VerdictWord(plan.LastVerdict) : "—";
        if (GameRun.ClosedYearPeriod > GameRun.ShortTermPeriods && plan.IsMidterm) return L.F("中計の結果：{0}", verdict);
        return L.F("{0}年度の結果：{1}", GameRun.YearOfIndex(plan.NextYearIndex - 1), verdict);
    }

    // 目標 1 本の行（名・横棒・％と判定の字）。横棒は 0〜100% を 152px に写し、線は 80%（FiscalPlanParams.MissBelow）に引く。達成度が読めないときは棒を出さず「—」
    private static void AddPillarBar(VisualElement page, FiscalPillarView pillar, int slot, float top)
    {
        const float barWidth = 152f;
        var circled = slot == 0 ? "①" : "②";
        var name = Text(L.F("目標{0} {1}", circled, AppHeader.PillarName(pillar.Id)), "meeting-plan-material-label");
        name.style.top = top;
        page.Add(name);
        var value = Text("—", "meeting-plan-material-value");
        value.style.top = top + 34f;
        if (pillar.ForecastValid)
        {
            var pct = CoreLoop.FxValueOf(pillar.Achievement.Raw);
            var verdict = pct >= FiscalPlanParams.AchievedAt ? 0 : pct >= FiscalPlanParams.MissBelow ? 1 : 2;
            var track = Box("meeting-plan-bar");
            track.style.top = top + 21f;
            var fill = Box("meeting-plan-bar-fill meeting-plan-bar-fill--" + verdict);
            fill.style.width = (float)(Math.Min(100.0, Math.Max(0.0, pct)) / 100.0 * barWidth);
            track.Add(fill);
            var tick = Box("meeting-plan-bar-tick");
            tick.style.left = (float)FiscalPlanParams.MissBelow / 100f * barWidth;
            track.Add(tick);
            page.Add(track);
            value.text = (int)pct + "%　" + AppHeader.VerdictWord(verdict);
            value.AddToClassList("meeting-plan-material-verdict--" + verdict);
        }
        page.Add(value);
    }

    private void ReplaceSide(VisualElement incoming)
    {
        var outgoing = _sideContent;
        _sideContent = incoming;
        incoming.style.opacity = 0f;
        _side.Add(incoming);
        _sideClip.BringToFront();
        _sideTransition = true;
        incoming.experimental.animation.Start(0f, 1f, DetailSwapMilliseconds,
            (element, t) => element.style.opacity = t);
        if (outgoing == null)
        {
            incoming.experimental.animation.Start(0f, 1f, DetailSwapMilliseconds,
                (element, t) => element.style.opacity = t).OnCompleted(() => _sideTransition = false);
            return;
        }

        outgoing.experimental.animation.Start(1f, 0f, DetailSwapMilliseconds,
            (element, t) => element.style.opacity = t).OnCompleted(() =>
        {
            if (outgoing.parent != null) outgoing.RemoveFromHierarchy();
            _sideTransition = false;
        });
    }

    private void BuildFooter(VisualElement page)
    {
        var footer = Box("meeting-footer");
        page.Add(footer);
        _presidentLine = President.Line(string.Empty);
        _presidentLine.style.left = 10;
        _presidentLine.style.top = 0;
        footer.Add(_presidentLine);
        _remainingBadge = Box("meeting-remaining meeting-policy-remaining");
        _remainingBadge.pickingMode = PickingMode.Ignore;
        _remainingBadge.Add(Art("meeting-footer-seal"));
        _remaining = Text(string.Empty, "meeting-remaining-text");
        _remainingBadge.Add(_remaining);
        // 紙の送りで動かないよう、紙ではなくページに置く
        page.Add(_remainingBadge);
        _confirmButton = Button(string.Empty, DecideAgenda, "meeting-confirm");
        footer.Add(_confirmButton);
        _secondaryButton = Button(string.Empty, StartRevision, "meeting-secondary");
        footer.Add(_secondaryButton);
        _footerReason = Text(string.Empty, "meeting-footer-reason");
        // 説明の字は押しを受けない（主ボタンの押しを取らない）
        _footerReason.pickingMode = PickingMode.Ignore;
        footer.Add(_footerReason);
        RefreshRemaining();
        RefreshAgenda();
    }

    private void RefreshFooter()
    {
        if (_confirmButton == null || _secondaryButton == null || _footerReason == null) return;
        var summary = _agendaIndex == AgendaCount;
        _confirmButton.clicked -= DecideAgenda;
        _confirmButton.clicked -= Confirm;
        _confirmButton.clicked -= DecideRevision;
        _secondaryButton.style.display = summary && _revisionQueue == null ? DisplayStyle.Flex : DisplayStyle.None;
        _footerReason.style.display = DisplayStyle.None;
        if (!summary)
        {
            var lastAgenda = _revisionQueue == null ? _agendaIndex == AgendaCount - 1 : _revisionPosition + 1 >= _revisionQueue.Count;
            _confirmButton.text = lastAgenda ? L.T("決めて確認へ") : L.T("決めて次へ");
            _confirmButton.EnableInClassList(Sfx.SilentClass, false);
            _confirmButton.clicked += DecideAgenda;
            _confirmButton.style.display = DisplayStyle.Flex;
            return;
        }
        if (_revisionQueue == null)
        {
            _confirmButton.text = L.T("確定して新聞へ");
            // 新聞が届くチャイムが続くので、押した音は鳴らさない（1 つの押しに音は 1 つ）
            _confirmButton.EnableInClassList(Sfx.SilentClass, true);
            _confirmButton.clicked += Confirm;
            _confirmButton.style.display = DisplayStyle.Flex;
            _secondaryButton.text = L.T("議題を決め直す");
            return;
        }
        var selected = false;
        for (var index = 0; index < AgendaCount; index++) selected |= _reviseAgenda[index];
        _confirmButton.text = L.T("選んだ議題を決め直す");
        _confirmButton.EnableInClassList(Sfx.SilentClass, false);
        _confirmButton.clicked += DecideRevision;
        _confirmButton.style.display = selected ? DisplayStyle.Flex : DisplayStyle.None;
        if (!selected)
        {
            _footerReason.text = L.T("変えたい議題を1つ以上選んでください。");
            _footerReason.style.display = DisplayStyle.Flex;
        }
    }

    private void StartRevision()
    {
        _revisionQueue = new List<int>();
        for (var index = 0; index < _reviseAgenda.Length; index++) _reviseAgenda[index] = false;
        RebuildPolicies();
        RefreshFooter();
    }

    private void DecideRevision()
    {
        _revisionQueue.Clear();
        for (var index = 0; index < AgendaCount; index++) if (_reviseAgenda[index]) _revisionQueue.Add(index);
        if (_revisionQueue.Count == 0) return;
        _revisionTouched = true;
        _revisionPosition = 0;
        _agendaIndex = _revisionQueue[0];
        RebuildPolicies();
        RefreshAgenda();
    }

    // 方針 → 起案の型。根拠: docs/governance/policy.md「22型との対応表」の「強＋2」の列のうち、Core の ProposalKind が持つ型だけ
    // （益＝3 高付加価値化／占＝1・2・4 の値下げ案／質＝7・8／客＝10／人＝対応表の行 12 増員と定着・13 研修と職場更新・14 任命と昇進。
    // Core の型では Hire・Training・Renewal（職場の更新）と、行 14 には Promotion（部長の増員・ringi-spec §2.3 の unityroom 版の読みでは型 20）と ExternalHire（課長の中途採用・型 21）を当てる。
    // Core の数値は対応表の行の番号と同じとは限らない）。
    // 費（9 旧世代整理）は対応する型が Core に無く、書く先が無い
    private static readonly ProposalKind[][] PolicyKinds =
    {
        new[] { ProposalKind.ValueUpgrade },
        new[] { ProposalKind.CoreRegionAcquisition, ProposalKind.LowPriceService, ProposalKind.CompetitorCounter },
        new[] { ProposalKind.CongestionRelief, ProposalKind.OutOfCoverageExpansion },
        new ProposalKind[0],
        new[] { ProposalKind.Hire, ProposalKind.Training, ProposalKind.Renewal, ProposalKind.Promotion, ProposalKind.ExternalHire },
        new[] { ProposalKind.ChurnPrevention }
    };
    private const string NationScope = "全国";

    // 地域の指定は「全国」だけ札になる。『ベレ州』は画面の見本で、Core の市場（0〜5）への対応が無い
    private static bool IsWired(int index, string scope) => PolicyKinds[index].Length > 0 && scope == NationScope;

    // 確定した重みを ConfirmedPolicies へ書く（前の期の札は置き換える）。Core は重み 1〜3 に比例して効かせる（ProposalGenerator の起案の得点 fit += Strength・忖度の圧 Pressure は強さ/3）
    public static void WritePolicies(int[] counts, string[] scopes, string[] names = null)
    {
        var cards = new List<PolicyCard>();
        var applied = new List<string>();
        var tick = GameRun.PendingWorld != null ? GameRun.PendingWorld.Tick : default;
        for (var index = 0; index < PolicyKinds.Length; index++)
        {
            if (counts[index] <= 0 || !IsWired(index, scopes[index])) continue;
            if (names != null) applied.Add(names[index] + " " + Math.Min(3, counts[index]));
            foreach (var kind in PolicyKinds[index])
                cards.Add(new PolicyCard { Id = cards.Count + 1, PolicyKind = (int)kind, RegionId = -1, Strength = Math.Min(3, counts[index]), EffectiveTick = tick, ExpiresTick = tick + 1 });
        }
        GameRun.SetConfirmedPolicies(cards, applied);
    }

    private void Confirm()
    {
        if (_confirmed)
        {
            Source.Next();
            return;
        }
        // 序章の学習条件: 決め直しを一度試してから確定する（押した場面で不足の理由を返す）
        if (Source.Learning && !_revisionTouched)
        {
            ShowFooterReason(L.T("決め直しを試してください"));
            return;
        }
        _confirmed = true;
        var forecasts = new List<string>();
        var total = 0;
        var counts = new int[_policies.Length];
        var scopes = new string[_policies.Length];
        // 方針の議題が無い期は、進行役の案の重みを数えず、次期の案も作らない（rationale.md の最後の期の行）
        if (PolicyShown)
            foreach (var policy in _policies)
            {
                counts[Array.IndexOf(_policies, policy)] = policy.Count;
                total += policy.Count;
                forecasts.Add(L.F("{0}（{1}）", policy.ShortName, ForecastText(Array.IndexOf(_policies, policy))));
            }
        for (var index = 0; index < _policies.Length; index++) scopes[index] = _policies[index].Scope;
        // 確定の重みと範囲は入力元へ渡す（本編は方針の札へ書く。方針の議題が無い期は counts が 0 のまま札を空にする）
        Source.Commit(counts, scopes, _planChoice);
        // 確定の札の「次へ」は、確定の時点の入力の次へ送る。後から入力を外しても、本編の既定（OpenNewspaper）へ落ちない
        var next = Source.Next;
        var lines = new List<string>();
        if (PolicyShown && !Source.Learning) lines.AddRange(NameLines(L.T("稟議への効き："), forecasts));
        _confirmButton.text = L.T("四半期末の新聞へ");
        _confirmButton.AddToClassList("meeting-confirm--next");
        // 期 16 は方針の札が display:none（RefreshRemaining は方針の議題の間だけ表示）なので、この字は見えない
        _remaining.text = L.T("方針は確定した");
        _remainingBadge.AddToClassList("meeting-remaining--done");
        PublishGuide();
        President.SetLine(_presidentLine, PresidentText());
        // Esc では閉じない（閉じると期末の新聞へ進むため）
        // 方針の議題が無い期の確定の札は、方針と重みの字を出さない（言い回しは発注書の外・rationale.md の最後の期の行）
        var title = PolicyShown ? L.F("方針を確定した（重み {0}）", total) : L.T("議題を確定した");
        // 印は押さなくても新聞へ進む（設計 B-9）
        President.ShowStampWindow(_root, L.T("確定"), title, lines, () => next(), escape: false, milliseconds: 2600);
    }

    // 札の 1 行は幅 400・14px。24 字（×14×1.15＝386px）までに収め、溢れる分は字下げした次の行へ送る。名前は省略しない
    private static List<string> NameLines(string prefix, List<string> names)
    {
        var lines = new List<string>();
        if (names.Count == 0)
        {
            lines.Add(L.F("{0}なし", prefix));
            return lines;
        }
        var text = prefix + names[0];
        for (var i = 1; i < names.Count; i++)
        {
            if (text.Length + 1 + names[i].Length > 24)
            {
                lines.Add(text);
                text = "　" + names[i];
            }
            else text += L.Sep + names[i];
        }
        lines.Add(text);
        return lines;
    }

    // 帯の一言は幅 400・14px で 24 字（×14×1.15＝386px）まで。画面内の内容は繰り返さず、次の操作だけを示す
    private string PresidentText()
    {
        if (Source.Learning && _prologueMeetingLine != null) return _prologueMeetingLine;
        if (_confirmed) return L.T("四半期末の新聞へ進もう。");
        if (_agendaIndex == AgendaCount)
            return _revisionQueue == null ? L.T("直す所がないか、最後に確かめよう。") : L.T("変えたい議題に印を付けよう。");
        if (_agendaIndex == 0) return FirstAgendaPresidentText(AnnualResultShown(AppHeader.Plan?.JudgedYears ?? 0) && AppHeader.Plan.LastVerdict >= 0, AppHeader.PlanWordOf(AppHeader.Plan));
        if (_agendaIndex == VoiceAgendaIndex) return VoicePresidentText();
        return L.T("案を選んで決めよう。");
    }

    private string VoicePresidentText()
    {
        if (_voiceTopicChoice >= 0) return L.T("決めたら「確認」へ。");
        return _voiceAnswerAsked ? L.T("答えを選んでから進もう。") : L.T("どちらにするか選ぼう。");
    }

    private void OpenNewspaper(int delay)
    {
        if (_newspaper != null || _newspaperOpening || _meetingPage == null) return;
        // 会議を確定せずに新聞へ来た経路でも、新聞・取締役会が読む次の期の稟議を起案しておく（1 回だけ）
        GameRun.OpenPendingPeriod();
        _newspaperOpening = true;
        _meetingPage.AddToClassList("meeting-page--newspaper-dimmed");
        _meetingPage.schedule.Execute(() =>
        {
            if (_newspaper != null) return;
            // 自社が受賞した年度末の号は、新聞を開く前に授与の場面を流す（C8・RestSceneScript.AwardScene）
            var award = Application.isPlaying ? RestSceneScript.AwardScene() : null;
            if (award != null) HqRoomScene.Play(_root, award, ShowNewspaper);
            else ShowNewspaper();
        }).StartingIn(delay);
    }

    private void ShowNewspaper()
    {
        if (_newspaper != null) return;
        _newspaper = new NewspaperView();
        _root.Add(_newspaper.Root);
        // 年度末の新聞で年度計画を達成していれば、届いた音を達成の音に替える
        var achieved = GameRun.ClosedYearPeriod > 0 && GameRun.ClosedYearPeriod == GameRun.LastResultPeriod && AppHeader.Plan?.LastVerdict == AnnualReview.VerdictAchieved;
        Sfx.Play(achieved ? Sfx.Cue.Achieve : Sfx.Cue.Chime);
        _newspaperOpening = false;
    }

    private void NavigateTo(string destination) => NavigateTo(destination, 0);

    // section は情報・統計の節（0 が会社・1 が財務）。docs 以外の行き先では使わない
    private void NavigateTo(string destination, int section)
    {
        // 本社は開くとき透けて現れる（HqProposalView.BeginEntry のフェード）。下に会議のページを残すとそのフェードの間に会議の画面が見えるので、行き先が本社・人事・情報のときは元の表示に関わらず隠す（20261104-12eae562）
        var hideMeeting = destination is "hq" or "proposals" or "hr" or "docs";
        CloseAllScreens();
        if (hideMeeting) _meetingPage.style.display = DisplayStyle.None;
        switch (destination)
        {
            case "hq":
            case "proposals":
                OpenHq();
                break;
            case "hr":
                OpenHrInfo();
                break;
            case "map":
                OpenMap();
                break;
            case "area":
                OpenMap();
                _map?.OpenArea();
                break;
            case "docs":
                OpenInfo(section);
                break;
            case "circulation":
                OpenReadCirculations();
                break;
            case "office":
                OpenOffice();
                break;
        }
    }

    // 本社の外（社内・回覧・人事情報・地図・情報）で帯の年度計画・財務の札を押したときの窓。本社の窓と同じ層を _root の一番上に出す（k30）
    private VisualElement _headerHelp;

    private void ToggleHeaderHelp(string kind)
    {
        var same = _headerHelp != null && _headerHelp.parent != null && (_headerHelp.userData as string) == kind;
        CloseHeaderHelp();
        if (same) return;
        _headerHelp = HqProposalView.BuildHeaderHelpLayer(kind, CloseHeaderHelp, () =>
        {
            CloseHeaderHelp();
            NavigateTo("docs", 1);
        });
        _headerHelp.userData = kind;
        _root.Add(_headerHelp);
    }

    private void CloseHeaderHelp()
    {
        _headerHelp?.RemoveFromHierarchy();
        _headerHelp = null;
    }

    private void CloseAllScreens()
    {
        for (var index = _root.childCount - 1; index >= 0; index--)
            if (_root[index] != _meetingPage) _root[index].RemoveFromHierarchy();
        _newspaper = null;
        _newspaperOpening = false;
        _hq = null;
        _rules = null;
        _hrInfo = null;
        _info = null;
        _map?.CloseChildScreens();
        _meetingPage.style.display = DisplayStyle.Flex;
        _meetingPage.RemoveFromClassList("meeting-page--newspaper-dimmed");
    }

    private void OpenRules()
    {
        if (_rules != null && _rules.Root.parent != null) return;
        _rules = new RulesView(CloseRules, false);
        _root.Add(_rules.Root);
    }

    private void OpenHrInfo()
    {
        if (_hrInfo != null && _hrInfo.Root.parent != null) return;
        _hrInfo = new HrInfoView();
        _root.Add(_hrInfo.Root);
    }

    private void OpenInfo(int section)
    {
        if (_info != null && _info.Root.parent != null) return;
        _info = new InfoView(openRules: OpenRules, firstSection: section);
        _root.Add(_info.Root);
    }

    private void CloseRules()
    {
        if (_rules == null) return;
        var closing = _rules;
        _rules = null;
        closing.BeginClose(() =>
        {
            if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
        });
    }

    private void OpenHq()
    {
        if (_hq != null || _newspaper != null) return;
        _hq = new HqProposalView(RequestMeetingConfirmation);
        _root.Add(_hq.Root);
        // 撮影の口 debugscenehq: 本社を初めて開いたとき、社長室の部屋の上で来客などの場面を流す
        if (DebugScene.AtHq != null && !_debugSceneAtHqPlayed)
        {
            _debugSceneAtHqPlayed = true;
            _root.schedule.Execute(() => HqRoomScene.Play(_root, RestSceneScript.Debug(DebugScene.AtHq), () => { })).StartingIn(1500);
        }
    }

    private static bool _debugSceneAtHqPlayed;

    private void RequestMeetingConfirmation()
    {
        if (_root.Q("meeting-open-confirmation") != null) return;
        _hq?.SetSecretaryShown(false);
        var copies = new List<string> { L.T("会議を開くと、今四半期の机には戻れません。") };
        // ui-policy 画面の文 2: 足りないまま押されたら何が足りないかを一言で返す（根拠 docs/showcase/rationale.md「meeting-confirm-undecided」）
        if (_hq != null && !HqProposalView.IsDecisionCommitPending && _hq.UndecidedCount > 0)
        {
            copies.Add(L.F("未決の稟議が{0}件残っています。", _hq.UndecidedCount));
            // 短縮の最後の期（期 16）は次の期が無いので、持ち越しの行は出さない
            if (!GameRun.IsTermEndPeriod(GameRun.PeriodNumber)) copies.Add(L.T("残りは翌四半期に持ち越します。"));
        }
        _root.Add(BuildStartWindow(copies, HqProposalView.IsDecisionCommitPending, OpenMeeting, CloseMeetingConfirmation));
    }

    // 経営会議を開く確認の窓（本編と序章で共用）。copies は本文の行（上から字の class の 0・1・2）。commitPending のときは「会議を開く」の代わりに記録の待ちを出す。閉じ方は close に任せる
    public static VisualElement BuildStartWindow(List<string> copies, bool commitPending, Action open, Action close)
    {
        var veil = Box("meeting-open-confirmation meeting-start-confirmation");
        // 開く前の重複の確認・閉じる・会議へ進むの 3 か所が Q(名前) で探す。名前が無いと見つからず、「机に戻る」と「×」で閉じられず進めなくなった（外の試遊の指摘・2026-10-25）
        veil.name = "meeting-open-confirmation";
        veil.RegisterCallback<PointerDownEvent>(_ => close());
        var card = Box("meeting-open-confirmation-card meeting-start-confirmation-card");
        card.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
        card.Add(Text(L.T("経営会議を開く"), "meeting-open-confirmation-title meeting-start-confirmation-title"));
        for (var i = 0; i < copies.Count; i++)
            card.Add(Text(copies[i], "meeting-open-confirmation-copy meeting-start-confirmation-copy meeting-open-confirmation-copy--" + i));
        card.Add(PaperClose.Track(c => Button("×", c, "meeting-open-confirmation-close meeting-start-confirmation-close"), close));
        card.Add(Button(L.T("机に戻る"), close, "meeting-open-confirmation-cancel meeting-start-confirmation-cancel"));
        if (commitPending)
        {
            card.Add(Text(L.T("記録完了を待っています"), "meeting-open-confirmation-wait meeting-start-confirmation-wait"));
            card.Add(Text(L.T("決裁の記録後に、会議を開けます。"), "meeting-open-confirmation-notice meeting-start-confirmation-notice"));
        }
        else
        {
            card.Add(Button(L.T("会議を開く"), open, "meeting-open-confirmation-open meeting-start-confirmation-open"));
        }
        veil.Add(card);
        return veil;
    }

    private void CloseMeetingConfirmation()
    {
        _root.Q("meeting-open-confirmation")?.RemoveFromHierarchy();
        _hq?.SetSecretaryShown(true);
    }

    private void OpenMeeting()
    {
        if (!HqProposalView.TryClosePeriod()) return;
        // 閉期で上場が成立した・通常版の勝ち（最終業績録へ進んでいる）ときは、会議を開かない
        if (GameRun.Phase == GameRun.PhaseKind.Ended) return;
        ShowClosedMeeting();
    }

    // 閉じた期の取締役会を開く（閉期の直後と、勝ちの最終業績録で「会社を続ける」を押した後）
    private void ShowClosedMeeting()
    {
        _input = MainInput();
        SyncRoom3D();
        RefreshRoomNames();
        _meetingTopic = _input.Topic;
        PendingMapTopic = null;
        _voiceTopic = VoiceTopicAllowed ? PendingVoiceTopic : null;
        PendingVoiceTopic = null;
        // 確定した会議の減らした重みは残す（DecidedVoiceChoice と合わせる）
        if (!_confirmed) RestoreVoiceDonor();
        _voiceDonor = -1;
        _voiceTopicChoice = -1;
        _voiceAnswerAsked = false;
        // 重みの既定は前の期に確定した配り（ユーザーの指摘 58597ec2「前期の重みを既定に」）。前の期の確定が無い（期 1・保存から続けた直後）ときだけ初めの配り
        var last = LastConfirmedCounts();
        if (!_confirmed && !_policyTouched && last != null)
        {
            for (var index = 0; index < _policies.Length; index++)
                if (PolicyKinds[index].Length > 0) _policies[index].Count = last[index];
            RebuildPolicies();
        }
        // 期の始めに組んだ紙は開いた状態の値のまま。閉じた後の値（閉期後の世界・閉じた年度の柱）で組み直す
        RebuildRestingSide();
        RefreshAgenda();
        _root.Q("meeting-open-confirmation")?.RemoveFromHierarchy();
        _hq?.SetSecretaryShown(true);
        CloseHq();
        CloseAllScreens();
        _meetingPage.style.display = DisplayStyle.Flex;
    }

    private void CloseHq()
    {
        if (_hq == null) return;
        var closing = _hq;
        _hq = null;
        if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
    }

    private void OpenOffice()
    {
        if (_office != null && _office.Root.parent != null) return;
        _office ??= new OfficeView(CloseOffice);
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(_office.Root);
        _office.Show();
    }

    private void CloseOffice()
    {
        if (_office == null || _office.Root.parent == null) return;
        var closing = _office;
        closing.BeginClose(() =>
        {
            if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
            _meetingPage.style.display = DisplayStyle.Flex;
        });
    }

    private void OpenMap()
    {
        if (_map != null && _map.Root.parent != null) return;
        _map ??= new MapView();
        _meetingPage.style.display = DisplayStyle.None;
        _root.Add(_map.Root);
        _map.Show();
    }

    // 回覧の行き先は本社の机の既読の一覧（段 B）。本社を開いていなければ本社へ行ってから開く
    private void OpenReadCirculations()
    {
        if (_hq == null || _hq.Root.parent == null) NavigateTo("hq");
        _hq?.OpenReadCirculations();
    }

    private static VisualElement Box(string classes)
    {
        var element = new VisualElement();
        AddClasses(element, classes);
        return element;
    }

    private static VisualElement Art(string classes)
    {
        var art = Box(classes);
        art.pickingMode = PickingMode.Ignore;
        return art;
    }

    // 力の入れ具合の丸。押せる範囲を丸の中心から横 WeightDotPitch（丸の間隔）・縦 WeightRowHeight（表の行の高さ）の箱に広げる
    private const float WeightDotPitch = 30f;
    private const float WeightRowHeight = 23f;

    private sealed class WeightDot : Button
    {
        public WeightDot(Action clickEvent) : base(clickEvent) { }

        public override bool ContainsPoint(Vector2 localPoint)
        {
            var size = layout.size;
            if (float.IsNaN(size.x) || float.IsNaN(size.y)) return base.ContainsPoint(localPoint);
            var padX = Mathf.Max(0f, (WeightDotPitch - size.x) / 2f);
            var padY = Mathf.Max(0f, (WeightRowHeight - size.y) / 2f);
            return localPoint.x >= -padX && localPoint.x <= size.x + padX && localPoint.y >= -padY && localPoint.y <= size.y + padY;
        }
    }

    private static Button Button(string text, Action action, string classes)
    {
        var button = new Button(action) { text = text };
        return Style(button, classes);
    }

    private static Button Style(Button button, string classes)
    {
        button.AddToClassList("meeting-button");
        if (!classes.Contains("meeting-person-hit") && !classes.Contains("meeting-open-confirmation-close"))
        {
            button.AddToClassList("meeting-control");
            button.AddToClassList("uss-hover");
        }
        AddClasses(button, classes);
        return button;
    }

    private static Label Text(string value, string className)
    {
        var label = new Label(value);
        label.AddToClassList("meeting-label");
        AddClasses(label, className);
        return label;
    }

    private static void Place(VisualElement element, int left, int top)
    {
        element.style.left = left;
        element.style.top = top;
    }

    private static void AddClasses(VisualElement element, string classes)
    {
        foreach (var className in classes.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}

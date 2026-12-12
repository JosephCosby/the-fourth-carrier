using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 序章「創業の 6 年」（場面 1〜6・どの場面も飛ばせる）。稟議は本編の机（HqProposalView）で、台本（PrologueScript）を口（HqProposalView.Script）から渡して出す。
// 場面 5・6 は本編の地図（MapView）と経営会議（MeetingController の紙）を、序章の入力（MapView.MapSource・MeetingController.MeetingInput）で組み直して出す。
// ここが持つのは序章の 1 つのセッション（台本・場面の間の札・帯・地図・確認の窓・案内）。完走・飛ばし・画面を外すで 1 回だけ解放する（Release）。
// 根拠: research-notes/prologue-start-small.md（調べ 1 の長さ・調べ 3 の 1 場面 1 決定・調べ 4 の飛ばす）。
// 選んだ本社と最初の支社は GameRun に一時で持つ。始まりで既定に戻し、終わり・飛ばしで書く（保存しない）。途中で抜ける口は「序章を飛ばす」だけ（rationale.md の「タイトルへ戻るのは終わりの画面だけ」）。
// Core（GameRun.World・PendingWorld・Phase）と本編の会議・地図の静的な記録には触れない。
public sealed class PrologueView
{
    // 経営会議の口（MeetingController が渡す）。Show は序章の入力で紙を見せ、Leave は見せるのを止めて本編の初めの値へ戻す
    public sealed class MeetingPort
    {
        public Action<MeetingController.MeetingInput> Show;
        // 紙を隠すだけ（入力は残す）。場面 7 の新聞へ進むときに使う。入力を外すのは Leave だけ
        public Action Hide;
        public Action Leave;
        // 案内の一言を、経営会議の下の帯の社長の欄へ出す（序章のあいだだけ）
        public Action<string> Line;
        // 方針の名前（番号から引く）。取締役会の報告の「決めたこと」に丸を置いた方針の名前を出す
        public Func<int, string> PolicyName;
    }

    private readonly Action _onDone;
    private readonly MeetingPort _meeting;
    private readonly VisualElement _root;
    private readonly VisualElement _deskHost;
    private readonly VisualElement _top;
    private readonly Label _yearTag;
    private readonly Button _skip;
    private readonly VisualElement _interlude;
    private readonly PrologueScript _script = new PrologueScript();

    private HqProposalView _desk;
    private VisualElement _skipWindow;
    // 飛ばす確認の窓を開いている間に隠した序章の中身（帯を除く）と、隠す前の表示
    private readonly List<(VisualElement Element, DisplayStyle Display)> _hiddenForSkip = new List<(VisualElement Element, DisplayStyle Display)>();
    private VisualElement _startWindow;
    private VisualElement _header;
    private MapView _map;
    // 場面 7（新聞）と場面 8（取締役会）。取締役会は新聞へ戻っても同じ画面を使い続け、記録の状態を保つ
    private NewspaperView _newspaper;
    private BoardView _board;
    private readonly PrologueBoardInput _boardInput;
    // 案内の一言（今の一手）。今の画面の下の帯の社長の欄へ ApplyGuide で出す。机の秘書の箱の一言も同じ文を受けて持つ
    private string _guideText;
    private VisualElement _deskLine;
    private int _scene;
    private bool _meetingShown;
    private bool _finished;

    public VisualElement Root => _root;
    public HqProposalView Desk => _desk;
    public int Scene => _scene;
    public PrologueScript Script => _script;
    public bool InterludeShown => _interlude.style.display != DisplayStyle.None;
    public bool MapShown => _map != null;
    public bool StartWindowShown => _startWindow != null;
    public bool MeetingShown => _meetingShown;

    public PrologueView(Action onDone, MeetingPort meeting)
    {
        _onDone = onDone;
        _meeting = meeting;
        SetChoice(GameRun.DefaultHqCity, GameRun.DefaultBranchCity, false);
        HqProposalView.Script = _script.Desk;
        _script.Desk.OnNext = AfterDesk;
        // 机の秘書の箱の一言（台本の Speech）を受けて、下の帯の社長の欄へ出す
        _script.Spoke = text => { _guideText = text; if (_deskLine != null) President.SetLine(_deskLine, text); };
        // 場面 8 の入力。職務報告の記録の後の「開始の確認へ」が Finish(true) を呼ぶ
        _boardInput = new PrologueBoardInput(_script, () => Finish(true), SetGuide);

        _root = Box("prologue");
        _root.name = "prologueView";
        ScreenTag.Mark(_root, 31, "序章");
        Parts.AttachStyle(_root);
        var sheet = Resources.Load<StyleSheet>("Prologue/Prologue");
        if (sheet == null) Debug.LogWarning("PrologueView: Prologue.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(sheet);
        // 画面を外すときに台本が机に残らないようにする（タイトルへ戻る・再読み込みの経路でも）。見せていた経営会議の紙も本編の初めの値へ戻す
        _root.RegisterCallback<DetachFromPanelEvent>(_ => Release());

        _deskHost = Box("prologue__desk");
        _root.Add(_deskHost);
        _interlude = Box("prologue__interlude");
        _root.Add(_interlude);
        _top = Box("prologue__top");
        // 帯の押しを取らない（BringToFront で帯の上に出るため）。子の「序章を飛ばす」は押せる
        _top.pickingMode = PickingMode.Ignore;
        _yearTag = Parts.MakeTag(string.Empty, Parts.TagTone.Gold);
        _yearTag.AddToClassList("prologue__year-tag");
        _top.Add(_yearTag);
        _skip = Parts.MakeButton(L.T("序章を飛ばす"), Skip, Parts.Kind.Other);
        _skip.AddToClassList("prologue__skip");
        _top.Add(_skip);
        _root.Add(_top);
        ShowInterlude(0);
    }

    // 「序章を飛ばす」は確認の窓を開く。窓の「序章を飛ばす」で初めて終わる
    private void Skip()
    {
        if (_finished || _skipWindow != null) return;
        OpenSkipWindow();
    }

    // 飛ばす確認の窓（design-v3 §4 の H・P・S と §6 の途中で序章を飛ばす）。既定へ戻ることと、本編に案内が無いことを言う。続けると×・外・Esc は閉じるだけ
    private void OpenSkipWindow()
    {
        var window = Parts.MakeWindow(L.T("序章を飛ばしますか"), CloseSkipWindow, Parts.WindowWidth.Narrow, Parts.ScrimSpan.Full);
        window.Overlay.name = "prologueSkipWindow";
        window.Body.Add(Text(L.T("序章で選んだ本社と支社の都市は、最初の都市に戻ります。"), "parts__text prologue__skip-copy"));
        window.Body.Add(Text(L.T("本編では操作の案内は出ません。"), "parts__text prologue__skip-copy"));
        var actions = Box("prologue__skip-actions");
        actions.Add(Parts.MakeButton(L.T("序章を続ける"), CloseSkipWindow, Parts.Kind.Secondary));
        actions.Add(Parts.MakeButton(L.T("序章を飛ばす"), ConfirmSkip, Parts.Kind.Other));
        window.Body.Add(actions);
        _skipWindow = window.Overlay;
        _root.Add(_skipWindow);
        // 幕は半透明なので、窓の後ろの紙や「机へ」などの押しが窓の外にのぞく。窓のあいだは帯と窓以外の場面の中身を隠し、場面の地（背景の板）は残す。閉じるときに戻す
        foreach (var scene in new List<VisualElement>(_root.Children()))
        {
            if (scene == _top || scene == _skipWindow) continue;
            foreach (var part in new List<VisualElement>(scene.Children()))
            {
                _hiddenForSkip.Add((part, part.style.display.value));
                part.style.display = DisplayStyle.None;
            }
        }
    }

    private void CloseSkipWindow()
    {
        _skipWindow?.RemoveFromHierarchy();
        _skipWindow = null;
        foreach (var (element, display) in _hiddenForSkip) element.style.display = display;
        _hiddenForSkip.Clear();
    }

    // 窓の「序章を飛ばす」。窓を外してから、既定の値で一度だけ終わる
    private void ConfirmSkip()
    {
        if (_finished) return;
        CloseSkipWindow();
        Finish(false);
    }

    // 場面の間の札（暗転）。年度の札（場面 1・2・4 の年）と、場面 5 の練習の札を出し、机へ進む。場面 6 の前は札を出さない
    private void ShowInterlude(int scene)
    {
        _scene = scene;
        DetachDesk();
        RemoveHeader();
        CloseMap();
        _interlude.Clear();
        _interlude.style.display = DisplayStyle.Flex;
        _yearTag.style.display = DisplayStyle.None;
        _skip.style.display = DisplayStyle.Flex;

        var card = Parts.MakePaper();
        card.AddToClassList("prologue__card");
        card.Add(Text(PrologueScript.TopLabel(scene), "parts__text parts__text--bold prologue__year"));
        // 年表でなく創業時の現況の表（20261202-5c23c528 の B12）
        card.Add(Text(L.T("創業時の会社の姿"), "parts__text parts__text--muted"));
        foreach (var (label, value) in _script.CompanyRows(scene, false)) card.Add(Parts.MakeRow(label, value));
        foreach (var line in NoteLines(scene)) card.Add(Text(line, "parts__text parts__text--muted prologue__note"));
        var go = Parts.MakeButton(L.T("机へ"), EnterDesk, Parts.Kind.Primary);
        go.AddToClassList("prologue__go");
        card.Add(go);
        _interlude.Add(card);
    }

    // 年表の札の但し書き。金額と年表の数は話の数（場面 1 は会議室だけの会社）。場面 5 の練習の札は練習の導入と、本編に引き継がない旨の 3 行
    private static IEnumerable<string> NoteLines(int scene)
    {
        if (scene == PrologueScript.MeetingOpenScene)
            return new[] { L.T("金額と年表の数は序章の仮の値です。"), L.T("ここからは会議と報告の練習です。"), L.T("練習の数値と判断は、本編に引き継ぎません。") };
        return scene == 0 ? new[] { L.T("会議室だけの会社です。数は仮の値です。") } : new[] { L.T("金額と年表の数は仮の値です。") };
    }

    private void EnterDesk()
    {
        if (_finished) return;
        _interlude.style.display = DisplayStyle.None;
        _yearTag.text = PrologueScript.TopLabel(_scene);
        _yearTag.style.display = DisplayStyle.Flex;
        _script.LoadScene(_scene);
        RedrawDesk();
    }

    // 机を組む（場面は変えない）。場面 5 の机は帯（本社・全国地図）を付ける
    private void RedrawDesk()
    {
        DetachDesk();
        _desk = new HqProposalView(() => { });
        _deskHost.Add(_desk.Root);
        // 机の下の帯の左に社長の一言の欄を足す（本編の机の帯は左が空いている・UI/Hq には触らず序章の机の上に置く）
        _deskLine = President.Line(_guideText ?? string.Empty);
        _deskLine.style.left = 10f;
        _deskLine.style.top = HqProposalView.FooterTop;
        _desk.Root.Add(_deskLine);
        if (_scene == PrologueScript.MeetingOpenScene) ShowHeader("hq");
    }

    // 机の「次へ」（場面 1〜4）と「経営会議を開く」（場面 5）。場面が済んだときだけ次の札へ進む
    private void AfterDesk()
    {
        if (_finished) return;
        if (_scene == PrologueScript.MeetingOpenScene)
        {
            OpenStartWindow();
            return;
        }
        // 場面 4 は回覧の閲の印まで済んでから（PrologueScript の IsDone）
        if (!_script.Done || !_script.Desk.IsDone()) return;
        ShowInterlude(_scene + 1);
    }

    private void DetachDesk()
    {
        _deskLine = null;
        if (_desk == null) return;
        _desk.Root.RemoveFromHierarchy();
        _desk = null;
    }

    // 序章の帯（本社・全国地図だけ）。場面 5 の机と地図に出す。押した行き先は GoTo が受ける
    private void ShowHeader(string selected)
    {
        RemoveHeader();
        _header = AppHeader.BuildPrologue(selected, GoTo);
        _root.Add(_header);
        SetYearTagOverHeader(true);
        _top.BringToFront();
    }

    private void RemoveHeader()
    {
        _header?.RemoveFromHierarchy();
        _header = null;
        SetYearTagOverHeader(false);
    }

    // 帯（本社・全国地図）の上に年度の札を出すときは左の余白を外す。既定の 120px のままだと札（x 132〜・字の幅 172 で約 304）が帯の「本社」（AppHeader.MainItems・x 292）に重なる（コードの位置から）
    private void SetYearTagOverHeader(bool overHeader)
    {
        if (overHeader) _yearTag.style.marginLeft = 0f;
        else _yearTag.style.marginLeft = StyleKeyword.Null;
    }

    // 帯の行き先（場面 5 の机と地図）。全国地図は地図を開き、本社は机へ戻る。経営会議の紙が出ている間は帯を押させない
    private void GoTo(string destination)
    {
        if (_finished || _meetingShown || _startWindow != null) return;
        if (destination == "map")
        {
            OpenMap();
            return;
        }
        if (_map == null && _desk != null) return;
        CloseMap();
        RedrawDesk();
    }

    // 全国地図（場面 5）。本編の地図と同じ画面を、序章の議題と序章の帯で開く。地図の数字は本編の値を読まない（—）
    private void OpenMap()
    {
        if (_map != null || _finished) return;
        DetachDesk();
        RemoveHeader();
        _map = new MapView(new MapView.MapSource
        {
            Topic = () => _script.MapTopic,
            SetTopic = _script.SetMapTopic,
            Header = () => AppHeader.BuildPrologue("map", GoTo),
            AgendaTag = PrologueScript.TopicAgendaTag,
            NationalOff = true,
        });
        _root.Add(_map.Root);
        SetYearTagOverHeader(true);
        _top.BringToFront();
        _map.Show();
    }

    private void CloseMap()
    {
        if (_map == null) return;
        _map.Dispose();
        _map = null;
        SetYearTagOverHeader(false);
    }

    // 経営会議を開く（場面 5 の机の口）。確認の窓は本編と同じ作り（BuildStartWindow）で、序章の文を出す
    private void OpenStartWindow()
    {
        if (_startWindow != null || _finished) return;
        _startWindow = MeetingController.BuildStartWindow(new List<string> { L.T("会議を開くと、この机には戻れません。") }, false, TryStartMeeting, CloseStartWindow);
        // 本編の幕は帯 2 段（80px）の下から。序章の帯は 1 段（44px）なので、幕を帯の下端から敷く（44〜80 が覆われず明るく残った・ユーザーの指摘 20261118-25889b09）
        _startWindow.style.top = 44f;
        _startWindow.style.height = 496f;
        _startWindow.Q(className: "meeting-start-confirmation-card").style.top = 127f;
        _root.Add(_startWindow);
    }

    private void CloseStartWindow()
    {
        _startWindow?.RemoveFromHierarchy();
        _startWindow = null;
    }

    // 窓の「会議を開く」。州を議題に加えていなければ、本文は変えずに理由をトーストとエラー音で返し、窓は開いたままにする（E・20261118-25889b09）
    private void TryStartMeeting()
    {
        if (_startWindow == null || _finished) return;
        if (_script.MapTopic == null)
        {
            Toast.Show(_root, PrologueScript.TopicMissingLine);
            return;
        }
        CloseStartWindow();
        StartMeeting();
    }

    // 場面 6（経営会議）。机・地図・帯を外し、本編と同じ紙を序章の入力で見せる。序章の上の札と「序章を飛ばす」は残す
    private void StartMeeting()
    {
        _scene = PrologueScript.MeetingScene;
        DetachDesk();
        RemoveHeader();
        CloseMap();
        _interlude.style.display = DisplayStyle.None;
        _yearTag.text = PrologueScript.TopLabel(_scene);
        _yearTag.style.display = DisplayStyle.Flex;
        // 見せている間は序章の背景と机の箱が経営会議の紙を押さえないようにする（押しは子の札・帯・飛ばすだけ）
        _deskHost.pickingMode = PickingMode.Ignore;
        _root.pickingMode = PickingMode.Ignore;
        _meetingShown = true;
        _script.PolicyName = _meeting.PolicyName;
        _meeting.Show(new MeetingController.MeetingInput
        {
            Topic = _script.MapTopic,
            Learning = true,
            Commit = _script.FreezeMeeting,
            Next = OnMeetingDone,
            Guide = step => SetGuide(PrologueScript.GuideText(step)),
        });
    }

    // 案内の一言（G）。場面 6 の経営会議の下に置く。閉じた後は「案内を開く」だけを同じ場所に置く
    private void SetGuide(string text)
    {
        _guideText = text;
        ApplyGuide();
    }

    // 今の画面の下の帯の社長の欄へ案内の一言を出す。出ている画面が無いときは何もしない（組むときに各画面が受け取る）
    private void ApplyGuide()
    {
        if (_meetingShown) _meeting.Line?.Invoke(_guideText);
        if (_newspaper != null) _newspaper.SetPrologueLine(_guideText);
        if (_board != null) _board.SetPrologueLine(_guideText);
    }

    // 序章の終わり（完走・飛ばし）。台本・帯・地図・窓を外し、経営会議の紙を本編の初めの値へ戻してから、次の画面へ渡す。1 回だけ
    private void Finish(bool played)
    {
        if (_finished) return;
        _finished = true;
        DetachDesk();
        RemoveHeader();
        CloseMap();
        CloseStartWindow();
        RemoveNewspaper();
        RemoveBoard();
        Release();
        if (played) SetChoice(_script.HqCity, _script.BranchCity ?? GameRun.DefaultBranchCity, true);
        else SetChoice(GameRun.DefaultHqCity, GameRun.DefaultBranchCity, false);
        _onDone();
    }

    // 場面 6 の確定の次: 経営会議の紙を隠す（入力は残す・Leave は呼ばない）。場面 7 の新聞を出す
    private void OnMeetingDone()
    {
        if (_finished || !_meetingShown) return;
        _meeting.Hide?.Invoke();
        ShowNewspaper();
    }

    // 場面 7（新聞）。練習の選びと固定の教材だけを入力元にする。「取締役会へ進む」は ShowBoard へ
    private void ShowNewspaper()
    {
        _scene = PrologueScript.NewspaperScene;
        _root.pickingMode = PickingMode.Position;
        _deskHost.pickingMode = PickingMode.Position;
        DetachBoard();
        RemoveNewspaper();
        _yearTag.text = PrologueScript.TopLabel(_scene);
        _yearTag.style.display = DisplayStyle.Flex;
        _newspaper = new NewspaperView(new PrologueNewspaperSource(_script), ShowBoard);
        _root.Add(_newspaper.Root);
        _top.BringToFront();
        SetGuide(PrologueScript.NewspaperGuideLine);
    }

    // 場面 8（取締役会）。新聞を外して、序章の入力の取締役会を出す（初めての 1 回だけ組む）
    private void ShowBoard()
    {
        if (_finished) return;
        RemoveNewspaper();
        _scene = PrologueScript.BoardScene;
        _yearTag.text = PrologueScript.TopLabel(_scene);
        _yearTag.style.display = DisplayStyle.Flex;
        if (_board == null) _board = new BoardView(ReturnToNewspaper, _boardInput);
        else _board.BeginOpen();
        _root.Add(_board.Root);
        _top.BringToFront();
        // 組んだときの案内は板の下に入るので、今の一手を出し直して案内の枠を板の上へ置く
        _boardInput.ReplayGuide();
    }

    // 取締役会の「新聞へ」。板を閉じてから新聞を出す（板と記録の状態は残す）
    private void ReturnToNewspaper()
    {
        if (_finished || _board == null) return;
        var closing = _board;
        closing.BeginClose(() =>
        {
            if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
            if (!_finished && _board == closing) ShowNewspaper();
        });
    }

    private void RemoveNewspaper()
    {
        _newspaper?.Root.RemoveFromHierarchy();
        _newspaper = null;
    }

    private void DetachBoard() => _board?.Root.RemoveFromHierarchy();

    private void RemoveBoard()
    {
        DetachBoard();
        _board = null;
    }

    // 序章の状態を外す（完走・飛ばし・画面を外す）。台本の口と、見せていた経営会議の紙を本編へ戻す。2 回目以降は何もしない
    private void Release()
    {
        if (ReferenceEquals(HqProposalView.Script, _script.Desk)) HqProposalView.Script = null;
        if (!_meetingShown) return;
        _meetingShown = false;
        _meeting?.Leave?.Invoke();
    }

    private static void SetChoice(string hq, string branch, bool played)
    {
        GameRun.PrologueHqCity = hq;
        GameRun.PrologueBranchCity = branch;
        GameRun.ProloguePlayed = played;
    }

    private static VisualElement Box(string cls)
    {
        var box = new VisualElement();
        box.AddToClassList(cls);
        return box;
    }

    private static Label Text(string text, string classes)
    {
        var label = new Label(text) { pickingMode = PickingMode.Ignore };
        foreach (var name in classes.Split(' ')) label.AddToClassList(name);
        return label;
    }
}

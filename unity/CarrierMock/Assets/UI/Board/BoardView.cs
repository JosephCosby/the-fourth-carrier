using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Governance;
using UnityEngine;
using UnityEngine.Rendering;
using UnityEngine.UIElements;

public sealed class BoardView
{
    private const int OpenCloseMilliseconds = 200;
    private const int DocumentTurnMilliseconds = 200;
    private const int StampMilliseconds = 200;
    private readonly BoardInput _in;
    private readonly Action _returnToNewspaper;
    private readonly VisualElement _root;
    private VisualElement _heading;
    private VisualElement _shelf;
    private VisualElement _hall;
    private VisualElement _docRegion;
    private VisualElement _documentHost;
    private VisualElement _docControls;
    private VisualElement _currentDocument;
    private VisualElement _docText;
    private VisualElement _docPlate;
    private VisualElement _detailScrim;
    private VisualElement _detailPlate;
    private VisualElement _hallPlate;
    private VisualElement _docStamp;
    private VisualElement _detail;
    private VisualElement _footer;
    private VisualElement _presidentLine;
    // 序章の案内の一言（今の一手）。入ると社長の欄の字になる（本編は null）
    private string _prologueLine;
    private RulesView _rules;
    private MotionFlag _closing;
    private MotionFlag _documentTurning;
    private bool _reportRecorded;
    private bool _detailOpen;
    private bool _planView;
    // 議題 03（代表取締役の解職）の議案の紙。年度計画の板と同じく詳細の欄に出す（BoardItem にしない・三項演算子が Revision 扱いになるため）
    private bool _motionView;
    private BoardItem _selected = BoardItem.Report;
    private BoardDecision _decision;
    private BoardPage _page = BoardPage.Summary;
    private int _directorIndex = -1;
    private string _notice = string.Empty;
    private Label _bandNotice;
    private VisualElement _bandPlate;
    // 取締役会待ちの議事（閉じた期の次の世界の稟議）。開いたときに並べ、可決・否決・継続審議の結果を持つ
    private readonly List<ProposalBridge.BoardWaitingItem> _waiting;
    private readonly Dictionary<int, string> _waitingOutcome = new Dictionary<int, string>();
    // 取締役会待ちの札に出している稟議の位置（「次の札 ›」で送る）。札は 1 枚だけ出す（棚の高さを増やさないため・発注書 1）
    // 押した取締役会待ちの稟議の Id（無いときは null）。下の紙はこの稟議の紙になり、採決・持ち越しは紙に出す（人の指示 20261202-248a6593）
    private int? _waitingSelected;
    // 背景と人は経営会議と同じ 3D の部屋（手前固定・人数 4）。部屋は一度だけ組んで保持し、組めないときは今の 2D の画面のまま
    private bool _room3DActive;
    private static MeetingRoom _room3D;
    private static RenderTexture _room3DPicture;
    private static RoomRough _rough;
    // 描き直しに失敗して外したラフ画の処理。複製のメッシュを部屋の解放まで持つ（ReleaseRough で消す）
    private static RoomRough _roughRetired;
    private static bool _room3DFailed;
    private static readonly Dictionary<string, Rect> Room3DHits = new Dictionary<string, Rect>();
    private static (string Name, Rect Spot)[] Room3DCards = Array.Empty<(string Name, Rect Spot)>();
    // 札の有無（MeetingRoomBuilder.PresenceKey）。変わったら部屋を組み直す（序章は相原の札が無い・本編は有る）
    private static string _room3DKey;
    // 経営会議の部屋（MeetingRoomView・層 30）は起動の最初から静的に残るため、取締役会の部屋は別の層（29）に組む。同じ層だと互いの板が絵に映る
    private const int Room3DLayer = 29;
    private const int Room3DWidth = 1920;
    private const int Room3DHeight = 1080;
    private static readonly SeatLayout RoomSeats = new SeatLayout(2, 1, true, SeatAnchor.Front);
    private static readonly string[] RoomSeatNames = { "enomoto", "mizuno", "aihara", "kuze" };
    public static IEnumerable<string> RoomPeople => RoomSeatNames;
    // 押せる領域と吹き出しを置く順（奥の人から。手前の人を上にする）
    private static readonly string[] RoomPeopleOrder = { "kuze", "mizuno", "enomoto", "aihara" };
    // 3D の部屋のときの札の列（出席・投票・必要票・状態）。右端・上端（960×540）と行の間隔
    private const float BandRight = 944f;
    private const float BandTop = 110f;
    private const float BandStep = 28f;

    private enum BoardItem { Report, Revision }
    private enum BoardDecision { None, ConfirmDeferred, Passed, Rejected, Deferred }
    // 議題 02 の採決の票（賛成・反対）
    private int _ruleYes;
    private int _ruleNo;
    // 採決のときの案の行（採決の後に案を編集しても、議事録は採決した案のまま残す）
    private List<string> _votedRows;
    private string TallyText() => L.F("賛成 {0}・反対 {1}", _ruleYes, _ruleNo);
    private enum BoardPage { Summary, Body, Rules, Evidence, Materials, Remarks, Tally, Record }

    private static string Amount(float amount) => amount.ToString("0.0", CultureInfo.InvariantCulture);

    private string PersonName(Director director) => _in.PersonName(director.Portrait);

    private string[] ReportDetail(Director director)
    {
        if (PersonName(director) != PersonNames.Show("久世 修")) return director.ReportDetail;
        var detail = new List<string> { director.ReportDetail[0] };
        if (_in.CountOutcomes(L.T("保留")) > 0) detail.Add(L.T("保留した稟議の期限と理由も記録が必要です。"));
        detail.Add(director.ReportDetail[1]);
        return detail.ToArray();
    }

    // 根拠: 設計 WP6 §6.2（議題 02 の数字は提出値から作る）
    // Editor の検査（RulesBoardFlowCheck・RulesSessionCheck）が static の 1 引数で反射するので、口は static のまま本編の入力元で引く
    private static string[] RevisionDetailOf(Director director) => RevisionDetailFrom(BoardMainInput.Shared, director);

    private static string[] RevisionDetailFrom(BoardInput src, Director director)
    {
        if (src.PersonName(director.Portrait) != PersonNames.Show("朝倉 透")) return director.RevisionDetail;
        var detail = new List<string> { director.RevisionDetail[0], director.RevisionDetail[1] };
        detail.AddRange(src.RuleRemarkRows());
        detail.Add(director.RevisionDetail[2]);
        return detail.ToArray();
    }

    private sealed class Director
    {
        public readonly string Role;
        public readonly string Portrait;
        public readonly string ReportRemark;
        public readonly string RevisionRemark;
        public readonly string[] ReportDetail;
        public readonly string[] RevisionDetail;

        public Director(
            string role,
            string portrait,
            string reportRemark,
            string revisionRemark,
            string[] reportDetail,
            string[] revisionDetail)
        {
            Role = role;
            Portrait = portrait;
            ReportRemark = reportRemark;
            RevisionRemark = revisionRemark;
            ReportDetail = reportDetail;
            RevisionDetail = revisionDetail;
        }
    }

    private static readonly Director[] Directors =
    {
        new Director(
            L.T("代表取締役社長"),
            "asakura",
            L.T("支出と成果を分けて報告"),
            L.T("専決の割合の改定を説明"),
            new[] { L.T("支出は決算に記録します。"), L.T("成果が出ていない稟議は達成に含めません。"), L.T("確保済みは翌四半期へ引き継ぎます。") },
            new[] { L.T("今の割合と改定案を並べて見ていただきます。"), L.T("役職ごとの割合は表のとおりです。"), L.T("上場と大きな料金の変更は社長に残します。") }),
        new Director(
            L.T("取締役・財務担当"),
            "mizuno",
            L.T("支出と確保済みの残りを確認"),
            L.T("限度額は売上で変わる"),
            new[] { L.T("四半期初めの現金と確保済みを確認しました。"), L.T("今四半期の支出は決算に記録済みです。"), L.T("翌四半期に持ち越す確保済みを議事録に残します。") },
            new[] { L.T("割合で専決の限度額が決まります。"), L.T("限度額は売上で四半期ごとに変わります。"), L.T("資金の欄は課長には任せません。") }),
        new Director(
            L.T("取締役・事業担当"),
            "enomoto",
            L.T("執行状況を確認"),
            L.T("社長の机が軽くなる"),
            new[] { L.T("決裁の内訳は議事録で読めます。"), L.T("稟議の記録は本文と議事録で読めます。"), L.T("成果は、結果が出てから別に評価します。") },
            new[] { L.T("限度額までの稟議は役職者が決めます。"), L.T("社長の机に来る稟議が減ります。"), L.T("専決した稟議は回覧で読めます。") }),
        new Director(
            L.T("社外取締役"),
            "kuze",
            L.T("結果待ちの成果を確認"),
            L.T("期限超過は増えませんか"),
            new[] { L.T("成果が出ていない稟議を達成に数えないでください。"), L.T("支出と成果の区別を議事録で確認します。") },
            new[] { L.T("割合の違いで期限超過が増えないかを確認します。"), L.T("どの役職の割合が変わるのかを明示してください。"), L.T("比べてから判断します。") }),
        new Director(
            L.T("社外取締役"),
            "aihara",
            L.T("保留した稟議の期限も記録"),
            L.T("留保事項を変えず記録"),
            new[] { L.T("保留した稟議の期限と理由を記録してください。"), L.T("報告は決算を変えません。"), L.T("翌四半期の確認先を議事録に残します。") },
            new[] { L.T("社長留保の事項は変えないでください。"), L.T("専決した稟議も回覧で確認します。"), L.T("議事録に残します。") })
    };

    public VisualElement Root => _root;

    public BoardView(Action returnToNewspaper) : this(returnToNewspaper, BoardMainInput.Shared)
    {
    }

    public BoardView(Action returnToNewspaper, BoardInput input)
    {
        _in = input;
        _waiting = _in.WaitingItems();
        // 期を閉じる前に採決した議事は可決（否決）の記録として出し、採決・持ち越しの釦は出さない（判断 20261205-9e72ba8d の 1）
        foreach (var item in _waiting)
            if (item.Resolved) _waitingOutcome[item.Id] = item.Passed ? L.T("可決") : L.T("否決");
        _returnToNewspaper = returnToNewspaper;
        _root = Box("board");
        ScreenTag.Mark(_root, 16, "取締役会");
        _root.name = "boardView";
        HoverTint.Attach(_root);
        var stylesheet = Resources.Load<StyleSheet>("Board/Board");
        if (stylesheet == null)
            Debug.LogWarning("BoardView: Board.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        Build();
        BeginOpen();
    }

    public void BeginOpen()
    {
        _closing = false;
        _root.schedule.Execute(StartOpen).StartingIn(1);
    }

    public void BeginClose(Action completed)
    {
        if (_closing) return;
        _closing = true;
        _root.experimental.animation.Start(1f, 0f, OpenCloseMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, 12f * (1f - t));
            SetDeskOffset(10f * t, 7f * t, -8f * t);
        }).OnCompleted(() => completed?.Invoke());
    }

    private void StartOpen()
    {
        if (_closing) return;
        _root.experimental.animation.Start(0f, 1f, OpenCloseMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, 12f * (1f - t));
            SetDeskOffset(-10f * (1f - t), -7f * (1f - t), 8f * (1f - t));
        }).OnCompleted(() =>
        {
            ClearDeskOffset();
            // 取締役会の部屋と紙が見えてから議長の場面へ入る（開いてすぐ暗転すると、どこで何が始まったか分からなかった・ユーザーの一言 2026-11-27「動線と切り替わりとかが終わってる」）
            _root.schedule.Execute(TryPlayOpeningScene).StartingIn(Mathf.RoundToInt(OpeningSceneDelay * 1000f));
        });
    }

    // 開いてから議長の場面に入るまでの間（秒）。期の切り替えの幕の「回り終えてから」の止まり（PeriodTransition.HoldSeconds 0.25）より長く、部屋を見て取れる長さ。決める資料は無い
    private const float OpeningSceneDelay = 1.2f;

    // 開いた直後の議長の場面（最終通知・年度計画の判定の講評）。部屋の絵が無いとき・再生していないとき（Editor の検査）・序章は流さず、紙だけで進む
    private void TryPlayOpeningScene()
    {
        if (_closing || _documentTurning || !Application.isPlaying || _root.Q(DismissalVoteMovie.LayerName) != null) return;
        var scene = ChairSceneOf(_in.OpeningScene);
        if (scene != null) PlayChairScene(scene, null);
    }

    private ChairSceneScript.Scene ChairSceneOf(Func<Func<string, string>, Func<string, bool>, ChairSceneScript.Scene> ask) =>
        _room3DActive && _room3DPicture != null ? ask(_in.PersonName, key => Room3DHits.ContainsKey(key)) : null;

    // 採決の演出と同じ流し方。曲は最終通知だけ（採決と同じ vote）。done は最後の暗転が済んだとき（画面を替えるならここで）
    private void PlayChairScene(ChairSceneScript.Scene scene, Action done)
    {
        var music = scene.Kind == ChairSceneScript.Kind.FinalNotice ? "vote" : null;
        new DismissalVoteMovie(_root, _room3DPicture, Room3DHits, scene.Beats, reveal =>
        {
            done?.Invoke();
            reveal();
        }, new DismissalVoteMovie.Staging(music, 0.3f, 0.5f, scene.Skippable), Parts.RoomNameTags(Room3DCards, key => _in.PersonName(key))).Play();
    }

    private void SetDeskOffset(float shelfOffset, float docOffset, float hallOffset)
    {
        if (_shelf != null) _shelf.style.translate = new Translate(shelfOffset, 0f);
        if (_docRegion != null) _docRegion.style.translate = new Translate(0f, docOffset);
        if (_hall != null) _hall.style.translate = new Translate(hallOffset, 0f);
    }

    private void ClearDeskOffset()
    {
        _root.style.opacity = StyleKeyword.Null;
        _root.style.translate = StyleKeyword.Null;
        if (_shelf != null) _shelf.style.translate = StyleKeyword.Null;
        if (_docRegion != null) _docRegion.style.translate = StyleKeyword.Null;
        if (_hall != null) _hall.style.translate = StyleKeyword.Null;
    }

    private void Build()
    {
        _root.Clear();
        _room3DActive = TryBuildRoom3D(RoomLabels());
        if (_room3DActive && !_screenPainted) PaintScreenLogo();
        if (_room3DActive) _root.Add(BuildBackdrop());
        _root.Add(AppHeader.BuildSpecial("record", L.T("← 新聞を読み直す"), RequestReturn, string.Empty, _in.HeaderStatus));
        _heading = Box("board__heading");
        _root.Add(_heading);
        _root.Add(Plate(16f, 92f, 172f, 392f));
        _shelf = Box("board__shelf");
        _root.Add(_shelf);
        _hallPlate = Plate(200f, 92f, 744f, 160f);
        _root.Add(_hallPlate);
        _hall = Box("board__hall");
        if (_room3DActive)
        {
            _hall.AddToClassList("board__hall--room");
            _hall.pickingMode = PickingMode.Ignore;
        }
        _root.Add(_hall);

        _docPlate = Plate(200f, 264f, 744f, 220f);
        _root.Add(_docPlate);
        _docRegion = Box("board__doc-region");
        _documentHost = Box("board__doc-host");
        _currentDocument = BuildDocument();
        _documentHost.Add(_currentDocument);
        _docRegion.Add(_documentHost);
        _docRegion.Add(Button(string.Empty, OpenCurrentDetail, "board__doc-open"));
        _docControls = Box("board__abs");
        _docControls.style.left = 0f;
        _docControls.style.top = 0f;
        _docControls.style.width = 744f;
        _docControls.style.height = 176f;
        _docControls.pickingMode = PickingMode.Ignore;
        _docRegion.Add(_docControls);
        _reportBox = BuildPracticeReport();
        _docRegion.Add(_reportBox);
        _root.Add(_docRegion);

        _detailScrim = Box("board__scrim");
        _root.Add(_detailScrim);

        _detailPlate = Plate(200f, 92f, 744f, 392f);
        _root.Add(_detailPlate);
        _detail = Box("board__detail");
        _root.Add(_detail);
        _footer = Box("board__footer");
        _root.Add(_footer);
        // 状況の行は部屋の絵（_hall・_hallPlate）より前に出すため、Build の最後に足す。位置は Board.uss の board__band-notice
        _bandPlate = Box("board__band-notice");
        _bandPlate.pickingMode = PickingMode.Ignore;
        _bandNotice = Text(string.Empty, "board__band-notice-text");
        _bandNotice.pickingMode = PickingMode.Ignore;
        _bandPlate.Add(_bandNotice);
        _root.Add(_bandPlate);
        RefreshAll();
    }

    private void RefreshAll()
    {
        PopulateHeading();
        PopulateShelf();
        PopulateHall();
        PopulateDocControls();
        PopulateDetail();
        PopulateFooter();
        var browse = _detailOpen ? DisplayStyle.None : DisplayStyle.Flex;
        var open = _detailOpen ? DisplayStyle.Flex : DisplayStyle.None;
        _hall.style.display = browse;
        _hallPlate.style.display = _room3DActive ? DisplayStyle.None : browse;
        _docRegion.style.display = browse;
        _reportBox.style.display = _selected == BoardItem.Report && !_waitingSelected.HasValue ? DisplayStyle.Flex : DisplayStyle.None;
        _docPlate.style.display = browse;
        _detail.style.display = open;
        _detailScrim.style.display = open;
        _detailPlate.style.display = open;
        _bandNotice.text = _notice;
        _bandPlate.style.display = _notice.Length > 0 ? DisplayStyle.Flex : DisplayStyle.None;
        _in.Refreshed(_reportRecorded);
    }

    private void PopulateHeading()
    {
        _heading.Clear();
        var title = Text(L.T("取締役会"), "board__heading-title board__bold");
        _heading.Add(title);
        var period = Text(_in.HeadingText, "board__heading-period");
        _heading.Add(period);
        // 日付の左は日本語の題の幅に合わせた固定（184）。日本語以外は題が長く（英語で約 200px）日付に重なるので、題の右に付ける
        if (!L.IsJapanese)
            title.RegisterCallback<GeometryChangedEvent>(_ => period.style.left = title.layout.xMax + 12f);
    }

    private void PopulateShelf()
    {
        _shelf.Clear();
        _shelf.Add(Text(L.F("必要な手続き {0}/{1}", ClosedCount(), TotalAgendaCount()), "board__shelf-heading board__bold"));
        var cards = new List<(VisualElement Card, ShelfKind Kind)> { (AgendaItem(BoardItem.Report, ReportAgendaTitle, L.T("報告して記録")), ShelfKind.Report) };
        if (_in.RevisionRequired) cards.Add((AgendaItem(BoardItem.Revision, RevisionAgendaTitle, L.T("決議で決める")), ShelfKind.Revision));
        if (HasDismissalItem) cards.Add((DismissalItem(), ShelfKind.Dismissal));
        if (_in.WaitingAgendaShown)
            for (var i = 0; i < _waiting.Count; i++) cards.Add((WaitingItem(_waiting[i], WaitingAgendaNumber(i)), ShelfKind.Waiting));
        if (_in.PlanShown) cards.Add((Text(L.T("閲覧資料"), "board__shelf-heading board__bold"), ShelfKind.Heading));
        if (_in.PlanShown) cards.Add((PlanItem(), ShelfKind.Plan));
        // 議題が増えても札を詰めずに積み、列を縦にスクロールにする（いくつ議題があるか、下へ続くかが分かる・人の指示 20261202-248a6593）
        var geometry = ShelfGeometry(cards.ConvertAll(card => card.Kind));
        var scroll = new ScrollView(ScrollViewMode.Vertical);
        scroll.AddToClassList("parts-scroll");
        scroll.AddToClassList("board__shelf-scroll");
        Parts.AttachStyle(scroll);
        scroll.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        var bottom = 0f;
        for (var i = 0; i < cards.Count; i++)
        {
            cards[i].Card.style.top = geometry[i].Top - ShelfTop;
            cards[i].Card.style.height = geometry[i].Height;
            scroll.Add(cards[i].Card);
            bottom = geometry[i].Top - ShelfTop + geometry[i].Height;
        }
        scroll.contentContainer.style.height = bottom + ShelfScrollPadBottom;
        _shelf.Add(scroll);
        // 開き直しても押した札が見えるように、選んだ待ちの札まで送る
        var chosen = _waitingSelected.HasValue ? _waiting.FindIndex(item => item.Id == _waitingSelected.Value) : -1;
        if (chosen >= 0) scroll.schedule.Execute(() => scroll.ScrollTo(cards.Find(card => card.Card.userData is int id && id == _waitingSelected).Card));
    }

    // 列のスクロールの下の余白（最後の札の影が切れない）
    private const float ShelfScrollPadBottom = 8f;

    // 待ちの稟議の議題の番号。01 職務報告・02 改定議案（あれば）・解職の議案（あれば）の後ろに並べる。2 桁の書式（10 件目で崩さない）
    private int WaitingAgendaNumber(int index) => 1 + (_in.RevisionRequired ? 1 : 0) + (HasDismissalItem ? 1 : 0) + index + 1;

    private static string AgendaNumber(int number) => number.ToString("00", System.Globalization.CultureInfo.InvariantCulture);

    // 棚の札の並び。札の上端と高さは、上から並べたこの順で付ける（Board.uss には書かない）。値は期 1・期 16 の既存の位置と同じ
    private const float ShelfTop = 32f;
    // 札はスクロールの中身に積むので、札の style.top は棚の上端からでなくスクロールの上端から。検査は棚の座標に戻すときこの値を足す
    public const float ShelfScrollTop = ShelfTop;
    private const float ShelfCardHeight = 82f;
    // 03 と、下に 03 か取締役会待ちの札がある 02。棚の高さ 392 に収めるための高さ
    private const float ShelfShortCardHeight = 68f;
    // 年度計画の札（03 のある板）。下のチュートリアルの札（板の上端 450）より上に収める
    private const float ShelfPlanLowHeight = 60f;
    private const float ShelfHeadingHeight = 21f;
    private const float ShelfGapBelowReport = 4f;
    private const float ShelfCardGap = 8f;
    // 02 の下に見出しが続くとき（期 1 の見出しの位置）
    private const float ShelfGapBelowRevisionToHeading = 10f;
    private const float ShelfGapHeadingToPlan = 3f;
    private const float ShelfGapHeadingToPlanLow = 7f;

    private enum ShelfKind { Report, Revision, Dismissal, Waiting, Heading, Plan }

    // 札を上から積んだ上端と高さ。次の札の上端は、今の札の下端に間隔を足した位置
    private static List<(float Top, float Height)> ShelfGeometry(List<ShelfKind> kinds)
    {
        var dismissal = kinds.Contains(ShelfKind.Dismissal);
        var geometry = new List<(float Top, float Height)>(kinds.Count);
        var y = ShelfTop;
        for (var i = 0; i < kinds.Count; i++)
        {
            var kind = kinds[i];
            var below = i + 1 < kinds.Count ? kinds[i + 1] : kind;
            var height = kind switch
            {
                ShelfKind.Revision => below == ShelfKind.Dismissal || below == ShelfKind.Waiting ? ShelfShortCardHeight : ShelfCardHeight,
                ShelfKind.Dismissal => ShelfShortCardHeight,
                ShelfKind.Report => ShelfCardHeight,
                ShelfKind.Waiting => ShelfCardHeight,
                ShelfKind.Heading => ShelfHeadingHeight,
                ShelfKind.Plan => dismissal ? ShelfPlanLowHeight : ShelfCardHeight,
                _ => ShelfCardHeight,
            };
            geometry.Add((y, height));
            var gap = kind switch
            {
                ShelfKind.Report => ShelfGapBelowReport,
                ShelfKind.Revision => below == ShelfKind.Heading ? ShelfGapBelowRevisionToHeading : ShelfCardGap,
                ShelfKind.Heading => dismissal ? ShelfGapHeadingToPlanLow : ShelfGapHeadingToPlan,
                _ => ShelfCardGap,
            };
            y += height + gap;
        }
        return geometry;
    }

    // 02 の下に 03 か取締役会待ちの札があるか（ShelfGeometry が 02 を 68 に詰める条件と同じ）
    private bool ShelfBelowRevision => HasDismissalItem || (_in.WaitingAgendaShown && _waiting.Count > 0);

    // 期 16（02 も取締役会待ちの札も出ない板）の年度計画の札の上端と下端（GameRunCheck の (z3) が実際の板と照合する）
    public static float LastTermPlanTop(bool hasDismissal)
    {
        var geometry = ShelfGeometry(LastTermKinds(hasDismissal));
        return geometry[geometry.Count - 1].Top;
    }

    public static float LastTermPlanBottom(bool hasDismissal)
    {
        var geometry = ShelfGeometry(LastTermKinds(hasDismissal));
        var plan = geometry[geometry.Count - 1];
        return plan.Top + plan.Height;
    }

    private static List<ShelfKind> LastTermKinds(bool hasDismissal) => hasDismissal
        ? new List<ShelfKind> { ShelfKind.Report, ShelfKind.Dismissal, ShelfKind.Heading, ShelfKind.Plan }
        : new List<ShelfKind> { ShelfKind.Report, ShelfKind.Heading, ShelfKind.Plan };

    private VisualElement AgendaItem(BoardItem item, string title, string kind)
    {
        var button = new Button(() => Select(item));
        button.AddToClassList("board__agenda-item");
        button.AddToClassList("board__button");
        button.AddToClassList("uss-hover");
        button.AddToClassList(item == BoardItem.Report ? "board__agenda-item--report" : "board__agenda-item--revision");
        if (item == BoardItem.Revision && ShelfBelowRevision) button.AddToClassList("board__agenda-item--stacked");
        // 待ちの札を開いているあいだ _selected は 01 のままなので、待ちの札を選んでいるときは 01・02 を選択の色にしない（両方が同じ水色で開いている札が分からなかった・検収 A66）
        if (_selected == item && !PlanShown && !MotionShown && !_waitingSelected.HasValue) button.AddToClassList("board__agenda-item--selected");
        button.Add(Text(title, "board__agenda-title board__bold"));
        // 見比べ ab275o 場面 3 で、副題があると何をする札か分かると言われた（「未記録」「未投票」だけでは足りない）
        button.Add(Text(kind, "board__agenda-kind"));
        var stamp = Stamped(Icon("board__agenda-stamp board__stamp"));
        stamp.EnableInClassList("board__stamp--done", ItemClosed(item));
        stamp.EnableInClassList("board__agenda-stamp--pending", !ItemClosed(item));
        button.Add(stamp);
        var status = item == BoardItem.Report
            ? (ItemClosed(item) ? L.T("記録済み") : L.T("未記録"))
            : (ItemClosed(item) ? L.T("決議済み") : L.T("未決議"));
        // 「未決」は Terms の置き換え（未決→判断待ち）から外す（議題 02 の字）
        button.Add(Text(status, item == BoardItem.Report ? "board__agenda-status" : "board__agenda-status " + Terms.NoConvertClass));
        return button;
    }

    private bool PlanShown => _planView && _detailOpen;

    private VisualElement PlanItem()
    {
        var button = new Button(OpenPlan);
        button.AddToClassList("board__agenda-item");
        button.AddToClassList("board__button");
        button.AddToClassList("uss-hover");
        button.AddToClassList("board__agenda-item--plan");
        if (HasDismissalItem) button.AddToClassList("board__agenda-item--plan-low");
        if (PlanShown) button.AddToClassList("board__agenda-item--selected");
        button.Add(Text(AppHeader.PlanWordOf(_in.Plan) == L.T("中計") ? L.T("中期経営計画") : L.T("年度計画"), "board__agenda-title board__bold"));
        // 押せる札の印（添付の資料 › と同じ・ui-policy 原則 1）。札の文字は変えない
        button.Add(Text("›", "board__plan-open board__bold"));
        var seal = PlanSeal();
        if (seal != null) button.Add(Text(seal, "board__plan-seal board__bold"));
        else button.AddToClassList("board__agenda-item--plan-bare");
        return button;
    }

    // 年度計画の印は段階の語（GS §1.3）。平常は印を出さず、慣らしの年に予告の印は出さない（GS:38）
    private string PlanSeal()
    {
        var plan = _in.Plan;
        // 短縮の最後の期を閉じた後は次の年度の計画なので、印も出さない（BuildPlan と同じ・rationale.md の最後の期の行）
        if (plan == null || _in.IsFinalTerm || plan.Stage == 0 || (plan.IsTrainingYear && plan.Stage >= 2)) return null;
        return AppHeader.StageWord(plan.Stage);
    }

    // 議題 03 は議案が出た取締役会だけ。採決の後も閉じた数に数える（Astra 11）
    private bool HasDismissalItem => _in.Plan is { } plan && (plan.MotionPending || plan.LastMotion.Valid);

    private bool DismissalClosed => _in.Plan is { } plan && !plan.MotionPending && plan.LastMotion.Valid;

    private bool MotionShown => _motionView && _detailOpen;

    // 議題 03 の行。未採決・可決・否決の 3 状態（Core の議案の結果から読む）
    private VisualElement DismissalItem()
    {
        var button = new Button(OpenMotion);
        button.AddToClassList("board__agenda-item");
        button.AddToClassList("board__button");
        button.AddToClassList("uss-hover");
        // 03 は 02 の下に置く（02 と同じ型の --revision は付けない）
        button.AddToClassList("board__agenda-item--dismissal");
        button.AddToClassList("board__agenda-item--stacked");
        if (MotionShown) button.AddToClassList("board__agenda-item--selected");
        button.Add(Text(L.F("0{0} 代表取締役の解職", DismissalAgendaNumber), "board__agenda-title board__bold"));
        button.Add(Text(L.T("取締役会で採決"), "board__agenda-kind"));
        var stamp = Stamped(Icon("board__agenda-stamp board__stamp"));
        stamp.EnableInClassList("board__stamp--done", DismissalClosed);
        stamp.EnableInClassList("board__agenda-stamp--pending", !DismissalClosed);
        button.Add(stamp);
        button.Add(Text(MotionStatusWord(), "board__agenda-status"));
        return button;
    }

    private string MotionStatusWord()
    {
        var plan = _in.Plan;
        if (plan == null) return string.Empty;
        if (plan.MotionPending) return L.T("未採決");
        if (!plan.LastMotion.Valid) return string.Empty;
        return plan.LastMotion.Passed ? L.T("可決") : L.T("否決");
    }

    private void OpenMotion()
    {
        if (_closing || _documentTurning) return;
        var opening = !_detailOpen;
        _motionView = true;
        _planView = false;
        _page = BoardPage.Summary;
        _detailOpen = true;
        RefreshAll();
        if (opening) Scrim.Apply(_detailScrim, CloseDetail);
    }

    // 採決を受ける。可決なら GameRun が終わりへ移して通知を出す（MeetingController が敗北の三択を開く）。否決なら議事は閉じる
    private void ResolveMotion()
    {
        if (_closing || _documentTurning || _root.Q(DismissalVoteMovie.LayerName) != null) return;
        // 部屋の絵があれば採決の演出を流し、最後の暗転の後に確定する（演出の票は Core の DirectorVotes を先に読む・確定も同じ規則）
        var votes = _in.MotionVotes(out var passed);
        var plan = _in.Plan;
        if (votes != null && plan != null && _room3DActive && _room3DPicture != null)
        {
            var beats = DismissalVoteScript.Build(plan.MotionReason, _in.ForcedMotion, _in.ReasonDistrust, _in.ReasonLoss, _in.ReasonCash, DismissalAgendaNumber,
                votes, passed, VoteOrder(), _in.PersonName, _in.ReasonScandal);
            new DismissalVoteMovie(_root, _room3DPicture, Room3DHits, beats, reveal =>
            {
                ConfirmMotion();
                if (!_in.IsGameEnded) reveal();
            }, null, Parts.RoomNameTags(Room3DCards, key => _in.PersonName(key))).Play();
            return;
        }
        ConfirmMotion();
    }

    // 演出でカメラが回る順: 議長を除く取締役を、画面の左から
    private static List<string> VoteOrder()
    {
        var order = new List<string>();
        foreach (var portrait in DismissalVoteScript.DirectorPortraits)
            if (portrait != DismissalVoteScript.Chair && Room3DHits.ContainsKey(portrait)) order.Add(portrait);
        order.Sort((a, b) => Room3DHits[a].center.x.CompareTo(Room3DHits[b].center.x));
        return order;
    }

    private void ConfirmMotion()
    {
        _in.ResolveDismissal();
        // 可決で終わりへ移ったときは、開いた三択の画面の下で取締役会を描き直さない
        if (_in.IsGameEnded) return;
        // 期 16 は最後の議事を閉じたら記録の頁を開く（RecordReport と同じ判定・根拠は rationale.md の期 16 の行）。OpenPage は _motionView を戻さないので、先に下ろす
        if (_in.IsLastTerm && ClosedCount() == TotalAgendaCount())
        {
            _motionView = false;
            ShowRecord();
            return;
        }
        RefreshAll();
    }

    private void AddMotionFooter(VisualElement footer)
    {
        var plan = _in.Plan;
        if (plan == null) return;
        if (plan.MotionPending) footer.Add(Button(L.T("採決に入る"), ResolveMotion, "board__footer-primary"));
        else if (plan.LastMotion.Valid) footer.Add(Text(L.T("採決は記録済み"), "board__footer-state"));
    }

    private string MotionPresidentText()
    {
        var plan = _in.Plan;
        return plan != null && plan.MotionPending ? L.T("議案を読んでから採決に入ろう。") : L.T("採決の結果を見よう。");
    }

    // 議案の紙。理由（GS:52・§1.3）と発議の台詞（GS §4.1 の発議の行をそのまま）。採決の結果は人数だけ出す（GS:229・信任値と個別の票は出さない）
    private void BuildMotion(VisualElement body)
    {
        var plan = _in.Plan;
        if (plan == null) return;
        var reason = plan.MotionPending ? plan.MotionReason : plan.LastMotion.Reason;
        Line(body, L.F("議案 第0{0}号 代表取締役の解職", DismissalAgendaNumber), 0f, 0f, 696f, "board__text--serif");
        // 開発用の強制議案は理由の数字を出さない（GameRun.ForcedMotion）
        var forced = _in.ForcedMotion;
        var figures = forced ? string.Empty : _in.MotionFigures(reason);
        Line(body, L.F("理由：{0}", (forced ? L.T("（開発用の強制議案）") : MotionReasonText(reason))), 0f, 30f, 696f, "board__text--strong");
        // 数字は（ ）のまま、14px で 700px に収まる行に分けて理由の下へ置く（board__label は折り返さないので先に分ける）。数字の文は CoreLoop.ReasonFigures のまま（(v) の検査と同じ）
        var figureLines = figures.Length > 0 ? HqProposalView.WrapLinesFor(L.F("（{0}）", figures), 696f, 14f) : null;
        var figureCount = figureLines == null ? 0 : figureLines.Count;
        for (var i = 0; i < figureCount; i++) Line(body, figureLines[i], 0f, 54f + 24f * i, 696f, Terms.NoConvertClass);
        // 議長以下は数字の行の下へ下げる（数字が無いときは従来の 64）
        var chair = figureCount > 0 ? 54f + 24f * figureCount + 8f : 64f;
        // 根拠: GS:140 の台詞。番号は画面の議題の番号（DismissalAgendaNumber）に揃える。語は Terms.cs の置き換えに任せる
        Line(body, L.F("議長 久世 修：議案第{0}号、代表取締役の解職について。本人は議決に加わらない。", DismissalAgendaNumber), 0f, chair, 696f, null);
        // 根拠: GS:140（本人は議決に加わらない）。採決の人数は Core の取締役の人数（FiscalPlanState.Directors・本人を除く）
        Line(body, L.F("議題は社長の解職です。取締役{0}人が採決します。", _in.MotionDirectors), 0f, chair + 24f, 696f, null);
        // aihara の一言は経路 A（年度計画の連続未達）の文（GS:136-140）。B・C の議案には当てる台詞が無いので出さない（裁定 5）
        var distrust = reason == _in.ReasonDistrust;
        if (distrust) Line(body, L.F("{0}：判断の根拠は、未達の残りと信任の状況です。", _in.PersonName("aihara")), 0f, chair + 48f, 696f, null);
        if (!plan.MotionPending && plan.LastMotion.Valid)
            Line(body, L.F("採決の結果：賛成 {0}・反対 {1}", plan.LastMotion.Yes, plan.LastMotion.No), 0f, chair + (distrust ? 72f : 48f), 696f, "board__text--strong");
    }

    // 発議の理由の文（Core の発議の理由・GS:52 の経路の順）
    private string MotionReasonText(int reason) =>
        reason == _in.ReasonDistrust ? L.T("未達が2回残り、予告後も取締役の過半数が不信任")
        : reason == _in.ReasonLoss ? L.T("営業赤字が続いた")
        : reason == _in.ReasonCash ? L.T("使える現金の不足")
        : reason == _in.ReasonScandal ? L.T("不正の発覚で信頼を失った")
        : string.Empty;

    // 未達見込みの印が付いた最初の柱の名前（段階 1 の懸念の台詞・GS §4.1）。無ければ null
    private string LatePillarName()
    {
        for (var id = 1; id <= 3; id++)
            if (_in.PillarLate(id)) return AppHeader.PillarName(id);
        return null;
    }

    // 段階が前の期から変わったときだけ、議長の一言を出す（GS §4.1 の台詞をそのまま・前の値は GameRun が覚える）。解除は予告の段階（2 以上）から下がったとき
    // 段階の台詞が無い年度末の取締役会は、自社が年次表彰を受けたら冒頭で 1 行触れる（goal-system §3.2 の 4）。
    // 段階 1 に上がっても遅れた柱が無いと段階の台詞は空になるので、そのときも受賞の一言にする（予告より上の段階では言わない）
    private string ChairLine()
    {
        var line = ChairStageLine();
        var stage = _in.Plan?.Stage ?? 0;
        return line.Length == 0 && stage <= 1 && _in.SelfAwarded ? L.T("新聞のとおり、当社が選ばれました。") : line;
    }

    private string ChairStageLine()
    {
        var plan = _in.Plan;
        if (plan == null) return string.Empty;
        var before = _in.DismissalStagePrev;
        var now = plan.Stage;
        // 短縮の最後の期は次の年度・次の四半期が無いので、先のことを言う台詞（段階 1〜3）は出さない。議案の台詞（段階 4）だけ残す
        var last = _in.IsLastTerm;
        if (before >= 2 && now < 2) return L.T("今年度は計画を達成しました。先の予告は解除します。");
        // 経路 B の懸念は前の年度末に立ち、次の年度末まで残る。段階 1 の最中に立つことが多いので、段階の変わり目でなく立っているあいだ言う
        if (now == 1 && plan.LossConcern && !last) return AppHeader.LossConcernSpeech;
        if (now <= before) return string.Empty;
        switch (now)
        {
            // 懸念の台詞は遅れている柱の話（GS §4.1）。柱の印が未達見込みのときだけ出す（資金の警告では出さない）
            // 議長の札の行（幅 640・12px）に 1 行で収める（2 行目が次の議員の行に隠れた・9000090a。最長の EBITDA で 523px）
            case 1:
            {
                var late = last ? null : LatePillarName();
                return late == null ? string.Empty : L.F("{0}が{1}より遅れています。次の四半期は{2}に効く稟議を先に決めてください。", late + (late == "EBITDA" && L.IsJapanese ? " " : string.Empty), AppHeader.PlanWordOf(plan), (late == "EBITDA" && L.IsJapanese ? " EBITDA " : late));
            }
            case 2: return last ? string.Empty : L.F("解職を予告します。解除は{0}の達成だけです。", AppHeader.PlanWordOf(plan));
            case 3: return last ? string.Empty : L.T("このままでは、年度末の判定で解職の議案が出ます。残りは1四半期です。");
            case 4: return L.F("議案第{0}号、代表取締役の解職について。本人は議決に加わらない。", DismissalAgendaNumber);
            default: return string.Empty;
        }
    }

    private void PopulateHall()
    {
        _hall.Clear();
        if (_room3DActive) PopulateRoomPeople();
        else PopulateHallFaces();
        PopulateBands();
    }

    private void PopulateHallFaces()
    {
        for (var index = 0; index < Directors.Length; index++)
        {
            var captured = index;
            var director = Directors[index];
            var person = ClickablePortrait.Create(PersonName(director), () => OpenDirectorSheet(captured),
                "board__button board__person", FaceArt.Paint(Icon("board__bust board__bust--" + director.Portrait), director.Portrait, FaceArt.Use.Bust));
            person.style.left = 30f + 140f * index;
            if (_detailOpen && _directorIndex == index) person.AddToClassList("board__person--selected");
            _hall.Add(person);
        }
        _hall.Add(Icon("board__desk"));
        // 机（board__desk）が名札を隠さないよう、名札と吹き出しは机の後ろの兄弟に付け替える。顔は机の後ろのまま。
        for (var index = 0; index < Directors.Length; index++)
        {
            var person = _hall[index];
            var nameplate = person.Q(className: "clickable-portrait__nameplate");
            nameplate.style.left = 42f + 140f * index;
            _hall.Add(nameplate);
            var bubble = person.Q(className: "clickable-portrait__bubble");
            bubble.style.left = 120f + 140f * index;
            _hall.Add(bubble);
        }
    }

    private void PopulateBands()
    {
        var attend = BandFrame("board__band-frame--attend");
        attend.Add(Icon("board__band-icon board__band-icon--seat"));
        // 出席と投票権の札は同じ幅にそろえる（#37 スレッド 62aa2bc1 の A-18・ui-policy 全画面の型 10）
        attend.Add(BandText(L.T("出席5人"), 32f, 82f));
        AddBand(attend, 118f, 0);

        // 議題 02 の札は票の数を出さない（Core に 02 の票の規則が無い）。03 の採決と年度計画の画面の札は今のまま
        var revisionBands = _selected == BoardItem.Revision && !_waitingSelected.HasValue && !_motionView && !_planView;
        if (!revisionBands)
        {
            var vote = BandFrame("board__band-frame--vote");
            vote.Add(Icon("board__band-icon board__band-icon--ballot"));
            // 議題 03 の採決は社長を除く取締役 4 人が採決する（議長の文 593 行と同じ Core の人数・発注書 7）
            vote.Add(BandText(_motionView ? L.F("投票権{0}人", _in.MotionDirectors) : L.T("投票権5人"), 32f, 82f));
            AddBand(vote, 118f, 1);
        }

        if (_selected == BoardItem.Revision && !_waitingSelected.HasValue && !revisionBands)
        {
            var need = BandFrame("board__band-frame--need");
            need.Add(Icon("board__band-icon board__band-icon--tally"));
            need.Add(BandText(L.T("可決は賛成3票"), 32f, 112f));
            AddBand(need, 150f, 2);
        }
    }

    // 取締役会の部屋を組んで保持する（組めたら true）。札の有無（名前の無い席は札を置かない）が変わったら組み直す。組めないときは今の 2D の画面のまま。Editor の書き出しも同じ道を通る
    public static bool TryBuildRoom3D() => TryBuildRoom3D(null);

    public static bool TryBuildRoom3D(string[] labels)
    {
        if (_room3DFailed) return false;
        // 奥の画面に社名と印を描くので、どちらかが変われば組み直す
        var key = MeetingRoomBuilder.PresenceKey(labels) + "|" + AppHeader.CompanyName + "|" + Emblem.Frame + Emblem.Mark + Emblem.Color;
        try
        {
            if (_room3D != null && key != _room3DKey) ReleaseRoom3D();
            if (_room3D == null) BuildRoom3D(labels, key);
            else if (!_room3DPicture.IsCreated())
            {
                if (!_room3DPicture.Create()) throw new InvalidOperationException("RenderTexture を作り直せない（取締役会の部屋）");
                RenderRoom3D(_room3D, _room3DPicture);
            }
            MeetingRoomBuilder.ExcludeLayerFromScene(_room3D.Root.transform, Room3DLayer);
            return true;
        }
        catch (Exception error)
        {
            Debug.LogError("[rt3d] 取締役会の部屋を組めない。今の画面に戻す: " + error);
            _room3DFailed = true;
            return false;
        }
    }

    public static RenderTexture Room3DPicture => _room3DPicture;

    public static IReadOnlyDictionary<string, Rect> Room3DHitRects => Room3DHits;

    // Share を外して組む確かめ（Editor の RoomRoughParity の -share none）だけが立てる
    public static bool ShareOffForCheck;
    public static string Room3DPath { get; private set; } = "none";
    public static RoomRough Room3DRough => _rough;

    public static void ReleaseRoom3D()
    {
        ReleaseRough();
        MeetingRoomBuilder.Release(_room3D);
        _room3D = null;
        if (_room3DPicture != null)
        {
            // Graphics.Blit（書き出した絵を写す道）は置き場を RenderTexture.active に残す
            if (RenderTexture.active == _room3DPicture) RenderTexture.active = null;
            _room3DPicture.Release();
            MeetingRoomBuilder.Kill(_room3DPicture);
            _room3DPicture = null;
        }
        Room3DHits.Clear();
        Room3DCards = Array.Empty<(string Name, Rect Spot)>();
        _room3DKey = null;
        _room3DFailed = false;
        Room3DPath = "none";
        _screenText?.Dispose();
        _screenText = null;
        _screen = null;
        _screenPainted = false;
    }

    // 複製のメッシュは部品が指しているので、部屋の解放まで持つ（描き直しに失敗して外した物も含む）。GPU の物は Dispose で消す
    private static void ReleaseRough()
    {
        _rough?.Dispose();
        _rough?.ReleaseCopies();
        _roughRetired?.ReleaseCopies();
        _rough = null;
        _roughRetired = null;
    }

    private static void BuildRoom3D(string[] labels, string key)
    {
        var room = MeetingRoomBuilder.Build(LoadRoomPicture, Room3DLayer, RoomSeats, RoomSeatNames, RoomPalette.Board, labels);
        try
        {
            if (ShareOffForCheck) room.Share = null;
            // 部品の番号は頂点色で、結合の前に入れる
            _rough = CreateRough(room);
            MeetingRoomBuilder.Combine(room);
            Room3DHits.Clear();
            foreach (var (name, spot) in MeetingRoomBuilder.SeatHitRects(room)) Room3DHits[name] = spot;
            Room3DCards = MeetingRoomBuilder.SeatCardRects(room);
            _room3DPicture = CreateRoom3DPicture();
            RenderRoom3D(room, _room3DPicture);
            _room3D = room;
            _room3DKey = key;
        }
        catch
        {
            ReleaseRough();
            MeetingRoomBuilder.Release(room);
            Room3DHits.Clear();
            Room3DCards = Array.Empty<(string Name, Rect Spot)>();
            if (_room3DPicture != null)
            {
                _room3DPicture.Release();
                MeetingRoomBuilder.Kill(_room3DPicture);
                _room3DPicture = null;
            }
            throw;
        }
    }

    private static Texture2D LoadRoomPicture(string name)
    {
        // 奥の壁の絵は経営会議の地図の枠に入れる。地図と同じく mipmap を持たない（MeetingRoomView.LoadRuntimeTexture と同じ区別）
        if (name != MeetingRoomBuilder.MapName) return MeetingRoomView.LoadRuntimeTexture(name);
        // 無地の画面を作り、社名と印は組んだ後に PaintScreenLogo が描いて写す（社名と印は遊ぶ人が変えうるので絵に焼かない・#37 スレッド 62aa2bc1）
        var texture = new Texture2D(MeetingRoomBuilder.MapWidth, MeetingRoomBuilder.MapHeight, TextureFormat.RGBA32, false);
        var pixels = new Color32[MeetingRoomBuilder.MapWidth * MeetingRoomBuilder.MapHeight];
        for (var i = 0; i < pixels.Length; i++) pixels[i] = ScreenGround;
        texture.SetPixels32(pixels);
        texture.Apply();
        _screen = texture;
        _screenPainted = false;
        return texture;
    }

    // 奥の画面の地の色（元の board-wall の地と同じ）
    private static readonly Color32 ScreenGround = new Color32(0xD8, 0xE0, 0xC9, 0xFF);
    private static Texture2D _screen;
    private static bool _screenPainted;
    private static CeremonyText _screenText;

    // 字の絵は作ってから 2 コマ後に描けるので、待ってから画面の絵へ写し、部屋を描き直す
    private void PaintScreenLogo()
    {
        _screenText?.Dispose();
        _screenText = null;
        try { _screenText = CeremonyText.BoardScreen(AppHeader.CompanyName, MeetingRoomBuilder.MapWidth, MeetingRoomBuilder.MapHeight, ScreenGround); }
        catch (Exception error)
        {
            Debug.LogWarning("[rt3d] 奥の画面の社名と印を描けない: " + error.Message);
            return;
        }
        if (!_screenText.Ok)
        {
            _screenText.Dispose();
            _screenText = null;
            return;
        }
        var text = _screenText;
        var tries = 0;
        IVisualElementScheduledItem tick = null;
        tick = _root.schedule.Execute(() =>
        {
            if (_screenText != text || _room3D == null || _screen == null)
            {
                tick.Pause();
                // 部屋が先に外れたときは字の絵（UIDocument と RT）をここで片付ける（rev-v29a の k1）
                if (_screenText == text) { text.Dispose(); _screenText = null; }
                return;
            }
            if (!text.Ready && ++tries < 30) return;
            tick.Pause();
            if (text.Ready)
            {
                var previous = RenderTexture.active;
                RenderTexture.active = text.Screen;
                _screen.ReadPixels(new Rect(0, 0, _screen.width, _screen.height), 0, 0);
                _screen.Apply();
                RenderTexture.active = previous;
                _screenPainted = true;
                RenderRoom3D(_room3D, _room3DPicture);
            }
            text.Dispose();
            _screenText = null;
        }).Every(16);
    }

    private static RenderTexture CreateRoom3DPicture()
    {
        var picture = new RenderTexture(Room3DWidth, Room3DHeight, 0, RenderTextureFormat.ARGB32) { antiAliasing = 1 };
        if (picture.Create()) return picture;
        picture.Release();
        MeetingRoomBuilder.Kill(picture);
        throw new InvalidOperationException("RenderTexture を作れない（取締役会の部屋の絵の置き場）");
    }

    // 戻り順: 実行中のラフ画の処理 → ふつうの 3D（発注書 scratch/dec097/soft-room/order-rough-runtime.md の 6）。URL の rtrough0 で実行中の処理を止める
    private static RoomRough CreateRough(MeetingRoom room)
    {
        return RoomRough.TryCreate(room.Root, room.Camera, RoomRoughStyle.Board, room.Share?.Owned);
    }

    private static void RenderRoom3D(MeetingRoom room, RenderTexture picture)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        if (TryRenderRough(room, picture)) Room3DPath = "runtime";
        // 書き出した絵には戻らない: 奥の画面に旧い題が焼かれていて、実行中に描く自社の印と社名が出ない（rev-v29a の P1・#37 の A-19）
        else
        {
            RenderPlain(room, picture);
            Room3DPath = "plain";
        }
        Debug.Log("[rt3d] board room path=" + Room3DPath + " ms=" + watch.ElapsedMilliseconds + (Room3DPath == "runtime" ? " " + _rough.Timing : string.Empty));
    }

    private static bool TryRenderRough(MeetingRoom room, RenderTexture picture)
    {
        if (_rough == null) return false;
        string reason;
        try
        {
            // 失敗は false で返る（WebView では throw が catch に届かずに止まった・発注 WV2）。catch は残りの網
            if (_rough.Render(picture, target => RenderPlain(room, target))) return true;
            reason = _rough.FailReason;
        }
        catch (Exception error)
        {
            reason = error.Message;
        }
        Debug.LogWarning("[rt3d] ラフ画の処理が動かない。ふつうの 3D に戻す: " + reason);
        _rough.Dispose();
        _roughRetired = _rough;
        _rough = null;
        return false;
    }

    // 経営会議の部屋（MeetingRoomView.RenderOnce）と同じ道で描く: 環境を入れて戻す・MSAA の段は RoomMsaa（今の段）・解決してから置き場へ写す
    private static void RenderPlain(MeetingRoom room, RenderTexture picture)
    {
        var msaa = CreateMsaaTarget(picture.width, picture.height);
        var saved = HqRoomBuilder.SaveEnvironment();
        var previousActive = RenderTexture.active;
        try
        {
            RenderSettings.skybox = null;
            RenderSettings.fog = false;
            RenderSettings.ambientMode = AmbientMode.Trilight;
            RenderSettings.ambientSkyColor = MeetingRoomBuilder.Hex("#E8E2D6");
            RenderSettings.ambientEquatorColor = MeetingRoomBuilder.Hex("#C9BFAE");
            RenderSettings.ambientGroundColor = MeetingRoomBuilder.Hex("#6E6458");
            room.Camera.targetTexture = msaa;
            room.Camera.Render();
            Graphics.Blit(msaa, picture);
        }
        finally
        {
            room.Camera.targetTexture = null;
            RenderTexture.active = previousActive;
            HqRoomBuilder.RestoreEnvironment(saved);
            msaa.Release();
            MeetingRoomBuilder.Kill(msaa);
        }
    }

    // 段は RoomMsaa（今の段から、作れなければ下げる・RoomRough の段の決めと同じ）
    private static RenderTexture CreateMsaaTarget(int width, int height)
    {
        var target = RoomMsaa.CreateCurrent(width, height, 24, out _);
        if (target == null) throw new InvalidOperationException("RenderTexture を作れない（光ありの絵の段・RoomMsaa）");
        return target;
    }

    private VisualElement BuildBackdrop()
    {
        var picture = Box("board__room-3d");
        picture.pickingMode = PickingMode.Ignore;
        picture.style.backgroundImage = new StyleBackground(Background.FromRenderTexture(_room3DPicture));
        return picture;
    }

    // 取締役会の席の名前（本編は PersonRoster・序章は固定の 4 人だけ）。札の有無と字に使う
    private string[] RoomLabels()
    {
        var labels = new string[RoomSeatNames.Length];
        for (var i = 0; i < labels.Length; i++) labels[i] = _in.PersonName(RoomSeatNames[i]);
        return labels;
    }

    // 3D の部屋の人ごとに、押せる領域（当たり判定の矩形・透明）と吹き出しの印を置く
    private void PopulateRoomPeople()
    {
        foreach (var key in RoomPeopleOrder)
        {
            if (!Room3DHits.TryGetValue(key, out var spot)) continue;
            var index = DirectorIndexOf(key);
            var hit = new Button(() => OpenDirectorSheet(index));
            hit.name = "board-person-" + key;
            hit.AddToClassList("board__button");
            hit.AddToClassList("board__person-hit");
            if (_detailOpen && _directorIndex == index) hit.AddToClassList("board__person-hit--selected");
            hit.style.left = spot.xMin;
            hit.style.top = spot.yMin;
            hit.style.width = spot.width;
            hit.style.height = spot.height;
            _hall.Add(hit);
            _hall.Add(RoomBubble(spot));
        }
        foreach (var tag in Parts.RoomNameTags(Room3DCards, key => _in.PersonName(key))) _hall.Add(tag);
    }

    // 吹き出しの印（今の形と同じ・字は無い）を、押せる領域の上端の上に置く。人・札・机の上の紙には重ならない位置
    private static VisualElement RoomBubble(Rect spot)
    {
        var bubble = Box("clickable-portrait__bubble");
        bubble.pickingMode = PickingMode.Ignore;
        bubble.style.left = spot.center.x - 6f;
        bubble.style.top = spot.yMin - 14f;
        var tail = Box("clickable-portrait__bubble-tail");
        tail.pickingMode = PickingMode.Ignore;
        tail.style.left = 4f;
        bubble.Add(tail);
        return bubble;
    }

    // 札（出席・投票・必要票・状態）。3D の部屋のときは右上の列に置く（人・札・紙に重ならない）。2D のときは今の位置のまま
    private void AddBand(VisualElement frame, float width, int row)
    {
        if (_room3DActive)
        {
            frame.pickingMode = PickingMode.Ignore;
            frame.style.left = BandRight - width;
            frame.style.width = width;
            frame.style.top = BandTop + BandStep * row;
        }
        _hall.Add(frame);
    }

    private static int DirectorIndexOf(string portrait)
    {
        return Array.FindIndex(Directors, director => director.Portrait == portrait);
    }

    // 社長（あなた）の顔は朝倉の人の紙を開く押せる物にする。絵と大きさは President の顔のまま、押せる見た目は Board.uss の board__president-face
    private void MakePresidentFacePressable(VisualElement line)
    {
        var face = line.Q(className: "pres__face");
        if (face?.parent == null) return;
        var button = new Button(() => OpenDirectorSheet(DirectorIndexOf("asakura")));
        button.AddToClassList("pres__face");
        button.AddToClassList("board__president-face");
        face.parent.Insert(face.parent.IndexOf(face), button);
        face.RemoveFromHierarchy();
    }

    private static VisualElement BandFrame(string className)
    {
        var frame = Box("board__band-frame " + className);
        return frame;
    }

    private static Label BandText(string value, float left, float width)
    {
        var label = Text(value, "board__band-text");
        label.style.left = left;
        label.style.width = width;
        return label;
    }

    private VisualElement BuildDocument()
    {
        var doc = Box("board__doc");
        doc.pickingMode = PickingMode.Ignore;
        doc.Add(Icon("board__doc-shadow"));
        doc.Add(Icon("board__doc-paper-edge board__doc-paper-edge--back"));
        doc.Add(Icon("board__doc-paper-edge board__doc-paper-edge--front"));
        doc.Add(Icon("board__doc-paper"));
        _docStamp = Stamped(Icon("board__doc-stamp board__stamp"));
        _docStamp.EnableInClassList("board__stamp--done", DocumentClosed());
        _docStamp.style.display = DocumentClosed() ? DisplayStyle.Flex : DisplayStyle.None;
        _docStamp.pickingMode = PickingMode.Position;
        doc.Add(_docStamp);
        _docText = Icon("board__abs");
        doc.Add(_docText);
        FillDocText();
        return doc;
    }

    // 報告の紙の下の要点（序章は 3 項目・Astra 決定 2。本編は業績と稟議の扱い）。改定議案を選んでいる間は出さない（RefreshAll）
    private VisualElement _reportBox;

    private VisualElement BuildPracticeReport()
    {
        // 上端は札（board__doc-host の下端・紙の上端から 84px）より 6px 下。行は折り返して縦に並ぶ（Board.uss の board__report-row）
        var box = Box("board__abs");
        box.pickingMode = PickingMode.Ignore;
        box.style.left = 20f;
        box.style.top = 90f;
        box.style.width = 700f;
        foreach (var row in _in.PracticeReportRows) box.Add(Text(row.Label + "　" + row.Text, "parts__text board__report-row"));
        return box;
    }

    private void FillDocText()
    {
        _docText.Clear();
        Line(_docText, _in.PracticeReportHeading ?? DocumentTitle(), 20f, 16f, 350f, "board__text--serif");
        Line(_docText, DocumentAttribute(), 20f, 43f, 350f, "board__text--muted");
    }

    private void PopulateDocControls()
    {
        _docControls.Clear();
        if (SelectedWaiting() is { } waiting)
        {
            // 採決・持ち越しは紙の右の欄（添付の資料・決裁規程を見るの位置）に置く。決めた後は押せない字にする
            if (_waitingOutcome.TryGetValue(waiting.Id, out var outcome))
            {
                var done = Button(L.F("{0}を記録済み", outcome), null, "board__doc-materials board__waiting-done");
                done.SetEnabled(false);
                _docControls.Add(done);
                return;
            }
            // 可否は社長が選ばず、取締役会の採決（Core の BoardVote）で決まる（ringi-spec §13・S08「プレイヤーは社長の票も含め変更できない」）
            _docControls.Add(Button(WaitingVoteText, () => VoteWaiting(waiting.Id), "board__doc-materials board__waiting-vote"));
            // 字は「持ち越し」（新聞の札と同じ語）。「継続審議」は語の置き換えで「次回に持ち越し」になる
            _docControls.Add(Button(WaitingDeferText, () => DeferWaiting(waiting.Id), "board__doc-materials board__doc-rules board__waiting-defer"));
            return;
        }
        if (HasMaterials(_selected))
            _docControls.Add(Button(L.T("添付の資料 ›"), OpenMaterials, "board__doc-materials"));
        // 改定案は承認のルールの画面で作り、作ると議題 02 が出る。案が無い期は議題 02 が無いので、報告の頁から入れるようにする（ringi-spec §7.2・入口が無いと規程を変えられない）
        if (_selected == BoardItem.Report && !_in.IsLastTerm && _in is BoardMainInput)
            _docControls.Add(Button(L.T("決裁規程を見る ›"), OpenRules, "board__doc-materials board__doc-rules"));
        // 議題 02 の紙は題の札だけで、押すと改定案が開くことが分からなかった（20261109-ff09246b）。報告の「添付の資料 ›」と同じ所に入口を置く
        if (_selected == BoardItem.Revision && !_in.IsLastTerm)
            _docControls.Add(Button(L.T("改定案を見る ›"), OpenRules, "board__doc-materials"));
    }

    private void PopulateDetail()
    {
        _detail.Clear();
        if (!_detailOpen) return;
        _detail.Add(PaperClose.MarkSheet(PaperClose.Create(CloseDetail)));

        var body = Box("board__detail-body");
        if (!_planView && !_motionView) Line(body, L.F("{0}｜{1}", DocumentTitle(), PageName()), 0f, 0f, 696f, "board__text--serif");
        switch (_page)
        {
            case BoardPage.Summary: BuildOverview(body); break;
            case BoardPage.Body: BuildBody(body); break;
            case BoardPage.Rules: BuildRules(body); break;
            case BoardPage.Evidence: BuildEvidence(body); break;
            case BoardPage.Materials: BuildMaterials(body); break;
            case BoardPage.Remarks: BuildRemarks(body); break;
            case BoardPage.Tally: BuildTally(body); break;
            default: BuildRecord(body); break;
        }
        _detail.Add(body);
        if (!_planView && !_motionView) _detail.Add(PagePager());
    }

    // 頁送り（ui-policy 原則 7）: 左の矢印・頁の番号札（1〜N）・右の矢印。端の側の矢印は出さない。番号の位置は頁が替わっても動かさないよう、矢印の枠は両側に残す。現在の頁の札は藍の縁
    private const float PaperWidth = 744f;
    private const float PagerArrowWidth = 24f;
    private const float PagerTabWidth = 24f;
    private const float PagerGap = 4f;

    private VisualElement PagePager()
    {
        var pages = Pages();
        var index = PageIndex();
        var width = 2 * PagerArrowWidth + (pages.Length + 1) * PagerGap + pages.Length * PagerTabWidth;
        var pager = Box("board__stage-pager");
        pager.style.left = (PaperWidth - width) / 2f;
        pager.style.width = width;
        if (index > 0) pager.Add(PagerArrow(-1, 0f));
        var x = PagerArrowWidth + PagerGap;
        for (var i = 0; i < pages.Length; i++)
        {
            var page = pages[i];
            // 頁の札・矢印は押した音を鳴らさず、頁が替わったときだけ紙の音を 1 回（何頁飛んでも 1 回・タスク 20261118-11f110f2）
            var tab = Button((i + 1).ToString(System.Globalization.CultureInfo.InvariantCulture), () =>
            {
                if (page != _page) Sfx.Play(Sfx.Cue.Paper);
                OpenPage(page);
            }, "board__stage-tab " + Sfx.SilentClass);
            tab.EnableInClassList("board__stage-tab--current", i == index);
            tab.style.left = x;
            pager.Add(tab);
            x += PagerTabWidth + PagerGap;
        }
        if (index < pages.Length - 1) pager.Add(PagerArrow(1, x));
        return pager;
    }

    private VisualElement PagerArrow(int direction, float left)
    {
        var arrow = Button(direction < 0 ? "‹" : "›", () => ChangePageDetail(direction),
            (direction < 0 ? "board__stage-edge" : "board__stage-edge board__stage-edge--next") + " " + Sfx.SilentClass);
        arrow.style.left = left;
        return arrow;
    }

    private void BuildOverview(VisualElement body)
    {
        if (_planView)
        {
            BuildPlan(body);
            return;
        }
        if (_motionView)
        {
            BuildMotion(body);
            return;
        }
        if (_selected == BoardItem.Report)
        {
            if (_in.ReportDetailShown) BuildReportSummary(body);
            return;
        }
        var lines = PageLinesOf(_in, _selected, BoardPage.Summary);
        for (var i = 0; i < lines.Length; i++)
            Line(body, lines[i].Item1, 0f, 36f + 25f * i, 696f, lines[i].Item2 ? "board__text--strong" : null);
    }

    private void BuildReportSummary(VisualElement body)
    {
        var rows = ReportSummaryRows();
        for (var index = 0; index < rows.Length; index++)
        {
            var row = Box("board__summary-row");
            row.style.top = 36f + 17f * index;
            row.Add(Line(null, rows[index].Item1, 8f, 0f, 160f, null));
            var value = Line(null, rows[index].Item2, 168f, 0f, 120f, "board__summary-value");
            row.Add(value);
            body.Add(row);
        }
        Line(body, L.T("稟議の扱い"), 8f, 121f, 160f, "board__text--strong");
        // 短縮の最後の期は次の期へ持ち越さないので、未決の件数は「未決」と言う（rationale.md の最後の期の行）
        // 差し戻しも数える（新聞の内訳 NewspaperView.BuildStory と同じ数え方・発注書 3）
        Line(body, _in.OutcomeText(), 8f, 142f, 688f, null);
        Line(body, L.T("施策の効果は、稟議の扱いとは別に数えます"), 8f, 167f, 688f, "board__text--strong");
    }

    private (string, string)[] ReportSummaryRows()
    {
        // 確保済みは閉期後の予約の字。0 の期は行を出さない（根拠: タスク 20261109-9a41cd41）
        // 確保済みは億ドルのまま（ユーザーの答え 58597ec2）
        var reserved = Money.ShowOkuFine(_in.ReservedOku());
        var rows = new List<(string, string)> { (L.T("四半期末の現金"), L.F("{0}ドル", Money.Show(_in.Cash()))) };
        if (reserved != "0.0") rows.Add((L.T("確保済み"), L.F("{0}ドル", Units.Oku(reserved))));
        rows.Add((L.T("加入者"), L.F("{0}人", Units.Man(Amount(_in.Subscribers())))));
        rows.Add((L.T("今四半期の確保済み（承認分）"), L.F("{0}ドル", Money.Show(_in.TotalSpend()))));
        rows.Add((L.T("今四半期の支払い（稟議分）"), L.F("{0}ドル", Money.Show(_in.ProposalPaid()))));
        return rows.ToArray();
    }

    private void BuildPlan(VisualElement body)
    {
        var plan = _in.Plan;
        if (plan == null) return;
        // 短縮の最後の期を閉じた後は、次の年度の計画（年度・判定まであと N 期・基準→目標・安全条件）を出さない。閉じた年度の判定だけ残す（design-short-end.md §4・ui-policy「画面の文」4）
        if (_in.IsLastTerm)
        {
            bool midtermEnd = plan.IsMidterm && plan.LastClosedYearIndex >= ShortTerm.ShowcaseCheckpointPeriods / 4;
            Line(body, midtermEnd ? L.T("中期経営計画") : L.T("年度計画"), 0f, 0f, 696f, "board__text--serif");
            if (plan.NextYearIndex >= 2 && plan.LastVerdict >= 0)
                Line(body, L.F("{0}・連続未達{1}", (midtermEnd ? L.T("中計の結果は") : L.T("前の年度は")) + AppHeader.VerdictWord(plan.LastVerdict), plan.MissStreak), 0f, 30f, 696f, "board__text--muted");
            return;
        }
        Line(body, L.F("{0}｜{1}", AppHeader.PlanNameOf(plan), (plan.IsMidterm ? L.T("売上・EBITDAの最終年度の値") : L.F("{0}年度", _in.YearOfIndex(plan.NextYearIndex)))), 0f, 0f, 696f, "board__text--serif");
        // 前の年度の判定は、判定の出た年（1 年目から数える・判断 20261118-77c7ec16）の後に出す
        if (plan.NextYearIndex >= 1 && plan.LastVerdict >= 0)
            Line(body, L.F("{0}・連続未達{1}", (plan.IsMidterm ? L.T("前の計画は") : L.T("前の年度は")) + AppHeader.VerdictWord(plan.LastVerdict), plan.MissStreak), 0f, 30f, 696f, "board__text--muted");
        // 見込みの語と色は上の帯の札と同じ（段階 0 の語「達成見込み」を柱の見込みと食い違って出さない）。見込みが無い期の初めは判定までの期だけ
        var (word, level) = AppHeader.PlanForecast();
        // 字は 14px の全角なので、語の幅は字数×14（「｜」を語のすぐ後ろに置く）。色の型は別に足す（空白でつないだ文字列は 1 つの型として扱われる）
        var wordWidth = word.Length * 14f;
        if (word.Length > 0) Line(body, word, 0f, 64f, wordWidth, "board__text--strong").AddToClassList("parts-plan-state--" + level);
        Line(body, L.F("{0}判定まであと{1}四半期", (word.Length > 0 ? L.T("｜") : string.Empty), plan.QuartersToJudgment), wordWidth, 64f, 400f, "board__text--strong");
        Parts.AttachTokens(body);
        var pillars = _in.PlanPillars;
        var baseLabel = AppHeader.PlanBaseLabel(plan);
        for (var i = 0; i < pillars.Count; i++) PlanRow(body, i, pillars[i], baseLabel, plan.IsMidterm);
        var safety = PlanRowBox(body, pillars.Count);
        safety.Add(Line(null, L.T("安全条件"), 10f, 3f, 210f, "board__text--strong"));
        safety.Add(Line(null, L.T("使える現金が営業費用の0.75四半期分を割らない"), 230f, 3f, 450f, null));
    }

    private void BuildBody(VisualElement body)
    {
        var lines = PageLinesOf(_in, _selected, BoardPage.Body);
        for (var i = 0; i < lines.Length; i++)
            Line(body, lines[i].Item1, 0f, 36f + 25f * i, 696f, lines[i].Item2 ? "board__text--strong" : null);
    }

    private void BuildEvidence(VisualElement body)
    {
        var lines = PageLinesOf(_in, _selected, BoardPage.Evidence);
        for (var i = 0; i < lines.Length; i++)
            Line(body, lines[i].Item1, 0f, 36f + 25f * i, 696f, lines[i].Item2 ? "board__text--strong" : null);
    }

    // 柱 1 本: 1 段目に名前・達成度・状態、2 段目に基準・目標・今の値。字を項目ごとに決まった位置の札に分け、どの柱の行でも同じ位置に揃える（表は使わない・社長室の年度計画の窓と同じ揃え方・タスク 20261118-73e1fe2c）
    private static void PlanRow(VisualElement body, int index, AppHeader.PlanPillar pillar, string baseLabel, bool midterm)
    {
        var row = PlanRowBox(body, index);
        row.Add(Line(null, pillar.Label + " " + pillar.Name, 10f, 3f, 210f, "board__text--strong"));
        var valid = pillar.State.Length > 0;
        if (valid)
        {
            var level = pillar.State == AppHeader.OnTrackWord ? "ok" : pillar.State == AppHeader.LateWord ? "ng" : "warn";
            row.Add(Line(null, L.T("達成度"), 230f, 3f, 56f, "board__text--muted"));
            row.Add(Line(null, pillar.Achievement + "%", 286f, 3f, 64f, null));
            row.Add(Line(null, pillar.State, 360f, 3f, 150f, "parts-plan-state--" + level));
        }
        row.Add(Line(null, baseLabel, 10f, 27f, 80f, "board__text--muted"));
        row.Add(Line(null, pillar.With(pillar.BaseText), 90f, 27f, 130f, null));
        row.Add(Line(null, L.T("→ 目標"), 230f, 27f, 56f, "board__text--muted"));
        row.Add(Line(null, pillar.TargetShown, 286f, 27f, 130f, null));
        if (valid)
        {
            row.Add(Line(null, midterm ? L.T("見込み") : pillar.Unit == L.T("ドル") ? L.T("年換算") : L.T("今の値"), 430f, 27f, 56f, "board__text--muted"));
            row.Add(Line(null, pillar.With(pillar.NowText), 486f, 27f, 200f, null));
        }
    }

    private static VisualElement PlanRowBox(VisualElement body, int index)
    {
        var row = Box("board__plan-row");
        row.style.top = 88f + 50f * index;
        body.Add(row);
        return row;
    }

    private void BuildRemarks(VisualElement body)
    {
        const float ChairShift = 52f;
        var chair = Box("board__chair-card");
        chair.Add(Icon("board__remark-bust board__remark-bust--kuze"));
        chair.Add(Line(null, L.T("議長 久世 修｜筆頭の社外取締役"), 48f, 0f, 640f, "board__text--strong"));
        chair.Add(Line(null, ChairLine(), 48f, 21f, 640f, null));
        body.Add(chair);
        var selected = _directorIndex < 0 ? 0 : _directorIndex;
        for (var i = 0; i < Directors.Length; i++)
        {
            var captured = i;
            var director = Directors[i];
            var row = new Button(() => SelectDirector(captured));
            row.AddToClassList("board__button");
            row.AddToClassList("uss-hover");
            row.AddToClassList("board__remark-row");
            row.style.top = ChairShift + 46f * i;
            row.EnableInClassList("board__remark-row--selected", i == selected);
            row.Add(FaceArt.Paint(Icon("board__remark-bust board__remark-bust--" + director.Portrait), director.Portrait, FaceArt.Use.BoardPortrait));
            row.Add(Line(null, L.F("{0}｜{1}", PersonName(director), director.Role), 48f, 0f, 286f, "board__text--strong"));
            var remark = _selected == BoardItem.Report ? director.ReportRemark : director.RevisionRemark;
            row.Add(Line(null, remark, 48f, 21f, 286f, null));
            body.Add(row);
        }

        var focus = Directors[selected];
        Line(body, L.F("{0}の発言", PersonName(focus)), 344f, ChairShift, 336f, "board__text--strong");
        Line(body, L.F("{0}｜{1}", focus.Role, (_selected == BoardItem.Report ? L.T("報告第1版") : L.T("議案第1版"))), 344f, ChairShift + 26f, 336f, "board__text--muted");
        var detail = _selected == BoardItem.Report ? ReportDetail(focus) : RevisionDetailFrom(_in, focus);
        // 短縮の最後の期は次の期が無いので、次期・次の期の発言は出さない
        if (_in.IsLastTerm) detail = System.Array.FindAll(detail, sentence => !sentence.Contains("次期") && !sentence.Contains("次の期") && !sentence.Contains("翌四半期"));
        // 発言は 1 つごとに頭に「・」を付け、注記は（）で囲んで発言と分ける
        for (var i = 0; i < detail.Length; i++) Line(body, L.F("・{0}", detail[i]), 344f, ChairShift + 60f + 25f * i, 336f, null);
        Line(body, L.T("発言は票ではありません"), 344f, ChairShift + 60f + 25f * detail.Length, 336f, "board__text--strong");
    }

    private void BuildTally(VisualElement body)
    {
        Line(body, VoteStatus(), 0f, 61f, 340f, VoteStatusClass());
    }

    private void BuildRules(VisualElement body)
    {
        Line(body, L.F("今四半期の決裁規程：第{0}版", _in.RuleVersion), 0f, 36f, 696f, "board__text--strong");
        var top = 66f;
        // 可決は Core の発効待ちになり、次の期の初めに効く（ringi-spec §7.2・GameRun.Advance）
        Line(body, L.T("可決すると、翌四半期から効きます。"), 0f, top, 696f, null);
        top += 25f;
        var last = _in.IsLastTerm;
        if (_selected == BoardItem.Revision)
            Line(body, L.T("上場と料金の10%を超える変更は、社長留保のままです。"), 0f, top + 8f, 696f, null);
        // 短縮の最後の期は次の取締役会が無いので、持越し（継続審議）の選択肢は出さない（rationale.md の最後の期の行）
        if (!last && _selected == BoardItem.Revision && _reportRecorded && _decision == BoardDecision.None)
        {
            Line(body, L.F("継続審議にすると、今回は改定案を決めず、次の取締役会で話し合います。第{0}版を続けます。", _in.RuleVersion), 0f, top + 36f, 696f, "board__text--muted");
            body.Add(Button(L.T("継続審議にする"), ConfirmDeferred, "board__rule-action"));
        }
        else if (!last && _selected == BoardItem.Revision && _decision == BoardDecision.ConfirmDeferred)
            body.Add(Button(L.T("継続審議を取り消す"), CancelDeferred, "board__rule-action"));
        // 短縮の最後の期は改定しても発効しないので、規程の入口を出さない（押せる物は意味がある物だけ・ui-policy 原則 7）
        if (!last) body.Add(Button(L.T("決裁規程を見る ›"), OpenRules, "board__link"));
    }

    // 添付の資料。頁が 2 つ以上の入力（序章）だけ、紙の両端に頁送りを出す。1 頁の入力（本編）の見た目は変えない
    private int _materialPage;
    // 記録の断りを紙の下の一言に出したか（成功のとき、その一言だけを消す）
    private bool _recordRefusalShown;

    private void BuildMaterials(VisualElement body)
    {
        var pages = _in.Attachments;
        var page = Math.Clamp(_materialPage, 0, pages.Length - 1);
        _in.MaterialPageShown(page);
        var lines = pages[page];
        for (var i = 0; i < lines.Length; i++)
            Line(body, lines[i].Text, 0f, 36f + 25f * i, 696f, lines[i].Class);
        if (pages.Length < 2) return;
        if (page > 0) body.Add(MaterialEdge(-1));
        if (page < pages.Length - 1) body.Add(MaterialEdge(1));
    }

    private VisualElement MaterialEdge(int direction)
    {
        var arrow = Button(direction < 0 ? "‹" : "›", () => TurnMaterial(direction),
            (direction < 0 ? "board__stage-edge" : "board__stage-edge board__stage-edge--next") + " " + Sfx.SilentClass);
        // 右の端は本文の箱（幅 696・overflow hidden）の右に合わせる。PaperWidth（744）で置くと箱の外に出て描かれず、押せない
        if (direction < 0) arrow.style.left = 0f;
        else arrow.style.right = 0f;
        // 本文の下端（体の高さ 288・矢印 24）。行（36＋25×i・本編は見出し＋8 行で下端 257）に重ねない（版 20 の通しプレイ B 127）
        arrow.style.top = 262f;
        return arrow;
    }

    private void TurnMaterial(int direction)
    {
        if (_closing || _documentTurning) return;
        var page = Math.Clamp(_materialPage + direction, 0, _in.Attachments.Length - 1);
        if (page != _materialPage) Sfx.Play(Sfx.Cue.Paper);
        _materialPage = page;
        RefreshAll();
    }

    private void BuildRecord(VisualElement body)
    {
        var lines = RecordLines();
        for (var i = 0; i < lines.Length; i++)
            Line(body, lines[i].Item1, 0f, 36f + 25f * i, 696f, RecordLineClass(lines[i].Item2));
        // 体（board__detail-body・高さ 288）の中に、報告の記録が 4 行のときも次期予定の行まで収める（撮影 nav-flash/play2 t6-a）
        AddNextPeriodBlock(body, 36f + 25f * lines.Length + 8f);
    }

    // 根拠: docs/ui/screens/S08-board.md §2（次期予定は議案末尾）・§3 行49（記録・次期予定）・§6（次期へ持ち越すもの）。件数は閉じた期の世界と次の世界から数える
    private void AddNextPeriodBlock(VisualElement body, float top)
    {
        // 短縮の最後の期は次の期が無いので、「次期予定」の 3 行は出さない
        if (_in.IsLastTerm || !_in.ReportDetailShown) return;
        Line(body, L.T("翌四半期の予定"), 0f, top, 696f, "board__text--strong");
        Line(body, L.F("今四半期に決めなかった稟議{0}件は翌四半期へ持ち越します", _in.CarriedOverCount()), 0f, top + 25f, 696f, null);
        Line(body, L.F("翌四半期の判断待ちは{0}件です（持ち越しを含む）", _in.NextPeriodDecidableCount()), 0f, top + 50f, 696f, null);
    }

    // 下の帯の右の主ボタンの字。行き先の期の名前（例「7年度 第2四半期へ」）。短縮の最後の期（期 16）は「業績録へ」（取締役会を閉じて最終業績録へ）。板（NextWord）と GameRunCheck の (z5)・(z15) が同じ式を読む
    public static string NextLabel(int closedPeriod, bool last) => NextLabelOf(BoardMainInput.Shared, closedPeriod, last);

    private static string NextLabelOf(BoardInput src, int closedPeriod, bool last) => last ? L.T("最終業績録へ") : L.F("{0}へ", src.LabelOf(closedPeriod + 1));

    // 下の帯の右の主ボタンの判定。全議事を閉じ、採決が残っていないときだけ字を返す。板（AddFooterActions）と GameRunCheck の (z5) が同じ式を読む
    // 根拠: docs/ui/screens/S08-board.md の C02「全議事終了後」（主操作を 1 つ有効にする・字は NextLabel）・docs/showcase/ui-policy.md 原則 4
    public static string NextButtonWord(int closed, int total, bool motionPending) => NextButtonWordOf(BoardMainInput.Shared, closed, total, motionPending);

    private static string NextButtonWordOf(BoardInput src, int closed, int total, bool motionPending) => !motionPending && closed == total ? NextLabelOf(src, src.PeriodNumber, src.IsLastTerm) : null;

    // 根拠: docs/ui/screens/S08-board.md §5（全議事を閉じた後の主ボタン）。閉じた期の次の世界へ移り、本社を開き直す。短縮の最後の期は次の世界へ進まず、取締役会を閉じて終わりへ
    private void StartNextPeriod()
    {
        if (_closing || _documentTurning || PeriodTransition.Busy) return;
        if (_in.IsLastTerm)
        {
            // 16 期の分かれ道は、窓の前に議長が告げる（流し終えたら窓を開く）
            var gate = Application.isPlaying && _root.Q(DismissalVoteMovie.LayerName) == null ? ChairSceneOf(_in.ClosingScene) : null;
            if (gate != null) PlayChairScene(gate, FinishAtTermEnd);
            else FinishAtTermEnd();
            return;
        }
        if (!_in.CanAdvance) return;
        // 通常版でこの期に上場が成立したら、先に式典を流し、終わったらもう一度ここへ来て次の期へ進む
        if (_in.PlayListedCeremony(_root, StartNextPeriod)) return;
        // 幕を出さない入力（序章）は、幕を通さず次の画面へ進める
        if (!_in.PeriodCurtain)
        {
            _in.AdvancePeriod();
            return;
        }
        // 期の進みと画面の切り替えは、幕が暗くなった後に 1 回だけ呼ぶ（幕の裏で切り替わる・PeriodTransition）
        PeriodTransition.Play(_root, _in.PeriodNumber, () => _in.AdvancePeriod());
    }

    private void FinishAtTermEnd()
    {
        // 判定が進行中で終われないとき（CloseBoardAtTermEnd が偽）は、黙って止まらず理由を出す（発注書 9）
        if (_in.CloseBoardAtTermEnd()) return;
        _notice = L.T("判定が決まっていないため、最終業績録へ進めません。");
        Sfx.Play(Sfx.Cue.Deny);
        RefreshAll();
    }

    private static (string, bool)[] PageLines(BoardItem item, BoardPage page) => PageLinesOf(BoardMainInput.Shared, item, page);

    private static (string, bool)[] PageLinesOf(BoardInput src, BoardItem item, BoardPage page)
    {
        if (item == BoardItem.Report && !src.ReportDetailShown) return new (string, bool)[0];
        if (item == BoardItem.Report)
        {
            switch (page)
            {
                case BoardPage.Body:
                    var executed = src.CountExecutedOutcomes();
                    var bodyLines = new List<(string, bool)>
                    {
                        (executed == 0 ? L.T("今四半期に実行した稟議はありません。") : L.F("今四半期の実行記録は{0}件です。", executed), false)
                    };
                    // 確保済みの持ち越しは次の期の行。短縮の最後の期は次の期が無いので出さない
                    // 持ち越す額は閉期後の予約の字。0 の期は行を出さない（根拠: タスク 20261109-9a41cd41）
                    var carried = Money.ShowOkuFine(src.ReservedOku());
                    if (!src.IsLastTerm && carried != "0.0") bodyLines.Add((L.F("確保済み{0}ドルを翌四半期へ持ち越します。", Units.Oku(carried)), false));
                    return bodyLines.ToArray();
                case BoardPage.Evidence:
                    return new[]
                    {
                        (L.F("確定決算／{0}", src.PeriodLabel), false), (L.F("保存記録{0}件を照合", src.OutcomesCount), false),
                        (L.T("現金・加入者・支出は決算値です。"), false)
                    };
            }
            return null;
        }

        switch (page)
        {
            case BoardPage.Summary:
            {
                // 議題 02 の行は提出値から作る（RulesPresentation.BuildBoardAgenda・PL 裁定 astra-rules-ui-answer.md の 1 行の形）
                var summary = new List<(string, bool)> { (L.F("専決の割合（第{0}版から）", src.RuleVersion), false) };
                foreach (var row in src.RuleBoardRows()) summary.Add((row, true));
                summary.Add((L.T("社長留保（上場・料金の10%超の変更）：変更なし"), false));
                summary.Add((L.T("限度額は四半期ごとの売上で計算し直します。"), false));
                return summary.ToArray();
            }
        }
        return null;
    }

    private (string, bool)[] RecordLines()
    {
        if (_selected == BoardItem.Report && !_in.ReportDetailShown)
            return Array.ConvertAll(_in.ReportRecordTexts ?? new string[0], text => (text, false));
        if (_selected == BoardItem.Report)
        {
            var recordLines = new List<(string, bool)>
            {
                (_reportRecorded ? L.T("職務報告を議事録に記録しました。") : L.T("職務報告は未記録です。"), false),
                (L.T("報告第1版／決算は変更しません。"), false)
            };
            if (_in.CountOutcomes(L.T("保留")) > 0) recordLines.Add((_in.IsLastTerm ? L.T("保留した稟議は本文に理由を残します。") : L.T("保留した稟議は本文に理由と期限を残します。"), false));
            // 期 16 は改定議案（第2号）が無いので、次にすることを言わない（rationale.md の期 16 の行）
            if (!_in.IsLastTerm) recordLines.Add((L.T("次の確認は第2号の審議です。"), true));
            return recordLines.ToArray();
        }
        if (_decision == BoardDecision.Passed || _decision == BoardDecision.Rejected)
        {
            var voted = new List<(string, bool)> { (L.F("{0}を議事録に記録しました（{1}）。", (_decision == BoardDecision.Passed ? L.T("可決") : L.T("否決")), TallyText()), true) };
            // 何を決めたかを結果と同じ頁に残す（検収 A-12）。否決の後も案は残るので同じ行が出る
            foreach (var row in _votedRows ?? new List<string>(_in.RuleBoardRows())) voted.Add((row, false));
            voted.Add((_decision == BoardDecision.Passed ? L.T("改定は翌四半期から効きます。") : L.T("案は直して次の取締役会に出せます。"), false));
            return voted.ToArray();
        }
        if (_decision == BoardDecision.Deferred)
            return new[]
            {
                (L.T("継続審議を議事録に記録しました。"), true),
                (L.T("発言と個人別確定票は別に記録します。"), false)
            };
        return new[]
        {
            (L.T("未決議です。"), false),
            (L.T("発言と個人別確定票は別に記録します。"), false)
        };
    }

    // 議題 02 の未決の行は「未決」を含むので Terms の置き換えから外す（継続審議などの行は置き換えたまま）
    private string RecordLineClass(bool strong) => strong ? "board__text--strong" : _selected == BoardItem.Revision && _decision == BoardDecision.None ? Terms.NoConvertClass : null;

    private void PopulateFooter()
    {
        _footer.Clear();
        _presidentLine = President.Line(PresidentText());
        MakePresidentFacePressable(_presidentLine);
        _presidentLine.style.left = 10f;
        _presidentLine.style.top = 0f;
        _footer.Add(_presidentLine);
        AddFooterActions(_footer);
    }

    private void AddFooterActions(VisualElement footer)
    {
        // 全議事を閉じたら、採決の画面（_motionView）でも下の帯の右の主ボタンを出す（採決を否決で閉じた後は _motionView のまま残るため）。記録の頁には同じ入口を置かない（AddNextPeriodBlock・ui-policy 原則 4）
        var next = NextButtonWordOf(_in, ClosedCount(), TotalAgendaCount(), _in.Plan is { MotionPending: true });
        if (next != null)
        {
            footer.Add(Button(next, StartNextPeriod, "board__footer-primary"));
            return;
        }

        if (_motionView)
        {
            AddMotionFooter(footer);
            return;
        }

        if (_waitingSelected.HasValue)
        {
            // 採決・持ち越しは上の紙に置く（下の帯は状態だけ）。決める前の案内は社長の吹き出しと同じなので帯には出さない（ボタンに見えない字の重複・20261202-5c23c528 の B28）
            if (_waitingOutcome.TryGetValue(_waitingSelected.Value, out var recorded)) footer.Add(Text(L.F("{0}を記録済み", recorded), "board__footer-state"));
            return;
        }

        if (_selected == BoardItem.Report)
        {
            footer.Add(_reportRecorded
                ? Text(L.T("報告は記録済み"), "board__footer-state")
                : Button(L.T("職務報告を記録"), RecordReport, "board__footer-primary"));
            return;
        }

        if (!_reportRecorded)
        {
            footer.Add(Text(L.T("先に報告を記録してください"), "board__footer-state"));
            return;
        }

        if (_decision == BoardDecision.ConfirmDeferred)
        {
            footer.Add(Button(L.T("継続審議を記録"), RecordDeferred, "board__footer-primary"));
            return;
        }

        if (_decision == BoardDecision.None)
        {
            footer.Add(Button(L.T("採決する"), PassRevision, "board__footer-primary"));
            return;
        }

        footer.Add(Text(_decision == BoardDecision.Passed ? L.T("可決は記録済み") : _decision == BoardDecision.Rejected ? L.T("否決は記録済み") : L.T("継続審議は記録済み"), "board__footer-state"));
    }

    private void OpenPlan()
    {
        if (_closing || _documentTurning) return;
        var opening = !_detailOpen;
        _planView = true;
        _motionView = false;
        _page = BoardPage.Summary;
        _detailOpen = true;
        RefreshAll();
        if (opening) Scrim.Apply(_detailScrim, CloseDetail);
    }

    private void Select(BoardItem item)
    {
        if (_closing || _documentTurning) return;
        var fromWaiting = _waitingSelected.HasValue;
        _waitingSelected = null;
        if (_planView || _motionView)
        {
            _planView = false;
            _motionView = false;
            if (item == _selected && !fromWaiting)
            {
                RefreshAll();
                return;
            }
        }
        else if (item == _selected && !fromWaiting) return;
        _selected = item;
        _page = FirstPage();
        _directorIndex = -1;
        _notice = string.Empty;
        RefreshAll();
        SwitchDocument();
    }

    private void SwitchDocument()
    {
        var incoming = BuildDocument();
        var outgoing = _currentDocument;
        _documentHost.Add(incoming);
        if (outgoing == null)
        {
            _currentDocument = incoming;
            return;
        }

        _documentTurning = true;
        Turn(incoming, 1f, 0f);
        incoming.experimental.animation.Start(0f, 1f, DocumentTurnMilliseconds, (element, t) =>
        {
            Turn(element, 1f - t, t);
            if (outgoing.parent == _documentHost) Turn(outgoing, -t, 1f - t);
        }).OnCompleted(() =>
        {
            ClearTurn(incoming);
            if (outgoing.parent == _documentHost) outgoing.RemoveFromHierarchy();
            _currentDocument = incoming;
            _documentTurning = false;
        });
    }

    private static BoardPage[] Pages(BoardItem item)
    {
        return item == BoardItem.Report
            ? new[] { BoardPage.Summary, BoardPage.Body, BoardPage.Evidence, BoardPage.Materials, BoardPage.Remarks, BoardPage.Record }
            : new[] { BoardPage.Summary, BoardPage.Rules, BoardPage.Remarks, BoardPage.Tally, BoardPage.Record };
    }

    private static bool HasMaterials(BoardItem item) => item == BoardItem.Report;

    // 序章（ReportDetailShown が偽）の報告は中身の無い要約・本文・証拠の頁を出さない。発言は RemarksShown が偽のとき出さない
    private BoardPage[] Pages() => Array.FindAll(Pages(_selected), page => (_in.RemarksShown || page != BoardPage.Remarks)
        && (_in.ReportDetailShown || _selected != BoardItem.Report || page == BoardPage.Materials || page == BoardPage.Record));

    // 報告の頁を開くときの最初の頁（本編は要約・序章の報告は資料）
    private BoardPage FirstPage() => Pages()[0];

    private int PageIndex() => Array.IndexOf(Pages(), _page);

    private string PageName()
    {
        return _page switch
        {
            BoardPage.Summary => _selected == BoardItem.Report ? L.T("要約") : L.T("改定案の概要と理由"),
            BoardPage.Body => L.T("本文"),
            BoardPage.Rules => L.T("規程"),
            BoardPage.Evidence => L.T("根拠"),
            BoardPage.Materials => L.T("この議題の添付資料"),
            BoardPage.Remarks => L.T("発言"),
            BoardPage.Tally => L.T("集計"),
            _ => ItemClosed(_selected) ? L.T("議事録") : L.T("記録前の確認")
        };
    }

    private void OpenCurrentDetail()
    {
        if (_closing || _documentTurning) return;
        _planView = false;
        _page = FirstPage();
        OpenPage(_page);
    }

    private void ChangePageDetail(int direction)
    {
        var index = PageIndex() + direction;
        var pages = Pages();
        if (index < 0 || index >= pages.Length) return;
        Sfx.Play(Sfx.Cue.Paper);
        OpenPage(pages[index]);
    }

    private void OpenMaterials()
    {
        if (_closing || _documentTurning) return;
        OpenPage(BoardPage.Materials);
    }

    private void OpenPage(BoardPage page)
    {
        if (_closing || _documentTurning) return;
        if (Array.IndexOf(Pages(), page) < 0) return;
        // 資料の頁は開くたびに 1 頁目から（2 頁目を見たまま閉じて開き直したとき、番号札と中身を食い違わせない）
        if (page == BoardPage.Materials) _materialPage = 0;
        _page = page;
        var opening = !_detailOpen;
        _detailOpen = true;
        _planView = false;
        if (page == BoardPage.Remarks && _directorIndex < 0) _directorIndex = 0;
        RefreshAll();
        if (opening) Scrim.Apply(_detailScrim, CloseDetail);
    }

    private void CloseDetail()
    {
        if (!_detailOpen) return;
        _detailOpen = false;
        _planView = false;
        _motionView = false;
        _directorIndex = -1;
        RefreshAll();
    }

    // 根拠: docs/ui/screens/S19-hr-info.md「ほかの画面からの入口」
    private void OpenDirectorSheet(int index)
    {
        if (_closing || _documentTurning) return;
        var keys = new string[Directors.Length];
        var notes = new Dictionary<string, string[]>();
        for (var i = 0; i < Directors.Length; i++)
        {
            var director = Directors[i];
            keys[i] = director.Portrait;
            notes[director.Portrait] = new[] { !_in.RemarksShown ? string.Empty : _selected == BoardItem.Report ? director.ReportRemark : director.RevisionRemark };
        }
        PersonSheet.Open(_root, keys, index, null, notes, scrimBottom: 492f);
    }

    private void SelectDirector(int index)
    {
        _directorIndex = index;
        RefreshAll();
    }

    private void ShowRecord()
    {
        if (_closing || _documentTurning) return;
        OpenPage(BoardPage.Record);
    }

    private void RecordReport()
    {
        if (_reportRecorded || _closing || _documentTurning) return;
        // 記録の前の断り（序章の資料の 2 頁目）は、本編の断りと同じく紙の下の一言に出す
        var refusal = _in.RecordRefusal();
        if (refusal != null)
        {
            // 断りはエラー音も鳴らす（序章で押せない所の音が無かった・20261118-25889b09）
            Sfx.Play(Sfx.Cue.Deny);
            _notice = refusal;
            _recordRefusalShown = true;
            RefreshAll();
            return;
        }
        if (_recordRefusalShown)
        {
            _notice = string.Empty;
            _recordRefusalShown = false;
        }
        _reportRecorded = true;
        _documentTurning = true;
        // 議事録へ書き込む
        Sfx.Play(Sfx.Cue.Pen);
        RefreshAll();
        // 期 16 は改定議案へ進まない（次にできる行を出さず、職務報告の画面に残る）
        var resultLines = _in.RevisionRequired
            ? new[] { L.T("職務報告を議事録に記録した。"), L.T("次にできる：改定議案の決議へ。") }
            : new[] { L.T("職務報告を議事録に記録した。") };
        President.ShowStampWindow(_root, L.T("記録"), L.T("職務報告を記録した"), resultLines, null);
        UpdateDocStamp(true, () =>
        {
            _documentTurning = false;
            _selected = _in.RevisionRequired ? BoardItem.Revision : BoardItem.Report;
            _materialPage = 0;
            _page = FirstPage();
            _directorIndex = -1;
            RefreshAll();
            // 期 16 は最後の議事を閉じたら記録の頁を開く（本体の指示で残す。根拠と感想の区別は rationale.md の期 16 の行）
            if (_in.IsLastTerm && ClosedCount() == TotalAgendaCount()) ShowRecord();
            SwitchDocument();
        });
    }

    // 議題 02 の受け口（Editor の検査が反射で呼ぶ）。本体は BoardMainInput
    internal static string RecordPassToRules() => BoardMainInput.Shared.VoteRevisionRules(out _, out _, out _);

    internal static string RecordDeferToRules() => BoardMainInput.Shared.DeferRevisionRules();

    private void PassRevision()
    {
        if (!_reportRecorded || _decision != BoardDecision.None || _closing || _documentTurning) return;
        var rowsBeforeVote = new List<string>(_in.RuleBoardRows());
        var refusal = _in.VoteRevisionRules(out _ruleYes, out _ruleNo, out var passed);
        if (refusal != null)
        {
            _notice = refusal;
            RefreshAll();
            return;
        }
        _votedRows = rowsBeforeVote;
        _decision = passed ? BoardDecision.Passed : BoardDecision.Rejected;
        Sfx.Play(Sfx.Cue.Gavel);
        RefreshAll();
        UpdateDocStamp(true, null);
    }

    private void ConfirmDeferred()
    {
        if (!_reportRecorded || _decision != BoardDecision.None || _closing || _documentTurning) return;
        _decision = BoardDecision.ConfirmDeferred;
        RefreshAll();
    }

    private void CancelDeferred()
    {
        if (_decision != BoardDecision.ConfirmDeferred || _closing || _documentTurning) return;
        _decision = BoardDecision.None;
        RefreshAll();
    }

    private void RecordDeferred()
    {
        if (_decision != BoardDecision.ConfirmDeferred || _closing || _documentTurning) return;
        var refusal = _in.DeferRevisionRules();
        if (refusal != null)
        {
            _notice = refusal;
            RefreshAll();
            return;
        }
        _decision = BoardDecision.Deferred;
        RefreshAll();
        UpdateDocStamp(true, null);
    }

    private void UpdateDocStamp(bool animate, Action completed)
    {
        var done = DocumentClosed();
        if (_docStamp == null)
        {
            completed?.Invoke();
            return;
        }
        _docStamp.EnableInClassList("board__stamp--done", done);
        _docStamp.style.display = done ? DisplayStyle.Flex : DisplayStyle.None;
        if (!animate || !done)
        {
            completed?.Invoke();
            return;
        }
        var stamp = _docStamp;
        stamp.experimental.animation.Start(0f, 1f, StampMilliseconds, (element, t) =>
        {
            var scale = 1.8f - 0.8f * t;
            element.style.opacity = t;
            element.style.scale = new Scale(new Vector3(scale, scale, 1f));
        }).OnCompleted(() =>
        {
            stamp.style.opacity = StyleKeyword.Null;
            stamp.style.scale = StyleKeyword.Null;
            completed?.Invoke();
        });
    }

    private void OpenRules()
    {
        if (_closing || _rules != null || _root.parent == null) return;
        _rules = new RulesView(ReturnFromRules, true);
        _root.parent.Add(_rules.Root);
    }

    private void ReturnFromRules()
    {
        if (_rules == null) return;
        var closing = _rules;
        _rules = null;
        closing.BeginClose(() =>
        {
            if (closing.Root.parent != null) closing.Root.RemoveFromHierarchy();
        });
        // 規程を現行と同じに戻すと議題 02 は要らなくなる（RevisionHasChange）。02 の頁に残ると記録の字が「変更がありません」で断られるので、札の無い期は報告の頁へ移す
        if (_selected == BoardItem.Revision && !_in.RevisionRequired) Select(BoardItem.Report);
        else RefreshAll();
    }

    // 最初から遊ぶ（終わりの「タイトルへ」が使う）。進み具合は static にだけあり保存が無いので、WebGL は読み直し、WebGL 以外は表紙の場面を読み直す
    public static void RestartGame() => BoardMainInput.RestartGame(null);

    // 「同じ条件でもう一度」（EndingView）: 同じ種で最初から
    public static void RestartGameWithSeed(long seed) => BoardMainInput.RestartGame(seed);

    private void RequestReturn()
    {
        if (_closing) return;
        _returnToNewspaper?.Invoke();
    }

    private bool ItemClosed(BoardItem item)
    {
        return item == BoardItem.Report
            ? _reportRecorded
            : _decision == BoardDecision.Passed || _decision == BoardDecision.Rejected || _decision == BoardDecision.Deferred;
    }

    private string DocumentTitle()
    {
        if (SelectedWaiting() is { } waiting) return L.F("議案 第{0}号 {1}", AgendaNumber(SelectedWaitingNumber()), waiting.Title);
        return _selected == BoardItem.Report ? L.T("議案 第01号 職務報告") : L.T("議案 第02号 決裁規程の改定");
    }

    // 下の紙の議題が済んだか（紙の印）
    private bool DocumentClosed() => _waitingSelected.HasValue ? _waitingOutcome.ContainsKey(_waitingSelected.Value) : ItemClosed(_selected);

    private string DocumentAttribute()
    {
        if (SelectedWaiting() is { } waiting) return waiting.Detail;
        if (_selected == BoardItem.Report)
            return L.T("朝倉 透・社長｜報告第1版");
        return L.T("朝倉 透・社長｜議案第1版");
    }

    // 議題 02 の状態の帯。票は Core の採決（BoardVote.TallyRuleRevision）の数
    private string VoteStatus()
    {
        if (_decision == BoardDecision.Passed) return L.F("可決｜{0}", TallyText());
        if (_decision == BoardDecision.Rejected) return L.F("否決｜{0}", TallyText());
        if (_decision == BoardDecision.Deferred) return L.F("継続審議｜第{0}版を続けます", _in.RuleVersion);
        if (_decision == BoardDecision.ConfirmDeferred) return L.T("確認中｜未決議");
        return L.T("未決議");
    }

    // 「未決」を含む字は Terms の置き換えから外す（継続審議の字は置き換えたまま）
    private string VoteStatusClass() => _decision is BoardDecision.None or BoardDecision.ConfirmDeferred ? Terms.NoConvertClass : null;

    // 序章の案内の一言を社長の欄に出す（PrologueView が出し直す）。null に戻すと本編の一言に戻る
    public void SetPrologueLine(string text)
    {
        _prologueLine = text;
        if (_presidentLine != null) President.SetLine(_presidentLine, PresidentText());
    }

    private string PresidentText()
    {
        if (_prologueLine != null) return _prologueLine;
        if (MotionShown) return MotionPresidentText();
        if (PlanShown) return L.F("{0}を確認しよう。", AppHeader.PlanWordOf(_in.Plan));
        if (ClosedCount() == TotalAgendaCount()) return _in.IsLastTerm ? L.T("最終業績録へ進もう。") : L.F("{0}へ進もう。", _in.LabelOf(_in.PeriodNumber + 1));
        // 議題 01・02 が済み 03 が未採決のときは、次に開く議題 03 を言う（ui-policy 画面の文 4）
        if (ItemClosed(BoardItem.Report) && RevisionDone && HasDismissalItem && !DismissalClosed) return L.F("次は議題0{0}を開こう。", DismissalAgendaNumber);
        if (_waitingSelected.HasValue)
            return _waitingOutcome.ContainsKey(_waitingSelected.Value) ? L.T("ほかの議題を開こう。") : L.T("採決するか、持ち越すか決めよう。");
        if (_selected == BoardItem.Report)
            return _reportRecorded
                ? L.T("決裁の手順を読もう。")
                : L.T("閲覧資料を読んでから記録しよう。");
        if (!_reportRecorded) return L.T("閲覧資料を読んでから記録しよう。");
        if (_decision == BoardDecision.ConfirmDeferred) return L.T("継続審議を議事録に残そう。");
        // 未決議のあいだは結果が無いので、確かめるのでなく採決するか持越しを記録する
        if (_decision == BoardDecision.None) return L.T("採決するか、継続審議を記録しよう。");
        return L.T("決議の結果を見よう。");
    }

    private int ClosedCount()
    {
        // 否決の後に案を現行へ戻すと議題 02 が消える（RevisionRequired が偽）。消えた議題を閉じた数に入れると総数と合わず、次へ進む主ボタンが出ない
        return (_reportRecorded ? 1 : 0) + (_in.RevisionRequired && ItemClosed(BoardItem.Revision) ? 1 : 0) + (_in.WaitingAgendaShown ? _waitingOutcome.Count : 0)
            + (DismissalClosed ? 1 : 0);
    }

    // 取締役会待ちの稟議は期 16 では札にも件数にも入れない（最後の期の取締役会は仕事の報告と最後の年度の判定だけ）。札・必要な手続きの分母・業績録への条件は、この述語で決める
    public static bool WaitingAgendaShown => BoardMainInput.Shared.WaitingAgendaShown;

    // 取締役会の必要な手続き（議事の見出し）。期 16 は職務報告の 1 件だけ（改定議案の投票は出さない・rationale.md の最後の期の行）。票にかける改定案が無い期も 1 件（RevisionHasChange）。GameRunCheck の (z3) はこの関数を期の状態のまま読む
    private const string ReportAgendaTitle = "01 職務報告";
    private const string RevisionAgendaTitle = "02 改定議案";
    public static string[] RequiredAgendaTitles() => TitlesOf(BoardMainInput.Shared);

    private static string[] TitlesOf(BoardInput src) => src.RevisionRequired
        ? new[] { ReportAgendaTitle, RevisionAgendaTitle }
        : new[] { ReportAgendaTitle };

    // 票にかける改定案の有無と議題 02 の要否は本編の入力元が決める（BoardMainInput.RevisionRequired）
    private static bool RevisionRequired => BoardMainInput.Shared.RevisionRequired;
    // 解職の議案（議題の札・議案の紙・議長の一言・次の議題の字）の番号。見える順なので、期 16 は改定議案の札が無く 02（期 1〜15 は 03）
    private int DismissalAgendaNumber => _in.RevisionRequired ? 3 : 2;
    private bool RevisionDone => !_in.RevisionRequired || ItemClosed(BoardItem.Revision);

    // 議事の総数: 必要な手続きに、取締役会待ちの稟議を 1 件ずつ足し（期 16 は足さない）、議案が出ているときは議題 03 を 1 件足す
    private int TotalAgendaCount() => TitlesOf(_in).Length + (_in.WaitingAgendaShown ? _waiting.Count : 0) + (HasDismissalItem ? 1 : 0);

    // 取締役会待ちの議事の札。01 職務報告と同じ押せる札で、押すと下の紙がその稟議になり、採決・持ち越しは紙に出す（人の指示 20261202-248a6593）。
    // 可決・否決は稟議の窓口で解く。持ち越しは窓口を呼ばず、次期の取締役会に同じ議事が再び出る
    private VisualElement WaitingItem(ProposalBridge.BoardWaitingItem item, int number)
    {
        var id = item.Id;
        var button = Button(string.Empty, () => SelectWaiting(id), "board__agenda-item board__button uss-hover board__agenda-item--waiting");
        button.userData = id;
        if (_waitingSelected == id && !PlanShown && !MotionShown) button.AddToClassList("board__agenda-item--selected");
        // 題は 1 行に収め、長い題は末尾を「…」にする（全文は下の紙の題に出る）
        button.Add(Text(AgendaNumber(number) + " " + item.Title, "board__agenda-title board__agenda-title--clip board__bold"));
        button.Add(Text(L.T("取締役会で採決"), "board__agenda-kind"));
        var closed = _waitingOutcome.TryGetValue(id, out var outcome);
        var stamp = Stamped(Icon("board__agenda-stamp board__stamp"));
        stamp.EnableInClassList("board__stamp--done", closed);
        stamp.EnableInClassList("board__agenda-stamp--pending", !closed);
        button.Add(stamp);
        // 「未決」は Terms の置き換え（未決→判断待ち）から外す（議題 02 と同じ）
        button.Add(Text(closed ? outcome : L.T("未決議"), "board__agenda-status " + Terms.NoConvertClass));
        return button;
    }

    public const string WaitingDeferText = "持ち越し";
    public const string WaitingVoteText = "採決する";

    private ProposalBridge.BoardWaitingItem? SelectedWaiting()
    {
        if (!_waitingSelected.HasValue) return null;
        var index = _waiting.FindIndex(item => item.Id == _waitingSelected.Value);
        return index < 0 ? null : _waiting[index];
    }

    private int SelectedWaitingNumber() => WaitingAgendaNumber(Math.Max(0, _waiting.FindIndex(item => item.Id == _waitingSelected)));

    private void SelectWaiting(int id)
    {
        if (_closing || _documentTurning) return;
        var overlay = _planView || _motionView;
        _planView = false;
        _motionView = false;
        if (_detailOpen) _detailOpen = false;
        if (_waitingSelected == id && !overlay) return;
        _waitingSelected = id;
        _notice = string.Empty;
        RefreshAll();
        SwitchDocument();
    }

    private void VoteWaiting(int id)
    {
        if (_waitingOutcome.ContainsKey(id)) return;
        if (!_in.ResolveWaiting(id, out var passed, out var yes, out var no, out var reason))
        {
            // 通知は 330px（14px で約 22 字）に収める。reason は DecisionOutcome の名（最長 19 字）
            _notice = L.F("議事を記録できませんでした（{0}）。", reason);
            Sfx.Play(Sfx.Cue.Deny);
            RefreshAll();
            return;
        }

        _waitingOutcome[id] = passed ? L.T("可決") : L.T("否決");
        _notice = L.F("採決：賛成{0}・反対{1}で{2}。", yes, no, (passed ? L.T("可決") : L.T("否決")));
        RefreshAll();
        UpdateDocStamp(true, null);
    }

    private void DeferWaiting(int id)
    {
        if (_waitingOutcome.ContainsKey(id)) return;
        _waitingOutcome[id] = WaitingDeferText;
        _notice = string.Empty;
        RefreshAll();
        UpdateDocStamp(true, null);
    }

    private static void Turn(VisualElement paper, float offset, float opacity)
    {
        paper.style.translate = new Translate(34f * offset, 0f);
        paper.style.rotate = new Rotate(1.5f * offset);
        paper.style.opacity = opacity;
    }

    private static void ClearTurn(VisualElement element)
    {
        element.style.translate = StyleKeyword.Null;
        element.style.rotate = StyleKeyword.Null;
        element.style.opacity = StyleKeyword.Null;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
        return element;
    }

    private static VisualElement Plate(float left, float top, float width, float height)
    {
        var plate = Box("board__plate");
        plate.pickingMode = PickingMode.Ignore;
        plate.style.left = left + 3f;
        plate.style.top = top + 4f;
        plate.style.width = width;
        plate.style.height = height;
        return plate;
    }

    private static VisualElement Icon(string classNames)
    {
        var element = Box("board__pic " + classNames);
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Stamped(VisualElement stamp)
    {
        var mark = Text(string.Empty, "board__stamp-mark");
        mark.pickingMode = PickingMode.Ignore;
        stamp.Add(mark);
        return stamp;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.AddToClassList("board__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Label Line(VisualElement parent, string value, float left, float top, float width, string extraClass)
    {
        var label = Text(value, "board__text");
        if (extraClass != null) label.AddToClassList(extraClass);
        label.style.left = left;
        label.style.top = top;
        label.style.width = width;
        parent?.Add(label);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("board__button");
        button.AddToClassList("uss-hover");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }
}

using System;
using UnityEngine;
using UnityEngine.UIElements;
using CirculationDocument = CirculationBridge.Document;

public sealed class CirculationView
{
    private const int OverlayMilliseconds = 200;
    private const int StickerMilliseconds = 200;
    private const float GlowCurrentLeft = 310f;
    // 右の欄の一番上の札（確認の期限）。紙の × の左に収める（× は紙の右上・HqProposalView.PaperCloseLeft）。GameRunCheck の (z23) が inline の値を読む
    private const float DeadlineLeft = 468f;
    private const float DeadlineWidth = 180f;
    private const float DeadlineHeight = 40f;
    // 全文の幕の押す（確認印）と既読の印・字。右の欄の札の下端（270）より下・左の段の文の右に置く。GameRunCheck の (z24) が inline の値を読む
    private const float FoldStampLeft = 490f;
    private const float FoldStampTop = 278f;
    private const float FoldStampSize = 72f;
    private const float FoldPromptLeft = 572f;
    private const float FoldPromptTop = 302f;
    private const float FoldPromptWidth = 120f;
    private const float FoldPromptHeight = 24f;
    private const float FoldReadLeft = 498f;
    private const float FoldReadTop = 286f;
    private const float FoldReadSize = 56f;
    // 幕の中の受理印の箱と字。字と箱は inline で置く（GameRunCheck の (z24) が字の行数と行の高さで枠に収まるかを読む）。行の高さは字の大きさの ReceivedLineFactor 倍（画像で測った値）
    public const float ReceivedLineFactor = 1.42f;
    public const float ReceivedBorderWidth = 2f;
    private const float FoldReceivedLeft = 490f;
    private const float FoldReceivedTop = 34f;
    private const float FoldReceivedWidth = 120f;
    private const float FoldReceivedHeight = 75f;
    private const float FoldReceivedWordTop = 5f;
    private const float FoldReceivedWordHeight = 22f;
    private const float FoldReceivedWordSize = 14f;
    private const float FoldReceivedPeriodTop = 27f;
    private const float FoldReceivedPeriodHeight = 40f;
    private const float FoldReceivedPeriodSize = 13f;

    // 根拠: fullgame-flow.md H15「適用規程」（604 行）。Terms の「決裁規程」→「承認のルール」の置き換え後の語で書く
    private const string RuleName = "決裁規程";

    private readonly VisualElement _host;
    private readonly VisualElement _route;
    private readonly VisualElement _paperHost;
    private readonly VisualElement _overlay;
    private readonly VisualElement _actions;
    private VisualElement _glow;
    private VisualElement _faceProposer;
    private VisualElement _faceApprover;
    private Label _capProposer;
    private Label _capCurrent;
    private VisualElement _currentPaper;
    private VisualElement _stamp;
    private Button _stampButton;
    private Label _stampPrompt;
    private Label _foldState;
    private Button _favorableOpinion;
    private Button _cautiousOpinion;
    private Label _opinionLine;
    private Label _deadline;
    private int _selectedIndex;
    private MotionFlag _stamping;
    private bool _overlayOpen;
    private MotionFlag _overlayBusy;

    private CirculationDocument[] _documents => CirculationBridge.Documents;

    private CirculationDocument SelectedDocument => _documents[_selectedIndex];

    public CirculationView()
    {
        _host = Box("circ");
        ScreenTag.Mark(_host, 7, "回覧（机のオーバーレイ）");
        var stylesheet = Resources.Load<StyleSheet>("Circulation/Circulation");
        if (stylesheet != null) _host.styleSheets.Add(stylesheet);
        _route = BuildRoute();
        _paperHost = Box("circ__paper-host");
        _paperHost.pickingMode = PickingMode.Ignore;
        _overlay = Box("circ__overlay");
        _overlay.pickingMode = PickingMode.Ignore;
        _actions = BuildActions();
        _host.Add(_route);
        _host.Add(_paperHost);
        _host.Add(_overlay);
        _host.Add(_actions);
    }

    public VisualElement Root => _host;

    // 机の上に重ねる 1 枚。閲と意見の札は CirculationBridge が Core に書く。紙を替えるとき、前の紙の全文の幕と押印の途中の状態は捨てる（残ると次の紙が押せず、前の書類の全文が重なる）
    public VisualElement BuildDeskPaper(int index)
    {
        _selectedIndex = index;
        _overlay.RemoveFromClassList("circ__overlay--open");
        _overlay.Clear();
        _overlayOpen = false;
        _overlayBusy = false;
        _stamping = false;
        _actions.style.display = StyleKeyword.Null;
        _foldState = null;
        ShowSelectedPaper();
        _deadline.text = SelectedDocument.ClosedUnread ? L.T("期限を過ぎて\n未読のまま綴じた") : L.F("確認の期限 {0}", CirculationBridge.DeadlineTwoLines(SelectedDocument));
        RefreshOpinion();
        return _host;
    }

    private bool Blocked() => _stamping || _overlayOpen;

    private void ShowSelectedPaper()
    {
        _paperHost.Clear();
        var paper = BuildPaper(SelectedDocument);
        _paperHost.Add(paper);
        _currentPaper = paper;
        _stamp = paper.Q<VisualElement>("circulationReadStamp");
        _stampButton = paper.Q<Button>("circulationStampButton");
        _stampPrompt = paper.Q<Label>("circulationStampPrompt");
        UpdateRoute();
    }

    private VisualElement BuildRoute()
    {
        var route = Box("circ__route");
        route.pickingMode = PickingMode.Ignore;
        _glow = Deco("circ__glow");
        route.Add(_glow);
        _faceProposer = Deco("circ__face circ__face--a");
        route.Add(_faceProposer);
        _faceApprover = Deco("circ__face circ__face--b");
        route.Add(_faceApprover);
        route.Add(Deco("circ__face circ__face--c"));
        route.Add(Deco("circ__arrow circ__arrow--first"));
        route.Add(Deco("circ__arrow circ__arrow--second"));
        _capProposer = Text(string.Empty, "circ__route-cap circ__route-cap--a");
        _capCurrent = Text(string.Empty, "circ__route-cap circ__route-cap--b");
        route.Add(_capProposer);
        route.Add(_capCurrent);
        route.Add(Text(L.T("回覧中 社長（あなた）"), "circ__route-cap circ__route-cap--c"));
        return route;
    }

    private void UpdateRoute()
    {
        _glow.style.left = GlowCurrentLeft;
        var routed = SelectedDocument;
        _capProposer.text = L.F("起案 {0}", routed.Proposer);
        _capCurrent.text = L.F("専決 {0}", routed.Approver);
        PaintFace(_faceProposer, routed.ProposerKey);
        PaintFace(_faceApprover, routed.ApproverKey);
    }

    // 貼れないとき（鍵が無い・絵が出ない）は丸ごと隠す。空の丸は人を指さない（docs/ui/components/C06-person-remark.md:38「個人不明なら架空の話者を付けない」）
    private static void PaintFace(VisualElement face, string key)
    {
        face.style.display = FaceArt.TryPaint(face, key, FaceArt.Use.Face) ? StyleKeyword.Null : DisplayStyle.None;
    }

    private VisualElement BuildActions()
    {
        var actions = Box("circ__actions");
        actions.pickingMode = PickingMode.Ignore;

        var deadline = Box("circ__deadline");
        deadline.style.left = DeadlineLeft;
        deadline.style.top = 0f;
        deadline.style.width = DeadlineWidth;
        deadline.style.height = DeadlineHeight;
        deadline.Add(Deco("circ__deadline-icon circ__icon--hourglass"));
        _deadline = Text(string.Empty, "circ__deadline-text");
        deadline.Add(_deadline);
        actions.Add(deadline);

        _favorableOpinion = Button(CirculationBridge.Favorable, () => SelectOpinion(true, L.T("良"), 744f), "circ__tag circ__tag--favorable circ__serif circ__opinion-control");
        _cautiousOpinion = Button(CirculationBridge.Cautious, () => SelectOpinion(false, L.T("慎"), 744f), "circ__tag circ__tag--cautious circ__serif circ__opinion-control");
        _favorableOpinion.Add(Text(L.T("選択中"), "circ__tag-chip"));
        _cautiousOpinion.Add(Text(L.T("選択中"), "circ__tag-chip"));
        _opinionLine = Text(string.Empty, "circ__opinion-line");
        actions.Add(_opinionLine);
        actions.Add(_favorableOpinion);
        actions.Add(_cautiousOpinion);
        // 見比べ ab275o 場面 1 で、印が承認か記録か分かるのはこの字だと言われた（「？」の札だけでは足りない）
        actions.Add(Text(L.T("確認印は既読の印です。\n承認ではありません。"), "circ__relation"));
        actions.Add(President.HelpButton(L.T("確認印"), HelpHost, 652, 58));

        return actions;
    }

    private VisualElement BuildPaper(CirculationDocument document)
    {
        var paper = Button(string.Empty, () => OpenOverlay(), "circ__paper");
        paper.Add(Text(document.ListTitle, "circ__paper-title circ__serif"));
        paper.Add(Deco("circ__paper-line circ__paper-line--0"));
        paper.Add(Text(FirstOr(document.ContentLines, L.F("専決 {0}", document.Approver)), "circ__paper-copy circ__paper-copy--0 circ__serif"));
        paper.Add(Deco("circ__paper-line circ__paper-line--1"));
        paper.Add(Text(L.F("基準額 {0}", document.AmountText), "circ__paper-copy circ__paper-copy--1 circ__serif"));
        paper.Add(Deco("circ__paper-line circ__paper-line--2"));
        paper.Add(ReceivedStamp("circ__paper-received", document));
        var stampButton = Button(string.Empty, MarkRead, "circ__stamp-button");
        stampButton.name = "circulationStampButton";
        // 押す前に結果の「既読」を出すと、もう読んだ印に見える（Astra 136 A1・141 a5・145 a11）
        stampButton.Add(Text(L.T("押す"), "circ__stamp-draft circ__seal-text circ__seal-text--big"));
        paper.Add(stampButton);
        var stampPrompt = Text(L.T("確認印を押す"), "circ__stamp-prompt");
        stampPrompt.name = "circulationStampPrompt";
        paper.Add(stampPrompt);
        var stamp = Deco("circ__read-stamp circ__read-stamp--text");
        stamp.Add(Text(L.T("既読"), "circ__seal-text circ__seal-text--big"));
        stamp.name = "circulationReadStamp";
        paper.Add(stamp);
        RefreshReadStamp(document, stamp, stampButton, stampPrompt);
        paper.Add(Deco("circ__paper-clip"));
        // 「詳細」では何を読めば意見の材料になるか分からなかった（Astra 159 a-B8）。開く紙の中身（原案の全文・今期の確保額）を名前にする
        paper.Add(Button(L.T("全文・費用・承認記録"), () => OpenOverlay(), "circ__detail-button"));
        if (document.Opinion != null) AttachSticker(paper, document.Opinion == CirculationBridge.Favorable ? L.T("良") : L.T("慎"), 0f, 0f, false);
        return paper;
    }

    // 実行の印（専決で実行した期の字）。焼き込みの画像は使わず、期の字は回覧に置かれた期を読む。年と四半期は別の行に置く（印の幅に 1 行で入らない）
    // 3 字。印の幅 100 に収め、Terms の言い換え（専決→単独承認）で題に食い込まない
    private const string ReceivedWord = "実行済み";

    // 取締役会で止まった・否決された・実行されなかった稟議は「実行済」と押さない（印の幅に 3 字まで）
    private static string StampWord(CirculationDocument document) =>
        document.BoardWord == CirculationBridge.BoardWaiting ? L.T("決議待") : document.BoardWord == CirculationBridge.BoardRejected ? L.T("否決") : document.BoardWord == CirculationBridge.NotExecuted ? L.T("未実行") : document.BoardWord == CirculationBridge.Withdrawn ? L.T("取り下げ") : ReceivedWord;

    private static VisualElement ReceivedStamp(string classNames, CirculationDocument document)
    {
        var stamp = Deco(classNames + " circ__received");
        stamp.Add(Text(StampWord(document), "circ__received-word circ__serif"));
        stamp.Add(Text(ReceivedPeriodText(document), "circ__received-period circ__serif"));
        return stamp;
    }

    // 幕の中の受理印。紙の受理印（USS）と同じ字だが、箱が大きいので字と箱を inline で置く（(z24) が収まりを見る）
    private static VisualElement FoldReceivedStamp(CirculationDocument document)
    {
        var stamp = Place(Deco("circ__d-received circ__received"), FoldReceivedLeft, FoldReceivedTop, FoldReceivedWidth, FoldReceivedHeight);
        var inner = FoldReceivedWidth - 2f * ReceivedBorderWidth;
        stamp.Add(SizedText(StampWord(document), "circ__received-word circ__serif", 0f, FoldReceivedWordTop, inner, FoldReceivedWordHeight, FoldReceivedWordSize));
        stamp.Add(SizedText(ReceivedPeriodText(document), "circ__received-period circ__serif", 0f, FoldReceivedPeriodTop, inner, FoldReceivedPeriodHeight, FoldReceivedPeriodSize));
        return stamp;
    }

    private static Label SizedText(string value, string classNames, float left, float top, float width, float height, float fontSize)
    {
        var label = Text(value, classNames);
        Place(label, left, top, width, height);
        label.style.fontSize = fontSize;
        return label;
    }

    private static string ReceivedPeriodText(CirculationDocument document) => GameRun.LabelOf(Math.Max(1, GameRun.PeriodOfTick(document.CirculatedTick))).Replace(" ", "\n");

    private static string FoldStateText(CirculationDocument document) => L.F("現在：{0}", CirculationBridge.StateText(document));

    private static string FirstOr(string[] lines, string fallback) => lines != null && lines.Length > 0 ? lines[0] : fallback;

    private static void RefreshReadStamp(CirculationDocument document, VisualElement stamp, Button stampButton, Label stampPrompt)
    {
        // 未閲で綴じた回覧と、期を閉じた後は押せない（§5.2・CirculationBridge.CanWrite）
        var stampable = CirculationBridge.InTray(document) && CirculationBridge.CanWrite;
        stamp.EnableInClassList("circ__read-stamp--visible", document.IsRead);
        stampButton.style.display = stampable ? DisplayStyle.Flex : DisplayStyle.None;
        stampPrompt.style.display = stampable ? DisplayStyle.Flex : DisplayStyle.None;
    }

    private void OpenOverlay()
    {
        if (Blocked() || _overlayBusy) return;
        _overlayBusy = true;
        Sfx.Play(Sfx.Cue.Paper);
        _overlay.Clear();
        var panel = BuildDetail(SelectedDocument);
        _overlay.Add(panel);
        _overlay.AddToClassList("circ__overlay--open");
        _actions.style.display = DisplayStyle.None;
        SetDeskPagingShown(false);
        Scrim.Apply(_overlay, CloseOverlay);
        _overlayOpen = true;
        _overlay.experimental.animation.Start(0f, 1f, OverlayMilliseconds, (_, t) => panel.style.translate = new Translate(0f, 24f * (1f - t)))
            .OnCompleted(() =>
            {
                panel.style.translate = StyleKeyword.Null;
                _overlayBusy = false;
            });
    }

    private void CloseOverlay()
    {
        if (!_overlayOpen || _overlayBusy) return;
        _overlay.RemoveFromClassList("circ__overlay--open");
        _overlay.Clear();
        _overlayOpen = false;
        _actions.style.display = StyleKeyword.Null;
        SetDeskPagingShown(true);
        _foldState = null;
        RestorePaperStamp();
    }

    // 幕を開いている間は紙の外の頁送り（‹ › と「n / m件」）を隠す。机の層の子で、紙の右下に重なり、幕の中の押す（確認印）と字を覆うため（ui-policy 原則 11：層 2 が開いている間は層 1 の操作を止める）
    private static readonly string[] DeskPagingClasses = { "hq__circ-paper-prev", "hq__circ-paper-next", "hq__circ-paper-count" };

    private void SetDeskPagingShown(bool shown)
    {
        var layer = HelpHost();
        foreach (var className in DeskPagingClasses)
        {
            var element = layer.Q<VisualElement>(className: className);
            if (element == null) continue;
            if (shown) element.style.display = StyleKeyword.Null;
            else element.style.display = DisplayStyle.None;
        }
    }

    // 幕を閉じたら、紙の押す・既読の印を紙のものに戻して読了の状態を映す（幕の中で押した印は幕のもの）
    private void RestorePaperStamp()
    {
        if (_currentPaper == null) return;
        _stamp = _currentPaper.Q<VisualElement>("circulationReadStamp");
        _stampButton = _currentPaper.Q<Button>("circulationStampButton");
        _stampPrompt = _currentPaper.Q<Label>("circulationStampPrompt");
        if (_stamp != null && _stampButton != null && _stampPrompt != null) RefreshReadStamp(SelectedDocument, _stamp, _stampButton, _stampPrompt);
    }

    // 「？」の窓は机の層に開く。層は 960×540 で原点にあり、窓の中心 (480, 270) が画面の中央になるので、窓も × も画面の内に入る
    private VisualElement HelpHost() => _host.parent ?? _host;

    // 紙の上に開いた物を上から一つ閉じる（「？」の札・全文の幕）。何も開いていなければ false。紙の × と Esc はこれを使う
    public bool CloseTop()
    {
        var slip = HelpHost().Q(className: "slip-veil");
        if (slip != null)
        {
            slip.RemoveFromHierarchy();
            return true;
        }
        if (!_overlayOpen) return false;
        CloseOverlay();
        return true;
    }

    private VisualElement BuildDetail(CirculationDocument document)
    {
        var panel = Box("circ__detail");
        panel.Add(Text(L.F("回覧 ／ {0} ／ {1}", document.Department, document.Number), "circ__d-category"));
        panel.Add(Text(document.Title, "circ__d-title circ__serif"));
        panel.Add(Text(L.F("専決済み・{0}", (document.BoardWord ?? ReceivedWord)), "circ__d-status"));
        for (var i = 0; i < 5; i++) panel.Add(Deco("circ__d-rule circ__d-rule--" + i));
        panel.Add(Deco("circ__d-divider"));
        // 欄は 1 行ずつ（幅を越える字は省略）。内容は先頭の 1 行と残りの件数、効果と負担は 2 行に分ける
        var content = document.ContentLines ?? Array.Empty<string>();
        var points = document.KeyPoints ?? Array.Empty<string>();
        panel.Add(Text(L.F("内容　{0}{1}", FirstOr(content, "—"), (content.Length > 1 ? L.F("　ほか{0}件", (content.Length - 1)) : string.Empty)), "circ__d-copy circ__d-copy--summary circ__serif"));
        panel.Add(Text(points.Length > 0 ? FitPoint(points[0]) : string.Empty, "circ__d-copy circ__d-copy--detail circ__serif"));
        panel.Add(Text(L.F("起案：{0}", document.Proposer), "circ__d-record circ__d-record--first"));
        if (points.Length > 1) panel.Add(Text(FitPoint(points[1]), "circ__d-record circ__d-record--second"));
        panel.Add(Text(L.F("承認者：{0}", document.Approver), "circ__d-record circ__d-record--third"));
        panel.Add(Text(L.F("第{0}版 ／ 確認の期限：{1}", document.Version, CirculationBridge.DeadlineInline(document)), "circ__d-record circ__d-record--fourth"));
        panel.Add(FoldReceivedStamp(document));
        // 根拠: fullgame-flow.md H15「適用規程」（604 行）と「判定額360CU、適用規程第3版」（615 行）。基準額で承認者を決める専決を明記する
        panel.Add(Text(L.F("適用：{0}", RuleName), "circ__d-applied circ__d-applied--name"));
        panel.Add(Text(L.F("基準額 {0}\nこの額で承認者が決まる", document.AmountText), "circ__d-applied circ__d-applied--amount"));
        _foldState = Text(FoldStateText(document), "circ__d-state");
        panel.Add(_foldState);
        panel.Add(Text(L.T("未読でも四半期は進みます。"), "circ__d-guide circ__d-guide--first"));
        // 幕の中の押す（確認印）。右の欄は幕の間は出さないので、押す所は幕の右下に置く。押す・既読の印・字は紙のもの（BuildPaper）と同じ部品で、押すと紙の押印と同じ（MarkRead）。幕を閉じたら紙のものに戻す（RestorePaperStamp）
        var foldStampButton = Button(string.Empty, MarkRead, "circ__stamp-button");
        foldStampButton.name = "circulationFoldStampButton";
        foldStampButton.Add(Text(L.T("押す"), "circ__stamp-draft circ__seal-text circ__seal-text--big"));
        panel.Add(Place(foldStampButton, FoldStampLeft, FoldStampTop, FoldStampSize, FoldStampSize));
        var foldPrompt = Text(L.T("確認印を押す"), "circ__stamp-prompt");
        foldPrompt.name = "circulationFoldStampPrompt";
        panel.Add(Place(foldPrompt, FoldPromptLeft, FoldPromptTop, FoldPromptWidth, FoldPromptHeight));
        var foldRead = Deco("circ__read-stamp circ__read-stamp--text");
        foldRead.Add(Text(L.T("既読"), "circ__seal-text circ__seal-text--big"));
        foldRead.name = "circulationFoldReadStamp";
        panel.Add(Place(foldRead, FoldReadLeft, FoldReadTop, FoldReadSize, FoldReadSize));
        RefreshReadStamp(document, foldRead, foldStampButton, foldPrompt);
        _stamp = foldRead;
        _stampButton = foldStampButton;
        _stampPrompt = foldPrompt;
        return panel;
    }

    // 要点の行（「負担：A・B・C」）が欄（幅 430px・12px）を越えるときは、入る項目まで出して残りを「ほかN項目」にまとめる。省略の「…」で項目が途中で切れていた（版 20 の通しプレイ A 282・20261119-b983b924）。幅は全角 12px・半角 7px で見積もる（tools/text_width.py の実測で 7px は半角の上限側）
    private const float PointWidth = 430f;

    private static string FitPoint(string point)
    {
        var colon = point.IndexOf('：');
        if (colon < 0 || EstimateWidth(point) <= PointWidth) return point;
        var head = point.Substring(0, colon + 1);
        var items = point.Substring(colon + 1).Split('・');
        for (var keep = items.Length - 1; keep >= 1; keep--)
        {
            var text = L.F("{0}ほか{1}件", head + string.Join(L.Sep, items, 0, keep), (items.Length - keep));
            if (EstimateWidth(text) <= PointWidth) return text;
        }
        return point;
    }

    private static float EstimateWidth(string text)
    {
        var width = 0f;
        foreach (var c in text) width += c < 0x80 ? 7f : 12f;
        return width;
    }

    private void MarkRead()
    {
        // 幕の中の押す（幕は開いたまま押せる）も通すので、止めるのは押印の途中だけ
        if (_stamping) return;
        var document = SelectedDocument;
        if (!CirculationBridge.InTray(document)) return;
        var stamp = _stamp;
        if (stamp == null) return;
        // 閲は押した時点で記録する（印の動きの途中で紙を替えると動きの終わりが来ず、記録が落ちる恐れがあるため）。動きは見た目だけ
        if (!CirculationBridge.MarkRead(document)) return;
        _stamping = true;
        stamp.style.display = DisplayStyle.Flex;
        Parts.StampFall(stamp).OnCompleted(() =>
        {
            Parts.ClearStampMotion(stamp);
            Parts.StampShake(stamp).OnCompleted(() =>
            {
                Parts.ClearStampMotion(stamp);
                RecordRead(document);
            });
        });
    }

    // 押した書類だけを既読にする。紙を替えた後に終わった押印でも、いま選ばれている紙の印だけを直す
    private void RecordRead(CirculationDocument document)
    {
        CirculationBridge.MarkRead(document);
        if (document == SelectedDocument && _stamp != null && _stampButton != null && _stampPrompt != null)
            RefreshReadStamp(document, _stamp, _stampButton, _stampPrompt);
        if (_foldState != null && document == SelectedDocument) _foldState.text = FoldStateText(document);
        RefreshOpinion();
        _stamping = false;
    }

    private void SelectOpinion(bool favorable, string mark, float tagLeft)
    {
        if (Blocked() || !CirculationBridge.AddOpinion(SelectedDocument, favorable)) return;
        RefreshOpinion();
        if (_currentPaper != null) AttachSticker(_currentPaper, mark, tagLeft - 410f, -60f, true);
    }

    private static void AttachSticker(VisualElement paper, string mark, float fromX, float fromY, bool animate)
    {
        paper.Q<VisualElement>("circulationSticker")?.RemoveFromHierarchy();
        var sticker = Deco("circ__sticker");
        sticker.name = "circulationSticker";
        sticker.Add(Text(mark, "circ__sticker-text circ__serif"));
        paper.Add(sticker);
        if (!animate) return;
        sticker.experimental.animation.Start(0f, 1f, StickerMilliseconds, (element, t) =>
        {
            element.style.translate = new Translate(fromX * (1f - t), fromY * (1f - t));
        }).OnCompleted(() => sticker.style.translate = StyleKeyword.Null);
    }

    private void RefreshOpinion()
    {
        if (_favorableOpinion == null || _cautiousOpinion == null) return;
        var ready = SelectedDocument.IsRead && CirculationBridge.CanWrite;
        _opinionLine.text = SelectedDocument.ClosedUnread ? L.T("期限を過ぎたので、\n意見は添えられません")
            : !CirculationBridge.CanWrite ? L.T("締めた後は押せません。\n翌四半期から押せます")
            : !SelectedDocument.IsRead ? L.T("意見は、読んだ後に\n添えられます")
            : SelectedDocument.Opinion == null ? L.T("意見を添える（任意）") : L.F("選んだ意見：{0}", SelectedDocument.Opinion);
        _opinionLine.EnableInClassList("circ__opinion-line--locked", !ready);
        _favorableOpinion.EnableInClassList("circ__opinion-control--ready", ready);
        _cautiousOpinion.EnableInClassList("circ__opinion-control--ready", ready);
        _favorableOpinion.EnableInClassList("circ__tag--selected", SelectedDocument.Opinion == CirculationBridge.Favorable);
        _cautiousOpinion.EnableInClassList("circ__tag--selected", SelectedDocument.Opinion == CirculationBridge.Cautious);
    }

    private static void ClearStampMotion(VisualElement stamp)
    {
        if (stamp == null) return;
        stamp.style.opacity = StyleKeyword.Null;
        stamp.style.translate = StyleKeyword.Null;
        stamp.style.rotate = StyleKeyword.Null;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        AddClasses(element, classNames);
        return element;
    }

    private static VisualElement Deco(string classNames)
    {
        var element = Box(classNames);
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Place(VisualElement element, float left, float top, float width, float height)
    {
        element.style.position = Position.Absolute;
        element.style.left = left;
        element.style.top = top;
        element.style.width = width;
        element.style.height = height;
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("circ__label");
        AddClasses(label, classNames);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("circ__button");
        AddClasses(button, classNames);
        return button;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}

using System;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class RulesView
{
    private const int OpenCloseMilliseconds = 200;
    private const int DetailMilliseconds = 200;
    // 幕は上下の帯（80〜492）の間だけ。紙は幕の中央（座標は幕の左上から）
    private const float SheetScrimTop = 80f;
    private const float SheetScrimBottom = 492f;
    private const float SheetWidth = 644f;
    // 紙の内側の余白 24（tokens.md「余白」）で中身の上下が収まる高さ
    private const float SheetHeight = 300f;
    private const float SheetLeft = (960f - SheetWidth) / 2f;
    private const float SheetTop = (SheetScrimBottom - SheetScrimTop - SheetHeight) / 2f;

    private readonly Action _returnToBoard;
    private readonly bool _fromBoard;
    private readonly VisualElement _root;
    private VisualElement _bookContentHost;
    private VisualElement _currentBookContent;
    private VisualElement _president;
    private VisualElement _detailScrim;
    private VisualElement _detailShadow;
    private VisualElement _detailPanel;
    private MotionFlag _detailClosing;
    private bool _limitEditorOpen;
    private Label _boardTitleLine;
    private Label _boardDraftLine;
    private MotionFlag _closing;

    // 専決の表の行（ringi-spec §7.1。運営費は設備・料金・資金以外の操作〔広告・人事など〕）。最後の行は社長留保（上場・料金の 10% 超の変更）
    private static readonly string[] KindNames = { L.T("設備"), L.T("運営費"), L.T("料金"), L.T("資金"), L.T("上場") };
    private static readonly DelegationKind[] Kinds = { DelegationKind.Capex, DelegationKind.Running, DelegationKind.Price, DelegationKind.Finance };

    public VisualElement Root => _root;

    public RulesView(Action returnToBoard, bool fromBoard)
    {
        _returnToBoard = returnToBoard;
        _fromBoard = fromBoard;
        _root = Box("rules");
        // 地は社内の画面と同じ白樺の木目（ユーザーの v40 の指摘・地の色は USS の surface-ground）
        WoodGrain.Apply(_root);
        ScreenTag.Mark(_root, 15, "決裁規程");
        _root.name = "rulesView";
        var stylesheet = Resources.Load<StyleSheet>("Rules/Rules");
        if (stylesheet == null)
            Debug.LogWarning("RulesView: Rules.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        // 角丸などの値は共通部品の変数から読む（Rules.uss の var(--radius-tag)）
        Parts.AttachTokens(_root);
        Build();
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
        }).OnCompleted(() => completed?.Invoke());
    }

    private void StartOpen()
    {
        if (_closing) return;
        _root.experimental.animation.Start(0f, 1f, OpenCloseMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            element.style.translate = new Translate(0f, 12f * (1f - t));
        }).OnCompleted(ClearRootAnimation);
    }

    private void ClearRootAnimation()
    {
        _root.style.opacity = StyleKeyword.Null;
        _root.style.translate = StyleKeyword.Null;
    }

    private void Build()
    {
        _root.Clear();
        if (_fromBoard)
        {
            _root.Add(AppHeader.BuildSpecial("record", L.T("← 取締役会"), RequestReturn, string.Empty, L.T("✓ 保存済み")));
            // 取締役会の題（BoardView の board__heading）と同じ位置・大きさにそろえ、帯の下の空きを埋める
            var heading = Box("rules__board-heading");
            heading.pickingMode = PickingMode.Ignore;
            heading.Add(Text(L.T("決裁規程"), "rules__board-heading-title"));
            heading.Add(Text(L.F("{0}末", AppHeader.Period), "rules__board-heading-period"));
            _root.Add(heading);
            var workspace = Box("rules__workspace");
            workspace.pickingMode = PickingMode.Ignore;
            workspace.Add(BuildBoardComparison());
            _root.Add(workspace);
            _root.Add(BuildFooter());
        }
        else
        {
            // 層 2 の紙 1 枚だけ。下の情報の画面を共通の幕で暗くし、上下の帯は情報の画面のものを押せるまま残す（ui-policy.md「全画面の型」1・原則 8）
            _root.AddToClassList("rules--overlay");
            _root.pickingMode = PickingMode.Ignore;
            var overlay = Box("rules__overlay");
            overlay.style.top = SheetScrimTop;
            overlay.style.height = SheetScrimBottom - SheetScrimTop;
            var workspace = Box("rules__workspace");
            workspace.pickingMode = PickingMode.Ignore;
            workspace.Add(Plate(SheetLeft, SheetTop, SheetWidth, SheetHeight));
            var book = Box("rules__book");
            book.style.left = SheetLeft;
            book.style.top = SheetTop;
            book.style.height = SheetHeight;
            book.pickingMode = PickingMode.Position;
            _bookContentHost = Box("rules__book-content-host");
            _currentBookContent = BuildBookContent();
            _bookContentHost.Add(_currentBookContent);
            book.Add(_bookContentHost);
            book.Add(PaperClose.Create(RequestReturn));
            workspace.Add(book);
            overlay.Add(workspace);
            Scrim.Apply(overlay, RequestReturn);
            _root.Add(overlay);
        }
        RefreshChrome();
    }

    // 根拠: PL 裁定 astra-rules-ui-answer.md（比較表は役職別の限度額・今期U換算・次期は再計算と明示）
    private VisualElement BuildBoardComparison()
    {
        var host = Ignored(Box("rules__cmp-host"));
        host.Add(Plate(16f, 92f, 928f, 392f));
        host.Add(Placed(Ignored(Box("rules__cmp-paper")), 16f, 92f));
        _boardTitleLine = Ignored(Text(BoardTitleText(), "rules__cmp-title"));
        host.Add(Placed(_boardTitleLine, 40f, 104f));
        // 割合が何に掛かるかを先に書く（「100%」を売上の 100% と読ませない・検収 A-01）
        host.Add(Placed(Ignored(Text(BasisLine, "rules__cmp-sub")), 40f, 128f));
        host.Add(Placed(Ignored(Text(L.T("限度額までの稟議は役職者が決める。割合は取締役会の採決で決める。"), "rules__cmp-sub")), 40f, 146f));
        _boardDraftLine = Ignored(Text(DraftLineText(), "rules__cmp-draft"));
        host.Add(_boardDraftLine);
        // 提出後は編集の入口を閉じ、同じ位置に字「提出済み」を置く（押せない物をボタンの形で置かない・根拠: docs/showcase/ui-policy.md 原則 7）
        if (RulesSession.Submitted.HasValue) host.Add(Ignored(Text(L.T("提出済み"), "rules__cmp-limit-done")));
        else host.Add(Button(L.T("割合を変える ›"), OpenLimitEditor, "rules__picker-return rules__cmp-limit-open"));
        _boardTable = Ignored(Box("rules__cmp-host"));
        host.Add(_boardTable);
        FillBoardTable();
        host.Add(BuildBoardNumbers());
        return host;
    }

    private VisualElement _boardTable;

    private const float CmpRoleLeft = 41f;
    private const float CmpNowLeft = 150f;
    private const float CmpAfterLeft = 320f;
    // 変更の札は改定後の割合の字（20px・最大 4 字）の右に置き、値と結び付ける（検収 A-16）
    private const float CmpTagLeft = CmpAfterLeft + 84f;
    private const float CmpHeadTop = 170f;
    private const float CmpRowTop = 202f;
    private const float CmpRowPitch = 76f;

    // 役職ごとに 今 と 改定後（案）の割合と設備単独の限度額を並べ、変わった行に札を付ける。閉じたとき（RefreshBoardDraftLine）に作り直す
    private void FillBoardTable()
    {
        _boardTable.Clear();
        var current = RulesSession.Current;
        var draft = RulesSession.Draft;
        _boardTable.Add(Placed(Ignored(Text(L.T("役職"), "rules__cmp-head")), CmpRoleLeft, CmpHeadTop));
        _boardTable.Add(Placed(Ignored(Text(L.F("今（第{0}版）", RulesSession.RuleVersion), "rules__cmp-head")), CmpNowLeft, CmpHeadTop));
        _boardTable.Add(Placed(Ignored(Text(L.T("改定後（案）"), "rules__cmp-head")), CmpAfterLeft, CmpHeadTop));
        for (var i = 0; i < RulesPresentation.Ranks.Length; i++)
        {
            var rank = RulesPresentation.Ranks[i];
            var top = CmpRowTop + CmpRowPitch * i;
            int now = current.PctOf(rank), after = draft.PctOf(rank);
            _boardTable.Add(Placed(Ignored(Text(RulesPresentation.RankName(rank), "rules__cmp-metric rules__cmp-role")), CmpRoleLeft, top));
            _boardTable.Add(Placed(Ignored(Text(now + "%", "rules__cmp-cell")), CmpNowLeft, top));
            _boardTable.Add(Placed(Ignored(Text(CmpLimitText(rank, now), "rules__cmp-cell-sub")), CmpNowLeft, top + 26f));
            _boardTable.Add(Placed(Ignored(Text(after + "%", "rules__cmp-cell rules__cmp-cell--after")), CmpAfterLeft, top));
            _boardTable.Add(Placed(Ignored(Text(CmpLimitText(rank, after), "rules__cmp-cell-sub")), CmpAfterLeft, top + 26f));
            if (now != after) _boardTable.Add(Placed(Ignored(Text(L.T("変更"), "rules__cmp-tag")), CmpTagLeft, top + 4f));
        }
    }

    private static string CmpLimitText(OfficerRank rank, int pct) =>
        pct == 0 ? L.T("専決なし") : L.F("設備単独 {0}まで", RulesPresentation.CapexLimitText(rank, pct));

    // 比べる画面の「案」の行（RulesSession.Draft の割合）
    private static string DraftLineText()
    {
        var draft = RulesSession.Draft;
        return L.F("案　課長{0}%・部長{1}%・執行役員{2}%", draft.ChiefPct, draft.DirectorPct, draft.ExecutivePct);
    }

    private void RefreshBoardDraftLine()
    {
        if (_boardTitleLine != null) _boardTitleLine.text = BoardTitleText();
        if (_boardDraftLine != null) _boardDraftLine.text = DraftLineText();
        if (_boardTable != null) FillBoardTable();
    }

    private static string BoardTitleText() => L.F("改定案　専決の割合（限度額は{0}）", RulesPresentation.UnitWord);

    public const string BasisLine = "限度額＝前四半期の売上の1%×倍数×割合。100%で基準どおり。";

    // 部品（LimitEditor）は幅 596px 以上の面が要るため、広い面（rules__detail--wide）に置く
    private void OpenLimitEditor()
    {
        OpenDetail(panel =>
        {
            // 一言（PresidentLine）は OpenDetail の中で、この fill の後に出すので、ここで立てる
            _limitEditorOpen = true;
            panel.Add(Text(L.T("専決の割合を変える"), "rules__detail-title rules__serif rules__limit-face-title"));
            var host = Box("rules__limit-host");
            LimitEditor.Mount(host, true);
            panel.Add(host);
        });
    }

    // 根拠: ringi-spec §5.1（限度額の内側は役職者が専決）・§5.2（専決した稟議は社長へ回覧）。件数の見込みは Core に無いので数字を出さない
    private static VisualElement BuildBoardNumbers()
    {
        var side = Ignored(Box("rules__cmp-host"));
        var good = Ignored(Placed(Box("rules__cmp-numbers"), 657f, 148f));
        good.Add(Placed(Ignored(Text(L.T("効果"), "rules__cmp-heading")), 16f, 12f));
        good.Add(Placed(Ignored(Text(L.T("社長の机に来る稟議が減る。"), "rules__cmp-lost-text")), 16f, 36f));
        side.Add(good);
        var lost = Ignored(Placed(Box("rules__cmp-numbers rules__cmp-lost"), 657f, 330f));
        lost.Add(Placed(Ignored(Text(L.T("失うもの"), "rules__cmp-heading")), 16f, 12f));
        lost.Add(Placed(Ignored(Text(L.T("社長が決める前に止められる\n稟議が減る。専決した稟議は、\n回覧で読むだけになる。"), "rules__cmp-lost-text")), 16f, 36f));
        side.Add(lost);
        return side;
    }

    private static T Placed<T>(T element, float left, float top) where T : VisualElement
    {
        element.style.left = left;
        element.style.top = top;
        return element;
    }

    private VisualElement BuildFooter()
    {
        var footer = Box("rules__footer");
        _president = President.Line(string.Empty);
        _president.style.left = 12f;
        _president.style.top = 0f;
        footer.Add(_president);
        return footer;
    }

    private VisualElement BuildBookContent()
    {
        var page = Box("rules__book-page");
        page.style.top = 8f;
        PopulateBands(page);
        PopulateLegend(page);
        return page;
    }

    // 列は 課長・部長・執行役員・社長、行は §7.1 の表の行。欄は今期U換算の限度額（表で不可は「不可」・割合 0% は「専決なし」）、社長の列はその上の額
    private void PopulateBands(VisualElement page)
    {
        var current = RulesSession.Current;
        for (var column = 0; column < 4; column++)
        {
            var key = column < 3 ? RankKey(RulesPresentation.Ranks[column]) : "pres";
            var head = Ignored(Box("rules__segment rules__segment--" + key + " rules__band-row--0 rules__segment-col--" + column));
            head.Add(Stamp(key, column < 3 ? RulesPresentation.RankName(RulesPresentation.Ranks[column]) : L.T("社長")));
            page.Add(head);
        }
        for (var row = 0; row < KindNames.Length; row++)
        {
            page.Add(Ignored(Text(KindNames[row], "rules__band-label rules__band-row--" + (row + 1))));
            for (var column = 0; column < 4; column++)
                page.Add(BuildSegment(row, column, current));
        }
    }

    private void PopulateLegend(VisualElement page)
    {
        page.Add(Text(L.F("決裁規程　第{0}版", RulesSession.RuleVersion), "rules__table-title"));
        page.Add(Text(L.T("■の数＝決める人の段（1課長〜4社長）"), "rules__stamp-legend"));
        page.Add(Text(L.T("限度額を超える稟議は社長が決める。"), "rules__book-note rules__book-note--0"));
        page.Add(Text(LockNoteLine, "rules__lock-note"));
        var pending = RulesSession.PendingEffective;
        if (pending.HasValue)
            page.Add(Text(L.F("可決済み（翌四半期から）：課長{0}%・部長{1}%・執行役員{2}%", pending.Value.ChiefPct, pending.Value.DirectorPct, pending.Value.ExecutivePct), "rules__book-note rules__book-note--1"));
    }

    private VisualElement BuildSegment(int row, int column, LimitValues current)
    {
        var reserved = row == Kinds.Length;
        var key = column == 3 ? "pres" : reserved ? "locked" : RankKey(RulesPresentation.Ranks[column]);
        var classes = "rules__segment rules__segment--" + key + " rules__band-row--" + (row + 1) + " rules__segment-col--" + column;
        var segment = Ignored(Box(classes));
        if (reserved && column < 3)
        {
            // 押すと留保の理由を社長の一言の帯に返す（根拠: docs/showcase/ui-policy.md 37 行・スレッド 801e8c49）
            segment.pickingMode = PickingMode.Position;
            segment.RegisterCallback<ClickEvent>(_ => ShowLockReason());
            segment.Add(Icon("rules__icon-lock"));
            segment.Add(Ignored(Text(L.T("社長留保"), "rules__lock-label")));
            return segment;
        }
        segment.Add(Ignored(Text(SegmentText(row, column, current), "rules__cell")));
        return segment;
    }

    private static string SegmentText(int row, int column, LimitValues current)
    {
        if (column == 3) return row == Kinds.Length ? L.T("社長が決める") : row == 2 ? L.T("上限超・10%超") : L.T("上限を超える額");
        var rank = RulesPresentation.Ranks[column];
        var kind = Kinds[row];
        if (!ProposalDelegation.TableAllows(kind, rank)) return L.T("不可");
        var pct = current.PctOf(rank);
        if (pct == 0) return L.T("専決なし");
        var world = GameRun.ReadWorld;
        if (world == null) return pct + "%";
        return RulesPresentation.DollarText(ProposalDelegation.KindLimit(world, kind, rank, pct).Raw / Money.CuPerDollar);
    }

    private static string RankKey(OfficerRank rank) =>
        rank == OfficerRank.SectionChief ? "kacho" : rank == OfficerRank.Director ? "bucho" : "exec";

    // 固定の理由を一言で返す。社長の一言の帯（既存の知らせ）に出し、数秒後に元の案内へ戻す
    private const string LockReasonLine = "上場と、料金の10%を超える変更は、社長だけが決める。";
    // 規程の変え方を表の下に常に出す（押さなくても読める・スレッド 801e8c49・ringi-spec §7.2「規程の改定は取締役会で決議」）
    public const string LockNoteLine = "割合は取締役会の決議で変わり、翌四半期から発効する。ここでは変えられない。";
    private const long LockReasonMilliseconds = 4000;
    private string _lineBeforeLock = string.Empty;
    private IVisualElementScheduledItem _lockReasonRestore;

    private void ShowLockReason()
    {
        if (_closing) return;
        // 情報の画面から開いた紙（層 2）は自分の下の帯を持たないので、下に残る画面の社長の一言に出す（ur77 の撮影で押しても何も出なかった）
        var line = _president ?? HostPresidentLine();
        if (line == null) return;
        var shown = line.userData as string ?? line.Q<Label>("pres-line")?.text ?? string.Empty;
        if (shown != LockReasonLine) _lineBeforeLock = shown;
        var before = _lineBeforeLock;
        President.SetLine(line, LockReasonLine);
        _lockReasonRestore?.Pause();
        _lockReasonRestore = line.schedule.Execute(() =>
        {
            if (line.panel != null) President.SetLine(line, _president != null && !_closing ? PresidentLine() : before);
        });
        _lockReasonRestore.ExecuteLater(LockReasonMilliseconds);
    }

    private VisualElement HostPresidentLine()
    {
        var labels = _root.panel?.visualTree.Query<Label>("pres-line").ToList();
        if (labels == null) return null;
        // 裏に隠れた画面（机・会議）の帯も同じ名で残るので、見えている帯のうち木の後ろ（手前に描かれる）を選ぶ（ur79 の撮影で押しても見える帯に出なかった）
        VisualElement shown = null;
        foreach (var label in labels)
            if (!_root.Contains(label) && label.parent != null && IsShown(label)) shown = label.parent;
        return shown;
    }

    private static bool IsShown(VisualElement element)
    {
        for (var e = element; e != null; e = e.parent)
            if (e.resolvedStyle.display == DisplayStyle.None || e.resolvedStyle.visibility == Visibility.Hidden || e.resolvedStyle.opacity <= 0f) return false;
        return element.worldBound.width > 0f && element.worldBound.height > 0f;
    }

    private void OpenDetail(Action<VisualElement> fill)
    {
        if (_closing) return;
        DismissDetail();
        var rect = new Rect(16f, 92f, 928f, 392f);
        _detailShadow = Plate(rect.x, rect.y, rect.width, rect.height);
        _detailPanel = Box("rules__detail");
        _detailPanel.style.left = rect.x;
        _detailPanel.style.top = rect.y;
        _detailPanel.style.width = rect.width;
        _detailPanel.style.height = rect.height;
        fill(_detailPanel);
        _detailPanel.Add(PaperClose.Create(CloseDetail));
        _detailScrim = Box("rules__scrim");
        _root.Add(_detailScrim);
        _root.Add(_detailShadow);
        _root.Add(_detailPanel);
        if (_president != null) President.SetLine(_president, PresidentLine());
        Scrim.Apply(_detailScrim, CloseDetail);
        FadeDetail(0f, 1f, null);
    }

    private void DismissDetail()
    {
        _limitEditorOpen = false;
        _detailScrim?.RemoveFromHierarchy();
        _detailShadow?.RemoveFromHierarchy();
        _detailPanel?.RemoveFromHierarchy();
        _detailScrim = null;
        _detailShadow = null;
        _detailPanel = null;
        _detailClosing = false;
    }

    private void CloseDetail()
    {
        if (_detailPanel == null || _detailClosing) return;
        _detailClosing = true;
        _limitEditorOpen = false;
        // Esc（PaperClose.CloseTop）も × と同じこの関数を呼ぶので、捕まえたままのつまみを先に放す（閉じた後の Move で案が動くと「案」の行と食い違う）
        _detailPanel.Query<VisualElement>(className: "rules__limit-slider").ForEach(slider =>
        {
            if (slider.HasPointerCapture(PointerId.mousePointerId)) slider.ReleasePointer(PointerId.mousePointerId);
        });
        if (_fromBoard) RefreshBoardDraftLine();
        var panel = _detailPanel;
        var shadow = _detailShadow;
        var scrim = _detailScrim;
        scrim.experimental.animation.Start(1f, 0f, DetailMilliseconds, (element, t) => element.style.opacity = t);
        FadeDetail(1f, 0f, () =>
        {
            scrim.RemoveFromHierarchy();
            shadow.RemoveFromHierarchy();
            panel.RemoveFromHierarchy();
            if (_detailPanel != panel) return;
            _detailScrim = null;
            _detailShadow = null;
            _detailPanel = null;
            _detailClosing = false;
            if (_president != null) President.SetLine(_president, PresidentLine());
        });
    }

    private void FadeDetail(float from, float to, Action completed)
    {
        var shadow = _detailShadow;
        var panel = _detailPanel;
        shadow.style.opacity = from;
        panel.style.opacity = from;
        panel.experimental.animation.Start(from, to, DetailMilliseconds, (element, t) =>
        {
            element.style.opacity = t;
            shadow.style.opacity = t;
        }).OnCompleted(() => completed?.Invoke());
    }

    private void RefreshChrome()
    {
        if (_president != null) President.SetLine(_president, PresidentLine());
    }

    private void RequestReturn()
    {
        if (_closing) return;
        _returnToBoard?.Invoke();
    }

    private string PresidentLine() => PresidentLineFor(_limitEditorOpen, _detailPanel != null, !RulesSession.Draft.Equals(RulesSession.Current) || RulesSession.Submitted.HasValue);

    // 検査用（LimitEditorCheck）に public。限度額の編集の面は数字を決める面なので、閉じ方（×）だけを言う。社長の帯は取締役会から開いたときだけ（層 2 の紙には帯が無い）
    public static string PresidentLineFor(bool limitEditorOpen, bool detailOpen, bool hasRevision = true)
    {
        if (limitEditorOpen) return L.T("数字を決めたら、右上の×で戻る。");
        // 資料は見るだけ（RULES-VIEWONLY）なので、改定の操作を促す一言は出さない
        if (detailOpen) return L.T("読み終えたら、右上の×で戻る。");
        // 比べた後の行き先を示す（この画面には押す物が無く、投票は取締役会の画面でする）
        // 案が無いと議題 02 が無く投票できないので、案の作り方を言う（検収 A-01）
        return hasRevision ? L.T("比べたら「← 取締役会」で投票しよう。") : L.T("割合を変えると、取締役会の議題 02 になる。");
    }

    private static VisualElement Stamp(string key, string role)
    {
        var stamp = Box("rules__stamp rules__stamp--" + key);
        stamp.pickingMode = PickingMode.Ignore;
        stamp.Add(Text(RoleMark(key), "rules__stamp-mark"));
        stamp.Add(Text(role, "rules__stamp-role"));
        return stamp;
    }

    private static string RoleMark(string key) => key switch
    {
        "kacho" => "■□□□",
        "bucho" => "■■□□",
        "exec" => "■■■□",
        "pres" => "■■■■",
        _ => string.Empty
    };

    private static VisualElement Plate(float left, float top, float width, float height)
    {
        var plate = Box("rules__plate");
        plate.pickingMode = PickingMode.Ignore;
        plate.style.left = left + 3f;
        plate.style.top = top + 4f;
        plate.style.width = width;
        plate.style.height = height;
        return plate;
    }

    private static VisualElement Icon(string classNames)
    {
        var icon = Box(classNames);
        icon.pickingMode = PickingMode.Ignore;
        return icon;
    }

    private static T Ignored<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value);
        label.AddToClassList("rules__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("rules__button");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }
}

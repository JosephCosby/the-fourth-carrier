using System;
using UnityEngine;
using UnityEngine.UIElements;

// 開始の確認画面（設計 docs/showcase/fullgame-flow.md「H12 会社設立」）。上の帯は出さない。自由入力は会社名だけ（既定のあけぼの通信を入れておく・C14・C16）。
public sealed class FoundingView
{
    private static readonly string[] Steps = { L.T("開始条件"), L.T("会社情報"), L.T("確認") };
    private static readonly string[] Departments =
        { L.T("営業"), L.T("ネットワーク"), L.T("顧客対応"), L.T("人事総務"), L.T("財務"), L.T("経営企画法務") };
    private static readonly (string Name, string Role, string Face)[] Directors =
    {
        (PersonNames.Show("朝倉 透"), L.T("社長"), "asakura"), (PersonNames.Show("水野 圭"), L.T("取締役"), "mizuno"), (PersonNames.Show("榎本 茜"), L.T("取締役"), "enomoto")
    };
    private static readonly (string Head, string Body)[] Jobs =
    {
        (L.T("稟議を決める"), L.T("費用・効果・反対を\n読み、承認するか\n決める。")),
        (L.T("次の方針を示す"), L.T("会議で力を入れる\n方針を決める。今の\n稟議には効かない。")),
        (L.T("四半期を締める"), L.T("承認した施策を\n実行し、新聞と\n取締役会に進む。"))
    };
    private static readonly (string Label, string Value)[] Facts =
    {
        (L.T("会社名"), null), (L.T("代表者"), PersonNames.Show("朝倉 透")), (L.T("開始時期"), GameRun.LabelOf(1))
    };

    private readonly VisualElement _root;
    private readonly Button _startButton;
    private VisualElement _emblemOverlay;
    private EmblemParts _draftEmblem;
    private EmblemParts _emblemBeforeEdit;
    private EmblemView _emblemPreview;
    private Label _emblemName;
    private TextField _companyInput;
    private Label _paperNote;
    private readonly System.Collections.Generic.List<(Button Button, Func<bool> Selected)> _emblemChoices =
        new System.Collections.Generic.List<(Button, Func<bool>)>();

    public VisualElement Root => _root;

    public FoundingView(Action onBack, Action onStart)
    {
        _root = new VisualElement { name = "foundingView" };
        ScreenTag.Mark(_root, 3, "開始条件・開始の確認");
        _root.AddToClassList("founding");
        WoodGrain.Apply(_root);
        var sheet = Resources.Load<StyleSheet>("Founding/Founding");
        if (sheet == null) Debug.LogWarning("FoundingView: Founding.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(sheet);
        // 画面の USS が読む共通の値（--font-size-body など）を根に載せる
        Parts.AttachTokens(_root);

        for (var i = 0; i < Steps.Length; i++)
        {
            Text(_root, Steps[i], 624 + i * 104, 24, 80, 24,
                i == Steps.Length - 1 ? "founding__chip founding__chip--now" : "founding__chip");
            if (i > 0) Text(_root, "→", 600 + i * 104, 24, 24, 24, "founding__center founding__muted");
        }

        Text(_root, "開始の確認", 24, 24, 320, 28, "founding__bold").style.fontSize = 20;
        // 根拠: fullgame-flow.md H12 の左上「作品名「The Fourth Carrier」。作品名に「2」を付けない」（440 行）
        Text(_root, "The Fourth Carrier", 24, 4, 200, 18, "founding__bold founding__eyebrow");
        // 序章を遊んだときだけ、選んだ本社と最初の支社を 1 行出す（ヘッダの開始の確認の右）
        if (GameRun.ProloguePlayed)
        {
            var prologue = Text(_root, L.F("序章で選んだこと：本社 {0}市・最初の支社 {1}市", GameRun.PrologueHqCity, GameRun.PrologueBranchCity), 150, 28, 440, 18, "founding__muted");
            prologue.name = "foundingPrologueLine";
            prologue.style.fontSize = 12;
        }
        // 序章を完走して来たときだけ、開始の前の一言（G）を出す（design-v3 §1・§4 G。飛ばしたときは出さない）
        if (GameRun.ProloguePlayed)
        {
            // 札の列（x 624 以降・y 24〜48）と重ならないよう、序章で選んだこと の行の下に置く
            var ready = Text(_root, PrologueScript.StartGuideLine, 150, 46, 200, 18, "founding__muted");
            ready.name = "foundingReadyLine";
            ready.style.fontSize = 12;
        }
        BuildJobs();
        BuildPaper();
        BuildMap();
        BuildStaff();
        BuildGoal();

        _root.Add(Button(L.T("タイトルへ戻る"), onBack, 24, 492, 164, 32, "founding__btn--sub"));
        // 社名は始めるときに決める（入力欄は毎回既定の名から始まるので、タイトルへ戻っても前の会社の名は出ない）
        _startButton = Button(L.F("{0}年度を始める", GameRun.StartingYear), () => { AppHeader.CompanyName = CompanyNameRule.Clean(_companyInput.value); onStart(); }, 696, 488, 240, 40, "founding__btn--main");
        _root.Add(_startButton);
    }

    private void BuildPaper()
    {
        var paper = Box(_root, 24, 224, 448, 156, "founding__panel");
        for (var i = 0; i < Facts.Length; i++)
        {
            var y = 12 + i * 36;
            Text(paper, Facts[i].Label, 12, y + 4, 60, 20, "founding__muted").style.fontSize = 12;
            if (i == 0) _companyInput = CompanyInput(paper, 80, y, 212, 28);
            else Text(paper, Facts[i].Value, 80, y, 212, 28, "founding__bold").style.fontSize = 18;
            if (i < Facts.Length - 1) Box(paper, 12, y + 32, 424, 1, "founding__line");
        }
        // 1 年目の一文（根拠 docs/core/fiscal-plan.md:24・判断 20261118-77c7ec16）。16 期は 7 年度 第 1 四半期から数える（GameRun.cs）
        _paperNote = Text(paper, AtSentences(L.F(PlanNote, GameRun.StartingYear)), 12, 116, 424, 36, "founding__muted founding__note");
        _paperNote.style.fontSize = 12;
        var emblem = new EmblemView(Emblem.Frame, Emblem.Mark, Emblem.Color);
        Place(emblem, 300, 14, 28, 24, "founding__emblem");
        paper.Add(emblem);
        paper.Add(Button(L.T("変更 ›"), OpenEmblemEditor, 332, 10, 104, 32, "founding__btn--emblem"));
    }

    private const string PlanNote = "{0}年度から毎年度末に年度計画を判定します。{0}年度の未達だけは解職の予告に数えません。";
    // 1 行に収まらない文は句点で改行する（折り返しで最後の数文字だけが 2 行目に残った）
    private static string AtSentences(string text) => text.Replace("。", "。\n").TrimEnd('\n');

    private const string NameRuleNote = "会社名に使えるのは、かな・英数字・よく使う漢字で、10字までです。";

    // 会社名の入力欄（共通部品の parts-input）。使えない字は入れず、紙の下の一文で決まりを知らせる（3 秒で元の一文に戻す）
    private TextField CompanyInput(VisualElement paper, int left, int top, int width, int height)
    {
        var input = new TextField { value = AppHeader.DefaultName, maxLength = CompanyNameRule.MaxLength, multiline = false, name = "foundingCompanyName" };
        Parts.AttachTokens(input);
        input.AddToClassList("parts-input");
        input.AddToClassList("founding__company-input");
        Place(input, left, top, width, height, "founding__abs");
        input.RegisterValueChangedCallback(change =>
        {
            var kept = new System.Text.StringBuilder();
            foreach (var c in change.newValue) if (CompanyNameRule.Allowed(c)) kept.Append(c);
            if (kept.Length == change.newValue.Length) return;
            input.SetValueWithoutNotify(kept.ToString());
            _paperNote.text = NameRuleNote;
            _paperNote.schedule.Execute(() => _paperNote.text = AtSentences(L.F(PlanNote, GameRun.StartingYear))).StartingIn(3000);
        });
        // 空のまま離れたら既定の名へ戻す
        input.RegisterCallback<FocusOutEvent>(_ => { if (input.value.Trim().Length == 0) input.SetValueWithoutNotify(AppHeader.DefaultName); });
        paper.Add(input);
        return input;
    }

    private void BuildMap()
    {
        var map = Box(_root, 624, 64, 312, 148, "founding__map");
        Box(map, -188, -6, 500, 196, "founding__atlas");
        // 札は案内の紙（left 708・チュートリアル オン）の左に収める。右端 4+70=74 → 画面 698 < 708
        var tag = Text(map, L.T("本社の場所"), 4, 10, 70, 22, "founding__center founding__bold founding__panel");
        tag.style.fontSize = 12;
    }

    private void BuildStaff()
    {
        // 左の紙（y 224〜380）と上下をそろえ、中身は 6px 下げて上下の余白を同じにする
        var frame = Box(_root, 488, 224, 448, 156, "founding__panel");
        frame.name = "foundingStaff";
        var panel = Box(frame, 0, 6, 446, 144, "founding__abs");
        var heading = Text(panel, L.T("初期体制"), 190, 4, 246, 16, "founding__bold");
        heading.name = "foundingStaffHeading";
        heading.style.fontSize = 12;
        Box(panel, 12, 2, 160, 122, "founding__board");
        var boardLabel = Text(panel, L.T("社内の取締役"), 20, 4, 120, 16, "founding__muted");
        boardLabel.name = "foundingBoardLabel";
        boardLabel.style.fontSize = 12;
        for (var i = 0; i < Directors.Length; i++)
        {
            var y = 21 + i * 34;
            var face = Box(panel, 20, y, 32, 32, "founding__face founding__face-" + Directors[i].Face);
            face.name = "foundingDirectorFace" + i;
            var name = Text(panel, Directors[i].Name + "　" + Directors[i].Role, 58, y, 110, 32, "founding__bold");
            name.name = "foundingDirectorName" + i;
            name.style.fontSize = 12;
        }
        Box(panel, 172, 63, 8, 1, "founding__link");
        Box(panel, 180, 23, 1, 86, "founding__link");
        Box(panel, 180, 23, 134, 1, "founding__link");
        // 右の列は左の列の箱にかからないよう、上の横線から下ろす
        Box(panel, 313, 23, 1, 86, "founding__link");
        for (var i = 0; i < 3; i++) Box(panel, 180, 40 + i * 34, 10, 1, "founding__link");
        for (var i = 0; i < 3; i++) Box(panel, 313, 40 + i * 34, 4, 1, "founding__link");
        for (var i = 0; i < Departments.Length; i++)
        {
            var department = Text(panel, Departments[i], 190 + i % 2 * 127, 26 + i / 2 * 34, 119, 28, "founding__dept");
            department.name = "foundingDepartment" + i;
        }
        // 社内の 3 人の箱（幅 160）に収まらない字数のため、パネルの下に 1 行で足す
        var outside = Text(panel, L.T("社外取締役2人（議長 久世 修ほか）"), 20, 126, 420, 16, "founding__muted");
        outside.name = "foundingOutsideDirectors";
        outside.style.fontSize = 12;
    }

    private void BuildJobs()
    {
        var panel = Box(_root, 24, 64, 584, 148, "founding__panel");
        Text(panel, "最初の四半期の仕事", 12, 10, 400, 22, "founding__bold").style.fontSize = 16;
        for (var i = 0; i < Jobs.Length; i++)
        {
            var card = Box(panel, 12 + i * 192, 40, 176, 96, "founding__card");
            Text(card, (i + 1).ToString(), 8, 8, 22, 22, "founding__badge");
            Text(card, Jobs[i].Head, 34, 8, 134, 20, "founding__bold").style.fontSize = 14;
            Text(card, Jobs[i].Body, 8, 36, 160, 54, "founding__body");
        }
    }

    private void BuildGoal()
    {
        var panel = Box(_root, 24, 392, 912, 80, "founding__panel");
        Text(panel, "目標", 12, 8, 108, 26, "founding__bold").style.fontSize = 14;
#if EARLYACCESS
        // 関所が無いので「そこで終える」を約束しない（20261202-aac35fd8）
        Text(panel, GameRun.Start.IsNormalEdition ? L.F("1年目は慣らし。年度計画を達成して上場し、全国シェア首位を{0}四半期続けることを目指します。期限はありません。", Carrier.Core.Campaign.CampaignJudgment.LeadStreakTargetTicks) : L.T("1年目は慣らし。年度計画を達成しながら、上場を目指して最長10年まで続けます。"), 132, 8, 768, 26, "founding__goal-text");
#else
        Text(panel, GameRun.Start.IsNormalEdition ? L.F("1年目は慣らし。年度計画を達成して上場し、全国シェア首位を{0}四半期続けることを目指します。期限はありません。", Carrier.Core.Campaign.CampaignJudgment.LeadStreakTargetTicks) : L.T("1年目は慣らし。続く3年度とも年度計画を達成して上場の申請へ。最長10年まで続けられます。"), 132, 8, 768, 26, "founding__goal-text");
#endif
        Box(panel, 12, 40, 888, 1, "founding__line");
        Text(panel, "解職の条件", 12, 48, 108, 26, "founding__bold").style.fontSize = 14;
        Text(panel, "未達が重なり取締役の過半数が不信を抱くか、赤字・現金不足が続くと、解職を審議します。", 132, 48, 768, 26, "founding__goal-text").style.fontSize = 14;
    }

    private void OpenEmblemEditor()
    {
        if (_emblemOverlay != null) return;
        _emblemBeforeEdit = Emblem.Current;
        _draftEmblem = _emblemBeforeEdit;
        _emblemChoices.Clear();
        _emblemOverlay = Box(_root, 0, 0, 960, 540, "founding__emblem-overlay");
        Scrim.Apply(_emblemOverlay, () => CloseEmblemEditor(false));
        // 窓の地・縁・角丸は共通部品（Parts.uss の .parts-window-frame）。画面の USS に値を書かない（00968f61・b0b0c5f6）
        Parts.AttachTokens(_emblemOverlay);
        Box(_emblemOverlay, 76, 52, 816, 432, "founding__emblem-shadow parts-window-frame__shadow");
        var paper = Box(_emblemOverlay, 72, 48, 816, 432, "parts-window-frame");
        paper.pickingMode = PickingMode.Position;
        paper.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
        Text(paper, L.T("社章を組み立てる"), 24, 20, 280, 30, "founding__emblem-title");
        paper.Add(PaperClose.Create(() => CloseEmblemEditor(false)));
        Box(paper, 24, 64, 768, 1, "founding__line");
        Box(paper, 24, 76, 240, 244, "founding__emblem-preview-paper");
        _emblemPreview = new EmblemView(_draftEmblem.Frame, _draftEmblem.Mark, _draftEmblem.Color);
        Place(_emblemPreview, 60, 96, 168, 168, "founding__emblem");
        paper.Add(_emblemPreview);
        _emblemName = Text(paper, CompanyNameRule.Clean(_companyInput.value), 36, 280, 216, 28, "founding__emblem-name founding__center");
        BuildEmblemChoices(paper);
        Box(paper, 24, 352, 768, 1, "founding__line");
        // 見比べ ab275o 場面 8 で、× で選んだ物が戻ると教える唯一の字と言われた
        Text(paper, L.T("閉じると、変更は戻ります。"), 24, 378, 500, 20, "founding__emblem-note");
        paper.Add(Button(L.T("この社章にする"), () => CloseEmblemEditor(true), 572, 368, 216, 40, "founding__btn--emblem-confirm"));
        _startButton.style.display = DisplayStyle.None;
        RefreshEmblemEditor();
    }

    private void BuildEmblemChoices(VisualElement paper)
    {
        AddChoiceLabel(paper, L.T("枠"), 288, 98);
        AddFrameChoice(paper, L.T("丸"), EmblemFrame.Circle, 400, 80);
        AddFrameChoice(paper, L.T("盾"), EmblemFrame.Shield, 532, 80);
        AddFrameChoice(paper, L.T("角"), EmblemFrame.RoundedSquare, 664, 80);
        AddChoiceLabel(paper, L.T("印"), 288, 166);
        AddMarkChoice(paper, L.T("鉄塔"), EmblemMark.Tower, 400, 148);
        AddMarkChoice(paper, L.T("電波"), EmblemMark.Waves, 532, 148);
        AddMarkChoice(paper, L.T("朝日"), EmblemMark.Sunrise, 664, 148);
        AddChoiceLabel(paper, L.T("色"), 288, 228);
        AddColorChoice(paper, L.T("藍"), EmblemColor.Indigo, 400, 216);
        AddColorChoice(paper, L.T("青"), EmblemColor.Blue, 498, 216);
        AddColorChoice(paper, L.T("紫"), EmblemColor.Purple, 596, 216);
        AddColorChoice(paper, L.T("灰"), EmblemColor.Gray, 694, 216);
        AddChoiceLabel(paper, L.T("社名を入れる"), 288, 288);
        AddNameChoice(paper, L.T("入れる"), true, 400);
        AddNameChoice(paper, L.T("入れない"), false, 598);
    }

    private void AddChoiceLabel(VisualElement parent, string text, int left, int top)
    {
        var label = Text(parent, text, left, top, 104, 20, "founding__emblem-choice-label");
        label.style.fontSize = 14;
    }

    private void AddFrameChoice(VisualElement parent, string text, EmblemFrame frame, int left, int top)
    {
        var button = Button("", () => { _draftEmblem.Frame = frame; RefreshEmblemEditor(); }, left, top, 124, 56, "founding__emblem-choice");
        var icon = new EmblemView(frame, EmblemMark.Tower, EmblemColor.Indigo, true, false);
        Place(icon, 12, 16, 24, 24, "founding__emblem-choice-icon");
        button.Add(icon);
        var label = Text(button, text, 44, 18, 68, 20, "founding__emblem-choice-text");
        label.style.fontSize = 14;
        parent.Add(button);
        _emblemChoices.Add((button, () => _draftEmblem.Frame == frame));
    }

    private void AddMarkChoice(VisualElement parent, string text, EmblemMark mark, int left, int top)
    {
        var button = Button("", () => { _draftEmblem.Mark = mark; RefreshEmblemEditor(); }, left, top, 124, 56, "founding__emblem-choice");
        var icon = new EmblemView(EmblemFrame.Circle, mark, EmblemColor.Indigo, false, true);
        Place(icon, 12, 16, 24, 24, "founding__emblem-choice-icon");
        button.Add(icon);
        var label = Text(button, text, 44, 18, 68, 20, "founding__emblem-choice-text");
        label.style.fontSize = 14;
        parent.Add(button);
        _emblemChoices.Add((button, () => _draftEmblem.Mark == mark));
    }

    private void AddColorChoice(VisualElement parent, string text, EmblemColor color, int left, int top)
    {
        var button = Button("", () => { _draftEmblem.Color = color; RefreshEmblemEditor(); }, left, top, 90, 44, "founding__emblem-color-choice");
        var swatch = Box(button, 12, 14, 16, 16, "founding__emblem-swatch founding__emblem-swatch--" + color.ToString().ToLowerInvariant());
        var label = Text(button, text, 36, 12, 42, 20, "founding__emblem-color-text");
        label.style.fontSize = 14;
        parent.Add(button);
        _emblemChoices.Add((button, () => _draftEmblem.Color == color));
    }

    private void AddNameChoice(VisualElement parent, string text, bool includeName, int left)
    {
        var button = Button(text, () => { _draftEmblem.IncludeCompanyName = includeName; RefreshEmblemEditor(); }, left, 276, 190, 44, "founding__emblem-name-choice");
        parent.Add(button);
        _emblemChoices.Add((button, () => _draftEmblem.IncludeCompanyName == includeName));
    }

    private void RefreshEmblemEditor()
    {
        _emblemPreview.SetParts(_draftEmblem);
        _emblemName.style.display = _draftEmblem.IncludeCompanyName ? DisplayStyle.Flex : DisplayStyle.None;
        foreach (var choice in _emblemChoices)
        {
            var selected = choice.Selected();
            // 色の札は色見本を比べられるよう紙色の地のまま縁だけで示す（藍の地にすると藍の字の色名が消える）
            var kind = choice.Button.ClassListContains("founding__emblem-color-choice") ? "founding__emblem-color-choice"
                : choice.Button.ClassListContains("founding__emblem-name-choice") ? "founding__emblem-name-choice"
                : "founding__emblem-choice";
            choice.Button.EnableInClassList(kind + "--selected", selected);
            foreach (var icon in choice.Button.Query<EmblemView>().ToList())
                icon.SetInverted(selected);
        }
    }

    private void CloseEmblemEditor(bool save)
    {
        if (_emblemOverlay == null) return;
        if (save) Emblem.Set(_draftEmblem);
        else Emblem.Set(_emblemBeforeEdit);
        _emblemOverlay.RemoveFromHierarchy();
        _emblemOverlay = null;
        _startButton.style.display = StyleKeyword.Null;
        foreach (var view in _root.Query<EmblemView>().ToList()) view.SetParts(Emblem.Current);
    }

    private static VisualElement Box(VisualElement parent, int l, int t, int w, int h, string classes)
    {
        var box = new VisualElement { pickingMode = PickingMode.Ignore };
        Place(box, l, t, w, h, classes);
        parent.Add(box);
        return box;
    }

    private static Label Text(VisualElement parent, string value, int l, int t, int w, int h, string classes)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("founding__label");
        Place(label, l, t, w, h, classes);
        parent.Add(label);
        return label;
    }

    private static Button Button(string text, Action action, int l, int t, int w, int h, string className)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("founding__btn");
        button.AddToClassList("uss-hover");
        Place(button, l, t, w, h, className);
        return button;
    }

    private static void Place(VisualElement element, int l, int t, int w, int h, string classes)
    {
        element.AddToClassList("founding__abs");
        foreach (var name in classes.Split(' ')) element.AddToClassList(name);
        element.style.left = l;
        element.style.top = t;
        element.style.width = w;
        element.style.height = h;
    }
}

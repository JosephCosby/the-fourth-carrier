using System;
using UnityEngine;
using UnityEngine.UIElements;

// 社長室を去る・三択（H10）。固定データで、社長室（president-office）から開く。
// 三択を押すと中央に確かめの窓が出る。「決める」で選んだ処理を 1 つだけ呼ぶ。「やめる」・窓の外・Esc は三択へ戻る。
// 三択以外に閉じる手段は置かない（設計は三択を勝手に確定させず、未選択ならこの場に戻ると定めている）。
public sealed class LeaveView
{
    private const float ChoiceTop = 318f;
    private const float ChoiceWidth = 296f;
    private const float ChoiceHeight = 140f;
    private const float ChoiceStep = 312f;
    private const float PlateX = 3f;
    private const float PlateY = 4f;

    // 根拠: fullgame-flow.md H10「三択の文言と説明」（見出しと説明。「起案」は Terms の置き換え表どおり「提案」と書いた）
    private static readonly string[] ChoiceTitles = { L.T("敗北として終える"), L.T("観戦する"), L.T("役員として継続する") };
    private static readonly string[] ChoiceBodies =
    {
        L.T("この在任を終え、最終業績録へ。"),
        L.T("会社の行く末を見届ける。在任資格が残る間は、翌四半期の稟議の前に、役員へ戻る予約ができる。"),
        L.T("担当が決まった後、企画を提案し、任された範囲で働く。取締役会での一票は残る。"),
    };

    private readonly VisualElement _root;
    private readonly Action[] _choices;
    private readonly bool _defeatOnly;
    private readonly string _meetingLabel;
    private VisualElement _record;
    private VisualElement _confirm;

    public VisualElement Root => _root;

    // onDefeat・onWatch・onContinue は三択の順（敗北として終える・観戦する・役員として継続する）。
    // 確かめの窓で「決める」を押したときに、選んだ 1 つだけを呼ぶ。この画面から閉じる処理は呼ばない。
    public LeaveView(Action onDefeat, Action onWatch, Action onContinue)
        : this(new[] { onDefeat, onWatch, onContinue }, L.T("4年度 第4四半期 取締役会"), false)
    {
    }

    // 解職の可決の後（終わりの道）。押せる選択は「敗北として終える」の 1 つだけ。観戦・役員継続は unityroom 版に作らない（判断 20261115-f1186c6a の 221・ringi-spec §13.1）
    public LeaveView(Action onDefeat, string meetingLabel)
        : this(new[] { onDefeat, null, null }, meetingLabel, true)
    {
    }

    private LeaveView(Action[] choices, string meetingLabel, bool defeatOnly)
    {
        _choices = choices;
        _meetingLabel = meetingLabel;
        _defeatOnly = defeatOnly;
        if (defeatOnly) Sfx.EnterSceneMusic("gameover");
        _root = Box("leave");
        ScreenTag.Mark(_root, 26, "社長室を去る");
        _root.name = "leaveView";
        var stylesheet = Resources.Load<StyleSheet>("Leave/Leave");
        if (stylesheet == null)
            Debug.LogWarning("LeaveView: Leave.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: fullgame-flow.md H10「背景全面」（夕方の社長室）。実時間の 3D の部屋が入る場所。部屋は社長室
        var room = Box("leave__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: fullgame-flow.md H10「この見本の具体的状態」（4年度第4四半期取締役会）。進行割込みのため行き先の入口は置かない（三択が出口）
        _root.Add(AppHeader.BuildSpecial("record", null, null, L.T("社長室"), _meetingLabel));

        // 根拠: fullgame-flow.md H10「上部」（短い決議通知）
        var notice = Box("leave__notice");
        Place(notice, 16f, 46f, 928f, 30f);
        notice.Add(Ignored(Text(L.T("決議：社長の解職が決まった。"), "leave__notice-text")));
        _root.Add(notice);

        // 根拠: fullgame-flow.md H10「本文例」（3 行。一枚絵を損なわない余白に置く）
        // 3 行目は役員継続の道を指すので、一択のときは出さない（裁定 2）
        var bodyText = _defeatOnly
            ? L.T("社長室の鍵を、机に置いた。\n代表としての仕事は、ここで終わる。")
            : L.T("社長室の鍵を、机に置いた。\n代表としての仕事は、ここで終わる。\nそれでも、この会社で果たせる役割は残っている。");
        AddAt(_root, Text(bodyText, "leave__body"), 40f, 104f, 440f, 110f);

        // 根拠: fullgame-flow.md H10「その下に、感傷とは別の明瞭な事実欄」（4 行）・「権限と画面の扱い」（返り咲きの予告）。言い換えは Terms の表（決裁→承認・未決→判断待ち・解職→社長を外す）
        var facts = Box("leave__facts");
        Place(facts, 520f, 96f, 424f, 210f);
        facts.Add(Ignored(Text(L.T("決議で変わったこと"), "leave__facts-head")));
        AddFact(facts, L.T("代表権・全社の承認権"), L.T("失う"), "leave__fact-value--lost");
        AddFact(facts, L.T("取締役の地位・保有株式"), L.T("維持"), string.Empty);
        // 担当・返り咲きは役員継続・返り咲きの道の事実。一択のときは出さない（裁定 2）
        if (!_defeatOnly) AddFact(facts, L.T("担当・委任権限"), L.T("判断待ち"), string.Empty);
        AddFact(facts, L.T("解職の決議"), L.T("確定済み"), string.Empty);
        // 採決の結果は解職の決議で終わった世界の票（一択のときだけ。三択の画面には出さない）
        if (_defeatOnly && GameRun.EndWorld != null)
        {
            var motion = CoreLoop.PlanOf(GameRun.EndWorld).LastMotion;
            if (motion.Valid) AddFact(facts, L.T("採決の結果"), L.F("賛成 {0}・反対 {1}", motion.Yes, motion.No), string.Empty);
        }
        if (!_defeatOnly) AddFact(facts, L.T("返り咲き"), L.T("実績と取締役会の選定が必要"), "leave__fact-value--note");
        _root.Add(facts);

        // 根拠: fullgame-flow.md H10「下部」（横並びの大きな三択。どれも十分な面積）・「絵柄」（三択の本文16px以上、見出し24px以上）
        // 一択のときも三択の 3 枚を並べ、観戦と役員継続（unityroom 版に作らない道）は押せなくして、大きなバツと「まだ作ってません」の帯を重ねる
        // （中央に 1 枚だけだと空きが気持ち悪い・タスク 20261119-eaed34cb のユーザーの指摘）
        for (var index = 0; index < ChoiceTitles.Length; index++)
        {
            AddChoice(index, 16f + ChoiceStep * index);
            if (_defeatOnly && index > 0) AddNotBuilt(index, 16f + ChoiceStep * index);
        }

        // 根拠: fullgame-flow.md H10「選択で解職を取り消せないことを添える」（解職は画面では「社長を外す」と書く）。一択では「どれを選んでも」を外す（一択の文）
        AddAt(_root, Text(_defeatOnly ? L.T("解職の決議は取り消せない。") : L.T("どれを選んでも、解職の決議は取り消せない。"), "leave__note"), 16f, 462f, 928f, 18f);

        // 根拠: fullgame-flow.md H10「端に「決議記録を見る」。メインの選択から逸れない大きさ」・「画面構成」（下部の案内は社長の一言）
        var footer = Box("leave__footer");
        // 根拠（一択のとき）: fullgame-flow.md H10「画面構成」（下部の案内は社長の一言・次にすることだけ・ui-policy 画面の文 4）
        var president = President.Line(_defeatOnly ? L.T("最終業績録へ進む。") : L.T("三択から一つ決める。"));
        president.style.left = 12f;
        president.style.top = 0f;
        footer.Add(president);
        AddPlatedButton(footer, OpenRecord, L.T("決議記録を見る"), 724f, 8f, 220f, 32f, string.Empty);
        _root.Add(footer);
    }

    private void AddChoice(int index, float left)
    {
        // 根拠: fullgame-flow.md H10「三択の文言と説明」（三択は同じ格の紙。継続だけを金の正解にしない）
        AddPlate(_root, left, ChoiceTop, ChoiceWidth, ChoiceHeight);
        var card = new Button(() => OpenConfirm(index));
        card.name = "leaveChoice-" + index;
        card.AddToClassList("leave__choice");
        Place(card, left, ChoiceTop, ChoiceWidth, ChoiceHeight);
        card.Add(Ignored(Text(ChoiceTitles[index], "leave__choice-title")));
        card.Add(Ignored(Text(ChoiceBodies[index], "leave__choice-body")));
        _root.Add(card);
    }

    // 作っていない道の札: 押せなくし、バツ（Fluent UI System Icons の Dismiss）と帯を重ねる
    private void AddNotBuilt(int index, float left)
    {
        var card = _root.Q<Button>("leaveChoice-" + index);
        card?.SetEnabled(false);
        var cover = Ignored(Box("leave__not-built"));
        Place(cover, left, ChoiceTop, ChoiceWidth, ChoiceHeight);
        cover.Add(Ignored(Box("leave__not-built-cross")));
        var band = Ignored(Box("leave__not-built-band"));
        band.Add(Ignored(Text(L.T("まだ作ってません"), "leave__not-built-text")));
        cover.Add(band);
        _root.Add(cover);
    }

    private void OpenRecord()
    {
        if (_record != null) return;
        var overlay = Box("leave__scrim");
        var paper = Box("leave__record");
        // 根拠: なし（一通りの段・未裏取り）。決議記録の中身は設計に無い。時期と議題・決議は H10 の見本の状態と事実欄から作った
        paper.Add(Ignored(Text(L.T("決議記録"), "leave__record-title")));
        paper.Add(Ignored(Text(_meetingLabel, "leave__record-sub")));
        AddRecordRow(paper, L.T("議題"), L.T("社長の解職の議題"));
        AddRecordRow(paper, L.T("決議"), L.T("社長を解職（確定済み）"));
        paper.Add(PaperClose.Create(CloseRecord));
        overlay.Add(paper);
        _root.Add(overlay);
        // 根拠: docs/showcase/ui-policy.md「全画面の型」1（層 2 の紙は、下の場所を幕で暗くし、幕を押すと閉じる）
        Scrim.Apply(overlay, CloseRecord);
        _record = overlay;
    }

    private void CloseRecord()
    {
        if (_record == null) return;
        _record.RemoveFromHierarchy();
        _record = null;
    }

    private void OpenConfirm(int index)
    {
        if (_confirm != null) return;
        var veil = Box("leave__veil");
        // 根拠: docs/showcase/ui-policy.md「全画面の型」1・原則 5（層 3 の確かめの窓は中央に出し、窓の外・やめる・Esc で戻る。戻せない決定だけに使う）
        veil.RegisterCallback<PointerDownEvent>(_ => CloseConfirm());
        var card = Box("leave__confirm");
        card.RegisterCallback<PointerDownEvent>(evt => evt.StopPropagation());
        card.Add(Ignored(Text(L.F("「{0}」に決めますか", ChoiceTitles[index]), "leave__confirm-title")));
        card.Add(PaperClose.Create(CloseConfirm));
        AddPlatedButton(card, CloseConfirm, L.T("やめる"), 40f, 100f, 160f, 40f, string.Empty);
        AddPlatedButton(card, () => { CloseConfirm(); _choices[index]?.Invoke(); }, L.T("決める"), 230f, 100f, 170f, 40f, "leave__confirm-decide");
        veil.Add(card);
        _root.Add(veil);
        _confirm = veil;
    }

    private void CloseConfirm()
    {
        if (_confirm == null) return;
        _confirm.RemoveFromHierarchy();
        _confirm = null;
    }

    private static void AddFact(VisualElement facts, string label, string value, string valueClass)
    {
        var row = Ignored(Box("leave__fact-row"));
        row.Add(Ignored(Text(label, "leave__fact-label")));
        row.Add(Ignored(Text(value, "leave__fact-value " + valueClass)));
        facts.Add(row);
    }

    private static void AddRecordRow(VisualElement paper, string label, string value)
    {
        var row = Ignored(Box("leave__record-row"));
        row.Add(Ignored(Text(label, "leave__record-label")));
        row.Add(Ignored(Text(value, "leave__record-value")));
        paper.Add(row);
    }

    private static Button AddPlatedButton(VisualElement parent, Action action, string label, float x, float y, float width, float height, string classNames)
    {
        AddPlate(parent, x, y, width, height);
        var button = new Button(action) { text = label };
        if (height == 32f) button.AddToClassList("leave__button--short");
        AddClasses(button, "leave__button " + classNames);
        Place(button, x, y, width, height);
        parent.Add(button);
        return button;
    }

    private static void AddPlate(VisualElement parent, float x, float y, float width, float height)
    {
        var plate = Ignored(Box("leave__plate"));
        Place(plate, x + PlateX, y + PlateY, width, height);
        parent.Add(plate);
    }

    private static void AddAt(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        child.pickingMode = PickingMode.Ignore;
        parent.Add(child);
    }

    private static void Place(VisualElement element, float x, float y, float width, float height)
    {
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        element.style.height = height;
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
        AddClasses(label, "leave__label " + classNames);
        return label;
    }

    private static T Ignored<T>(T element) where T : VisualElement
    {
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}

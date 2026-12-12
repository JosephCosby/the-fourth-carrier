using System;
using UnityEngine;
using UnityEngine.UIElements;

// 期末の集計中と、実行不成立の通知（同じ面を ShowFailure で切り替える）。進行専用の面で、入力は止める。
// 根拠: fullgame-flow.md 表 107 行（進行専用・集計中／不成立通知・入力を直列化・不成立なら該当案件へ）・docs/ui/screens/S03-newspaper.md 5 行（集計・保存の完了後に新聞へ入る）
// この面に閉じる手段は置かない（集計の成否は親が決める。成功なら親がこの面を外し、不成立なら ShowFailure を呼ぶ）。
// 待ちの演出とタイマーは使わない（docs/showcase/ui-policy.md「借りない」）。
public sealed class ProgressView
{
    // 根拠: fullgame-flow.md 167 行 ⑥（社長承認束の最終検証→実行→Tick・決算→固定結果の保存）を 1 行ずつ
    private static readonly (string Name, string State, string Style)[] Steps =
    {
        (L.T("承認の最終確認"), L.T("済"), "progress__state--done"),
        (L.T("承認した稟議を実行"), L.T("進行中"), "progress__state--now"),
        (L.T("四半期の決算"), L.T("待ち"), "progress__state--wait"),
        (L.T("結果を保存"), L.T("待ち"), "progress__state--wait"),
    };

    private readonly Action _openCase;
    private readonly VisualElement _root;
    private readonly VisualElement _sheet;
    private readonly VisualElement _footer;

    public VisualElement Root => _root;

    // openCase は不成立の提案を開く（下の帯の右の金の主の操作）。集計中の面では使わない。
    public ProgressView(Action openCase)
    {
        _openCase = openCase;
        _root = Box("progress");
        ScreenTag.Mark(_root, 24, "集計中・不成立の通知");
        _root.name = "progressView";
        var stylesheet = Resources.Load<StyleSheet>("Progress/Progress");
        if (stylesheet == null)
            Debug.LogWarning("ProgressView: Progress.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: 発注書（部屋の id は president-office。実時間の 3D の部屋は別タスクで入れる。ここは場所だけを空けておく）
        var room = Box("progress__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: NewspaperView.cs 434 行（期末の帯は AppHeader.BuildSpecial で行き先を置かない）・docs/showcase/ui-policy.md 48 行（期末は上の帯を出さない）
        _root.Add(AppHeader.BuildSpecial("record", string.Empty, null, L.T("四半期末の決算"), L.T("四半期末・処理中")));

        // 根拠: NewspaperView.cs 569 行（AppHeader.Period + "末" の表記）
        var masthead = Text(L.F("{0}末", AppHeader.Period), "progress__masthead");
        Place(masthead, 200f, 96f, 560f, 22f);
        _root.Add(masthead);

        // 根拠: docs/showcase/ui-policy.md 原則 2（書類は机の上の紙）・原則 4（主の操作は下の帯の右・金）
        _sheet = Box("progress__sheet");
        Place(_sheet, 200f, 128f, 560f, 320f);
        _root.Add(_sheet);

        // 根拠: docs/ui/README.md 部品 C02（下部の進行帯）・Rules.uss の .rules__footer（top 492）と同じ位置
        _footer = Box("progress__footer");
        _root.Add(_footer);

        ShowTotaling();
    }

    // 不成立の面へ切り替える（親が集計の結果を受けたときに呼ぶ）。押せる物は下の帯の金の「提案を開いて決め直す」だけ。
    public void ShowFailure()
    {
        _sheet.Clear();
        // 根拠: fullgame-flow.md 表 52 行（稟議一覧の状態「実行不成立」）・表 107 行（不成立なら該当案件へ）
        AddAt(Text(L.T("実行できなかった稟議が1件あります"), "progress__title progress__title--small"), 32f, 24f, 496f, 30f);
        var card = Box("progress__case");
        Place(card, 32f, 72f, 496f, 92f);
        _sheet.Add(card);
        // 根拠: HqProposalView.cs 355 行（提案 004 の件名・部署・提案者）・文書番号は HqProposalView.cs の DocumentNumber（第25–004号）
        AddIn(card, Text(L.T("第25–004号"), "progress__case-no"), 16f, 12f, 200f, 18f);
        AddIn(card, Text(L.T("カルロサ市の圏外地域へ設備を増設"), "progress__case-title"), 16f, 32f, 464f, 24f);
        AddIn(card, Text(L.F("ネットワーク部地域課　{0}　／　実行できず", PersonRoster.NameOf("aoki")), "progress__case-meta"), 16f, 60f, 464f, 20f);
        // 根拠: fullgame-flow.md 167 行 ⑥（不成立案件が残ればTick前で止めて再決裁へ）
        AddAt(Text(L.T("決算の前に、この稟議を決め直してください。"), "progress__copy"), 32f, 184f, 496f, 22f);
        // 根拠: fullgame-flow.md 167 行 ⑥（Tick後は当期の決裁に戻れない）・用語は Common/Terms.cs の置き換え（決裁→承認・当期→今期）
        AddAt(Text(L.T("決算のあとは、今四半期の承認に戻れません。"), "progress__copy"), 32f, 212f, 496f, 22f);
        // 根拠: fullgame-flow.md 表 107 行（不成立なら該当案件へ戻す）・ui-policy.md 原則 4（主の操作は下の帯の右・金）
        SetFooter(L.T("決め直してから、四半期を進めよう。"), _openCase);
    }

    // 集計中の面（静止した表示）。押せる物は置かない（入力を止める面）。
    private void ShowTotaling()
    {
        _sheet.Clear();
        // 根拠: fullgame-flow.md 表 107 行（集計中・入力を直列化）・同 167 行 ⑥（工程を順に実行する）
        AddAt(Text(L.T("集計中"), "progress__title"), 32f, 24f, 496f, 34f);
        // 根拠: なし（一通りの段・未裏取り）。今の状態だけを言う文（ui-policy.md 画面の文 4）
        AddAt(Text(L.T("ほかの操作はできません。"), "progress__copy"), 32f, 64f, 496f, 22f);
        for (var i = 0; i < Steps.Length; i++)
        {
            var top = 104f + 48f * i;
            AddAt(Text(Steps[i].State, "progress__state " + Steps[i].Style), 32f, top, 80f, 28f);
            AddAt(Text(Steps[i].Name, "progress__step"), 132f, top + 4f, 400f, 22f);
        }
        // 根拠: fullgame-flow.md 168 行 ⑦（新聞を読む）・docs/ui/screens/S03-newspaper.md 5 行（集計の後に新聞へ入る）
        SetFooter(L.T("集計が終わると、新聞を読めます。"), null);
    }

    // 下の帯の左は社長の一言（President.Line）。openCase があるときだけ右に金の主の操作を置く。
    private void SetFooter(string line, Action openCase)
    {
        _footer.Clear();
        var president = President.Line(line);
        president.style.left = 12f;
        president.style.top = 0f;
        _footer.Add(president);
        if (openCase == null) return;
        // 根拠: docs/showcase/ui-policy.md 原則 4（主の操作は下の帯の右・金の塗り・1 画面に 1 つ）
        var open = Btn(L.T("稟議を開いて決め直す"), openCase, "progress__btn progress__btn--main");
        Place(open, 720f, 6f, 224f, 36f);
        _footer.Add(open);
    }

    private void AddAt(VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
        _sheet.Add(child);
    }

    private static void AddIn(VisualElement parent, VisualElement child, float x, float y, float width, float height)
    {
        Place(child, x, y, width, height);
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
        label.pickingMode = PickingMode.Ignore;
        AddClasses(label, "progress__text " + classNames);
        return label;
    }

    private static Button Btn(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        AddClasses(button, classNames);
        return button;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}

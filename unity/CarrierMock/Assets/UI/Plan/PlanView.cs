using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 中期経営計画の 3 案（H14）。固定データで、画面内で計算しない。取締役会から開く。
// 「この案を取締役会へ」は選んだ案の名前（堅実・標準・挑戦）を submitToBoard に渡す。
// 「← 取締役会」は何も渡さず backToBoard を呼ぶ。
public sealed class PlanView
{
    // 座標は 960×540 基準。上の帯は AppHeader.BuildSpecial（高さ 36）
    private const float PaperLeft = 16f;
    private const float PaperTop = 78f;
    private const float PaperWidth = 200f;
    private const float PaperHeight = 396f;
    private const float PaperStep = 212f;
    private const float SideLeft = 656f;
    private const float SideWidth = 288f;
    private const float PlateX = 3f;
    private const float PlateY = 4f;

    // 根拠: fullgame-flow.md H14「この見本の具体的状態」（選択中は「標準」）
    private const int InitialSelection = 1;

    private static readonly string[] PlanNames = { L.T("堅実"), L.T("標準"), L.T("挑戦") };

    // 根拠: fullgame-flow.md H14 の表（最終シェア・最終品質・必要な追加投資の見込み・人材・体制・主な負担）
    private static readonly string[] ShareFinal = { "21.4%", "22.0%", "22.6%" };
    private static readonly string[] QualityFinal = { "67", "70", "73" };
    private static readonly string[] Investment = { L.T("420万ドル"), L.T("600万ドル"), L.T("780万ドル") };
    private static readonly string[] Staffing = { L.T("現有体制が中心"), L.T("研修と配置を補強"), L.T("追加採用と研修が必要") };
    private static readonly string[] Burden = { L.T("伸びしろが小さい"), L.T("余力と投資の両立"), L.T("調達・実行負荷が大きい") };

    // 根拠: なし（一通りの段・未裏取り）。設計に前提の文が無いため、必須表示の「前提」の段に案ごとの短い文を置いた
    private static readonly string[] Premise = { L.T("既存の地域で伸ばす"), L.T("研修と配置で人を補う"), L.T("新しい地域にも出る") };

    // 根拠: なし（一通りの段・未裏取り）。設計に KPI の定義・測定元の文が無いため、必須表示の段に一通りの文を置いた（3 案で同じ文）
    private const string Definition = "範囲は全国。契約シェア＝契約÷加入者（測定元は契約の一覧）。品質＝全社の平均。";

    private readonly VisualElement _root;
    private readonly Action<string> _submitToBoard;
    private readonly List<Button> _papers = new List<Button>();
    private readonly List<VisualElement> _tags = new List<VisualElement>();
    private int _selected = InitialSelection;

    public VisualElement Root => _root;

    public PlanView(Action<string> submitToBoard, Action backToBoard)
    {
        _submitToBoard = submitToBoard;
        _root = Box("plan");
        ScreenTag.Mark(_root, 17, "中期経営計画の3案");
        _root.name = "planView";
        var stylesheet = Resources.Load<StyleSheet>("Plan/Plan");
        if (stylesheet == null)
            Debug.LogWarning("PlanView: Plan.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: fullgame-flow.md H14「制作物・狙い」（取締役会へ付議する場）。部屋は取締役会。実時間の 3D の部屋が入る場所
        var room = Box("plan__room-slot");
        room.name = "room-slot--board-room";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: fullgame-flow.md H14「戻る先はH8」（← 取締役会）・「上部」（年次取締役会から開いたこと）
        _root.Add(AppHeader.BuildSpecial("record", L.T("← 取締役会"), backToBoard, L.T("中期経営計画"), L.T("年次取締役会から")));

        // 根拠: fullgame-flow.md H14「上部」（4期実績を基にした案。期間は2年度第1四半期から4年度第4四半期までの12期）
        AddAt(_root, Text(L.T("1年度の実績をもとにした3案。期間は2年度から4年度の12四半期。"), "plan__intro"), 16f, 42f, 928f, 18f);
        // 根拠: fullgame-flow.md H14「撮影用の共通の柱は二つ」（現在の値）。柱は画面では「目標」と書く（Terms の置き換え表）
        AddAt(_root, Text(L.T("今の値　目標① 契約シェア 20.0%　目標② 全社品質 60"), "plan__now"), 16f, 60f, 928f, 16f);

        for (var index = 0; index < PlanNames.Length; index++)
            AddPaper(index, PaperLeft + PaperStep * index);
        Select(InitialSelection);
        AddSide();
        AddFooter();
    }

    private void AddPaper(int index, float left)
    {
        // 根拠: fullgame-flow.md H14「中央」（約3分の2以上を使い、同じ項目順の3枚の計画書）・「絵柄」（3枚は同じ格で扱い、挑戦案だけを金色の正解にしない）
        AddPlate(_root, left, PaperTop, PaperWidth, PaperHeight);
        var paper = new Button(() => Select(index));
        paper.name = "planPaper-" + index;
        paper.AddToClassList("plan__paper");
        Place(paper, left, PaperTop, PaperWidth, PaperHeight);

        var head = Ignored(Box("plan__paper-head"));
        head.Add(Ignored(Text(PlanNames[index], "plan__paper-title")));
        var tag = Ignored(Text(L.T("✓ 選択中"), "plan__tag"));
        head.Add(tag);
        paper.Add(head);
        paper.Add(Ignored(Box("plan__paper-rule")));

        // 根拠: fullgame-flow.md H14 の表（最終シェア・最終品質・必要な追加投資の見込み・人材・体制・主な負担）・「撮影用の共通の柱は二つ」（目標①②の名前）
        AddRow(paper, L.T("契約シェアの目標（最終年度）"), ShareFinal[index], "plan__row-value");
        AddRow(paper, L.T("全社品質の目標（最終年度）"), QualityFinal[index], "plan__row-value");
        AddRow(paper, L.T("必要な追加投資の見込み"), Investment[index], "plan__row-value");
        AddRow(paper, L.T("人材・体制"), Staffing[index], "plan__row-value");
        AddRow(paper, L.T("主な課題"), Burden[index], "plan__row-value");
        // 根拠: fullgame-flow.md H14「必須表示」（各案に KPI の定義・範囲・測定元）。定義の文そのものは設計に無い（根拠: なし（一通りの段・未裏取り））
        AddRow(paper, L.T("指標の定義・範囲・測定元"), Definition, "plan__row-note");
        // 根拠: fullgame-flow.md H14「必須表示」（各案に前提）。前提の文そのものは設計に無い（根拠: なし（一通りの段・未裏取り））
        AddRow(paper, L.T("前提"), Premise[index], "plan__row-note");
        // 根拠: fullgame-flow.md H14「必須表示」（各案に資金下限）・「撮影用の共通安全条件」（安全資金800CU以上を維持）
        AddRow(paper, L.T("資金下限"), L.T("800万ドル以上"), "plan__row-value");

        _root.Add(paper);
        _papers.Add(paper);
        _tags.Add(tag);
    }

    private void Select(int index)
    {
        _selected = index;
        for (var i = 0; i < _papers.Count; i++)
        {
            _papers[i].EnableInClassList("plan__paper--selected", i == index);
            _tags[i].style.display = i == index ? DisplayStyle.Flex : DisplayStyle.None;
        }
    }

    private void AddSide()
    {
        // 根拠: fullgame-flow.md H14「右または下」（共通安全条件・見直しの不利益・個別施策は別の承認である注意）・「必須表示」（包括承認ではない・翌年は継続確認）
        var side = Box("plan__side");
        Place(side, SideLeft, PaperTop, SideWidth, PaperHeight);
        side.Add(Ignored(Text(L.T("共通の安全条件"), "plan__side-head")));
        side.Add(Ignored(Text(L.T("資金は各案の下限を下回らない。"), "plan__side-line")));
        side.Add(Ignored(Text(L.T("法令上の必須対応を遅らせない。"), "plan__side-line")));
        side.Add(Ignored(Text(L.T("見直すと"), "plan__side-head")));
        side.Add(Ignored(Text(L.T("下方修正・取り下げは、信用・士気・忠誠と次の挑戦案に響く。"), "plan__side-line")));
        side.Add(Ignored(Text(L.T("注意"), "plan__side-head")));
        side.Add(Ignored(Text(L.T("この計画の承認は、個別の投資・採用の包括承認ではありません。"), "plan__side-line")));
        side.Add(Ignored(Text(L.T("個別の投資・採用は、この承認とは別に承認する。"), "plan__side-line")));
        side.Add(Ignored(Text(L.T("翌年の年次取締役会で、続けるかを確認する。自動では延びない。"), "plan__side-line")));
        _root.Add(side);
    }

    private void AddFooter()
    {
        // 根拠: fullgame-flow.md H14「下部」（選択中の案と「この案を取締役会へ」）
        var footer = Box("plan__footer");
        var president = President.Line(L.T("選んだ案を、取締役会に出して投票してもらう。"));
        president.style.left = 12f;
        president.style.top = 0f;
        footer.Add(president);
        AddPlatedButton(footer, () => _submitToBoard?.Invoke(PlanNames[_selected]), L.T("取締役会に提出"), 716f, 6f, 228f, 36f, "plan__submit");
        _root.Add(footer);
    }

    private static void AddRow(VisualElement paper, string label, string value, string valueClass)
    {
        var row = Ignored(Box("plan__row"));
        row.Add(Ignored(Text(label, "plan__row-label")));
        row.Add(Ignored(Text(value, valueClass)));
        paper.Add(row);
    }

    private static Button AddPlatedButton(VisualElement parent, Action action, string label, float x, float y, float width, float height, string classNames)
    {
        AddPlate(parent, x, y, width, height);
        var button = new Button(action) { text = label };
        AddClasses(button, "plan__button " + classNames);
        Place(button, x, y, width, height);
        parent.Add(button);
        return button;
    }

    private static void AddPlate(VisualElement parent, float x, float y, float width, float height)
    {
        var plate = Ignored(Box("plan__plate"));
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
        AddClasses(label, "plan__label " + classNames);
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

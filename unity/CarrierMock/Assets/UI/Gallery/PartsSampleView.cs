using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UIElements;

// 共通部品の見本（開発用・見本の一覧の「共通部品」。本編には出さない）。全部品を状態ごとに並べる。Core には未接続で、数字は見本の固定値
// 根拠: 部品の値は docs/ui/tokens.md・押せる物の見た目は docs/showcase/ui-policy.md 原則 1
public sealed class PartsSampleView
{
    private static readonly Parts.State[] ButtonStates =
    {
        Parts.State.Normal, Parts.State.Hover, Parts.State.Pressed, Parts.State.Selected, Parts.State.Attention, Parts.State.Disabled
    };
    private static readonly string[] StateNames = { "通常", "ホバー", "押下", "選択", "注目", "無効" };

    private readonly VisualElement _root;

    public VisualElement Root => _root;

    public PartsSampleView()
    {
        _root = new VisualElement();
        _root.name = "partsSampleView";
        Parts.AttachStyle(_root);
        _root.AddToClassList("psample");
        var sheet = Resources.Load<StyleSheet>("Gallery/PartsSample");
        if (sheet == null) Debug.LogWarning("PartsSampleView: PartsSample.uss could not be loaded from Resources.");
        else _root.styleSheets.Add(sheet);

        var left = Column("psample__left");
        var right = Column("psample__right");
        _root.Add(left);
        _root.Add(right);
        _root.Add(Heading("共通部品（Core 未接続の見本）", "psample__title"));

        left.Add(Heading("ボタン（主・標準・その他 × 状態）", null));
        left.Add(ButtonGrid());
        left.Add(Heading("札", null));
        left.Add(TagRow());
        left.Add(Heading("タブ", null));
        left.Add(Tabs());
        left.Add(Heading("紙（帳票）", null));
        left.Add(PaperRow());
        left.Add(Heading("窓（層 2）", null));
        var open = Parts.MakeButton("窓を開く", OpenWindow, Parts.Kind.Primary);
        open.name = "partsOpenWindow";
        open.AddToClassList("psample__open");
        left.Add(open);

        right.Add(Heading("吹き出し", null));
        right.Add(Parts.MakeBubble("話し手（左）", "左の話し手は左に出し、しっぽも左に付ける。"));
        right.Add(Parts.MakeBubble("話し手（右）", "右の話し手は右に出す。", true));
        right.Add(Heading("表の行", null));
        right.Add(Rows());
    }

    private VisualElement ButtonGrid()
    {
        var grid = Column("psample__grid");
        var head = Row();
        head.Add(Caption(string.Empty, "psample__rowname"));
        foreach (var name in StateNames) head.Add(Caption(name, "psample__cell"));
        grid.Add(head);
        var kinds = new[] { Parts.Kind.Primary, Parts.Kind.Secondary, Parts.Kind.Other };
        var kindNames = new[] { "主", "標準", "その他" };
        for (var k = 0; k < kinds.Length; k++)
        {
            var row = Row();
            row.Add(Caption(kindNames[k], "psample__rowname"));
            foreach (var state in ButtonStates)
            {
                var button = Parts.MakeButton("決める", null, kinds[k]);
                button.AddToClassList("psample__cell");
                Parts.SetState(button, state);
                row.Add(button);
            }
            grid.Add(row);
        }
        return grid;
    }

    private VisualElement TagRow()
    {
        var row = Row();
        row.Add(Spaced(Parts.MakeTag("通常")));
        row.Add(Spaced(Parts.MakeTag("決定済み", Parts.TagTone.Gold)));
        row.Add(Spaced(Parts.MakeTag("注意", Parts.TagTone.Vermilion)));
        row.Add(Spaced(Parts.MakeTag("承認済み", Parts.TagTone.Green)));
        var selected = Parts.MakeTag("選択");
        Parts.SetState(selected, Parts.State.Selected);
        row.Add(Spaced(selected));
        var attention = Parts.MakeTag("注目");
        Parts.SetState(attention, Parts.State.Attention);
        row.Add(Spaced(attention));
        var disabled = Parts.MakeTag("無効");
        Parts.SetState(disabled, Parts.State.Disabled);
        row.Add(Spaced(disabled));
        return row;
    }

    private VisualElement Tabs()
    {
        var row = Row();
        var tabs = Parts.MakeTabs(new List<string> { "選択", "通常", "注目", "無効" }, 0, null);
        Parts.SetState(tabs[2], Parts.State.Attention);
        Parts.SetState(tabs[3], Parts.State.Disabled);
        row.Add(tabs);
        return row;
    }

    private VisualElement PaperRow()
    {
        var row = Row();
        var states = new[] { Parts.State.Normal, Parts.State.Selected, Parts.State.Attention, Parts.State.Disabled };
        var names = new[] { "通常", "選択", "注目", "無効" };
        for (var i = 0; i < states.Length; i++)
        {
            var paper = Parts.MakePaper();
            paper.AddToClassList("psample__paper");
            Parts.SetState(paper, states[i]);
            paper.Add(Caption(names[i], null));
            row.Add(paper);
        }
        var desk = Parts.MakePaper(true);
        desk.AddToClassList("psample__paper");
        desk.Add(Caption("机", null));
        row.Add(desk);
        return row;
    }

    private VisualElement Rows()
    {
        var table = Column("psample__table");
        table.Add(Parts.MakeRow("項目", "値", "単位", true));
        table.Add(Parts.MakeRow("加入者", "1,240", "人"));
        var selected = Parts.MakeRow("基地局（選択）", "8,300", "局");
        Parts.SetState(selected, Parts.State.Selected);
        table.Add(selected);
        var attention = Parts.MakeRow("解約率（注目）", "1.8", "％");
        Parts.SetState(attention, Parts.State.Attention);
        table.Add(attention);
        var disabled = Parts.MakeRow("未開通（無効）", "―", "局");
        Parts.SetState(disabled, Parts.State.Disabled);
        table.Add(disabled);
        return table;
    }

    private void OpenWindow()
    {
        Parts.Window window = null;
        window = Parts.MakeWindow("窓の見本", () => window.Overlay.RemoveFromHierarchy(), Parts.WindowWidth.Narrow, Parts.ScrimSpan.Full);
        window.Body.Add(Parts.MakeBubble("話し手", "窓は見出しと右上の × を持つ。背景か × か Esc で閉じる。"));
        window.Body.Add(Parts.MakeRow("項目", "値", "単位", true));
        window.Body.Add(Parts.MakeRow("加入者", "1,240", "人"));
        var buttons = Row();
        buttons.AddToClassList("psample__actions");
        buttons.Add(Spaced(Parts.MakeButton("決める", null, Parts.Kind.Primary)));
        buttons.Add(Spaced(Parts.MakeButton("やめる", null)));
        window.Body.Add(buttons);
        _root.Add(window.Overlay);
    }

    private static VisualElement Column(string classNames)
    {
        var element = new VisualElement();
        foreach (var name in classNames.Split(' ')) element.AddToClassList(name);
        return element;
    }

    private static VisualElement Row()
    {
        var element = new VisualElement();
        element.AddToClassList("psample__row");
        return element;
    }

    private static T Spaced<T>(T element) where T : VisualElement
    {
        element.AddToClassList("psample__spaced");
        return element;
    }

    private static Label Heading(string text, string extra)
    {
        var label = new Label(text);
        label.pickingMode = PickingMode.Ignore;
        label.AddToClassList("parts__text");
        label.AddToClassList("psample__heading");
        label.AddToClassList(Terms.NoConvertClass);
        if (extra != null) label.AddToClassList(extra);
        return label;
    }

    private static Label Caption(string text, string extra)
    {
        var label = new Label(text);
        label.pickingMode = PickingMode.Ignore;
        label.AddToClassList("parts__text");
        label.AddToClassList("parts__text--muted");
        label.AddToClassList(Terms.NoConvertClass);
        if (extra != null) label.AddToClassList(extra);
        return label;
    }
}

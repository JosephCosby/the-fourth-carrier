using System;
using UnityEngine;
using UnityEngine.UIElements;

// 稟議の確かめの紙（C08・docs/ui/screens/S01-hq-proposals.md §2・§3）。一度に開くのは 1 面（JudgeFace）。
// 押印は本社の稟議の画面（HqProposalView・C10）に残すので、ここでは決めない。閉じると元の画面へ戻る（紙の × と紙の外）。
public enum JudgeFace
{
    Condition,
    Return,
    Hold,
}

public sealed class JudgeView
{
    private const float RowHeight = 22f;
    private const float PaperLeft = 28f;
    private const float RightColumnLeft = 448f;
    private const string CaseLine = "第25–001号・第1版　グラハモ市／品質重視";
    private const string HoldCaseLine = "第25–008号・第4版　スニラ市／旧設備整理";

    // 根拠: docs/showcase/fullgame-flow.md 表 89 行（条件プレビュー・差し戻し理由・保留確認：原案／変更後／差分・原画面へ戻る）
    // 根拠: docs/ui/screens/S01-hq-proposals.md §4（差し戻し理由は費用・根拠・品質・対象から。第25–001号は費用・根拠・対象が使える）
    private static readonly string[] Reasons = { L.T("費用"), L.T("根拠"), L.T("対象") };

    // 根拠: docs/ui/screens/S01-hq-proposals.md §6「001の条件例」（設備3.0→2.4億・当期支出4.2→3.6億・料金と広告設定は不変）
    // 根拠: docs/ui/screens/S01-hq-proposals.md §3 C04（起案者の見込み 2期後の加入者増6～10万人・検証結果：社長決裁・取締役会決議不要）
    // 根拠: docs/ui/screens/S03-newspaper.md §6（条件後の加入増の見込み 2期後5～8万人）
    // 根拠: docs/ui/screens/S01-hq-proposals.md §6「条件反映後は第2版、技術・財務を再合議」
    // 根拠: なし（決裁先と期限の変更後は設計書に記述が無いため原案どおりとした。迷って決めた）
    private static readonly string[][] ConditionRows =
    {
        new[] { L.T("設備の発注（今四半期）"), L.F("{0}ドル", Money.Show(6.0f)), L.F("{0}ドル", Money.Show(4.8f)), L.F("−{0}ドル", Money.Show(1.2f)) },
        new[] { L.T("今四半期の支出"), L.F("{0}ドル", Money.Show(Money.Of("001").RequestedOku)), L.F("{0}ドル", Money.Show(Money.Of("001").ConditionalOku)), L.F("−{0}ドル", Money.Show(1.2f)) },
        new[] { L.T("2四半期後の加入者増"), L.T("6〜10万人"), L.T("5〜8万人"), L.T("下限−1・上限−2万人") },
        new[] { L.T("料金"), L.F("月額{0}→{1}ドル", Money.Show(50f), Money.Show(49f)), L.T("変わらない"), L.T("なし") },
        new[] { L.T("相談"), L.T("技術：賛成・財務：心配"), L.T("技術・財務を再相談"), L.T("再相談") },
        new[] { L.T("承認先"), L.T("社長"), L.T("変わらない"), L.T("なし") },
        new[] { L.T("版・期限"), L.T("第1版・7年度 第3四半期末"), L.T("第2版・同じ期限"), L.T("版が上がる") },
    };

    // 根拠: docs/ui/screens/S01-hq-proposals.md §5 表（差し戻し：回数1増・同じ期に新版へ・未決件数は原則不変）
    private static readonly string[][] ReturnRows =
    {
        new[] { L.T("差し戻し回数"), L.T("0／3回"), L.T("1／3回"), L.T("＋1回") },
        new[] { L.T("判断待ち"), L.T("8件"), L.T("8件"), L.T("変わらない") },
    };

    // 根拠: 文言は HqProposalView.DecisionOutcomeLines の差し戻しの文を写した（設計書に文の指定は無い）。残り回数は上限3回から計算済みの固定値
    // 根拠: docs/ui/screens/S01-hq-proposals.md §5 表・§6（予約・現金・使える額は差し戻しで動かない）
    private static readonly string[] ReturnOutcome =
    {
        L.T("起案者に作り直させます。"),
        L.T("あと2回差し戻せます。"),
        L.T("判断待ちに残ります。"),
        L.T("使える額・確保済みは変わりません。"),
    };

    // 根拠: docs/ui/screens/S01-hq-proposals.md §5 表（次期まで保留：停止対象の未決1件減・明示保留1件増・回数3／3のまま）・§6「008」（保留成功の値）
    private static readonly string[][] HoldRows =
    {
        new[] { L.T("判断待ち"), L.T("8件"), L.T("7件"), L.T("−1件") },
        new[] { L.T("保留中"), L.T("0件"), L.T("1件"), L.T("＋1件") },
        new[] { L.T("差し戻し回数"), L.T("3／3回"), L.T("3／3回"), L.T("変わらない") },
    };

    private readonly JudgeFace _face;
    private readonly Action _backToProposal;
    private readonly VisualElement _root;
    private readonly VisualElement _host;
    private readonly VisualElement _presidentLine;
    private readonly bool[] _reasonChosen = new bool[3];

    public VisualElement Root => _root;

    // face は開く面。backToProposal は元の稟議の画面へ戻る処理（紙の × と、紙の外を押したとき）
    public JudgeView(JudgeFace face, Action backToProposal)
    {
        _face = face;
        _backToProposal = backToProposal;
        _root = Box("judge");
        ScreenTag.Mark(_root, 5, "条件プレビュー・差し戻し理由・保留確認");
        _root.name = "judgeView";
        var stylesheet = Resources.Load<StyleSheet>("Judge/Judge");
        if (stylesheet == null)
            Debug.LogWarning("JudgeView: Judge.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);

        // 根拠: docs/showcase/ui-policy.md「本当に仕事をしている感覚にする」（場所には室内の絵の場所を置く。実時間 3D の部屋は別タスク 20261101-c385d388 で入れる）
        var room = Box("judge__room-slot");
        room.name = "room-slot--president-office";
        room.pickingMode = PickingMode.Ignore;
        _root.Add(room);

        // 根拠: docs/showcase/ui-policy.md 原則 7（上の帯は共通部品 AppHeader だけで作り、行き先のボタンだけを置く）・docs/ui/screens/S01-hq-proposals.md §1（現在地は本社＞稟議）
        _root.Add(AppHeader.Build("hq", "proposals"));

        var layer = Box("judge__layer");
        _root.Add(layer);
        // 根拠: docs/showcase/ui-policy.md 原則 3（紙の外を押せば閉じる）・「全画面の型」1（層 2 は下の場所を幕で暗くする）
        Scrim.Apply(layer, _backToProposal);
        _host = Box("judge__host");
        _host.pickingMode = PickingMode.Ignore;
        layer.Add(_host);

        var footer = Box("judge__footer");
        // 根拠: docs/ui/screens/S01-hq-proposals.md §3 C02（案内の一言「内容を確かめてご判断ください。」）・docs/showcase/ui-policy.md 原則 11（案内は 1 か所）
        _presidentLine = President.Line(L.T("内容を確かめて決めよう。"));
        _presidentLine.style.left = 10;
        _presidentLine.style.top = 0;
        footer.Add(_presidentLine);
        _root.Add(footer);

        ShowPaper();
    }

    private void ShowPaper()
    {
        _host.Clear();
        var paper = Box("judge__paper");
        paper.name = "judgePaper";
        // 根拠: docs/showcase/ui-policy.md 原則 3（閉じる手段は紙の右上の × の 1 か所・Esc は補助）
        paper.Add(PaperClose.Create(_backToProposal));
        if (_face == JudgeFace.Condition) BuildCondition(paper);
        else if (_face == JudgeFace.Return) BuildReturn(paper);
        else BuildHold(paper);
        _host.Add(paper);
    }

    private static void BuildCondition(VisualElement paper)
    {
        // 根拠: docs/ui/screens/S01-hq-proposals.md §3 C08「条件1札と差分」・§4「選択例は「設備を2割削って」」
        // 根拠: docs/showcase/ui-policy.md 原則 1（選んだ札は状態の札なので、押せる縁を付けない）
        paper.Add(At(Text(L.T("条件付き承認の確認"), "judge__heading"), PaperLeft, 18f, 560f, 28f));
        paper.Add(At(Text(CaseLine, "judge__case"), PaperLeft, 50f, 760f, 18f));
        paper.Add(At(Text(L.T("選んだ条件"), "judge__small"), PaperLeft, 76f, 200f, 16f));
        var card = At(Box("judge__card judge__card--chosen"), PaperLeft, 94f, 340f, 34f);
        card.Add(At(Text(L.T("✓ 設備を2割削って"), "judge__card-text"), 12f, 7f, 316f, 20f));
        paper.Add(card);
        // 根拠: docs/ui/screens/S01-hq-proposals.md §3 C08（差分には費用・設定値・見込み・合議先・決裁先・期限を渡す）
        AddTable(paper, PaperLeft, 138f, new[] { 170f, 170f, 180f, 230f }, new[] { L.T("項目"), L.T("原案"), L.T("変更後"), L.T("差分") }, ConditionRows);
        // 根拠: docs/ui/screens/S01-hq-proposals.md §6「最終承認後」（使える額 96.6→89.4・確保済み 12.0→19.2 の増減）。絶対値は上の帯の実値と食い違うため出さず、増減だけを書く
        paper.Add(At(Text(L.F("使える額 −{0}ドル　確保済み ＋{1}ドル", Units.Oku(Money.ShowOkuFine(Money.Of("001").ConditionalOku)), Units.Oku(Money.ShowOkuFine(Money.Of("001").ConditionalOku))), "judge__line"), PaperLeft, 330f, 500f, 20f));
    }

    private void BuildReturn(VisualElement paper)
    {
        // 根拠: docs/ui/screens/S01-hq-proposals.md §3 C08「差し戻し理由」・§4（理由の候補は費用・根拠・品質・対象から、当該束で使えるもの）
        paper.Add(At(Text(L.T("差し戻し理由"), "judge__heading"), PaperLeft, 18f, 560f, 28f));
        paper.Add(At(Text(CaseLine, "judge__case"), PaperLeft, 50f, 760f, 18f));
        // 根拠: 見出しの文言は HqProposalView の既存の「記録する理由」を写した（設計書に見出しの指定は無い）
        paper.Add(At(Text(L.T("記録する理由"), "judge__small"), PaperLeft, 76f, 200f, 16f));
        for (var index = 0; index < Reasons.Length; index++)
        {
            var reason = index;
            var chosen = _reasonChosen[index];
            // 根拠: docs/showcase/ui-policy.md 原則 1（押せる札は藍の縁・選んだ札は ✓）
            var chip = Press((chosen ? "✓ " : string.Empty) + Reasons[index], () => ToggleReason(reason), "judge__chip");
            chip.EnableInClassList("is-selected", chosen);
            paper.Add(At(chip, PaperLeft + index * 160f, 94f, 146f, 40f));
        }
        AddTable(paper, PaperLeft, 150f, new[] { 200f, 180f, 180f, 200f }, new[] { L.T("項目"), L.T("今"), L.T("後"), L.T("差") }, ReturnRows);
        // 根拠: 見出し「差し戻すと」は押印がこの紙に無いための言い換え（HqProposalView の「押すとこうなる」と同じ役）。各行は HqProposalView.DecisionOutcomeLines の差し戻しの文を写した
        paper.Add(At(Text(L.T("差し戻すと"), "judge__small"), PaperLeft, 232f, 200f, 16f));
        for (var index = 0; index < ReturnOutcome.Length; index++)
            paper.Add(At(Text(ReturnOutcome[index], "judge__line"), PaperLeft, 252f + index * 22f, 720f, 20f));
    }

    private static void BuildHold(VisualElement paper)
    {
        paper.Add(At(Text(L.T("翌四半期まで保留"), "judge__heading"), PaperLeft, 18f, 380f, 28f));
        paper.Add(At(Text(HoldCaseLine, "judge__case"), PaperLeft, 50f, 400f, 18f));
        // 根拠: docs/ui/screens/S01-hq-proposals.md §4（差し戻し・条件付き承認の無効文「当期の差し戻しは3回までです」）・§6「008（当期の差し戻し上限に達した稟議）」
        paper.Add(At(Text(L.T("今四半期の差し戻しは3回までです。"), "judge__line"), PaperLeft, 80f, 380f, 20f));
        // 根拠: docs/ui/screens/S01-hq-proposals.md §6「008」（不利益「旧設備の保守負担が続きます」「保留に伴う提案者の士気低下があります」）
        paper.Add(At(Text(L.T("保留の不利益"), "judge__small"), PaperLeft, 114f, 300f, 16f));
        paper.Add(At(Text(L.T("旧設備の保守負担が続きます。"), "judge__line"), PaperLeft, 134f, 380f, 20f));
        paper.Add(At(Text(L.T("保留すると、起案者の士気が下がります。"), "judge__line"), PaperLeft, 156f, 380f, 20f));
        // 根拠: docs/ui/screens/S01-hq-proposals.md §4「保留確認は「予約・実行なし」「期限は延長されません」「翌期は更新・再検証後に0／3回から再開」」
        paper.Add(At(Text(L.T("期限と保留の中身"), "judge__small"), PaperLeft, 190f, 300f, 16f));
        paper.Add(At(Text(L.T("期限は延長されません（7年度 第3四半期末）。"), "judge__line"), PaperLeft, 210f, 400f, 20f));
        paper.Add(At(Text(L.T("確保なし・実行なし。"), "judge__line"), PaperLeft, 232f, 380f, 20f));
        paper.Add(At(Text(L.T("翌四半期は0／3回から数え直します。"), "judge__line"), PaperLeft, 254f, 400f, 20f));
        AddTable(paper, RightColumnLeft, 50f, new[] { 110f, 80f, 80f, 90f }, new[] { L.T("項目"), L.T("今"), L.T("後"), L.T("差") }, HoldRows);
        // 根拠: docs/ui/screens/S01-hq-proposals.md §6「保留成功」（予約12.0億・余力96.6億・現金128.6億は動かない）
        paper.Add(At(Text(L.T("使える額・確保済み・現金は変わりません。"), "judge__line"), RightColumnLeft, 50f + RowHeight * 4f + 14f, 360f, 20f));
    }

    private void ToggleReason(int index)
    {
        _reasonChosen[index] = !_reasonChosen[index];
        ShowPaper();
    }

    private static void AddTable(VisualElement paper, float x, float top, float[] widths, string[] header, string[][] rows)
    {
        AddRow(paper, x, top, widths, header, "judge__row judge__row--head");
        for (var index = 0; index < rows.Length; index++)
            AddRow(paper, x, top + RowHeight * (index + 1), widths, rows[index], "judge__row");
    }

    private static void AddRow(VisualElement paper, float x, float top, float[] widths, string[] cells, string classNames)
    {
        var row = At(Box(classNames), x, top, Total(widths), RowHeight);
        var left = 0f;
        for (var index = 0; index < cells.Length; index++)
        {
            var cell = Text(cells[index], index == 0 ? "judge__cell judge__cell--name" : "judge__cell");
            At(cell, left + 6f, 0f, widths[index] - 8f, RowHeight);
            row.Add(cell);
            left += widths[index];
        }
        paper.Add(row);
    }

    private static float Total(float[] widths)
    {
        var total = 0f;
        foreach (var width in widths) total += width;
        return total;
    }

    private static VisualElement At(VisualElement element, float x, float y, float width, float height)
    {
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        element.style.height = height;
        return element;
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
        AddClasses(label, "judge__label " + classNames);
        return label;
    }

    private static Button Press(string label, Action action, string classNames)
    {
        var button = new Button(action) { text = label };
        AddClasses(button, classNames);
        return button;
    }

    private static void AddClasses(VisualElement element, string classNames)
    {
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
    }
}

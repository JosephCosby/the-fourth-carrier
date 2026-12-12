using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using UnityEngine;
using UnityEngine.UIElements;

// 専決の割合の編集部品（LimitEditor）の論理と部品の作りを、画面を開かずに値で検査する（RulesSessionCheck と同じ回し方）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod LimitEditorCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/limits/wp6b-check.txt（OK/NG の行と合計）。ボタン・つまみの大きさ・間隔・箱の幅は Rules.uss の値を読んで確かめる。
// 配置の見た目とドラッグは Editor のバッチでは計算されないので、ここでは確かめない（親の撮影）。
public static class LimitEditorCheck
{
    private const string DefaultDir = "scratch/dec097/limits";
    private const string CheckName = "wp6b-check.txt";
    private const int ExpectedItems = 21;

    public static void Run()
    {
        var lines = new List<string>();
        lines.Add(Line("(a)", "つまみの位置と値が往復する（0〜100 の 5 刻み 21 値）・位置を増やすと値は減らない・端で止まる", () =>
        {
            var pcts = Multiples();
            var roundTrip = pcts.All(pct => LimitEditor.PctAtPx(LimitEditor.SliderPxOf(pct)) == pct);
            var samples = Enumerable.Range(0, 961).Select(i => i * 0.25).ToList();
            var valuesRise = samples.Zip(samples.Skip(1), (a, b) => LimitEditor.PctAtPx(a) <= LimitEditor.PctAtPx(b)).All(ok => ok);
            return roundTrip && valuesRise && LimitEditor.PctAtPx(-50) == 0 && LimitEditor.PctAtPx(500) == 100;
        }));
        lines.Add(Line("(a2)", "隣り合う 10% のつまみの間隔が 20px 以上・track の幅が " + LimitEditor.SliderTrackPx + "px", () =>
        {
            var uss = ReadUss();
            return LimitEditor.SliderPxOf(10) - LimitEditor.SliderPxOf(0) >= 20 && Px(Declarations(uss, ".rules__limit-track"), "width") == LimitEditor.SliderTrackPx;
        }));
        lines.Add(Line("(b)", "役職の順を越える値も通る（課長 20 のまま部長を 0 へ）・結果の欄は空", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            part.OnSlide(LimitEditor.Row.Director, 0);
            return ResultText(part.Root).Length == 0 && Same(RulesSession.Draft, 20, 0, 50);
        }));
        lines.Add(Line("(c)", "つまみは 5 刻みへ丸める（執行役員 72 → 70・範囲外 130 → 100）", () =>
        {
            Fresh();
            var a = LimitEditor.SlideDraft(LimitEditor.Row.Executive, 72);
            var mid = Same(RulesSession.Draft, 20, 10, 70);
            var b = LimitEditor.SlideDraft(LimitEditor.Row.Executive, 130);
            return a.Length == 0 && mid && b.Length == 0 && Same(RulesSession.Draft, 20, 10, 100);
        }));
        lines.Add(Line("(d)", "［−］［＋］は 5% の刻み（執行役員 ＋ で 55・− で 45）・部品の配線も同じ刻み", () =>
        {
            Fresh();
            var up = LimitEditor.PressDraft(LimitEditor.Row.Executive, LimitValues.StepPct);
            var upOk = up.Length == 0 && Same(RulesSession.Draft, 20, 10, 55);
            Fresh();
            var down = LimitEditor.PressDraft(LimitEditor.Row.Executive, -LimitValues.StepPct);
            var source = ReadSource();
            var wired = source.Contains("OnPress(row, LimitValues.StepPct)") && source.Contains("OnPress(row, -LimitValues.StepPct)");
            return upOk && down.Length == 0 && Same(RulesSession.Draft, 20, 10, 45) && wired;
        }));
        lines.Add(Line("(e)", "端を越える［＋］（課長 100 で ＋）は拒否・理由は LimitValues の文・案は変わらない", () =>
        {
            Fresh();
            if (!LimitValues.TryCreate(100, 10, 50, out var top, out _) || !RulesSession.TrySetDraft(top, out _)) return false;
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            part.OnPress(LimitEditor.Row.Manager, LimitValues.StepPct);
            return ResultText(part.Root) == "割合は0〜100%です。" && Same(RulesSession.Draft, 100, 10, 50);
        }));
        lines.Add(Line("(f)", "成功のあと結果の欄が空で、つまみが案の値（執行役員 30）の位置にある", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            part.OnSlide(LimitEditor.Row.Executive, 30);
            return ResultText(part.Root).Length == 0 && Same(RulesSession.Draft, 20, 10, 30)
                && Math.Abs(ThumbLeftPx(part.Root, 2) - LimitEditor.SliderPxOf(30)) < 0.01;
        }));
        lines.Add(Line("(g)", "改定後の行に設備単独の限度額（Core の CapexLimit を今期U換算）が出て、0% は「専決なし」", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            var dollars = part.Root.Query<Label>(className: "rules__limit-dollar").ToList().Select(label => label.text).ToList();
            var expected = RulesPresentation.DollarText(Carrier.Core.Governance.ProposalDelegation.CapexLimit(GameRun.ReadWorld, Carrier.Core.Model.OfficerRank.ExecutiveOfficer, 50).Raw / Money.CuPerDollar);
            part.OnSlide(LimitEditor.Row.Executive, 0);
            var none = part.Root.Q(className: "rules__limit-row--2").Q<Label>(className: "rules__limit-dollar").text;
            return dollars.Count == 3 && dollars[2] == expected && none == "専決なし";
        }));
        lines.Add(Line("(h)", "どの操作（押す・つまみ・範囲外・元に戻す）でも RulesSession.Current（Core）は 20/10/0 のまま", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            part.OnPress(LimitEditor.Row.Executive, LimitValues.StepPct);
            part.OnSlide(LimitEditor.Row.Manager, 300);
            part.OnSlide(LimitEditor.Row.Director, 50);
            part.OnRevert();
            LimitEditor.PressDraft(LimitEditor.Row.Manager, -LimitValues.StepPct);
            var g = GameRun.ReadWorld.Governance;
            return Same(RulesSession.Current, 20, 10, 20) && g.DelegationExecutivePct == 20 && g.PendingChiefPct == -1;
        }));
        lines.Add(Line("(i)", "閲覧専用ではつまみ・［−］［＋］・ボタンが出ず、値の字だけ（3 行）", () =>
        {
            Fresh();
            var readOnly = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, false, string.Empty).Root;
            return readOnly.Query<VisualElement>(className: "rules__limit-slider").ToList().Count == 0
                && readOnly.Query<Button>().ToList().Count == 0
                && readOnly.Query<Label>(className: "rules__limit-value").ToList().Count == 3;
        }));
        lines.Add(Line("(j)", "箱の幅 = つまみの中心の動く長さ 240px ＋ つまみ 44px・固定の列と隙間と箱の合計が内側の幅 880px 以下・箱の幅は 200px 以上", () =>
        {
            var uss = ReadUss();
            var slider = Px(Declarations(uss, ".rules__limit-slider"), "width");
            var thumb = Px(Declarations(uss, ".rules__limit-thumb"), "width");
            var track = Px(Declarations(uss, ".rules__limit-track"), "width");
            var rowWidth = Span(uss, "rules__limit-role") + Span(uss, "rules__limit-now") + Span(uss, "rules__limit-arrow")
                + 2 * Span(uss, "rules__limit-step") + Span(uss, "rules__limit-slider") + Span(uss, "rules__limit-value")
                + Span(uss, "rules__limit-dollar") + Span(uss, "rules__limit-tag");
            return slider - thumb == track && track == LimitEditor.SliderTrackPx && rowWidth <= LimitEditor.MinWidthPx
                && slider >= LimitEditor.SliderMinPx;
        }));
        lines.Add(Line("(k)", "「元に戻す」で案が現行（20/10/0）になり、すでに同じなら「すでに現行規程と同じです。」", () =>
        {
            Fresh();
            var reverted = LimitEditor.RevertDraft();
            var afterRevert = Same(RulesSession.Draft, 20, 10, 20);
            var again = LimitEditor.RevertDraft();
            return reverted.Length == 0 && afterRevert && again == "すでに今の決裁規程と同じです。" && Same(RulesSession.Draft, 20, 10, 20);
        }));
        lines.Add(Line("(l)", "「限度を既定案へ」は無い（割合の世界に既定の改定案の根拠が無い）・部品の源に ResetDraftToDefault が無い", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            return part.Root.Query<Button>().ToList().All(button => button.text != "限度を既定案へ") && !ReadSource().Contains("ResetDraftToDefault");
        }));
        lines.Add(Line("(m)", "差分札は編集値と現行値が違う行だけ・作り直さずに Refresh すると札が消える", () =>
        {
            Fresh();
            var part = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty);
            var onlyExecutive = ChangedRows(part.Root).SequenceEqual(new[] { 2 }) && CountTags(part.Root) == 1;
            part.Refresh(RulesSession.Current, RulesSession.Current, string.Empty);
            var cleared = ChangedRows(part.Root).Count == 0 && CountTags(part.Root) == 0;
            var same = LimitEditor.Build(RulesSession.Current, RulesSession.Current, true, string.Empty);
            return onlyExecutive && cleared && ChangedRows(same.Root).Count == 0 && CountTags(same.Root) == 0;
        }));
        lines.Add(Line("(n)", "編集可では ± の 6 個（3 行×2）とアクションの 1 個・閲覧専用では 0 個", () =>
        {
            var editable = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, true, string.Empty).Root;
            var readOnly = LimitEditor.Build(RulesSession.Current, RulesSession.Draft, false, string.Empty).Root;
            var stepsPerRow = new[] { 0, 1, 2 }
                .Select(index => editable.Q(className: "rules__limit-row--" + index)
                    .Query<Button>(className: "rules__limit-step").ToList().Count)
                .ToArray();
            var editableOk = editable.Query<Button>(className: "rules__limit-step").ToList().Count == 6
                && editable.Query<Button>(className: "rules__limit-action").ToList().Count == 1
                && stepsPerRow.All(count => count == 2);
            var readOnlyOk = readOnly.Query<Button>(className: "rules__limit-step").ToList().Count == 0
                && readOnly.Query<Button>(className: "rules__limit-action").ToList().Count == 0;
            return editableOk && readOnlyOk;
        }));
        lines.Add(Line("(o)", "ボタン・つまみの幅と高さが 44px 以上（USS の rules__limit-step・rules__limit-action・rules__limit-thumb）", () =>
        {
            var uss = ReadUss();
            var step = Declarations(uss, ".rules__limit-step");
            var action = Declarations(uss, ".rules__limit-action");
            var revert = Declarations(uss, ".rules__limit-action--revert");
            var thumb = Declarations(uss, ".rules__limit-thumb");
            return Px(step, "width") >= LimitEditor.ButtonMinPx && Px(step, "height") >= LimitEditor.ButtonMinPx
                && Px(action, "height") >= LimitEditor.ButtonMinPx
                && Px(revert, "width") >= LimitEditor.ButtonMinPx
                && Px(thumb, "width") >= LimitEditor.ButtonMinPx && Px(thumb, "height") >= LimitEditor.ButtonMinPx;
        }));
        lines.Add(Line("(p)", "ボタンと箱の間隔が 8px 以上（［−］と箱・箱と［＋］・［＋］と改定後の値・限度額の字）", () =>
        {
            var uss = ReadUss();
            var gaps = new[]
            {
                PxOrZero(Declarations(uss, ".rules__limit-step"), "margin-left"),
                PxOrZero(Declarations(uss, ".rules__limit-slider"), "margin-left"),
                PxOrZero(Declarations(uss, ".rules__limit-value"), "margin-left"),
                PxOrZero(Declarations(uss, ".rules__limit-dollar"), "margin-left")
            };
            return gaps.All(gap => gap >= LimitEditor.ButtonGapPx);
        }));
        lines.Add(Line("(q)", "部品の USS は文字 12px 以上・セレクタに + と ~ を使わない・LimitEditor.cs の .style への書き込みはつまみの left だけ", () =>
        {
            var uss = ReadUss();
            var rules = Regex.Matches(uss, @"([^{}]+)\{([^}]*)\}").Cast<Match>()
                .Where(rule => rule.Groups[1].Value.Contains(".rules__limit")).ToList();
            var fontOk = rules.All(rule => Regex.Matches(rule.Groups[2].Value, @"(?<![\w-])font-size\s*:\s*(\d+)px")
                .Cast<Match>().All(size => int.Parse(size.Groups[1].Value) >= 12));
            var selectorsOk = rules.All(rule => !rule.Groups[1].Value.Contains("+") && !rule.Groups[1].Value.Contains("~"));
            var styleWrites = Regex.Matches(ReadSource(), @"\.style\.(\w+)").Cast<Match>().Select(m => m.Groups[1].Value).ToList();
            return rules.Count > 0 && fontOk && selectorsOk && styleWrites.All(name => name == "left");
        }));
        lines.Add(Line("(r1)", "割合の編集の面を開いている間の社長の一言は「数字を決めたら、右上の×で戻る。」", () =>
            RulesView.PresidentLineFor(true, true) == "数字を決めたら、右上の×で戻る。"));
        lines.Add(Line("(r2)", "ほかの詳細の面を開いている間の社長の一言は「読み終えたら、右上の×で戻る。」のまま", () =>
            RulesView.PresidentLineFor(false, true) == "読み終えたら、右上の×で戻る。"));
        lines.Add(Line("(r3)", "面を閉じた後（開いている面が無い）の社長の一言は通常の文", () =>
            RulesView.PresidentLineFor(false, false) == "比べたら「← 取締役会」で投票しよう。"));

        if (lines.Count != ExpectedItems) throw new InvalidOperationException("検査の件数が " + lines.Count + "（" + ExpectedItems + " のはず）");
        var passed = lines.FindAll(line => line.StartsWith("OK ", StringComparison.Ordinal)).Count;
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");

        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var checkPath = Path.Combine(dir, CheckName);
        File.WriteAllText(checkPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("LimitEditorCheck: " + passed + " / " + ExpectedItems + " OK を書いた: " + checkPath);
    }

    // 新しいゲームを始め、下書きを改定案（執行役員だけ 0 → 50%）にする
    private static void Fresh()
    {
        GameRun.ResetAll();
        GameRun.StartNew(950301L);
        if (!RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out var reason)) throw new InvalidOperationException("下書きを改定案にできない: " + reason);
    }

    private static string Line(string item, string text, Func<bool> test)
    {
        try
        {
            return (test() ? "OK " : "NG ") + item + " " + text;
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }

    private static bool Same(LimitValues values, int chief, int director, int executive) =>
        values.ChiefPct == chief && values.DirectorPct == director && values.ExecutivePct == executive;

    private static List<int> Multiples()
    {
        var pcts = new List<int>();
        for (var pct = LimitValues.MinPct; pct <= LimitValues.MaxPct; pct += LimitValues.StepPct) pcts.Add(pct);
        return pcts;
    }

    private static string ResultText(VisualElement root) => root.Q<Label>(className: "rules__limit-result")?.text ?? string.Empty;

    // つまみの左端の位置（style.left・px）。行 index（0 課長・1 部長・2 執行役員）のつまみ
    private static double ThumbLeftPx(VisualElement root, int index) =>
        root.Q(className: "rules__limit-row--" + index).Q(className: "rules__limit-thumb").style.left.value.value;

    // 差分の札（rules__limit-tag--on）を持つ行の番号（0・1・2）
    private static List<int> ChangedRows(VisualElement root)
    {
        var rows = new List<int>();
        for (var index = 0; index < 3; index++)
        {
            var row = root.Q(className: "rules__limit-row--" + index);
            if (row != null && row.Query<Label>(className: "rules__limit-tag--on").ToList().Count > 0) rows.Add(index);
        }
        return rows;
    }

    private static int CountTags(VisualElement root) => root.Query<Label>(className: "rules__limit-tag--on").ToList().Count;

    private static string ReadUss()
    {
        var path = Path.Combine(Application.dataPath, "UI/Rules/Resources/Rules/Rules.uss");
        return Regex.Replace(File.ReadAllText(path, Encoding.UTF8), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
    }

    private static string ReadSource() =>
        File.ReadAllText(Path.Combine(Application.dataPath, "UI/Rules/LimitEditor.cs"), Encoding.UTF8);

    // セレクタの一覧（カンマ区切り）に selector があるすべての規則の宣言を連ねて返す
    private static string Declarations(string uss, string selector)
    {
        var text = new StringBuilder();
        foreach (Match rule in Regex.Matches(uss, @"([^{}]+)\{([^}]*)\}"))
        {
            var selectors = rule.Groups[1].Value.Split(',').Select(part => part.Trim());
            if (selectors.Contains(selector)) text.Append(rule.Groups[2].Value).Append('\n');
        }
        return text.ToString();
    }

    private static int Px(string declarations, string property)
    {
        var match = Regex.Match(declarations, @"(?<![\w-])" + Regex.Escape(property) + @"\s*:\s*(\d+)px");
        if (!match.Success) throw new InvalidOperationException("USS に " + property + "（px）が無い");
        return int.Parse(match.Groups[1].Value);
    }

    private static int PxOrZero(string declarations, string property)
    {
        var match = Regex.Match(declarations, @"(?<![\w-])" + Regex.Escape(property) + @"\s*:\s*(\d+)px");
        return match.Success ? int.Parse(match.Groups[1].Value) : 0;
    }

    // 箱の横の占める幅（左の余白＋幅）。行の中で固定の幅として数える
    private static int Span(string uss, string className)
    {
        var declarations = Declarations(uss, "." + className);
        return PxOrZero(declarations, "margin-left") + Px(declarations, "width");
    }

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }
}

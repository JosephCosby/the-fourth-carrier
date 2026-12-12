using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

// 比べる画面の「割合を変える ›」と「案」の行・表、議題 02 の文（概要・発言）と採決を、画面を組んで値で検査する（RulesSessionCheck・LimitEditorCheck と同じ回し方）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod RulesBoardFlowCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/limits/wp6c-check.txt（OK/NG の行と合計）。
// ボタンの高さは Rules.uss の値を読んで確かめる。配置の見た目は Editor のバッチでは計算されないので親の撮影で確かめる。
public static class RulesBoardFlowCheck
{
    private const string DefaultDir = "scratch/dec097/limits";
    private const string CheckName = "wp6c-check.txt";
    private const string DraftLineDefault = "案　課長20%・部長10%・執行役員50%";
    private const string LimitButtonText = "割合を変える ›";
    private const int ExpectedItems = 17;
    private const string DoneText = "提出済み";

    public static void Run()
    {
        var lines = new List<string>();
        lines.Add(Line("(a)", "新規ゲームの下書きは現行と同じ（議題 02 に改定の行が出ない）。執行役員を 50% にすると概要に PL 裁定の 1 行・社長の発言に変える役職の行が出る", () =>
        {
            Start();
            var noChange = !BoardAgendaRows().Exists(row => row.Contains("専決改定："));
            Fresh();
            var rows = BoardAgendaRows();
            return noChange
                && rows.Contains("summary " + AgendaRow(OfficerRank.ExecutiveOfficer, 20, 50) + " | True")
                && rows.Contains("detail 朝倉 透 2 | 執行役員の割合を20%から50%に改めます。")
                && !rows.Exists(row => row.Contains("見本"));
        }));
        lines.Add(Line("(b)", "課長も 50% にすると、概要と発言に課長・執行役員の順で 2 行ずつ出て、部長の行は出ない", () =>
        {
            Fresh();
            var set = SetDraft(50, 10, 50);
            var rows = BoardAgendaRows();
            var summary = rows.Where(row => row.StartsWith("summary 専決改定：", StringComparison.Ordinal)).ToList();
            return set && summary.Count == 2 && summary[0].Contains("課長 20% → 50%") && summary[1].Contains("執行役員 20% → 50%")
                && rows.Contains("detail 朝倉 透 2 | 課長の割合を20%から50%に改めます。")
                && rows.Contains("detail 朝倉 透 3 | 執行役員の割合を20%から50%に改めます。")
                && !rows.Exists(row => row.Contains("部長 10%"));
        }));
        lines.Add(Line("(e)", "比べる画面の「案」の行が Draft の割合で作られ（「" + DraftLineDefault + "」）、更新で変わる", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, true);
            var first = DraftLine(view);
            SetDraft(20, 10, 80);
            Invoke(view, "RefreshBoardDraftLine");
            return first == DraftLineDefault && DraftLine(view) == "案　課長20%・部長10%・執行役員80%";
        }));
        lines.Add(Line("(f)", "「" + LimitButtonText + "」のボタンの高さが 34px 以上で、押せる物の組（rules__button と rules__picker-return）が既存の戻るボタンと同じ", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, true);
            var button = view.Root.Q<Button>(className: "rules__cmp-limit-open");
            if (button == null) return false;
            var height = Px(Declarations(ReadUss(), ".rules__cmp-limit-open"), "height");
            return button.text == LimitButtonText && height >= 34
                && button.ClassListContains("rules__button") && button.ClassListContains("rules__picker-return");
        }));
        lines.Add(Line("(g)", "面を閉じて開き直しても Draft が残る（RulesSession を直接見る）", () =>
        {
            Fresh();
            var set = SetDraft(70, 10, 30);
            var reopened = new RulesView(() => { }, true);
            return set && reopened.Root != null && RulesSession.Draft.ChiefPct == 70 && RulesSession.Draft.ExecutivePct == 30;
        }));
        lines.Add(Line("(h)", "RulesView の fromBoard=false（情報・統計）の画面に「" + LimitButtonText + "」が出ない", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, false);
            return view.Root.Query<Button>(className: "rules__cmp-limit-open").ToList().Count == 0
                && view.Root.Query<Button>().ToList().TrueForAll(button => button.text != LimitButtonText);
        }));
        lines.Add(Line("(i)", "拒否の操作（課長 100% で ＋）のあと、作り直した面の結果の欄が LimitValues の理由の文と一致し、案は変わらない。成功のあとは結果の欄が空", () =>
        {
            Fresh();
            var host = new VisualElement();
            if (!SetDraft(100, 10, 50)) return false;
            LimitEditor.Mount(host, true);
            LimitEditor.Operate(host, true, () => LimitEditor.PressDraft(LimitEditor.Row.Manager, LimitValues.StepPct));
            var refused = ResultText(host);
            var unchanged = Same(RulesSession.Draft, 100, 10, 50);
            LimitEditor.Operate(host, true, () => LimitEditor.PressDraft(LimitEditor.Row.Manager, -LimitValues.StepPct));
            return refused == "割合は0〜100%です。" && unchanged && ResultText(host).Length == 0 && Same(RulesSession.Draft, 100 - LimitValues.StepPct, 10, 50);
        }));
        lines.Add(Line("(j)", "取締役の信任が高いとき RecordPassToRules（採決）は null を返して可決し、Core に発効待ち（Submitted＝Draft）を置く・施行中は不変・History は「提出」「可決（第2版・翌四半期から発効）」", () =>
        {
            Fresh();
            SetTrust(FiscalPlanParams.TrustAgainst + 10);
            var current = RulesSession.Current;
            var reason = InvokeBoardStatic("RecordPassToRules");
            return reason == null
                && RulesSession.Submitted.HasValue && RulesSession.Submitted.Value.Equals(RulesSession.Draft)
                && RulesSession.PendingEffective.HasValue && RulesSession.PendingEffective.Value.Equals(RulesSession.Submitted.Value)
                && RulesSession.Current.Equals(current) && GameRun.ReadWorld.Governance.PendingExecutivePct == 50
                && SameRows(RulesSession.History.ToList(), new[] { "提出", "可決（第2版・翌四半期から発効）" })
                && !TrySetDraftReason(100, 100, 80, out var edit) && edit == "可決済みです。翌四半期の開始を待ってください。";
        }));
        lines.Add(Line("(k)", "信任が反対の線以下のとき採決は否決（社長 1 票だけ）・発効待ちを置かず、案は残り、すぐ直せる・History は「提出」「否決」", () =>
        {
            Fresh();
            SetTrust(FiscalPlanParams.TrustAgainst);
            var tally = BoardVote.TallyRuleRevision(GameRun.ReadWorld);
            var reason = InvokeBoardStatic("RecordPassToRules");
            return reason == null && tally.Yes == 1 && !tally.Passed
                && !RulesSession.Submitted.HasValue && !RulesSession.PendingEffective.HasValue && GameRun.ReadWorld.Governance.PendingExecutivePct == -1
                && Same(RulesSession.Draft, 20, 10, 50) && SameRows(RulesSession.History.ToList(), new[] { "提出", "否決" })
                && TrySetDraftReason(100, 100, 80, out _);
        }));
        lines.Add(Line("(l)", "RecordDeferToRules が null を返し、提出だけが入る（Submitted＝Draft・発効待ちが空・Current 不変・History が「提出」の 1 行）。続けて TrySetDraft が「取締役会へ提出済みです。」で断られる", () =>
        {
            Fresh();
            var current = RulesSession.Current;
            var reason = InvokeBoardStatic("RecordDeferToRules");
            var submitted = reason == null
                && RulesSession.Submitted.HasValue && RulesSession.Submitted.Value.Equals(RulesSession.Draft)
                && !RulesSession.PendingEffective.HasValue
                && RulesSession.Current.Equals(current)
                && SameRows(RulesSession.History.ToList(), new[] { "提出" });
            var refused = !TrySetDraftReason(100, 100, 80, out var editReason) && editReason == "取締役会へ提出済みです。";
            return submitted && refused;
        }));
        lines.Add(Line("(m)", "Draft を Current と同じ値にすると、RecordPassToRules と RecordDeferToRules の両方が「変更がありません」を返し、Submitted も History も変わらない", () =>
        {
            Fresh();
            var set = RulesSession.TrySetDraft(RulesSession.Current, out _);
            var pass = InvokeBoardStatic("RecordPassToRules");
            var defer = InvokeBoardStatic("RecordDeferToRules");
            return set && pass == "変更がありません" && defer == "変更がありません"
                && !RulesSession.Submitted.HasValue && RulesSession.History.Count == 0;
        }));
        lines.Add(Line("(n)", "提出前の比べる画面には「" + LimitButtonText + "」のボタンがあり「提出済み」が無い。Submit の後に作り直した比べる画面にはボタンが無く、「提出済み」の字があり、その字は Button でなく押せない（PickingMode.Ignore）", () =>
        {
            Fresh();
            var before = new RulesView(() => { }, true);
            var beforeOk = before.Root.Query<Button>(className: "rules__cmp-limit-open").ToList().Count == 1 && !HasLabel(before, DoneText);
            RulesSession.Submit(out _);
            var after = new RulesView(() => { }, true);
            var done = after.Root.Query<Label>().Where(label => label.text == DoneText).ToList();
            var afterOk = after.Root.Query<Button>(className: "rules__cmp-limit-open").ToList().Count == 0
                && !after.Root.Query<Button>().ToList().Exists(button => button.text == DoneText)
                && done.Count == 1 && done[0].pickingMode == PickingMode.Ignore;
            return beforeOk && afterOk;
        }));
        lines.Add(Line("(o)", "比べる画面の表は役職ごとに 今・改定後の割合と設備単独の限度額（Core）を出し、変えた行だけに「変更」の札・見本の件数と日数（20件・24日など）は無い", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, true);
            var texts = view.Root.Query<Label>().ToList().Select(label => label.text).ToList();
            var expected = "設備単独 " + RulesPresentation.DollarText(ProposalDelegation.CapexLimit(GameRun.ReadWorld, OfficerRank.ExecutiveOfficer, 50).Raw / Money.CuPerDollar) + "まで";
            var now = "設備単独 " + RulesPresentation.DollarText(ProposalDelegation.CapexLimit(GameRun.ReadWorld, OfficerRank.ExecutiveOfficer, ProposalDelegation.InitialExecutivePct).Raw / Money.CuPerDollar) + "まで";
            return texts.Contains("今（第1版）") && texts.Contains("改定後（案）") && texts.Contains(expected) && texts.Contains(now) && texts.Count(text => text == "専決なし") == 0
                && texts.Count(text => text == "変更") == 1
                && !new[] { "20件", "14件", "24日", "18日" }.Any(texts.Contains) && !texts.Exists(text => text.Contains("見本"));
        }));
        lines.Add(Line("(q)", "面を閉じる経路: OpenLimitEditor の後に Draft を変えて CloseDetail を反射で呼ぶと「案」の行が新しい値になる（WP6b2 のレビュー P2-3・P2-4）", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, true);
            Invoke(view, "OpenLimitEditor");
            var set = SetDraft(20, 10, 80);
            Invoke(view, "CloseDetail");
            return set && DraftLine(view) == "案　課長20%・部長10%・執行役員80%";
        }));
        lines.Add(Line("(r)", "情報から開く表の欄は Core の限度額（設備×課長＝KindLimit・料金×課長＝不可・執行役員＝今の割合の KindLimit・上場は社長留保）", () =>
        {
            Fresh();
            var view = new RulesView(() => { }, false);
            var cells = view.Root.Query<Label>(className: "rules__cell").ToList().Select(label => label.text).ToList();
            var capexChief = RulesPresentation.DollarText(ProposalDelegation.KindLimit(GameRun.ReadWorld, DelegationKind.Capex, OfficerRank.SectionChief, ProposalDelegation.InitialChiefPct).Raw / Money.CuPerDollar);
            var locks = view.Root.Query<Label>(className: "rules__lock-label").ToList().Count(label => label.text == "社長留保");
            return cells.Count == 4 * 4 + 1 && cells[0] == capexChief && cells[8] == "不可" && cells[2] == RulesPresentation.DollarText(ProposalDelegation.KindLimit(GameRun.ReadWorld, DelegationKind.Capex, OfficerRank.ExecutiveOfficer, ProposalDelegation.InitialExecutivePct).Raw / Money.CuPerDollar) && locks == 3;
        }));
        lines.Add(Line("(s)", "取締役会で否決した後に案を現行へ戻すと議題 02 が消え、閉じた数＝総数で次の期へ進む主ボタンが出る（行き止まりにならない）", () =>
        {
            Fresh();
            if (!HqProposalView.TryClosePeriod()) return false;
            // 期を閉じると年度の判定で信任が動くので、閉じた後の世界（取締役会が読む）で下げる
            SetTrust(FiscalPlanParams.TrustAgainst);
            var type = typeof(BoardView);
            var board = new BoardView(() => { });
            new VisualElement().Add(board.Root);
            Call(board, "RefreshAll");
            // 紙をめくる動きは batch では終わらないので、報告済み・議題 02 を選んだ状態を値で置いてから投票の口を呼ぶ（GameRunCheck の z14 と同じ）
            Set(board, "_reportRecorded", true);
            Set(board, "_selected", Enum.Parse(type.GetNestedType("BoardItem", BindingFlags.NonPublic), "Revision"));
            Set(board, "_documentTurning", false);
            Call(board, "PassRevision");
            var rejected = type.GetField("_decision", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board).ToString() == "Rejected";
            var reverted = RulesSession.TrySetDraft(RulesSession.Current, out _);
            Call(board, "RefreshAll");
            var closed = (int)Call(board, "ClosedCount");
            var total = (int)Call(board, "TotalAgendaCount");
            return rejected && reverted && !BoardMainInput.Shared.RevisionRequired && closed == total && BoardView.NextButtonWord(closed, total, false) != null;
        }));
        lines.Add(Line("(p)", "既存の項目が前後で OK のまま（RulesSessionCheck は合計 15 件中 15 件 OK・LimitEditorCheck は合計 21 件中 21 件 OK）", () =>
            CheckTotalIs(RulesSessionCheck.Run, "wp6a-check.txt", 15) && CheckTotalIs(LimitEditorCheck.Run, "wp6b-check.txt", 21)));

        if (lines.Count != ExpectedItems) throw new InvalidOperationException("検査の件数が " + lines.Count + "（" + ExpectedItems + " のはず）");
        var passed = lines.FindAll(line => line.StartsWith("OK ", StringComparison.Ordinal)).Count;
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");

        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var checkPath = Path.Combine(dir, CheckName);
        File.WriteAllText(checkPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("RulesBoardFlowCheck: " + passed + " / " + ExpectedItems + " OK を書いた: " + checkPath);
    }

    private static List<string> _lastRows;

    private static string Line(string item, string text, Func<bool> test)
    {
        try
        {
            _lastRows = null;
            if (test()) return "OK " + item + " " + text;
            // NG の理由を読めるように、最後に読んだ議題の行を添える
            var rows = _lastRows == null ? string.Empty : string.Join(" / ", _lastRows);
            return "NG " + item + " " + text + (rows.Length == 0 ? string.Empty : "（読んだ行: " + (rows.Length > 900 ? rows.Substring(0, 900) + "…" : rows) + "）");
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }

    private static void Start()
    {
        GameRun.ResetAll();
        GameRun.StartNew(950301L);
    }

    // 新しいゲームを始め、下書きを改定案（執行役員だけ 0 → 50%）にする
    private static void Fresh()
    {
        Start();
        if (!RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out var reason)) throw new InvalidOperationException("下書きを改定案にできない: " + reason);
    }

    private static void Set(BoardView board, string name, object value)
    {
        var field = typeof(BoardView).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance);
        field.SetValue(board, field.FieldType == typeof(MotionFlag) && value is bool flag ? (MotionFlag)flag : value);
    }

    private static object Call(BoardView board, string name, params object[] args)
    {
        var method = typeof(BoardView).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
        if (method == null) throw new MissingMethodException("BoardView." + name + " が無い");
        return method.Invoke(board, args.Length == 0 ? null : args);
    }

    // 取締役 4 人の信任を同じ値にする（採決の可否を決めて見るため）
    private static void SetTrust(int value)
    {
        var plan = GameRun.ReadWorld.FiscalPlan;
        plan.PlanInitialized = true;
        for (var d = 0; d < FiscalPlanState.Directors; d++) plan.DirectorTrust[d] = Fx.FromInt(value);
    }

    private static string AgendaRow(OfficerRank rank, int from, int to) =>
        RulesPresentation.BuildBoardAgenda(RulesSession.Current, Values(rank, to)).Single();

    private static LimitValues Values(OfficerRank rank, int pct)
    {
        RulesSession.Current.TryWith(rank, pct, out var v, out _);
        return v;
    }

    private static bool SetDraft(int chief, int director, int executive) =>
        LimitValues.TryCreate(chief, director, executive, out var next, out _) && RulesSession.TrySetDraft(next, out _);

    private static bool Same(LimitValues values, int chief, int director, int executive) =>
        values.ChiefPct == chief && values.DirectorPct == director && values.ExecutivePct == executive;

    private static bool SameRows(List<string> rows, string[] expected)
    {
        if (rows.Count != expected.Length) return false;
        for (var i = 0; i < rows.Count; i++)
            if (rows[i] != expected[i]) return false;
        return true;
    }

    private static string DraftLine(RulesView view) =>
        view.Root.Q<Label>(className: "rules__cmp-draft")?.text ?? string.Empty;

    private static string ResultText(VisualElement host) =>
        host.Q<Label>(className: "rules__limit-result")?.text ?? string.Empty;

    private static void Invoke(RulesView view, string name)
    {
        var method = typeof(RulesView).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance);
        if (method == null) throw new MissingMethodException("RulesView." + name + " が無い");
        method.Invoke(view, null);
    }

    private static bool HasLabel(RulesView view, string text) =>
        view.Root.Query<Label>().Where(label => label.text == text).ToList().Count > 0;

    // 案の値を作って TrySetDraft に渡し、断られたときは RulesSession が返した理由の文を受け取る
    private static bool TrySetDraftReason(int chief, int director, int executive, out string reason)
    {
        if (!LimitValues.TryCreate(chief, director, executive, out var next, out reason)) return false;
        return RulesSession.TrySetDraft(next, out reason);
    }

    // BoardView の受け口（RecordPassToRules・RecordDeferToRules）は internal のため、Assembly-CSharp-Editor からは反射で呼ぶ
    private static string InvokeBoardStatic(string name)
    {
        var method = typeof(BoardView).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Static);
        if (method == null) throw new MissingMethodException("BoardView." + name + " が無い");
        return (string)method.Invoke(null, null);
    }

    // 別の検査（RulesSessionCheck・LimitEditorCheck）を走らせ、その出力の合計行が件数どおり全部 OK かを見る
    private static bool CheckTotalIs(Action run, string fileName, int expected)
    {
        run();
        var text = File.ReadAllText(Path.Combine(OutputDir(), fileName), new UTF8Encoding(false));
        var match = Regex.Match(text, @"合計 (\d+) 件中 (\d+) 件 OK\s*$");
        return match.Success && int.Parse(match.Groups[1].Value) == expected && int.Parse(match.Groups[2].Value) == expected;
    }

    // 議題 02 の表示（RulesSessionCheck.CaptureBoard と同じ形）。BoardView の非公開の経路は反射で通す
    private static List<string> BoardAgendaRows()
    {
        var board = typeof(BoardView);
        var itemType = board.GetNestedType("BoardItem", BindingFlags.NonPublic);
        var pageType = board.GetNestedType("BoardPage", BindingFlags.NonPublic);
        var pageLines = board.GetMethod("PageLines", BindingFlags.NonPublic | BindingFlags.Static);
        var directorsField = board.GetField("Directors", BindingFlags.NonPublic | BindingFlags.Static);
        var detailOf = board.GetMethod("RevisionDetailOf", BindingFlags.NonPublic | BindingFlags.Static);
        if (itemType == null || pageType == null || pageLines == null || directorsField == null || detailOf == null)
            throw new MissingMemberException("BoardView の名前が変わった。RulesBoardFlowCheck を直す");

        var rows = new List<string>();
        var summary = (Array)pageLines.Invoke(null, new[] { Enum.Parse(itemType, "Revision"), Enum.Parse(pageType, "Summary") });
        foreach (var row in summary)
        {
            var type = row.GetType();
            rows.Add("summary " + type.GetField("Item1").GetValue(row) + " | " + type.GetField("Item2").GetValue(row));
        }
        foreach (var director in (Array)directorsField.GetValue(null))
        {
            var type = director.GetType();
            var name = PersonRoster.NameOf((string)type.GetField("Portrait").GetValue(director));
            var detail = (string[])detailOf.Invoke(null, new[] { director });
            for (var i = 0; i < detail.Length; i++) rows.Add("detail " + name + " " + i + " | " + detail[i]);
        }
        _lastRows = rows;
        return rows;
    }

    private static string ReadUss()
    {
        var path = Path.Combine(Application.dataPath, "UI/Rules/Resources/Rules/Rules.uss");
        return Regex.Replace(File.ReadAllText(path, Encoding.UTF8), @"/\*.*?\*/", string.Empty, RegexOptions.Singleline);
    }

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

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }
}

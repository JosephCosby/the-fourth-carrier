using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using Carrier.Core.Governance;
using Carrier.Core.Politics;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    // Kind 15（資金繰りの防衛）の流れを通す。承認 → 閉期の前に Core の採決で可決 → 同じ閉期で実行 → 取締役会では可決の記録として出る（判断 20261205-9e72ba8d の 1）
    private static bool CheckBoardWaiting()
    {
        string firstWhy = null;
        for (var seed = 1L; seed <= BoardSeedSearch; seed++)
        {
            if (!StartShortOfCash(seed))
            {
                if (firstWhy == null) firstWhy = _why;
                continue;
            }

            int? kind15Id = null;
            foreach (var row in ProposalBridge.Build())
            {
                var state = GameRun.World.Governance.Proposals.Find(x => x.Id == row.CoreId);
                if (state != null && state.Kind == ProposalKind.LiquidityDefense)
                {
                    kind15Id = row.CoreId;
                    break;
                }
            }

            if (kind15Id == null)
            {
                if (firstWhy == null)
                    firstWhy = "シード " + seed + "・閉じた次の期に資金繰りの防衛（Kind 15）が出ない（" + _shortNote
                        + "・稟議の種類 " + string.Join(",", GameRun.World.Governance.Proposals.ConvertAll(p => (int)p.Kind)) + "）";
                continue;
            }

            if (RunBoardCase(seed, kind15Id.Value))
            {
                Debug.Log("GameRunCheck: (l) が通ったシード " + seed + "・" + _shortNote + "・" + _approveNote);
                GameRun.ResetAll();
                return true;
            }
            if (firstWhy == null) firstWhy = _why;
        }

        GameRun.ResetAll();
        return Fail("シード 1〜" + BoardSeedSearch + " のどれも取締役会の流れを通らなかった（最初の理由: " + firstWhy + "）");
    }

    // 資金繰りの世界を閉じた次の期の Kind 15 を承認して閉じ、同じ閉期で実行され、取締役会の議事に可決の記録として出ることを確かめる
    private static bool RunBoardCase(long seed, int id)
    {
        if (!StartShortOfCash(seed)) return Fail(_why);
        var rows = ProposalBridge.Build();
        var target = rows.Find(x => x.CoreId == id);
        if (target == null) return Fail("シード " + seed + ": 案件の id " + id + " が次の期の稟議に無い");
        if (!ProposalBridge.Decide(target, HqProposalView.Decision.Approve, out var why))
            return Fail("シード " + seed + ": Kind 15 の承認（案件 " + target.Number + "・id " + id + "）が拒否: " + why);
        if (GameRun.World.Governance.DecisionStates.FindIndex(x => x.ProposalId == id && x.Kind == ProposalDecisionKind.WaitingBoard) < 0)
            return Fail("シード " + seed + ": 承認の後に取締役会待ち（WaitingBoard）の決定が無い（案件 id " + id + "・Kind 15 が取締役会の対象でない）");
        if (!HqProposalView.TryClosePeriod())
            return Fail("シード " + seed + ": 承認の後に閉じられない（案件 " + target.Number + "・期の状態 " + GameRun.Phase + "）");
        var closed = GameRun.PendingWorld.Governance.Proposals.Find(x => x.Id == id);
        if (closed == null) return Fail("シード " + seed + ": 閉じた後に案件 id " + id + " が無い");
        if (closed.Status != ProposalStatus.Executed)
            return Fail("シード " + seed + ": 承認した期の閉じの後の状態が " + closed.Status + "（想定 Executed・同じ期に実行）・理由コード " + closed.ReturnReasonCardId);
        var record = GameRun.BoardRecords.Find(x => x.Id == id);
        if (!record.Resolved || !record.Passed) return Fail("シード " + seed + ": 閉じる前の採決の記録に案件 id " + id + " の可決が無い");
        var item = ProposalBridge.BoardWaitingItems().Find(x => x.Id == id);
        if (!item.Resolved || !item.Passed) return Fail("シード " + seed + ": 取締役会の議事に案件 id " + id + " が可決の記録として出ない");
        if (!ProposalBridge.ResolveBoardItem(id, out var passed, out var yes, out _, out var reason) || !passed)
            return Fail("シード " + seed + ": 取締役会で採決の記録を読めない（" + reason + "）");
        var shownExecuted = false;
        foreach (var r in GameRun.ProposalResults)
            if (r.Id == id && r.Judgment == "承認" && r.Execution == "実行された") shownExecuted = true;
        if (!shownExecuted)
            return Fail("シード " + seed + ": 承認した期の新聞の行に案件 id " + id + "（承認・実行された）が出ない");
        _approveNote = "承認した期の閉じで " + closed.Status + "・賛成 " + yes + "・新聞に実行された行あり";
        return true;
    }

    private static bool CheckBoardTidy()
    {
        var type = typeof(BoardView);
        var itemType = BoardNestedType(type, "BoardItem");
        var pageType = BoardNestedType(type, "BoardPage");
        var decisionType = BoardNestedType(type, "BoardDecision");
        var pagesMethod = type.GetMethod("Pages", BindingFlags.NonPublic | BindingFlags.Static, null, new[] { itemType }, null)
            ?? throw new MissingMemberException("BoardView.Pages(BoardItem) が無い（GameRunCheck の (z14) を直す）");
        var selectedField = type.GetField("_selected", BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new MissingMemberException("BoardView._selected が無い（GameRunCheck の (z14) を直す）");
        var revisionProperty = type.GetProperty("RevisionRequired", BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new MissingMemberException("BoardView.RevisionRequired が無い（GameRunCheck の (z14) を直す）");
        var forbidden = new[] { "決議待ち", "件の議事を閉じました", "残る議事は" };
        var checkedBoards = 0;
        var closedBoards = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
            TermDecide();
            if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + "・期 1 を閉じられない（期の状態 " + GameRun.Phase + "）");

            var board = new BoardView(() => { });
            BoardMethod(type, "RefreshAll").Invoke(board, null);
            if (!ViewTexts(board.Root).Contains("未記録")) return Fail("シード " + seed + "・記録の前の議題の札に「未記録」が出ない");

            SetBoardMember(board, type, "_reportRecorded", true);
            BoardMethod(type, "RefreshAll").Invoke(board, null);
            if (!ViewTexts(board.Root).Contains("記録済み")) return Fail("シード " + seed + "・記録の欄を置いた後の議題の札に「記録済み」が出ない");

            foreach (var decided in new[] { false, true })
            {
                if (decided)
                {
                    // 議事を全部閉じた板は、取締役会待ちを窓口で閉じて作る（議案が残る期は閉じた板にならない）
                    SetBoardMember(board, type, "_decision", Enum.Parse(decisionType, "Passed"));
                    var decideWaiting = BoardMethod(type, "VoteWaiting");
                    foreach (var id in ProposalBridge.BoardWaitingItems().ConvertAll(item => item.Id)) decideWaiting.Invoke(board, new object[] { id });
                    BoardMethod(type, "RefreshAll").Invoke(board, null);
                    var motionOpen = AppHeader.Plan is { MotionPending: true };
                    var closedNow = (int)BoardMethod(type, "ClosedCount").Invoke(board, null);
                    var totalNow = (int)BoardMethod(type, "TotalAgendaCount").Invoke(board, null);
                    if (!motionOpen)
                    {
                        if (closedNow != totalNow) return Fail("シード " + seed + "・取締役会待ちを閉じた後も議事が閉じていない（" + closedNow + "/" + totalNow + "）");
                        closedBoards++;
                    }
                }

                SetBoardMember(board, type, "_detailOpen", true);
                // 議題 02（改定議案）は改定が要る期だけ出るので、出る期は議題 02 を選んでも見る
                var items = (bool)revisionProperty.GetValue(null) ? new[] { "Report", "Revision" } : new[] { "Report" };
                foreach (var item in items)
                {
                    SetBoardMember(board, type, "_selected", Enum.Parse(itemType, item));
                    foreach (var page in new[] { "Record", "Summary" })
                    {
                        SetBoardMember(board, type, "_page", Enum.Parse(pageType, page));
                        BoardMethod(type, "RefreshAll").Invoke(board, null);
                        var texts = ViewTexts(board.Root);
                        var word = Array.Find(forbidden, candidate => texts.Exists(text => text.Contains(candidate)));
                        if (word != null) return Fail("シード " + seed + "・" + (decided ? "議事が全部閉じた" : "記録の後の") + "・議題 " + item + "・" + page + " の板に「" + word + "」が出ている");
                        if (page != "Summary") continue;
                        var pages = (Array)pagesMethod.Invoke(null, new[] { selectedField.GetValue(board) });
                        var expected = new List<string>();
                        for (var number = 1; number <= pages.Length; number++) expected.Add(number.ToString(System.Globalization.CultureInfo.InvariantCulture));
                        var tabs = board.Root.Query<Button>(className: "board__stage-tab").ToList().ConvertAll(button => button.text);
                        if (!tabs.SequenceEqual(expected)) return Fail("シード " + seed + "・頁の番号札が「" + string.Join("・", tabs) + "」（想定 1〜" + pages.Length + "）");
                    }
                }
                checkedBoards++;
            }
        }

        GameRun.ResetAll();
        if (closedBoards == 0) return Fail("閉じた板が 1 件も無い（取締役会待ちを閉じた後の検査が届いていない）");
        _note = "期 1 を閉じた板 " + checkedBoards + " 回（シード " + TermSeeds + " 件）で、札は未記録→記録済み・議題 01 と議題 02（改定議案のある期）の頁で禁止の字は出ず、頁の番号札は 1〜N・議案のない期で取締役会待ちを閉じた板は " + closedBoards + " 回閉じた状態";
        return true;
    }

    // (z15) 期の切り替えの演出（段 E）。幕の 2 行は PeriodTransition の純関数、主ボタンの字は BoardView.NextLabel（板の NextWord と (z5) が読む同じ式）
    private static bool CheckPeriodTransitionText()
    {
        for (var period = 1; period <= 15; period++)
        {
            var parts = PeriodTransition.Parts(period);
            if (parts.ClosedQuarter < 1 || parts.ClosedQuarter > 4 || parts.NextQuarter < 1 || parts.NextQuarter > 4 || parts.ClosedYear < 7 || parts.NextYear < parts.ClosedYear)
                return Fail("期 " + period + " の Parts が形どおりでない（" + parts + "）");
            var next = BoardView.NextLabel(period, false);
            // 文字そのもので見る（NextLabel と同じ式で比べると、式を変えても緑のまま）
            var literal = period == 1 ? "7年度 第2四半期へ" : period == 4 ? "8年度 第1四半期へ" : null;
            if (literal != null && next != literal)
                return Fail("期 " + period + " の主ボタンの字が「" + next + "」（想定「" + literal + "」）");
            if (next != GameRun.LabelOf(period + 1) + "へ")
                return Fail("期 " + period + " の主ボタンの字が「" + next + "」（想定「" + GameRun.LabelOf(period + 1) + "へ」）");
        }

        var last = BoardView.NextLabel(16, true);
        if (last != "最終業績録へ") return Fail("期 16 の主ボタンの字が「" + last + "」（想定「最終業績録へ」）");
        // 境目は式でなく字そのもので比べる（期 1→2・4→5・12→13）
        var literalParts = new[] { (1, 7, 1, 7, 2), (4, 7, 4, 8, 1), (12, 9, 4, 10, 1) };
        foreach (var (period, closedYear, closedQuarter, nextYear, nextQuarter) in literalParts)
        {
            var parts = PeriodTransition.Parts(period);
            if (parts != (closedYear, closedQuarter, nextYear, nextQuarter))
                return Fail("期 " + period + "→" + (period + 1) + " の Parts が " + parts + "（想定 " + closedYear + "," + closedQuarter + "," + nextYear + "," + nextQuarter + "）");
        }

        _note = "期 1〜15 の Parts（年度・四半期）が形どおり・期 1→2（7年度 第1→第2）・期 4→5（7→8 と 4→1）・期 12→13（9→10 と 4→1）を字で比較・主ボタンは「（次の期）へ」・期 1 と期 4 は文字で「7年度 第2四半期へ」「8年度 第1四半期へ」・期 16 は業績録へ";
        return true;
    }

    // (z15b) 幕の木。枠の中身は Label の字（old・new）と、幅を決める見えない sizer の字
    private static bool CheckPeriodTransitionTree()
    {
        var cases = new[]
        {
            (period: 1, year: (string[])null, quarter: new[] { "1", "2" }),
            (period: 4, year: new[] { "7", "8" }, quarter: new[] { "4", "1" }),
            (period: 12, year: new[] { "9", "10" }, quarter: new[] { "4", "1" }),
        };
        foreach (var c in cases)
        {
            var line = PeriodTransition.BuildLine(c.period);
            var yearSlot = line.Q("yearSlot");
            if ((c.year == null) != (yearSlot == null))
                return Fail("期 " + c.period + "→" + (c.period + 1) + " の年度の枠が" + (yearSlot == null ? "無い" : "ある") + "（想定: " + (c.year == null ? "回らないので枠にしない" : "回るので枠にする") + "）");
            if (c.year != null)
            {
                var problem = SlotProblem(yearSlot, c.year);
                if (problem != null) return Fail("期 " + c.period + " の年度の枠: " + problem);
            }
            var quarterProblem = SlotProblem(line.Q("quarterSlot"), c.quarter);
            if (quarterProblem != null) return Fail("期 " + c.period + " の四半期の枠: " + quarterProblem);
        }

        _note = "期 1→2 は四半期の枠だけ（1→2）・期 4→5 は年度 7→8 と四半期 4→1・期 12→13 は年度 9→10（sizer 2 字）と四半期 4→1";
        return true;
    }

    private static string SlotProblem(VisualElement slot, string[] oldNew)
    {
        if (slot == null) return "枠が無い";
        var oldText = (slot.Q(className: "period-transition__old") as Label)?.text;
        var newText = (slot.Q(className: "period-transition__new") as Label)?.text;
        var sizer = (slot.Q(className: "period-transition__sizer") as Label)?.text;
        if (oldText != oldNew[0] || newText != oldNew[1]) return "古い・新しい字が「" + oldText + "」「" + newText + "」（想定「" + oldNew[0] + "」「" + oldNew[1] + "」）";
        var width = Math.Max(oldNew[0].Length, oldNew[1].Length);
        if (sizer == null || sizer.Length != width) return "幅を決める字が「" + sizer + "」（想定 " + width + " 字）";
        return null;
    }

    // 議題 02 の記録の受け口（BoardView.RecordPassToRules・RecordDeferToRules）を反射で呼ぶ。断られた理由を返し、通ったら null
    private static string RecordRevisionStatic(bool pass) =>
        (string)typeof(BoardView).GetMethod(pass ? "RecordPassToRules" : "RecordDeferToRules", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, null);

    // 期 1 を閉じて議題 02 を記録し、期 2 へ進んで閉じ、期 2 の板を読む。落ちた理由を返し（通ったら null）、補足は note に書く
    private static string RevisionRunsToPeriodTwo(bool pass, string label, out string note)
    {
        note = null;
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
        TermDecide();
        if (!HqProposalView.TryClosePeriod()) return "期 1 を閉じられない（期の状態 " + GameRun.Phase + "）";
        var first = RecordRevisionStatic(pass);
        if (first != null) return "期 1 の議題 02 を記録できない（" + first + "）";
        if (!GameRun.CanAdvance) return "期 1 の後に次の期へ進めない（期の状態 " + GameRun.Phase + "）";
        GameRun.Advance();
        TermDecide();
        if (!HqProposalView.TryClosePeriod()) return "期 2 を閉じられない（期の状態 " + GameRun.Phase + "）";
        if (AppHeader.Plan is { MotionPending: true }) return "前提が崩れた（期 2 に議案が出た）";
        var shown = Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal));
        if (!pass && !shown) return "持ち越した案の後の期 2 で議題 02 が出ない（提出済みの案は次の期でも出続ける）";
        if (shown)
        {
            var second = RecordRevisionStatic(true);
            if (second != null) return "期 2 の議題 02 を記録できない（" + second + "）";
        }

        if (!CheckFooterButton("期 2（" + (pass ? "可決" : "持ち越し") + "の後）", shown, false, label, out var error)) return error;
        note = (pass ? "可決の後は 02 が" + (shown ? "出て記録できた" : "出ない") : "持ち越しの後は 02 が出て可決を記録できた") + "・期 2 の主ボタン「" + label + "」";
        return null;
    }

    // (z19) 期 2 以降の取締役会の行き止まり。①期 1 で可決・②期 1 で持ち越し のどちらで閉じても、期 2 の板で 02 が出ないか記録でき、全部閉じると主ボタンが出る。③期 1 の既定の板は 02 を出す
    private static bool CheckRevisionDeadEnd()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
        var required = BoardView.RequiredAgendaTitles();
        var failures = new List<string>();
        if (required.Length != 2 || !required[1].StartsWith("02", StringComparison.Ordinal))
            failures.Add("③ 期 1 の既定の板の必要な手続きが 2 件（01・02）でない（" + string.Join("・", required) + "）");
        var passError = RevisionRunsToPeriodTwo(true, GameRun.LabelOf(3) + "へ", out var passNote);
        if (passError != null) failures.Add("① 期 1 で可決: " + passError);
        var deferError = RevisionRunsToPeriodTwo(false, GameRun.LabelOf(3) + "へ", out var deferNote);
        if (deferError != null) failures.Add("② 期 1 で持ち越し: " + deferError);
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(string.Join("／", failures));
        _note = "③ 既定の必要な手続き 2 件・①" + passNote + "・②" + deferNote;
        return true;
    }

    // (z20)① 期 1 の 02 の頁から承認のルールを開き、現行に戻して閉じる（OpenRules と ReturnFromRules を反射で呼ぶ）。板の 02 の札が消え、報告の頁が選ばれる
    private static string RulesBackDropsRevision(out string note)
    {
        note = null;
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
        var type = typeof(BoardView);
        var board = new BoardView(() => { });
        new VisualElement().Add(board.Root);
        BoardMethod(type, "RefreshAll").Invoke(board, null);
        if (!ViewTexts(board.Root).Exists(text => text == "02 改定議案")) return "期 1 の板に 02 の札が無い（前提）";
        SetBoardMember(board, type, "_selected", Enum.Parse(BoardNestedType(type, "BoardItem"), "Revision"));
        BoardMethod(type, "OpenRules").Invoke(board, null);
        if (!RulesSession.TrySetDraft(RulesSession.Current, out var reason)) return "現行に戻せない（" + reason + "）";
        BoardMethod(type, "ReturnFromRules").Invoke(board, null);
        if (ViewTexts(board.Root).Exists(text => text == "02 改定議案")) return "現行に戻して閉じたのに 02 の札が残る";
        var selected = type.GetField("_selected", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board).ToString();
        if (selected != "Report") return "報告の頁が選ばれない（選ばれたのは " + selected + "）";
        note = "02 の札が消え、報告の頁が選ばれる";
        return null;
    }

    // (z20)② 期 1 で持ち越し → 期 2 でもう一度持ち越す（提出済みのまま）→ 期 3 で 02 が出て可決を記録できる
    private static string DeferTwiceThenPass(out string note)
    {
        note = null;
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
        for (var period = 1; period <= 3; period++)
        {
            TermDecide();
            if (!HqProposalView.TryClosePeriod()) return "期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）";
            if (!Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal)))
                return "期 " + period + " の板に 02 が出ない（提出済みの案は次の期でも出続ける）";
            var pass = period == 3;
            var refusal = RecordRevisionStatic(pass);
            if (refusal != null) return "期 " + period + " の議題 02 を" + (pass ? "可決" : "持ち越し") + "で記録できない（" + refusal + "）";
            if (pass) break;
            if (!GameRun.CanAdvance) return "期 " + period + " の後に次の期へ進めない（期の状態 " + GameRun.Phase + "）";
            GameRun.Advance();
        }

        note = "期 1 持ち越し・期 2 持ち越し（提出済みのまま）・期 3 で 02 を可決して記録";
        return null;
    }

    // (z20) 規程から戻った板と持ち越しの続き
    private static bool CheckRevisionReturnAndCarry()
    {
        var failures = new List<string>();
        var back = RulesBackDropsRevision(out var backNote);
        if (back != null) failures.Add("① " + back);
        var carry = DeferTwiceThenPass(out var carryNote);
        if (carry != null) failures.Add("② " + carry);
        var main = RevisionRunsToPeriodTwo(true, "7年度 第3四半期へ", out var mainNote);
        if (main != null) failures.Add("③ " + main);
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(string.Join("／", failures));
        _note = "① " + backNote + "・② " + carryNote + "・③ 期 2 の主ボタン「7年度 第3四半期へ」（字で比べた）";
        return true;
    }

    // (z22) 取締役会の左の棚の札。02・03・取締役会待ち 0〜3 件の 16 通りで、札の上端と高さを板の inline の値から読む（バッチは layout を解かないので配置の式の結果）。
    // 札は 01・02・03・取締役会待ち（1 枚・次の札 ›）・閲覧資料（02 と 03 のある待ちの板では出ない）・年度計画の順に上から並び、重ならない。収まる 7 通りは棚の高さ 392 以内。
    // 収まらない 9 通り（02 と 03 があって待ち 1 件、または待ち 2 件以上）は検査の外にし、下端を _note に書く（escalation）。期 1・期 16 と 02 なし・待ち 1 件の既存の位置は数で固定する
    private static bool CheckShelfPlacement()
    {
        var failures = new List<string>();
        var fitBottoms = new List<string>();
        var escalated = new List<string>();
        foreach (var revision in new[] { true, false })
            foreach (var dismissal in new[] { false, true })
                for (var waiting = 0; waiting <= 3; waiting++)
                {
                    var label = "02 " + (revision ? "あり" : "なし") + "・03 " + (dismissal ? "あり" : "なし") + "・取締役会待ち " + waiting + " 件";
                    var cards = new List<(string Name, float Top, float Height)>();
                    var error = ShelfCombination(revision, dismissal, waiting, cards) ?? ShelfPositionError(cards, revision, dismissal, waiting);
                    var bottom = cards.Count == 0 ? 0f : cards.Max(card => card.Top + card.Height);
                    // 列はスクロールなので、棚の高さを超えても下へ送って見られる（20261202-248a6593）
                    if (error != null) failures.Add(label + ": " + error);
                    else if (bottom <= ShelfBottomLimit) fitBottoms.Add(label + " " + bottom);
                    else escalated.Add(label + " " + bottom);
                }
        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(string.Join("／", failures));
        _note = "棚に収まる板の下端は " + string.Join("・", fitBottoms) + "。スクロールで見る板の下端は " + string.Join("・", escalated);
        return true;
    }

    // (z63) 取締役会待ちの稟議の札（20261202-248a6593・元はタスク 20261109-505bda25 の行き止まり）。02・03 の 4 通りで待ち 1 件の板を組み、
    // 札の中に釦が無く、札を押すと下の紙の右の欄（添付の資料の位置）に「採決する」「持ち越し」が出て重ならず、持ち越すと札の状態と紙の欄が「持ち越し」に変わり、閉じた数が 1 増えることを見る。
    // batch は layout を解かないので、紙の欄の位置は Board.uss の値を読む
    private static bool CheckWaitingButtonsInsideCard()
    {
        var uss = File.ReadAllText(Path.Combine(Application.dataPath, "UI", "Board", "Resources", "Board", "Board.uss"));
        var materials = UssBlockValues(uss, ".board__doc-materials");
        var rules = UssBlockValues(uss, ".board__doc-rules");
        if (materials == null || rules == null) return Fail("Board.uss に紙の右の欄（.board__doc-materials・.board__doc-rules）の規則が無い");
        if (Px(materials, "top") + Px(materials, "height") > Px(rules, "top")) return Fail("紙の右の欄の 2 つの釦（採決する・持ち越し）が重なる");
        var failures = new List<string>();
        var combinations = 0;
        var type = typeof(BoardView);
        foreach (var revision in new[] { true, false })
            foreach (var dismissal in new[] { false, true })
            {
                var label = "02 " + (revision ? "あり" : "なし") + "・03 " + (dismissal ? "あり" : "なし") + "・待ち 1 件";
                var error = WaitingBoardCard(revision, dismissal, out var waitingCard);
                if (error != null)
                {
                    failures.Add(label + ": " + error);
                    continue;
                }

                combinations++;
                var board = _waitingBoard;
                if (waitingCard.Query<Button>().ToList().Exists(item => item != waitingCard)) failures.Add(label + ": 札の中に釦が残る");
                if (!(waitingCard is Button)) failures.Add(label + ": 待ちの札が押せる札（Button）でない");
                if (waitingCard.Q<Label>(className: "board__agenda-title")?.text?.StartsWith("0", StringComparison.Ordinal) != true) failures.Add(label + ": 札の題に議題の番号が無い");
                var closedBefore = (int)BoardMethod(type, "ClosedCount").Invoke(board, null);
                BoardMethod(type, "SelectWaiting").Invoke(board, new object[] { 900 });
                var docButtons = board.Root.Query<Button>(className: "board__doc-materials").ToList();
                foreach (var text in new[] { BoardView.WaitingVoteText, BoardView.WaitingDeferText })
                    if (!docButtons.Exists(item => item.text == text)) failures.Add(label + ": 札を押しても紙に「" + text + "」が出ない");
                BoardMethod(type, "DeferWaiting").Invoke(board, new object[] { 900 });
                var card = ShelfItems(board.Root.Q<VisualElement>(className: "board__shelf")).FirstOrDefault(child => ShelfCardName(child) == "取締役会待ち");
                if (card?.Q<Label>(className: "board__agenda-status")?.text != BoardView.WaitingDeferText) failures.Add(label + ": 持ち越した後の札の状態が「" + BoardView.WaitingDeferText + "」でない");
                if (!board.Root.Query<Button>(className: "board__doc-materials").ToList().Exists(item => item.text == BoardView.WaitingDeferText + "を記録済み" && !item.enabledSelf)) failures.Add(label + ": 持ち越した後の紙の欄が押せない「持ち越しを記録済み」でない");
                if ((int)BoardMethod(type, "ClosedCount").Invoke(board, null) != closedBefore + 1) failures.Add(label + ": 持ち越しで閉じた数が 1 増えない");
            }

        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        if (failures.Count > 0) return Fail(failures.Count + " 件・" + string.Join("／", failures.Take(4).ToArray()));
        _note = combinations + " 通りで、札を押すと紙に採決する・持ち越しが出て、持ち越すと札と紙の字が変わり閉じた数が 1 増える";
        return true;
    }

    // 02・03 の有無で板を組み、待ち 1 件の札の要素を返す（ShelfCombination と同じ組み方）
    private static string WaitingBoardCard(bool revision, bool dismissal, out VisualElement card)
    {
        card = null;
        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!RulesSession.TrySetDraft(revision ? RulesSessionCheck.Revised() : RulesSession.Current, out var reason)) return "02 を" + (revision ? "出せない" : "消せない") + "（" + reason + "）";
        if (dismissal)
        {
            if (!HqProposalView.TryClosePeriod()) return "期 1 を閉じられない（議案の板の前提）";
            if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return "議案を出せない（ForceDismissalMotion が偽）";
        }

        var hasRevision = Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal));
        if (hasRevision != revision) return "02 の有無が組みたい形と違う（板の 02 は " + (hasRevision ? "あり" : "なし") + "）";
        var board = new BoardView(() => { });
        new VisualElement().Add(board.Root);
        var rows = (List<ProposalBridge.BoardWaitingItem>)typeof(BoardView).GetField("_waiting", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board);
        rows.Clear();
        rows.Add(new ProposalBridge.BoardWaitingItem { Id = 900, Title = "稟議 1", Detail = "取締役会待ち" });
        BoardMethod(typeof(BoardView), "RefreshAll").Invoke(board, null);
        _waitingBoard = board;
        var shelf = board.Root.Q<VisualElement>(className: "board__shelf");
        if (shelf == null) return "棚の箱（board__shelf）が板に無い";
        card = ShelfItems(shelf).FirstOrDefault(child => ShelfCardName(child) == "取締役会待ち");
        return card == null ? "取締役会待ちの札が板に無い" : null;
    }

    // Board.uss の 1 つの規則の px の値（position などの字は読まない）。規則が無いときは null
    private static Dictionary<string, float> UssBlockValues(string uss, string selector)
    {
        var match = Regex.Match(uss, @"(?m)^" + Regex.Escape(selector) + @"\s*\{([^}]*)\}");
        if (!match.Success) return null;
        var values = new Dictionary<string, float>();
        foreach (Match item in Regex.Matches(match.Groups[1].Value, @"([a-z-]+)\s*:\s*(-?[0-9.]+)px"))
            values[item.Groups[1].Value] = float.Parse(item.Groups[2].Value, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
        return values;
    }

    private static float Px(Dictionary<string, float> values, string key) => values != null && values.TryGetValue(key, out var value) ? value : 0f;

    // 02・03・取締役会待ちの有無と件数で板を組み、板の札（名前・上端・高さ）を集める。組めないときは理由を返す
    private static string ShelfCombination(bool revision, bool dismissal, int waiting, List<(string Name, float Top, float Height)> cards)
    {
        RulesSession.ResetForNewGame();
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        if (!RulesSession.TrySetDraft(revision ? RulesSessionCheck.Revised() : RulesSession.Current, out var reason)) return "02 を" + (revision ? "出せない" : "消せない") + "（" + reason + "）";
        if (dismissal)
        {
            if (!HqProposalView.TryClosePeriod()) return "期 1 を閉じられない（議案の板の前提）";
            if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return "議案を出せない（ForceDismissalMotion が偽）";
        }
        var hasRevision = Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal));
        if (hasRevision != revision) return "02 の有無が組みたい形と違う（板の 02 は " + (hasRevision ? "あり" : "なし") + "）";
        var type = typeof(BoardView);
        var board = new BoardView(() => { });
        new VisualElement().Add(board.Root);
        var rows = (List<ProposalBridge.BoardWaitingItem>)type.GetField("_waiting", BindingFlags.NonPublic | BindingFlags.Instance).GetValue(board);
        rows.Clear();
        for (var i = 0; i < waiting; i++) rows.Add(new ProposalBridge.BoardWaitingItem { Id = 900 + i, Title = "稟議 " + (i + 1), Detail = "取締役会待ち" });
        BoardMethod(type, "RefreshAll").Invoke(board, null);
        var shelf = board.Root.Q<VisualElement>(className: "board__shelf");
        if (shelf == null) return "棚の箱（board__shelf）が板に無い";
        foreach (var child in ShelfItems(shelf))
        {
            var name = ShelfCardName(child);
            if (name != null) cards.Add((name, child.style.top.value.value + BoardView.ShelfScrollTop, child.style.height.value.value));
        }
        return null;
    }

    // 棚の札はスクロール（board__shelf-scroll）の中身に積む（20261202-248a6593）。上端は中身の上端からなので、読む側が BoardView.ShelfScrollTop を足す
    private static IEnumerable<VisualElement> ShelfItems(VisualElement shelf)
    {
        var scroll = shelf.Q<ScrollView>(className: "board__shelf-scroll");
        return scroll == null ? Enumerable.Empty<VisualElement>() : scroll.contentContainer.Children();
    }

    private static BoardView _waitingBoard;

    // 棚の札の名前（見出し「必要な手続き」は札でない・null を返す）
    private static string ShelfCardName(VisualElement child)
    {
        if (child.ClassListContains("board__agenda-item--report")) return "01";
        if (child.ClassListContains("board__agenda-item--revision")) return "02";
        if (child.ClassListContains("board__agenda-item--dismissal")) return "03";
        if (child.ClassListContains("board__agenda-item--plan")) return "年度計画";
        if (child.ClassListContains("board__agenda-item")) return "取締役会待ち";
        if (child is Label label && label.text == "閲覧資料") return "閲覧資料";
        return null;
    }

    // 札の並び・未設定・重なり・上から順・期 1 と期 16 の既存の位置（数で固定）。棚の高さは呼び元が見る
    private static string ShelfPositionError(List<(string Name, float Top, float Height)> cards, bool revision, bool dismissal, int waiting)
    {
        var expected = new List<string> { "01" };
        if (revision) expected.Add("02");
        if (dismissal) expected.Add("03");
        // 待ちの稟議は 1 件ずつ札にする（列はスクロール・20261202-248a6593）
        for (var i = 0; i < waiting; i++) expected.Add("取締役会待ち");
        expected.Add("閲覧資料");
        expected.Add("年度計画");
        var names = cards.ConvertAll(card => card.Name);
        if (!names.SequenceEqual(expected)) return "札の並びが " + string.Join(" → ", names) + "（想定 " + string.Join(" → ", expected) + "）";
        var unset = cards.FindAll(card => card.Top == 0f || card.Height == 0f).ConvertAll(card => card.Name);
        if (unset.Count > 0) return "上端か高さが板に無い（inline 未設定）: " + string.Join("・", unset);
        for (var i = 1; i < cards.Count; i++)
        {
            var above = cards[i - 1];
            var card = cards[i];
            if (card.Top <= above.Top) return above.Name + " の下に " + card.Name + " が上から並ばない（上端 " + above.Top + " と " + card.Top + "）";
            if (above.Top + above.Height > card.Top + 0.01f) return above.Name + "（下端 " + (above.Top + above.Height) + "）と " + card.Name + "（上端 " + card.Top + "）が重なる";
        }
        var anchors = new List<(string Name, float Top, float Height)> { ("01", 32f, 82f) };
        if (!revision && !dismissal && waiting == 0) anchors.AddRange(new[] { ("閲覧資料", 118f, 21f), ("年度計画", 142f, 82f) });
        if (revision && !dismissal && waiting == 0) anchors.AddRange(new[] { ("02", 118f, 82f), ("閲覧資料", 210f, 21f), ("年度計画", 234f, 82f) });
        if (!revision && dismissal && waiting == 0) anchors.AddRange(new[] { ("03", 118f, 68f), ("閲覧資料", 194f, 21f), ("年度計画", 222f, 60f) });
        if (revision && dismissal && waiting == 0) anchors.AddRange(new[] { ("02", 118f, 68f), ("03", 194f, 68f), ("閲覧資料", 270f, 21f), ("年度計画", 298f, 60f) });
        if (!revision && !dismissal && waiting == 1) anchors.AddRange(new[] { ("取締役会待ち", 118f, 82f), ("閲覧資料", 208f, 21f), ("年度計画", 232f, 82f) });
        foreach (var anchor in anchors)
        {
            var card = cards.Find(c => c.Name == anchor.Name);
            if (Math.Abs(card.Top - anchor.Top) > 0.01f || Math.Abs(card.Height - anchor.Height) > 0.01f)
                return anchor.Name + " は上端 " + card.Top + "・高さ " + card.Height + "（既存の位置は " + anchor.Top + "・" + anchor.Height + "）";
        }
        return null;
    }
}

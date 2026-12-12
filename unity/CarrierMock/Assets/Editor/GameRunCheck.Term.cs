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
    // 短縮の通し（(w)(x)）で Core が拒んだ決裁の件数（_note に出す）
    private static int _termRejected;

    // 短縮の 1 期ぶんの決裁。PlayPeriod と同じ 3 つに 1 つの混ぜ方（承認・却下・保留）。Core が拒んだ案は失敗にせず残す（ApproveAllThisPeriod と同じ）。PlayPeriod は既存の検査が使うので変えない。拒否の件数を返す
    internal static int TermDecide()
    {
        var rows = ProposalBridge.Build();
        var rejected = 0;
        for (var j = 0; j < rows.Count; j++)
        {
            if (j % 3 == 2) continue;
            var decision = j % 3 == 0 ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            // 承認が押せない案（同じ料金を承認済み・実行できない）は決めずに飛ばす。却下は部署の士気を下げ、押せた頃（承認しても実行されず効果なし）と筋が変わる
            if (decision == HqProposalView.Decision.Approve && ProposalBridge.ApprovalBlockedText(rows[j]) != null) continue;
            if (!ProposalBridge.Decide(rows[j], decision, out _)) rejected++;
        }

        return rejected;
    }

    // 短縮の 1 期ぶんの決裁。承認できる案は全部承認する（Core の PlanMissProbe と同じ方針。取締役会の議案は PlayTermPeriod が取締役会で可決する）。
    // 3 つに 1 つだけ承認する PlayPeriod の混ぜ方では、取締役会を通しても 10 シード中 9 が年度計画の未達で解職になった（20261202-9d16af24）。
    // Core が拒んだ案は失敗にせず残す。TermDecide（3 つに 1 つの混ぜ方）はほかの検査が使うので変えない。拒否の件数を返す
    private static int TermApproveAll()
    {
        var rows = ProposalBridge.Build();
        var rejected = 0;
        for (var j = 0; j < rows.Count; j++)
        {
            var decision = HqProposalView.Decision.Approve;
            // 承認が押せない案（同じ料金を承認済み・実行できない）は決めずに飛ばす。却下は部署の士気を下げ、押せた頃（承認しても実行されず効果なし）と筋が変わる
            if (decision == HqProposalView.Decision.Approve && ProposalBridge.ApprovalBlockedText(rows[j]) != null) continue;
            if (!ProposalBridge.Decide(rows[j], decision, out _)) rejected++;
        }

        return rejected;
    }

    // 短縮（GameRun.ShortTermPeriods 期）の 1 期ぶん: TermApproveAll で決めて閉じ、取締役会待ちの稟議と議案を採決し、取締役会を閉じる（最後の期は「業績録へ」で終わり、ほかの期は次の期へ進む）。1＝終わった（解任か短縮の終わり）・0＝次の期へ進んだ・-1＝失敗（理由は _why）
    private static int PlayTermPeriod(Action beforeLastBoard = null)
    {
        var period = GameRun.PeriodNumber;
        _termRejected += TermApproveAll();
        if (!HqProposalView.TryClosePeriod())
        {
            Fail("期 " + period + " を閉じられない（TryClosePeriod が false・期の状態 " + GameRun.Phase + "）");
            return -1;
        }

        // 閉じた直後は終わっていない（議案の採決も取締役会を閉じることも、まだ）
        if (GameRun.Phase != GameRun.PhaseKind.Closed)
        {
            Fail("期 " + period + " を閉じた直後に終わっている（期の状態 " + GameRun.Phase + "・取締役会を閉じる前）");
            return -1;
        }

        // 取締役会の議事: 取締役会待ちの稟議（総資産の 1% を超える設備投資など）を、遊ぶ人と同じ窓口（BoardMainInput.ResolveWaiting）で採決する。
        // 期 16 は遊ぶ人の板に待ちの稟議が出ない（BoardView.WaitingAgendaShown）ので採決しない。通さないと承認した大きな投資が実行されず、年度計画を外し続けて全シードが期 12〜16 に不信任の解職になった（20261202-9d16af24）
        if (BoardView.WaitingAgendaShown)
        {
            foreach (var item in ProposalBridge.BoardWaitingItems())
            {
                if (!ProposalBridge.ResolveBoardItem(item.Id, out _, out _, out _, out var why))
                {
                    Fail("期 " + period + " の取締役会待ちの稟議 " + item.Id + " を採決できない（" + why + "）");
                    return -1;
                }
            }
        }

        if (GameRun.PendingWorld.FiscalPlan.MotionPending)
        {
            var reason = GameRun.PendingWorld.FiscalPlan.MotionReason;
            GameRun.ResolveDismissal();
            Debug.Log("[term-check] 種 " + GameRun.MasterSeed + " 期 " + period + " に解職の議案（理由 " + reason + "）・" + (GameRun.Phase == GameRun.PhaseKind.Ended ? "可決" : "否決"));
            if (GameRun.Phase == GameRun.PhaseKind.Ended) return 1;
        }

        // 取締役会を閉じる（画面の主ボタン・期 16 の「業績録へ」と同じ窓口）。短縮の最後の期は終わりへ、ほかの期は次の期へ進む
        if (GameRun.IsLastTermPeriod)
        {
            // 最後の期は次の期へ進まない（CanAdvance が偽・Advance を呼んでも期番号と期の状態が変わらない）。終わりの前に確かめる
            if (GameRun.CanAdvance)
            {
                Fail("期 " + period + " は最後の期なのに次の期へ進める（CanAdvance が真）");
                return -1;
            }

            var lastNumber = GameRun.PeriodNumber;
            GameRun.Advance();
            if (GameRun.PeriodNumber != lastNumber || GameRun.Phase != GameRun.PhaseKind.Closed)
            {
                Fail("期 " + period + " は最後の期なのに Advance で次の期へ進んだ（期番号 " + lastNumber + " → " + GameRun.PeriodNumber + "・期の状態 " + GameRun.Phase + "）");
                return -1;
            }

            // 期 16 を閉じた後・取締役会を閉じる前に、新聞と取締役会の字を見る（CheckPeriodSixteenWords）。その確かめの中で解職の採決が通っていれば、そこで終わっている
            beforeLastBoard?.Invoke();
            if (GameRun.Phase == GameRun.PhaseKind.Ended) return 1;
            if (!GameRun.CloseBoardAtTermEnd() || GameRun.Phase != GameRun.PhaseKind.Ended)
            {
                Fail("期 " + period + " の取締役会を閉じても終わらない（期の状態 " + GameRun.Phase + "）");
                return -1;
            }

            return 1;
        }

        if (!GameRun.CanAdvance)
        {
            Fail("期 " + period + " の後に次の期へ進めない（CanAdvance が false・期の状態 " + GameRun.Phase + "）");
            return -1;
        }

        GameRun.Advance();
        return 0;
    }

    // 短縮の通しを終わりまで回す（最大 ShortTermPeriods 期）。injectAtLast は期 16 の初めに未達の年度を 1 にする（準備未了の確かめ用）。lastOpen は期 16 が開いたとき、lastClosed は期 16 を閉じた後（取締役会を閉じる前）に呼ぶ
    private static bool PlayTermUntilEnd(bool injectAtLast, out string error, Action lastOpen = null, Action lastClosed = null)
    {
        error = null;
        for (var period = 1; period <= GameRun.ShortTermPeriods; period++)
        {
            if (injectAtLast && period == GameRun.ShortTermPeriods) GameRun.World.FiscalPlan.MissedYears = 1;
            if (period == GameRun.ShortTermPeriods) lastOpen?.Invoke();
            var step = PlayTermPeriod(lastClosed);
            if (step < 0)
            {
                error = _why;
                return false;
            }

            if (step == 1) return true;
        }

        error = "期 " + GameRun.ShortTermPeriods + " を閉じても終わらない（期の状態 " + GameRun.Phase + "・期番号 " + GameRun.PeriodNumber + "）";
        return false;
    }

    // 最終業績録の字（Label の text・印の改行は除く）。今の終わりの値で作った画面を読む
    private static List<string> TermLabels()
    {
        var ending = new EndingView(() => { }).Root;
        return ending.Query<Label>().ToList().Select(label => (label.text ?? string.Empty).Replace("\n", string.Empty)).ToList();
    }

    // 代表的な判断の行は紙（高さ 424）の下端の内側に収まり、承認があれば 1 行以上出る（準備未了の 5 行の文で行が下の帯にかかった・版 17 の通しプレイ A の 326）
    private static bool DecisionRowsInside(VisualElement ending, out string error)
    {
        error = null;
        var rows = ending.Query<Label>(className: "ending__label--row").ToList();
        if (GameRun.ApprovedHistory.Count > 0 && rows.Count == 0) error = "承認が " + GameRun.ApprovedHistory.Count + " 件あるのに代表的な判断の行が無い";
        foreach (var row in rows)
            if (error == null && row.style.top.value.value + row.style.height.value.value > 424f)
                error = "代表的な判断の行「" + row.text + "」が紙の下端を越える（上 " + row.style.top.value.value + "・高さ " + row.style.height.value.value + "）";
        return error == null;
    }

    // 短縮の終わりの最終業績録の字。札と文は終わりの種類に合わせ、在任・全国シェアを出し、見本の値（基準）と解職の在任史は出さない。準備未了の文は未達の年数（MissedYears・0 は出ない）を言う
    private static bool CheckTermLabels(out string error)
    {
        var texts = TermLabels();
        if (!DecisionRowsInside(new EndingView(() => { }).Root, out error)) return false;
        var won = GameRun.EndedBy == GameRun.EndKind.TermWon;
        var stamp = won ? "申請準備完了" : "準備の途中";
        var other = won ? "準備の途中" : "申請準備完了";
        var missed = CoreLoop.PlanOf(GameRun.EndWorld).MissedYears;
        if (!texts.Exists(t => t.Contains(stamp))) error = "札「" + stamp + "」が出ない";
        else if (texts.Exists(t => t.Contains(other))) error = "札「" + other + "」が一緒に出ている";
        else if (!texts.Exists(t => t.Contains("在任" + GameRun.ShortTermPeriods + "四半期（4年）"))) error = "在任の行が出ない";
        else if (!texts.Exists(t => t.Contains("全国シェア"))) error = "全国シェアの行が出ない";
        else if (texts.Exists(t => t.Contains("基準 ") || t.Contains("承認履歴：なし") || t.Contains("在任史"))) error = "見本の値か解職の在任史が出ている";
        else if (won && missed != 0) error = "勝ちなのに未達の年度が " + missed;
        else if (won && texts.Exists(t => t.Contains("未達が"))) error = "勝ちの文に未達の年数が出ている";
        // 準備未了の文は行ごとの札に分かれる（EndingView の WrapLinesFor）。札をつなぎ、空白を外して文を探す
        else if (!won && (missed < 1 || !string.Concat(texts).Replace(" ", string.Empty).Contains("年度計画の未達が" + missed + "年あった"))) error = "準備未了の文に未達の年数（" + missed + " 年）が出ない";
        return error == null;
    }

    // (w) 短縮（16 期）の通し（PlayPeriod の遊び・TermSeeds シード）。解任されないシードは期 16 の閉じの後に勝ちか準備未了で終わり、終わりは Judge と一致し、字も合う。解任のシードは解任で終わる
    private static bool CheckTermEnds()
    {
        var saved = GameRun.GameEnded;
        var notices = 0;
        GameRun.GameEnded = () => notices++;
        _termRejected = 0;
        try
        {
            var won = 0;
            var unfinished = 0;
            var dismissed = 0;
            for (var seed = 1L; seed <= TermSeeds; seed++)
            {
                GameRun.ResetAll();
                notices = 0;
                GameRun.StartNew(seed, GameRun.ShortTermPeriods);
                if (!PlayTermUntilEnd(false, out var error)) return Fail("シード " + seed + ": " + error);
                if (notices != 1) return Fail("シード " + seed + ": 終わりの通知（GameEnded）が " + notices + " 回（想定 1）");
                // 終わった後にもう一度取締役会を閉じても、終わりは起きない（真を返さず、通知は 1 回のまま）
                if (GameRun.CloseBoardAtTermEnd()) return Fail("シード " + seed + ": 終わった後の取締役会を閉じる操作が真を返した（二重の終わり）");
                if (notices != 1) return Fail("シード " + seed + ": 終わった後の取締役会を閉じる操作で終わりの通知が " + notices + " 回になった（想定 1）");
                switch (GameRun.EndedBy)
                {
                    case GameRun.EndKind.Dismissed:
                        dismissed++;
                        break;
                    case GameRun.EndKind.TermWon:
                    case GameRun.EndKind.TermUnfinished:
                    {
                        if (GameRun.EndPeriodNumber != GameRun.ShortTermPeriods) return Fail("シード " + seed + ": 短縮の終わりが期 " + GameRun.EndPeriodNumber + "（想定 " + GameRun.ShortTermPeriods + "）");
                        var judged = ShortTerm.Judge(GameRun.EndWorld, GameRun.ShortTermPeriods);
                        var same = GameRun.EndedBy == GameRun.EndKind.TermWon ? judged == TermOutcome.Won : judged == TermOutcome.Unfinished;
                        if (!same) return Fail("シード " + seed + ": 終わり " + GameRun.EndedBy + " が Judge の " + judged + " と違う");
                        if (!CheckTermLabels(out var label)) return Fail("シード " + seed + "（" + GameRun.EndedBy + "）: " + label);
                        if (GameRun.EndedBy == GameRun.EndKind.TermWon) won++;
                        else unfinished++;
                        break;
                    }
                    default:
                        return Fail("シード " + seed + ": 期 " + GameRun.ShortTermPeriods + " の後の終わりが " + GameRun.EndedBy + "（期の状態 " + GameRun.Phase + "）");
                }
            }

            _note = "勝ち " + won + "・準備未了 " + unfinished + "・解任 " + dismissed + "（" + TermSeeds + " シード・拒否 " + _termRejected + " 件は残して閉じた）";
            return won + unfinished > 0 || Fail("解任されないシードが 1 件も無い（解任 " + dismissed + " 件）");
        }
        finally
        {
            GameRun.GameEnded = saved;
        }
    }

    // (x) 準備未了の文: 未達の年度が 1 以上の世界は、期 16 の閉じで準備未了になり、文に未達の年数が出る。期 16 の初めに未達の年度を 1 にして作る（TermInjectSeeds シード）
    private static bool CheckTermUnfinished()
    {
        var saved = GameRun.GameEnded;
        GameRun.GameEnded = null;
        _termRejected = 0;
        try
        {
            var unfinished = 0;
            var dismissed = 0;
            for (var seed = 1L; seed <= TermInjectSeeds; seed++)
            {
                GameRun.ResetAll();
                GameRun.StartNew(seed, GameRun.ShortTermPeriods);
                if (!PlayTermUntilEnd(true, out var error)) return Fail("シード " + seed + ": " + error);
                if (GameRun.EndedBy == GameRun.EndKind.Dismissed)
                {
                    dismissed++;
                    continue;
                }

                if (GameRun.EndedBy != GameRun.EndKind.TermUnfinished) return Fail("シード " + seed + ": 未達の年度を 1 にして閉じたのに終わりが " + GameRun.EndedBy);
                if (!CheckTermLabels(out var label)) return Fail("シード " + seed + ": " + label);
                unfinished++;
            }

            _note = "準備未了 " + unfinished + "・解任 " + dismissed + "（" + TermInjectSeeds + " シード・未達は注入・拒否 " + _termRejected + " 件は残して閉じた）";
            return unfinished > 0 || Fail("準備未了で終わったシードが 1 件も無い（解任 " + dismissed + " 件）");
        }
        finally
        {
            GameRun.GameEnded = saved;
        }
    }

    // (y) 短縮モードの解任: 期 1 の強制議案を可決すると、短縮の判定を通らず解任で終わる（通知は 1 回・勝ちと準備未了の字は出ない）
    private static bool CheckTermDismissal()
    {
        var saved = GameRun.GameEnded;
        var notices = 0;
        GameRun.GameEnded = () => notices++;
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(SeedA, GameRun.ShortTermPeriods);
            if (!HqProposalView.TryClosePeriod()) return Fail("期 1 を閉じられない（(y)）");
            if (!CoreLoop.ForceDismissalMotion(GameRun.PendingWorld)) return Fail("議案を出せない（(y)）");
            var vote = GameRun.ResolveDismissal();
            if (!vote.Passed || GameRun.EndedBy != GameRun.EndKind.Dismissed) return Fail("短縮モードの期 1 の解任が解任で終わらない（可決 " + vote.Passed + "・終わり " + GameRun.EndedBy + "）");
            if (notices != 1) return Fail("解任の通知が " + notices + " 回（想定 1）");
            var texts = TermLabels();
            if (texts.Exists(t => t.Contains("申請準備完了") || t.Contains("準備の途中"))) return Fail("解任の終わりに短縮の札が出た");
            if (texts.Exists(t => t.Contains("在任" + GameRun.ShortTermPeriods + "四半期（4年）"))) return Fail("解任の終わりに短縮の在任の行が出た");
            _note = "期 1 の強制議案を可決・通知 1 回";
            return true;
        }
        finally
        {
            GameRun.GameEnded = saved;
        }
    }

    // (z) debugterm（撮影の口）の判定は (q) と同じ形で表を実行で確かめる。UNITYROOM の定義があれば無効・値は won と unfinished だけ有効・起動語が無ければ無効。バッチは起動語が無いので無効
    // (z2) 期 16（短縮の最後の期）の字に「次の期」「次期」「持越し」「持ち越し」が出ない。期 16 が開いたときの本社の机、閉じた後の新聞と取締役会、最終業績録の字を集めて見る。
    // 経営会議の字は会議の画面（MonoBehaviour）の中で作るので対象外。取締役会の詳細の紙（規程・年度計画・議案）は選ばないと作られないので対象外（note に書く）
    private static bool CheckPeriodSixteenWords()
    {
        var words = new[] { "次の期", "次期", "翌四半期", "翌Q", "持越し", "持ち越し" };
        var shown = new List<string>();
        var reached = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            if (!PlayTermUntilEnd(false, out var error,
                () => shown.AddRange(ViewTexts(new HqProposalView(() => { }).Root)),
                () =>
                {
                    reached++;
                    shown.AddRange(ViewTexts(new NewspaperView().Root));
                    shown.AddRange(ViewTexts(new BoardView(() => { }).Root));
                })) return Fail("シード " + seed + ": " + error);
            shown.AddRange(TermLabels());
        }

        var hits = shown.Where(text => words.Any(word => text.Contains(word))).ToList();
        _note = "期 16 を閉じたシード " + reached + " / " + TermSeeds + "・字 " + shown.Count + " 件・語を含む " + hits.Count + " 件・外した語 0（経営会議と取締役会の詳細の紙は見ていない）";
        if (hits.Count > 0) return Fail("期 16 の字に語が出ている: " + string.Join(" / ", hits.Take(3).ToArray()));
        return true;
    }

    // 短縮の通し（TermApproveAll）で期 16 を開くところまで解任されずに届く最初のシード（無ければ 0）。期 16 の議事を見る検査は、途中で解任になるシードでは確かめに届かない
    private static long SeedReachingLastTerm(out string lastError)
    {
        lastError = null;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            var reached = false;
            if (!PlayTermUntilEnd(false, out var error, () => reached = true)) lastError = "シード " + seed + ": " + error;
            if (reached) return seed;
        }

        return 0;
    }

    // (z3) 期 16 の議事と議題。取締役会の必要な手続きは職務報告の 1 件（改定議案の札と投票の字は出ない）、会議の左の議題は年度計画と確認（方針は出ない）。
    // 期 1・期 16 を開いた会議・期 16 を閉じた取締役会は、関数と画面を期の状態のまま読む。判定の条件を外すと、ここが赤になる（期 16 の件数が 2 件になり、改定議案の字が出る・待ちの稟議の札が出る・チュートリアルの札が出る・年度計画の下端が 392 を超える）
    private static bool CheckLastTermAgenda()
    {
        var seed = SeedReachingLastTerm(out var probeError);
        if (seed == 0) return Fail("期 16 まで解任されずに届くシードが 1 件も無い（" + TermSeeds + " シード・最後の失敗 " + (probeError ?? "なし") + "）");
        GameRun.ResetAll();
        GameRun.StartNew(seed, GameRun.ShortTermPeriods);
        RulesSession.TrySetDraft(RulesSessionCheck.Revised(), out _);
        var firstRequired = BoardView.RequiredAgendaTitles();
        var firstLeft = MeetingController.LeftAgendaTitles();
        var firstVoiceAllowed = MeetingController.VoiceTopicAllowed;
        var firstOfficeChoice = OfficeView.AgendaChoiceShown;
        var lastOpenOfficeChoice = true;
        var lastOpenVoiceAllowed = true;
        var lastOpenLeft = new string[0];
        var motionTexts = new List<string>();
        var forceFailed = false;
        var lastClosedRequired = new string[0];
        var boardTexts = new List<string>();
        var expectedHeading = string.Empty;
        var boardLayouts = new List<(bool Dismissal, float PlanTop, int Cards, bool Guide, int Waiting)>();
        Action<BoardView, bool> recordLayout = (board, dismissal) =>
        {
            var planCard = board.Root.Q<VisualElement>(className: "board__agenda-item--plan");
            boardLayouts.Add((dismissal, planCard == null ? float.NaN : planCard.style.top.value.value + BoardView.ShelfScrollTop,
                board.Root.Query<VisualElement>(className: "board__agenda-item").ToList().Count,
                TutorialCheck.GuideCount(board.Root) > 0, ProposalBridge.BoardWaitingItems().Count));
        };
        if (!PlayTermUntilEnd(false, out var error,
            () =>
            {
                lastOpenLeft = MeetingController.LeftAgendaTitles();
                lastOpenVoiceAllowed = MeetingController.VoiceTopicAllowed;
                lastOpenOfficeChoice = OfficeView.AgendaChoiceShown;
            },
            () =>
            {
                lastClosedRequired = BoardView.RequiredAgendaTitles();
                // 見出しの字を直接書く。分母は職務報告の 1 件と、議案（03）が出ているときの 1 件（取締役会待ちの稟議は期 16 では数えない）。分子は閉じた 03 の数（職務報告は未記録で開く）
                var plan = AppHeader.Plan;
                var dismissalPresent = plan != null && (plan.MotionPending || plan.LastMotion.Valid);
                var dismissalClosed = plan != null && !plan.MotionPending && plan.LastMotion.Valid;
                expectedHeading = dismissalPresent ? (dismissalClosed ? "必要な手続き 1/2" : "必要な手続き 0/2") : "必要な手続き 0/1";
                var board = new BoardView(() => { });
                boardTexts = ViewTexts(board.Root);
                recordLayout(board, dismissalPresent);
                // 議案の札の番号（見える順）。議案が無いときは議案を立ててから、もう一度板を作って見る
                if (dismissalPresent) motionTexts = boardTexts;
                else
                {
                    forceFailed = !CoreLoop.ForceDismissalMotion(GameRun.PendingWorld);
                    if (!forceFailed)
                    {
                        var forced = new BoardView(() => { });
                        motionTexts = ViewTexts(forced.Root);
                        recordLayout(forced, true);
                        // 画面の「採決を受ける」と同じ窓口で採決する。採決の前は取締役会を閉じられない（CloseBoardAtTermEnd は議案が立っている間は偽）。可決なら解任で終わり、PlayTermPeriod は Ended を見て戻る
                        GameRun.ResolveDismissal();
                    }
                }
            })) return Fail("期 16 の通し: " + error);
        if (firstRequired.Length != 2 || Array.IndexOf(firstRequired, "02 改定議案") < 0)
            return Fail("期 1 の必要な手続きが職務報告と改定議案の 2 件でない: " + string.Join(" / ", firstRequired));
        if (firstLeft.Length != 3 || Array.IndexOf(firstLeft, "翌四半期に\n力を入れる方針") < 0)
            return Fail("期 1 の会議の左の議題に方針が無い: " + string.Join(" / ", firstLeft));
        if (lastOpenLeft.Length != 2 || Array.IndexOf(lastOpenLeft, "翌四半期に\n力を入れる方針") >= 0)
            return Fail("期 16 の会議の左の議題が年度計画と確認の 2 件でない（" + lastOpenLeft.Length + " 件）");
        if (lastClosedRequired.Length != 1 || lastClosedRequired[0] != "01 職務報告")
            return Fail("期 16 を閉じた後の必要な手続きが職務報告の 1 件でない: " + string.Join(" / ", lastClosedRequired));
        if (boardTexts.Any(text => text.Contains("改定議案") || text.Contains("投票で決める") || text.Contains("決議で決める")))
            return Fail("期 16 を閉じた取締役会に改定議案の札か投票の字が出ている");
        if (!boardTexts.Contains(expectedHeading))
            return Fail("期 16 を閉じた取締役会の見出しが「" + expectedHeading + "」でない");
        if (!firstVoiceAllowed) return Fail("期 1 の会議で社員の声の議題を出せない（VoiceTopicAllowed が偽）");
        if (lastOpenVoiceAllowed) return Fail("期 16 の会議で社員の声の議題を出せる（声の重みの文が出る）");
        if (!firstOfficeChoice) return Fail("期 1 の事務所で声を議題に上げる選択が出ない（AgendaChoiceShown が偽）");
        if (lastOpenOfficeChoice) return Fail("期 16 の事務所で声を議題に上げる選択が出ている（AgendaChoiceShown が真）");
        if (forceFailed) return Fail("期 16 に議案を立てられない（ForceDismissalMotion が偽）");
        if (!motionTexts.Contains("02 代表取締役の解職") || motionTexts.Contains("03 代表取締役の解職"))
            return Fail("期 16 の取締役会の解職の札の番号が見える順の 02 になっていない");
        if (boardLayouts.Exists(l => float.IsNaN(l.PlanTop))) return Fail("期 16 の板に年度計画の札が無い");
        foreach (var layout in boardLayouts)
        {
            var side = "（03 " + (layout.Dismissal ? "あり" : "なし") + "）";
            var expectedTop = BoardView.LastTermPlanTop(layout.Dismissal);
            if (Math.Abs(layout.PlanTop - expectedTop) > 0.01f)
                return Fail("期 16 の板の年度計画の札の上端 " + layout.PlanTop + " が式の上端 " + expectedTop + " と違う" + side);
            var expectedCards = 2 + (layout.Dismissal ? 1 : 0);
            if (layout.Cards != expectedCards)
                return Fail("期 16 の板の札が " + layout.Cards + " 件（報告・年度計画" + (layout.Dismissal ? "・解職" : string.Empty) + "で " + expectedCards + " 件のはず・取締役会待ちの札が出ていないか）" + side);
            if (layout.Guide) return Fail("期 16 の板に案内の要素が出ている" + side);
        }
        var bottoms = new List<string>();
        foreach (var withDismissal in new[] { false, true })
        {
            var bottom = BoardView.LastTermPlanBottom(withDismissal);
            if (bottom > ShelfBottomLimit)
                return Fail("期 16 の年度計画の下端 " + bottom + " が shelf の高さ " + ShelfBottomLimit + " を超える（03 " + (withDismissal ? "あり" : "なし") + "）");
            bottoms.Add("03 " + (withDismissal ? "あり" : "なし") + " " + bottom);
        }
        _note = "期 1: 必要な手続き " + firstRequired.Length + " 件・左の議題 " + firstLeft.Length + " 件（方針を含む）・声の議題を出せる・期 16 を開いた会議: 左の議題 " + lastOpenLeft.Length + " 件（方針なし）・声の議題は出せない（会議の画面は作れないので、出せるかの関数で見た）・期 16 を閉じた取締役会: 必要な手続き " + lastClosedRequired.Length + " 件・見出し「" + expectedHeading + "」・改定議案の字 0 件・解職の札は 02（議案を立てて見た）・事務所の声の選択: 期 1 は出せる・期 16 は出ない（関数で見た）・期 16 の板（03 なし・あり）: 札は報告と年度計画（03 あり版は解職を足す）・待ちの稟議の札とチュートリアルの札は出ない・年度計画の上端は式どおり・下端 " + string.Join(" / ", bottoms) + "（待ちの件数には依らない・392 以内）・この板の待ちの稟議は " + string.Join("・", boardLayouts.ConvertAll(l => l.Waiting.ToString())) + " 件（札は出ない）";
        return true;
    }

    private static bool CheckDebugTermGate()
    {
        if (DebugTerm.Allowed(true, "won") || DebugTerm.Allowed(true, "unfinished")) return Fail("UNITYROOM の定義があるのに起動語で有効になる");
        if (!DebugTerm.Allowed(false, "won") || !DebugTerm.Allowed(false, "unfinished")) return Fail("UNITYROOM の定義が無く起動語 won・unfinished があるのに無効になる");
        if (DebugTerm.Allowed(false, "xyz") || DebugTerm.Allowed(false, "") || DebugTerm.Allowed(false, null)) return Fail("起動語の値が won・unfinished 以外なのに有効になる");
        if (DebugTerm.Requested) return Fail("バッチの起動（-opts なし）で有効になっている");
        _note = "判定の表 6 通り・バッチは無効";
        return true;
    }
}

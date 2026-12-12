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
    // 見込みの一言（Proposal.Forecast）が行の向き（Proposal.ForecastLines）と食い違わない（H1）。行の向きは書式の語（「：有利」「：不利」「（不利）」）で数え、一言の「なし」と矛盾したら落とす。2 つのシードで有利の行が 1 件も無いときも落とす（空で通らないように）
    private static bool CheckForecastSummaryDirections()
    {
        var favorableCases = 0;
        var unfavorableCases = 0;
        foreach (var seed in new[] { SeedA, SeedB })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            foreach (var proposal in ProposalBridge.Build())
            {
                // 一言の見出し（有利な見込み：・／不利：）が変われば、下の「なし」の判定は空で通るので、先に形を確かめて落とす
                if (!proposal.Forecast.StartsWith("有利な見込み：", StringComparison.Ordinal) || !proposal.Forecast.Contains("／不利："))
                    return Fail("シード " + seed + " の " + proposal.Number + " の一言の見出しが (z4) の前提と違う: " + proposal.Forecast);
                var favorable = false;
                var unfavorable = false;
                foreach (var line in proposal.ForecastLines)
                {
                    if (line.Contains("：有利")) favorable = true;
                    if (line.Contains("：不利") || line.EndsWith("（不利）", StringComparison.Ordinal)) unfavorable = true;
                }
                if (favorable) favorableCases++;
                if (unfavorable) unfavorableCases++;
                if (favorable && proposal.Forecast.Contains("有利な見込み：なし"))
                    return Fail("シード " + seed + " の " + proposal.Number + " は有利の行があるのに一言が「有利な見込み：なし」: " + proposal.Forecast);
                if (unfavorable && proposal.Forecast.Contains("／不利：なし"))
                    return Fail("シード " + seed + " の " + proposal.Number + " は不利の行があるのに一言が「／不利：なし」: " + proposal.Forecast);
            }
        }
        if (favorableCases == 0) return Fail("2 つのシードの稟議に有利の行が 1 件も無い");
        _note = "有利の行の案件 " + favorableCases + " 件・不利の行の案件 " + unfavorableCases + " 件";
        return true;
    }

    // (z5) 取締役会の下の帯の右の主ボタン。根拠: docs/ui/screens/S08-board.md の C02（全議事終了後の主操作）・ui-policy 原則 4
    private static int _footerNextFirst;
    private static int _footerNextLater;
    private static int _footerNextLast;
    private static int _footerPendingHidden;
    private static int _footerAfterVote;
    private static int _footerWaiting;

    private static bool CheckNextFooterButton()
    {
        _footerNextFirst = _footerNextLater = _footerNextLast = _footerPendingHidden = _footerAfterVote = _footerWaiting = 0;
        var finished = false;
        var tried = 0;
        for (var seed = 1L; seed <= TermSeeds && !finished; seed++)
        {
            tried++;
            var result = FooterTermRun(seed, out var error);
            if (result < 0)
            {
                GameRun.ResetAll();
                return Fail("シード " + seed + ": " + error);
            }

            // 期 16 で本物の解職の議案が出て終わった種は「最終業績録へ」を見られないので、次の種へ（遊びの釣り合いで変わる・12/4 はシード 1 がそう）
            finished = result == 1 && _footerNextLast > 0;
        }

        GameRun.ResetAll();
        if (!finished) return Fail("シード 1〜" + TermSeeds + " のどれも期の途中の解任に終わらず、期 16 まで進まなかった");
        if (_footerNextLater == 0 || _footerPendingHidden == 0 || _footerNextLast == 0)
            return Fail("板の確かめの件数が 0 の項目がある（期 2〜15 の次の期へ" + _footerNextLater + "・採決の途中で出ない " + _footerPendingHidden + "・期 16 の業績録へ " + _footerNextLast + "）");
        _note = "試したシード " + tried + " 件・期 1 の次の期へ " + _footerNextFirst + " 回・期 2〜15 の次の期へ " + _footerNextLater + " 回・採決の途中で出ない " + _footerPendingHidden + " 回・採決の後に出る " + _footerAfterVote + " 回・期 16 の業績録へ " + _footerNextLast + " 回・取締役会待ちの稟議を窓口で閉じた " + _footerWaiting + " 件";
        return true;
    }

    // 1 シードの期 1〜16。1＝期 16 まで進んで終わった、0＝期の途中の解任で終わった、-1＝失敗（理由は error）。
    // 期 16 だけ採決を 1 件立てる: 採決の途中の板と採決の後の板を見るため。期 1〜15 は出た採決だけを見る（解任は終わりになるので、わざと立てない）
    private static int FooterTermRun(long seed, out string error)
    {
        error = null;
        GameRun.ResetAll();
        GameRun.StartNew(seed, GameRun.ShortTermPeriods);
        for (var period = 1; period <= GameRun.ShortTermPeriods; period++)
        {
            TermDecide();
            if (!HqProposalView.TryClosePeriod())
            {
                error = "シード " + seed + "・期 " + GameRun.PeriodNumber + " を閉じられない（期の状態 " + GameRun.Phase + "）";
                return -1;
            }

            // IsLastTermPeriod は閉じた後（Closed）のときだけ真（GameRun.cs の定義）。閉じる前に読むと期 16 が期 1〜15 の扱いになる
            var last = GameRun.IsLastTermPeriod;
            var where = "シード " + seed + "・期 " + GameRun.PeriodNumber;
            var label = BoardView.NextLabel(GameRun.PeriodNumber, last);

            if (!(AppHeader.Plan is { MotionPending: true }))
            {
                if (!CheckFooterButton(where + "・採決なし", !last, false, label, out error)) return -1;
                if (last && !CoreLoop.ForceDismissalMotion(GameRun.PendingWorld))
                {
                    error = where + " に議案を立てられない（ForceDismissalMotion が偽）";
                    return -1;
                }
            }

            if (AppHeader.Plan is { MotionPending: true })
            {
                if (!CheckFooterButton(where + "・採決の途中", !last, true, null, out error)) return -1;
                GameRun.ResolveDismissal();
                if (GameRun.Phase == GameRun.PhaseKind.Ended) return last ? 1 : 0;
                if (!CheckFooterButton(where + "・採決の後", !last, !last, label, out error)) return -1;
                _footerAfterVote++;
            }

            if (last)
            {
                if (!GameRun.CloseBoardAtTermEnd() || GameRun.Phase != GameRun.PhaseKind.Ended)
                {
                    error = where + " の取締役会を閉じても終わらない（期の状態 " + GameRun.Phase + "）";
                    return -1;
                }

                return 1;
            }

            if (!GameRun.CanAdvance)
            {
                error = where + " の後に次の期へ進めない（CanAdvance が偽・期の状態 " + GameRun.Phase + "）";
                return -1;
            }

            GameRun.Advance();
        }

        error = "期 " + GameRun.ShortTermPeriods + " まで進まなかった";
        return -1;
    }

    // 報告と改定議案の記録は、記録の関数（RecordReport・PassRevision）が画面の送りとアニメーションを伴うため、記録の欄を直接置く。取締役会待ちの稟議は画面の関数（DecideWaiting）を呼ぶ。
    // 下の帯の右の主ボタンの字は、閉じた数・議事の数・採決の有無を BoardView.NextButtonWord に渡した答えと、画面の字が一致するかを見る。want が null のときは主ボタンが出ないことを見る
    private static bool CheckFooterButton(string where, bool revisionDecided, bool motionView, string want, out string error)
    {
        error = null;
        var board = new BoardView(() => { });
        var type = typeof(BoardView);
        SetBoardMember(board, type, "_reportRecorded", true);
        if (revisionDecided && Array.Exists(BoardView.RequiredAgendaTitles(), title => title.StartsWith("02", StringComparison.Ordinal))) SetBoardMember(board, type, "_decision", Enum.Parse(BoardNestedType(type, "BoardDecision"), "Passed"));
        SetBoardMember(board, type, "_motionView", motionView);
        if (BoardView.WaitingAgendaShown)
        {
            var decide = BoardMethod(type, "VoteWaiting");
            foreach (var id in ProposalBridge.BoardWaitingItems().ConvertAll(item => item.Id))
            {
                decide.Invoke(board, new object[] { id });
                _footerWaiting++;
            }

            if (ProposalBridge.BoardWaitingItems().Count > 0)
            {
                error = where + "・取締役会待ちの稟議が窓口で閉じられない（残り " + ProposalBridge.BoardWaitingItems().Count + " 件）";
                return false;
            }
        }

        BoardMethod(type, "RefreshAll").Invoke(board, null);
        var closed = (int)BoardMethod(type, "ClosedCount").Invoke(board, null);
        var total = (int)BoardMethod(type, "TotalAgendaCount").Invoke(board, null);
        var pending = AppHeader.Plan is { MotionPending: true };
        var expected = BoardView.NextButtonWord(closed, total, pending);
        // 撤回した字（次期を始める）は採決の途中・後の板に出ない。「へ」で終わる字と同じく見る（完全一致でも含むでも落とす）
        var shown = board.Root.Query<Button>(className: "board__footer-primary").ToList().ConvertAll(button => button.text).FindAll(text => text.EndsWith("へ", StringComparison.Ordinal) || text.Contains("次期を始める", StringComparison.Ordinal));
        var counts = "閉じた " + closed + "/" + total + "・採決 " + (pending ? "あり" : "なし");
        if (want == null)
        {
            if (expected != null || shown.Count > 0)
            {
                error = where + "・採決が残るのに主ボタンが出ている（" + counts + "・字「" + string.Join("・", shown) + "」）";
                return false;
            }

            _footerPendingHidden++;
            return true;
        }

        if (pending || closed != total)
        {
            error = where + "・全議事を閉じた板のはずが（" + counts + "）";
            return false;
        }

        if (expected != want)
        {
            error = where + "・判定の字が「" + expected + "」（想定「" + want + "」・" + counts + "）";
            return false;
        }

        if (shown.Count != 1 || shown[0] != want)
        {
            error = where + "・下の帯の右の主ボタンに「" + want + "」が出ない（出ているのは「" + string.Join("・", shown) + "」・" + counts + "）";
            return false;
        }

        if (want == "最終業績録へ") _footerNextLast++;
        else if (GameRun.PeriodNumber == 1) _footerNextFirst++;
        else _footerNextLater++;
        return true;
    }

    // Assembly-CSharp-Editor からは BoardView の private が見えないので反射で触る（RulesBoardFlowCheck の InvokeBoardStatic と同じ）。名前が変わったら MissingMemberException で赤になる
    private static void SetBoardMember(BoardView board, Type type, string name, object value)
    {
        var field = type.GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("BoardView." + name + " が無い（GameRunCheck の (z5) を直す）");
        field.SetValue(board, value);
    }

    private static MethodInfo BoardMethod(Type type, string name) =>
        type.GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("BoardView." + name + " が無い（GameRunCheck の (z5) を直す）");

    private static Type BoardNestedType(Type type, string name) =>
        type.GetNestedType(name, BindingFlags.NonPublic) ?? throw new MissingMemberException("BoardView." + name + " が無い（GameRunCheck の (z5) を直す）");

    // (z6) 期 1 の本社の机・閉じた後の新聞（表の頁だけ）・取締役会の字に、昨年・前年・去年・前回と数字つきの 6年度 が無い（(z2) と同じ集め方）。
    // 議長の発言は背景の読み込みの後に開くので字の走査には出ない。その自動の開き（ChairWarning.NoticeStanding）と経営会議の結果の塊（MeetingController.AnnualResultShown）は、期 1 で偽・真になる値で真の側も確かめる。根拠 docs/core/fiscal-plan.md:24
    private static bool CheckFirstPeriodNoPriorYearWords()
    {
        var banned = new[] { "昨年", "前年", "去年", "前回" };
        // 「6年度末」は年度計画の基準（1 年目も判定する 392b3899・期 1 の下の帯「全国シェア 6年度末 28.5%」）で、前の年を遊んだ前提の語ではない
        var priorYear = new Regex(@"(?<!\d)6年度(?!末)");
        var shown = new List<string>();
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            shown.AddRange(ViewTexts(new HqProposalView(() => { }).Root));
            TermDecide();
            if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + ": 期 1 を閉じられない（期の状態 " + GameRun.Phase + "）");
            shown.AddRange(ViewTexts(new NewspaperView().Root));
            shown.AddRange(ViewTexts(new BoardView(() => { }).Root));
        }

        var hits = shown.Where(text => banned.Any(word => text.Contains(word)) || priorYear.IsMatch(text)).ToList();
        if (hits.Count > 0) return Fail("期 1 の字に前の年を前提にする語が出ている: " + string.Join(" / ", hits.Take(3).ToArray()));

        GameRun.ResetAll();
        GameRun.StartNew(1L, GameRun.ShortTermPeriods);
        var stage = AppHeader.Plan?.Stage ?? 0;
        var judged = AppHeader.Plan?.JudgedYears ?? 0;
        if (ChairWarning.NoticeStanding(stage)) return Fail("期 1 に予告が立っている（段 " + stage + "）");
        if (MeetingController.AnnualResultShown(judged)) return Fail("期 1 に判定済みの年度がある（判定の数 " + judged + "）");
        if (MeetingController.FirstAgendaPresidentText(MeetingController.AnnualResultShown(judged)) != "年度計画を見て決めよう。「確認」まで直せる。")
            return Fail("期 1 の社長の一言が結果の塊の無い版でない");

        if (!ChairWarning.NoticeStanding(2) || ChairWarning.NoticeStanding(1)) return Fail("予告の段の判定の表が違う（段 1 は偽・段 2 は真のはず）");
        if (!MeetingController.AnnualResultShown(1) || MeetingController.AnnualResultShown(0)) return Fail("結果の塊の判定の表が違う（判定 0 は偽・判定 1 は真のはず）");
        if (MeetingController.FirstAgendaPresidentText(true) != "目標の結果も見て決めよう。「確認」まで直せる。") return Fail("結果の塊のある社長の一言が違う");

        _note = "字 " + shown.Count + " 件（シード " + TermSeeds + " 件・新聞は表の頁だけ）に禁止語 0 件・期 1 の予告の段 " + stage + "・判定の数 " + judged + "（どちらも期 1 で偽）・判定の表の真の側も確かめた";
        return true;
    }

    // 会議の右の紙の 1 回ぶん（期を閉じた直後の経営会議）。閉じた年度の柱は年度末の期だけあり、それ以外は null
    private sealed class MeetingVisit
    {
        public long Seed;
        public int Period;
        public FiscalPlanView Plan;
        public List<string> Texts;
        public FiscalPillarView[] Pillars;
    }

    // 期 1〜16 を、シードごとに決裁・閉期して、閉じた直後の経営会議の右の紙の字を読む。期 16 の後は次の期へ進めないので止める
    private static bool CollectMeetingVisits(List<MeetingVisit> visits, out string error)
    {
        error = null;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            for (var period = 1; period <= GameRun.ShortTermPeriods; period++)
            {
                TermDecide();
                if (!HqProposalView.TryClosePeriod())
                {
                    error = "シード " + seed + "・期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）";
                    GameRun.ResetAll();
                    return false;
                }

                var plan = AppHeader.Plan;
                if (plan == null)
                {
                    error = "シード " + seed + "・期 " + period + " の年度計画が無い";
                    GameRun.ResetAll();
                    return false;
                }

                visits.Add(new MeetingVisit { Seed = seed, Period = period, Plan = plan, Texts = MeetingSideTexts(), Pillars = MeetingController.LastClosedYearPillars() });
                if (plan.MotionPending || period == GameRun.ShortTermPeriods) break;
                if (!GameRun.CanAdvance)
                {
                    error = "シード " + seed + "・期 " + period + " の後に次の期へ進めない（期の状態 " + GameRun.Phase + "）";
                    GameRun.ResetAll();
                    return false;
                }

                GameRun.Advance();
            }
        }

        GameRun.ResetAll();
        return true;
    }

    // 経営会議の右の紙（MeetingController.BuildInitialSide・private）の字。BuildInitialSide は今の期の状態だけを読み、フィールドは既定値で足りるので、Unity の Awake を通さずに組む
    private static List<string> MeetingSideTexts()
    {
        var side = typeof(MeetingController).GetMethod("BuildInitialSide", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("MeetingController.BuildInitialSide が無い（GameRunCheck の (z60) を直す）");
        var meeting = System.Runtime.CompilerServices.RuntimeHelpers.GetUninitializedObject(typeof(MeetingController));
        return ViewTexts((VisualElement)side.Invoke(meeting, null));
    }

    // (z60) 会議の右の紙の年度と残りの期: 期 1〜16 の経営会議で、年度計画の年は次の期の年（Core の年の位置と暦が一致）、残りの期は QuartersToJudgment と一致（暦の式とも一致）、結果の見出しの年は年度末の期なら閉じた年・それ以外は前の年、判定済みの年度が無い期には結果の見出しが出ない。期 9 と期 13 を確かめる
    // 根拠: タスク 20261109-ae96ac2f（F7・P1-1）・docs/core/fiscal-plan.md:20（期の位置の対応）
    private static bool CheckMeetingPaperYearsAndRemaining()
    {
        var visits = new List<MeetingVisit>();
        if (!CollectMeetingVisits(visits, out var error)) return Fail(error);
        var failures = new List<string>();
        foreach (var visit in visits)
        {
            var period = visit.Period;
            var plan = visit.Plan;
            var where = "シード " + visit.Seed + "・期 " + period;
            if (GameRun.YearOfIndex(plan.NextYearIndex) != GameRun.YearOf(period + 1)) failures.Add(where + ": 次の期の年の位置が暦と違う");
            var resultPlanLine = GameRun.YearOf(period + 1) + "年度計画 あと" + plan.QuartersToJudgment + "Q"; // af593172 で紙の字を「期」から「Q」に
            if (!visit.Texts.Contains(GameRun.YearOf(period + 1) + "年度計画") && !visit.Texts.Contains(resultPlanLine)) failures.Add(where + ": 年度計画の見出しが次の期の年でない");
            var calendarRemaining = GameRun.QuarterOf(period) == 4 ? 4 : 4 - GameRun.QuarterOf(period);
            if (plan.QuartersToJudgment != calendarRemaining) failures.Add(where + ": Core の残りの期 " + plan.QuartersToJudgment + " が暦の " + calendarRemaining + " と違う");
            // 折り返しの改行は取り方で落ちることがあるので、改行を除いて比べる
            if (!visit.Texts.Any(t => t.Replace("\n", string.Empty) == "年度末の判定まであと" + plan.QuartersToJudgment + "四半期") && !visit.Texts.Contains(resultPlanLine)) failures.Add(where + ": 残りの期の字が QuartersToJudgment（" + plan.QuartersToJudgment + "）と違う（出ている字: " + string.Join(" / ", visit.Texts.Where(t => t.Contains("判定まで") || t.Contains("あと"))).Replace("\n", "⏎") + "）");
            if (MeetingController.AnnualResultShown(plan.JudgedYears))
            {
                var resultYear = GameRun.QuarterOf(period) == 4 ? GameRun.YearOf(period) : GameRun.YearOf(period) - 1;
                if (GameRun.YearOfIndex(plan.NextYearIndex - 1) != resultYear) failures.Add(where + ": 結果の年の位置が暦と違う");
                var verdict = plan.LastVerdict >= 0 ? AppHeader.VerdictWord(plan.LastVerdict) : "—";
                if (!visit.Texts.Contains(resultYear + "年度の結果：" + verdict)) failures.Add(where + ": 結果の見出しが「" + resultYear + "年度の結果：" + verdict + "」でない");
            }
            else if (visit.Texts.Any(text => text.Contains("年度の結果"))) failures.Add(where + ": 判定済みの年度が無いのに結果の見出しが出ている");
        }

        var periods = visits.Select(visit => visit.Period).ToList();
        if (!periods.Contains(9) || !periods.Contains(13)) return Fail("期 9 と期 13 の経営会議を確かめられなかった");
        if (failures.Count > 0) return Fail(failures.Count + " 件・" + string.Join(" / ", failures.Take(3).ToArray()));
        _note = "経営会議 " + visits.Count + " 回（シード " + TermSeeds + " 件・期 1〜16）で年度計画の年・残りの期・結果の見出しが Core と暦の両方に一致";
        return true;
    }

    // (z61) 会議の右の紙の柱の字: 結果の塊のある経営会議（次の年度の間ずっと）は、最後に閉じた年度の柱から目標の％と達成・ぎりぎり・未達を Core の値で出す。固定の 72%・91% を出さない。期 9 と期 13 の結果の見出しは違う
    // 根拠: タスク 20261109-ae96ac2f（F7）・FiscalPlanParams.AchievedAt・MissBelow（判定の境）・docs/core/fiscal-plan.md:24（慣らしの年は判定しない）
    private static bool CheckMeetingPaperPillars()
    {
        var visits = new List<MeetingVisit>();
        if (!CollectMeetingVisits(visits, out var error)) return Fail(error);
        var failures = new List<string>();
        var circled = new[] { "①", "②" };
        var readable = 0;
        foreach (var visit in visits.Where(item => MeetingController.AnnualResultShown(item.Plan.JudgedYears)))
        {
            var where = "シード " + visit.Seed + "・期 " + visit.Period;
            var pillars = visit.Pillars;
            if (pillars == null)
            {
                failures.Add(where + "：閉じた年度の柱が読めない");
                continue;
            }
            if (pillars.Length == 1 && visit.Texts.Any(text => text.StartsWith("目標②", StringComparison.Ordinal)))
                failures.Add(where + "：慣らしの年の結果に目標②が出ている");
            for (var slot = 0; slot < 2 && slot < pillars.Length; slot++)
            {
                var pillar = pillars[slot];
                var label = "目標" + circled[slot] + " " + AppHeader.PillarName(pillar.Id);
                if (!visit.Texts.Contains(label)) failures.Add(where + ": 柱の名「" + label + "」が無い");
                var value = "—";
                if (pillar.ForecastValid)
                {
                    var pct = CoreLoop.FxValueOf(pillar.Achievement.Raw);
                    var verdictCode = pct >= FiscalPlanParams.AchievedAt ? 0 : pct >= FiscalPlanParams.MissBelow ? 1 : 2;
                    value = (int)pct + "%　" + AppHeader.VerdictWord(verdictCode);
                    readable++;
                }

                if (!visit.Texts.Contains(value)) failures.Add(where + ": 柱の字「" + value + "」が無い");
            }

        }

        string HeadingOf(int period) => visits.Where(item => item.Period == period).Select(item => item.Texts.FirstOrDefault(text => text.Contains("年度の結果"))).FirstOrDefault();
        var heading9 = HeadingOf(9);
        var heading13 = HeadingOf(13);
        if (heading9 == null || heading13 == null || heading9 == heading13) failures.Add("期 9 と期 13 の結果の見出しが同じか無い（" + heading9 + " / " + heading13 + "）");
        if (readable == 0) return Fail("年度末の経営会議で柱の達成度を読めた期が無い（％の字を確かめられない）");
        if (failures.Count > 0) return Fail(failures.Count + " 件・" + string.Join(" / ", failures.Take(3).ToArray()));
        _note = "柱の字 " + readable + " 件（年度末の経営会議・Core の達成度）と「—」の期・期 9「" + heading9 + "」・期 13「" + heading13 + "」";
        return true;
    }

    // (z7) 開始の確認・タイトル・エンディングの勝ち／準備の文に、会社設立・就任・創業の・創業から・標準開業・創業の4年が出ない。開始の確認とタイトルは字（ViewTexts）を集め、エンディングの文は private の定数と関数を反射で読む（(z5) と同じ流儀）。オープニングは対象外（「あけぼの通信、創業。」は過去の物語）
    private static bool CheckOnboardingWords()
    {
        var banned = new[] { "会社設立", "就任", "創業の", "創業の4年", "創業から", "標準開業" };
        GameRun.ResetAll();
        GameRun.StartNew(1L, GameRun.ShortTermPeriods);
        var shown = new List<string>();
        shown.AddRange(ViewTexts(new FoundingView(() => { }, () => { }).Root));
        shown.AddRange(ViewTexts(new TitleView(() => { }, () => { }, () => { }).Root));
        var won = typeof(EndingView).GetField("WonLines", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMemberException("EndingView.WonLines が無い（GameRunCheck の (z7) を直す）");
        var unfinished = typeof(EndingView).GetMethod("UnfinishedLines", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMemberException("EndingView.UnfinishedLines が無い（GameRunCheck の (z7) を直す）");
        shown.AddRange((string[])won.GetValue(null));
        shown.AddRange((string[])unfinished.Invoke(null, new object[] { 0 }));
        var hits = shown.Where(text => banned.Any(word => text.Contains(word))).ToList();
        if (hits.Count > 0) return Fail("開始の確認・タイトル・エンディングの字に前の言い方が出ている: " + string.Join(" / ", hits.Take(3).ToArray()));
        _note = "字 " + shown.Count + " 件（開始の確認・タイトル・エンディングの勝ち／準備の文）に禁止語 0 件";
        return true;
    }

    // (z8) 取締役会の「次の期の判断待ちは N 件です」は、次の期の机の未決の件数と同じ。期を閉じた後（PendingWorld がある間）に板の件数を読み、Advance の後の机の件数と突き合わせる。
    private static bool CheckBoardNextCountMatchesDesk()
    {
        var compared = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            for (var period = 1; period <= 4; period++)
            {
                TermDecide();
                if (!HqProposalView.TryClosePeriod()) return Fail("シード " + seed + "・期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）");
                if (AppHeader.Plan is { MotionPending: true }) break;
                var onBoard = ProposalBridge.NextPeriodDecidableCount();
                if (!GameRun.CanAdvance) return Fail("シード " + seed + "・期 " + period + " の後に次の期へ進めない");
                GameRun.Advance();
                var onDesk = HqProposalView.PendingProposalCount;
                if (onBoard != onDesk) return Fail("シード " + seed + "・期 " + period + " の取締役会の「次の期の判断待ち」が " + onBoard + " 件で、次の期の机の未決が " + onDesk + " 件");
                compared++;
            }
        }

        GameRun.ResetAll();
        if (compared == 0) return Fail("突き合わせが 0 件（議案が出る期ばかりで進めなかった）");
        _note = "突き合わせ " + compared + " 回（シード " + TermSeeds + " 件・期 1〜4）で板の件数と机の件数が一致";
        return true;
    }

    // (z9) 机で最初の稟議を開いた画面に稟議の紙（hqProposalPaper）があり、「下に続きがあります」の印が無い。紙が無いと印の検査が空振りで通るので、紙を先に見る。印の部品（名前 hqPaperContinuation）は G3 塊 A で消えたので、この検査は再び出ないことの見張りで、名前でも字でも見る
    private static bool CheckDeskHasNoContinuationMark()
    {
        var opened = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var view = new HqProposalView(() => { });
            var first = HqSharedProposals().Find(proposal => !proposal.Completed);
            if (first == null) return Fail("シード " + seed + " に決裁待ちの稟議が無い");
            HqSet(view, "_selected", first);
            HqMethod("ShowDesk").Invoke(view, null);
            if (view.Root.Q<VisualElement>("hqProposalPaper") == null)
                return Fail("シード " + seed + " の " + first.Number + " を開いた机に稟議の紙（hqProposalPaper）が作られていない");
            if (view.Root.Q<VisualElement>("hqPaperContinuation") != null || ViewTexts(view.Root).Exists(text => text.Contains("下に続きがあります")))
                return Fail("シード " + seed + " の " + first.Number + " を開いた机に「下に続きがあります」の印が出ている");
            opened++;
        }

        GameRun.ResetAll();
        _note = "シード " + TermSeeds + " 件の最初の稟議 " + opened + " 件を開いた机に印が無い";
        return true;
    }

    // (z65) 合議の印: 机の稟議の紙に「合議」の見出しと、Core の合議（起案者本人を除く）と同じ数の「部署 氏名 役職：賛成／留保／懸念」の行が出る（懸念には「（根拠：〇〇の見込み）」が付く）
    private static bool CheckConsultationMarks()
    {
        var shown = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var g = GameRun.World.Governance;
            foreach (var proposal in HqSharedProposals().FindAll(x => !x.Completed && x.CoreId != 0))
            {
                var p = g.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
                if (p == null) return Fail("シード " + seed + " の " + proposal.Number + " が Core に無い");
                var expected = p.Consultations.FindAll(c => c.OfficerId != p.DrafterOfficerId);
                if (proposal.ConsultationLines.Length != expected.Count) return Fail("シード " + seed + " の " + proposal.Number + " の合議の行 " + proposal.ConsultationLines.Length + " が Core の " + expected.Count + " と違う");
                for (var i = 0; i < expected.Count; i++)
                    if (!System.Text.RegularExpressions.Regex.IsMatch(proposal.ConsultationLines[i], "：" + ProposalBridge.VerdictWord(expected[i].Verdict) + "(（根拠：[^）]+の見込み）)?$")) return Fail("シード " + seed + " の " + proposal.Number + " の合議の行「" + proposal.ConsultationLines[i] + "」の賛否が Core と違う");
                if (expected.Count == 0 || shown > 0) continue;
                var view = new HqProposalView(() => { });
                HqSet(view, "_selected", proposal);
                HqMethod("ShowDesk").Invoke(view, null);
                var texts = ViewTexts(view.Root);
                // 行は紙の幅で折り返して複数の字に分かれるので、続けた字で探す
                var joined = string.Concat(texts);
                // 画面の字は Terms の言い換えの後（合議→相談・懸念→心配）
                var heading = Terms.Convert("合議");
                var missing = proposal.ConsultationLines.FirstOrDefault(line => !joined.Contains(Terms.Convert(line)));
                if (!texts.Contains(heading) || missing != null)
                    return Fail("シード " + seed + " の " + proposal.Number + " を開いた紙に合議の" + (texts.Contains(heading) ? "行「" + missing + "」" : "見出し") + "が出ない（紙の字 " + texts.Count + " 件）");
                shown++;
            }
        }
        GameRun.ResetAll();
        if (shown == 0) return Fail("合議のある稟議が 1 件も無い（紙の検査が空振り）");
        _note = "シード 1〜" + TermSeeds + " の机の稟議の合議の行が Core の印（起案者を除く）と数・賛否で一致し、開いた紙に「合議」と行が出る";
        return true;
    }

    // (z10) 見込みの行の列（名前・評価・値）を組み直した文字列が、見込みの文字列（一言と (z4) が読む行）と全件一致し、評価は得る物・払う物・危うさの行だけに付く。評価の無い行は「名前：値」
    private static bool CheckForecastRowsMatchLines()
    {
        var checkedRows = 0;
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            foreach (var proposal in ProposalBridge.Build())
            {
                if (proposal.ForecastRows.Length != proposal.ForecastLines.Length)
                    return Fail("シード " + seed + " の " + proposal.Number + " は列の行数 " + proposal.ForecastRows.Length + " と文字列の行数 " + proposal.ForecastLines.Length + " が違う");
                for (var i = 0; i < proposal.ForecastRows.Length; i++)
                {
                    var row = proposal.ForecastRows[i];
                    // 評価は得る物・払う物・危うさの行だけ（見込みの幅と内訳は評価なし・ringi-spec §2.4 の末尾）
                    var rated = row.Section != Carrier.Core.Governance.ForecastSection.Detail && row.Kind != Carrier.Core.Governance.ForecastRowKind.Range;
                    if (string.IsNullOrEmpty(row.Name) || string.IsNullOrEmpty(row.Value) || rated == string.IsNullOrEmpty(row.Rating))
                        return Fail("シード " + seed + " の " + proposal.Number + " の " + (i + 1) + " 行目の名前・評価・値が段と合わない（" + row.Section + "・" + row.Kind + "・評価「" + row.Rating + "」）");
                    var rebuilt = row.Rating.Length == 0
                        ? row.Name + "：" + row.Value
                        : row.Name + "：" + row.Rating + "（" + row.Value + "）";
                    if (rebuilt != proposal.ForecastLines[i])
                        return Fail("シード " + seed + " の " + proposal.Number + " の " + (i + 1) + " 行目が一致しない: 組み直し「" + rebuilt + "」・文字列「" + proposal.ForecastLines[i] + "」");
                    checkedRows++;
                }
            }
        }

        GameRun.ResetAll();
        if (checkedRows == 0) return Fail("見込みの行が 0 件");
        _note = "シード " + TermSeeds + " 件の全稟議・見込みの行 " + checkedRows + " 行が一致";
        return true;
    }

    // (z76) unityroom 版の年度計画の紙の 2 行（上場までの道のり・解職までの段階）。数は FiscalPlanView から作り、未達の年度があれば準備の途中、段階ごとに次に起きることを言う。通常の始め方では出さない（20261205-bbbb5d8e）
    private static bool CheckShowcaseRoadLines()
    {
        GameRun.ResetAll();
        GameRun.StartNew(GameRun.Start.Unityroom(SeedA));
        var plan = AppHeader.Plan;
        var start = AppHeader.ShowcaseRoadLines(plan);
        if (start.Length != 2 || !start[0].Contains("1年目は慣らし") || !start[1].StartsWith("解職まで　平常", StringComparison.Ordinal))
            return Fail("期 1 の 2 行が想定と違う: " + string.Join("／", start));
        var cases = new (int judged, int missed, int stage, string road, string dismissal)[]
        {
            (3, 0, 0, "達成 2 / 3", "平常"),
            (2, 1, 2, "準備の途中", "次の年度末も未達なら"),
            (3, 1, 3, "準備の途中", "この年度末も未達なら"),
            (3, 2, 4, "準備の途中", "議案が出ています"),
        };
        foreach (var c in cases)
        {
            var view = new FiscalPlanView { JudgedYears = c.judged, MissedYears = c.missed, Stage = c.stage };
            var lines = AppHeader.ShowcaseRoadLines(view);
            if (lines.Length != 2 || !lines[0].Contains(c.road) || !lines[1].Contains(c.dismissal))
                return Fail("判定 " + c.judged + "・未達 " + c.missed + "・段階 " + c.stage + " の 2 行: " + string.Join("／", lines));
        }
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var normal = AppHeader.ShowcaseRoadLines(AppHeader.Plan);
        GameRun.ResetAll();
        if (normal.Length != 0) return Fail("通常の始め方でも出た: " + string.Join("／", normal));
        _note = "期 1「" + string.Join("／", start) + "」・段階 4 通り";
        return true;
    }

    // (z75) 減収・費用の行に負の額が出ず（負は増収・費用減の正の額で有利）、未決の同じ料金の競合の一言は相手の番号を持ち「承認できません」と言わない（muse の通しプレイ・20261205-dd90216c）
    private static bool CheckForecastSignsAndRivalText()
    {
        var flipped = new List<string>();
        var rivals = new List<string>();
        var prices = new List<string>();
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            foreach (var proposal in ProposalBridge.Build())
            {
                foreach (var row in proposal.ForecastRows)
                {
                    var negative = row.Value.StartsWith(Delta.Minus, StringComparison.Ordinal) || row.Value.StartsWith("-", StringComparison.Ordinal);
                    if ((row.Name == "減収" || row.Name == "費用") && negative)
                        return Fail("シード " + seed + " の " + proposal.Shown + " に負の額の行: " + row.Name + "：" + row.Rating + "（" + row.Value + "）");
                    if ((row.Name == "増収" || row.Name == "削減できる費用") && negative)
                        return Fail("シード " + seed + " の " + proposal.Shown + " の " + row.Name + " が負か不利: " + row.Rating + "（" + row.Value + "）");
                    if (row.Name == "増収" || row.Name == "削減できる費用") flipped.Add(seed + "/" + proposal.Shown + " " + row.Name);
                }
                foreach (var line in proposal.ContentLines)
                {
                    if (!line.StartsWith("料金：", StringComparison.Ordinal)) continue;
                    if (!Regex.IsMatch(line, @"\d→\d[\d.]*ドル（(値上げ|値下げ|据え置き)）$"))
                        return Fail("シード " + seed + " の " + proposal.Shown + " の料金の行に今→後と向きが無い: " + line);
                    prices.Add(seed + "/" + proposal.Shown + "「" + line + "」");
                }
                var rival = ProposalBridge.OpenPriceRivalText(proposal);
                if (rival == null) continue;
                if (rival.Contains("承認できません") || !Regex.IsMatch(rival, @"\S+-\d+-\d{3}"))
                    return Fail("シード " + seed + " の " + proposal.Shown + " の競合の一言が番号を持たないか承認できないと言う: " + rival);
                rivals.Add(seed + "/" + proposal.Shown + "「" + rival + "」");
            }
        }

        GameRun.ResetAll();
        if (prices.Count == 0) return Fail("料金の行が 0 件");
        _note = "増収・費用減 " + flipped.Count + " 行（" + string.Join("・", flipped.Take(3)) + "）・未決の競合 " + rivals.Count + " 件（" + string.Join("・", rivals.Take(3)) + "）・料金の行 " + prices.Count + " 件（" + string.Join("・", prices.Take(2)) + "）";
        return true;
    }

    // HqProposalView の private は Editor のアセンブリから見えないので反射で触る（BoardView の (z5) と同じ流儀）。名前が変わったら MissingMemberException で赤になる
    private static List<HqProposalView.Proposal> HqSharedProposals()
    {
        var field = typeof(HqProposalView).GetField("SharedProposals", BindingFlags.NonPublic | BindingFlags.Static) ?? throw new MissingMemberException("HqProposalView.SharedProposals が無い（GameRunCheck の (z9) を直す）");
        return (List<HqProposalView.Proposal>)field.GetValue(null);
    }

    private static void HqSet(HqProposalView view, string name, object value)
    {
        var field = typeof(HqProposalView).GetField(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("HqProposalView." + name + " が無い（GameRunCheck の (z9)〜(z12) を直す）");
        field.SetValue(view, value);
    }

    private static MethodInfo HqMethod(string name) =>
        typeof(HqProposalView).GetMethod(name, BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("HqProposalView." + name + " が無い（GameRunCheck の (z9)〜(z12) を直す）");

    // (z11) 判断待ちの箱の頁送り: 範囲と件数の字・左右の矢印の有無の純関数の表（画面の箱と同じ関数を読む）
    private static bool CheckTrayPagerTable()
    {
        var table = new[]
        {
            (page: 0, total: 6, range: "1–5 / 6件", previous: false, next: true),
            (page: 1, total: 6, range: "6–6 / 6件", previous: true, next: false),
            (page: 1, total: 20, range: "6–10 / 20件", previous: true, next: true),
            (page: 0, total: 3, range: "1–3 / 3件", previous: false, next: false),
            (page: 0, total: 0, range: "0件", previous: false, next: false),
            (page: 1, total: 5, range: "5件", previous: true, next: false),
        };
        foreach (var row in table)
        {
            var range = HqProposalView.TrayPagerRange(row.page, row.total, HqProposalView.TrayPageSize);
            var previous = HqProposalView.TrayPagerShowsPrevious(row.page);
            var next = HqProposalView.TrayPagerShowsNext(row.page, row.total, HqProposalView.TrayPageSize);
            if (range != row.range || previous != row.previous || next != row.next)
                return Fail("頁 " + row.page + "・件数 " + row.total + ": 字「" + range + "」・左 " + previous + "・右 " + next + "（想定「" + row.range + "」・左 " + row.previous + "・右 " + row.next + "）");
        }

        _note = "表の 6 行（1–5 / 6件・6–6 / 6件・6–10 / 20件・1–3 / 3件・0件・見本だけの頁 5件）が一致";
        return true;
    }

    // (z12) 下の帯の右の枠（主ボタン）: 紙を開いていない・紙を開いて判断が未選択・判断を選んだ・結果を表示中の 4 状態で、帯の字が想定どおり（判断を選んだときは決裁欄の判が重ね窓にある）。「次の提案を開く」は帯に出ない。状態は private を反射で揃える（(z9) と同じ流儀）
    private static bool CheckFooterMainButton()
    {
        var footerField = typeof(HqProposalView).GetField("_footer", BindingFlags.NonPublic | BindingFlags.Instance) ?? throw new MissingMemberException("HqProposalView._footer が無い（GameRunCheck の (z12) を直す）");
        var paperContent = typeof(HqProposalView).GetNestedType("PaperContent", BindingFlags.NonPublic) ?? throw new MissingMemberException("HqProposalView.PaperContent が無い（GameRunCheck の (z12) を直す）");
        var checkedStates = 0;
        for (var seed = 1L; seed <= 3; seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var view = new HqProposalView(() => { });
            var footer = (VisualElement)footerField.GetValue(view);
            var first = HqSharedProposals().Find(proposal => !proposal.Completed);
            if (first == null) return Fail("シード " + seed + " に決裁待ちの稟議が無い");

            HqSet(view, "_selected", null);
            HqMethod("ShowDesk").Invoke(view, null);
            var reason = FooterMismatch(footer, "紙を開いていない", new[] { "経営会議を開く" });

            HqSet(view, "_selected", first);
            HqSet(view, "_paperContent", Enum.Parse(paperContent, "Summary"));
            HqMethod("ShowDesk").Invoke(view, null);
            reason = reason ?? FooterMismatch(footer, "紙を開いて判断が未選択", new[] { "経営会議を開く" });

            HqSet(view, "_stagedDecision", HqProposalView.Decision.Approve);
            HqSet(view, "_paperContent", Enum.Parse(paperContent, "Decision"));
            HqMethod("ShowDesk").Invoke(view, null);
            // 判断を選んだら、押すのは重ね窓の決裁欄の判（hqSealTarget）。帯には押印を出さない（ur87 の最終確認「既読のように押印を自分で押す」）
            reason = reason ?? FooterMismatch(footer, "判断を選んだ", new[] { "経営会議を開く" });
            if (reason == null && view.Root.Q<VisualElement>("hqSealTarget") == null) reason = "判断を選んだ・決裁欄の判（hqSealTarget）が無い";

            HqSet(view, "_stagedDecision", HqProposalView.Decision.None);
            HqSet(view, "_showingResult", true);
            HqSet(view, "_resultDecision", HqProposalView.Decision.Approve);
            HqSet(view, "_paperPage", 0);
            HqSet(view, "_paperContent", Enum.Parse(paperContent, "Summary"));
            HqMethod("ShowDesk").Invoke(view, null);
            reason = reason ?? FooterMismatch(footer, "結果を表示中", new[] { "経営会議を開く" });

            if (reason != null) return Fail("シード " + seed + "・" + reason);
            checkedStates += 4;
        }

        GameRun.ResetAll();
        _note = "シード 1〜3 の 4 状態（" + checkedStates + " 回）で帯の字が想定どおり";
        return true;
    }

    // 帯の字（Button）が想定どおりか。違えば、どの状態で何が出ているかを返す（一致なら null）
    private static string FooterMismatch(VisualElement footer, string state, string[] want)
    {
        var shown = footer.Query<Button>().ToList().ConvertAll(button => button.text);
        if (shown.Count == want.Length && shown.TrueForAll(text => Array.IndexOf(want, text) >= 0)) return null;
        return state + "・帯の字が「" + string.Join("・", want) + "」でない（出ているのは「" + string.Join("・", shown) + "」）";
    }

    // (z84) 社長の頼みの新しい返り（ringi-spec §2.5）: 同じ地域の品質の改善を 2 度頼むと 2 度目は Core が Promoted で同じ稟議の番号を返し、秘書の一言がその番号を言う。
    // 被覆を 100% にした地域の圏外の拡大は設備の増強（CongestionRelief）で組まれ、秘書がそう言う条件（SecretaryTalk.CoverageFull）が真。断りの次の手は借入・費用の見直しで文があり、なしは文が無い
    private static bool CheckPresidentRequestReturns()
    {
        if (SecretaryTalk.NextMoveLine(RequestNextMove.Borrow) == null || SecretaryTalk.NextMoveLine(RequestNextMove.CostReview) == null) return Fail("断りの次の手の文が無い");
        if (SecretaryTalk.NextMoveLine(RequestNextMove.None) != null) return Fail("次の手が無いのに文がある");
        var promoted = 0;
        var widened = 0;
        for (var seed = 1L; seed <= TermSeeds && (promoted == 0 || widened == 0); seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            var world = GameRun.World;
            // 期首の起案でネットワーク部の作業点が尽きると 1 度目が Busy（次の期へ回す）になり比べられないので、2 件分を足す（Core の試験の GiveWork と同じ）
            var net = world.Governance.Departments.FindIndex(x => x.Kind == DepartmentKind.Network);
            if (net >= 0) { var dep = world.Governance.Departments[net]; dep.ProposalWorkPoints += 3600; world.Governance.Departments[net] = dep; }
            for (var m = 0; m < Dim.Markets && promoted == 0; m++)
            {
                var ask = new PresidentRequest { Kind = PresidentRequestKind.Quality, RegionId = m, ScalePct = 100 };
                if (GovernanceFlow.RequestProposal(world, ask, false, out var first) != PresidentRequestCheck.Ready || first == 0) continue;
                var again = GovernanceFlow.RequestProposal(world, ask, false, out var second);
                if (again != PresidentRequestCheck.Promoted) return Fail("シード " + seed + "・市場 " + m + ": 同じ品質の改善の 2 度目が " + again + "（想定 Promoted）");
                var p = world.Governance.Proposals.Find(x => x.Id == second);
                if (p == null || p.SeriesId != world.Governance.Proposals.Find(x => x.Id == first).SeriesId) return Fail("シード " + seed + ": Promoted の番号が 1 度目の稟議の系列でない");
                if (!p.PresidentRequested) return Fail("シード " + seed + ": 回した稟議に社長指示の印が無い");
                var line = SecretaryTalk.PromotedLine(second);
                var label = ProposalBridge.LabelOfId(second);
                if (string.IsNullOrEmpty(label) || !line.Contains(label)) return Fail("シード " + seed + ": 回した一言「" + line + "」に番号「" + label + "」が無い");
                promoted++;
            }
            for (var m = 0; m < Dim.Markets && widened == 0; m++)
            {
                world.Cov[WorldState.IdxCM(0, m)] = Fx.One;
                var ask = new PresidentRequest { Kind = PresidentRequestKind.Coverage, RegionId = m, ScalePct = 100 };
                if (!SecretaryTalk.CoverageFull(world, ask.Kind, m)) return Fail("被覆 100% の市場 " + m + " で CoverageFull が偽");
                if (GovernanceFlow.RequestProposal(world, ask, false, out var id) != PresidentRequestCheck.Ready || id == 0) continue;
                var kind = world.Governance.Proposals.Find(x => x.Id == id).Kind;
                if (kind != ProposalKind.CongestionRelief) return Fail("シード " + seed + "・市場 " + m + ": 被覆 100% の圏外の拡大が " + kind + "（想定 CongestionRelief）");
                widened++;
            }
        }
        GameRun.ResetAll();
        if (promoted == 0) return Fail("シード 1〜" + TermSeeds + " で品質の改善を今期に書ける市場が無い（対照が無い）");
        if (widened == 0) return Fail("シード 1〜" + TermSeeds + " で被覆 100% の圏外の拡大を今期に書ける市場が無い（対照が無い）");
        _note = "Promoted " + promoted + " 件・被覆 100% の設備の増強 " + widened + " 件";
        return true;
    }

    // (z85) 条件の「増やして」（ringi-spec §4.3）: 設備か広告の増額のある稟議に、1.25 倍と 1.5 倍の 2 段の札が出る（選べる札は今期の額の前後、選べない札は理由）。
    // 現金を安全の線ぎりぎりにすると、選べない段の理由が「資金の安全の線を割ります」になる
    private static bool CheckRaiseConditionCards()
    {
        var rows = 0;
        var blocked = 0;
        for (var seed = 1L; seed <= TermSeeds && (rows == 0 || blocked == 0); seed++)
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            foreach (var row in ProposalBridge.Build())
            {
                var raise = ProposalBridge.ConditionOptions(row).FindAll(o => o.Selection.Verb == (int)ConditionVerb.Raise);
                if (raise.Count == 0) continue;
                foreach (var o in raise)
                {
                    var step = o.Selection.Tenths;
                    if (step < 1 || step > GovernanceConstants.ScaleUpStepBp.Length) return Fail("シード " + seed + " の " + row.Number + ": 段 " + step);
                    if (!o.Label.Contains(step == 1 ? "1.25倍に" : "1.5倍に")) return Fail("シード " + seed + " の " + row.Number + ": 段 " + step + " の札「" + o.Label + "」");
                    if (o.Available == string.IsNullOrEmpty(o.Effect) || o.Available != string.IsNullOrEmpty(o.Why)) return Fail("シード " + seed + " の " + row.Number + ": 札「" + o.Label + "」の額と理由が押せるかと合わない");
                }
                rows++;
                // 現金を安全の線＋原案の今期の額にすると、上げた段は安全の線を割る
                var world = GameRun.World;
                var p = world.Governance.Proposals.Find(x => x.Id == row.CoreId);
                world.Cash[0] = new Carrier.Core.Model.Money(ProposalGenerator.SafeCashLevel(world) + p.Forecast.CurrentQuarterSpend.Raw + world.Governance.Reservations.Sum(r => r.Cash.Raw));
                ProposalBridge.ForgetConditionOptions();
                if (ProposalBridge.ConditionOptions(row).Exists(o => o.Selection.Verb == (int)ConditionVerb.Raise && !o.Available && o.Why == L.T("資金の安全の線を割ります"))) blocked++;
                break;
            }
        }
        GameRun.ResetAll();
        if (rows == 0) return Fail("シード 1〜" + TermSeeds + " で増やせる稟議が無い（対照が無い）");
        if (blocked == 0) return Fail("現金を安全の線ぎりぎりにしても「資金の安全の線を割ります」の札が出ない");
        _note = "増やせる稟議 " + rows + " 件・安全の線で選べない札 " + blocked + " 件";
        return true;
    }

    // (z86) 政権待ち（PL-13〜15）: 印を付けた稟議は、未決箱の札で「選挙後に回す」を選べ、見込みの内訳に 3 政権の 1 年の効きの行が出て、理由の箱が再開の期を言う。
    // 回すと Core の印が回した状態になり、結果が出た号の選挙の記事に見出しと判定（正解・待ち損・同じ）の段落が載る
    private static bool CheckRegimeWaitScreens()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var world = GameRun.World;
        var rows = ProposalBridge.Build();
        if (rows.Count == 0) return Fail("机に稟議が無い");
        var row = rows[0];
        var p = world.Governance.Proposals.Find(x => x.Id == row.CoreId);
        var electionTick = world.Tick.Value + 2;
        world.Governance.RegimeWaits.Add(new RegimeWaitRecord { SeriesId = p.SeriesId, ProposalId = p.Id, MarkTick = world.Tick.Value, ElectionTick = electionTick, Regime0 = (int)world.Regime, E0 = 300_000_000L, E1 = 100_000_000L, E2 = -50_000_000L });
        row = ProposalBridge.Build().Find(r => r.CoreId == p.Id);
        if (row == null || !row.CanWaitElection) return Fail("印を付けた稟議で「選挙後に回す」を選べない");
        var regimeRows = Array.FindAll(row.ForecastRows, r => r.Kind == ForecastRowKind.Range && r.Value.StartsWith(L.F("1年の効き {0}", string.Empty), StringComparison.Ordinal));
        if (regimeRows.Length != 3) return Fail("見込みの政権の行が " + regimeRows.Length + " 行（想定 3）");
        if (row.ForecastRows.Length != row.ForecastLines.Length) return Fail("見込みの行と文字列の行の数が違う");
        var wait = ProposalBridge.RegimeWaitText(row);
        var resume = GameRun.LabelOf(GameRun.PeriodOfTick(electionTick + 1));
        if (wait == null || !wait.Contains(resume)) return Fail("理由の箱「" + wait + "」に再開の期「" + resume + "」が無い");
        if (!ProposalBridge.Decide(row, HqProposalView.Decision.Hold, out var why, forElection: true)) return Fail("選挙後に回すを Core が断った（" + why + "）");
        var held = world.Governance.RegimeWaits.Find(x => x.SeriesId == p.SeriesId);
        if (held.Phase != RegimeWait.PhaseWaiting) return Fail("回した後の印の段が " + held.Phase + "（想定 1）");

        // 結果の返り: 選挙の確定のティックを号の世界の 1 つ前にして、判定ごとに段落を作らせる
        var paragraphs = typeof(NewspaperView).GetMethod("RegimeWaitParagraphs", BindingFlags.NonPublic | BindingFlags.Static);
        if (paragraphs == null) return Fail("NewspaperView.RegimeWaitParagraphs が無い");
        var verdicts = new[] { (RegimeWait.VerdictCorrect, "待って正解だった。"), (RegimeWait.VerdictLoss, "待ち損だった。"), (RegimeWait.VerdictSame, "待っても待たなくても同じだった。") };
        foreach (var (verdict, text) in verdicts)
        {
            var i = world.Governance.RegimeWaits.FindIndex(x => x.SeriesId == p.SeriesId);
            var r = world.Governance.RegimeWaits[i];
            r.Phase = RegimeWait.PhaseSettled;
            r.ElectionTick = GameRun.ReadWorld.Tick.Value - 1;
            r.ResultRegime = (r.Regime0 + 1) % 3;
            r.DelayPeriods = 2;
            r.Verdict = verdict;
            world.Governance.RegimeWaits[i] = r;
            var lines = (List<string>)paragraphs.Invoke(null, null);
            if (lines.Count != 2) return Fail("判定 " + verdict + " の段落が " + lines.Count + " 行（想定 見出しと本文の 2）");
            if (!lines[0].Contains(L.F("選挙の後に回した稟議　{0}", string.Empty))) return Fail("見出し「" + lines[0] + "」");
            if (!lines[1].Contains(text)) return Fail("判定 " + verdict + " の本文「" + lines[1] + "」に「" + text + "」が無い");
        }
        GameRun.ResetAll();
        _note = "見込みの政権の行 3・判定 3 通りの段落";
        return true;
    }
}

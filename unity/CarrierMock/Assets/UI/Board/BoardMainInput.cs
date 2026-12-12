using System;
using System.Collections.Generic;
using Carrier.Core.Governance;

// 取締役会の本編の入力元。GameRun・CoreLoop・HqProposalView・NewspaperView・ProposalBridge・RulesSession・AppHeader・PersonRoster の今の値を写す。
// 式は BoardView から移しただけで、本編の見た目と振る舞いは変えない。状態を持たないので Shared を共用する。
public sealed class BoardMainInput : BoardInput
{
    public static readonly BoardMainInput Shared = new BoardMainInput();

    public override string PeriodText => AppHeader.Period;
    public override string PeriodLabel => GameRun.PeriodLabel;
    public override int PeriodNumber => GameRun.PeriodNumber;
    public override bool IsLastTerm => GameRun.IsLastTermPeriod;
    public override bool SelfAwarded => NewspaperView.SelfAwardedThisIssue();
    public override string LabelOf(int period) => GameRun.LabelOf(period);
    public override int YearOfIndex(int yearIndex) => GameRun.YearOfIndex(yearIndex);
    public override bool CanAdvance => GameRun.CanAdvance;
    public override bool CloseBoardAtTermEnd() => GameRun.CloseBoardAtTermEnd();

    public override void AdvancePeriod()
    {
        GameRun.Advance();
        GameRun.ScreensReset?.Invoke();
    }

    public override bool PlayListedCeremony(UnityEngine.UIElements.VisualElement host, System.Action onDone)
    {
        if (!GameRun.TakeListedCeremony()) return false;
        // Editor の検査（再生していない）では式典の窓を出さず、そのまま次の期へ進める（review-v36.md P2）
        if (!UnityEngine.Application.isPlaying) return false;
        IpoCeremonyMovie.Play(host, onDone, true, true);
        return true;
    }

    public override bool IsGameEnded => GameRun.Phase == GameRun.PhaseKind.Ended;
    public override void ResolveDismissal() => GameRun.ResolveDismissal();
    public override string PersonName(string portrait) => PersonRoster.NameOf(portrait);

    public override bool RevisionRequired => !GameRun.IsFinalPeriodClosed && RevisionHasChange;
    public override bool WaitingAgendaShown => !GameRun.IsFinalPeriodClosed;
    public override bool IsFinalTerm => GameRun.IsFinalPeriodClosed;
    public override List<ProposalBridge.BoardWaitingItem> WaitingItems() => ProposalBridge.BoardWaitingItems();
    public override bool ResolveWaiting(int id, out bool passed, out int yes, out int no, out string reason) => ProposalBridge.ResolveBoardItem(id, out passed, out yes, out no, out reason);
    public override int CarriedOverCount() => ProposalBridge.CarriedOverCount();
    public override int NextPeriodDecidableCount() => ProposalBridge.NextPeriodDecidableCount();

    public override FiscalPlanView Plan => AppHeader.Plan;
    public override IReadOnlyList<AppHeader.PlanPillar> PlanPillars => AppHeader.PlanPillars;
    public override bool PillarLate(int id) => AppHeader.PillarLate(id);
    public override bool ForcedMotion => GameRun.ForcedMotion;
    public override string MotionFigures(int reason) => CoreLoop.ReasonFigures(GameRun.ReadWorld, reason, GameRun.ClosedYearPillarsOf(GameRun.PeriodNumber));
    public override int DismissalStagePrev => GameRun.DismissalStagePrev;
    public override int ReasonDistrust => AnnualReview.ReasonDistrust;
    public override int ReasonLoss => AnnualReview.ReasonLoss;
    public override int ReasonCash => AnnualReview.ReasonCash;
    public override int ReasonScandal => AnnualReview.ReasonScandal;
    public override int MotionDirectors => FiscalPlanState.Directors;
    public override bool[] MotionVotes(out bool passed)
    {
        passed = false;
        var plan = GameRun.PendingWorld?.FiscalPlan;
        return plan == null || !plan.MotionPending ? null : DismissalVote.DirectorVotes(plan, out passed);
    }

    // 閉じた期（PendingWorld の 1 つ前）に Core が裏の手の発覚を記録したか（新聞の短信と同じ読み方・NewsBriefs.AddMisconduct）
    private static bool DetectedLastQuarter
    {
        get
        {
            var world = GameRun.PendingWorld;
            var m = world?.Misconduct;
            if (m == null) return false;
            int closed = world.Tick.Value - 1;
            foreach (var e in m.Events) if (e.Tick == closed && e.Code == MisconductEventCode.Detected) return true;
            return false;
        }
    }

    // 議長の場面。最終通知は予告中の年度の第 3 期決算後（段階が 3 に上がった取締役会・goal-system §1.3）、判定の講評は年度の判定が走った期の取締役会（解職の議案が立つ期は採決の演出に任せる）。
    // 最後の期（最終業績録の期）は流さない。cutin=off は議長の予告の場面と同じく止める
    public override ChairSceneScript.Scene OpeningScene(Func<string, string> nameOf, Func<string, bool> seated)
    {
        var plan = Plan;
        if (plan == null || IsFinalTerm || ChairWarning.RequestedOff) return null;
        var debug = DebugChair.Value;
        var forced = debug != null && PeriodNumber == 1;
        var period = PeriodNumber;
        if (forced && debug == "midterm")
        {
            if (!ChairSceneScript.Take(ChairSceneScript.Kind.Midterm, period, out var seenMidterm)) return null;
            return new ChairSceneScript.Scene(ChairSceneScript.Kind.Midterm, ChairSceneScript.Midterm(nameOf, AppHeader.PillarsOf(plan.Pillars, plan.PillarCount)), seenMidterm);
        }
        // 中計の最初の取締役会で、決まった中計を議長が告げる（06f2045b）
        if (!forced && plan.IsMidterm && period == GameRun.ShortTermPeriods + 1)
        {
            if (!ChairSceneScript.Take(ChairSceneScript.Kind.Midterm, period, out var seenStart)) return null;
            return new ChairSceneScript.Scene(ChairSceneScript.Kind.Midterm, ChairSceneScript.Midterm(nameOf, AppHeader.PillarsOf(plan.Pillars, plan.PillarCount)), seenStart);
        }
        // 中計の間（17 期から）の段階・判定の起き方は確かめていないので流さない
        if (!forced && period > GameRun.ShortTermPeriods) return null;
        // 裏の手の発覚は、ほかの場面より先に流す（同じ期に講評があれば次に開いたときに流れる）
        if ((forced && debug == "detect") || (!forced && DetectedLastQuarter && !(plan.MotionPending && plan.MotionReason == AnnualReview.ReasonScandal)))
        {
            if (ChairSceneScript.Take(ChairSceneScript.Kind.Detection, period, out _))
                return new ChairSceneScript.Scene(ChairSceneScript.Kind.Detection, ChairSceneScript.Detection(nameOf, seated), false);
        }
        if ((forced && debug == "final") || (!forced && plan.Stage == 3 && DismissalStagePrev < 3 && !IsLastTerm))
        {
            if (!ChairSceneScript.Take(ChairSceneScript.Kind.FinalNotice, period, out var seenFinal)) return null;
            return new ChairSceneScript.Scene(ChairSceneScript.Kind.FinalNotice, ChairSceneScript.FinalNotice(nameOf, seated), seenFinal);
        }
        var verdict = forced ? (debug == "ok" ? 0 : debug == "near" ? 1 : debug == "miss" || debug == "miss1" ? 2 : -1)
            : GameRun.ClosedYearPillarsOf(period) != null ? plan.LastVerdict : -1;
        if (verdict < 0) return null;
        // 先に「この期は済み」にする。解職の議案が立つ期は採決の演出に任せ、否決の後に開き直しても講評を流さない
        if (!ChairSceneScript.Take(ChairSceneScript.Kind.YearVerdict, period, out var seen) || plan.MotionPending) return null;
        // 1 年目は閉じた年度の添字 0
        var beats = ChairSceneScript.YearVerdict(nameOf, seated, verdict,
            noticeLifted: !forced && DismissalStagePrev >= 2 && plan.Stage < 2,
            noticeStanding: !forced && plan.Stage >= 2,
            trainingYear: forced ? debug == "miss1" : plan.LastClosedYearIndex == 0,
            nextYearAhead: !IsLastTerm,
            verdictWord: AppHeader.VerdictWord(verdict));
        return new ChairSceneScript.Scene(ChairSceneScript.Kind.YearVerdict, beats, seen);
    }

    // 16 期の分かれ道（関所）。最終業績録へ進む前に、窓（MeetingController.OpenGateChoice）と同じ事実を議長が告げる。窓の前に 1 回だけ
    public override ChairSceneScript.Scene ClosingScene(Func<string, string> nameOf, Func<string, bool> seated)
    {
        if (ChairWarning.RequestedOff) return null;
        var forced = DebugChair.Value == "gate" && IsLastTerm;
        if (!GameRun.AtGate && !forced) return null;
        if (!ChairSceneScript.Take(ChairSceneScript.Kind.Gate, PeriodNumber, out _)) return null;
        var word = GameRun.AtGate ? GameRun.GateOutcomeWord : L.T("申請準備完了");
        var beats = ChairSceneScript.Gate(nameOf, YearOfLabel(GameRun.ShortTermPeriods), word, YearOfLabel(GameRun.ShortTermPeriods + 1), YearOfLabel(GameRun.UnityroomMaxPeriods));
        return new ChairSceneScript.Scene(ChairSceneScript.Kind.Gate, beats, true);
    }

    private static string YearOfLabel(int period) => GameRun.YearLabelOf(period);

    public override int CountOutcomes(string judgment)
    {
        var count = 0;
        foreach (var outcome in HqProposalView.ProposalOutcomes)
            if (outcome.Judgment == judgment) count++;
        return count;
    }

    public override int CountExecutedOutcomes()
    {
        var count = 0;
        foreach (var outcome in HqProposalView.ProposalOutcomes)
            if (outcome.ExecutedAmount > 0f) count++;
        return count;
    }

    public override int OutcomesCount => HqProposalView.ProposalOutcomes.Count;

    // 新聞の「確保額の総額」と同じ式（借入・国債の入金の行は含めない）
    public override float TotalSpend() => NewspaperView.TotalSpend();

    public override float ProposalPaid() => NewspaperView.ProposalPaid();

    // 加入者（SubscribersForReport）と同じく Core の 1 期の結果を使う。執行額を引くだけの式のままだと新聞の現金と食い違う
    public override float Cash() => CoreLoop.Run(HqProposalView.ProposalOutcomes).CashAfter;

    public override float Subscribers() => NewspaperView.SubscribersForReport();

    // 確保済みは閉期後の予約の字
    public override float ReservedOku() => ProposalBridge.ClosedReservedOku();

    // 添付の資料は今期の稟議の一覧（番号・題・扱い）。番号・題・扱いの字は新聞の「残った課題」と同じ（GameRun.ProposalResults と Outcomes は同じ順）。1 頁 8 件で頁を分ける
    private const int AttachmentRowsPerPage = 8;

    // 加入者の字は報告の要約の頁と同じ桁（BoardView.Amount）
    private static string Amount(float amount) => amount.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture);

    public override (string Text, string Class)[][] Attachments
    {
        get
        {
            var outcomes = HqProposalView.ProposalOutcomes;
            var results = GameRun.ProposalResults;
            var pageCount = System.Math.Max(1, (outcomes.Count + AttachmentRowsPerPage - 1) / AttachmentRowsPerPage);
            var pages = new (string Text, string Class)[pageCount][];
            for (var page = 0; page < pageCount; page++)
            {
                var lines = new List<(string Text, string Class)>
                {
                    (L.F("資料 01-A　今四半期の稟議と扱い{0}", (pageCount > 1 ? L.F("（{0}/{1}）", (page + 1), pageCount) : string.Empty)), "board__text--strong"),
                };
                if (outcomes.Count == 0) lines.Add((L.T("今四半期の稟議はありません"), "board__text--muted"));
                for (var i = page * AttachmentRowsPerPage; i < System.Math.Min(outcomes.Count, (page + 1) * AttachmentRowsPerPage); i++)
                {
                    var outcome = outcomes[i];
                    var title = i < results.Count ? results[i].Title : string.Empty;
                    var word = GameRun.JudgmentKey(outcome.Judgment) == "未決" ? (IsLastTerm ? L.T("未決") : L.T("持ち越し")) : outcome.Judgment;
                    lines.Add((outcome.Number + "　" + title + "　" + word, null));
                }
                pages[page] = lines.ToArray();
            }
            return pages;
        }
    }

    // 本編の報告の紙に出す要点（取締役会の紙の下が空だった・版 20 の通しプレイ B 249）。数は報告の要約の頁（BoardView.BuildReportSummary）と同じ関数から取る
    public override (string Label, string Text)[] PracticeReportRows => new[]
    {
        (L.T("業績"), L.F("四半期末の現金 {0}ドル・加入者 {1}人", Money.Show(Cash()), Units.Man(Amount(Subscribers())))),
        (L.T("稟議の扱い"), OutcomeText()),
    };

    public override int RuleVersion => RulesSession.RuleVersion;
    public override IEnumerable<string> RuleBoardRows() => RulesPresentation.BuildBoardAgenda(RulesSession.Current, RulesSession.Submitted ?? RulesSession.Draft);
    public override IEnumerable<string> RuleRemarkRows() => RulesPresentation.BuildRemarkRows(RulesSession.Current, RulesSession.Submitted ?? RulesSession.Draft);

    // 根拠: ringi-spec §7.2・§13（規程の改定は取締役会の採決。出席者の過半数で可決）。持ち越した案は提出済みのまま採決する。可決なら Core に発効待ちを置き、否決なら案を編集へ戻す
    public override string VoteRevisionRules(out int yes, out int no, out bool passed)
    {
        yes = no = 0;
        passed = false;
        if (!RulesSession.Submitted.HasValue && !RulesSession.Submit(out var reason)) return reason;
        var vote = RulesSession.Tally();
        if (!vote.HasValue) return L.T("この四半期の記録がありません");
        yes = vote.Value.Yes;
        no = vote.Value.No;
        passed = vote.Value.Passed;
        if (passed) RulesSession.Approve();
        else RulesSession.Reject();
        return null;
    }

    // 根拠: 設計 WP6 §7（持越しは提出だけ。否決ではないので Reject は使わない）。提出済みの案は次の期へそのまま持ち越す
    public override string DeferRevisionRules()
    {
        if (RulesSession.Submitted.HasValue) return null;
        return RulesSession.Submit(out var reason) ? null : reason;
    }

    // 票にかける改定案があるか。提出済み・可決待ちの案があるとき、または現行と違う編集中の案があるとき。どちらも無いと提出は「変更がありません」で断られるので、議題 02 は必須にしない
    private static bool RevisionHasChange => RulesSession.Submitted.HasValue || RulesSession.PendingEffective.HasValue || !RulesSession.Draft.Equals(RulesSession.Current);

    // 最初から遊ぶ（BoardView.RestartGame が呼ぶ）
    public static void RestartGame() => RestartGame(null);

    // retrySeed は「同じ条件でもう一度」の種（null はタイトルへ＝新しい種）
    public static void RestartGame(long? retrySeed)
    {
        RetrySeed.Store(retrySeed);
        GameRun.ResetAll();
        ChairWarning.ClearFirstPeriodSeen();
#if UNITY_WEBGL && !UNITY_EDITOR
        CarrierPageReload();
#else
        UnityEngine.SceneManagement.SceneManager.LoadScene(0);
#endif
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern void CarrierPageReload();
#endif
}

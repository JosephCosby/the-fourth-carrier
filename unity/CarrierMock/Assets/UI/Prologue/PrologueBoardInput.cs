using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Governance;

// 序章の取締役会の入力元（design-v3 §1・§2・§4）。職務報告 1 件・添付の資料 1 頁・記録の状態・次の画面（開始の確認）だけを持つ。
// 本編の値（GameRun・Core・RulesSession・規程・年度計画）は読まない。名前は固定の 4 人だけを FixedNameOf で出し、ほかは空にする。
// 年度計画・解職・待ちの札・規程・幕は出さない（BoardInput の既定値を覆す）。
internal sealed class PrologueBoardInput : BoardInput
{
    private static readonly string[] FixedKeys = { "asakura", "kuze", "mizuno", "enomoto" };
    private readonly PrologueScript _script;
    private readonly Action _next;
    private readonly Action<string> _guide;
    // 添付の資料で組んだ一番深い頁（-1 は未組み・0 は 1 頁目）
    private int _pageSeen = -1;
    // 職務報告を記録したか（板から最後に受けた値）
    private bool _recorded;

    public PrologueBoardInput(PrologueScript script, Action next, Action<string> guide)
    {
        _script = script;
        _next = next;
        _guide = guide;
    }

    // 序章には期が無い。見出しは練習の札（期末の字は付けない）
    public override string PeriodText => PrologueScript.PracticeLabel;
    public override string PeriodLabel => PrologueScript.PracticeLabel;
    public override int PeriodNumber => 0;
    public override bool IsLastTerm => false;
    public override string LabelOf(int period) => PrologueScript.BoardNextLabel;
    public override int YearOfIndex(int yearIndex) => 0;
    public override bool CanAdvance => true;
    public override bool CloseBoardAtTermEnd() => false;
    // 序章では期を進めない。主ボタン「開始の確認へ」から、次の画面（開始の確認）へ 1 回だけ渡す
    public override void AdvancePeriod() => _next();
    public override bool IsGameEnded => false;
    public override void ResolveDismissal() { }
    public override string PersonName(string portrait) =>
        Array.IndexOf(FixedKeys, portrait) >= 0 ? PersonRoster.FixedNameOf(portrait) : string.Empty;

    public override bool RevisionRequired => false;
    public override bool WaitingAgendaShown => false;
    public override List<ProposalBridge.BoardWaitingItem> WaitingItems() => new List<ProposalBridge.BoardWaitingItem>();

    public override bool ResolveWaiting(int id, out bool passed, out int yes, out int no, out string reason)
    {
        passed = false;
        yes = 0;
        no = 0;
        reason = L.T("序章では扱いません");
        return false;
    }

    public override int CarriedOverCount() => 0;
    public override int NextPeriodDecidableCount() => 0;

    public override FiscalPlanView Plan => null;
    public override IReadOnlyList<AppHeader.PlanPillar> PlanPillars => Array.Empty<AppHeader.PlanPillar>();
    public override bool PillarLate(int id) => false;
    public override bool ForcedMotion => false;
    public override string MotionFigures(int reason) => string.Empty;
    public override int DismissalStagePrev => 0;
    public override int ReasonDistrust => 0;
    public override int ReasonLoss => 0;
    public override int ReasonCash => 0;
    public override int ReasonScandal => 0;
    public override int MotionDirectors => 0;

    public override int CountOutcomes(string judgment) => 0;
    public override int CountExecutedOutcomes() => 0;
    public override int OutcomesCount => 0;
    public override float TotalSpend() => 0f;
    public override float ProposalPaid() => 0f;
    public override float Cash() => 0f;
    public override float Subscribers() => 0f;
    public override float ReservedOku() => 0f;

    // 添付の資料 1 頁。上は練習で確定した選び、下は新聞と同じ教材の比較（別の数字を持たない）。
    // 2 頁に分けると、書類の頁の札（2＝添付の資料）と資料の中の頁の › の 2 つの「2 頁目」が並び、断りの「次の頁」がどちらか分からなかった（20261121-eaea139a）
    public override (string Text, string Class)[][] Attachments => new[]
    {
        new[]
        {
            // 組み立てた行は字全体が表のキーにならず訳されない（英語で日本語のまま出た）ので、型で包む
            Row("1　" + L.T(PrologueScript.JudgmentsTitle), "board__text--strong"),
            Row(L.F("本社：{0}市　承認", _script.HqCity)),
            Row(L.F("支社：{0}市　承認", _script.BranchCity ?? GameRun.DefaultBranchCity)),
            Row(L.T("人事総務部　承認")),
            Row(L.T("上場の準備　承認")),
            Row(L.T(PrologueScript.PracticeCompareNote), "board__text--strong"),
            Row(L.F("現金　{0} → {1}ドル", Money.ShowScreen(PrologueScript.CashBefore), Money.ShowScreen(PrologueScript.CashAfter))),
            Row(L.F("加入者　{0} → {1}人", Units.ManNumber(Limits.Num((int)PrologueScript.SubscribersBefore)), Units.Man(Limits.Num((int)PrologueScript.SubscribersAfter)))),
        },
    };

    private static (string Text, string Class) Row(string text, string className = null) => (text, className);

    public override IEnumerable<string> RuleBoardRows() => Array.Empty<string>();
    public override IEnumerable<string> RuleRemarkRows() => Array.Empty<string>();
    public override int RuleVersion => 1;
    public override string VoteRevisionRules(out int yes, out int no, out bool passed)
    {
        yes = no = 0;
        passed = false;
        return L.T("序章では規程を扱いません");
    }
    public override string DeferRevisionRules() => L.T("序章では規程を扱いません");

    // 添付の資料を開くまで記録を断る（design-v3 §1 場面 8・§4 E）
    public override string RecordRefusal() => _pageSeen >= 0 ? null : PrologueScript.MaterialNextRefusal;

    public override void MaterialPageShown(int page)
    {
        if (page > _pageSeen) _pageSeen = page;
    }

    // 序章は幕を出さない（PeriodTransition を呼ばない）
    public override bool PeriodCurtain => false;

    // 序章は年度計画の札を出さない（閲覧資料の見出しも出さない）
    public override bool PlanShown => false;

    // 序章の報告は件数・現金・決算の語・次期の行と、取締役の発言を出さない。記録の行は §4 P「報告・記録」の 3 文だけ
    public override bool ReportDetailShown => false;
    public override bool RemarksShown => false;
    public override string[] ReportRecordTexts => new[] { L.T("練習の判断と結果を報告します。"), L.T("上場の準備を承認した"), L.T("会議の方針を確定した") };

    // 板の上の字は出さない（序章の練習の札は、上の帯の年度の札が同じ文で出す）。地の無い字が板の上に浮くのを止める
    public override string HeadingText => string.Empty;
    // 序章は何も保存しないので「保存済み」を出さない（右上の飛ばすと重なっていた）
    public override string HeaderStatus => string.Empty;
    // 報告の紙の見出しと 3 項目（台本が決める・数字を含まない）
    public override string PracticeReportHeading => PrologueScript.ReportHeading;
    public override (string Label, string Text)[] PracticeReportRows => _script.ReportRows();

    // 案内の一言（G）は今の一手だけ。記録の後は出さない
    public override void Refreshed(bool reportRecorded)
    {
        _recorded = reportRecorded;
        if (_guide == null) return;
        _guide(reportRecorded ? PrologueScript.StartGuideLine
            : _pageSeen >= 0 ? PrologueScript.BoardRecordGuideLine
            : PrologueScript.BoardMaterialGuideLine);
    }

    // 画面を出し直すとき（新聞から戻った）の案内。記録の状態は最後に板から受けた値
    public void ReplayGuide() => Refreshed(_recorded);
}

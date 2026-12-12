using System.Globalization;

// 序章の新聞の入力元（design-v3 §1・§2・§4）。値は台本の練習の選びと、§4 の固定の文・教材の数字だけ。Core・GameRun の状態は読まない。
// 本編の入力元は NewspaperView.MainSource.cs。紙面の口（INewspaperSource）の形は本編と同じ。
internal sealed class PrologueNewspaperSource : INewspaperSource
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
    private readonly PrologueScript _script;

    public PrologueNewspaperSource(PrologueScript script) => _script = script;

    public string Masthead => PrologueScript.PracticeLabel;
    public int IssueNumber => 0;
    public string HeaderTitle => PrologueScript.ResultTitle;
    // 序章は何も保存しないので、帯の右に「保存済み」の字を出さない
    public string HeaderStatus => string.Empty;
    // 序章は決裁・支出の内訳を持たない（比較内訳の札と「決裁・支出統計」の位置を出さない）
    public string CompanyPosition => null;
    // 「取締役会へ進む」は最初から押せる（記事を開く・札を押すを必須にしない・Astra 決定 4）
    public string ProceedRefusal() => null;
    // 序章の新聞は表紙の 1 頁だけ（比べの頁は練習の増減を本物の業績に見せるため出さない・Astra 決定 4）
    public int PageCount => 1;

    public NewspaperFront Front() => new NewspaperFront
    {
        // 増減の絵と棒は出さない（練習の増減の字を出さない）。成長の欄の場所に、直前の決定の記事を出す
        HeroGrowth = false,
        ArticleInPlace = true,
        // 表紙の「今期の会社全体の変化」は練習の増減を今期の業績に見せるので出さない
        HideKicker = true,
        InPlaceDefault = PrologueScript.ArticleCount - 1,
        Headline = L.F("あけぼの通信、\n{0}", PrologueScript.ResultLead),
        SubscribersBefore = PrologueScript.SubscribersBefore,
        Subscribers = PrologueScript.SubscribersAfter,
        EffectLine = null,
        // 今期の数字（期末の現金・払い・確保済み）は序章の教材にないので出さない（見本の数字を本物の数字のように出さない）
        HideMetrics = true,
        CashEquation = null,
        JudgmentsTitle = PrologueScript.JudgmentsTitle,
        VoiceLine = _script.MapTopic != null && _script.FrozenCounts != null ? PrologueScript.VoiceNote : null,
        Stamps = Stamps(),
    };

    // 判断欄は練習で承認した 4 件（design-v3 §1「今の練習で確定した選び」）。札を押すと、表紙の同じ場所の記事が替わる。字は 2 行で全部出す（切らない）
    private NewspaperStamp[] Stamps() => new[]
    {
        Stamp(L.F("本社：\n{0}市", _script.HqCity)),
        Stamp(L.F("支社：\n{0}市", BranchCity())),
        Stamp(L.T("人事総務部")),
        Stamp(L.T("上場の準備")),
    };

    private string BranchCity() => _script.BranchCity ?? GameRun.DefaultBranchCity;

    private static NewspaperStamp Stamp(string label) => new NewspaperStamp
    {
        Judgment = L.T("承認"),
        Word = L.T("承認"),
        Label = label,
        Kind = NewspaperView.ArticleKind.Result,
        FullLabel = true,
    };

    public NewspaperStatistics Statistics() => new NewspaperStatistics
    {
        // 比べは現金と加入者の 2 行（本編の 4 行は出さない）。棒の長さは大きい方を 360 とする
        Comparisons = new[]
        {
            new NewspaperView.Comparison("cash", 360f, 360f * PrologueScript.CashAfter / PrologueScript.CashBefore,
                L.F("{0}→{1}ドル", Money.ShowScreen(PrologueScript.CashBefore), Money.ShowScreen(PrologueScript.CashAfter)),
                "−" + Money.ShowScreen(PrologueScript.CashBefore - PrologueScript.CashAfter), NewspaperView.DeltaClass(PrologueScript.CashAfter - PrologueScript.CashBefore, true)),
            new NewspaperView.Comparison("people", 360f * PrologueScript.SubscribersBefore / PrologueScript.SubscribersAfter, 360f,
                L.F("{0}→{1}人", Units.ManNumber(Fixed(PrologueScript.SubscribersBefore, "0")), Units.Man(Fixed(PrologueScript.SubscribersAfter, "0"))),
                L.F("＋{0}", Fixed(PrologueScript.SubscribersAfter - PrologueScript.SubscribersBefore, "0")), NewspaperView.DeltaClass(PrologueScript.SubscribersAfter - PrologueScript.SubscribersBefore, true)),
        },
        ComparisonOrder = new[] { 0, 1 },
        ComparisonNotes = new[] { PrologueScript.PracticeCompareNote },
        Summary = null,
        HelpWord = null,
        Expenses = new NewspaperView.Expense[0],
        HideExpenses = true,
    };

    private static string Fixed(float value, string format) => value.ToString(format, Inv);

    public System.Collections.Generic.IReadOnlyList<string> AppliedPolicies() => System.Array.Empty<string>();

    public NewspaperGoals Goals() => new NewspaperGoals
    {
        PeriodLabel = L.T("序章"),
        Subscribers = PrologueScript.SubscribersAfter,
    };

    // 経緯の面は練習の 4 件（件名だけ。金額と実績は序章に無いので「—」）
    public NewspaperProcess Process() => new NewspaperProcess
    {
        Rows = new[]
        {
            ProcessRow(L.F("本社を置く｜{0}市", _script.HqCity)),
            ProcessRow(L.F("支社を置く｜{0}市", BranchCity())),
            ProcessRow(L.T("部署を作る｜人事総務部")),
            ProcessRow(L.T("準備を始める｜上場")),
        },
    };

    private static NewspaperProcessRow ProcessRow(string matter) => new NewspaperProcessRow
    {
        Matter = matter,
        Proposer = "—",
        Judgment = L.T("承認"),
        Amount = "—",
    };

    // 比較内訳は序章に出さない（CompanyPosition が null なので表示されない）。口を満たすだけの空の値
    public NewspaperAwards Awards() => null;

    public NewspaperCompany Company() =>new NewspaperCompany { Note = string.Empty, SourceLine = string.Empty, Rows = new string[0][] };

    public NewspaperExpenseFooter ExpenseFooter() => new NewspaperExpenseFooter { ReservedNote = string.Empty, UnpaidCapexOku = 0f, Count = 0 };

    // 札 index の記事。見出しは決めた案の題、本文は承認した案の稟議の文。最後の札（直前の決定）の本文は練習の結果の既存の本文（PrologueScript.ArticleOf）
    public NewspaperView.ArticleStory Article(NewspaperView.ArticleKind kind, int index)
    {
        var (headline, lines) = _script.ArticleOf(index);
        return new NewspaperView.ArticleStory(headline, PrologueScript.PracticeLabel, lines, new string[0]);
    }

    // 記事を開いた記録（読み物の窓を開いたときだけ。札を押して表紙の記事を替えたときは記録しない）
    public void ArticleOpened(NewspaperView.ArticleKind kind, int index)
    {
        if (kind == NewspaperView.ArticleKind.Result) _script.MarkResultOpened();
    }
}

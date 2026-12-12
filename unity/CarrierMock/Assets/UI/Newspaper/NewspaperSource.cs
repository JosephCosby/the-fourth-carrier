using System;
using System.Collections.Generic;

// 紙面（NewspaperView）が表示する値の口。UI 側の型だけで組む。
// 本編の入力元は NewspaperView.MainSource（Core と GameRun から写す）。Core・Hq の型（ProposalOutcome・WorldState 等）はこの口の外に出さない。
// 序章の入力元は同じ口を別の値で満たす（この塊では作らない）。
internal interface INewspaperSource
{
    // 紙面の見出しの期の札（本編は「X 期末」・序章は練習の札）
    string Masthead { get; }
    // 題字の左の札に出す号の番号（期の番号 1〜。記事の「第N号」と同じ）。0 は出さない（序章）
    int IssueNumber { get; }
    // 帯の題（本編は「確定した結果」・序章は「練習の結果」）と、帯の右の字（本編は「✓ 保存済み」・序章は空）
    string HeaderTitle { get; }
    string HeaderStatus { get; }
    // 比較内訳の札の位置の字（本編は「決裁・支出統計」）。null は比較内訳の札を出さない
    string CompanyPosition { get; }
    // 「取締役会へ進む」の断りの字。null は進めて取締役会へ
    string ProceedRefusal();
    // 紙面の頁数（本編は 2・序章は 1）。1 のときは頁送りと頁の数を出さない
    int PageCount { get; }
    // 表紙（見出し・加入者の棒・今期の数字・稟議の札・会議の声）
    NewspaperFront Front();
    // 統計の面（比べの行・支出の行）
    NewspaperStatistics Statistics();
    // 目標と実績の面
    NewspaperGoals Goals();
    // 今期の起案に使った方針の名前と強さ（序章は空）
    IReadOnlyList<string> AppliedPolicies();
    // 経緯の面
    NewspaperProcess Process();
    // 年度末の号の三面（年次表彰）。年度末でない号と序章は null（頁は 2 のまま）
    NewspaperAwards Awards();
    // 会社値の比較の読み物
    NewspaperCompany Company();
    // 支出の読み物の注（確保済みの残り・未払いの設備代・件数）
    NewspaperExpenseFooter ExpenseFooter();
    // 記事（kind と index は押された札の種類と行）
    NewspaperView.ArticleStory Article(NewspaperView.ArticleKind kind, int index);
    // 記事を開いた記録（本編は何もしない）
    void ArticleOpened(NewspaperView.ArticleKind kind, int index);
}

internal sealed class NewspaperFront
{
    public bool HeroGrowth;
    public string Headline;
    public float SubscribersBefore;
    public float Subscribers;
    // 承認の効果の行。承認の提案を実行していない期は null（出さない）
    public string EffectLine;
    // 効果の行の後ろの括弧（承認しなければの増減）。値と向きが逆になることがあるので塗らない（20261202 の人の報告「+の数字と-の数字の色が逆」）
    public string EffectNote;
    // 承認の効果の良し悪し（加入者が増えれば良い）
    public Judgement EffectJudgement;
    public float Cash;
    public string CashEquation;
    public float ProposalPaid;
    public float Reserved;
    public string JudgmentsTitle;
    // 会議の声の結果の行。無ければ null
    public string VoiceLine;
    public NewspaperStamp[] Stamps;
    // 今期の数字の札（期末の現金・払い・確保済み）を出さない（序章は教材の数字だけ・見本の数字を出さない）
    public bool HideMetrics;
    // 表紙の「今期の会社全体の変化」の字を出さない（序章は練習の増減を今期の業績に見せない）
    public bool HideKicker;
    // 年度末に閉じた号は表紙の小見出しを判定の字にする（NewspaperGoals.Verdict と同じ）。ほかの号は null
    public string Verdict;
    // 年度末の号で自社が受賞した賞の帯（「…に選ばれました」・上位 3 件）。受賞なし・ほかの号は空
    public string[] AwardBands;
    // 表紙の成長の欄の場所に、札ごとの記事の見出しと本文を出す（序章だけ）。札を押すと同じ場所の記事が替わる。最初に出す札は InPlaceDefault
    public bool ArticleInPlace;
    public int InPlaceDefault;
    // 選挙のあった号は一面の写真の場所に選挙の記事の頭を出す（題と 2 行・押すと記事）。無い号は null（判断 f1186c6a の 231）
    public string ElectionTitle;
    public string[] ElectionLines;
    // 一面の箱を押して開く記事（選挙の号は Election、選挙の無い号で短信があれば Briefs。箱の題と行は ElectionTitle・ElectionLines に入れる）
    public NewspaperView.ArticleKind TopKind = NewspaperView.ArticleKind.Election;
}

internal sealed class NewspaperStamp
{
    public string Judgment;
    public string Word;
    public string Label;
    public NewspaperView.ArticleKind Kind;
    // 札の字は改行どおりに全部出す（幅で切らない・序章だけ）。false は本編どおり幅に合わせて 2 行に切る
    public bool FullLabel;
}

internal sealed class NewspaperStatistics
{
    // 添字 0 現金・1 加入者・2 発注額・3 確保済み
    public NewspaperView.Comparison[] Comparisons;
    // 比べの行の並び（Comparisons の添字を上から順に）。入力元が渡す行の数だけ出す（本編は 0・2・3・1 の 4 行）
    public int[] ComparisonOrder;
    // 「当期は…」の行。件数の項が 1 つも無いときは null
    public string Summary;
    // 持越し・未決の説明札の字。持越しが無いときは null
    public string HelpWord;
    public NewspaperView.Expense[] Expenses;
    // 比べの札の下の注（本編は無し）
    public string[] ComparisonNotes;
    // 支出の札を出さない（序章は支出の表を持たない）
    public bool HideExpenses;
}

internal sealed class NewspaperGoals
{
    public string PeriodLabel;
    public float Subscribers;
    public bool Midterm;
    // 年度計画の柱（閉じた年度の号はその年度の柱・AppHeader.PillarsOf）。序章は空
    public IReadOnlyList<AppHeader.PlanPillar> Pillars = new List<AppHeader.PlanPillar>();
    // 年度末に閉じた号の判定（「8年度の判定：未達」の語は AppHeader.VerdictWord）。ほかの号は null
    public string Verdict;
}

internal sealed class NewspaperProcess
{
    public NewspaperProcessRow[] Rows;
}

internal sealed class NewspaperProcessRow
{
    public string Matter;
    public string Proposer;
    public string Judgment;
    public string Amount;
}

internal sealed class NewspaperCompany
{
    public string Note;
    public string SourceLine;
    // 行ごとの値（項目・比較基準・当期確定・差・単位）
    public string[][] Rows;
}

internal sealed class NewspaperExpenseFooter
{
    public string ReservedNote;
    public float UnpaidCapexOku;
    public int Count;
}

// 三面 年次表彰（goal-system §3.1）。行は判定した賞の順（Carrier.Core.Governance.Awards.Judged）
internal sealed class NewspaperAwards
{
    // 面の題（「9年度 年次表彰」）
    public string Title;
    // 自社の受賞の要約（「自社の受賞 2件」・0 件は「自社の受賞なし」）
    public string SelfLine;
    public NewspaperAwardRow[] Rows;
}

internal sealed class NewspaperAwardRow
{
    // 正式名（行の見出し）とやさしい名前（下に小さく）
    public string FormalName;
    public string Name;
    // 受賞社（複数は「・」でつなぐ）。該当なしは「該当なし」
    public string Winners;
    // 読み物に出す受賞社の全部
    public string AllWinners;
    // 一行の理由（選ばれる条件を短く）
    public string Reason;
    // 自社が受賞した（朱の囲みと押印）
    public bool Self;
    // 読み物: 選ばれる条件の文と、自社の測定値と閾値の行（選外の理由・「次に何をすればいいか」）
    public string[] Conditions;
    public string SelfMeasure;
}

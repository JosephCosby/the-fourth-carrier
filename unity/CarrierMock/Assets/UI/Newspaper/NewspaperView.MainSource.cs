using System;
using System.Collections.Generic;
using System.Globalization;
using UnityEngine;

// 本編の入力元。Core（CoreLoop.Run・Tick）と GameRun・Hq・Meeting・AppHeader の状態を読み、紙面の表示値（NewspaperSource.cs の型）に写す。
// 値は呼ばれた時に読む（組んだ時の写しで固めない）。静的な関数は紙面の反射検査（Editor）も使うので、名前と形を変えない。
public sealed partial class NewspaperView
{
    private static IReadOnlyList<HqProposalView.ProposalOutcome> Outcomes => HqProposalView.ProposalOutcomes;

    // 資金を得る稟議（資金繰りの防衛＝借入・国債売却）。額は支出でなく入金（Fable code-core #9）
    private static bool IsInflow(int index)
    {
        var world = GameRun.ReadWorld;
        var id = ProposalIdAt(index);
        if (world == null || id < 0) return false;
        var proposal = world.Governance.Proposals.Find(p => p.Id == id);
        return proposal != null && proposal.Kind == Carrier.Core.Model.ProposalKind.LiquidityDefense;
    }

    private static bool IsIpoRow(int index) => index < GameRun.ProposalResults.Count && GameRun.ProposalResults[index].IsIpo;

    private static float SpendAt(int index) => IsInflow(index) ? 0f : Outcomes[index].ExecutedAmount;

    private static float InflowAt(int index) => IsInflow(index) ? Outcomes[index].ExecutedAmount : 0f;

    internal static float TotalSpend()
    {
        var total = 0f;
        for (var i = 0; i < Outcomes.Count; i++) total += SpendAt(i);
        return total;
    }

    private static float TotalInflow()
    {
        var total = 0f;
        for (var i = 0; i < Outcomes.Count; i++) total += InflowAt(i);
        return total;
    }

    // 行の額の字。上場は額が無い（—）、資金を得る稟議は「入金」、そのほかは億ドルの額
    private static string AmountCell(int index, float amount) =>
        IsIpoRow(index) ? "—" : IsInflow(index) ? L.F("入金 {0}", ShownAmount(amount)) : ShownAmount(amount);

    // 1 万ドルの丸めで 0 に見える正の額は「1万未満」（机の「1万ドル未満」と同じ規則・欄は単位を見出しに持つ。版 20 の通しプレイ B 185・20261119-b983b924）
    private static string ShownAmount(float amount) => Money.IsTiny(amount) ? L.T("1万未満") : Money.Show(amount);

    private static int Count(string judgment)
    {
        var count = 0;
        foreach (var outcome in Outcomes)
            if (outcome.Judgment == judgment) count++;
        return count;
    }

    // 閉じた期の結果の題（Outcomes と同じ並び）。無ければ空
    private static string TitleAt(int index) => index >= 0 && index < GameRun.ProposalResults.Count ? GameRun.ProposalResults[index].Title : string.Empty;

    // 上場の申請の行（閉じた期に上場の稟議があるときだけ）。受理は実行された上場、拒否は理由つき
    private static string IpoSuffix()
    {
        foreach (var row in GameRun.ProposalResults)
        {
            if (!row.IsIpo) continue;
            if (row.Executed) return L.T("\n上場の申請: 受理");
            return L.F("\n上場の申請: 拒否（{0}）", (GameRun.IpoRejectReason.Length > 0 ? GameRun.IpoRejectReason : row.Judgment));
        }

        return string.Empty;
    }

    // 新聞の号に載せる期（閉じた期）。前期の結果（LastResultPeriod）が無いときは今の期
    private static int IssuePeriod() => GameRun.LastResultPeriod > 0 ? GameRun.LastResultPeriod : GameRun.PeriodNumber;
    private static string IssuePeriodLabel() => GameRun.LabelOf(IssuePeriod());
    // 未決のまま残った稟議の言い方。期 16 の号は次の期へ持ち越さないので「未決」（rationale.md の最後の期の行）
    private static string CarriedWord => GameRun.IsTermEndPeriod(IssuePeriod()) ? L.T("未決") : L.T("持ち越し");
    private static string IssueNo() => L.F("第{0}号", IssuePeriod());

    // 条件付き承認も承認に数える（表の行の「承認」「条件付き承認」の合計と合わせる・版 23 の通しプレイ A）
    private static int ApprovedProposalCount() => Count(L.T("承認")) + Count(L.T("条件付き承認"));

    private static int ExecutedProposalCount()
    {
        var count = 0;
        for (var i = 0; i < Outcomes.Count; i++)
            if (SpendAt(i) > 0f) count++;
        return count;
    }

    private static string SpendComparisonName()
    {
        var executed = ExecutedProposalCount();
        return executed == 0 ? L.T("確保済みの総額") : L.F("{0}件の確保済みの総額", executed);
    }

    // 差し戻しは持越しに混ぜない（発注書 3）
    private static int CarriedOverProposalCount() => Count(L.T("保留")) + Count(L.T("未決"));
    private static int ReturnedProposalCount() => Count(L.T("差し戻し"));

    private static float Cash() => CoreLoop.Run(Outcomes).CashAfter;

    // 閉じた期の期首の現金。閉期の時点の値（GameRun.LastResult）を読む。次の期が開いた後も前の欄が変わらないように、HqProposalView.BeginningCash は読まない（発注書 15）
    private static float OpeningCash() => CoreLoop.Run(Outcomes).CashBefore;

    // 閉じた期の期首の確保済み。新聞は次の期が開く前だけ開くので、机の期首の値をそのまま読む
    private static float OpeningReservedOku() => HqProposalView.OpeningReserved;

    // 閉じた後の確保済み（閉期後の世界の予約）。次の期の帯と同じ読み元
    // 根拠: タスク 20261109-9a41cd41（閉期後の確保済みは閉期後の世界の予約にそろえる）
    private static float Reserved() => ProposalBridge.ClosedReservedOku();

    private static float Subscribers() => CoreLoop.Run(Outcomes).SubsAfter;

    private static float SubscribersBefore() => CoreLoop.Run(Outcomes).SubsBefore;

    private static float SubscribersWithoutApproval() => CoreLoop.Run(Outcomes).SubsWithoutApproval;

    // 承認の効果（期末 − 承認しなかったときの期末・万人）
    private static float ApprovalEffect() => Subscribers() - SubscribersWithoutApproval();

    // 承認した提案に今期払った額（旧い億）。設備に払った額 ＋ 広告の増えた分
    internal static float ProposalPaid()
    {
        var core = CoreLoop.Run(Outcomes);
        return Money.RoundShown(core.CapexPaid + core.ExtraAd);
    }

    public static float SubscribersForReport() => Subscribers();

    // 見出しの加入者の言い方。期末と期首の加入者の差から作る。表示の 0.0 になる幅（0.05 万人）未満は横ばい
    private static string SubscriberPhrase()
    {
        var delta = Subscribers() - SubscribersBefore();
        if (Mathf.Abs(delta) < 0.05f) return L.T("加入者は横ばい");
        return delta > 0f ? L.F("加入者 {0}人増", Units.Man(Amount(delta))) : L.F("加入者 {0}人減", Units.Man(Amount(-delta)));
    }

    // 提案以外の増減 B ＝ 期末 − 期首 ＋ P（P は承認した提案に払った額）。営業活動だけでなく借入・分割払いも入るため「本業」とは呼ばない（根拠: research/statements-research.md の 3 区分）。
    // 2 行目は箱の内側 189px・12px に収める（「提案以外の増減」は 2 桁の額で 203px になり折り返した）。表示の 1 位で求めて、表示の上でも 期首 ＋ B − P ＝ 期末 が閉じる
    private static string CashEquation()
    {
        var core = CoreLoop.Run(Outcomes);
        var before = Money.RoundShown(core.CashBefore);
        var after = Money.RoundShown(core.CashAfter);
        var proposal = ProposalPaid();
        var operating = Money.RoundShown(after - before + proposal);
        // 右の空いた枠に 4 行で置く（1 行で「今期の数字」の横に置くと枠の線と仕切りに重なった・億と万の併記で「提案以外」と「払い」が 1 行に入らない）
        return L.F("前Q末の現金 {0}\n＋ 稟議以外 {1}\n− 払い {2}\n＝ 今Q末の現金 {3}ドル", Money.Show(before), Money.Show(operating), Money.Show(proposal), Money.Show(after));
    }

    // 持ち越しの紙（AfterDecision のうち承認・却下・差し戻しでない記事）。中身に合わせて縮める対象。ほかの紙には当てない
    private const float CarriedBodyPx = 14f;
    private static bool IsCarriedArticle(int index)
    {
        if (index < 0 || index >= Outcomes.Count) return false;
        var judgment = GameRun.JudgmentKey(Outcomes[index].Judgment);
        return judgment != "承認" && judgment != "却下" && judgment != "差し戻し";
    }

    // 承認の記事の「承認から支払いまで」。設備の命令（CommandIdPlaceCapex）の額は 50/30/20 で今期・次期・次々期に分け、それ以外（広告など）は今期に全部払う。
    // 額の読み方は ProposalBridge.ContentLinesOf の設備と同じ（Action の Amount.Raw）。読めないとき・承認でない・入金・上場は null（表を作らない）
    // 承認されたのに実行されなかった（差し戻された）稟議は払いが無いので null（ExecutedAmount が 0 のとき表が嘘になる）
    private static (string Label, string Value)[] PaymentRowsOf(int index, out string footer)
    {
        footer = null;
        if (index < 0 || index >= Outcomes.Count || index >= GameRun.ProposalResults.Count) return null;
        if (GameRun.JudgmentKey(Outcomes[index].Judgment) != "承認" || !(Outcomes[index].ExecutedAmount > 0f) || IsInflow(index) || IsIpoRow(index)) return null;
        var result = GameRun.ProposalResults[index];
        var state = GameRun.ReadWorld?.Governance.Proposals.Find(x => x.Id == result.Id && x.Version == result.Version);
        if (state == null) return null;

        long capexRaw = 0;
        foreach (var action in state.Actions)
            if (action.CommandId == Carrier.Core.Governance.GovernanceConstants.CommandIdPlaceCapex) capexRaw += action.Amount.Raw;
        var totalRaw = state.Forecast.CurrentQuarterSpend.Raw;
        var thisRaw = Math.Max(0L, totalRaw - capexRaw) + Carrier.Core.Law.DeploymentHalt.InstallmentRaw(new Carrier.Core.Model.Money(capexRaw), 0);
        var nextRaw = Carrier.Core.Law.DeploymentHalt.InstallmentRaw(new Carrier.Core.Model.Money(capexRaw), 1);
        var laterRaw = Carrier.Core.Law.DeploymentHalt.InstallmentRaw(new Carrier.Core.Model.Money(capexRaw), 2);

        // 表示の足し算を閉じる: 次々期＝表示した確保額 − 表示した今期 − 表示した次期（丸めた値どうし）
        var executed = Outcomes[index].ExecutedAmount;
        var thisOku = Money.OkuLegacy(thisRaw);
        var nextOku = Money.OkuLegacy(nextRaw);
        var laterOku = Money.RoundShown(executed) - Money.RoundShown(thisOku) - Money.RoundShown(nextOku);

        var rows = new List<(string Label, string Value)>
        {
            (L.T("確保済み"), L.F("{0}ドル", Money.Show(executed))),
            (L.T("今四半期の払い"), L.F("{0}ドル", Money.Show(thisOku))),
        };
        var termEnd = GameRun.IsTermEndPeriod(IssuePeriod());
        var scheduled = capexRaw > 0 && !termEnd;
        if (scheduled && nextRaw > 0) rows.Add((L.T("翌四半期の払い予定"), L.F("{0}ドル", Money.Show(nextOku))));
        if (scheduled && laterRaw > 0) rows.Add((L.T("翌々四半期の払い予定"), L.F("{0}ドル", Money.Show(laterOku))));
        footer = L.F("今四半期末に確保を解除しました。{0}", (scheduled && (nextRaw > 0 || laterRaw > 0) ? L.T("残りの払い予定は消えません。") : string.Empty));
        return rows.ToArray();
    }

    private static Expense[] BuildExpenses()
    {
        var expenses = new Expense[Outcomes.Count];
        for (var index = 0; index < Outcomes.Count; index++)
        {
            var outcome = Outcomes[index];
            // 確保済みの残りは、その稟議の閉期後の予約（根拠: タスク 20261109-9a41cd41）。期中は期の始めの世界に閉期後の予約が残っている（PendingWorld は次の期へ進むと消える）
            var reserved = ProposalBridge.ReservedOkuOfProposal(GameRun.ReadWorld, ProposalIdAt(index));
            expenses[index] = new Expense(outcome.Number, TitleAt(index), outcome.Judgment, outcome.Version,
                AmountCell(index, outcome.RequestedAmount), AmountCell(index, outcome.ExecutedAmount), L.F("{0}ドル", Units.Oku(Money.ShowOkuFine(reserved))),
                IsInflow(index) || IsIpoRow(index) ? 0f : outcome.RequestedAmount, SpendAt(index), IsInflow(index), IsIpoRow(index),
                GameRun.JudgmentKey(outcome.Judgment) == "未決" ? CarriedWord : outcome.Judgment);
        }
        return expenses;
    }

    // 支出の行 index の稟議の Core の id。行の順は GameRun.ProposalResults と Outcomes で同じ（AddResult が両方に同時に足す）。番号は期ごとに 001 から振り直すので番号では引かない
    private static int ProposalIdAt(int index) => index < GameRun.ProposalResults.Count ? GameRun.ProposalResults[index].Id : -1;

    private static Comparison[] BuildComparisons()
    {
        var cash = Cash();
        var subscribers = Subscribers();
        var spend = TotalSpend();
        var subscriberDelta = subscribers - SubscribersBefore();
        // お金の 3 行は同じ物差し、加入者は自分だけの物差し。どちらも組の最大値を棒の幅いっぱいにする
        var moneyMax = Mathf.Max(Mathf.Max(OpeningCash(), cash), Mathf.Max(spend, Reserved()));
        var peopleMax = Mathf.Max(SubscribersBefore(), subscribers);
        // 棒の欄は NEWS-EDGE-160 で約 34px 狭まった。最大の棒と前期の数字の間を前と同じ約 38px に保つ
        var span = 360f;
        float MoneyBar(float value) => moneyMax > 0f ? value / moneyMax * span : 0f;
        float People(float value) => peopleMax > 0f ? value / peopleMax * span : 0f;
        // 差は表示の 0.1 に丸めた項どうしで取る（表示された前後の値と食い違わないように）
        var cashDelta = Money.RoundShown(cash) - Money.RoundShown(OpeningCash());
        var reserveDelta = Money.RoundShown(Reserved()) - Money.RoundShown(OpeningReservedOku());
        return new[]
        {
            new Comparison("cash", MoneyBar(OpeningCash()), MoneyBar(cash), L.F("{0}→{1}ドル", Money.Show(OpeningCash()), Money.Show(cash)), SignedMoney(cashDelta), DeltaClass(cashDelta, true)),
            new Comparison("people", People(SubscribersBefore()), People(subscribers), L.F("{0}→{1}人", Units.ManNumber(Amount(SubscribersBefore())), Units.Man(Amount(subscribers))), SignedAmount(subscriberDelta), DeltaClass(subscriberDelta, true)),
            new Comparison("spend", 0f, MoneyBar(spend), L.F("{0}ドル", Money.Show(spend)), null, "newspaper__delta--flat", true),
            // 現金・支出の行と同じ万の書き方（億の小数 2 桁だと 0 のとき「0.00→0.00億」で単位がそろわなかった・20261208-a2443c5c k3）
            new Comparison("reserve", MoneyBar(OpeningReservedOku()), MoneyBar(Reserved()), L.F("{0}→{1}ドル", Money.Show(OpeningReservedOku()), Money.Show(Reserved())), SignedMoney(reserveDelta), DeltaClass(reserveDelta, null))
        };
    }

    // 承認の記事の額の文。上場の申請は額が無く、資金を得る稟議は入金で言う。承認したのに実行されなかった稟議は額でなく理由を言う（確保していない額を「確保しました」と書いていた）
    private static string AmountSentence(int index)
    {
        if (Outcomes[index].NotExecuted) return Outcomes[index].Note.Length > 0 ? L.F("実行されませんでした（{0}）。", Outcomes[index].Note) : L.T("実行されませんでした。");
        if (IsIpoRow(index)) return string.Empty;
        var amount = Money.Show(Outcomes[index].ExecutedAmount);
        return IsInflow(index) ? L.F("入金は{0}ドルです。", amount) : L.F("翌四半期以降の払いを含め、{0}ドルを確保しました。", amount);
    }

    // この号の期に選挙があればその結果（GameRun が期の締めで Core の事象から控えた物）。無ければ null
    private static GameRun.ElectionNews IssueElection()
    {
        var news = GameRun.LastElection;
        return news != null && news.Period == IssuePeriod() ? news : null;
    }

    // この号の期の短信（GameRun が期の締めで Core の事象から作った物・NewsBriefs）。無ければ空
    private static IReadOnlyList<NewsBrief> IssueBriefs() => GameRun.LastResultPeriod == IssuePeriod() ? GameRun.LastBriefs : Array.Empty<NewsBrief>();

    // 一面の箱の 2 行: 先頭の短信の行と、ほかの件数
    private static string[] BriefLines()
    {
        var briefs = IssueBriefs();
        return briefs.Count > 1 ? new[] { briefs[0].Line, L.F("ほか{0}件の動き", (briefs.Count - 1)) } : new[] { briefs[0].Line };
    }

    private static List<string> BriefParagraphs()
    {
        var list = new List<string>();
        foreach (var b in IssueBriefs())
        {
            list.Add("【" + b.Title + "】");
            list.AddRange(b.Paragraphs);
        }
        return list;
    }

    private static string ElectionHeadline(GameRun.ElectionNews news) => news.Before == news.After
        ? L.F("総選挙、{0}が続投", CoreLoop.RegimeNameOf(news.After))
        : L.F("総選挙、{0}に交代", CoreLoop.RegimeNameOf(news.After));

    // 得票率は多い順（Core が選挙の前に公開した値・elections-and-opinion.md PL-5）
    private static string ElectionShares(GameRun.ElectionNews news)
    {
        return L.F("得票率　{0}", CoreLoop.RegimeSharesText(news.Shares));
    }

    private static string RateChange(string before, string after) => before == after ? L.F("{0}（変わらず）", after) : before + " → " + after;

    private static ArticleStory ElectionStory()
    {
        var news = IssueElection();
        if (news == null) return new ArticleStory(string.Empty, IssueNo(), Array.Empty<string>(), Array.Empty<string>());
        var d = news.Difficulty;
        var paragraphs = new List<string>
        {
            L.F("{0}の末に総選挙があり、{1}", IssuePeriodLabel(), (news.Before == news.After ? L.F("{0}が政権を保った。", CoreLoop.RegimeNameOf(news.After)) : L.F("{0}から{1}に政権が替わった。", CoreLoop.RegimeNameOf(news.Before), CoreLoop.RegimeNameOf(news.After)))),
            ElectionShares(news) + "。",
            L.F("{0}は、{1}", CoreLoop.RegimeNameOf(news.After), CoreLoop.RegimeTraitOf(news.After)),
            L.F("政権で変わる率　USO 基金への拠出 {0}・法人税率 {1}・料金の上限 {2}。", RateChange(CoreLoop.UsoRateTextOf(news.Before, d), CoreLoop.UsoRateTextOf(news.After, d)), RateChange(CoreLoop.TaxRateTextOf(news.Before), CoreLoop.TaxRateTextOf(news.After)), RateChange(CoreLoop.PriceCapTextOf(news.Before, d), CoreLoop.PriceCapTextOf(news.After, d))),
        };
        paragraphs.AddRange(RegimeWaitParagraphs());
        paragraphs.AddRange(BriefParagraphs());   // 選挙の号の短信は選挙の記事の後ろに載せる（一面の箱は選挙が使う）
        return new ArticleStory(ElectionHeadline(news), L.F("{0}・確定版", IssueNo()), paragraphs.ToArray(), Array.Empty<string>());
    }

    // 選挙の後に回した稟議の返り（PL-15）。回した稟議ごとに見出しと 1 段落: 結果の政権 r* と回す前の政権 r0 の 1 年の効き、待った期数と遅れの分 D、判定（待って正解・待ち損・同じ）。
    // 選挙の確定のティックは号の世界の 1 つ前（期を閉じた RunQuarter の中で Settle が結果を決める）
    private static List<string> RegimeWaitParagraphs()
    {
        var list = new List<string>();
        var world = GameRun.ReadWorld;
        if (world?.Governance == null) return list;
        foreach (var r in Carrier.Core.Governance.RegimeWait.Returns(world, world.Tick.Value - 1))
        {
            var p = world.Governance.Proposals.Find(x => x.Id == r.ProposalId);
            list.Add("【" + L.F("選挙の後に回した稟議　{0}", p != null ? ProposalBridge.TitleOfState(p) : ProposalBridge.LabelOfId(r.ProposalId)) + "】");
            var body = r.Before == r.Result
                ? L.F("政権は{0}のまま。1年の効きは{1}ドルで、{2}四半期待った。", CoreLoop.RegimeNameOf(r.Result), Money.ShowCu(r.EffectResult), r.DelayPeriods)
                : L.F("{0}の下の1年の効きは{1}ドル。{2}のままなら{3}ドルで、{4}四半期待った遅れの分は{5}ドル。", CoreLoop.RegimeNameOf(r.Result), Money.ShowCu(r.EffectResult), CoreLoop.RegimeNameOf(r.Before), Money.ShowCu(r.EffectBefore), r.DelayPeriods, Money.ShowCu(r.WaitCost));
            var verdict = r.Verdict == Carrier.Core.Governance.RegimeWait.VerdictCorrect ? L.T("待って正解だった。")
                : r.Verdict == Carrier.Core.Governance.RegimeWait.VerdictLoss ? L.F("待ち損だった。効きが{0}四半期遅れた。", r.DelayPeriods)
                : L.T("待っても待たなくても同じだった。");
            list.Add(L.F("{0}{1}", body, verdict));
        }
        return list;
    }

    // index は押された札の稟議の行（既定は先頭）。AfterDecision の記事だけが読む
    private static ArticleStory BuildStory(ArticleKind kind, int index = 0)
    {
        if (kind == ArticleKind.Election) return ElectionStory();
        if (kind == ArticleKind.Briefs) return new ArticleStory(L.T("今四半期の動き"), L.F("{0}・確定版", IssueNo()), BriefParagraphs().ToArray(), Array.Empty<string>());
        var approved = Count(L.T("承認"));
        var rejected = Count(L.T("却下"));
        var held = Count(L.T("保留"));
        var returned = Count(L.T("差し戻し"));
        var undecided = Count(L.T("未決"));
        var waitingBoard = Count(L.T("取締役会待ち"));
        var conditional = Count(L.T("条件付き承認"));
        var adopted = approved + conditional;
        var decided = Outcomes.Count - undecided;
        var executed = 0;
        for (var i = 0; i < Outcomes.Count; i++)
            if (SpendAt(i) > 0f) executed++;
        var remaining = new List<string>();
        for (var i = 0; i < Outcomes.Count; i++)
        {
            var outcome = Outcomes[i];
            // 承認して実行された案は、金の動かない物（料金・広告など）でも残った課題でない。承認しても Core が実行しなかった案は残す
            if (outcome.ExecutedAmount <= 0f && (outcome.NotExecuted || (GameRun.JudgmentKey(outcome.Judgment) != "承認" && GameRun.JudgmentKey(outcome.Judgment) != "条件付き承認"))) remaining.Add(outcome.Number + "　" + TitleAt(i) + "　" + (GameRun.JudgmentKey(outcome.Judgment) == "未決" ? CarriedWord : outcome.Judgment) + (outcome.Note.Length > 0 ? L.F("（{0}）", outcome.Note) : string.Empty));
        }
        // 閉じた期に稟議が 1 件も無いと先頭は無い。先頭を読むのは AfterDecision（先頭の稟議の記事）だけ（タスク 20261104-31ef3d7b）
        var first = index >= 0 && index < Outcomes.Count ? Outcomes[index] : null;
        var firstParagraph = first == null ? string.Empty : GameRun.JudgmentKey(first.Judgment) switch
        {
            "承認" => L.F("第{0}–{1}号「{2}」は原案のまま{3}を承認しました。{4}", IssuePeriod(), first.Number, TitleAt(index), first.Version, AmountSentence(index)),
            // 条件付き承認を「持ち越し」と書いていた（rev-v24a の 2）
            "条件付き承認" => L.F("第{0}–{1}号「{2}」は条件を付けて{3}を承認しました。{4}", IssuePeriod(), first.Number, TitleAt(index), first.Version, AmountSentence(index)),
            "却下" => L.F("第{0}–{1}号「{2}」は却下しました。今四半期の確保・実行はありません。", IssuePeriod(), first.Number, TitleAt(index)),
            // 最後の期の号は、差し戻した版を次の期に決めない（「差し戻しました。」で止める）
            "差し戻し" => L.F("第{0}–{1}号「{2}」は差し戻しました。{3}", IssuePeriod(), first.Number, TitleAt(index), (GameRun.IsTermEndPeriod(IssuePeriod()) ? string.Empty : L.F("{0}を翌四半期に決めます。", first.Version))),
            // 短縮の最後の期の号は次の期が無いので、持ち越しを言わない（節を消し、今期に決めなかったことだけ言う）
            _ => GameRun.IsTermEndPeriod(IssuePeriod())
                ? L.F("第{0}–{1}号「{2}」は今四半期に決めませんでした。", IssuePeriod(), first.Number, TitleAt(index))
                : L.F("第{0}–{1}号「{2}」は今四半期に決めず、翌四半期に持ち越しました。", IssuePeriod(), first.Number, TitleAt(index))
        };
        if (kind == ArticleKind.Result)
        {
            var decisionSummary = decided == 0
                ? L.F("{0}は、{1}に決めた稟議はありません。{2}は{3}件でした。", IssueNo(), IssuePeriodLabel(), CarriedWord, undecided)
                : L.F("{0}に決めた稟議は{1}件。採用{2}件、却下{3}件、保留{4}件、差し戻し{5}件、取締役会待ち{6}件、{7}{8}件。", IssuePeriodLabel(), decided, adopted, rejected, held, returned, waitingBoard, CarriedWord, undecided);
            var executionSummary = executed == 0
                ? L.F("今四半期に実行した稟議はありません。四半期末の現金は{0}ドル、加入者は{1}人です。", Money.Show(Cash()), Units.Man(Amount(Subscribers())))
                : L.F("{0}件で、翌四半期以降の払いを含め{1}ドルを確保しました。四半期末の現金は{2}ドル、加入者は{3}人です。", executed, Money.Show(TotalSpend()), Money.Show(Cash()), Units.Man(Amount(Subscribers())));
            if (TotalInflow() > 0f) executionSummary += L.F("入金は{0}ドルです。", Money.Show(TotalInflow()));
            executionSummary += IpoSuffix();
            return new ArticleStory(L.T("今四半期の判断と結果"), L.F("{0}・確定版", IssueNo()), new[]
            {
                decisionSummary,
                executionSummary,
                L.T("支出は確定しました。設備の完成や通信品質は、まだ分かりません。")
            }, new[] { AppHeader.CompanyName + (L.IsJapanese ? "、" : ", ") + SubscriberPhrase(), executed == 0 ? L.T("今四半期に実行した稟議はありません") : L.F("{0}件の確保済みの総額{1}ドル", executed, Money.Show(TotalSpend())), L.F("判断内訳　承認{0}件 ／ 却下{1}件 ／ 保留{2}件", adopted, rejected, held), L.F("信用格付　{0}", CoreLoop.RatingTextOf(GameRun.ReadWorld)) });
        }
        if (kind == ArticleKind.AfterDecision)
        {
            if (first == null) return new ArticleStory(string.Empty, L.F("{0}・確定版", IssueNo()), Array.Empty<string>(), Array.Empty<string>());
            var title = TitleAt(index) + (GameRun.JudgmentKey(first.Judgment) == "承認" ? L.T("を原案どおり承認") : GameRun.JudgmentKey(first.Judgment) == "却下" ? L.T("を却下") : GameRun.JudgmentKey(first.Judgment) == "差し戻し" ? L.T("を差し戻し") : GameRun.JudgmentKey(first.Judgment) == "未決" || GameRun.JudgmentKey(first.Judgment) == "保留" ? L.F("は{0}", CarriedWord) : L.T("を承認"));
            var paragraphs = new List<string> { firstParagraph };
            if (first.ExecutedAmount > 0f && IsInflow(index))
            {
                paragraphs.Add(L.F("{0}ドルが今四半期に入金されました。", Money.Show(first.ExecutedAmount)));
            }
            else if (first.ExecutedAmount > 0f)
            {
                // 「当期に実行しました」は、同じ紙の表の「今期の払い」（分割の 1 回目）と食い違って読めた（ur70 の検収）。確保した額と言い、払いの時期は表に任せる
                paragraphs.Add(L.F("{0}ドルを確保しました。{1}", Money.Show(first.ExecutedAmount), (IsIpoRow(index) ? string.Empty : L.T("今四半期に払った額と翌四半期以降の予定は下の表のとおりです。"))));
                paragraphs.Add(L.T("設備の完成や混雑の改善は、まだ分かりません。後の新聞で読めます。"));
            }
            return new ArticleStory(title, L.F("{0}・確定版", IssueNo()), paragraphs.ToArray(), Array.Empty<string>());
        }
        var remainingFacts = new List<string>();
        if (remaining.Count > 0)
        {
            remainingFacts.Add(L.T("決裁しなかった稟議"));
            AddCapped(remainingFacts, remaining, 4);
        }
        return new ArticleStory(L.T("残った課題"), L.F("{0}・確定版", IssueNo()), new[] { remaining.Count == 0 ? L.F("却下、保留、差し戻し、{0}の稟議はありません。", CarriedWord) : L.F("{0}です。確保・実行はありません。", string.Join("、", remaining)), L.F("却下した案や{0}を通した場合の利益や競合の動きは載せません。", (GameRun.IsTermEndPeriod(IssuePeriod()) ? L.T("未決の案") : L.T("持ち越した案"))) }, remainingFacts.ToArray());
    }

    private static void AddCapped(List<string> facts, List<string> values, int maximum)
    {
        var shown = Math.Min(values.Count, maximum);
        for (var i = 0; i < shown; i++) facts.Add(values[i]);
        if (values.Count > maximum) facts[facts.Count - 1] = L.F("ほか{0}件", (values.Count - maximum + 1));
    }

    // 承認しなかったときの前期の加入者からの減り（負なら増え）も並べる
    private static string ApprovalEffectNote()
    {
        var lost = SubscribersBefore() - SubscribersWithoutApproval();
        var without = Mathf.Abs(lost) < 0.05f ? L.T("横ばい") : lost > 0f ? L.F("{0}人減", Units.Man(Amount(lost))) : L.F("{0}人増", Units.Man(Amount(-lost)));
        return L.F("（承認しなければ {0}）", without);
    }

    private static string ApprovalEffectValue() => L.F("承認の効果 {0}人", Units.Man(SignedAmount(ApprovalEffect())));

    private static bool AnyApproved()
    {
        for (var index = 0; index < Outcomes.Count; index++)
            if (Outcomes[index].ExecutedAmount > 0f) return true;
        return false;
    }

    // 稟議の札の下に、確定した会議の声の結果を出す
    private static string VoiceText()
    {
        var parts = MeetingController.DecidedVoiceTopic?.Split('|');
        if (parts == null || parts.Length < 7) return null;
        return VoiceLine(parts[1], parts[2]);
    }

    // DecidedVoiceChoice の 0＝重みを回した・1＝回さなかった（MeetingController.cs の定義）
    private static string VoiceLine(string floor, string department)
    {
        var head = L.F("社員の声　{0}F {1}", floor, department);
        switch (MeetingController.DecidedVoiceChoice)
        {
            case 0:
                // 重みを回した声は Core の議題の声になり、人事総務部が拾う確率が上がる（GameRun.PutVoiceOnAgenda）
                return L.F("{0}に重み1　人事総務部が拾いやすくなった", head);
            case 1:
                return L.F("{0}の声には重みを置かなかった", head);
            default:
                return null;
        }
    }

    // 目標と実績の面の柱。年度末に閉じた号は閉じた年度の柱（閉じた後の計画は次の年度の物）、ほかは今の年度計画（取締役会の基準・目標と同じ読み元）
    private static IReadOnlyList<AppHeader.PlanPillar> PillarsOfIssue()
    {
        var closed = GameRun.ClosedYearPillarsOf(IssuePeriod());
        return closed != null ? AppHeader.PillarsOf(closed, closed.Length) : AppHeader.PlanPillars;
    }

    // 未払いの設備代（次期以降に払う）。閉期後の世界（GameRun.ReadWorld）の Core の値（Tick.CapexOutstanding・UI 用）を、新聞と同じ換算（億）で読む。会社は EntityId 1（添字 0 の会社・CoreLoop.Player と同じ）（発注書 11）
    private static float CapexUnpaidOku()
    {
        var world = GameRun.ReadWorld;
        if (world == null) return 0f;
        return Money.OkuLegacy(Carrier.Core.TickPipeline.Tick.CapexOutstanding(world, new Carrier.Core.Model.EntityId(1)).Raw);
    }

    // 支出の窓の確保済みの残りの字。閉期後の予約の合計から作る（0 のときだけ「すべて0.0」）
    private static string ReservedRemainNote()
    {
        // 確保済みは億ドルのまま（ユーザーの答え 58597ec2）
        var shown = Money.ShowOkuFine(Reserved());
        return shown == Money.ZeroOkuFine ? L.T("確保済みの残りはすべて0.00億ドル") : L.F("確保済みの残りは合計{0}ドル", Units.Oku(shown));
    }

    // 本編の入力元。口（INewspaperSource）を本編の値で満たす。値は呼ばれたときに読む
    private sealed class MainSource : INewspaperSource
    {
        public string Masthead => L.F("{0}末", AppHeader.Period);
        public int IssueNumber => IssuePeriod();

        public string HeaderTitle => L.T("確定した結果");

        public string HeaderStatus => L.T("✓ 保存済み");

        public string CompanyPosition => L.T("決裁と支出");

        public string ProceedRefusal() => null;

        // 年度末の号は三面（年次表彰）を足す
        public int PageCount => AwardsOfIssue() != null ? PaperPageCount + 1 : PaperPageCount;

        public NewspaperAwards Awards() => AwardsOfIssue();

        public NewspaperFront Front()
        {
            // 短縮の最後の期は次の期が無いので、払いが次の期に続くことを言う括弧は出さない（語を外すだけ）
            var judgmentTitle = !AnyApproved() ? L.T("稟議の扱い（承認なし）") : GameRun.IsTermEndPeriod(IssuePeriod()) ? L.T("稟議の扱い") : L.T("稟議の扱い（支払いは翌Qも）");
            var stamps = new NewspaperStamp[Outcomes.Count];
            for (var index = 0; index < Outcomes.Count; index++)
            {
                var outcome = Outcomes[index];
                stamps[index] = new NewspaperStamp
                {
                    Judgment = outcome.Judgment,
                    // 札の判の字は札の幅（印と 4 字まで）に入れる。「取締役会待ち」は 6 字で字に重なったので回覧の印と同じ「決議待」（記事と表は元の語・版 20 の通しプレイ A）
                    Word = GameRun.JudgmentKey(outcome.Judgment) == "未決" ? CarriedWord : GameRun.JudgmentKey(outcome.Judgment) == "取締役会待ち" ? L.T("決議待") : outcome.Judgment,
                    Label = outcome.Number + " " + TitleAt(index),
                    Kind = outcome.ExecutedAmount > 0f || index == 0 ? ArticleKind.AfterDecision : ArticleKind.Remaining,
                };
            }

            var subscribers = Subscribers();
            var subscribersBefore = SubscribersBefore();
            var cash = Cash();
            var cashEquation = CashEquation();
            var proposalPaid = ProposalPaid();
            var reserved = Reserved();
            return new NewspaperFront
            {
                Verdict = YearVerdict(),
                AwardBands = AwardBandsOfIssue(),
                HeroGrowth = ApprovalEffect() >= 0.05f,
                Headline = AppHeader.CompanyName + (L.IsJapanese ? "、\n" : ",\n") + SubscriberPhrase(),
                SubscribersBefore = subscribersBefore,
                Subscribers = subscribers,
                EffectLine = ExecutedProposalCount() > 0 ? ApprovalEffectValue() : null,
                EffectNote = ExecutedProposalCount() > 0 ? ApprovalEffectNote() : null,
                EffectJudgement = Mathf.Abs(ApprovalEffect()) < 0.05f ? Judgement.Neutral : Delta.Judge(ApprovalEffect(), true),
                Cash = cash,
                CashEquation = cashEquation,
                ProposalPaid = proposalPaid,
                Reserved = reserved,
                JudgmentsTitle = judgmentTitle,
                VoiceLine = VoiceText(),
                Stamps = stamps,
                ElectionTitle = IssueElection() != null ? ElectionHeadline(IssueElection()) : IssueBriefs().Count > 0 ? IssueBriefs()[0].Title : null,
                ElectionLines = IssueElection() != null ? new[] { ElectionShares(IssueElection()), L.F("法人税率 {0}", RateChange(CoreLoop.TaxRateTextOf(IssueElection().Before), CoreLoop.TaxRateTextOf(IssueElection().After))) }
                    : IssueBriefs().Count > 0 ? BriefLines() : null,
                TopKind = IssueElection() != null ? ArticleKind.Election : ArticleKind.Briefs,
            };
        }

        public NewspaperStatistics Statistics()
        {
            var approved = ApprovedProposalCount();
            var returned = ReturnedProposalCount();
            var carried = CarriedOverProposalCount();
            // 0 件の項は出さない（発注書 3）
            var parts = new List<string>();
            if (approved > 0) parts.Add(L.F("承認 {0}件", approved));
            if (returned > 0) parts.Add(L.F("差し戻し {0}件", returned));
            if (carried > 0) parts.Add(L.F("{0}件", (GameRun.IsTermEndPeriod(IssuePeriod()) ? L.T("未決 ") : L.T("持ち越し ")) + carried));
            return new NewspaperStatistics
            {
                Comparisons = BuildComparisons(),
                ComparisonOrder = new[] { 0, 2, 3, 1 },
                Summary = parts.Count > 0 ? L.F("今四半期は{0}", string.Join(L.Sep, parts)) : null,
                HelpWord = carried > 0 ? (GameRun.IsTermEndPeriod(IssuePeriod()) ? L.T("未決") : L.T("持ち越し")) : null,
                Expenses = BuildExpenses(),
            };
        }

        public IReadOnlyList<string> AppliedPolicies() => GameRun.AppliedPolicyNamesOf(IssuePeriod());

        public NewspaperGoals Goals() => new NewspaperGoals
        {
            PeriodLabel = IssuePeriodLabel(),
            Subscribers = Subscribers(),
            Midterm = GameRun.Extended && IssuePeriod() > GameRun.ShortTermPeriods,
            Pillars = PillarsOfIssue(),
            Verdict = YearVerdict(),
        };

        // 年度末に閉じた号の判定（「8年度の判定：未達」）。判定は期を閉じたときに決まり（docs/core/fiscal-plan.md:20）、閉じた後の計画は次の年度を指すので、年は次の年度の前の年（MeetingController.AnnualResultHeading と同じ読み）。
        // 年度末でない号は null（慣らしの年の末から出す）。結果は期末に新聞で受け取る（play-intent.md 6 行・ui-policy.md 原則 5）。スレッド 358e8cba「年度の結果が見づらい」
        private static string YearVerdict()
        {
            var plan = AppHeader.Plan;
            // 判定済みの年度が無いうちは出さない（慣らしの年も年度末に判定する・docs/core/fiscal-plan.md:24・MeetingController.AnnualResultShown と同じ JudgedYears で見る）
            if (plan == null || GameRun.ClosedYearPillarsOf(IssuePeriod()) == null || plan.LastVerdict < 0 || !MeetingController.AnnualResultShown(plan.JudgedYears)) return null;
            if (GameRun.Extended && IssuePeriod() > GameRun.ShortTermPeriods) return L.F("中計の判定：{0}", AppHeader.VerdictWord(plan.LastVerdict));
            return L.F("{0}年度の判定：{1}", GameRun.YearOfIndex(plan.NextYearIndex - 1), AppHeader.VerdictWord(plan.LastVerdict));
        }

        public NewspaperProcess Process()
        {
            // 行は閉じた期の結果から作る
            var rows = new List<NewspaperProcessRow>();
            for (var i = 0; i < GameRun.ProposalResults.Count && i < Outcomes.Count; i++)
            {
                var result = GameRun.ProposalResults[i];
                var outcome = Outcomes[i];
                rows.Add(new NewspaperProcessRow
                {
                    Matter = (ProposalBridge.LabelOfId(result.Id) ?? result.Number) + "　" + result.Title,
                    Proposer = result.Proposer,
                    Judgment = outcome.Judgment,
                    Amount = AmountCell(i, outcome.ExecutedAmount),
                });
            }
            return new NewspaperProcess { Rows = rows.ToArray() };
        }

        public NewspaperCompany Company()
        {
            var subscriberDelta = Subscribers() - SubscribersBefore();
            return new NewspaperCompany
            {
                Note = GameRun.PeriodNumber == 1 ? L.T("現金：四半期初め　加入者：四半期初めの値") : L.F("現金：四半期初め　加入者：{0}確定値", GameRun.LabelOf(GameRun.PeriodNumber - 1).Replace(" ", string.Empty)),
                SourceLine = L.F("{0}確定値", IssueNo()),
                Rows = new[]
                {
                    new[] { L.T("現金"), Money.Show(OpeningCash()), Money.Show(Cash()), SignedMoney(Money.RoundShown(Cash()) - Money.RoundShown(OpeningCash())), L.T("ドル") },
                    new[] { L.T("加入者"), Amount(SubscribersBefore()), Amount(Subscribers()), SignedAmount(subscriberDelta), L.T("万人") },
                    new[] { SpendComparisonName(), L.T("比較なし"), Money.Show(TotalSpend()), "—", L.T("ドル") },
                    new[] { L.T("四半期末の確保済み"), Money.ShowOkuFine(OpeningReservedOku()), Money.ShowOkuFine(Reserved()), SignedOku(Reserved() - OpeningReservedOku()), L.T("億ドル") },
                    new[] { L.T("信用格付"), "—", CoreLoop.RatingTextOf(GameRun.ReadWorld), "—", "—" },
                },
            };
        }

        public NewspaperExpenseFooter ExpenseFooter() => new NewspaperExpenseFooter
        {
            ReservedNote = ReservedRemainNote(),
            UnpaidCapexOku = CapexUnpaidOku(),
            Count = Outcomes.Count,
        };

        public NewspaperView.ArticleStory Article(ArticleKind kind, int index) => BuildStory(kind, index);

        public void ArticleOpened(ArticleKind kind, int index)
        {
        }
    }
}

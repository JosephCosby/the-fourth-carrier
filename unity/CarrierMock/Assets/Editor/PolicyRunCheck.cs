using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using UnityEngine;
using UnityEngine.UIElements;

// 承認以外の遊び方で 16 期を通す総合テスト。製品のコードは直さず、OK/NG を返すだけ。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod PolicyRunCheck.Run -quit -logFile <log>
// 絞り込み（省くと全部）: -policystyle=reject,return,alternate,cheap  -policyseed=1,2,3
// 出力: scratch/dec097/tutorial-test/policy-run.txt
// 期の進みは GameRunCheck.PlayTermPeriod をそのまま呼ぶ（private のため反射）。その前にこの検査が机の稟議を全件決める。
// PlayTermPeriod の固定の決裁（3 つに 1 つ）は全件決めた後は効かないはずなので、その拒否の数が想定どおりかを (2) で見る。
// 閉じた直後の新聞は読めない（PlayTermPeriod が閉じると同時に次の期へ進めるため）。読むのは次の期が開いた後の新聞。
public static class PolicyRunCheck
{
    private const int Items = 6;
    // (5) は外す。机は未読・回覧の窓は既読を出す（docs/showcase/rationale.md #16）
    private static readonly int[] CheckedItems = { 1, 2, 3, 4, 6 };
    private const float CheapOku = 0.5f;
    private static readonly string[] StyleKeys = { "reject", "return", "alternate", "cheap", "approve" };
    private static readonly string[] StyleNames = { "全部却下", "全部差し戻し（理由 1 つ）", "承認と却下を交互", "安い（申請 0.5 億ドル未満）だけ承認", "全部承認" };
    private static readonly string[] ItemNames =
    {
        string.Empty,
        "(1) 例外が出ない（16 期の通し）",
        "(2) 期が閉じて次の期に入る・止まらない（決裁が拒否されない）",
        "(3) 新聞の現金・加入者（期首→期末の比べを含む）と年度末の解任の理由の字が状態と一致",
        "(4) 16 期のあと（解任で早く終わるときも）終わりの画面に着く",
        string.Empty,
        "(6) 差し戻した案が次の期の判断待ちに残る",
    };
    private static readonly long[] AllSeeds = { 1L, 2L, 3L };

    private static readonly MethodInfo PlayPeriodMethod = typeof(GameRunCheck).GetMethod("PlayTermPeriod", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly FieldInfo FailureReason = typeof(GameRunCheck).GetField("_why", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly FieldInfo TermRejectedCount = typeof(GameRunCheck).GetField("_termRejected", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo TermLabelsMethod = typeof(GameRunCheck).GetMethod("CheckTermLabels", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo AmountMethod = typeof(NewspaperView).GetMethod("Amount", BindingFlags.NonPublic | BindingFlags.Static);
    private static readonly MethodInfo BuildPageMethod = typeof(NewspaperView).GetMethod("BuildPage", BindingFlags.NonPublic | BindingFlags.Instance);

    public static void Run()
    {
        if (PlayPeriodMethod == null || FailureReason == null || TermRejectedCount == null || TermLabelsMethod == null
            || AmountMethod == null || BuildPageMethod == null)
            throw new InvalidOperationException("GameRunCheck・画面の非公開の口の名前が変わった（PlayTermPeriod・_why・_termRejected・CheckTermLabels・Amount・BuildPage）");

        var styles = StyleList(Arg("policystyle"));
        var seeds = SeedList(Arg("policyseed"));
        var lines = new List<string>
        {
            "# 総合テスト（承認以外の遊び方・16 期の通し） " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture),
            "# 差し戻しの理由は Core の基本理由 1 つ（費用＝規模 80%）。入口に理由の選択は無い",
            "# (6) の下の詳細 NG（残らない差し戻し）の原因の候補: src/Carrier.Core/Governance/ProposalPresidentDecision.cs:190（新版を作らず return）と src/Carrier.Core/Governance/ProposalGenerator.cs:198（同じ種類の稟議を塞ぐ判定）",
        };
        var total = 0;
        var passed = 0;
        foreach (var style in styles)
        {
            foreach (var seed in seeds)
            {
                var combo = RunCombo(style, seed);
                foreach (var item in CheckedItems)
                {
                    total++;
                    var label = StyleNames[style] + " シード" + seed + " " + ItemNames[item];
                    if (combo.Bad[item] == 0)
                    {
                        passed++;
                        lines.Add("OK " + label + "（" + combo.Summary(item) + "）");
                    }
                    else
                    {
                        lines.Add("NG " + label + " 理由: " + combo.First[item] + "（この組で " + combo.Bad[item] + " 件）");
                    }
                }

                foreach (var lost in combo.Lost)
                    lines.Add("NG " + StyleNames[style] + " シード" + seed + " (6) の詳細: 期 " + lost.Period + " 案件 " + lost.Number + "「" + lost.Title + "」（第 " + lost.Version + " 版・系列 " + lost.SeriesId + "）は次の期の判断待ちに無い。同じ種類・市場・部署・区分の稟議は後の期に" + (combo.ReappearedAfter(lost) ? "出た" : "出なかった"));
                lines.Add("# " + StyleNames[style] + " シード" + seed + " 所要 " + combo.Seconds.ToString("0.0", CultureInfo.InvariantCulture) + " 秒・期 " + combo.Periods + "・終わり " + combo.EndNote);
            }
        }

        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK");
        var dir = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", "..", "scratch", "dec097", "tutorial-test"));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, "policy-run.txt");
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        UnityEngine.Debug.Log("PolicyRunCheck: " + passed + " / " + total + " OK を書いた: " + path);
    }

    private sealed class Vanished
    {
        public int Period;
        public string Number;
        public string Title;
        public int Version;
        public int SeriesId;
        public string Key;
    }

    private sealed class Combo
    {
        public readonly int[] Bad = new int[Items + 1];
        public readonly string[] First = new string[Items + 1];
        public readonly string[] Extra = new string[Items + 1];
        public readonly List<Vanished> Lost = new List<Vanished>();
        public readonly List<(int Period, string Key, int SeriesId)> TrayKeys = new List<(int Period, string Key, int SeriesId)>();
        public int Periods;
        public bool Ended;
        public string EndNote = "未";
        public double Seconds;
        public int TermAttempts;
        public int Decisions;
        public int ReturnWithoutSuccessor;
        public int CarriedExpected;
        public int CarriedFound;

        public void Mark(int item, string why)
        {
            if (Bad[item] == 0) First[item] = why;
            Bad[item]++;
        }

        public bool ReappearedAfter(Vanished lost) => TrayKeys.Exists(k => k.Period > lost.Period && k.Key == lost.Key && k.SeriesId != lost.SeriesId);

        public string Summary(int item) => "期 " + Periods + "・終わり " + EndNote + (string.IsNullOrEmpty(Extra[item]) ? string.Empty : "・" + Extra[item]);
    }

    private static Combo RunCombo(int style, long seed)
    {
        var c = new Combo();
        var saved = GameRun.GameEnded;
        var notices = 0;
        GameRun.GameEnded = () => notices++;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed, GameRun.ShortTermPeriods);
            for (var period = 1; period <= GameRun.ShortTermPeriods && !c.Ended; period++)
            {
                c.Periods = period;
                var carried = DecidePeriod(c, style);
                var before = GameRun.PeriodNumber;
                var rejectedBefore = (int)TermRejectedCount.GetValue(null);
                var step = (int)PlayPeriodMethod.Invoke(null, new object[] { null });
                var fixedRejected = (int)TermRejectedCount.GetValue(null) - rejectedBefore;
                if (fixedRejected != c.TermAttempts)
                    c.Mark(2, "期 " + before + ": PlayTermPeriod の固定の決裁が動いた（拒否の数 " + fixedRejected + "・想定 " + c.TermAttempts + "）");
                if (step < 0)
                {
                    c.Mark(2, "期 " + before + ": " + LastFailure());
                    break;
                }

                CheckNewspaper(c, before);
                if (step == 1)
                {
                    c.Ended = true;
                    break;
                }

                if (GameRun.Phase != GameRun.PhaseKind.Open || GameRun.PeriodNumber != before + 1)
                    c.Mark(2, "期 " + before + " の後の期が " + GameRun.PeriodNumber + "（期の状態 " + GameRun.Phase + "）");
                CheckCarried(c, before, carried);
            }

            if (!c.Ended && c.Bad[2] == 0) c.Mark(2, "期 " + GameRun.ShortTermPeriods + " の後も終わらない（期の状態 " + GameRun.Phase + "・期番号 " + GameRun.PeriodNumber + "）");
            CheckEnd(c, notices);
        }
        catch (Exception e)
        {
            var inner = e is TargetInvocationException && e.InnerException != null ? e.InnerException : e;
            c.Mark(1, "期 " + c.Periods + " で例外 " + inner.GetType().Name + ": " + inner.Message.Replace('\n', ' '));
            foreach (var item in CheckedItems)
                if (item > 1 && c.Bad[item] == 0) c.Mark(item, "例外で途中まで（期 " + c.Periods + "）");
        }
        finally
        {
            GameRun.GameEnded = saved;
        }

        c.Seconds = watch.Elapsed.TotalSeconds;
        return c;
    }

    // 机の稟議を遊び方どおりに全件決める。差し戻しで次の版ができた案の印（系列・版）を返す。次の版が無い差し戻しは Lost に積む
    private static List<(int SeriesId, int Version)> DecidePeriod(Combo c, int style)
    {
        var carried = new List<(int SeriesId, int Version)>();
        var rows = ProposalBridge.Build();
        c.TermAttempts = 0;
        for (var j = 0; j < rows.Count; j++)
        {
            if (j % 3 != 2) c.TermAttempts++;
            var row = rows[j];
            var decision = Choose(style, j, row);
            var old = GameRun.World.Governance.Proposals.Find(x => x.Id == row.CoreId && x.Version == row.CoreVersion);
            if (!ProposalBridge.Decide(row, decision, out var reason))
            {
                c.Mark(2, "期 " + c.Periods + " 案件 " + row.Number + "（" + decision + "）の決裁が拒否: " + reason);
                continue;
            }

            c.Decisions++;
            if (decision == HqProposalView.Decision.Return && old != null)
            {
                var successor = GameRun.World.Governance.Proposals.Find(x => x.SeriesId == old.SeriesId && x.Version == old.Version + 1);
                if (successor == null)
                {
                    c.ReturnWithoutSuccessor++;
                    var title = ProposalBridge.TitleOfState(old);
                    c.Lost.Add(new Vanished { Period = c.Periods, Number = row.Number, Title = title, Version = old.Version, SeriesId = old.SeriesId, Key = KeyOf(old) });
                    c.Mark(6, "期 " + c.Periods + " 案件 " + row.Number + "（" + title + "・第 " + old.Version + " 版）: 差し戻し後に新版が無く、次の期の判断待ちに残らない");
                }
                else carried.Add((successor.SeriesId, successor.Version));
            }
        }

        return carried;
    }

    private static HqProposalView.Decision Choose(int style, int index, HqProposalView.Proposal row)
    {
        switch (style)
        {
            case 0: return HqProposalView.Decision.Reject;
            case 1: return HqProposalView.Decision.Return;
            case 2: return index % 2 == 0 ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            case 3: return CostOf(row) < CheapOku ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            // 全部承認は、ほかの遊び方と同じシードで終わり方を比べるため（20261111-21158353）
            default: return HqProposalView.Decision.Approve;
        }
    }

    private static float CostOf(HqProposalView.Proposal row)
    {
        var p = GameRun.World.Governance.Proposals.Find(x => x.Id == row.CoreId && x.Version == row.CoreVersion);
        return p == null ? float.MaxValue : (float)Money.OkuLegacy(p.Forecast.CurrentQuarterSpend.Raw);
    }

    private static string KeyOf(ProposalState p) => p.Kind + "|" + p.RegionId + "|" + p.LeadDepartmentId + "|" + p.SegmentId;

    private static string RouteOf(int reason) => reason == AnnualReview.ReasonDistrust ? "A 達成度" : reason == AnnualReview.ReasonLoss ? "B 営業赤字" : reason == AnnualReview.ReasonCash ? "C 使用可能現金" : "不明";

    // (3) 新聞の現金・加入者。前期の結果（LastResult）と閉じた後の状態を照らし、新聞の字（期末の現金・期首→期末・加入者の比べ）を読む
    private static void CheckNewspaper(Combo c, int period)
    {
        var result = GameRun.LastResult;
        if (result == null)
        {
            c.Mark(3, "期 " + period + ": 新聞の値（前期の結果）が無い");
            return;
        }

        var world = GameRun.ReadWorld;
        var cash = CoreLoop.CashOkuOf(world);
        var subs = CoreLoop.SubscribersManOf(world);
        if (Math.Abs(result.CashAfter - cash) > 0.0001f || Math.Abs(result.SubsAfter - subs) > 0.0001f)
        {
            c.Mark(3, "期 " + period + ": 新聞の期末の現金 " + result.CashAfter + "・加入者 " + result.SubsAfter + "が、閉じた後の状態（現金 " + cash + "・加入者 " + subs + "）と違う");
            return;
        }

        var where = "（読んだ時の期 " + GameRun.PeriodNumber + "・" + GameRun.Phase + "）";
        var newspaper = new NewspaperView();
        var texts = Texts(newspaper.Root);
        var cashText = Money.Show(cash);
        if (!texts.Contains(cashText))
        {
            c.Mark(3, "期 " + period + ": 新聞に期末の現金「" + cashText + "」が無い" + where);
            return;
        }

        var subsText = (string)AmountMethod.Invoke(null, new object[] { subs });
        if (!texts.Exists(t => t.Contains(subsText)))
        {
            c.Mark(3, "期 " + period + ": 新聞に加入者「" + subsText + "」が無い" + where);
            return;
        }

        // 比べの行は前の欄（前期の期首・前期の加入者）と今の欄（期末）を別の字で出す（NewspaperView.ComparisonRow）
        var rows = new Dictionary<string, (string Before, string After)>();
        // 比べの行は統計の頁（頁 2 枚目・BuildPage(1)）にだけ組まれ、表紙の組みには無い
        var statisticsPage = (VisualElement)BuildPageMethod.Invoke(newspaper, new object[] { 1 });
        foreach (var row in statisticsPage.Query<VisualElement>(className: "newspaper__comparison-row").ToList())
        {
            var name = row.Q<Label>(className: "newspaper__comparison-name")?.text;
            if (name == null) continue;
            rows[name] = (row.Q<Label>(className: "newspaper__comparison-before")?.text, row.Q<Label>(className: "newspaper__comparison-after")?.text);
        }

        if (!rows.ContainsKey("現金") || !rows.ContainsKey("加入者"))
        {
            c.Mark(3, "期 " + period + ": 新聞の比べの行（現金・加入者）が無い" + where);
            return;
        }

        var cashBefore = Money.Show(result.CashBefore);
        var cashRow = rows["現金"];
        if (cashRow.Before != cashBefore || cashRow.After != cashText)
            c.Mark(3, "期 " + period + ": 新聞の現金の比べ（前の欄「" + cashRow.Before + "」・今の欄「" + cashRow.After + "」）が前期の期首 " + cashBefore + "→期末 " + cashText + " と違う" + where);

        var subsBefore = (string)AmountMethod.Invoke(null, new object[] { result.SubsBefore });
        var peopleRow = rows["加入者"];
        if (peopleRow.Before != subsBefore || peopleRow.After != subsText)
            c.Mark(3, "期 " + period + ": 新聞の加入者の比べ（前の欄「" + peopleRow.Before + "」・今の欄「" + peopleRow.After + "」）が " + subsBefore + "→" + subsText + " と違う" + where);
    }

    // (6) 差し戻した案（次の版ができたもの）が、次の期の判断待ちの一覧に出ているか。次の期の一覧は TrayKeys に積む（残らない案の再出現を見る）
    private static void CheckCarried(Combo c, int period, List<(int SeriesId, int Version)> carried)
    {
        var tray = GameRun.Tray;
        foreach (var item in carried)
        {
            var p = GameRun.World.Governance.Proposals.Find(x => x.SeriesId == item.SeriesId && x.Version == item.Version);
            if (p == null) c.Mark(6, "期 " + period + ": 差し戻した案（系列 " + item.SeriesId + "・第 " + item.Version + " 版）が次の期に無い");
            else if (!GameRun.IsDecidable(p.Status)) c.Mark(6, "期 " + period + ": 差し戻した案（系列 " + item.SeriesId + "）が判断待ちの状態でない（" + p.Status + "）");
            else if (!tray.Any(t => t.Id == p.Id && t.Version == p.Version)) c.Mark(6, "期 " + period + ": 差し戻した案（系列 " + item.SeriesId + "）が次の期の判断待ちの一覧に出ていない");
            else c.CarriedFound++;
        }

        foreach (var t in tray)
        {
            var p = GameRun.World.Governance.Proposals.Find(x => x.Id == t.Id && x.Version == t.Version);
            if (p != null) c.TrayKeys.Add((GameRun.PeriodNumber, KeyOf(p), p.SeriesId));
        }

        c.CarriedExpected += carried.Count;
        c.Extra[6] = "差し戻しの新版 " + c.CarriedExpected + " 件のうち次の期に " + c.CarriedFound + " 件（次の版の無い差し戻し " + c.ReturnWithoutSuccessor + " 件）";
        c.Extra[2] = "決裁 " + c.Decisions + " 件";
    }

    // (4) 終わり。通知は 1 回・終わりの種類に合う最終業績録・解任なら社長室を去る画面が 1 択。(3) の年度末の字（解任の理由・経路 C の使用可能現金）も見る
    private static void CheckEnd(Combo c, int notices)
    {
        if (!c.Ended)
        {
            c.Mark(4, "終わりに着かない（期 " + c.Periods + "・期の状態 " + GameRun.Phase + "）");
            return;
        }

        if (GameRun.Phase != GameRun.PhaseKind.Ended)
        {
            c.Mark(4, "終わったのに期の状態が " + GameRun.Phase);
            return;
        }

        if (notices != 1) c.Mark(4, "終わりの通知（GameEnded）が " + notices + " 回（想定 1）");
        if (GameRun.CloseBoardAtTermEnd()) c.Mark(4, "終わった後に取締役会を閉じる操作が真を返した");
        switch (GameRun.EndedBy)
        {
            case GameRun.EndKind.Dismissed:
            {
                c.EndNote = "解任（期 " + GameRun.EndPeriodNumber + "・経路 " + RouteOf(GameRun.EndReason) + "）";
                var choices = new LeaveView(() => { }, GameRun.LabelOf(GameRun.EndPeriodNumber) + " 取締役会").Root.Query<Button>(className: "leave__choice").ToList().Count(button => button.enabledSelf);
                if (choices != 1) c.Mark(4, "解任の社長室を去る画面の押せる選択が " + choices + " 件（想定 1）");
                var endingTexts = Texts(new EndingView(() => { }).Root);
                var subs = CoreLoop.SubscribersManOf(GameRun.EndWorld).ToString("0.0", CultureInfo.InvariantCulture) + "万人";
                if (!endingTexts.Exists(t => t.Contains(subs))) c.Mark(4, "最終業績録に終わりの加入者（" + subs + "）が無い");
                if (GameRun.EndReason == AnnualReview.ReasonCash)
                {
                    var cashText = "使える現金 " + CoreLoop.OkuText(CoreLoop.UsableCashOf(GameRun.EndWorld));
                    if (!endingTexts.Exists(t => t.Contains(cashText))) c.Mark(3, "解任の理由（経路 C）の字に「" + cashText + "」が無い（状態の終わりの世界と違う）");
                }

                break;
            }
            case GameRun.EndKind.TermWon:
            case GameRun.EndKind.TermUnfinished:
            {
                c.EndNote = GameRun.EndedBy == GameRun.EndKind.TermWon ? "勝ち" : "準備未了";
                var args = new object[] { null };
                if (!(bool)TermLabelsMethod.Invoke(null, args)) c.Mark(4, "最終業績録の字: " + args[0]);
                if (Texts(new EndingView(() => { }).Root).Count == 0) c.Mark(4, "最終業績録に字が無い");
                break;
            }
            case GameRun.EndKind.Bankrupt:
                if (Texts(new EndingView(() => { }).Root).Count == 0) c.Mark(4, "最終業績録に字が無い");
                break;
            default:
                c.Mark(4, "終わりの理由が無い（" + GameRun.EndedBy + "）");
                break;
        }
    }

    private static string LastFailure() => FailureReason.GetValue(null) as string ?? "理由なし";

    private static List<string> Texts(VisualElement root)
    {
        var texts = new List<string>();
        if (root == null) return texts;
        texts.AddRange(root.Query<Label>().ToList().Select(label => (label.text ?? string.Empty).Replace("\n", string.Empty)));
        texts.AddRange(root.Query<Button>().ToList().Select(button => button.text ?? string.Empty));
        return texts;
    }

    private static string Arg(string key)
    {
        var prefix = "-" + key + "=";
        foreach (var arg in Environment.GetCommandLineArgs())
            if (arg.StartsWith(prefix, StringComparison.Ordinal)) return arg.Substring(prefix.Length);
        return null;
    }

    private static List<int> StyleList(string arg)
    {
        if (arg == null) return Enumerable.Range(0, StyleKeys.Length).ToList();
        var list = arg.Split(',').Select(key => Array.IndexOf(StyleKeys, key.Trim())).ToList();
        if (list.Any(index => index < 0)) throw new ArgumentException("-policystyle の名前が違う: " + arg);
        return list;
    }

    private static List<long> SeedList(string arg)
    {
        if (arg == null) return AllSeeds.ToList();
        return arg.Split(',').Select(seed => long.Parse(seed.Trim(), CultureInfo.InvariantCulture)).ToList();
    }
}

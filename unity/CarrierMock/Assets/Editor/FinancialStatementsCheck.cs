using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using UnityEngine;

// 財務諸表（FinancialStatements と GameRun の記録）を値で検査する（GameRunCheck と同じ回し方）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod FinancialStatementsCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/unityroom/fs-check.txt（OK/NG の行と合計。NG の行には理由を付ける）。
// 期待値は製品の関数に頼らない: 百万ドルは 120,000,000 CU を直書きし、億ドルは 12,000,000,000 CU を直書きし、
// 勘定の値は Core（WorldState）から直接読んで控える。
public static class FinancialStatementsCheck
{
    private const string DefaultDir = "scratch/dec097/unityroom";
    private const string CheckName = "fs-check.txt";
    private const int ExpectedItems = 16;
    private const int Periods = 8;
    private static readonly long[] Seeds = { 950301L, 424242L, 77777L };
    private static readonly FinancialStatements.Kind[] Kinds =
    {
        FinancialStatements.Kind.ProfitAndLoss,
        FinancialStatements.Kind.BalanceSheet,
        FinancialStatements.Kind.CashFlow,
    };
    // 貸借対照表の対象科目（A-11 は含めない）。資産 12・負債 4・純資産 3
    private static readonly string[] ExpectedBalanceCodes =
    {
        "A-01", "A-02", "A-03", "A-04", "A-05", "A-06", "A-07", "A-08", "A-09", "A-10", "A-12", "A-13",
        "L-01", "L-02", "L-03", "L-04", "E-01", "E-02", "E-03",
    };
    // 営業利益の内側（P-08）の科目。Core の ChartOfAccounts.P08Members と同じ集合を、検査の側で書き直す
    private static readonly Account[] Pl08Accounts =
    {
        Account.P01_Revenue, Account.P02_Personnel, Account.P03_EquipmentMaintenance, Account.P04_SellingAdvertising,
        Account.P05_OtherOperating, Account.P06_DepreciationEquipment, Account.P07_AmortizationLicense,
        Account.P18_LicenseAnnualFee, Account.P22_GoodwillAmortization, Account.P23_UsoFundContribution,
    };

    private static string _why;
    private static string _note;
    private static string _lastDecisionReason = string.Empty;
    private static List<SeedRun> _runs;

    // 期ごとに Core から控えた値（期 0 は開始時点。開始時点の期首は控えない）
    private sealed class Record
    {
        public int Period;
        public bool HasOpening;
        public long OpeningCash;
        public long OpeningRetained;
        public long[] Accounts;
        public long[] PlAcc;
        public long[] CfAcc;
    }

    // 画面が出す表示（当期・前期の列と、三表の行）
    private sealed class Shown
    {
        public int Period;
        public string CurrentHeader;
        public string PriorHeader;
        public bool HasPrior;
        public string OperatingCf;
        public readonly List<StatementRow>[] Rows = new List<StatementRow>[3];
    }

    private sealed class SeedRun
    {
        public long Seed;
        public string Error;
        public Shown Start;
        public readonly List<Shown> Closed = new List<Shown>();
        public readonly Dictionary<int, Record> Records = new Dictionary<int, Record>();
        public readonly List<string> AdvanceErrors = new List<string>();
        public int HistoryCount;
        // 解任の議案で期を進められなくなった期（年度を 1 つ以上通した後だけ・それまでの表を確かめる）。止まらなければ Periods
        public int LastPeriod = Periods;
    }

    public static void Run()
    {
        var lines = new List<string>();
        lines.Add(Line("(a)", "B/S の恒等式: 資産合計 − 負債合計 − 純資産合計 = 0（画面の行の金額から・当期末と前期末）・資産合計が資産の項目の和", CheckBalance));
        lines.Add(Line("(b)", "C/F の恒等式: 期首残高＋営業＋投資＋財務 = 期末残高（画面の行から）・3 区分は Core の CfAcc と区分ごとに一致", CheckCashFlow));
        lines.Add(Line("(c)", "P/L の整合: 当期純利益 = 記帳科目の和の符号反転（Core）・表の小計の算術・E-02 の増減と当期純利益", CheckProfitAndLoss));
        lines.Add(Line("(d)", "画面の数の換算: 百万ドル（120,000,000 CU）と増減（表示値どうしの差）が、検査の側の換算と一致", CheckConversion));
        lines.Add(Line("(e)", "開始直後の表が出て、前期の列は「—」（開始時点の名）。1 期目の閉期後は前期の名が「開始時点」", CheckStart));
        lines.Add(Line("(f)", "Advance の前後で、表示する両期の番号・全行・増減が変わらない", CheckAdvanceInvariant));
        lines.Add(Line("(g)", "2 期目以降の閉期後、前期の列が直前に閉じた期の当期の値と一致（全行）", CheckPriorColumn));
        lines.Add(Line("(h)", "営業 CF の文字（マップ・エリア・情報の置き換え先）が Core の営業 CF の億ドル換算と一致・固定 2.8 が 3 画面に残らない", CheckOperatingCf));
        lines.Add(Line("(i)", "B/S の対象科目は A-11 を含まず、資産 12・負債 4・純資産 3 の科目コードと一致", CheckBalanceCodes));
        lines.Add(Line("(j)", "固定ケース: 120,000,000 CU→1・−0.4 百万ドル→0（−0 を出さない）・−0.6→△1・2 行の丸め差・億ドルの符号", CheckFixedCases));
        lines.Add(Line("(k)", "3 シード × 8 期の通しが例外なく終わり、記録は直近 8 期まで持つ", CheckRuns));
        lines.Add(Line("(l)", "ResetAll で記録が消え、StartNew で開始時点の記録が立つ", CheckResetAndStart));
        lines.Add(Line("(m)", "R-07 (a): マップの営業利益の行が FinancialStatements.OperatingIncomeOkuText() を呼ぶ（固定の数字で出さない）", CheckOperatingCfCalls));
        lines.Add(Line("(n)", "R-07 (b): 画面に出す行の絞り込み（前期だけ・当期だけ非ゼロ・両期ゼロ・前期なし・見出しと小計）の固定ケース", CheckVisibleCases));
        lines.Add(Line("(o)", "R-07 (c): 期首現金＝前期末（連続する期・Core の現金と、画面の C/F の期首残高・期末残高）", CheckOpeningContinuity));
        lines.Add(Line("(p)", "C/F の 3 区分は両期が 0 でも画面の行に残る（前期なし・前期あり）。0 の P/L の科目（人件費）は従来どおり隠れる", CheckCashFlowSectionRows));

        var passed = 0;
        foreach (var line in lines) if (line.StartsWith("OK ", StringComparison.Ordinal)) passed++;
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");
        if (_runs != null)
            foreach (var run in _runs)
                if (run.Error == null && run.LastPeriod < Periods) lines.Add("注: シード " + run.Seed + " は期 " + run.LastPeriod + " の後に解任の議案が出て期を進められないので、そこまでの " + run.LastPeriod + " 期の表を確かめた");
        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var checkPath = Path.Combine(dir, CheckName);
        File.WriteAllText(checkPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("FinancialStatementsCheck: " + passed + " / " + ExpectedItems + " OK を書いた: " + checkPath);
    }

    private static bool Fail(string why)
    {
        _why = why;
        return false;
    }

    private static string Line(string item, string text, Func<bool> test)
    {
        _why = null;
        _note = null;
        try
        {
            if (test()) return "OK " + item + " " + text + (_note == null ? string.Empty : "（" + _note + "）");
            return "NG " + item + " " + text + " 理由: " + (_why ?? "理由を書いていない条件が偽");
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }

    private static List<SeedRun> EnsureRuns()
    {
        if (_runs != null) return _runs;
        _runs = new List<SeedRun>();
        foreach (var seed in Seeds) _runs.Add(RunSeed(seed));
        return _runs;
    }

    // シード 1 本を 8 期回す。決裁（窓口）→ 閉期（TryClosePeriod）→ 次の期（Advance）の順。閉期の前後で Core の値を控える
    private static SeedRun RunSeed(long seed)
    {
        var run = new SeedRun { Seed = seed };
        try
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            run.Start = CaptureShown();
            run.Records[0] = RecordOf(0, GameRun.World, false, 0, 0);
            for (var period = 1; period <= Periods; period++)
            {
                if (!PlayDecisions())
                {
                    run.Error = "期 " + period + " の決裁が拒否された: " + _lastDecisionReason;
                    return run;
                }

                var opening = GameRun.World;
                var openingCash = CashOf(opening.Accounts);
                var openingRetained = Raw(opening.Accounts, Account.E02_RetainedEarnings);
                if (!HqProposalView.TryClosePeriod())
                {
                    run.Error = "期 " + period + " を閉じられない（期の状態 " + GameRun.Phase + "）";
                    return run;
                }

                run.Records[period] = RecordOf(period, GameRun.PendingWorld, true, openingCash, openingRetained);
                var closed = CaptureShown();
                if (closed == null)
                {
                    run.Error = "期 " + period + " の閉期後に表示する期が無い";
                    return run;
                }

                run.Closed.Add(closed);
                if (period == Periods) break;
                if (!GameRun.CanAdvance && period >= Carrier.Core.Economy.EconParams.TicksPerYear && GameRun.PendingWorld != null && GameRun.PendingWorld.FiscalPlan.MotionPending)
                {
                    run.LastPeriod = period;
                    break;
                }

                if (!GameRun.CanAdvance)
                {
                    run.Error = "期 " + period + " の後に次の期へ進めない（期の状態 " + GameRun.Phase + "）";
                    return run;
                }

                GameRun.Advance();
                var afterAdvance = CaptureShown();
                var difference = FirstDifference(closed, afterAdvance);
                if (difference != null) run.AdvanceErrors.Add("期 " + period + " の Advance で表示が変わった: " + difference);
            }

            run.HistoryCount = GameRun.StatementHistory.Count;
        }
        catch (Exception e)
        {
            run.Error = e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }

        return run;
    }

    // 決裁: 3 つに 2 つは承認・却下（GameRunCheck の PlayPeriod と同じ並べ方）
    private static bool PlayDecisions()
    {
        var rows = ProposalBridge.Build();
        for (var j = 0; j < rows.Count; j++)
        {
            if (j % 3 == 2) continue;
            var decision = j % 3 == 0 ? HqProposalView.Decision.Approve : HqProposalView.Decision.Reject;
            // 承認が押せない案（同じ料金を承認済み・実行できない）は決めずに飛ばす。却下は部署の士気を下げ、押せた頃（承認しても実行されず効果なし）と筋が変わる
            if (decision == HqProposalView.Decision.Approve && ProposalBridge.ApprovalBlockedText(rows[j]) != null) continue;
            if (ProposalBridge.Decide(rows[j], decision, out var reason)) continue;
            _lastDecisionReason = "案件 " + rows[j].Number + "（" + decision + "）: " + reason;
            return false;
        }

        return true;
    }

    private static Record RecordOf(int period, WorldState world, bool hasOpening, long openingCash, long openingRetained)
    {
        var record = new Record
        {
            Period = period,
            HasOpening = hasOpening,
            OpeningCash = openingCash,
            OpeningRetained = openingRetained,
            Accounts = new long[Dim.Accounts],
            PlAcc = new long[Dim.PlItems],
            CfAcc = new long[Dim.CfSections],
        };
        for (var a = 0; a < Dim.Accounts; a++) record.Accounts[a] = world.Accounts[WorldState.IdxCA(0, a)].Raw;
        for (var i = 0; i < Dim.PlItems; i++) record.PlAcc[i] = world.PlAcc[i].Raw;
        for (var s = 0; s < Dim.CfSections; s++) record.CfAcc[s] = world.CfAcc[s].Raw;
        return record;
    }

    private static Shown CaptureShown()
    {
        if (!FinancialStatements.TryShown(out var current, out var prior)) return null;
        var shown = new Shown
        {
            Period = current.PeriodNumber,
            CurrentHeader = FinancialStatements.HeaderOf(current),
            PriorHeader = FinancialStatements.HeaderOf(prior),
            HasPrior = prior != null,
            OperatingCf = FinancialStatements.OperatingCfOkuText(),
        };
        for (var k = 0; k < Kinds.Length; k++) shown.Rows[k] = FinancialStatements.Rows(Kinds[k], current, prior);
        return shown;
    }

    private static string FirstDifference(Shown a, Shown b)
    {
        if (a == null || b == null) return "表示が無い";
        if (a.Period != b.Period || a.CurrentHeader != b.CurrentHeader || a.PriorHeader != b.PriorHeader) return "期の名か番号が違う";
        for (var k = 0; k < Kinds.Length; k++)
        {
            if (a.Rows[k].Count != b.Rows[k].Count) return "行数が違う（表 " + k + "）";
            for (var i = 0; i < a.Rows[k].Count; i++)
            {
                var x = a.Rows[k][i];
                var y = b.Rows[k][i];
                if (x.Name != y.Name || x.Current != y.Current || x.Prior != y.Prior || x.HasPrior != y.HasPrior)
                    return "行 " + x.Name + "（表 " + k + "）の値が違う";
            }
        }

        return null;
    }

    private static long Raw(long[] accounts, Account account) => accounts[AccountInfo.Index(account)];

    private static long CashOf(long[] accounts) =>
        Raw(accounts, Account.A01_Cash) + Raw(accounts, Account.A02_RestrictedCashBidBond) + Raw(accounts, Account.A11_AiInvestorPoolCash);

    private static long CashOf(Carrier.Core.Model.Money[] accounts) =>
        accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))].Raw
        + accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A02_RestrictedCashBidBond))].Raw
        + accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A11_AiInvestorPoolCash))].Raw;

    private static long Raw(Carrier.Core.Model.Money[] accounts, Account account) => accounts[WorldState.IdxCA(0, AccountInfo.Index(account))].Raw;

    // 百万ドルの期待値（120,000,000 CU を直書き・0 から遠ざかる側に四捨五入・負は「△」・0 に符号を付けない）
    private static string ExpectMillion(long cu)
    {
        var m = Math.Round((decimal)cu / 120000000m, 0, MidpointRounding.AwayFromZero);
        var digits = Math.Abs(m).ToString("#,##0", CultureInfo.InvariantCulture);
        return m < 0m ? "△" + digits : digits;
    }

    // 百万ドルへの丸め（検査の側の式・120,000,000 を直書き）
    private static long ExpectRound(long cu) => (long)Math.Round((decimal)cu / 120000000m, 0, MidpointRounding.AwayFromZero);

    // 増減の期待値（表示値どうしの差の整数を、符号つきの文字に）
    private static string ExpectChangeText(long millions)
    {
        if (millions == 0) return "0";
        var digits = Math.Abs(millions).ToString("#,##0", CultureInfo.InvariantCulture);
        return millions > 0 ? "＋" + digits : "△" + digits;
    }

    // 億ドルの期待値（12,000,000,000 CU を直書き・1 桁・0 は「0.0」）
    private static string ExpectSignedOku(long cu)
    {
        // 1 万ドル＝1,200,000 CU に丸め、1 億以上は億と万を併記（ユーザーの答え 58597ec2 の B）
        var man = Math.Round((decimal)cu / 1200000m, 0, MidpointRounding.AwayFromZero);
        if (man == 0m) return "0";
        var abs = Math.Abs(man);
        var oku = decimal.Truncate(abs / 10000m);
        var rest = abs - oku * 10000m;
        var text = oku == 0m ? rest.ToString("#,0", CultureInfo.InvariantCulture) + "万"
            : oku.ToString("#,0", CultureInfo.InvariantCulture) + "億" + (rest == 0m ? string.Empty : rest.ToString("#,0", CultureInfo.InvariantCulture) + "万");
        return man < 0m ? "−" + text : "＋" + text;
    }

    // 画面の行の金額から、貸借の恒等式を見る。区分は見出しで決める（資産・負債・純資産）
    private static bool BalanceHolds(List<StatementRow> rows, bool prior, out string message)
    {
        long assets = 0;
        long liabilities = 0;
        long equity = 0;
        long assetSubtotal = 0;
        var section = 0;
        foreach (var row in rows)
        {
            if (row.IsHeading)
            {
                if (row.Name == "資産の部") section = 1;
                else if (row.Name == "負債の部") section = 2;
                else if (row.Name == "純資産の部") section = 3;
                continue;
            }

            if (row.Name == "資産合計") assetSubtotal = prior ? row.Prior : row.Current;
            if (row.IsSubtotal || row.Code.Length == 0) continue;
            var value = prior ? row.Prior : row.Current;
            if (section == 1) assets += value;
            else if (section == 2) liabilities += value;
            else if (section == 3) equity += value;
        }

        var difference = assets - liabilities - equity;
        var label = prior ? "前期末" : "当期末";
        if (assetSubtotal != assets)
        {
            message = label + " の資産合計 " + assetSubtotal + " と資産の項目の和 " + assets + " が違う";
            return false;
        }

        message = difference == 0 ? null : label + " の差 " + difference + " CU（資産 " + assets + "・負債 " + liabilities + "・純資産 " + equity + "）";
        return difference == 0;
    }

    private static bool CheckBalance()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            foreach (var shown in run.Closed)
            {
                if (!BalanceHolds(shown.Rows[1], false, out var message)) return Fail("シード " + run.Seed + "・期 " + shown.Period + ": " + message);
                count++;
                if (shown.HasPrior)
                {
                    if (!BalanceHolds(shown.Rows[1], true, out message)) return Fail("シード " + run.Seed + "・期 " + shown.Period + ": " + message);
                    count++;
                }
            }
        }

        _note = count + " 件の貸借（当期末・前期末）";
        return true;
    }

    private static bool CheckCashFlow()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            foreach (var shown in run.Closed)
            {
                var record = run.Records[shown.Period];
                var rows = shown.Rows[2];
                if (!CashFlowHolds(rows, false, record, run.Records[shown.Period - 1], out var message))
                    return Fail("シード " + run.Seed + "・期 " + shown.Period + ": " + message);
                count++;
                if (shown.HasPrior)
                {
                    if (!CashFlowHolds(rows, true, run.Records[shown.Period - 1], run.Records.ContainsKey(shown.Period - 2) ? run.Records[shown.Period - 2] : null, out message))
                        return Fail("シード " + run.Seed + "・期 " + shown.Period + "（前期）: " + message);
                    count++;
                }
            }
        }

        _note = count + " 件（当期・前期の 3 区分と期首・期末）";
        return true;
    }

    // 区分の行（営業・投資・財務）と期首・期末の行を見る。Core の CfAcc と区分ごとに一致し、期首＋区分の和＝期末
    private static bool CashFlowHolds(List<StatementRow> rows, bool prior, Record record, Record before, out string message)
    {
        long sections = 0;
        long opening = 0;
        long closing = 0;
        var sectionValues = new long[3];
        var index = 0;
        foreach (var row in rows)
        {
            var value = prior ? row.Prior : row.Current;
            if (row.Name == "現金・同等物・拘束現金の期首残高") opening = value;
            else if (row.Name == "現金・同等物・拘束現金の期末残高") closing = value;
            else if (row.Name == "営業活動" || row.Name == "投資活動" || row.Name == "財務活動")
            {
                sectionValues[index] = value;
                sections += value;
                index++;
            }
        }

        var label = prior ? "前期" : "当期";
        if (index != 3)
        {
            message = label + " の区分の行が 3 つでない";
            return false;
        }

        if (opening + sections != closing)
        {
            message = label + " の期首 " + opening + " ＋区分の和 " + sections + " ≠ 期末 " + closing;
            return false;
        }

        for (var k = 0; k < 3; k++)
        {
            if (sectionValues[k] != record.CfAcc[k])
            {
                message = label + " の区分 " + k + " が Core の CfAcc（" + record.CfAcc[k] + "）と違う（画面 " + sectionValues[k] + "）";
                return false;
            }
        }

        if (closing != CashOf(record.Accounts))
        {
            message = label + " の期末残高 " + closing + " が Core の現金（A-01＋A-02＋A-11 = " + CashOf(record.Accounts) + "）と違う";
            return false;
        }

        if (record.HasOpening && opening != record.OpeningCash)
        {
            message = label + " の期首残高 " + opening + " が閉期の前の現金 " + record.OpeningCash + " と違う";
            return false;
        }

        message = null;
        return true;
    }

    private static bool CheckProfitAndLoss()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            foreach (var shown in run.Closed)
            {
                if (!ProfitLossHolds(shown.Rows[0], false, run.Records[shown.Period], out var message))
                    return Fail("シード " + run.Seed + "・期 " + shown.Period + ": " + message);
                count++;
                if (shown.HasPrior)
                {
                    if (!ProfitLossHolds(shown.Rows[0], true, run.Records[shown.Period - 1], out message))
                        return Fail("シード " + run.Seed + "・期 " + shown.Period + "（前期）: " + message);
                    count++;
                }

                // E-02 の増減（貸方）と当期純利益（Core）は、配当が無ければ一致する
                var record = run.Records[shown.Period];
                var creditIncrease = -(Raw(record.Accounts, Account.E02_RetainedEarnings) - record.OpeningRetained);
                var netCore = -SumRaw(record.PlAcc);
                if (creditIncrease != netCore)
                    return Fail("シード " + run.Seed + "・期 " + shown.Period + ": E-02 の増減 " + creditIncrease + " と当期純利益（Core）" + netCore + " が違う（差 " + (creditIncrease - netCore) + "・配当（FsCode S4）の有無を確かめる）");
                count++;
            }
        }

        _note = count + " 件（小計の算術・Core の記帳科目の和・E-02 の増減）";
        return true;
    }

    private static long SumRaw(long[] values)
    {
        long total = 0;
        foreach (var value in values) total += value;
        return total;
    }

    // 表の行の並び（売上・営業費用・営業利益・営業外収益・営業外費用・法人税等・当期純利益）から、小計の算術と Core の値を見る
    private static bool ProfitLossHolds(List<StatementRow> rows, bool prior, Record record, out string message)
    {
        long revenue = 0;
        long operatingCost = 0;
        long nonOperatingIncome = 0;
        long nonOperatingCost = 0;
        long tax = 0;
        long operatingIncome = 0;
        long netIncome = 0;
        var group = 0;
        foreach (var row in rows)
        {
            var value = prior ? row.Prior : row.Current;
            if (row.IsHeading)
            {
                if (row.Name == "営業外収益") group = 3;
                else if (row.Name == "営業外費用") group = 4;
                else if (row.Name == "法人税等") group = 5;
                continue;
            }

            if (row.IsSubtotal)
            {
                if (row.Name == "営業利益")
                {
                    operatingIncome = value;
                    group = 2;
                }
                else if (row.Name == "当期純利益") netIncome = value;
                continue;
            }

            if (group == 0)
            {
                if (row.Name == "営業収益（料金収入）") revenue = value;
                else operatingCost += value;
            }
            else if (group == 3) nonOperatingIncome += value;
            else if (group == 4) nonOperatingCost += value;
            else if (group == 5) tax += value;
        }

        var label = prior ? "前期" : "当期";
        if (operatingIncome != revenue - operatingCost)
        {
            message = label + " の営業利益 " + operatingIncome + " ≠ 営業収益 " + revenue + " − 営業費用の和 " + operatingCost;
            return false;
        }

        if (netIncome != operatingIncome + nonOperatingIncome - nonOperatingCost - tax)
        {
            message = label + " の当期純利益 " + netIncome + " が小計の算術と違う";
            return false;
        }

        long operatingCore = 0;
        foreach (var account in Pl08Accounts) operatingCore += record.PlAcc[ChartOfAccountsIndex(account)];
        if (operatingIncome != -operatingCore)
        {
            message = label + " の営業利益 " + operatingIncome + " が Core の P-08（−" + operatingCore + "）と違う";
            return false;
        }

        if (netIncome != -SumRaw(record.PlAcc))
        {
            message = label + " の当期純利益 " + netIncome + " が Core の記帳科目の和の符号反転（" + (-SumRaw(record.PlAcc)) + "）と違う";
            return false;
        }

        message = null;
        return true;
    }

    // P-01〜P-23 の添字（Account の値 41 から始まる・検査の側で書く）
    private static int ChartOfAccountsIndex(Account account) => (int)account - 41;

    private static bool CheckConversion()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            foreach (var shown in run.Closed)
            {
                for (var k = 0; k < Kinds.Length; k++)
                {
                    foreach (var row in shown.Rows[k])
                    {
                        if (row.IsHeading) continue;
                        if (FinancialStatements.Million(row.Current) != ExpectMillion(row.Current))
                            return Fail("シード " + run.Seed + "・期 " + shown.Period + "・" + row.Name + ": 当期の表示 " + FinancialStatements.Million(row.Current) + " ≠ 検査の換算 " + ExpectMillion(row.Current) + "（CU " + row.Current + "）");
                        count++;
                        if (row.HasPrior)
                        {
                            if (FinancialStatements.Million(row.Prior) != ExpectMillion(row.Prior))
                                return Fail("シード " + run.Seed + "・期 " + shown.Period + "・" + row.Name + ": 前期の表示 " + FinancialStatements.Million(row.Prior) + " ≠ 検査の換算 " + ExpectMillion(row.Prior));
                            // 増減は表示している当期と前期の差（表示値どうし）。CU の差から丸めると画面の引き算が合わない（review-fs R-05）
                            var expectedChange = ExpectRound(row.Current) - ExpectRound(row.Prior);
                            if (FinancialStatements.DisplayedChange(row) != expectedChange)
                                return Fail("シード " + run.Seed + "・期 " + shown.Period + "・" + row.Name + ": 増減 " + FinancialStatements.DisplayedChange(row) + " ≠ 表示値の差 " + expectedChange);
                            if (FinancialStatements.ChangeText(FinancialStatements.DisplayedChange(row)) != ExpectChangeText(expectedChange))
                                return Fail("シード " + run.Seed + "・期 " + shown.Period + "・" + row.Name + ": 増減の文字 " + FinancialStatements.ChangeText(FinancialStatements.DisplayedChange(row)) + " ≠ 検査 " + ExpectChangeText(expectedChange));
                            count++;
                        }
                    }
                }
            }
        }

        _note = count + " 件の金額";
        return true;
    }

    private static bool CheckStart()
    {
        var runs = EnsureRuns();
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            if (run.Start == null) return Fail("シード " + run.Seed + "・開始直後: 表示する期が無い");
            if (run.Start.CurrentHeader != "開始時点" || run.Start.PriorHeader != "—" || run.Start.HasPrior)
                return Fail("シード " + run.Seed + "・開始直後: 当期の名 " + run.Start.CurrentHeader + "・前期の名 " + run.Start.PriorHeader + "（想定「開始時点」「—」）");
            for (var k = 0; k < Kinds.Length; k++)
            {
                if (run.Start.Rows[k].Count == 0) return Fail("シード " + run.Seed + "・開始直後: 表（" + k + "）の行が無い");
                foreach (var row in run.Start.Rows[k])
                {
                    if (!row.IsHeading && row.HasPrior) return Fail("シード " + run.Seed + "・開始直後: 前期の列が「—」でない行 " + row.Name);
                }
            }

            if (run.Closed.Count == 0) return Fail("シード " + run.Seed + ": 1 期目の閉期の表示が無い");
            if (run.Closed[0].CurrentHeader != GameRun.LabelOf(1) || run.Closed[0].PriorHeader != "開始時点")
                return Fail("シード " + run.Seed + "・1 期目の閉期後: 当期「" + run.Closed[0].CurrentHeader + "」・前期「" + run.Closed[0].PriorHeader + "」（想定「" + GameRun.LabelOf(1) + "」「開始時点」）");
        }

        _note = runs.Count + " シードの開始直後と 1 期目";
        return true;
    }

    private static bool CheckAdvanceInvariant()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            if (run.AdvanceErrors.Count > 0) return Fail("シード " + run.Seed + ": " + run.AdvanceErrors[0]);
            count += run.Closed.Count - 1;
        }

        _note = count + " 回の Advance";
        return true;
    }

    private static bool CheckPriorColumn()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            for (var i = 0; i + 1 < run.Closed.Count; i++)
            {
                var before = run.Closed[i];
                var after = run.Closed[i + 1];
                for (var k = 0; k < Kinds.Length; k++)
                {
                    if (before.Rows[k].Count != after.Rows[k].Count) return Fail("シード " + run.Seed + "・期 " + after.Period + ": 表 " + k + " の行数が違う");
                    for (var j = 0; j < after.Rows[k].Count; j++)
                    {
                        var prior = after.Rows[k][j];
                        if (prior.IsHeading || !prior.HasPrior) continue;
                        var previousCurrent = before.Rows[k][j].Current;
                        if (prior.Prior != previousCurrent)
                            return Fail("シード " + run.Seed + "・期 " + after.Period + "・" + prior.Name + ": 前期の値 " + prior.Prior + " ≠ 直前の期の当期 " + previousCurrent);
                        count++;
                    }
                }
            }
        }

        _note = count + " 件の前期の値";
        return true;
    }

    private static bool CheckOperatingCf()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            if (run.Start.OperatingCf != ExpectSignedOku(run.Records[0].CfAcc[0]))
                return Fail("シード " + run.Seed + "・開始直後: 営業 CF の文字 " + run.Start.OperatingCf + " ≠ 検査 " + ExpectSignedOku(run.Records[0].CfAcc[0]));
            count++;
            foreach (var shown in run.Closed)
            {
                var expected = ExpectSignedOku(run.Records[shown.Period].CfAcc[0]);
                if (shown.OperatingCf != expected)
                    return Fail("シード " + run.Seed + "・期 " + shown.Period + ": 営業 CF の文字 " + shown.OperatingCf + " ≠ 検査 " + expected);
                count++;
            }
        }

        // 固定の 2.8 は、置き換えた 3 画面（マップ・エリア・情報）のどこにも残らない
        var assets = Application.dataPath;
        var files = new[]
        {
            Path.Combine(assets, "UI", "Map", "MapView.cs"),
            Path.Combine(assets, "UI", "Area", "AreaView.cs"),
            Path.Combine(assets, "UI", "Info", "InfoView.cs"),
        };
        foreach (var file in files)
        {
            if (File.ReadAllText(file).Contains("2.8f")) return Fail("固定の 2.8 が残っている: " + file);
            count++;
        }

        _note = count + " 件（記録の値と 3 画面の文字）";
        return true;
    }

    private static bool CheckBalanceCodes()
    {
        var codes = FinancialStatements.BalanceSheetCodes();
        if (codes.Contains("A-11")) return Fail("貸借対照表に A-11（AI 投資家プールの現金）が入っている");
        if (codes.Count != ExpectedBalanceCodes.Length) return Fail("科目数 " + codes.Count + "（想定 " + ExpectedBalanceCodes.Length + "）");
        foreach (var code in ExpectedBalanceCodes)
            if (!codes.Contains(code)) return Fail("科目 " + code + " が無い");
        _note = "資産 12・負債 4・純資産 3";
        return true;
    }

    private static bool CheckFixedCases()
    {
        if (FinancialStatements.Million(120000000L) != "1") return Fail("120,000,000 CU の表示 " + FinancialStatements.Million(120000000L) + "（想定 1）");
        if (FinancialStatements.Million(58800000L) != "0") return Fail("0.49 百万ドルの表示 " + FinancialStatements.Million(58800000L) + "（想定 0）");
        if (FinancialStatements.Million(-48000000L) != "0") return Fail("−0.4 百万ドルの表示 " + FinancialStatements.Million(-48000000L) + "（想定 0・−0 を出さない）");
        if (FinancialStatements.Million(-72000000L) != "△1") return Fail("−0.6 百万ドルの表示 " + FinancialStatements.Million(-72000000L) + "（想定 △1）");
        if (FinancialStatements.ChangeText(1L) != "＋1") return Fail("増減 +1 の表示 " + FinancialStatements.ChangeText(1L));
        if (FinancialStatements.ChangeText(0L) != "0") return Fail("増減 0 の表示 " + FinancialStatements.ChangeText(0L));

        // review-fs R-05 の例: 当期 72,000,000 CU・前期 48,000,000 CU。表示は 1 と 0 なので、増減は表示値の差の 1（CU の差 24,000,000 から丸めた 0 にはしない）
        var example = new StatementRow(string.Empty, "丸めの例", 1, false, false, false, 72000000L, 48000000L, true);
        if (FinancialStatements.Million(example.Current) != "1" || FinancialStatements.Million(example.Prior) != "0")
            return Fail("丸めの例の表示 " + FinancialStatements.Million(example.Current) + "・" + FinancialStatements.Million(example.Prior) + "（想定 1・0）");
        if (FinancialStatements.DisplayedChange(example) != 1L) return Fail("丸めの例の増減 " + FinancialStatements.DisplayedChange(example) + "（想定 1）");
        if (FinancialStatements.ChangeText(FinancialStatements.DisplayedChange(example)) != "＋1") return Fail("丸めの例の増減の文字 " + FinancialStatements.ChangeText(FinancialStatements.DisplayedChange(example)) + "（想定 ＋1）");

        // 2 行（各 0.49）の明細の和は 0 で、CU の和（0.98）から丸めた小計は 1。注は未決のため、ここでは差があることだけを確かめる
        var detail = FinancialStatements.RoundMillion(58800000L) + FinancialStatements.RoundMillion(58800000L);
        var subtotal = FinancialStatements.RoundMillion(58800000L + 58800000L);
        if (detail == subtotal) return Fail("丸め差の固定ケースで、明細の和と小計が一致した（想定は 0 と 1）");
        _note = "丸め差: 明細の和 " + detail + "・小計 " + subtotal + "（注の文は未決）";

        if (FinancialStatements.SignedOku(16800000000L) != "＋1億4,000万") return Fail("金額の正の表示 " + FinancialStatements.SignedOku(16800000000L) + "（想定 ＋1億4,000万）");
        if (FinancialStatements.SignedOku(-16800000000L) != "−1億4,000万") return Fail("金額の負の表示 " + FinancialStatements.SignedOku(-16800000000L) + "（想定 −1億4,000万）");
        if (FinancialStatements.SignedOku(-4800000000L) != "−4,000万") return Fail("1 億未満の負の表示 " + FinancialStatements.SignedOku(-4800000000L) + "（想定 −4,000万）");
        if (FinancialStatements.SignedOku(0L) != "0") return Fail("金額の 0 の表示 " + FinancialStatements.SignedOku(0L));
        return true;
    }

    // (m) R-07 の (a): マップとエリアの営業 CF の行が、記録の値を組む FinancialStatements.OperatingCfOkuText() を呼ぶ（2.8f の有無だけでは見ない）
    private static bool CheckOperatingCfCalls()
    {
        var assets = Application.dataPath;
        // サービスエリアは選んだ州の Core の値だけを出し、全社の帯は無い（ac520e92）。地図の全国集計は営業 CF を当期の営業利益に替えた（6a889f28・タスク 20261118-73e1fe2c）
        var files = new[] { Path.Combine(assets, "UI", "Map", "MapView.cs") };
        foreach (var file in files)
        {
            var found = false;
            foreach (var line in File.ReadAllLines(file))
            {
                if (line.Contains("営業利益") && line.Contains("FinancialStatements.OperatingIncomeOkuText()"))
                {
                    found = true;
                    break;
                }
            }

            if (!found) return Fail("営業利益の行が FinancialStatements.OperatingIncomeOkuText() を呼んでいない: " + file);
        }

        _note = "MapView の 1 箇所（AreaView は全社の帯なし）";
        return true;
    }

    // (n) R-07 の (b): 画面に出す行の絞り込みを、前期だけ・当期だけ非ゼロ・両期ゼロ・前期なしの行と、見出し・小計で見る（検査の側で行を組む）
    private static bool CheckVisibleCases()
    {
        var rows = new List<StatementRow>
        {
            new StatementRow(string.Empty, "見出し（科目あり）", 0, true, false, false, 0, 0, false),
            new StatementRow("X-01", "前期だけ非ゼロ", 1, false, false, false, 0, 5, true),
            new StatementRow("X-02", "当期だけ非ゼロ", 1, false, false, false, 7, 0, true),
            new StatementRow(string.Empty, "見出し（科目なし）", 0, true, false, false, 0, 0, false),
            new StatementRow("X-03", "両期ゼロ", 1, false, false, false, 0, 0, true),
            new StatementRow(string.Empty, "小計（両期ゼロ）", 0, false, true, false, 0, 0, true),
            new StatementRow("X-04", "前期なしで当期ゼロ", 1, false, false, false, 0, 0, false),
        };
        var names = new StringBuilder();
        foreach (var row in FinancialStatements.Visible(rows, false))
        {
            if (names.Length > 0) names.Append('|');
            names.Append(row.Name);
        }

        const string expected = "見出し（科目あり）|前期だけ非ゼロ|当期だけ非ゼロ|小計（両期ゼロ）";
        if (names.ToString() != expected) return Fail("絞り込みの結果 " + names + "（想定 " + expected + "）");
        if (FinancialStatements.Visible(rows, true).Count != rows.Count) return Fail("開発用の全行表示で行数が変わった");
        _note = "前期だけ・当期だけ・両期ゼロ・前期なし・見出し・小計の 6 種";
        return true;
    }

    // (o) R-07 の (c): 期首現金＝前期末（連続する期）。Core の現金（A-01＋A-02＋A-11）と、画面の C/F の期首残高・期末残高の両方で見る
    private static bool CheckOpeningContinuity()
    {
        var runs = EnsureRuns();
        var count = 0;
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + " の通しが途中で止まった: " + run.Error);
            var startCash = CashOf(run.Records[0].Accounts);
            if (run.Records[1].OpeningCash != startCash)
                return Fail("シード " + run.Seed + "・期 1: 期首現金 " + run.Records[1].OpeningCash + " ≠ 開始時点の現金 " + startCash);
            count++;
            for (var period = 2; period <= run.LastPeriod; period++)
            {
                var previousCash = CashOf(run.Records[period - 1].Accounts);
                if (run.Records[period].OpeningCash != previousCash)
                    return Fail("シード " + run.Seed + "・期 " + period + ": 期首現金 " + run.Records[period].OpeningCash + " ≠ 前期末の現金 " + previousCash);
                count++;
            }

            for (var k = 1; k < run.Closed.Count; k++)
            {
                var opening = FindRow(run.Closed[k].Rows[2], "現金・同等物・拘束現金の期首残高");
                var closing = FindRow(run.Closed[k - 1].Rows[2], "現金・同等物・拘束現金の期末残高");
                if (opening == null || closing == null) return Fail("シード " + run.Seed + ": C/F の期首残高か期末残高の行が無い");
                if (opening.Current != closing.Current)
                    return Fail("シード " + run.Seed + "・期 " + run.Closed[k].Period + ": 画面の期首残高 " + opening.Current + " ≠ 前期の期末残高 " + closing.Current);
                count++;
            }
        }

        _note = count + " 件（期首 = 前期末）";
        return true;
    }

    private static StatementRow FindRow(List<StatementRow> rows, string name)
    {
        foreach (var row in rows)
            if (row.Name == name) return row;
        return null;
    }

    private static bool CheckRuns()
    {
        var runs = EnsureRuns();
        foreach (var run in runs)
        {
            if (run.Error != null) return Fail("シード " + run.Seed + ": " + run.Error);
            if (run.Closed.Count != run.LastPeriod) return Fail("シード " + run.Seed + ": 閉じた期が " + run.Closed.Count + "（想定 " + run.LastPeriod + "）");
            if (run.HistoryCount != run.LastPeriod) return Fail("シード " + run.Seed + ": 記録の数 " + run.HistoryCount + "（想定 " + run.LastPeriod + "・直近 8 期）");
        }

        _note = runs.Count + " シード × " + Periods + " 期";
        return true;
    }

    private static bool CheckResetAndStart()
    {
        GameRun.ResetAll();
        if (FinancialStatements.TryShown(out _, out _)) return Fail("ResetAll の後も表示する期が残っている");
        if (GameRun.StatementHistory.Count != 0 || GameRun.StartStatement != null) return Fail("ResetAll の後も記録が残っている");
        GameRun.StartNew(Seeds[0]);
        if (!FinancialStatements.TryShown(out var current, out var prior)) return Fail("StartNew の後に表示する期が無い");
        if (current.PeriodNumber != StatementSnapshot.StartPeriod || prior != null) return Fail("StartNew の後の表示が開始時点でない（期 " + current.PeriodNumber + "）");
        GameRun.ResetAll();
        return true;
    }

    // (p) C/F の 3 区分は両期が 0 でも画面の行に残る（様式が 3 区分を固定する）。0 の P/L の科目（人件費）は従来どおり隠れる
    private static bool CheckCashFlowSectionRows()
    {
        var zeroAccounts = new long[Dim.Accounts];
        var zeroPl = new long[Dim.PlItems];
        var zeroCf = new long[Dim.CfSections];
        var current = new StatementSnapshot(1, 0L, 0L, zeroAccounts, zeroPl, zeroCf);
        var prior = new StatementSnapshot(0, 0L, 0L, zeroAccounts, zeroPl, zeroCf);
        var cases = new[] { ("前期なし", (StatementSnapshot)null), ("前期あり", prior) };
        foreach (var (label, before) in cases)
        {
            var names = new List<string>();
            foreach (var row in FinancialStatements.Visible(FinancialStatements.Rows(FinancialStatements.Kind.CashFlow, current, before), false))
                names.Add(row.Name);
            foreach (var section in new[] { "営業活動", "投資活動", "財務活動" })
                if (!names.Contains(section)) return Fail(label + "・両期 0: 区分の行「" + section + "」が画面に無い（出ている行 " + string.Join("|", names) + "）");
        }

        foreach (var row in FinancialStatements.Visible(FinancialStatements.Rows(FinancialStatements.Kind.ProfitAndLoss, current, null), false))
            if (row.Name == "人件費") return Fail("両期 0 の P/L に人件費が出ている（0 の科目は隠れるべき）");

        _note = "両期 0 の C/F（前期なし・前期あり）と P/L の 0 の科目";
        return true;
    }
}

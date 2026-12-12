using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

// 財務諸表（損益計算書・貸借対照表・キャッシュ・フロー計算書）の行を作る。
// Core の勘定（WorldState の Accounts・PlAcc・CfAcc）に触るのはこのクラスだけ。画面と検査は StatementRow と StatementSnapshot だけを読む。
// 根拠: scratch/dec097/unityroom/order-financial-statements.md（決めたこと 4〜6・9）・statements-research.md 第 5 節・docs/core/balance-sheet.md §7（科目名）
public static class FinancialStatements
{
    public enum Kind { ProfitAndLoss, BalanceSheet, CashFlow }

    // 表示の単位は百万ドル（1 ドル＝120 CU。根拠: statements-research.md 1-4・order 決めたこと 6）
    private const long CuPerMillionDollars = Money.CuPerDollar * 1_000_000L;

    // 億ドルの符号つきの値（財務諸表の外の画面）のマイナスの記号（全角マイナス）
    public const string NegativeSign = "−";
    // 財務諸表の金額・増減の欄の負の記号。有価証券報告書の経営成績の説明が減少を「△1.0%」と書く用例に合わせる（https://edinetdb.jp/blog/how-to-read-yuho）
    public const string StatementNegativeSign = "△";

    // 科目ごとの表示の符号。+1 は Core の値のまま、−1 は反転（収益・負債・純資産は貸方正に直す。根拠: order 決めたこと 5）
    private readonly struct Item
    {
        public Item(Account account, string name, int sign)
        {
            Account = account;
            Name = name;
            Sign = sign;
        }

        public Account Account { get; }
        public string Name { get; }
        public int Sign { get; }
    }

    // 損益計算書の並び（order 決めたこと 5: P-08 の内側を営業利益の前に置く・P-20 は末尾）。
    // 収益の区分（営業収益・受取・設備売却損益）は収益の向き（益が＋）、費用の区分は費用の向き（費用が＋）で出す。
    private static readonly Item[] PlOperatingItems =
    {
        new Item(Account.P01_Revenue, L.T("営業収益（料金収入）"), -1),
        new Item(Account.P02_Personnel, L.T("人件費"), 1),
        new Item(Account.P03_EquipmentMaintenance, L.T("設備維持費"), 1),
        new Item(Account.P04_SellingAdvertising, L.T("販売費・広告費"), 1),
        new Item(Account.P05_OtherOperating, L.T("その他営業費用"), 1),
        new Item(Account.P06_DepreciationEquipment, L.T("減価償却費（設備）"), 1),
        new Item(Account.P07_AmortizationLicense, L.T("償却費（免許）"), 1),
        new Item(Account.P18_LicenseAnnualFee, L.T("免許料（年次）"), 1),
        new Item(Account.P22_GoodwillAmortization, L.T("のれん償却（純額）"), 1),
        new Item(Account.P23_UsoFundContribution, L.T("USO 基金拠出"), 1),
    };

    private static readonly Item[] PlNonOperatingIncomeItems =
    {
        new Item(Account.P09_InterestIncomeBond, L.T("受取利息（国債）"), -1),
        new Item(Account.P10_DividendIncome, L.T("受取配当金（AI 競合株）"), -1),
        new Item(Account.P12_EquipmentDisposalPl, L.T("設備売却損益"), -1),
    };

    private static readonly Item[] PlNonOperatingExpenseItems =
    {
        new Item(Account.P11_InterestExpense, L.T("支払利息"), 1),
        new Item(Account.P13_LicenseWriteOff, L.T("免許除却損"), 1),
        new Item(Account.P14_InvestmentValuationLossPl, L.T("投資有価証券評価損"), 1),
        new Item(Account.P15_FinesAndFees, L.T("制裁金・課徴金・手数料"), 1),
        new Item(Account.P16_LobbyingExpense, L.T("ロビイング費用"), 1),
        new Item(Account.P17_ShortSwingDisgorgement, L.T("短期売買差益の没収額"), 1),
        new Item(Account.P21_ShareIssuanceCost, L.T("株式発行費用（IPO 実費）"), 1),
    };

    private static readonly Item[] PlTaxItems =
    {
        new Item(Account.P19_IncomeTax, L.T("法人税"), 1),
    };

    // 貸借対照表の並び（流動性配列: 現金→国債・未収利息→固定。根拠: statements-research.md 第 5 節 2・order 決めたこと 9①）
    private static readonly Item[] BsAssetItems =
    {
        new Item(Account.A01_Cash, L.T("現金及び現金同等物"), 1),
        new Item(Account.A02_RestrictedCashBidBond, L.T("拘束現金（入札保証金）"), 1),
        new Item(Account.A07_GovBond, L.T("国債（簿価）"), 1),
        new Item(Account.A08_AccruedBondInterest, L.T("未収利息（国債経過利息）"), 1),
        new Item(Account.A03_EquipmentCost, L.T("設備（取得原価）"), 1),
        new Item(Account.A04_EquipmentAccumDep, L.T("減価償却累計額（設備）"), 1),
        new Item(Account.A05_LicenseIntangible, L.T("無形固定資産（周波数免許）"), 1),
        new Item(Account.A06_LicenseAccumAmort, L.T("免許償却累計額"), 1),
        new Item(Account.A09_AiPeerShares, L.T("AI 競合株（取得原価）"), 1),
        new Item(Account.A10_InvestmentValuationLoss, L.T("投資有価証券評価損累計"), 1),
        new Item(Account.A12_Goodwill, L.T("のれん（取得原価）"), 1),
        new Item(Account.A13_GoodwillAccumAmort, L.T("のれん償却累計額"), 1),
    };

    private static readonly Item[] BsLiabilityItems =
    {
        new Item(Account.L01_InterestBearingDebt, L.T("有利子負債（借入金）"), -1),
        new Item(Account.L02_AccruedInterest, L.T("未払利息"), -1),
        new Item(Account.L03_AccruedIncomeTax, L.T("未払法人税"), -1),
        new Item(Account.L04_NegativeGoodwill, L.T("負ののれん（繰延収益）"), -1),
    };

    private static readonly Item[] BsEquityItems =
    {
        new Item(Account.E01_PaidInCapital, L.T("払込資本"), -1),
        new Item(Account.E02_RetainedEarnings, L.T("利益剰余金"), -1),
        new Item(Account.E03_TreasuryStockPendingDisposal, L.T("自己株式（処分待ち・控除項目）"), -1),
    };

    private static readonly string[] CashFlowNames = { L.T("営業活動"), L.T("投資活動"), L.T("財務活動") };

    // 1 期（または開始時点）の記録の値を作る。金額は CU のまま。会社 0 の分だけを値で複製する（order 決めたこと 4・Astra 2）
    public static StatementSnapshot Capture(int periodNumber, OpeningCut opening, WorldState closing)
    {
        var accounts = new long[Dim.Accounts];
        for (var i = 0; i < accounts.Length; i++) accounts[i] = closing.Accounts[WorldState.IdxCA(0, i)].Raw;
        var pl = new long[Dim.PlItems];
        for (var i = 0; i < pl.Length; i++) pl[i] = closing.PlAcc[i].Raw;
        var cf = new long[Dim.CfSections];
        for (var i = 0; i < cf.Length; i++) cf[i] = closing.CfAcc[i].Raw;
        // 会社が外に出す数字は報告の値（misconduct.md §10）。閉じた 1 期の報告の差を元帳の値に足して見せる。裏の手が無ければ 0
        var adjustment = Misconduct.ReportedAdjustment(closing, 1);
        return new StatementSnapshot(periodNumber, opening.Cash, opening.Retained, accounts, pl, cf, adjustment.Revenue, adjustment.Ebitda);
    }

    // 期首の現金（A-01＋A-02＋A-11）と利益剰余金（E-02）を、期を回す前の世界から取る（Astra 2）
    public static OpeningCut CaptureOpening(WorldState world) =>
        new OpeningCut(WorldRaw(world, Account.A01_Cash) + WorldRaw(world, Account.A02_RestrictedCashBidBond) + WorldRaw(world, Account.A11_AiInvestorPoolCash),
            WorldRaw(world, Account.E02_RetainedEarnings));

    // 表示する 2 期。閉じた期 N は当期 N・前期 N−1（N=1 のときの前期は開始時点）。閉じた期が無いときは当期が開始時点・前期は無し（Astra 1）
    public static bool TryShown(out StatementSnapshot current, out StatementSnapshot prior)
    {
        current = null;
        prior = null;
        var history = GameRun.StatementHistory;
        if (history.Count == 0)
        {
            current = GameRun.StartStatement;
            return current != null;
        }

        var last = history[history.Count - 1];
        current = last;
        prior = last.PeriodNumber == 1 ? GameRun.StartStatement : FindPeriod(history, last.PeriodNumber - 1);
        return true;
    }

    // 画面の最新の営業 CF（当期の C/F の営業活動）。符号つきの金額（例「＋2億8,000万」「−4,000万」・単位のドルは呼び元）。記録が無いときは「—」
    public static string OperatingCfOkuText()
    {
        if (!TryShown(out var current, out _)) return "—";
        return SignedOku(current.CfAcc[CfSectionId.Operating]);
    }

    // 画面の最新の営業利益（当期の P/L の P-08）。符号つきの金額。記録が無いときは「—」（全国集計の「営業利益」・タスク 20261118-73e1fe2c）
    public static string OperatingIncomeOkuText()
    {
        if (!TryShown(out var current, out _)) return "—";
        return SignedOku(OperatingIncomeOf(current));
    }

    // CU → 金額の字（符号つき）。Money.Show(Money.OkuLegacy(cu)) を通し、負のときは「−」にする
    public static string SignedOku(long cu)
    {
        var text = Money.ShowCu(cu);
        if (text.StartsWith(Delta.Minus, StringComparison.Ordinal)) return NegativeSign + text.Substring(1);
        return text == "0" ? text : L.F("＋{0}", text);
    }

    // 百万ドルの整数に四捨五入（0 から遠ざかる側。Math.Round の中点偶数は使わない）
    public static long RoundMillion(long cu) => (long)Math.Round((decimal)cu / CuPerMillionDollars, 0, MidpointRounding.AwayFromZero);

    // 金額の欄の文字（百万ドル・3 桁区切り・負は「△」）。0 は「0」で、「−0」は出さない
    public static string Million(long cu)
    {
        var rounded = RoundMillion(cu);
        var body = Math.Abs(rounded).ToString("#,##0", CultureInfo.InvariantCulture);
        return rounded < 0 ? StatementNegativeSign + body : body;
    }

    // 増減の欄: 表示している当期と前期の差（表示値どうしの引き算）。CU の差から丸めると、画面の中の引き算が合わなくなる（review-fs R-05・PM 裁定）
    public static long DisplayedChange(StatementRow row) => RoundMillion(row.Current) - RoundMillion(row.Prior);

    // 増減の欄の文字（百万ドルの整数を符号つきで。色には頼らない）
    public static string ChangeText(long millions)
    {
        if (millions == 0) return "0";
        var body = Math.Abs(millions).ToString("#,##0", CultureInfo.InvariantCulture);
        return (millions > 0 ? L.T("＋") : StatementNegativeSign) + body;
    }

    // 列の見出し。開始時点は「開始時点」、前期が無いときは「—」
    public static string HeaderOf(StatementSnapshot snapshot)
    {
        if (snapshot == null) return "—";
        return snapshot.PeriodNumber == StatementSnapshot.StartPeriod ? L.T("開始時点") : GameRun.LabelOf(snapshot.PeriodNumber);
    }

    // 三表の行。前期が無いとき（prior == null）は前期の欄を「—」にする
    public static List<StatementRow> Rows(Kind kind, StatementSnapshot current, StatementSnapshot prior)
    {
        var rows = new List<StatementRow>();
        if (current == null) return rows;
        switch (kind)
        {
            case Kind.ProfitAndLoss: AddProfitAndLoss(rows, current, prior); break;
            case Kind.BalanceSheet: AddBalanceSheet(rows, current, prior); break;
            default: AddCashFlow(rows, current, prior); break;
        }
        return rows;
    }

    // 画面に出す行。両期が 0 の科目は出さない（判定は丸める前の CU で行う）。C/F の 3 区分は様式が固定するので 0 でも出す。見出しは下に出す科目があるときだけ出す。
    // showAll は開発用の札（ScreenTag）が有効なときに使い、0 の行も隠さない
    public static List<StatementRow> Visible(IReadOnlyList<StatementRow> rows, bool showAll)
    {
        var keep = new List<StatementRow>();
        for (var i = 0; i < rows.Count; i++)
        {
            var row = rows[i];
            if (showAll)
            {
                keep.Add(row);
                continue;
            }

            if (row.IsHeading)
            {
                var any = false;
                for (var j = i + 1; j < rows.Count && !rows[j].IsHeading && !rows[j].IsSubtotal; j++)
                {
                    if (IsShown(rows[j]))
                    {
                        any = true;
                        break;
                    }
                }

                if (any) keep.Add(row);
                continue;
            }

            if (row.IsSubtotal || row.IsSection || IsShown(row)) keep.Add(row);
        }

        return keep;
    }

    // B/S の対象科目の科目コード（A-11 は含まない・会社の値が常に 0。根拠: order 決めたこと 5）。検査が構造を比べる
    public static List<string> BalanceSheetCodes()
    {
        var codes = new List<string>();
        foreach (var item in BsAssetItems) codes.Add(CodeOf(item.Account));
        foreach (var item in BsLiabilityItems) codes.Add(CodeOf(item.Account));
        foreach (var item in BsEquityItems) codes.Add(CodeOf(item.Account));
        return codes;
    }

    // 科目コード（A-01 など）。Account の名前の先頭から作る
    public static string CodeOf(Account account)
    {
        var name = account.ToString();
        return name.Substring(0, 1) + "-" + name.Substring(1, 2);
    }

    // 損益計算書の小計（Core の計算値）。当期純利益は Core の NetIncome（自分で足さない）
    // 営業利益と当期純利益には報告の差（営業利益と同額）を足す。報告上の税は調整しない（Core に報告の税の層が無い）
    public static long OperatingIncomeOf(StatementSnapshot s) =>
        ChartOfAccounts.OperatingIncome(new ReadOnlySpan<Carrier.Core.Model.Money>(PlMoney(s))).Raw + s.ReportedOperating;

    public static long NetIncomeOf(StatementSnapshot s) =>
        ChartOfAccounts.NetIncome(new ReadOnlySpan<Carrier.Core.Model.Money>(PlMoney(s))).Raw + s.ReportedOperating;

    // 期末の現金（A-01＋A-02＋A-11）
    public static long CashOf(StatementSnapshot s) =>
        Raw(s, Account.A01_Cash) + Raw(s, Account.A02_RestrictedCashBidBond) + Raw(s, Account.A11_AiInvestorPoolCash);

    private static void AddProfitAndLoss(List<StatementRow> rows, StatementSnapshot cur, StatementSnapshot pri)
    {
        bool hasPrior = pri != null;
        AddItems(rows, cur, pri, PlOperatingItems);
        rows.Add(Subtotal("P-08", L.T("営業利益"), OperatingIncomeOf(cur), hasPrior ? OperatingIncomeOf(pri) : 0, hasPrior, false));
        rows.Add(Heading(L.T("営業外収益")));
        AddItems(rows, cur, pri, PlNonOperatingIncomeItems);
        rows.Add(Heading(L.T("営業外費用")));
        AddItems(rows, cur, pri, PlNonOperatingExpenseItems);
        rows.Add(Heading(L.T("法人税等")));
        AddItems(rows, cur, pri, PlTaxItems);
        rows.Add(Subtotal("P-20", L.T("当期純利益"), NetIncomeOf(cur), hasPrior ? NetIncomeOf(pri) : 0, hasPrior, true));
    }

    private static void AddBalanceSheet(List<StatementRow> rows, StatementSnapshot cur, StatementSnapshot pri)
    {
        bool hasPrior = pri != null;
        rows.Add(Heading(L.T("資産の部")));
        var assets = AddItems(rows, cur, pri, BsAssetItems);
        // 資産合計は資産の部の最後の行の直後に出す（スクロールする明細の中）。画面の固定は負債純資産合計だけ（review-fs R-04・PM 裁定）
        rows.Add(Subtotal(string.Empty, L.T("資産合計"), assets.Current, assets.Prior, hasPrior, false));
        rows.Add(Heading(L.T("負債の部")));
        var liabilities = AddItems(rows, cur, pri, BsLiabilityItems);
        rows.Add(Subtotal(string.Empty, L.T("負債合計"), liabilities.Current, liabilities.Prior, hasPrior, false));
        rows.Add(Heading(L.T("純資産の部")));
        var equity = AddItems(rows, cur, pri, BsEquityItems);
        rows.Add(Subtotal(string.Empty, L.T("純資産合計"), equity.Current, equity.Prior, hasPrior, false));
        rows.Add(Subtotal(string.Empty, L.T("負債純資産合計"), liabilities.Current + equity.Current, liabilities.Prior + equity.Prior, hasPrior, true));
    }

    private static void AddCashFlow(List<StatementRow> rows, StatementSnapshot cur, StatementSnapshot pri)
    {
        bool hasPrior = pri != null;
        long curSum = 0;
        long priSum = 0;
        for (var i = 0; i < CashFlowNames.Length; i++)
        {
            long c = cur.CfAcc[i];
            long p = hasPrior ? pri.CfAcc[i] : 0;
            rows.Add(new StatementRow(string.Empty, CashFlowNames[i], 1, false, false, false, c, p, hasPrior, isSection: true));
            curSum += c;
            priSum += p;
        }

        // C/F の現金は B/S の現金（A-01）に拘束現金（A-02 入札保証金）とプール（A-11）を足した額（CashOf）。B/S と同じ名前だと値が違って見えるので、拘束現金を足した合計と名前で言う（ASU 2016-18: C/F は cash, cash equivalents, and restricted cash の合計の増減を説明する・PwC Viewpoint ASC 230）
        rows.Add(Subtotal(string.Empty, L.T("現金・同等物・拘束現金の増減額"), curSum, priSum, hasPrior, false));
        rows.Add(new StatementRow(string.Empty, L.T("現金・同等物・拘束現金の期首残高"), 0, false, false, false,
            cur.OpeningCash, hasPrior ? pri.OpeningCash : 0, hasPrior));
        rows.Add(Subtotal(string.Empty, L.T("現金・同等物・拘束現金の期末残高"), CashOf(cur), hasPrior ? CashOf(pri) : 0, hasPrior, true));
    }

    // 科目の行を並べ、並べた行の当期・前期の合計（表示の符号のまま）を返す
    private static (long Current, long Prior) AddItems(List<StatementRow> rows, StatementSnapshot cur, StatementSnapshot pri, Item[] items)
    {
        bool hasPrior = pri != null;
        long curSum = 0;
        long priSum = 0;
        foreach (var item in items)
        {
            long c = Raw(cur, item.Account) * item.Sign + ReportedOf(cur, item.Account);
            long p = hasPrior ? Raw(pri, item.Account) * item.Sign + ReportedOf(pri, item.Account) : 0;
            rows.Add(new StatementRow(CodeOf(item.Account), item.Name, 1, false, false, false, c, p, hasPrior));
            curSum += c;
            priSum += p;
        }

        return (curSum, priSum);
    }

    private static StatementRow Subtotal(string code, string name, long current, long prior, bool hasPrior, bool isFixed) =>
        new StatementRow(code, name, 0, false, true, isFixed, current, prior, hasPrior);

    private static StatementRow Heading(string name) => new StatementRow(string.Empty, name, 0, true, false, false, 0, 0, false);

    private static bool IsShown(StatementRow row) => row.Current != 0 || (row.HasPrior && row.Prior != 0);

    private static StatementSnapshot FindPeriod(IReadOnlyList<StatementSnapshot> history, int period)
    {
        foreach (var snapshot in history)
            if (snapshot.PeriodNumber == period) return snapshot;
        return null;
    }

    // 報告の差の表示の行き先: 売上の差は営業収益へ、営業利益との差（費用側の付け替え・引当金・飛ばし）はその他営業費用の減りへ入れ、表の中で営業利益と合うようにする
    private static long ReportedOf(StatementSnapshot s, Account account) => account switch
    {
        Account.P01_Revenue => s.ReportedRevenue,
        Account.P05_OtherOperating => s.ReportedRevenue - s.ReportedOperating,
        _ => 0L,
    };

    private static long Raw(StatementSnapshot s, Account account) =>
        ChartOfAccounts.IsPl(account) ? s.PlAcc[ChartOfAccounts.PlIndex(account)] : s.Accounts[AccountInfo.Index(account)];

    private static long WorldRaw(WorldState world, Account account) =>
        ChartOfAccounts.IsPl(account)
            ? world.PlAcc[ChartOfAccounts.PlIndex(account)].Raw
            : world.Accounts[WorldState.IdxCA(0, AccountInfo.Index(account))].Raw;

    private static Carrier.Core.Model.Money[] PlMoney(StatementSnapshot s)
    {
        var money = new Carrier.Core.Model.Money[Dim.PlItems];
        for (var i = 0; i < money.Length; i++) money[i] = new Carrier.Core.Model.Money(s.PlAcc[i]);
        return money;
    }
}

// 期首の記録（期を回す前に取る現金と利益剰余金）。FinancialStatements.CaptureOpening が作る
public readonly struct OpeningCut
{
    public OpeningCut(long cash, long retained)
    {
        Cash = cash;
        Retained = retained;
    }

    public long Cash { get; }
    public long Retained { get; }
}

// 1 期（または開始時点）の記録。金額は CU のまま（符号は Core の借方正）。会社 0 の分だけを持つ
public sealed class StatementSnapshot
{
    // 開始時点（助走の後）の期番号
    public const int StartPeriod = 0;

    public StatementSnapshot(int periodNumber, long openingCash, long openingRetained, long[] accounts, long[] plAcc, long[] cfAcc, long reportedRevenue = 0, long reportedOperating = 0)
    {
        ReportedRevenue = reportedRevenue;
        ReportedOperating = reportedOperating;
        PeriodNumber = periodNumber;
        OpeningCash = openingCash;
        OpeningRetained = openingRetained;
        Accounts = accounts;
        PlAcc = plAcc;
        CfAcc = cfAcc;
    }

    public int PeriodNumber { get; }
    public long OpeningCash { get; }
    public long OpeningRetained { get; }
    // 期末の 43 科目（添字は Account の順・AccountInfo.Index）
    public long[] Accounts { get; }
    // 期の P/L の 23 科目（添字は ChartOfAccounts.PlIndex）
    public long[] PlAcc { get; }
    // 期の C/F の 3 区分（添字は CfSectionId）
    public long[] CfAcc { get; }
    // 報告の差（CU・裏の手が作る。元帳の値に足して見せる）。売上の差と営業利益の差
    public long ReportedRevenue { get; }
    public long ReportedOperating { get; }
}

// 三表の 1 行。Current と Prior は CU（表示の符号のまま）。増減は表示値どうしの差（FinancialStatements.DisplayedChange）で出す
public sealed class StatementRow
{
    public StatementRow(string code, string name, int indent, bool isHeading, bool isSubtotal, bool isFixed, long current, long prior, bool hasPrior, bool isSection = false)
    {
        Code = code;
        Name = name;
        Indent = indent;
        IsHeading = isHeading;
        IsSubtotal = isSubtotal;
        IsFixed = isFixed;
        Current = current;
        Prior = prior;
        HasPrior = hasPrior;
        IsSection = isSection;
    }

    // 科目コード（A-01 など）。見出し・小計・C/F の行は空
    public string Code { get; }
    public string Name { get; }
    // 0 は見出し・小計・期首残高、1 は科目
    public int Indent { get; }
    public bool IsHeading { get; }
    public bool IsSubtotal { get; }
    // 画面で下に固定する合計（負債純資産合計・当期純利益・期末残高）
    public bool IsFixed { get; }
    public long Current { get; }
    public long Prior { get; }
    public bool HasPrior { get; }
    // C/F の 3 区分の行。両期が 0 でも画面に出す（様式が 3 区分を固定する。根拠: docs/showcase/rationale.md（タスク 20261104-bee31831 の節））
    public bool IsSection { get; }
}

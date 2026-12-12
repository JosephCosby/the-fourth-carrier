using System;
using System.Collections.Generic;
using System.Globalization;

// 画面の金額を米ドルに合わせる土台。Core の CU は変えず、画面に出す金額の割り算の基準と字の作りだけを持つ。
// 換算: 1 ドル＝120 CU（ユーザーの答え「実際のドルに合わせて」を受けた決め・タスク 20261101-f27e402d）
public static class Money
{
    public const long CuPerDollar = 120L;
    // 1 億ドルの CU 数（画面に出す値の基準）
    public const long CuPerOku = CuPerDollar * 100_000_000L;
    // 見本の数字（旧い億）を作ったときの基準。旧い億から CU への写しはこの基準のまま（CU を変えないため）
    public const long LegacyCuPerOku = 6_000_000_000L;

    // 見本の提案 1 件の申請額と条件後の額（旧い億）。4 期支出と減収は 001 だけ持つ
    public sealed class ProposalAmount
    {
        public readonly string Number;
        public readonly float RequestedOku;
        public readonly float ConditionalOku;
        public readonly float? FourQuarterSpendOku;
        public readonly float? RevenueLossOku;

        public ProposalAmount(string number, float requestedOku, float conditionalOku, float? fourQuarterSpendOku = null, float? revenueLossOku = null)
        {
            Number = number;
            RequestedOku = requestedOku;
            ConditionalOku = conditionalOku;
            FourQuarterSpendOku = fourQuarterSpendOku;
            RevenueLossOku = revenueLossOku;
        }
    }

    // 条件後の額は HqProposalView の条件付き承認の式の結果（001 は固定の 7.2）
    public static readonly ProposalAmount[] Proposals =
    {
        new("001", 8.4f, 7.2f, 15.6f, 2.0f),
        new("002", 12.6f, 10.1f),
        new("003", 6.8f, 5.4f),
        new("004", 3.2f, 2.6f),
        new("005", 42.0f, 33.6f),
        new("006", 4.1f, 3.3f),
        new("007", 5.6f, 4.5f),
        new("008", 2.7f, 2.2f),
    };

    public static ProposalAmount Of(string number)
    {
        foreach (var proposal in Proposals)
            if (proposal.Number == number) return proposal;
        throw new KeyNotFoundException("申請額の表に無い番号: " + number);
    }

    // CU → 億ドル（画面に出す値）
    public static float Oku(long cu) => (float)(cu / (double)CuPerOku);

    // CU → 旧い億（内部の金額の基準。画面に出すときは Show を通す）
    public static float OkuLegacy(long cu) => (float)(cu / (double)LegacyCuPerOku);

    // 旧い億を表示の基準（1 万ドル・四捨五入 AwayFromZero）に丸め、旧い億に戻して返す。
    // 引き算の前の項だけに使い、和が表示の上で閉じるようにする（Mathf.Round は中点を偶数へ寄せるので使わない）
    public static float RoundShown(float legacyOku) =>
        (float)(Math.Round((decimal)legacyOku * LegacyCuPerOku / CuPerOku * ManPerOku, 0, MidpointRounding.AwayFromZero) / ManPerOku * CuPerOku / LegacyCuPerOku);

    // 見せる使える額。使える額＝現金−確保済み（ProposalBridge.CashOfPeriod）なので、丸めた現金から丸めた確保済みを引き、並べた 3 つの数が表示の上で閉じるようにする
    // （丸めた使える額をそのまま出すと 47.7＋2.7≠50.3 に見えた・ur67 の検収）。使える額がその式と違う値のときは、その値をそのまま出す
    public static float ShownUsable(float usable, float cash, float reserved) =>
        Math.Abs(usable - Math.Max(0f, cash - reserved)) < 0.001f ? Math.Max(0f, RoundShownOku(cash) - RoundShownOku(reserved)) : usable;

    // 0.1 億ドルに丸めて旧い億に戻す（使える額と確保済みの億ドルの字の桁）
    public static float RoundShownOku(float legacyOku) =>
        (float)(Math.Round((decimal)legacyOku * LegacyCuPerOku / CuPerOku, 1, MidpointRounding.AwayFromZero) * CuPerOku / LegacyCuPerOku);

    // 旧い億 → CU 整数。float の誤差（8.4f ≒ 8.39999962）を消すため、7 桁の十進に戻してから CU に直す
    public static long FromLegacy(float oku) => (long)Math.Round((decimal)oku * LegacyCuPerOku, MidpointRounding.AwayFromZero);

    // 1 億ドルは 1 万の 1 万倍
    private const decimal ManPerOku = 10_000m;

    // 画面の金額の字（単位の「ドル」は付けない）。1 万ドル単位に丸め、1 億以上は億と万を併記する（「11億2,000万」「400万」「0」・ユーザーの答え 58597ec2 の B）。
    // float の ToString は 2.05 を 2.0 にするため decimal で作る（換算はタスク 20261101-f27e402d）
    public static string Show(float legacyOku) => ShowMan(Math.Round((decimal)legacyOku * LegacyCuPerOku / CuPerOku * ManPerOku, 0, MidpointRounding.AwayFromZero));

    // CU から直接作る（float を通すと 1 億ドル台で 1 万ドルずれる・FinancialStatementsCheck (h)）
    public static string ShowCu(long cu) => ShowMan(Math.Round((decimal)cu / (CuPerDollar * 10_000L), 0, MidpointRounding.AwayFromZero));

    // 料金（1 加入者・1 四半期・CU）をドルの小数 1 桁で（「73.5」「74.0」・単位は呼び元）。割り切れると decimal の桁数が 0 になるので 0.0m を足して小数 1 桁にそろえる（書式の文字列を使わない）。文化は不変（WebGL で ja-JP の文化データが無いと例外になりうる・ほかの字もすべて InvariantCulture）
    public static string PriceCu(long cu) => (Math.Round((decimal)cu / CuPerDollar, 1, MidpointRounding.AwayFromZero) + 0.0m).ToString(CultureInfo.InvariantCulture);

    private static string ShowMan(decimal man)
    {
        var abs = Math.Abs(man);
        // 日本語でないときは億・万でなく K・M・B の短い形（単位「ドル」は呼び元の型が付ける・Units・20261201-d623f9db）
        if (!L.IsJapanese && !Units.UsesMyriad) return Units.Short(man * 10_000m);
        var oku = decimal.Truncate(abs / ManPerOku);
        var rest = abs - oku * ManPerOku;
        string text;
        if (abs == 0m) text = "0";
        else if (oku == 0m) text = rest.ToString("#,0", CultureInfo.InvariantCulture) + "万";
        else text = oku.ToString("#,0", CultureInfo.InvariantCulture) + "億" + (rest == 0m ? string.Empty : rest.ToString("#,0", CultureInfo.InvariantCulture) + "万");
        return Units.Myriad(man < 0m ? Delta.Minus + text : text);
    }

    // 画面の億ドルで書いた値（序章の台本の数）を同じ字にする
    public static string ShowScreen(float screenOku) => Show((float)((decimal)screenOku * CuPerOku / LegacyCuPerOku));

    // 単位つきの金額の字（「11億2,000万ドル」「0ドル」）
    public static string Dollars(float legacyOku) => L.F("{0}ドル", Show(legacyOku));

    // 1 万ドルの丸めで 0 に見える正の額（「1万ドル未満」と出す）
    public static bool IsTiny(float legacyOku) => legacyOku > 0f && Show(legacyOku) == "0";
    public const string TinyText = "1万ドル未満";

    // 億ドルの小数 1 桁の字（単位なし）。上の帯の使える額・確保済みと図の目盛りだけ（ユーザーの答え「確保済みと使える額は億ドルのままでいい」）
    // 上の帯と決裁の結果の紙の使える額・確保済み。1 億ドル未満は小数 2 桁にする（数百万ドルの稟議を承認しても「0.0」のまま動いて見えなかった・20261202-6f5d532c）。1 億ドル以上は 1 桁で字の数を増やさない
    // ShowOkuFine の 0 の字（0 の期は行を出さない所が比べる）
    public const string ZeroOkuFine = "0.00";

    public static string ShowOkuFine(float legacyOku) => ShowOku(legacyOku, Math.Abs((decimal)legacyOku * LegacyCuPerOku / CuPerOku) < 1m ? 2 : 1);

    public static string ShowOku(float legacyOku, int decimals = 1)
    {
        var oku = (decimal)legacyOku * LegacyCuPerOku / CuPerOku;
        var rounded = Math.Round(Math.Abs(oku), decimals, MidpointRounding.AwayFromZero);
        var text = rounded.ToString(decimals > 0 ? "0." + new string('0', decimals) : "0", CultureInfo.InvariantCulture);
        return oku < 0m && rounded != 0m ? Delta.Minus + text : text;
    }

}

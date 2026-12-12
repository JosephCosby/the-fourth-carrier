using System;
using System.Globalization;

// 億・万の単位で数えた字（「1.2」「1,234.5」）を、日本語はそのまま単位を付け（「1.2億」「1,234.5万」）、ほかの言語は K・M・B の短い形にする（「120M」「12.3M」）。
// 型は単位を外して「{0}ドル」「{0}人」と書き、値をこの口に通す（訳は「${0}」などに語順ごと書ける・20261201-d623f9db）
public static class Units
{
    public static string Oku(string okuText) => Scale(okuText, "億", 100_000_000m);

    public static string Man(string manText) => Scale(manText, "万", 10_000m);

    // 単位を付けない側（「1.2 → 1.3億ドル」の前の数）。日本語はそのまま、ほかの言語は短い形
    public static string OkuNumber(string okuText) => L.IsJapanese || UsesMyriad ? okuText : Scale(okuText, "億", 100_000_000m);

    public static string ManNumber(string manText) => L.IsJapanese || UsesMyriad ? manText : Scale(manText, "万", 10_000m);

    // 韓国語と繁体字中国語は日本語と同じ万・億で数える（만・억／萬・億）。K・M・B にしない
    public static bool UsesMyriad => L.Code == "ko" || L.Code == "zh-TW";

    // 日本語の万・億の字をその言語の字にする（ko は 만・억、zh-TW は 萬・億。ほかはそのまま）
    public static string Myriad(string text) => L.Code == "ko" ? text.Replace("億", "억").Replace("万", "만") : L.Code == "zh-TW" ? text.Replace("万", "萬") : text;

    // 数に単位を付ける。ドルは「{0}ドル」の型を通して言語の語順にする（en「$1.5B」・ja「1.5億ドル」）。ほかの単位は後ろに付ける
    public static string WithUnit(string number, string unit) => unit == L.T("ドル") ? L.F("{0}ドル", number) : number + unit;

    // 「{0}ドル」の型の、数の前と後ろの字（値と単位を別の札に出す所で使う。en は（"$", ""）・ja は（"", "ドル"））
    public static (string Before, string After) DollarParts()
    {
        const string mark = "\u0001";
        var shown = L.F("{0}ドル", mark);
        var at = shown.IndexOf(mark, StringComparison.Ordinal);
        return at < 0 ? (string.Empty, shown) : (shown.Substring(0, at), shown.Substring(at + mark.Length));
    }

    private static string Scale(string text, string unit, decimal per)
    {
        if (UsesMyriad) return Myriad(text + unit);
        if (L.IsJapanese || string.IsNullOrEmpty(text)) return text + unit;
        var negative = text.StartsWith(Delta.Minus, StringComparison.Ordinal) || text.StartsWith("-", StringComparison.Ordinal);
        var plus = text.StartsWith(Delta.Plus, StringComparison.Ordinal) || text.StartsWith("+", StringComparison.Ordinal);
        var digits = text.TrimStart('-', '+', '−', '＋').Replace(",", string.Empty);
        if (!decimal.TryParse(digits, NumberStyles.Number, CultureInfo.InvariantCulture, out var value)) return text;
        var sign = negative ? Delta.Minus : plus ? Delta.Plus : string.Empty;
        return sign + Short(value * per);
    }

    // 1,000 未満はそのまま・K は整数・M は小数 1 桁・B は小数 2 桁（末尾の 0 は消す）。小数点はどの言語も「.」（ゲームの数の字は不変の文化で書く・format.md）
    public static string Short(decimal value)
    {
        var abs = Math.Abs(value);
        string text;
        if (abs >= 1_000_000_000m) text = Trim(Math.Round(abs / 1_000_000_000m, 2, MidpointRounding.AwayFromZero)) + "B";
        else if (abs >= 1_000_000m) text = Trim(Math.Round(abs / 1_000_000m, 1, MidpointRounding.AwayFromZero)) + "M";
        else if (abs >= 1_000m) text = Trim(Math.Round(abs / 1_000m, 0, MidpointRounding.AwayFromZero)) + "K";
        else text = Trim(Math.Round(abs, 0, MidpointRounding.AwayFromZero));
        return value < 0m ? Delta.Minus + text : text;
    }

    // 小数 minDecimals〜maxDecimals 桁の字（"0.0#" と同じ。ゲームの数の字は不変の文化で書く・書式の直書きを画面に置かない）
    public static string Fixed(decimal value, int minDecimals, int maxDecimals)
    {
        var rounded = Math.Round(value, maxDecimals, MidpointRounding.AwayFromZero) / 1.000000000000000000000000000m;
        return (rounded + new decimal(0, 0, 0, false, (byte)minDecimals)).ToString(CultureInfo.InvariantCulture);
    }

    // 3 桁区切りの整数の字
    public static string Count(long value) => Limits.Num(checked((int)value));

    // 1.50 → 1.5・2.0 → 2（decimal は丸めの桁を覚えているので、1 で割り直して末尾の 0 を落とす）
    private static string Trim(decimal value) => (value / 1.000000000000000000000000000m).ToString(CultureInfo.InvariantCulture);
}

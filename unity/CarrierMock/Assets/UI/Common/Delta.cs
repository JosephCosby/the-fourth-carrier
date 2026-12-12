using UnityEngine.UIElements;

// 増減の符号と良し悪しの色（docs/conventions/format.md・components.md「増減の部品案」）。
// 符号は全角の「＋」（U+FF0B）と「−」（U+2212）、色は増減の向きでなく良し悪しで塗る（ユーザーの答え 20261121-f80bbe53）。
// 財務三表の本表は FinancialStatements の口を使い、ここでは塗らない
public enum Judgement { Neutral, Favorable, Unfavorable }

public static class Delta
{
    public const string Plus = "＋";
    public const string Minus = "−";
    public const string PositiveClass = "tone--positive";
    public const string NegativeClass = "tone--negative";

    // 大きさの字に符号を付ける。表示が 0 なら符号を付けない
    public static string Signed(string magnitude, double value, string zero = "0") =>
        magnitude == zero || value == 0 ? magnitude : (value > 0 ? Plus : Minus) + magnitude;

    // 半角の「-」で始まる字（Money などの負の字）を全角の「−」にする
    public static string FullWidth(string text) =>
        text != null && text.StartsWith("-", System.StringComparison.Ordinal) ? Minus + text.Substring(1) : text;

    // 増えると良い値か減ると良い値かと、差の向きから良し悪しを決める（差 0 は評価なし）
    public static Judgement Judge(double delta, bool higherIsBetter) =>
        delta == 0 ? Judgement.Neutral : (delta > 0) == higherIsBetter ? Judgement.Favorable : Judgement.Unfavorable;

    public static string ClassOf(Judgement j) =>
        j == Judgement.Favorable ? PositiveClass : j == Judgement.Unfavorable ? NegativeClass : string.Empty;

    // 部品は評価のクラスを付けるだけ（差や評価は呼び元が決める）
    public static void Apply(VisualElement element, Judgement j)
    {
        element.RemoveFromClassList(PositiveClass);
        element.RemoveFromClassList(NegativeClass);
        var c = ClassOf(j);
        if (c.Length > 0) element.AddToClassList(c);
        Toned(element);
    }

    // 共通の変数（朱・緑）は要素ごとに付く Parts.uss の :root にしか無い。評価のクラスが付いた要素にだけ付ける
    // （画面の :root と同じ名の変数を上書きするので、評価なしの要素には付けない）
    public static T Toned<T>(T element) where T : VisualElement
    {
        if (element.ClassListContains(PositiveClass) || element.ClassListContains(NegativeClass)) Parts.AttachTokens(element);
        return element;
    }
}

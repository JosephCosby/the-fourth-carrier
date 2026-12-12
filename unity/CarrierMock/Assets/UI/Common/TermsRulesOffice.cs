// 決裁規程・社内の画面の言い回し（Terms.cs の語の置き換えだけでは不自然な文・長すぎる語）。正式な文の全体か一部 → 画面に出す文。
public static partial class Terms
{
    private static readonly (string Formal, string Shown)[] RulesOfficePhrases =
    {
        (L.T("この改定案では：設備投資の専決"), L.T("改定案：設備投資の単独承認")),
        (L.T("制度の説明：設備投資の専決"), L.T("説明：設備投資の単独承認")),
        (L.T("この規程で運用中です"), L.T("このルールで運用中です")),
        (L.T("事後回覧"), L.T("後で回覧")),
        (L.T("拾得なし"), L.T("聞き取りなし")),
        (L.T("執務中"), L.T("仕事中")),
        (L.T("疲弊"), L.T("疲れ気味")),
    };
}

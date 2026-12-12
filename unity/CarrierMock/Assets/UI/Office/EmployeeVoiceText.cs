using Carrier.Core.Model;

// 社員の声の文（Core の EmployeeVoice の種別 × 文の種類 TextTemplateId 1〜3）。種別は ringi-spec §11.1 の 5 つの原因
// （残業・人手不足・職場設備の老朽・研修不足・苦情疲れ）。各種別の 1 つ目は S04 の見本の声（docs/ui/screens/S04-office.md §6）の言い方
public static class EmployeeVoiceText
{
    private static readonly string[,] Quotes =
    {
        { L.T("夜間の作業がずっと続いてる"), L.T("残業が減らないまま、もう何か月も"), L.T("休みの日も呼ばれることがある") },
        { L.T("交代要員が足りない"), L.T("辞めた人の穴がまだ埋まらない"), L.T("一人で二人分の仕事をしている") },
        { L.T("机も端末も古くて作業が遅い"), L.T("空調がずっと壊れたまま"), L.T("古い設備の修理に時間を取られる") },
        { L.T("新しい仕組みの研修をやってほしい"), L.T("教わる時間がないまま現場に出ている"), L.T("やり方が人によってばらばら") },
        { L.T("苦情の電話で一日が終わる"), L.T("つながらないと怒られてばかり"), L.T("謝るのに疲れてしまった") },
    };

    public static string Quote(EmployeeVoice voice)
    {
        var variant = System.Math.Max(0, System.Math.Min(Quotes.GetLength(1) - 1, voice.TextTemplateId - 1));
        return Quotes[(int)voice.Kind, variant];
    }

    // S04「要望／不満」: 研修と設備は求める声（要望）、ほかは今の負担への声（不満）
    public static string Kind(EmployeeVoice voice) =>
        voice.Kind == VoiceKind.TrainingGap || voice.Kind == VoiceKind.WorkplaceAging ? L.T("要望") : L.T("不満");

    // S04「弱／中／強」: 強度 0〜100 を 3 つに等分
    public static string Strength(EmployeeVoice voice) => voice.Strength >= 67 ? L.T("強") : voice.Strength >= 34 ? L.T("中") : L.T("弱");

    // 原因の名前（ringi-spec §11.1）
    public static string Cause(EmployeeVoice voice) => voice.Kind switch
    {
        VoiceKind.Overwork => L.T("残業"),
        VoiceKind.Understaffed => L.T("人手不足"),
        VoiceKind.WorkplaceAging => L.T("職場の老朽"),
        VoiceKind.TrainingGap => L.T("研修不足"),
        _ => L.T("苦情疲れ"),
    };
}

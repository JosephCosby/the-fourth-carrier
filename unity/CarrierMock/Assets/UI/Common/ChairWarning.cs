using UnityEngine;

public static class ChairWarning
{
    // 既読の鍵の名は保存済みの値と揃えるため旧カットインの時代のまま（改名すると既読が消える）
    private const string SeenPrefix = "CarrierMock.CutIn.Seen.";

    // 「最初から遊ぶ」でやり直すとき、期首の予告をもう一度出すため既読の鍵だけを消す
    public static void ClearFirstPeriodSeen()
    {
        PlayerPrefs.DeleteKey(SeenKey);
        PlayerPrefs.Save();
    }

    public static bool FirstPeriodSeen => LaunchOptions.GetInt(SeenKey, 0) != 0;
    public static bool RequestedOff => LaunchOptions.Has("cutin=off");

    public static void MarkFirstPeriodSeen() => LaunchOptions.SetInt(SeenKey, 1);

    // 予告の段（FiscalPlanState.cs:30 の段の値の 2）。慣らしの年は予告を立てないので、この段の前では開かない
    // 根拠: docs/core/fiscal-plan.md:24（最初の年度は慣らしの年・予告と議案を出さない）
    public const int NoticeStage = 2;
    // warning=on は撮影用（慣らしの年は予告が立たず入口が出ないので、入口と窓の画面を撮るときだけ真にする）
    public static bool NoticeStanding(int stage) => stage >= NoticeStage || LaunchOptions.Has("warning=on");

    // 期に依らない 1 つの鍵。保存済みの既読の値（7年度 第1四半期の鍵）と同じ文字列を使う
    private static string SeenKey => L.F("{0}7年度 第1四半期", SeenPrefix);
}

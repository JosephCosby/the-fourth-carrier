using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

// 目安箱（Google フォーム）を事前入力の URL で開く（20261201-68b336e4・#シャーロットで決めた形）。
// 版・期・終わり方・上場までの年数・全国シェアは遊び手に見え、書き換えられる参考の情報。個人の情報は入れない。年数とシェアはランキングに送る値と同じ式
public static class FeedbackForm
{
    private const string FormUrl = "https://docs.google.com/forms/d/e/1FAIpQLSdlgdg7rn3A3SKB89xdAdiPMk0VGuqVDC2aD5NHO3HX87h7Pw/viewform?usp=pp_url";
    private const string VersionEntry = "entry.1425258912";
    private const string PeriodEntry = "entry.1770507319";
    private const string EndingEntry = "entry.1618148995";
    private const string YearsEntry = "entry.144870815";
    private const string ShareEntry = "entry.1439237131";

    public static string Url()
    {
        var ended = GameRun.EndedBy != GameRun.EndKind.None;
        var world = ended ? GameRun.EndWorld : GameRun.World != null ? GameRun.ReadWorld : null;
        var period = ended ? GameRun.EndPeriodNumber : world != null ? Math.Max(GameRun.PeriodNumber, 1) : 0;
        var share = UnityroomRanking.SharePercent(world);
        return FormUrl
            + Param(VersionEntry, Application.version + (GameRun.World != null ? " seed " + GameRun.MasterSeed.ToString(CultureInfo.InvariantCulture) : ""))
            + Param(PeriodEntry, period > 0 ? "第" + period.ToString(CultureInfo.InvariantCulture) + "期（" + GameRun.LabelOf(period) + "）" : "")
            + Param(EndingEntry, EndingWord(GameRun.EndedBy, world != null))
            + Param(YearsEntry, GameRun.EndedBy == GameRun.EndKind.Listed ? OneDecimal(UnityroomRanking.YearsToListing(GameRun.EndPeriodNumber)) : "")
            + Param(ShareEntry, share.HasValue ? OneDecimal(UnityroomRanking.ShareScore(share.Value)) + "%" : "");
    }

    public static string EndingWord(GameRun.EndKind kind, bool playing) => kind switch
    {
        GameRun.EndKind.Dismissed => "解任",
        GameRun.EndKind.TermWon => "申請準備完了",
        GameRun.EndKind.TermUnfinished => "準備の途中",
        GameRun.EndKind.Listed => "上場",
        GameRun.EndKind.CampaignWon => "目標達成",
        GameRun.EndKind.Bankrupt => "倒産",
        _ => playing ? "対局中" : "",
    };

    // フォームに送る機械の文字（小数 1 桁・小数点は .）。値はランキングで丸め済みなので 10 倍の整数にして書く
    private static string OneDecimal(double value)
    {
        var tenths = (long)Math.Round(value * 10.0, MidpointRounding.AwayFromZero);
        return (tenths < 0 ? "-" : "") + (Math.Abs(tenths) / 10).ToString(CultureInfo.InvariantCulture) + "." + (Math.Abs(tenths) % 10).ToString(CultureInfo.InvariantCulture);
    }

    private static string Param(string entry, string value) => "&" + entry + "=" + Uri.EscapeDataString(value);

    // 押しボタンに付ける。押し始めで URL を預け、押しの処理で開く（ブラウザが新しいタブを止めないように・FeedbackOpen.jslib）
    public static void Attach(Button button)
    {
        button.RegisterCallback<PointerDownEvent>(_ => Arm(), TrickleDown.TrickleDown);
        button.clicked += Open;
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    private static extern void FeedbackOpen_Arm(string url);

    [DllImport("__Internal")]
    private static extern void FeedbackOpen_Flush();

    private static bool _armed;

    private static void Arm()
    {
        _armed = true;
        FeedbackOpen_Arm(Url());
    }

    // キーで押したときは押し始めが無いので、ここで預けてすぐ開く
    private static void Open()
    {
        if (!_armed) FeedbackOpen_Arm(Url());
        _armed = false;
        FeedbackOpen_Flush();
    }
#else
    private static void Arm() { }

    private static void Open() => Application.OpenURL(Url());
#endif
}

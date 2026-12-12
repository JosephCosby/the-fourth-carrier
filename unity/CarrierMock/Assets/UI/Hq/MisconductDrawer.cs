using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine.UIElements;

// 机の引き出しの札と、走っている手の一覧の紙（docs/governance/misconduct.md §8: 走っている手は引き出しにだけ出し、本社の数字には混ぜない）。
// 見せるのは手の名前・始めた期・続けた期の数・止める操作の場所だけで、発覚の率・ゆるみの値は出さない。止める操作は秘書の会話（SecretaryTalk.Misconduct.cs）
public static class MisconductDrawer
{
    // 走っている手（止めた・発覚した手は含めない）
    public static int RunningCount(WorldState world)
    {
        var m = world?.Misconduct;
        if (m == null) return 0;
        var count = 0;
        foreach (var x in m.Schemes) if (x.Running) count++;
        return count;
    }

    public static string TabText(int count) => L.F("引き出し（{0}）", count);

    // 秘書を呼ぶ（SecretaryTalk.CallButton）の左に並べる札。数は走っている手の数
    public static Button Tab(int count, System.Action open)
    {
        var button = Parts.MakeButton(TabText(count), open);
        Parts.AttachStyle(button);
        button.AddToClassList("hq__drawer-tab");
        button.name = "drawerTab";
        return button;
    }

    // 手の名前（秘書の会話の選択肢と同じ言い方）
    public static string NameOf(MisconductKind kind) => kind switch
    {
        MisconductKind.A1Prepone => L.T("売上の前倒し"),
        MisconductKind.A2Reserve => L.T("引当金の取り崩し"),
        MisconductKind.A3Capitalize => L.T("費用の資産計上"),
        MisconductKind.A4Swap => L.T("回線容量の交換取引"),
        MisconductKind.A5Circular => L.T("取引先との循環取引"),
        MisconductKind.A6Fictitious => L.T("架空の法人契約"),
        MisconductKind.A7LossShift => L.T("損失の飛ばし"),
        MisconductKind.B1Bundling => L.T("付属サービスの抱き合わせ"),
        MisconductKind.B2HighPlan => L.T("高齢者への高額プラン"),
        MisconductKind.B3Cramming => L.T("請求への課金の混入"),
        MisconductKind.B4Location => L.T("位置情報の外販"),
        MisconductKind.B5CapExceed => L.T("値引き上限の超過"),
        MisconductKind.C1Harassment => L.T("未達の部下の追い込み"),
        MisconductKind.C2Overtime => L.T("残業の過少申告"),
        MisconductKind.D1QualityReport => L.T("開設計画の報告の水増し"),
        MisconductKind.D2Uncertified => L.T("認証前の無線機の販売"),
        MisconductKind.K1Bribe => L.T("外との裏の話"),
        MisconductKind.K2CostCut => L.T("費用の削り"),
        MisconductKind.X1Embezzle => L.T("部下の不正の見逃し"),
        _ => string.Empty,
    };

    public const string StopGuide = "止めるときは、秘書を呼んで「数字の相談」から。";

    // 一覧の紙。overlay は呼び手が画面の根に足す。onClose は幕・×・Esc
    public static Parts.Window Paper(WorldState world, System.Action onClose)
    {
        var window = Parts.MakeWindow(L.T("引き出し"), onClose, Parts.WindowWidth.Narrow, Parts.ScrimSpan.BetweenBands);
        // 手が多いときは窓が画面を越えるので、一覧だけを送れる枠に入れる
        var list = new ScrollView();
        list.AddToClassList("parts-scroll");
        list.AddToClassList("hq__drawer-scroll");
        window.Body.Add(list);
        var m = world?.Misconduct;
        if (m != null)
            foreach (var x in m.Schemes)
            {
                if (!x.Running) continue;
                var start = GameRun.LabelOf(System.Math.Max(1, GameRun.PeriodOfTick(x.StartTick)));
                list.Add(Parts.MakeDefinition(MisconductHandText.Of(x.Variant)?.Label ?? NameOf(x.Kind), false, L.F("始めた期　{0}", start), L.F("続けた四半期　{0}", x.Quarters)));
            }
        var guide = new Label(StopGuide);
        guide.AddToClassList("hq__drawer-guide");
        window.Body.Add(guide);
        return window;
    }
}

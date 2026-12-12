using System;
using System.Globalization;
using UnityEngine;
using UnityEngine.UIElements;

// 期の切り替えの幕（取締役会の主ボタンで次の期へ移るとき。期 16 は出さない）。
// 幕は板の根の親をたどった先（最上位）に付ける。暗くなりきった時点で atCover を 1 回呼び、返ってから時計を数える（WebGL では atCover の中で約 0.5 秒止まる）。
// 閉じた期の「N年度 第M四半期」を 1 行出し、変わる数字だけを枠の中で回す（古い字が下へ・新しい字が上から）。
// 秒数は根拠なし（案）。撮影のあとに下の 5 つだけ直す。
public static class PeriodTransition
{
    public const float DimSeconds = 0.20f;
    public const float RollDelaySeconds = 0.20f;
    public const float RollSeconds = 0.40f;
    public const float HoldSeconds = 0.25f;
    public const float LiftSeconds = 0.25f;

    // 枠の高さ（USS の .period-transition__text と同じ値）。回る移動量
    private const float SlotHeight = 48f;

    // 閉じた期と次の期の年度・四半期（幕の字と (z15) が同じ関数を読む）
    public static (int ClosedYear, int ClosedQuarter, int NextYear, int NextQuarter) Parts(int closedPeriod) =>
        (GameRun.YearOf(closedPeriod), GameRun.QuarterOf(closedPeriod), GameRun.YearOf(closedPeriod + 1), GameRun.QuarterOf(closedPeriod + 1));

    // 幕の途中（暗くしてから外すまで）は次の切り替えを受けない
    public static bool Busy { get => _busy; private set => _busy = value; }
    private static MotionFlag _busy;

    // 1 行を組む（テストから呼べる）。年度が変わる回だけ年度も枠にする。枠は name が yearSlot・quarterSlot
    public static VisualElement BuildLine(int closedPeriod)
    {
        var parts = Parts(closedPeriod);
        var line = new VisualElement { name = "periodLine" };
        line.AddToClassList("period-transition__line");
        if (parts.NextYear != parts.ClosedYear)
            line.Add(Slot("yearSlot", Number(parts.ClosedYear), Number(parts.NextYear)));
        else
            line.Add(Text(Number(parts.ClosedYear)));
        line.Add(Text(L.T("年度 第")));
        line.Add(Slot("quarterSlot", Number(parts.ClosedQuarter), Number(parts.NextQuarter)));
        line.Add(Text(L.T("四半期")));
        return line;
    }

    private static string Number(int value) => value.ToString(CultureInfo.InvariantCulture);

    private static Label Text(string text)
    {
        var label = new Label(text);
        label.AddToClassList("period-transition__text");
        return label;
    }

    // 幅は古い字と新しい字の広い方（見えない sizer が流れの中で幅を決める。字幅を計算で見積もらない）
    private static VisualElement Slot(string slotName, string oldText, string newText)
    {
        var slot = new VisualElement { name = slotName };
        slot.AddToClassList("period-transition__slot");
        var sizer = Text(oldText.Length >= newText.Length ? oldText : newText);
        sizer.AddToClassList("period-transition__sizer");
        var oldLabel = Text(oldText);
        oldLabel.AddToClassList("period-transition__old");
        var newLabel = Text(newText);
        newLabel.AddToClassList("period-transition__new");
        newLabel.style.translate = new Translate(0f, -SlotHeight);
        newLabel.style.opacity = 0f;
        slot.Add(sizer);
        slot.Add(oldLabel);
        slot.Add(newLabel);
        return slot;
    }

    private static void SetRoll(VisualElement line, float t)
    {
        line.Query<VisualElement>(className: "period-transition__slot").ForEach(slot =>
        {
            var oldLabel = slot.Q(className: "period-transition__old");
            var newLabel = slot.Q(className: "period-transition__new");
            oldLabel.style.translate = new Translate(0f, t * SlotHeight);
            oldLabel.style.opacity = 1f - t;
            newLabel.style.translate = new Translate(0f, (t - 1f) * SlotHeight);
            newLabel.style.opacity = t;
        });
    }

    public static void Play(VisualElement anywhere, int closedPeriod, Action atCover)
    {
        if (Busy) return;
        Busy = true;
        Sfx.Play(Sfx.Cue.Period);
        var top = anywhere;
        while (top.parent != null) top = top.parent;

        var curtain = new VisualElement { name = "periodTransition", pickingMode = PickingMode.Position };
        // 板の sheet は板の根にだけ付くので、幕にも付ける（PaperClose と同じ作り）
        var sheet = Resources.Load<StyleSheet>("Board/Board");
        if (sheet != null) curtain.styleSheets.Add(sheet);
        curtain.AddToClassList("period-transition");
        var line = BuildLine(closedPeriod);
        curtain.Add(line);
        curtain.style.opacity = 0f;
        top.Add(curtain);

        curtain.experimental.animation.Start(0f, 1f, Milliseconds(DimSeconds), (element, t) => element.style.opacity = t).OnCompleted(() =>
        {
            try
            {
                atCover?.Invoke();
            }
            finally
            {
                // 画面の切り替えは根の直下を外すことがある（MeetingController.CloseAllScreens）。外れていたら付け直す。外れたまま Lift が走らないと Busy が残る
                if (curtain.parent == null) top.Add(curtain);
                curtain.schedule.Execute(() => Roll(curtain, line)).StartingIn(Milliseconds(RollDelaySeconds));
                // 動きの終わり（Lift の OnCompleted）が来ないと幕が残り、設定の紙より上で押しを塞ぐ（「画面を立て直す」でも外れない）。残りの動きの長さ＋1 秒で必ず外す（k46・scratch/dec097/k46/fable/report.md 2-3）
                // 外したら Busy も下ろす（議長の予告が幕の終わりを待つので、残ると話し出さない）
                top.schedule.Execute(() => { curtain.RemoveFromHierarchy(); Busy = false; })
                    .StartingIn(Milliseconds(RollDelaySeconds + RollSeconds + HoldSeconds + LiftSeconds + 1f));
            }
        });
    }

    private static void Roll(VisualElement curtain, VisualElement line)
    {
        curtain.experimental.animation.Start(0f, 1f, Milliseconds(RollSeconds), (element, t) => SetRoll(line, t)).OnCompleted(() =>
        {
            SetRoll(line, 1f);
            curtain.schedule.Execute(() => Lift(curtain)).StartingIn(Milliseconds(HoldSeconds));
        });
    }

    private static void Lift(VisualElement curtain)
    {
        curtain.experimental.animation.Start(1f, 0f, Milliseconds(LiftSeconds), (element, t) => element.style.opacity = t).OnCompleted(() =>
        {
            curtain.RemoveFromHierarchy();
            Busy = false;
        });
    }

    private static int Milliseconds(float seconds) => Mathf.RoundToInt(seconds * 1000f);
}

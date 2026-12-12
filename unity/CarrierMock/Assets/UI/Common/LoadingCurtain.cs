using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using UnityEngine.UIElements;

// 待ち画面（「7年度を始める」の後）。押したらすぐ幕を出し、段ごとに文と進み具合の棒を 1 度描いてから次の段を進める。
// WebGL は主スレッドしか無く、段の途中は描画が止まるので、段の間でフレームを返す（StartingIn は次のフレームの更新で走る）。
// 根拠: research-notes/loading-screen.md（(d) 押して約 5 秒何も出ずクラッシュと思われた例・1 秒超で作業中の表示、
// (a) Apple の講演は回る印より進み具合の棒・文は文脈に合わせる、(c) Ziat ら: 同じ速さなら段の多い棒の方が速く感じる、(e) フレームを返さないと描画が止まる）。
// 中断の手段は置かない（NN/g は 10 秒超で要るとする。段の時間は [gamerun] start の記録で見る）
public static class LoadingCurtain
{
    // stages は各段の前にその段の文を返す（GameRun.StartNewStages と同じ形）。stageCount は棒の分母。終わったら done を呼んでから幕を外す
    public static void Run(VisualElement host, string title, IEnumerable<string> stages, int stageCount, Action done)
    {
        // 動いている間は入り直さない。始めるボタンは押した後もキーボードの焦点を持つので、Enter の連打で 2 本の段が GameRun を交互に組むのを防ぐ（stages は遅延実行なので、捨てても副作用は無い）
        if (host.Q("loadingCurtain") != null) return;
        var veil = new VisualElement { name = "loadingCurtain" };
        Parts.AttachStyle(veil);
        veil.AddToClassList("parts-loading");
        var card = new VisualElement();
        card.AddToClassList("parts-loading__card");
        var heading = new Label(title);
        heading.AddToClassList("parts-loading__title");
        var line = new Label(string.Empty) { name = "loadingStage" };
        line.AddToClassList("parts-loading__stage");
        var track = new VisualElement();
        track.AddToClassList("parts-loading__track");
        var fill = new VisualElement { name = "loadingFill" };
        fill.AddToClassList("parts-loading__fill");
        track.Add(fill);
        card.Add(heading);
        card.Add(line);
        card.Add(track);
        veil.Add(card);
        host.Add(veil);
        var steps = stages.GetEnumerator();
        var index = 0;
        var watch = Stopwatch.StartNew();
        void Next()
        {
            bool more;
            try { more = steps.MoveNext(); }
            catch (Exception)
            {
                veil.RemoveFromHierarchy();
                throw;
            }
            if (!more)
            {
                if (ScreenTag.Enabled) UnityEngine.Debug.Log("[gamerun] start=" + watch.Elapsed.TotalMilliseconds.ToString("0", CultureInfo.InvariantCulture) + "ms");
                done?.Invoke();
                veil.RemoveFromHierarchy();
                return;
            }
            var stageChanged = line.text != steps.Current;
            line.text = steps.Current;
            fill.style.width = Length.Percent(100f * Math.Min(index, stageCount) / Math.Max(1, stageCount));
            index++;
            veil.schedule.Execute(Next).StartingIn(DebugSlowLoad.Requested && stageChanged ? DebugSlowLoad.StageMs : 0);
        }
        veil.schedule.Execute(Next).StartingIn(0);
    }
}

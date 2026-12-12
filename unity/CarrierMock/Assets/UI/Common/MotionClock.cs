using UnityEngine;

// 画面の動きの時計。ふだんは実時間（Time.realtimeSinceStartup）。エディタの撮影で動画のコマを撮っている間（ShotRunner の r:〜r.）は
// 1 コマ 1/30 秒に固定した遊びの時間で進め、実時間で動く演出が動画の上で早回しにならないようにする（予告動画・20261209-803d0a27）
public static class MotionClock
{
    static bool _fixed;
    static float _offset;

    public static float Now => (_fixed ? Time.time : Time.realtimeSinceStartup) + _offset;

    // 撮り始めと撮り終わりに ShotRunner が呼ぶ。切り替えの前後で値が続くよう差を持つ（跳ぶと Tween が張り付き、TitleView の周期が負になる）
    public static void SetFixed(bool on)
    {
        if (on == _fixed) return;
        float now = Now;
        _fixed = on;
        _offset = now - (on ? Time.time : Time.realtimeSinceStartup);
    }
}

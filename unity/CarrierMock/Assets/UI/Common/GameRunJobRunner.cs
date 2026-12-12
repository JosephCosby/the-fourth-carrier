using UnityEngine;

// 次の期の起案（GameRun.BeginPendingOpen）を毎フレーム少しずつ進める。WebGL はメインスレッドしか無いので、1 フレームの持ち時間を約 4ms にする（PL 裁定 answer-v2 の D）。
// 起案の結果が要る所は GameRun.OpenPendingPeriod が残りを一度に済ませるので、ここが間に合わなくても結果は同じ
public sealed class GameRunJobRunner : MonoBehaviour
{
    public const double FrameBudgetMs = 4.0;
    private static GameRunJobRunner _instance;

    public static void Ensure()
    {
        if (_instance != null || !Application.isPlaying) return;
        var go = new GameObject("GameRunJobRunner") { hideFlags = HideFlags.HideAndDontSave };
        DontDestroyOnLoad(go);
        _instance = go.AddComponent<GameRunJobRunner>();
    }

    private void Update()
    {
        if (GameRun.PendingOpenRunning) GameRun.StepPendingOpen(FrameBudgetMs);
    }
}

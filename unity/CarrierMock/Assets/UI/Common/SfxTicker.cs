using UnityEngine;

// Sfx の BGM のフェードを毎フレーム進める（Sfx は static なので、鳴らす GameObject に付ける）
public sealed class SfxTicker : MonoBehaviour
{
    private void Update() => Sfx.Tick(Time.unscaledDeltaTime);
}

using System.Globalization;

// 「同じ条件でもう一度」（EndingView）の種。負けた対局と同じ種（競合・人・地域が同じ）で、すぐやり直せるようにする。
// 根拠: 桜井政博「桜井政博のゲーム作るには」#116 リトライは迅速に（やられてから操作が戻るまでの間に急速に冷める）・判断 20261206-08337e40 の 6
// WebGL は進み具合が static にだけあるのでページを読み直す。種は読み直しの前に sessionStorage へ置き、読み直した後の最初の 1 回だけ読む（URL の seed が先）
public static class RetrySeed
{
    private static long? _seed;
    private static bool _read;

    // 読み直した後の種（無ければ null）。最初に呼んだときに一度だけ預け先から取り出し、以後は同じ値を返す
    public static long? Peek()
    {
        if (_read) return _seed;
        _read = true;
#if UNITY_WEBGL && !UNITY_EDITOR
        var text = CarrierRetrySeed_Take();
        _seed = long.TryParse(text, NumberStyles.None, CultureInfo.InvariantCulture, out var seed) ? seed : (long?)null;
#endif
        return _seed;
    }

    // やり直しの前に種を預ける。WebGL は読み直しをまたぐ預け先へ、それ以外（Editor の LoadScene）は static に置く。null は「種を渡さない」（タイトルへ）
    public static void Store(long? seed)
    {
        _seed = seed;
        _read = true;
#if UNITY_WEBGL && !UNITY_EDITOR
        if (seed.HasValue) CarrierRetrySeed_Store(seed.Value.ToString(CultureInfo.InvariantCulture));
#endif
    }

#if UNITY_WEBGL && !UNITY_EDITOR
    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern void CarrierRetrySeed_Store(string seed);

    [System.Runtime.InteropServices.DllImport("__Internal")]
    private static extern string CarrierRetrySeed_Take();
#endif
}

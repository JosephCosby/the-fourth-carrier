using System;
using System.Runtime.InteropServices;
using UnityEngine;

// 光ありの絵（MSAA の RT で描いて解決する絵）の段（antiAliasing）を決める（発注書 WV3・根拠 scratch/dec097/soft-room/wv3/fable-investigation.md）。
// 段が GL の MAX_SAMPLES を超えると、MSAA の RT のストレージが作られず、解決した絵は全画素 0 になる（端末 `[gl] rbsm samples=8 … err=0x501`）。
// 上限は WebGL で GL から読む（RoomMsaaLimit.jslib）。読めない端末に備えて、部屋ごとの最初の決定は段を下げながら光ありの総和が 0 でない段を採る（RoomRough.DecideOrAccumulate）。
public static class RoomMsaa
{
    // 段の最大（3 部屋共通）。根拠: 元の撮影の antiAliasing 8（撮影用の旧コードと会議撮影の旧パッチ）。測定用の URL の語 rt3daa4・rt3daa2・rt3daa1 で下げる
    public static int MaxAntiAliasing = ReadMaxWord();

    // Editor の確かめ用（URL の語 rtmsaafail* と同じ働き）: 段が ZeroAboveForCheck を超える光ありの絵を黒（総和 0）にする。int.MaxValue は無し
    public static int ZeroAboveForCheck = int.MaxValue;
    // Editor の確かめ用（赤の確かめだけが立てる）: 光ありの総和の検査を外す
    public static bool CheckOffForCheck;

    // 直近に採用した段。次に作る部屋の最初の候補の上限になる（0 は未採用）
    public static int Adopted;
    // 今の段（0 のときは Start）。段を下げると、ここが下がる
    static int _current;
    static int _glLimit = -1;
    static int _urlZeroAbove = -1;

    // 直近の決定の記録（Editor の確かめが読む）
    public static int LastAdopted;
    public static long LastLitSum;
    public static string LastTried;
    public static string LastReason;

#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern int RoomMsaaLimit();
#endif

    static int ReadMaxWord()
    {
        return LaunchOptions.Has("rt3daa4") ? 4 : LaunchOptions.Has("rt3daa2") ? 2 : LaunchOptions.Has("rt3daa1") ? 1 : 8;
    }

    // 段の上限: MaxAntiAliasing と WebGL の MAX_SAMPLES（読めたとき）の小さい方を超えない 2 の累乗（8・4・2・1）
    public static int Cap()
    {
        var limit = MaxAntiAliasing;
        var samples = GlMaxSamples();
        if (samples > 0 && samples < limit) limit = samples;
        var aa = 8;
        while (aa > limit && aa > 1) aa /= 2;
        return aa;
    }

    // 段の最初の候補: 記憶した段（あれば）と上限のうち小さい方
    public static int Start()
    {
        var cap = Cap();
        return Adopted > 0 ? Math.Min(Adopted, cap) : cap;
    }

    // 今の段（光ありの絵・板・ふつうの 3D が MSAA の RT を作るときに使う）
    public static int Current => _current > 0 ? _current : Start();

    // 段を 1 つ下げる（総和が 0 だった段の次）。下げられなければ false
    public static bool Lower()
    {
        var next = Current / 2;
        if (next < 1) return false;
        _current = next;
        return true;
    }

    // 今の段で RT を作る。作れなければ 1 段ずつ下げ、作れた段を今の段に残す。どの段も作れなければ null
    public static RenderTexture CreateCurrent(int width, int height, int depth, out int antiAliasing)
    {
        for (var aa = Current; aa >= 1; aa /= 2)
        {
            var rt = new RenderTexture(width, height, depth, RenderTextureFormat.ARGB32) { antiAliasing = aa };
            if (rt.Create())
            {
                _current = aa;
                antiAliasing = aa;
                return rt;
            }
            rt.Release();
            MeetingRoomBuilder.Kill(rt);
            Debug.LogWarning("[rt3d] msaa 段 " + aa + " の置き場を作れない（RenderTexture.Create が失敗）");
        }
        antiAliasing = 0;
        return null;
    }

    // 段が ZeroAbove を超える光ありの絵は、解決した後に黒（総和 0）にする（端末の黒の真似）
    public static void BlackenIfSimulated(RenderTexture rt)
    {
        if (Current <= ZeroAbove()) return;
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        GL.Clear(true, true, Color.clear);
        RenderTexture.active = previous;
    }

    // 真似る段の範囲。Editor の変数が既定のときは URL の語（ScreenTag.Enabled のときだけ・公開の URL では効かない）
    public static int ZeroAbove()
    {
        if (ZeroAboveForCheck != int.MaxValue) return ZeroAboveForCheck;
        if (_urlZeroAbove < 0)
        {
            _urlZeroAbove = int.MaxValue;
            if (ScreenTag.Enabled)
            {
                if (LaunchOptions.Has("rtmsaafailall")) _urlZeroAbove = 0;
                else if (LaunchOptions.Has("rtmsaafail1")) _urlZeroAbove = 1;
                else if (LaunchOptions.Has("rtmsaafail4")) _urlZeroAbove = 4;
            }
        }
        return _urlZeroAbove;
    }

    // 段を採用した（総和が 0 でない段・または総和の検査を外した段）。次の部屋の最初の候補になる
    public static void Adopt(int aa, long litSum, string tried)
    {
        Adopted = aa;
        _current = aa;
        LastAdopted = aa;
        LastLitSum = litSum;
        LastTried = tried;
        LastReason = null;
        Debug.Log("[rt3d] msaa aa=" + aa + " tried=" + tried + " lit-sum=" + litSum);
    }

    // どの段も採用できなかった。今の段は上限に戻す（ふつうの 3D は上限の段で描く）
    public static void Fail(string tried, string reason)
    {
        _current = 0;
        LastAdopted = 0;
        LastLitSum = 0;
        LastTried = tried;
        LastReason = reason;
        Debug.Log("[rt3d] msaa aa=none tried=" + tried + " lit-sum=0 reason=" + reason);
    }

    // Editor の確かめだけが呼ぶ: 記憶した段・今の段・直近の記録・確かめの変数を初めに戻す（URL の語は触らない）
    public static void ResetForCheck()
    {
        Adopted = 0;
        _current = 0;
        LastAdopted = 0;
        LastLitSum = 0;
        LastTried = null;
        LastReason = null;
        ZeroAboveForCheck = int.MaxValue;
        CheckOffForCheck = false;
    }

    // WebGL で GL の MAX_SAMPLES を読む（読めないとき・Editor・WebGL 以外は 0）
    static int GlMaxSamples()
    {
        if (_glLimit >= 0) return _glLimit;
        _glLimit = 0;
#if UNITY_WEBGL && !UNITY_EDITOR
        try
        {
            _glLimit = RoomMsaaLimit();
        }
        catch (Exception)
        {
            _glLimit = 0;
        }
#endif
        return _glLimit;
    }
}

using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR
using System.Runtime.InteropServices;
#endif

// 起動の直後に、ブラウザの描く細かさを端末本来の比（上限 2）へ戻す（Plugins/WebGL/PixelRatioRestore.jslib・20261128-1dc75076）
public static class PixelRatioRestore
{
#if UNITY_WEBGL && !UNITY_EDITOR
    [DllImport("__Internal")]
    static extern int PixelRatioRestore_Js();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Restore()
    {
        if (PixelRatioRestore_Js() == 1) Debug.Log("PixelRatioRestore: devicePixelRatio を戻した");
    }
#endif
}

using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR && UNITYROOM
using System.Runtime.InteropServices;
#endif

// unityroom 版をスマホの最初のタップで全画面にする（Plugins/WebGL/FullscreenOnTap.jslib・20261202-efc67927）
public static class FullscreenOnTap
{
#if UNITY_WEBGL && !UNITY_EDITOR && UNITYROOM
    [DllImport("__Internal")]
    static extern int FullscreenOnTap_Js();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        if (FullscreenOnTap_Js() == 1) Debug.Log("FullscreenOnTap: 最初のタップで全画面にする");
    }
#endif
}

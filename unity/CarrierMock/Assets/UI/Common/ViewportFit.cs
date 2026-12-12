using UnityEngine;
#if UNITY_WEBGL && !UNITY_EDITOR && UNITYROOM
using System.Runtime.InteropServices;
#endif

// unityroom 版をスマホで開いたとき、画面の幅の指定を足してゲームの絵を画面に合わせ、向きを変えたら合わせ直す（Plugins/WebGL/ViewportFit.jslib・20261203-27b94599）
public static class ViewportFit
{
#if UNITY_WEBGL && !UNITY_EDITOR && UNITYROOM
    [DllImport("__Internal")]
    static extern int ViewportFit_Js();

    [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
    static void Register()
    {
        if (ViewportFit_Js() == 1) Debug.Log("ViewportFit: 画面の幅の指定を足し、ゲームの絵を画面に合わせる");
    }
#endif
}

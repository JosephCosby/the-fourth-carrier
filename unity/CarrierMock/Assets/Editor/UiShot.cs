using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;

// Unity エディタを -batchmode で起動し、Meeting シーンを Play Mode で動かして ShotRunner（-shot）に台本どおり押させて撮る。
// 起動: Unity.exe -batchmode -projectPath <abs> -executeMethod UiShot.Run -shot -opts "<key=値&...>" -shotClicks "<台本>" -shotOut <png または フォルダ> [-shotLimit <秒>]
// -shotOut が .png で終われば 1 枚、フォルダなら s: の枚数だけ NNN-<ラベル>.png を書く。console は <out>/console.txt か <png>.console.txt。
// Play Mode に入るとドメインが再読み込みされ -executeMethod の続きが走らないので、待ちは static ctor の update が受け持つ。シーンは保存しない。
// 古い出力は消さず、開始の時刻より後に書かれた物だけを数える（同じフォルダへ何度も撮るため）。
[InitializeOnLoad]
public static class UiShot
{
    private const string KeyOutput = "UiShot.out";
    private const string KeyStarted = "UiShot.started";
    private const double DefaultLimitSeconds = 240;
    // ShotRunner の打ち切り（開始から）より後に、ここで止める。先に ShotRunner が console を書く
    private const double MarginSeconds = 90;
    private static double _playStart;
    private static double _limitSeconds;

    static UiShot()
    {
        if (SessionState.GetString(KeyOutput, "") == "") return;

        _playStart = EditorApplication.timeSinceStartup;
        _limitSeconds = ParseLimit();
        EditorApplication.update += Poll;
    }

    public static void Run()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "-shotOut");
        if (index < 0 || index + 1 >= args.Length)
        {
            Debug.LogError("UiShot: -shotOut が無い");
            EditorApplication.Exit(2);
            return;
        }

        var output = args[index + 1];
        SessionState.SetString(KeyStarted, DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture));
        SessionState.SetString(KeyOutput, output);
        EditorSceneManager.OpenScene("Assets/Scenes/Meeting.unity", OpenSceneMode.Single);
        EditorApplication.EnterPlaymode();
    }

    private static void Poll()
    {
        var output = SessionState.GetString(KeyOutput, "");
        var started = new DateTime(long.Parse(SessionState.GetString(KeyStarted, "0"), CultureInfo.InvariantCulture), DateTimeKind.Utc);
        var console = ConsolePath(output);
        var done = File.Exists(console) && File.GetLastWriteTimeUtc(console) >= started;
        var timeout = EditorApplication.timeSinceStartup - _playStart > _limitSeconds + MarginSeconds;
        if (!done && !timeout) return;

        EditorApplication.update -= Poll;
        SessionState.EraseString(KeyOutput);
        SessionState.EraseString(KeyStarted);
        var ok = done && !timeout && HasOutput(output, started) && !File.ReadAllText(console).Contains("shot: ERROR");
        Debug.Log("UiShot: " + (ok ? "ok " : "FAILED ") + (timeout ? "timeout " : "") + output);
        EditorApplication.Exit(ok ? 0 : 1);
    }

    private static string ConsolePath(string output)
    {
        return IsPng(output) ? output + ".console.txt" : Path.Combine(output, "console.txt");
    }

    private static bool HasOutput(string output, DateTime started)
    {
        if (IsPng(output)) return File.Exists(output) && File.GetLastWriteTimeUtc(output) >= started;
        if (!Directory.Exists(output)) return false;

        foreach (var file in Directory.GetFiles(output, "*.png"))
        {
            if (File.GetLastWriteTimeUtc(file) >= started) return true;
        }

        return false;
    }

    private static bool IsPng(string output)
    {
        return output.EndsWith(".png", StringComparison.OrdinalIgnoreCase);
    }

    private static double ParseLimit()
    {
        var args = Environment.GetCommandLineArgs();
        var index = Array.IndexOf(args, "-shotLimit");
        return index >= 0 && index + 1 < args.Length
            ? double.Parse(args[index + 1], CultureInfo.InvariantCulture)
            : DefaultLimitSeconds;
    }
}

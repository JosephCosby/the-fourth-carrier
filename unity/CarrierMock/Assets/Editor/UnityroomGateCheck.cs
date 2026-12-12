using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using UnityEngine;

// 公開先（UNITYROOM）の版で見本の一覧とデバッグ表示を出さない判定（ScreenTag.Allowed の表）を、値を引数で渡して確かめる。
// 定義の有無は引数で渡すので、定義なしのコンパイルでも同じ結果になる（赤にならない）。実物の TitleView の #if は見ない。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod UnityroomGateCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/tutorial-test/unityroom-gate.txt（OK/NG の行と合計）
public static class UnityroomGateCheck
{
    private const string OutDir = "scratch/dec097/tutorial-test";
    private const string CheckName = "unityroom-gate.txt";

    public static void Run()
    {
        var lines = new List<string>
        {
            Line("(g1)", "UNITYROOM なしで語も保存も無いとき札は出ない", ScreenTag.Allowed(false, false, false) == false),
            Line("(g2)", "UNITYROOM なしで起動の語 debugtag があれば札が出る", ScreenTag.Allowed(false, true, false) == true),
            Line("(g3)", "UNITYROOM なしで保存の値がオンなら札が出る", ScreenTag.Allowed(false, false, true) == true),
            Line("(g4)", "UNITYROOM があれば語があっても札は出ない", ScreenTag.Allowed(true, true, false) == false),
            Line("(g5)", "UNITYROOM があれば保存の値がオンでも札は出ない", ScreenTag.Allowed(true, false, true) == false),
            Line("(g6)", "UNITYROOM があれば語と保存の両方でも札は出ない", ScreenTag.Allowed(true, true, true) == false),
            Line("(f1)", "目安箱: 対局の無いときは 5 つの欄がそろい、期・終わり方・年数・シェアは空", NoGameUrlOk()),
            Line("(f2)", "目安箱: 終わり方の語（解任・申請準備完了・準備の途中・上場・対局中）", FeedbackForm.EndingWord(GameRun.EndKind.Dismissed, true) == "解任"
                && FeedbackForm.EndingWord(GameRun.EndKind.TermWon, true) == "申請準備完了" && FeedbackForm.EndingWord(GameRun.EndKind.TermUnfinished, true) == "準備の途中"
                && FeedbackForm.EndingWord(GameRun.EndKind.Listed, true) == "上場" && FeedbackForm.EndingWord(GameRun.EndKind.None, true) == "対局中"
                && FeedbackForm.EndingWord(GameRun.EndKind.None, false) == ""),
        };
        var passed = 0;
        foreach (var line in lines) if (line.StartsWith("OK ", StringComparison.Ordinal)) passed++;
        var total = lines.Count;
        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK");
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        var dir = Path.GetFullPath(Path.Combine(root, OutDir));
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CheckName);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("UnityroomGateCheck: " + passed + " / " + total + " OK を書いた: " + path);
    }

    // 目安箱の URL（20261201-68b336e4）。対局を始める前に読むので、版の欄だけに値が入る
    private static bool NoGameUrlOk()
    {
        if (GameRun.World != null) return false;
        var url = FeedbackForm.Url();
        Debug.Log("UnityroomGateCheck: 目安箱 " + url);
        return url.StartsWith("https://docs.google.com/forms/d/e/", StringComparison.Ordinal)
            && url.Contains("&entry.1425258912=" + Uri.EscapeDataString(Application.version))
            && url.EndsWith("&entry.1770507319=&entry.1618148995=&entry.144870815=&entry.1439237131=", StringComparison.Ordinal);
    }

    private static string Line(string id, string text, bool ok) => (ok ? "OK " : "NG ") + id + " " + text;
}

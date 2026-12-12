using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEngine;
using UnityEngine.UIElements;

// 本編（期 1 以降）の画面に案内の要素（名前かクラスに tutorial を含む要素）が出ないことを検査する。
// 机・新聞・取締役会は画面の木を歩く。会議の面は MonoBehaviour で木を取れないので、UI/ の原文（.cs・.uss・.uxml）に tutorial の字が無いことで見る。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod TutorialCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/tutorial-test/tutorial-check.txt（OK/NG の行と合計）。製品のコードは変えない。
public static class TutorialCheck
{
    private const string DefaultDir = "scratch/dec097/tutorial-test";
    private const string CheckName = "tutorial-check.txt";
    private const long SeedA = 950301L;
    private const string GuideWord = "tutorial";

    private static string _note;

    public static void Run()
    {
        var lines = new List<string>
        {
            Line("(T1)", "期 1 の本社の机（稟議の一覧と紙）に案内の要素が無い", DeskHasNoGuide),
            Line("(T2)", "期 1 を閉じた後の新聞に案内の要素が無い", NewspaperHasNoGuide),
            Line("(T3)", "期 1 を閉じた後の取締役会に案内の要素が無い", BoardHasNoGuide),
            Line("(T4)", "UI/ の原文（.cs・.uss・.uxml。会議の面を含む）に tutorial の字が無い", SourceHasNoGuideWord),
            Line("(T5)", "赤を見る: 机の根に案内の要素を 1 つ足すと NG・外すと OK。原文の走査は tutorial の字を見つける", RedCheck),
        };
        var total = lines.Count;
        var passed = lines.FindAll(line => line.StartsWith("OK ", StringComparison.Ordinal)).Count;
        lines.Add("合計 " + total + " 件中 " + passed + " 件 OK");
        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, CheckName);
        File.WriteAllText(path, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("TutorialCheck: " + passed + " / " + total + " OK を書いた: " + path);
    }

    // 名前かクラスに tutorial を含む要素の数（根を含む）。案内の要素はこの字で作られる（PrologueCheck と GameRunCheck.Term も使う）
    public static int GuideCount(VisualElement root)
    {
        if (root == null) return 0;
        var elements = new HashSet<VisualElement>(root.Query<VisualElement>().ToList()) { root };
        return elements.Count(IsGuide);
    }

    private static bool IsGuide(VisualElement element) =>
        HasGuideWord(element.name) || element.GetClasses().Any(HasGuideWord);

    private static bool HasGuideWord(string text) =>
        !string.IsNullOrEmpty(text) && text.IndexOf(GuideWord, StringComparison.OrdinalIgnoreCase) >= 0;

    private static string DeskHasNoGuide()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var count = GuideCount(new HqProposalView(() => { }).Root);
        GameRun.ResetAll();
        if (count > 0) return "机に案内の要素が " + count + " 件";
        _note = "期 1 の机";
        return null;
    }

    private static string NewspaperHasNoGuide()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        GameRun.CloseQuarter();
        var count = GuideCount(new NewspaperView().Root);
        GameRun.ResetAll();
        if (count > 0) return "新聞に案内の要素が " + count + " 件";
        _note = "期 1 を閉じた後の新聞";
        return null;
    }

    private static string BoardHasNoGuide()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        GameRun.CloseQuarter();
        var count = GuideCount(new BoardView(() => { }).Root);
        GameRun.ResetAll();
        if (count > 0) return "取締役会に案内の要素が " + count + " 件";
        _note = "期 1 を閉じた後の取締役会";
        return null;
    }

    private static string SourceHasNoGuideWord()
    {
        var hits = SourceHits(Path.Combine(Application.dataPath, "UI"), out var scanned);
        if (hits.Count > 0) return "UI/ の原文に tutorial の字が " + hits.Count + " 行（先頭 " + hits[0] + "）";
        _note = "UI/ の " + scanned + " ファイル";
        return null;
    }

    private static List<string> SourceHits(string dir, out int scanned)
    {
        var hits = new List<string>();
        scanned = 0;
        foreach (var file in Directory.GetFiles(dir, "*.*", SearchOption.AllDirectories))
        {
            var extension = Path.GetExtension(file);
            if (extension != ".cs" && extension != ".uss" && extension != ".uxml") continue;
            scanned++;
            var lines = File.ReadAllLines(file);
            for (var index = 0; index < lines.Length; index++)
                if (HasGuideWord(lines[index])) hits.Add(Path.GetFileName(file) + ":" + (index + 1));
        }
        return hits;
    }

    // 赤の経路を通す: 机の根に案内の要素を 1 つ足して NG になるのを見てから外し、OK に戻るのを見る。原文の走査は見本の字で赤になるかも見る
    private static string RedCheck()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var root = new HqProposalView(() => { }).Root;
        var probe = new VisualElement { name = "tutorialGuide" };
        root.Add(probe);
        var broken = GuideCount(root);
        probe.RemoveFromHierarchy();
        var restored = GuideCount(root);
        GameRun.ResetAll();
        if (broken < 1) return "壊した机が NG にならない（検出 " + broken + " 件）";
        if (restored != 0) return "戻した後も案内の要素が " + restored + " 件残る";
        if (!HasGuideWord("class=\"tutorial-active\"")) return "原文の走査が見本の字を見つけない";
        _note = "壊すと " + broken + " 件で NG・戻すと " + restored + " 件で OK";
        return null;
    }

    private static string Line(string id, string text, Func<string> check)
    {
        _note = null;
        string reason;
        try
        {
            reason = check();
        }
        catch (Exception e)
        {
            reason = e.GetType().Name + ": " + e.Message;
        }
        if (reason != null) return "NG " + id + " " + text + " 理由: " + reason;
        return "OK " + id + " " + text + (_note == null ? string.Empty : "（" + _note + "）");
    }

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }
}

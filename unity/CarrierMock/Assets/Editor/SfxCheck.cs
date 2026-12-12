using System.IO;
using System.Text;
using UnityEditor;
using UnityEngine;

// 効果音・環境音の素材が Resources から読めるかを数える（Sfx の cue 名と Foley のフォルダ名の食い違いを捕まえる）。
// 結果は scratch/dec097/sfx/sfx-check.txt
public static class SfxCheck
{
    public static void Run()
    {
        AssetDatabase.Refresh();
        var report = new StringBuilder();
        var ok = 0;
        var all = 0;
        foreach (var cue in new[] { "paper", "place", "stamp", "door", "knock", "pen", "stack" })
        {
            all++;
            var clips = Resources.LoadAll<AudioClip>("Foley/" + cue);
            var good = clips.Length > 0;
            if (good) ok++;
            report.AppendLine((good ? "OK " : "NG ") + "Foley/" + cue + " " + clips.Length + " 本");
        }
        foreach (var name in new[] { "Sfx/click", "Sfx/tick", "Sfx/chime", "Ambient/office", "Bgm/contemplation", "Bgm/contemplation-menu", "Bgm/vote", "Bgm/gameover", "Bgm/clear" })
        {
            all++;
            var clip = Resources.Load<AudioClip>(name);
            var good = clip != null && clip.length > 0f;
            if (good) ok++;
            report.AppendLine((good ? "OK " : "NG ") + name + (clip != null ? " " + clip.length.ToString("0.00") + " 秒" : " 無い"));
        }
        report.AppendLine("合計 " + all + " 件中 " + ok + " 件 OK");
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch/dec097/sfx/sfx-check.txt"));
        File.WriteAllText(path, report.ToString(), new UTF8Encoding(false));
        Debug.Log(report.ToString());
        EditorApplication.Exit(ok == all ? 0 : 1);
    }
}

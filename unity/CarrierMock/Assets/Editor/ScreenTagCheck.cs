using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

// 番号と札の確かめ。バッチで -executeMethod ScreenTagCheck.Run を呼ぶ。
// -shot を付けて起動すると LaunchOptions の保存は起動の中だけになり、PlayerPrefs には書かない。
// 語 debugtag の無い起動では既定オフを見てから設定の切り替えを試し、語のある起動では語による既定オンを見る。
// MeetingController の頁（経営会議）は Unity の起動の中で組むので、ここでは見ない。
public static class ScreenTagCheck
{
    private static readonly Regex RowPattern = new Regex(@"^\|\s*(\d{2})\s*\|\s*([^|]+?)\s*\|\s*([^|]+?)\s*\|");
    private static int _ok;
    private static int _ng;

    public static void Run()
    {
        var debugWord = LaunchOptions.Has("debugtag");
        Log("語 debugtag=" + debugWord);

        if (!debugWord)
        {
            Check(!ScreenTag.Enabled, "語が無いとき既定でオフ");
            var off = new VisualElement();
            ScreenTag.Refresh(off);
            Check(off.Q(ElementName) == null, "オフのとき札の要素が無い");
            Check(new TitleView(() => { }, () => { }, () => { }).Root.Q(className: "title__gallery") == null, "オフのときタイトルに見本の一覧が無い");
            ScreenTag.SetEnabled(true);
        }

        Check(ScreenTag.Enabled, "オンになっている");
        Check(new TitleView(() => { }, () => { }, () => { }).Root.Q(className: "title__gallery") != null, "オンのときタイトルに見本の一覧がある");

        var rows = ReadRows();
        // 31 から Closing・Result の 2 行を消した（ed3f34af）
        Check(rows.Count == 29, "表の行数が 29（" + rows.Count + "）");
        var numbers = new HashSet<int>();
        foreach (var row in rows)
        {
            Check(numbers.Add(row.Number), "番号 " + row.Number.ToString("00") + " が重複しない");
            if (row.Type.StartsWith("MeetingController", StringComparison.Ordinal))
            {
                Log("skip: " + row.Number.ToString("00") + " " + row.Name + "（MeetingController の頁は起動の中で確かめる）");
                continue;
            }

            var type = typeof(TitleView).Assembly.GetType(row.Type);
            Check(type != null, "型 " + row.Type + " がある");
            if (type == null) continue;

            var expected = row.Number.ToString("00") + " " + row.Name;
            var view = Construct(type);
            // 序章の画面は机の口に台本を入れたままにするので、次の行（本編の机）の番号の確かめを乱さないよう外す
            HqProposalView.Script = null;
            var root = view == null ? null : type.GetProperty("Root")?.GetValue(view) as VisualElement;
            Check(root != null && ScreenTag.MarkOf(root) == expected, row.Type + " の番号と名前が表と一致（" + expected + "）");
            if (root == null) continue;

            var host = new VisualElement();
            host.Add(root);
            ScreenTag.Refresh(host);
            var tag = host.Q<Label>(ElementName);
            // ビルドの番号が付くとき（CARRIER_BUILD）は、表の字の後ろに「　ビルド N」が続く
            Check(tag != null && (tag.text == expected || tag.text.StartsWith(expected + "　ビルド ")), row.Type + " の札の字（" + expected + "）");
        }

        // 札が付いた要素で見る（別に作った空の要素では、外れたかどうかを確かめられない）
        var shown = new VisualElement();
        ScreenTag.Refresh(shown);
        Check(shown.Q(ElementName) != null, "オンのとき札が出る");
        ScreenTag.SetEnabled(false);
        ScreenTag.Refresh(shown);
        Check(shown.Q(ElementName) == null, "オフに戻すと札が消える");

        Log("ok=" + _ok + " ng=" + _ng);
        EditorApplication.Exit(_ng == 0 ? 0 : 1);
    }

    private const string ElementName = "screenTag";

    private static object Construct(Type type)
    {
        var ctor = type.GetConstructors(BindingFlags.Public | BindingFlags.Instance).OrderBy(c => c.GetParameters().Length).First();
        var args = ctor.GetParameters().Select(p => p.ParameterType.IsValueType ? Activator.CreateInstance(p.ParameterType) : null).ToArray();
        try
        {
            return ctor.Invoke(args);
        }
        catch (Exception error)
        {
            Log("構築で例外 " + type.Name + ": " + (error.InnerException ?? error).Message);
            return null;
        }
    }

    private static List<Row> ReadRows()
    {
        var path = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../docs/showcase/screen-ids.md"));
        Log("表: " + path + " exists=" + File.Exists(path));
        var rows = new List<Row>();
        foreach (var line in File.ReadAllLines(path))
        {
            var match = RowPattern.Match(line);
            if (match.Success) rows.Add(new Row(int.Parse(match.Groups[1].Value), match.Groups[2].Value, match.Groups[3].Value));
        }

        return rows;
    }

    private static void Check(bool condition, string what)
    {
        if (condition) _ok++;
        else _ng++;
        Log((condition ? "ok  " : "NG  ") + what);
    }

    private static void Log(string text)
    {
        Debug.Log("[ScreenTagCheck] " + text);
    }

    private sealed class Row
    {
        public readonly int Number;
        public readonly string Name;
        public readonly string Type;

        public Row(int number, string name, string type)
        {
            Number = number;
            Name = name;
            Type = type;
        }
    }
}

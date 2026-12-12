using System.Collections.Generic;
using UnityEngine;

// 人の名前を、日本語でないときはその言語のよくある名前に置き換えて出す（20261201-3d60edea の答え 2・20261201-d623f9db）。
// 表は ArtSource/name-locale.py が Faker（MIT）の各国の名前の一覧から作る Resources/Common/name-locale.txt
// （「言語<TAB>s<TAB>日本語の姓<TAB>男の形<TAB>女の形」「言語<TAB>g<TAB>日本語の名<TAB>名<TAB>m|f」）。
// 並びは言語の慣習（姓・名は ko・zh-TW・hu・vi、ほかは名・姓）。表に無い言語や部品は name-romaji.txt のローマ字
public static class PersonNames
{
    private static Dictionary<string, string> _romaji;
    private static Dictionary<string, (string Male, string Female)> _surnames;
    private static Dictionary<string, (string Name, bool Female)> _given;
    private static string _tableCode;

    public static string Show(string name)
    {
        if (L.IsJapanese || string.IsNullOrEmpty(name)) return name;
        var code = L.Code;
        LoadLocale(code);
        var parts = name.Split(' ', '　');
        if (parts.Length == 2 && _surnames.TryGetValue(parts[0], out var surname) && _given.TryGetValue(parts[1], out var given))
        {
            var family = given.Female ? surname.Female : surname.Male;
            if (FamilyFirst(code)) return family + (Spaced(code) ? " " : string.Empty) + given.Name;
            return given.Name + " " + family;
        }
        // 姓だけ・名だけの呼び方（「朝倉」「茜」）も同じ表で引く
        if (parts.Length == 1)
        {
            if (_surnames.TryGetValue(parts[0], out var only)) return only.Male;
            if (_given.TryGetValue(parts[0], out var first)) return first.Name;
        }
        var romaji = Romaji();
        for (var i = 0; i < parts.Length; i++)
            if (romaji.TryGetValue(parts[i], out var latin)) parts[i] = latin;
        return string.Join(" ", parts);
    }

    private static bool FamilyFirst(string code) => code == "ko" || code == "zh-TW" || code == "hu" || code == "vi";

    private static bool Spaced(string code) => code != "ko" && code != "zh-TW";

    private static void LoadLocale(string code)
    {
        if (_tableCode == code && _surnames != null) return;
        _tableCode = code;
        _surnames = new Dictionary<string, (string, string)>();
        _given = new Dictionary<string, (string, bool)>();
        var asset = Resources.Load<TextAsset>("Common/name-locale");
        if (asset == null) return;
        var prefix = code + "\t";
        foreach (var line in asset.text.Split('\n'))
        {
            if (!line.StartsWith(prefix, System.StringComparison.Ordinal)) continue;
            var cells = line.TrimEnd('\r').Split('\t');
            if (cells.Length < 5) continue;
            if (cells[1] == "s") _surnames[cells[2]] = (cells[3], cells[4]);
            else if (cells[1] == "g") _given[cells[2]] = (cells[3], cells[4] == "f");
        }
    }

    private static Dictionary<string, string> Romaji()
    {
        if (_romaji != null) return _romaji;
        _romaji = new Dictionary<string, string>();
        var asset = Resources.Load<TextAsset>("Common/name-romaji");
        if (asset == null) return _romaji;
        foreach (var line in asset.text.Split('\n'))
        {
            var tab = line.IndexOf('\t');
            if (tab > 0) _romaji[line.Substring(0, tab)] = line.Substring(tab + 1).Trim();
        }
        return _romaji;
    }
}

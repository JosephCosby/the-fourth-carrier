using System.Collections.Generic;
using UnityEngine;

// 社名の入力で受ける字と長さ。字の表は ArtSource/subset-fonts.py が書体に残す字と同じ物を Resources/Common/company-name-chars.txt に書き出す
// （表に無い字は書体に無く、画面で四角い箱になるため受けない）
public static class CompanyNameRule
{
    // 上の帯の社名の欄（ah__company）と上場の式典の帯に収まる長さ
    public const int MaxLength = 10;
    private static HashSet<char> _allowed;

    public static bool Allowed(char c)
    {
        // 訳した既定の名の字（空白・ハングル・繁体字など）は、書体に残してあるので受ける
        if (AppHeader.DefaultName.IndexOf(c) >= 0) return true;
        if (_allowed == null)
        {
            _allowed = new HashSet<char>();
            var table = Resources.Load<TextAsset>("Common/company-name-chars");
            if (table != null) foreach (var ch in table.text) _allowed.Add(ch);
            else Debug.LogWarning("CompanyNameRule: Resources/Common/company-name-chars が無い（社名は既定の名だけになる）");
        }
        return _allowed.Contains(c);
    }

    // 受けない字を除き、前後の空白を落とし、長さを詰めた名前。空なら既定の名
    public static string Clean(string input)
    {
        var kept = new System.Text.StringBuilder();
        foreach (var c in input ?? string.Empty)
            if (Allowed(c) && kept.Length < MaxLength) kept.Append(c);
        var name = kept.ToString().Trim();
        return name.Length == 0 ? AppHeader.DefaultName : name;
    }
}

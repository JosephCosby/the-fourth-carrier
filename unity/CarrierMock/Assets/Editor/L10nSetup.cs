using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEditor.Localization;
using UnityEngine;
using UnityEngine.Localization;
using UnityEngine.Localization.Metadata;
using UnityEngine.Localization.Settings;

// 多言語の表を Localization/ui.csv（key・context・言語コードの列）から作り直す。何度流しても同じ表になる（20261201-d623f9db）。
// 起動: Unity.exe -batchmode -projectPath ... -executeMethod L10nSetup.Run -quit
public static class L10nSetup
{
    private const string Dir = "Assets/Localization";
    private const string CsvPath = "Localization/ui.csv";
    public const string Table = "UI";

    private static IEnumerable<string> Codes => L.Languages.Select(l => l.Code);

    [MenuItem("Carrier/L10n/表を作り直す")]
    public static void Run()
    {
        Directory.CreateDirectory(Dir);
        var settings = LocalizationEditorSettings.ActiveLocalizationSettings;
        if (settings == null)
        {
            var guid = AssetDatabase.FindAssets("t:LocalizationSettings", new[] { "Assets" }).FirstOrDefault();
            settings = guid != null ? AssetDatabase.LoadAssetAtPath<LocalizationSettings>(AssetDatabase.GUIDToAssetPath(guid)) : null;
            if (settings == null)
            {
                settings = ScriptableObject.CreateInstance<LocalizationSettings>();
                AssetDatabase.CreateAsset(settings, Dir + "/LocalizationSettings.asset");
            }
            LocalizationEditorSettings.ActiveLocalizationSettings = settings;
        }

        var locales = new Dictionary<string, Locale>();
        foreach (var code in Codes)
        {
            var locale = LocalizationEditorSettings.GetLocale(code);
            if (locale == null)
            {
                locale = Locale.CreateLocale(code);
                AssetDatabase.CreateAsset(locale, $"{Dir}/Locale-{code}.asset");
                LocalizationEditorSettings.AddLocale(locale);
            }
            locales[code] = locale;
        }
        foreach (var code in Codes.Where(c => c != "en"))
        {
            var fallback = code == "ja" ? null : locales["en"];
            var meta = locales[code].Metadata.GetMetadata<FallbackLocale>();
            if (fallback == null) { if (meta != null) locales[code].Metadata.RemoveMetadata(meta); }
            else if (meta == null) locales[code].Metadata.AddMetadata(new FallbackLocale(fallback));
            else meta.Locale = fallback;
            EditorUtility.SetDirty(locales[code]);
        }
        // WebGL は表を待って同期で取り出せないので、選んだ言語と代わりの言語の表を起動で先に読む
        LocalizationSettings.PreloadBehavior = PreloadBehavior.PreloadSelectedLocaleAndFallbacks;
        // 起動の言語: 前に選んだ言語 → 端末の言語 → 英語
        var selectors = settings.GetStartupLocaleSelectors();
        var wanted = new[] { typeof(CommandLineLocaleSelector), typeof(PlayerPrefLocaleSelector), typeof(SystemLocaleSelector), typeof(SpecificLocaleSelector) };
        if (!selectors.Select(s => s.GetType()).SequenceEqual(wanted) || (selectors[3] as SpecificLocaleSelector)?.LocaleId.Code != "en")
        {
            selectors.Clear();
            selectors.Add(new CommandLineLocaleSelector());
            selectors.Add(new PlayerPrefLocaleSelector());
            selectors.Add(new SystemLocaleSelector());
            selectors.Add(new SpecificLocaleSelector { LocaleId = new LocaleIdentifier("en") });
        }
        EditorUtility.SetDirty(settings);
        // 表は Addressables で配る。WebGL のビルドのたびに中身（StreamingAssets/aa）も作る（既定は Editor の好みの設定に任せていた）
        var addressables = UnityEditor.AddressableAssets.AddressableAssetSettingsDefaultObject.Settings;
        if (addressables != null && addressables.BuildAddressablesWithPlayerBuild != UnityEditor.AddressableAssets.Settings.AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer)
        {
            addressables.BuildAddressablesWithPlayerBuild = UnityEditor.AddressableAssets.Settings.AddressableAssetSettings.PlayerBuildOption.BuildWithPlayer;
            EditorUtility.SetDirty(addressables);
        }

        var collection = LocalizationEditorSettings.GetStringTableCollection(Table)
            ?? LocalizationEditorSettings.CreateStringTableCollection(Table, Dir + "/Tables");
        foreach (var locale in locales.Values)
            if (collection.GetTable(locale.Identifier) == null) collection.AddNewTable(locale.Identifier);
        collection.SetPreloadTableFlag(true);

        var rows = ReadCsv(CsvPath);
        var header = rows[0];
        int keyCol = header.IndexOf("key"), ctxCol = header.IndexOf("context");
        var keys = new HashSet<string>();
        foreach (var row in rows.Skip(1))
        {
            var key = row[keyCol];
            if (string.IsNullOrEmpty(key)) continue;
            keys.Add(key);
            var shared = collection.SharedData.GetEntry(key) ?? collection.SharedData.AddKey(key);
            for (var i = 0; i < header.Count; i++)
            {
                if (i == keyCol || i == ctxCol || !locales.ContainsKey(header[i])) continue;
                var table = (UnityEngine.Localization.Tables.StringTable)collection.GetTable(locales[header[i]].Identifier);
                var value = i < row.Count ? row[i] : "";
                if (string.IsNullOrEmpty(value)) { table.RemoveEntry(shared.Id); continue; }
                var entry = table.GetEntry(shared.Id) ?? table.AddEntry(shared.Id, value);
                entry.Value = value;
                entry.IsSmart = value.Contains("{");
                EditorUtility.SetDirty(table);
            }
        }
        foreach (var stale in collection.SharedData.Entries.Where(e => !keys.Contains(e.Key)).Select(e => e.Key).ToList())
            collection.RemoveEntry(stale);

        EditorUtility.SetDirty(collection);
        EditorUtility.SetDirty(collection.SharedData);
        LocalizationEditorSettings.EditorEvents.RaiseCollectionModified(null, collection);
        AssetDatabase.SaveAssets();
        Debug.Log($"L10nSetup: 言語 {locales.Count}・キー {keys.Count}");
    }

    // 欠けの検査: ja と en は全キーに要る。ほかの言語の欠けは数だけ出す（en で代わりに出る）
    public static List<string> Missing()
    {
        var collection = LocalizationEditorSettings.GetStringTableCollection(Table);
        var report = new List<string>();
        foreach (var table in collection.StringTables)
        {
            var missing = collection.SharedData.Entries.Count(e => string.IsNullOrEmpty(table.GetEntry(e.Id)?.Value));
            if (missing > 0) report.Add($"{table.LocaleIdentifier.Code} {missing}");
        }
        return report;
    }

    // RFC 4180 の CSV（"" で囲む・"" で " を書く・囲みの中の改行も可）
    private static List<List<string>> ReadCsv(string path)
    {
        var text = File.ReadAllText(path, Encoding.UTF8);
        var rows = new List<List<string>>();
        var row = new List<string>();
        var cell = new StringBuilder();
        var quoted = false;
        for (var i = 0; i < text.Length; i++)
        {
            var c = text[i];
            if (quoted)
            {
                if (c == '"' && i + 1 < text.Length && text[i + 1] == '"') { cell.Append('"'); i++; }
                else if (c == '"') quoted = false;
                else cell.Append(c);
            }
            else if (c == '"') quoted = true;
            else if (c == ',') { row.Add(cell.ToString()); cell.Clear(); }
            else if (c == '\n' || c == '\r')
            {
                if (c == '\r' && i + 1 < text.Length && text[i + 1] == '\n') i++;
                row.Add(cell.ToString()); cell.Clear();
                rows.Add(row); row = new List<string>();
            }
            else cell.Append(c);
        }
        if (cell.Length > 0 || row.Count > 0) { row.Add(cell.ToString()); rows.Add(row); }
        return rows;
    }
}

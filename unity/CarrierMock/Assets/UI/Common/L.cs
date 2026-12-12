using System;
using UnityEngine;
using UnityEngine.Localization.Settings;
using System.Globalization;

// 画面の字の口。キーは日本語の原文（短くて意味が分かれる字は文脈を添える）。表 UI は Localization/ui.csv から L10nSetup が作る（20261201-d623f9db）。
// 日本語・Editor の検査（再生していないとき）・unityroom 版は表を引かずに原文を返す。訳の無い字は英語、英語も無ければ原文
public static class L
{
    public const string Table = "UI";
    // 文脈つきのキーは「原文｜文脈」
    public const char ContextMark = '｜';

    // 言語の選択の画面の並びと、各言語の自分の言葉での名前（言語の名前は訳さない）。ja は元の言語、en は訳の無いときの代わり（153df51f）
    public static readonly (string Code, string Name)[] Languages =
    {
        ("ja", "日本語"), ("en", "English"), ("de", "Deutsch"), ("fr", "Français"), ("es", "Español"),
        ("pt-BR", "Português (Brasil)"), ("it", "Italiano"), ("nl", "Nederlands"), ("pl", "Polski"), ("cs", "Čeština"),
        ("hu", "Magyar"), ("ro", "Română"), ("sv", "Svenska"), ("da", "Dansk"), ("nb", "Norsk bokmål"),
        ("fi", "Suomi"), ("ru", "Русский"), ("uk", "Українська"), ("tr", "Türkçe"), ("ko", "한국어"),
        ("zh-TW", "繁體中文"), ("vi", "Tiếng Việt"), ("id", "Bahasa Indonesia"),
    };

    public static string T(string ja) => Look(ja, null, null);

    public static string T(string ja, string context) => Look(ja, context, null);

    // 組み立ての文。原文は {0}・{1} で値の場所を書く（訳は Smart String で語順を変えてよい）
    public static string F(string ja, params object[] args) => Look(ja, null, args);

    public static string FC(string ja, string context, params object[] args) => Look(ja, context, args);

    public static string Code
    {
        get
        {
#if UNITYROOM && !EARLYACCESS
            return "ja";
#else
            // 表を読み終えるまで（Editor の検査・静的な初期化を含む）は日本語。Application.isPlaying は静的な初期化の中で呼べない
            if (!Ready) return "ja";
            if (_code != null) return _code;
            // 読み込み中の SelectedLocale は WebGL で使えない同期の待ちになる（言語の切り替えの間に例外が出た）
            var selected = LocalizationSettings.SelectedLocaleAsync;
            if (!selected.IsDone) return "ja";
            return _code = selected.Result?.Identifier.Code ?? "ja";
#endif
        }
    }

    public static bool IsJapanese => Code == "ja";
    // 並べの記号（日本語は「・」・ほかは「, 」）
    public static string Sep => IsJapanese ? "・" : ", ";

    // 表を読み終えて画面を組む前に MeetingController が立てる
    public static bool Ready;
    private static string _code;
    private static readonly System.Collections.Generic.Dictionary<string, string> Whole = new();

    // 字全体が表のキー（原文）と同じなら訳を返す。静的な表から来た字など、L を通さずに画面へ出た字を Terms.Apply の木の歩きで拾う
    public static string WholeText(string text)
    {
        if (IsJapanese || string.IsNullOrEmpty(text)) return text;
        if (Whole.TryGetValue(text, out var shown)) return shown;
        var entry = LocalizationSettings.StringDatabase.GetTableEntry(Table, text, null, FallbackBehavior.UseFallback).Entry;
        return Whole[text] = entry != null && !string.IsNullOrEmpty(entry.Value) && !entry.IsSmart ? entry.Value : text;
    }

    public static string Key(string ja, string context) => context == null ? ja : ja + ContextMark + context;

    private static string Look(string ja, string context, object[] args)
    {
        if (!IsJapanese)
        {
            var entry = LocalizationSettings.StringDatabase.GetTableEntry(Table, Key(ja, context), null, FallbackBehavior.UseFallback).Entry;
            if (entry != null && !string.IsNullOrEmpty(entry.Value))
                // 引数なし（L.T）の訳は {案件}・{0} などを含んでも Smart 展開せずそのまま返す（呼び側が Replace・string.Format で埋める。日本語の原文と同じ扱い）
                return args == null ? entry.Value : entry.GetLocalizedString(args);
        }
        return args == null ? ja : string.Format(CultureInfo.GetCultureInfo("ja-JP"), ja, args);
    }

    // 言語を替え、表を読み終えたら全画面を組み直す（組んだ後の字は替わらないため）。選んだ言語はパッケージが PlayerPrefs に残す
    public static void Switch(string code)
    {
        var locale = LocalizationSettings.AvailableLocales.GetLocale(code);
        if (locale == null || locale == LocalizationSettings.SelectedLocale) return;
        // 読み直すまでは表を引かない（替えている間に毎フレームの Terms.Apply が表を引くと、WebGL で同期の読み込みになり例外が出た）
        Ready = false;
        LocalizationSettings.SelectedLocale = locale;
        _code = null;
        Whole.Clear();
        // 組み直しは遊び直しと同じ口（WebGL はページの読み直し・Editor は場面の読み直し）。WebGL の PlayerPrefs は Save で書き出してから読み直す
        LocalizationSettings.InitializationOperation.Completed += _ =>
        {
            PlayerPrefs.Save();
            BoardMainInput.RestartGame();
        };
    }
}

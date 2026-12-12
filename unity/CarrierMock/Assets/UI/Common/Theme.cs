using UnityEngine.UIElements;

// ロゴと配色（F1＝炭とマゼンタ／F3＝深緑と金）。既定は公開先で決める（unityroom 版は F1・ほかは F3・タスク 20261118-e9a855f9）。
// 設定はタイトルとゲームの中の設定の紙で切り替え、言葉の設定と同じく LaunchOptions に残す
public static class Theme
{
    private const string Key = "CarrierMock.Theme.Magenta";
#if UNITYROOM && !EARLYACCESS
    private const int DefaultMagenta = 1;
#else
    private const int DefaultMagenta = 0;
#endif
    // F1 のとき画面の根に付ける class。配色の上書きは各 USS がこの class の下に書く
    public const string MagentaClass = "theme--f1";

    private static bool? _magenta;

    public static bool Magenta => _magenta ??= LaunchOptions.GetInt(Key, DefaultMagenta) != 0;

    public static void SetMagenta(bool value)
    {
        _magenta = value;
        LaunchOptions.SetInt(Key, value ? 1 : 0);
    }

    // 画面の根（と開いている画面）に今の配色の class を当てる
    public static void Apply(VisualElement root)
    {
        root?.EnableInClassList(MagentaClass, Magenta);
    }
}

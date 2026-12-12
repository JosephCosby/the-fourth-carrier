// サービスエリアの 3D（AreaTerrainBuilder）の材質と光の色の表。画面の UI の色（Tokens.uss）とは別の物（人の答え 20261203-352d456f:
// 3D の材質の色はまとめて管理できる所に書けば UI とは別でよい）。色を変えるときはここだけを直す。
// 木・家は旧の地図の絵（h2-map3-*.png）に合わせた
public static class MapColors
{
    // 光と背景
    public const string Sun = "#FFF1DC";            // 左上から差す光
    public const string FillLight = "#DDE6EE";      // 補助光（空の青み）

    // 地形
    public const string Tree = "#4E7A4A";           // 木（針葉樹）

    // 街
    public const string House = "#EEE8DC";          // 家の壁
    // サービスエリアの屋根は地区ごとに近い色を寄せる（1 色の小屋根が一面に反復して集合体恐怖症のように見えた・人の答え 20261204-9e354145。暖色を多めに: くすんだ赤 2・灰褐・灰ベージュ・暖灰。灰が多いと芯がくすんで汚れて見えた・Sol の検収 20261204）
    public static readonly string[] RoofTones = { "#A8705A", "#B27C5F", "#97806F", "#A59A8A", "#8E8B85" };
    public const string Building = "#A9AEB3";       // ビル
    public static readonly string[] BuildingTones = { "#A9AEB3", "#B3B8BC", "#A0A8AE" };   // サービスエリアのビルを区画ごとに寄せる灰（褐色に寄せると芯が煤けて見えた・Sol の検収 20261204）
    public const string BuildingGlass = "#7E98AB";  // ビルの窓の帯
}

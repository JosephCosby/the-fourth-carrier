// サービスエリア（AreaTerrainBuilder）の 3D の材質と地表の色の表。画面の UI の色（Tokens.uss）とは別の物（人の答え 20261203-352d456f:
// 3D の材質の色はまとめて管理できる所に書けば UI とは別でよい）。色を変えるときはここだけを直す。
// 地表と電波の濃淡は今の地図の絵（h5-atlas.png）の色を測った値。家・ビル・木・光は全国地図と同じ（MapColors）
public static class AreaColors
{
    public const string Ground = "#E0DFBD";         // 電波の届かない平地
    public const string Hill = "#C9CEAB";           // 山地の地表
    public const string Rock = "#B9A98A";           // 山の頂の岩肌（高い所に混ぜる）
    // 電波の強さ（弱い順）。今の絵の緑の濃淡
    // 3D では陰影で差が縮むので、今の絵より段の差を広げた（Sol の検収 20261203）
    // 凡例の色の札（Tokens.uss の --p-area-signal-0・3）と同じ値にそろえる
    public static readonly string[] Signal = { "#C6D2A6", "#A3BD8A", "#7FA571", "#55895B" };
    public const string Sea = "#B7CFD2";            // 海（カメラの背景も同じ）
    public const string River = "#6F9FB8";          // 川（地表に埋もれない濃さ）
    public const string Road = "#D8CFB4";           // 横断道路・海岸の道（舗装）
    public const string RoadEdge = "#8C8470";       // 道の縁
    public const string Street = "#CFC7AE";         // 街区の細い道
    public const string Rail = "#55524C";           // 線路
    public const string Route = "#C0463A";          // 地下で圏外の経路（赤い破線と丸）
    public const string Congestion = "#D9894A";     // 夕方の混雑の区域の斜線
    public const string Field = "#D6CB8E";          // 田畑の縞（明るい側）
    public const string FieldDark = "#B4AE6C";      // 田畑の縞（暗い側）と畔
    public const string Mall = "#C9C3B6";           // 大きな建物（モール）
    public const string MallRoof = "#7F878C";       // モールの屋根
    // 光（地表の絵の色が白く飛ばない強さに合わせた環境光・Sol の検収 20261203）
    public const string AmbientSky = "#9EA39C";
    public const string AmbientEquator = "#8E938A";
    public const string AmbientGround = "#5E6459";
    public const string Tower = "#B5513F";          // 基地局の鉄塔（赤白の塗り分けの赤・街の中で見つけられる色）
}

// 社内の風景（部署の階の断面・OfficeBuildingBuilder）の 3D の材質と光の色の表。画面の UI の色（Tokens.uss）とは別の物（人の答え 20261203-352d456f:
// 3D の材質の色はまとめて管理できる所に書けば UI とは別でよい）。色を変えるときはここだけを直す。
// 床・壁・木は今の断面の絵（Art/Textures/office-floor-*.png）と本社の部屋（HqRoomBuilder）に合わせた
public static class OfficeColors
{
    // 光と背景
    public const string Sun = "#FFE2BC";            // 正面の上から差す光（暖かい白）
    public const string FillLight = "#F2E6D2";      // 補助光（本社と同じ）
    public const string AmbientSky = "#E8E2D6";     // 環境光（上・横・下）。経営会議の部屋と同じ
    public const string AmbientEquator = "#C9BFAE";
    public const string AmbientGround = "#6E6458";
    public const string Sky = "#C9D9E2";            // 建物の外（支社の上の空・カメラの背景）

    // 建物
    public const string Concrete = "#C7C2B6";       // 床の厚み・柱・屋上の手すり
    public const string Core = "#8F8A80";           // 左の階段の芯（札の下に隠れる）
    public const string Ground = "#9A968C";         // 歩道
    // 床は部署ごとに色を変える（階を見分ける目印・机の白が埋もれない濃さ）。1 階の窓口は石
    public const string Floor = "#9C8C74";          // 事務所のタイルカーペット（下の部署に当たらない階）
    public const string ExecutiveFloor = "#7E5A4E"; // 経営企画法務室・秘書室（えんじ寄りの絨毯）
    public const string PlanningFloor = "#6F7F8E";  // 営業企画部（青灰）
    public const string AdminFloor = "#A48F6E";     // 人事総務部・財務部（ベージュ）
    public const string NetworkFloor = "#7A7D80";   // ネットワーク部（灰色の床の板）
    public const string SalesFloor = "#74846A";     // 営業部（緑灰）
    public const string LobbyFloor = "#D8D2C4";     // 顧客対応部の窓口（石）

    public static string FloorOf(Carrier.Core.Model.DepartmentKind[] kinds)
    {
        if (kinds == null || kinds.Length == 0) return Floor;
        return kinds[0] switch
        {
            Carrier.Core.Model.DepartmentKind.StrategyLegal or Carrier.Core.Model.DepartmentKind.Secretariat => ExecutiveFloor,
            Carrier.Core.Model.DepartmentKind.SalesPlanning => PlanningFloor,
            Carrier.Core.Model.DepartmentKind.HumanResources or Carrier.Core.Model.DepartmentKind.Finance => AdminFloor,
            Carrier.Core.Model.DepartmentKind.Network => NetworkFloor,
            Carrier.Core.Model.DepartmentKind.Sales => SalesFloor,
            Carrier.Core.Model.DepartmentKind.CustomerCare => LobbyFloor,
            _ => Floor,
        };
    }
    public const string Wall = "#E3DACA";           // 奥と横の壁
    public const string Window = "#BFD6E4";         // 奥の窓のガラス（外は描かない）
    public const string Mullion = "#7D7A73";        // 窓の枠
    public const string Roof = "#A9A498";           // 屋上の床
    public const string Equipment = "#B5B3AC";      // 屋上の空調の機械
    public const string Mast = "#6B6E70";           // 屋上のアンテナの柱

    // 家具
    public const string DeskTop = "#F2EEE6";        // 机の天板（白い化粧板）
    public const string DeskBody = "#8C8B86";       // 机の脚と幕板
    public const string Monitor = "#2E3135";        // モニターの背
    public const string Chair = "#3D4248";          // 椅子
    public const string Wood = "#8A5E3A";           // 丸い机・受付の天板の木
    public const string Shelf = "#9B8F7C";          // 棚
    public const string Rack = "#3A3E44";           // 機器ラック
    public const string RackLamp = "#7FD38A";       // 機器ラックの灯り
    public const string Board = "#F7F6F2";          // 壁の白板
    public const string Counter = "#D9CDB6";        // 1 階の窓口のカウンター
    public const string Door = "#9FB4BE";           // 1 階の両開きの扉（ガラス）
    public const string Pot = "#B5835A";            // 鉢
    public const string Leaf = "#5E8A4E";           // 鉢植えの葉
    // 人の板の透明な画素の色（白・透明。縮小の mipmap で縁が黒ずまない）
    public static readonly UnityEngine.Color32 PlateClear = new UnityEngine.Color32(255, 255, 255, 0);
    public static readonly string[] Books = { "#8E4B3F", "#3F5E7A", "#6C7A45", "#B89A5A", "#5A4A6E" };
}

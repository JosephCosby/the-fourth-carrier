// 始まりの演出（エレベーター・ホール・廊下・広げた社長室）の 3D の材質と光の色の表。画面の UI の色（Tokens.uss）とは別の物（人の答え 20261203-352d456f:
// 3D の材質の色はまとめて管理できる所に書けば UI とは別でよい）。色を変えるときはここだけを直す。使う所は IntroHallBuilder と HqRoomBuilder の IntroBack・PresidentChair。
// かごの内装はユーザーの写真（濃い灰の木目・ステンレス）、ホールはみんちりえのエレベーターホール、廊下と木の色は本社の部屋（HqRoomBuilder）に合わせた
public static class IntroColors
{
    // 光
    public const string FillLight = "#F2E6D2";       // 全体を弱く照らす補助光（本社と同じ暖かい白）
    public const string LampLight = "#FFE9C8";       // 天井の灯り（点光源）
    public const string LampPanel = "#FFF6E2";       // 廊下の天井の灯りの板（光る面）
    public const string CarLampPanel = "#F4F6F7";    // かごの天井の灯りの板

    // かご
    public const string Steel = "#B8BCBE";           // ステンレス（手すり・額縁・操作盤・戸）
    public const string CarFloor = "#B4B7BA";
    public const string CarCeiling = "#C9CCCF";
    public const string PanelDisplay = "#1F2227";    // 操作盤の階の表示の地
    public const string PanelDisplayLamp = "#F2A54A";// 操作盤の階の表示の灯り
    public const string Button = "#5E6166";          // 操作盤とホールの呼びボタン
    public const string MirrorBack = "#3A3C40";      // 鏡のカメラの背景（鏡の奥に何も無い所）
    public const string DoorWindow = "#5A6670";      // かごの戸の窓のガラス

    // ホールと廊下
    public const string Wall = "#EFE6CF";            // 壁（カメラの背景も同じ）
    public const string Wainscot = "#A07A4E";        // 腰板
    public const string Wood = "#8A5E3A";            // 扉の木
    public const string DoorFrame = "#6B4A2F";       // 扉の枠
    public const string HallFloor = "#3E5A4E";       // 廊下と秘書室の床
    public const string Rug = "#2C4136";             // 廊下の敷物
    public const string HallCeiling = "#F4F0E6";     // 廊下と秘書室の天井
    public const string LandingPanel = "#8E9396";    // 2 基目の戸の上の表示の板
    public const string LandingPanelLamp = "#EDE8DC";// 2 基目の戸の上の表示の灯り
    public const string DoorKnob = "#C9A34A";        // 扉の取っ手（真鍮）
    public const string Nameplate = "#E3DCCB";       // 扉の名札
    public const string StairWall = "#4C5157";       // 階段の吹き抜けの壁
    public const string StairStep = "#6E747A";       // 階段の段
    // 鏡の照り（ガラスの面の明るい帯と暗い地。透明度 0.3）
    public static readonly UnityEngine.Color MirrorSheenDark = new UnityEngine.Color(0.16f, 0.2f, 0.22f, 0.3f);
    public static readonly UnityEngine.Color MirrorSheenBright = new UnityEngine.Color(1f, 1f, 1f, 0.3f);

    // 広げた社長室（椅子の後ろ）
    public const string LandscapeSky = "#9CC3E0";    // 風景の額の空
    public const string ChairBlack = "#1C1D20";      // 社長の椅子の黒い部品（肘掛け・キャスター）
    public const string ChairAluminum = "#C8CCD0";   // 社長の椅子の磨いたアルミ（脚・背骨）
    // 椅子の背のメッシュの網目（4 画素ごとの明るい糸と暗い地）
    public static readonly UnityEngine.Color MeshThread = new UnityEngine.Color(0.24f, 0.25f, 0.27f);
    public static readonly UnityEngine.Color MeshGap = new UnityEngine.Color(0.07f, 0.075f, 0.08f);
}

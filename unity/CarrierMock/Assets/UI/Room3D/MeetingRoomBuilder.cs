using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 根拠: 会議の 3D の版（D-3a）を実行中の C# に写した。寸法・色・光・模様の種は 会議撮影の旧パッチの既定と同じ。
// 版の差分（床の傾き・台形の机・席の位置・座る椅子・机の上の資料と札立て・窓のビル群）は 会議撮影の旧パッチの Rise・Fan・Spread・SIT・FULL・FIX。
// 版の値の根拠は scratch/dec097/immersion/sd-redesign/cams/ey.log の投影（カメラ・席・頭の高さ）と目標の絵 scratch/dec097/shots-meeting-d3a/target/cam-eye.png。
// 人の切り絵（meeting-person-<名前>・488×932・白縁つき）と地図（meeting-map・950×630）は呼び出し側が渡す（Editor は scratch の PNG・実行版は Resources/Room3D）。
// 名札は 3D の物を置かず、呼び手が SeatCardRects の矩形（本人の板の真下）に 2D の札を重ねる（名前は遊ぶたびに変わるので絵に焼かない）。
// 材質は HqRoomBuilder の共有（_share）を使う。
public sealed class MeetingRoom
{
    public GameObject Root;
    public Camera Camera;
    public HqMaterialShare Share;
    public int RendererCount;
    public readonly List<Texture> Textures = new List<Texture>();
    // 板（人の切り絵の表）。名前・板の Transform・切り絵の絵・席の奥行き（席ごとの矩形と当たり判定に使う）
    public readonly List<(string Name, Transform Quad, Texture2D Front, float SeatZ)> Boards = new List<(string Name, Transform Quad, Texture2D Front, float SeatZ)>();
    // 札（字の無い地）の席の名前と Transform（SeatCardRects の矩形に使う）
    public readonly List<string> Cards = new List<string>();
}

// 席を固定する側。Back は奥の席と机の奥の端を据えて手前から減らす（既定）。Front は手前の席と机の手前の端を据えて奥から減らす
public enum SeatAnchor { Back, Front }

// 席の配置。左右の席数は固定する側から数える。端の席は机の奥の端の外（今の 6.25 と 5.85 は机の奥の端からの差）
public readonly struct SeatLayout
{
    public readonly int Left;
    public readonly int Right;
    public readonly bool End;
    public readonly SeatAnchor Anchor;

    public SeatLayout(int left, int right, bool end) : this(left, right, end, SeatAnchor.Back)
    {
    }

    public SeatLayout(int left, int right, bool end, SeatAnchor anchor)
    {
        if (left < 0 || left > MeetingRoomBuilder.MaxRowsPerSide || right < 0 || right > MeetingRoomBuilder.MaxRowsPerSide)
            throw new ArgumentOutOfRangeException("左右の席数は 0〜" + MeetingRoomBuilder.MaxRowsPerSide);
        if (left + right + (end ? 1 : 0) == 0) throw new ArgumentException("席が 1 つも無い");
        if (anchor == SeatAnchor.Front && left + right == 0) throw new ArgumentException("手前固定は左右のどちらかに席が要る");
        Left = left;
        Right = right;
        End = end;
        Anchor = anchor;
    }

    public int Count => Left + Right + (End ? 1 : 0);

    // 経営会議の 6 席（左右 3 席ずつ・端なし・奥固定）
    public static SeatLayout Default => new SeatLayout(3, 3, false);
}

// 部屋の色の組（模様の色と光の色）。既定は経営会議の今の値（BuildInto の従来の指定と同じ・模様の種は変えない）。
// 取締役会の組の根拠: docs/showcase/rationale.md「取締役会: 部屋の色と見出しの札」（根拠なし（案））
public readonly struct RoomPalette
{
    public readonly Color Wall;
    public readonly Color Wainscot;
    public readonly Color Desk;
    public readonly Color DeskBody;
    public readonly Color Floor;
    public readonly Color Chair;
    public readonly Color Light;

    public RoomPalette(Color wall, Color wainscot, Color desk, Color deskBody, Color floor, Color chair, Color light)
    {
        Wall = wall;
        Wainscot = wainscot;
        Desk = desk;
        DeskBody = deskBody;
        Floor = floor;
        Chair = chair;
        Light = light;
    }

    public static readonly RoomPalette Meeting = new RoomPalette(
        MeetingRoomBuilder.Hex("#EFE6CF"), MeetingRoomBuilder.Hex("#B08A5E"), MeetingRoomBuilder.Hex("#6E4B34"),
        MeetingRoomBuilder.Hex("#B08A5E"), MeetingRoomBuilder.Hex("#3E5A4E"), MeetingRoomBuilder.Hex("#3A3C40"),
        MeetingRoomBuilder.Hex("#FFD3A0"));

    public static readonly RoomPalette Board = new RoomPalette(
        MeetingRoomBuilder.Hex("#686A6D"), MeetingRoomBuilder.Hex("#55575A"), MeetingRoomBuilder.Hex("#49372D"),
        MeetingRoomBuilder.Hex("#3A2B22"), MeetingRoomBuilder.Hex("#4C4B48"), MeetingRoomBuilder.Hex("#333437"),
        MeetingRoomBuilder.Hex("#FFF1E0"));
}

public static class MeetingRoomBuilder
{
    public const string MapName = "meeting-map";
    public const string CardName = "name-card";
    // 診断: 切り抜きに使ったシェーダーの名前（Hidden/Carrier/RoomCutout なら自前・Standard なら戻り）
    public static string LastCutoutShader = "none";
    // 根拠: ArtSource/make-person-art.py の PLATE_W・PLATE_H（あごは行 470・あごから下 462 行）
    public const int FigureWidth = 488;
    public const int FigureHeight = 932;
    // 根拠: 1 画素の実寸（m）。D-3a の頭の高さ（手前・中・奥が 62・45・33px・960×540）に合わせた値（ey.log の投影から解いた）
    public const float FigureMeter = 0.001211f;
    public const int MapWidth = 950;
    public const int MapHeight = 630;

    // 根拠: 同 patch の PersonNames（左の 3 人・右の 3 人の順）。経営会議の既定の 6 席（左の手前→奥、右の手前→奥）
    static readonly string[] PersonNamesValue = { "nishimura", "miyamoto", "kobayashi", "tanabe", "hara", "takase" };
    // 複製を返す（呼び手が配列の中身を書き換えても、既定の 6 席の名前は変わらない）
    public static string[] PersonNames => (string[])PersonNamesValue.Clone();
    // 左右それぞれの席の行数（SeatZ の行数）
    public const int MaxRowsPerSide = 3;

    // 根拠: ey.log の投影（画角 36.8・カメラの高さ 1.4・俯角 13.5 で、机と画面の点が一致する奥行き −1.5）
    const float RoomW = 6f;
    const float RoomHt = 4.5f;
    const float WallH = RoomHt + 0.1f;
    const float WallMidY = RoomHt / 2f;
    const float BackZ = 6.6f;
    // 部屋の手前の壁（カメラの位置とは別に保つ）
    const float FrontZ = -5.0f;
    const float CamY = 1.4f;
    const float CamZ = -1.5f;
    const float CamPitch = 13.5f;
    const float CamFov = 36.8f;
    const float DeskZ0 = 1.0f;
    const float DeskLen = 5.0f;
    const float DeskZ1 = DeskZ0 + DeskLen;
    const float DeskZc = (DeskZ0 + DeskZ1) / 2f;
    const float DeskW = 1.6f;
    const float DeskHt = 0.66f;
    // 机の奥の端を手前から内へ狭める量（m）と、床の傾き（奥へ 1m 当たり上がる量）。ey.log の席の位置と床の高さから
    const float Fan = -0.3f;
    const float Rise = 0.04f;
    // 奥の席をさらに内へ寄せる量（m）。席の位置は SeatXOf
    const float Spread = -0.08f;
    const float SeatX = 1.15f;
    static readonly float[] SeatZ = { 2.3f, 4.0f, 5.8f };
    // 机の手前の端から、いちばん手前の席までの余白（m）。机の長さはこの余白で決まる（今の 6 席では 1.0 = 2.3 − 1.3）。DeskZ0 は床の折れ目と席の寸法の基準で、席の数では動かさない
    const float DeskNearMargin = 1.3f;
    // 端の席（机の奥の端の中央・議長）の奥行きと、その札の奥行き。根拠: 旧書き出しコードの HeadSeatZ・HeadCardZ（見本の実測の位置）
    const float EndSeatZ = 6.25f;
    const float EndCardZ = 5.85f;
    // 板を座面へ沈める量（m）。座って見せる椅子（背が高く肘掛けつき）と組にする
    const float SitSink = 0.10f;
    const float CutBottomY = 0.45f;
    const float CutW = FigureWidth * FigureMeter;
    const float CutH = FigureHeight * FigureMeter;
    const float CutZOff = 0.12f;
    const float BackOffset = 0.004f;
    const float TurnToPresident = 0.5f;
    const float WinX = 3.0f;
    const float WinZ0 = 3.8f;
    const float WinZ1 = 6.4f;
    const float WinY0 = 1.2f;
    const float WinY1 = 2.4f;
    const float ScreenY = 1.75f;
    const int ViewWidth = 1920;
    const int ViewHeight = 1080;

    // 部屋を組む（描かない）。経営会議の既定（左右 3 席ずつ・端なし・PersonNames の 6 人）
    public static MeetingRoom Build(Func<string, Texture2D> load, int layer)
    {
        return Build(load, layer, SeatLayout.Default, PersonNames);
    }

    // 部屋を組む（描かない）。load は人の切り絵（meeting-person-<名前>）・地図（MapName）の絵を返す。
    // names は席の順（左の手前→奥、右の手前→奥、端）の名前。null は空席（板と札は置かず、椅子は置く）。
    // labels は席の順の名前（字）。空の名前の席は人の板は置くが札の紙と立ては置かない。labels を省くと名前のある席すべてに札を置く（書き出し用）。
    // 組めなかったときは作りかけを片付けてから例外を投げる（呼び出し側は PNG に戻す）
    public static MeetingRoom Build(Func<string, Texture2D> load, int layer, SeatLayout layout, string[] names, RoomPalette? palette = null, string[] labels = null)
    {
        if (layout.Count == 0) throw new ArgumentException("席が 1 つも無い（default(SeatLayout) は使えない。SeatLayout(3, 3, false) などで作る）");
        if (!Enum.IsDefined(typeof(SeatAnchor), layout.Anchor)) throw new ArgumentException("SeatAnchor が定義外の値（" + (int)layout.Anchor + "）。Back か Front を使う");
        if (names == null || names.Length != layout.Count) throw new ArgumentException("names は席の数（" + layout.Count + "）と同じ長さにする");
        if (labels != null && labels.Length != layout.Count) throw new ArgumentException("labels は席の数（" + layout.Count + "）と同じ長さにする");
        var room = new MeetingRoom { Root = new GameObject("MeetingRoom") };
        var share = new HqMaterialShare();
        room.Share = share;
        HqRoomBuilder._share = share;
        try
        {
            BuildInto(room, load, layout, names, palette ?? RoomPalette.Meeting, labels);
            room.RendererCount = room.Root.GetComponentsInChildren<Renderer>(true).Length;
            SetLayer(room, layer);
        }
        catch
        {
            Release(room);
            throw;
        }
        finally
        {
            HqRoomBuilder._share = null;
            share.Cache.Clear();
        }
        return room;
    }

    // 静的な結合（描く前に 1 回）。部屋の物は動かないので、結合しても見た目は変わらない（頂点の丸めの差だけ）
    public static void Combine(MeetingRoom room)
    {
        var list = new List<GameObject>();
        foreach (var renderer in room.Root.GetComponentsInChildren<MeshRenderer>(true)) list.Add(renderer.gameObject);
        StaticBatchingUtility.Combine(list.ToArray(), room.Root);
    }

    // 部屋の層を、画面側の有効なカメラと既存のライトから外す（部屋の内側のライトは部屋の層だけを照らす）
    public static void ExcludeLayerFromScene(Transform roomRoot, int layer)
    {
        var bit = 1 << layer;
        foreach (var camera in Camera.allCameras) camera.cullingMask &= ~bit;
        foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (roomRoot != null && light.transform.IsChildOf(roomRoot)) continue;
            light.cullingMask &= ~bit;
        }
    }

    public static void Release(MeetingRoom room)
    {
        if (room == null) return;
        // 実行版では破棄がフレームの終わりまで遅れる。その間に新しい部屋を描くと古い部屋も映るので、先に止める（止めた部屋は描かず、光も入らない）
        if (room.Root != null) room.Root.SetActive(false);
        Kill(room.Root);
        if (room.Share != null) foreach (var owned in room.Share.Owned) Kill(owned);
        foreach (var t in room.Textures) Kill(t);
    }

    internal static void Kill(UnityEngine.Object o)
    {
        if (o == null) return;
        if (Application.isPlaying) UnityEngine.Object.Destroy(o);
        else UnityEngine.Object.DestroyImmediate(o);
    }

    public static Color Hex(string hex)
    {
        Color c;
        if (!ColorUtility.TryParseHtmlString(hex, out c)) throw new ArgumentException("bad color: " + hex);
        return c;
    }

    // 札の有無の組（名前のある席を 1、無い席を 0）。部屋を組み直すかどうかを決める。labels を省いたときは "all"
    public static string PresenceKey(string[] labels)
    {
        if (labels == null) return "all";
        var key = new System.Text.StringBuilder();
        foreach (var label in labels) key.Append(string.IsNullOrEmpty(label) ? '0' : '1');
        return key.ToString();
    }

    static void BuildInto(MeetingRoom room, Func<string, Texture2D> load, SeatLayout layout, string[] names, RoomPalette pal, string[] labels)
    {
        var root = room.Root.transform;
        var eye = V(0, CamY, CamZ);

        // 切り絵と地図は模様より先に読む（読めなければ何も描かずに戻る）。空席は読まない
        var fronts = new Texture2D[names.Length];
        var backs = new Texture2D[names.Length];
        for (int i = 0; i < names.Length; i++)
        {
            if (names[i] == null) continue;
            fronts[i] = Keep(room, Need(load, "meeting-person-" + names[i]));
            if (fronts[i].width != FigureWidth || fronts[i].height != FigureHeight)
                throw new InvalidOperationException("切り絵の大きさが " + FigureWidth + "x" + FigureHeight + " ではない: " + names[i]);
            backs[i] = Silhouette(room, fronts[i]);
        }
        var map = Keep(room, Need(load, MapName));
        if (map.width != MapWidth || map.height != MapHeight)
            throw new InvalidOperationException("地図の大きさが " + MapWidth + "x" + MapHeight + " ではない");

        // 模様（種の値は元の Shoot と同じ）
        var texCream = Keep(room, PaperTex(pal.Wall, 1));
        var texCeil = Keep(room, PaperTex(Hex("#F4F0E6"), 2));
        var texDesk = Keep(room, PaperTex(pal.Desk, 3));
        var texLight = Keep(room, PaperTex(Hex("#E9DCC0"), 4));
        var texDark = Keep(room, PaperTex(Hex("#17191E"), 5));
        var texCard = Keep(room, CardTex(pal.Wainscot, 6));
        // 机の胴は腰壁と同じ種 6 で、色だけ RoomPalette.DeskBody から読む（経営会議の既定は色も種も腰壁と同じで、画素は変わらない）
        var texDeskBody = Keep(room, CardTex(pal.DeskBody, 6));
        var texFelt = Keep(room, FeltTex(pal.Floor, 7));
        var texChair = Keep(room, PaperTex(pal.Chair, 8));

        // 床: 机の手前の端までは平ら、奥は Rise の勾配（床に置くものは Lift だけ持ち上げる）。継ぎ目から光が漏れないよう壁の外まで
        float ang = Mathf.Atan(Rise);
        float len = (BackZ + 0.1f - DeskZ0) / Mathf.Cos(ang);
        float zm = (DeskZ0 + BackZ + 0.1f) / 2f;
        Surf(root, "floor-front", V(0, -0.05, (FrontZ + DeskZ0) / 2f - 0.1f), V(RoomW + 0.2f, 0.1, DeskZ0 - FrontZ + 0.2f), texFelt, true);
        Surf(root, "floor-ramp", V(0, Lift(zm) - 0.05f, zm), V(RoomW + 0.2f, 0.1, len), texFelt, true).transform.rotation = Quaternion.Euler(-ang * Mathf.Rad2Deg, 0f, 0f);
        Surf(root, "ceiling", V(0, RoomHt + 0.025, (FrontZ + BackZ) / 2f), V(RoomW + 0.2f, 0.05, BackZ - FrontZ + 0.2f), texCeil, true);
        Surf(root, "wall-left", V(-3.05, WallMidY, (FrontZ + BackZ) / 2f), V(0.1, WallH, BackZ - FrontZ + 0.2f), texCream, false);
        Surf(root, "wall-back", V(0, WallMidY, BackZ + 0.05), V(RoomW + 0.2f, WallH, 0.1f), texCream, false);
        Surf(root, "wall-front", V(0, WallMidY, FrontZ - 0.05f), V(RoomW + 0.2f, WallH, 0.1f), texCream, false);
        // 右の壁に窓の口（z WinZ0〜WinZ1・y WinY0〜WinY1）を開ける
        Surf(root, "wall-right-front", V(3.05, WallMidY, (FrontZ - 0.1f + WinZ0) / 2f), V(0.1, WallH, WinZ0 - FrontZ + 0.1f), texCream, false);
        Surf(root, "wall-right-back", V(3.05, WallMidY, (WinZ1 + BackZ + 0.1f) / 2f), V(0.1, WallH, BackZ + 0.1f - WinZ1), texCream, false);
        Surf(root, "wall-right-below", V(3.05, (WinY0 - 0.05f) / 2f, (WinZ0 + WinZ1) / 2f), V(0.1, WinY0 + 0.05f, WinZ1 - WinZ0), texCream, false);
        Surf(root, "wall-right-above", V(3.05, (WinY1 + RoomHt + 0.05f) / 2f, (WinZ0 + WinZ1) / 2f), V(0.1, RoomHt + 0.05f - WinY1, WinZ1 - WinZ0), texCream, false);

        Surf(root, "wainscot-left", V(-2.99, 0.45, (FrontZ + BackZ) / 2f), V(0.02, 0.9, BackZ - FrontZ), texCard, false);
        Surf(root, "wainscot-right", V(2.99, 0.45, (FrontZ + BackZ) / 2f), V(0.02, 0.9, BackZ - FrontZ), texCard, false);
        Surf(root, "wainscot-back", V(0, 0.45, BackZ - 0.01f), V(RoomW, 0.9, 0.02), texCard, false);

        // 奥の壁の中央の画面。黒い縁は暗い紙、地図は高さに合わせて縦横比を崩さない
        Surf(root, "screen-frame", V(0, ScreenY, BackZ - 0.04), V(2.6, 1.6, 0.08), texDark, false);
        double mapH = 1.5;
        double mapW = mapH * map.width / (double)map.height;
        var screen = Prim(PrimitiveType.Quad, "screen-map", root, V(0, ScreenY, BackZ - 0.085), V(mapW, mapH, 1), UnlitTex(map));
        FaceTo(screen, V(0, 0, -1));

        // 机: 手前の幅 1.6。奥の端は Fan だけ内へ狭まる台形（天板・縁・横の面）。床の傾きに合わせて持ち上げる。
        // 席が少ないときは固定しない側の端を切る。縁は既定の線のまま（席と付属物の位置は人数で変わらない）。切った端の幅はその線の上の値になる
        float deskW = DeskW, deskH = DeskHt;
        float nearZ = DeskNearZ(layout), farZ = DeskFarZ(layout);
        DeskPiece(room, root, "desk-body", 0f, deskH - 0.015f, 0.04f, texDeskBody, nearZ, farZ);
        DeskPiece(room, root, "desk-edge", deskH - 0.015f, deskH, 0f, texLight, nearZ, farZ);
        DeskPiece(room, root, "desk-top", deskH, deskH + 0.003f, 0.03f, texDesk, nearZ, farZ);

        Decorate(room, root, texDark, texLight, texCeil, texDesk, texFelt);

        var camGo = new GameObject("President camera");
        camGo.transform.SetParent(root, false);
        var cam = camGo.AddComponent<Camera>();
        cam.enabled = false;
        cam.transform.position = eye;
        // Unity の Euler は正の X で下向き
        cam.transform.rotation = Quaternion.Euler(CamPitch, 0f, 0f);
        cam.fieldOfView = CamFov;
        cam.nearClipPlane = 0.1f;
        cam.farClipPlane = 600f;
        cam.aspect = ViewWidth / (float)ViewHeight;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = Hex("#1B2440");
        room.Camera = cam;

        // 席（左の手前→奥、右の手前→奥、端）。椅子は空席にも置く。机の上の書類・コップは左右の席だけ、板と札は名前のある席だけ。端の席の札は机の奥の端の上
        var chairMat = Mat(texChair, new Vector2(1f, 1f));
        var slots = SeatSlots(layout);
        float endCardZ = EndCardZOf(layout);
        for (int i = 0; i < slots.Length; i++)
        {
            float sign = slots[i].Sign;
            float seatZ = slots[i].Z;
            bool end = sign == 0f;
            float seatX = SeatXOf(seatZ);
            float baseY = CutBottomY + Lift(seatZ) - SitSink;
            var seat = V(sign * seatX, Lift(seatZ), seatZ);
            var pos = V(sign * seatX, baseY + CutH * 0.5f, seatZ + CutZOff);
            var toCam = new Vector3(eye.x - pos.x, 0, eye.z - pos.z).normalized;
            var toward = end ? Vector3.back : Vector3.Slerp(Vector3.back, toCam, TurnToPresident);
            Chair(root, seat, toward, chairMat);

            // 机の縁の半幅（既定の縁の線。席の位置と同じ傾き）。付属物はこの縁の内側に置く
            float hw = deskW / 2f + Fan * (seatZ - DeskZ0) / DeskLen;
            float cardZ = end ? endCardZ : seatZ;
            float top = deskH + 0.003f + Lift(cardZ);
            if (!end)
            {
                Surf(root, "papers", V(sign * (hw - 0.40f), top + 0.012f, seatZ + 0.02f), V(0.20, 0.024, 0.28), texCeil, false).transform.rotation = Quaternion.Euler(0f, sign * 8f, 0f);
                Surf(root, "folder", V(sign * (hw - 0.38f), top + 0.032f, seatZ + 0.01f), V(0.20, 0.016, 0.28), texCard, false).transform.rotation = Quaternion.Euler(0f, sign * -5f, 0f);
                Cylinder(root, "cup", V(sign * (hw - 0.12f), top + 0.04f, seatZ + 0.20f), 0.04, 0.07, Mat(texLight, Vector2.one));
            }

            string name = names[i];
            if (name == null) continue;
            // 名前のある席だけ名札を出す（字の無い札を並べない）。人の板は置く。
            // 名札は 3D の机の札をやめ、2D の札を本人の板の真下に置く（SeatCardRects）。机の内側の札は遠近で奥の隣の人へずれ、6 席とも名前を取り違えた（20261208-a2443c5c の k1）
            if (labels == null || !string.IsNullOrEmpty(labels[i])) room.Cards.Add(name);

            var front = Prim(PrimitiveType.Quad, "person-" + name, root, pos, V(CutW, CutH, 1), UnlitCutout(room, fronts[i]));
            FaceTo(front, toward);
            var rear = Prim(PrimitiveType.Quad, "person-" + name + "-back", root, pos - toward * BackOffset, V(CutW, CutH, 1), Cutout(room, backs[i], Hex("#D8D2C2")));
            FaceTo(rear, toward);
            room.Boards.Add((name, front.transform, fronts[i], seatZ));
        }

        // 窓の外: 窓の中心の方向に、奥から空・遠いビル・近いビル（板は 5m ずつ離す）。ビルは明るい窓と暗い窓の模様
        var outside = new GameObject("Outside").transform;
        outside.SetParent(root, false);
        var dirH = new Vector3(WinX - eye.x, 0, (WinZ0 + WinZ1) / 2f - eye.z).normalized;
        var side = new Vector3(-dirH.z, 0, dirH.x);
        Panel(outside, OnLayer(eye, dirH, side, 60, 0, -2), dirH, 140, 16, Unlit(Hex("#F2C58A")));
        Panel(outside, OnLayer(eye, dirH, side, 60, 0, 18), dirH, 140, 24, Unlit(Hex("#C98A6E")));
        var farMat = UnlitTex(Keep(room, BuildingTex(Hex("#8F849C"), Hex("#F6DC96"), 31)));
        var nearMat = UnlitTex(Keep(room, BuildingTex(Hex("#625878"), Hex("#F8D27A"), 32)));
        float[] farS = { -9f, -3.5f, 2f, 7.5f };
        float[] farW = { 5f, 4f, 5f, 4.5f };
        float[] farH = { 12f, 15f, 10f, 13f };
        for (int k = 0; k < farS.Length; k++)
            Panel(outside, OnLayer(eye, dirH, side, 55, farS[k], farH[k] / 2f), dirH, farW[k], farH[k], farMat);
        float[] nearS = { -11f, -5f, 0.5f, 6f, 11f };
        float[] nearW = { 4f, 5f, 3.5f, 4.5f, 4f };
        float[] nearH = { 9f, 7f, 11f, 8f, 10f };
        for (int k = 0; k < nearS.Length; k++)
            Panel(outside, OnLayer(eye, dirH, side, 50, nearS[k], nearH[k] / 2f), dirH, nearW[k], nearH[k], nearMat);
        foreach (var r in outside.GetComponentsInChildren<Renderer>()) r.shadowCastingMode = ShadowCastingMode.Off;

        // 太陽の向きは光の進む向き（同 patch と同じ書き方）
        var sunGo = new GameObject("Sun");
        sunGo.transform.SetParent(root, false);
        var sun = sunGo.AddComponent<Light>();
        sun.type = LightType.Directional;
        sun.color = pal.Light;
        sun.intensity = 1.0f;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.6f;
        sunGo.transform.rotation = Quaternion.LookRotation(new Vector3(-0.6f, -0.5f, 0.4f));
    }

    static void SetLayer(MeetingRoom room, int layer)
    {
        foreach (var t in room.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        foreach (var l in room.Root.GetComponentsInChildren<Light>(true)) l.cullingMask = 1 << layer;
        room.Camera.cullingMask = 1 << layer;
    }

    static Texture2D Need(Func<string, Texture2D> load, string name)
    {
        var t = load(name);
        if (t == null) throw new InvalidOperationException("絵が無い: " + name);
        return t;
    }

    // 札の地は無いことがある（Resources に無いと load が例外を投げる）。無いときは null
    static Texture2D TryLoad(Func<string, Texture2D> load, string name)
    {
        try
        {
            return load(name);
        }
        catch (InvalidOperationException)
        {
            return null;
        }
    }

    static Texture2D Keep(MeetingRoom room, Texture2D t)
    {
        room.Textures.Add(t);
        return t;
    }

    // 裏の板: 元の PaintCutout の silhouette は、縁を含む不透明な画素が白の不透明、それ以外が白の透明。切り絵のアルファ（0 か 255）と同じ
    static Texture2D Silhouette(MeetingRoom room, Texture2D front)
    {
        var src = front.GetPixels32();
        var px = new Color32[src.Length];
        for (int k = 0; k < src.Length; k++) px[k] = new Color32(255, 255, 255, src[k].a);
        var t = new Texture2D(front.width, front.height, TextureFormat.RGBA32, true);
        t.SetPixels32(px);
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        t.Apply(true);
        return Keep(room, t);
    }

    // 材質（HqRoomBuilder の共有を使い、光沢 0）。模様の繰り返しは面の寸法を 1m 単位で割った値で、呼び出し側が tile として渡す
    static Material Mat(Texture2D t, Vector2 tiling)
    {
        return HqRoomBuilder.Std(t, 0f, tiling, true);
    }

    static Material Unlit(Color c)
    {
        return HqRoomBuilder.Unlit(c);
    }

    static Material UnlitTex(Texture2D t)
    {
        return HqRoomBuilder.UnlitTex(t);
    }

    // 人の板の表: 照明を受けず原画の色で出す（D-3a の人の板の出し方）。Unlit/Transparent は実行版に常時同梱する（Assets/Editor/EnsureRoomShaders.cs）
    static Material UnlitCutout(MeetingRoom room, Texture2D t)
    {
        var shader = Shader.Find("Unlit/Transparent");
        if (shader == null) throw new InvalidOperationException("シェーダーが無い・対応しない: Unlit/Transparent");
        var m = new Material(shader);
        m.mainTexture = t;
        room.Share.Requests++;
        room.Share.Made++;
        room.Share.Owned.Add(m);
        return m;
    }

    // 切り絵の材質（縁の白つきの絵をアルファで抜く Standard）。元の Cutout と同じ設定
    static Material Cutout(MeetingRoom room, Texture2D t, Color tint)
    {
        // 根拠: Standard の _ALPHATEST_ON は実行時に立てても WebGL のビルドに変種が残らず、人の周りが黒い長方形になった（ビルド 359）。
        // Standard と同じ照明で、切り抜きをキーワード無しで行う自前のシェーダー（Resources/Room3D/RoomCutout.shader）を使う。
        // 読めない・対応しないときは、実行版では Standard に落とさず投げる（呼び出し側が今の PNG に戻る）。Standard に落ちると黒い長方形が戻るため。Editor だけ Standard を許す
        var shader = Resources.Load<Shader>("Room3D/RoomCutout");
        if (shader != null && !shader.isSupported) shader = null;
        if (shader == null && Application.isEditor) shader = Shader.Find("Standard");
        if (shader == null) throw new InvalidOperationException("シェーダーが無い・対応しない: Room3D/RoomCutout");
        LastCutoutShader = shader.name;
        var m = new Material(shader);
        m.color = tint;
        m.SetFloat("_Glossiness", 0f);
        m.mainTexture = t;
        m.SetFloat("_Mode", 1f);
        m.EnableKeyword("_ALPHATEST_ON");
        m.DisableKeyword("_ALPHABLEND_ON");
        m.DisableKeyword("_ALPHAPREMULTIPLY_ON");
        m.SetFloat("_Cutoff", 0.5f);
        m.SetOverrideTag("RenderType", "TransparentCutout");
        m.renderQueue = 2450;
        room.Share.Requests++;
        room.Share.Made++;
        room.Share.Owned.Add(m);
        return m;
    }

    // 面の模様は 1m 単位（元の Surf の tileM = 1）。flat は水平の面（x と z で割る）。繰り返しは複製メッシュの UV に入れる（HqRoomBuilder.Box と同じ）
    static GameObject Surf(Transform parent, string name, Vector3 pos, Vector3 size, Texture2D t, bool flat)
    {
        Vector2 uv = flat ? new Vector2(size.x, size.z) : new Vector2(Mathf.Max(size.x, size.z), size.y);
        return HqRoomBuilder.Prim(PrimitiveType.Cube, name, parent, pos, size, Mat(t, uv), uv);
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material m)
    {
        return HqRoomBuilder.Prim(type, name, parent, pos, scale, m, Vector2.one);
    }

    static GameObject Cylinder(Transform parent, string name, Vector3 c, double radius, double height, Material m)
    {
        return Prim(PrimitiveType.Cylinder, name, parent, c, V(2 * radius, height / 2, 2 * radius), m);
    }

    static void Beam(Transform parent, Vector3 a, Vector3 b, double thick, Material m)
    {
        Beam(parent, a, b, thick, m, Vector2.one);
    }

    static void Beam(Transform parent, Vector3 a, Vector3 b, double thick, Material m, Vector2 tile)
    {
        Vector3 d = b - a;
        float len = d.magnitude;
        var go = HqRoomBuilder.Prim(PrimitiveType.Cube, "beam", parent, (a + b) * 0.5f, new Vector3((float)thick, len, (float)thick), m, tile);
        go.transform.rotation = Quaternion.FromToRotation(Vector3.up, d / len);
    }

    // Quad の表の向きは組み込みメッシュの法線で決める。toward は表が向く先（見る側）
    static void FaceTo(GameObject quad, Vector3 toward)
    {
        Vector3 n = quad.GetComponent<MeshFilter>().sharedMesh.normals[0];
        float s = n.z < 0f ? -1f : 1f;
        quad.transform.rotation = Quaternion.LookRotation(toward * s);
    }

    static void Panel(Transform parent, Vector3 center, Vector3 facing, float w, float h, Material m)
    {
        var go = Prim(PrimitiveType.Quad, "panel", parent, center, new Vector3(w, h, 1f), m);
        FaceTo(go, -facing);
    }

    // 窓の中心の方向の板の位置。d は窓の中心から奥行きの方向（カメラから）、s は左右（窓の中心の線から）
    static Vector3 OnLayer(Vector3 eye, Vector3 dirH, Vector3 side, float d, float s, float y)
    {
        return new Vector3(eye.x + dirH.x * d + side.x * s, y, eye.z + dirH.z * d + side.z * s);
    }

    // 席の位置（m）。机の奥の狭まり（Fan）に沿い、奥の席はさらに内へ寄る（Spread）
    static float SeatXOf(float seatZ)
    {
        return SeatX + Fan * (seatZ - DeskZ0) / DeskLen + Spread * (seatZ - SeatZ[0]) / (SeatZ[2] - SeatZ[0]);
    }

    // 床の傾き: 床の折れ目（DeskZ0・部屋の定数）より奥は Rise の勾配。床に置くものはこの高さだけ持ち上げる
    static float Lift(float z)
    {
        return z > DeskZ0 ? Rise * (z - DeskZ0) : 0f;
    }

    // 席の位置（左の手前→奥、右の手前→奥、端）。左右は固定する側から数える。Sign は左 −1・右 +1・端 0
    static (float Sign, float Z)[] SeatSlots(SeatLayout layout)
    {
        var list = new List<(float Sign, float Z)>();
        for (int k = 0; k < layout.Left; k++) list.Add((-1f, RowZ(layout, layout.Left, k)));
        for (int k = 0; k < layout.Right; k++) list.Add((1f, RowZ(layout, layout.Right, k)));
        if (layout.End) list.Add((0f, EndSeatZOf(layout)));
        return list.ToArray();
    }

    // 手前から k 番目の席の奥行き。奥固定は奥の行から、手前固定は手前の行から数える
    static float RowZ(SeatLayout layout, int count, int k)
    {
        return layout.Anchor == SeatAnchor.Back ? SeatZ[SeatZ.Length - count + k] : SeatZ[k];
    }

    // 机の奥の端。奥固定は DeskZ1（今の 6.0）。手前固定は、いちばん奥の席から今と同じ余白（今の 5.8 と 6.0 の差）
    static float DeskFarZ(SeatLayout layout)
    {
        if (layout.Anchor == SeatAnchor.Back) return DeskZ1;
        int rows = Math.Max(layout.Left, layout.Right);
        return SeatZ[rows - 1] + (DeskZ1 - SeatZ[SeatZ.Length - 1]);
    }

    // 端の席と札の奥行き。今の値（6.25・5.85）は机の奥の端からの差なので、手前固定では机の奥の端に従う
    static float EndSeatZOf(SeatLayout layout)
    {
        return layout.Anchor == SeatAnchor.Back ? EndSeatZ : DeskFarZ(layout) + (EndSeatZ - DeskZ1);
    }

    static float EndCardZOf(SeatLayout layout)
    {
        return layout.Anchor == SeatAnchor.Back ? EndCardZ : DeskFarZ(layout) + (EndCardZ - DeskZ1);
    }

    // 机の手前の端: いちばん手前の席から DeskNearMargin 手前（席が端の 1 つだけなら、その端の席から）
    static float DeskNearZ(SeatLayout layout)
    {
        float nearest = float.MaxValue;
        foreach (var slot in SeatSlots(layout)) nearest = Mathf.Min(nearest, slot.Z);
        return nearest - DeskNearMargin;
    }

    // 机の 1 枚。縁の線は既定の寸法（DeskZ0 の幅 1.6 から DeskZ1 へ Fan だけ狭まる）のまま、inset だけ内へ寄せる。手前は nearZ、奥は farZ（いずれも inset ぶん内へ）まで切る
    static void DeskPiece(MeetingRoom room, Transform root, string name, float y0, float y1, float inset, Texture2D t, float nearZ, float farZ)
    {
        float lineZ0 = DeskZ0 + inset, lineZ1 = DeskZ1 - inset, far = farZ - inset, near = nearZ + inset;
        float halfAtNear = DeskW / 2f - inset + Fan * ((near - lineZ0) / (lineZ1 - lineZ0));
        float fanCut = Fan * ((far - near) / (lineZ1 - lineZ0));
        Trapezoid(room, root, name, y0, y1, near, far, halfAtNear, fanCut, t);
    }

    // 席ごとの板の投影（960×540・左上原点）。板の 4 隅を部屋のカメラで投影した外接矩形。カメラの縦の画角と縦横比から求めるので、描く大きさに依らない
    public static (string Name, Rect Spot)[] SeatRects(MeetingRoom room)
    {
        var list = new List<(string Name, Rect Spot)>();
        foreach (var board in room.Boards) list.Add((board.Name, BoardRect(room.Camera, board.Quad)));
        return list.ToArray();
    }

    // 席ごとの当たり判定（PersonSpots と同じ定義）: 板の不透明な画素のうち、席の奥行きでの天板の線より上にあるものの外接矩形。下端は天板の線（960×540・左上原点）
    public static (string Name, Rect Spot)[] SeatHitRects(MeetingRoom room)
    {
        var list = new List<(string Name, Rect Spot)>();
        foreach (var board in room.Boards) list.Add((board.Name, HitRect(room.Camera, board.Quad, board.Front, board.SeatZ)));
        return list.ToArray();
    }

    // 席ごとの札の投影（960×540・左上原点）。札の地が無い席は含まない
    public static (string Name, Rect Spot)[] SeatCardRects(MeetingRoom room)
    {
        var list = new List<(string Name, Rect Spot)>();
        foreach (var name in room.Cards)
        {
            var board = room.Boards.Find(b => b.Name == name);
            if (board.Quad == null) continue;
            // 札は本人の当たり判定（体の不透明な画素・下端は天板の線）の中心 x に置き、天板の線をまたがせる。大きさは体の高さに比例（今までの机の札の投影と同じ比）。
            // 机の上へ下げる案は手前と奥の人の間に挟まって取り違えが増え、頭の上の案は札が浮いて進行の札や上の帯に重なった（12/09 の撮影の比べ）
            var hit = HitRect(room.Camera, board.Quad, board.Front, board.SeatZ);
            float w = hit.height * TagWidthRatio, h = hit.height * TagHeightRatio;
            list.Add((name, new Rect(hit.center.x - w / 2f, hit.yMax - h / 2f, w, h)));
        }
        return list.ToArray();
    }

    // 名札の幅と高さの、体の高さに対する比（手前の席の机の札は体 122px に 62×25px だった）
    const float TagWidthRatio = 0.5f;
    const float TagHeightRatio = 0.2f;

    static Rect BoardRect(Camera cam, Transform quad)
    {
        float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue, maxY = float.MinValue;
        for (int k = 0; k < 4; k++)
        {
            var s = ToScreen960(cam, tanHalf, quad.TransformPoint(new Vector3((k & 1) == 0 ? -0.5f : 0.5f, (k & 2) == 0 ? -0.5f : 0.5f, 0f)));
            minX = Mathf.Min(minX, s.x);
            maxX = Mathf.Max(maxX, s.x);
            minY = Mathf.Min(minY, s.y);
            maxY = Mathf.Max(maxY, s.y);
        }
        return Rect.MinMaxRect(minX, minY, maxX, maxY);
    }

    // 板の不透明な画素（テクスチャの座標 y は下から）を投影し、天板の線（席の奥行きでの天板の高さ・床の傾きを含む）より上のものの外接矩形
    static Rect HitRect(Camera cam, Transform quad, Texture2D front, float seatZ)
    {
        float tanHalf = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
        float lineY = ToScreen960(cam, tanHalf, new Vector3(0f, DeskHt + 0.003f + Lift(seatZ), seatZ)).y;
        var px = front.GetPixels32();
        int w = front.width, h = front.height;
        float minX = float.MaxValue, minY = float.MaxValue, maxX = float.MinValue;
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                if (px[y * w + x].a == 0) continue;
                var s = ToScreen960(cam, tanHalf, quad.TransformPoint(new Vector3((x + 0.5f) / w - 0.5f, (y + 0.5f) / h - 0.5f, 0f)));
                if (s.y > lineY) continue;
                minX = Mathf.Min(minX, s.x);
                maxX = Mathf.Max(maxX, s.x);
                minY = Mathf.Min(minY, s.y);
            }
        }
        // 不透明な画素が無い板（空の絵）は、面積 0 の矩形（minX が MaxValue のままでは裏返った矩形になる）
        if (minX > maxX) return new Rect(0f, lineY, 0f, 0f);
        return Rect.MinMaxRect(minX, minY, maxX, lineY);
    }

    // カメラの縦の画角と縦横比で、ワールドの点を 960×540（左上原点）へ写す
    static Vector2 ToScreen960(Camera cam, float tanHalf, Vector3 world)
    {
        var p = cam.transform.InverseTransformPoint(world);
        float nx = p.x / (p.z * tanHalf * cam.aspect);
        float ny = p.y / (p.z * tanHalf);
        return new Vector2((nx + 1f) * 0.5f * 960f, (1f - ny) * 0.5f * 540f);
    }

    // 椅子は座面中心を原点に、前（社長側）を -z として作ってから向きを回す。座って見せる形（背が高く、板の両脇に肘掛け）
    static void Chair(Transform parent, Vector3 seat, Vector3 toward, Material m)
    {
        var q = Quaternion.LookRotation(-toward);
        Vector3 At(Vector3 l) { return seat + q * l; }
        Prim(PrimitiveType.Cube, "chair-seat", parent, At(new Vector3(0, 0.425f, 0)), new Vector3(0.46f, 0.05f, 0.46f), m).transform.rotation = q;
        Prim(PrimitiveType.Cube, "chair-back", parent, At(new Vector3(0, 0.72f, 0.21f)), new Vector3(0.50f, 0.50f, 0.05f), m).transform.rotation = q;
        foreach (float sx in new[] { -0.27f, 0.27f })
        {
            Prim(PrimitiveType.Cube, "chair-arm", parent, At(new Vector3(sx, 0.64f, -0.02f)), new Vector3(0.05f, 0.04f, 0.40f), m).transform.rotation = q;
            Prim(PrimitiveType.Cube, "chair-arm-post", parent, At(new Vector3(sx, 0.54f, -0.14f)), new Vector3(0.04f, 0.20f, 0.04f), m).transform.rotation = q;
        }
        Prim(PrimitiveType.Cube, "chair-pole", parent, At(new Vector3(0, 0.25f, 0)), new Vector3(0.05f, 0.30f, 0.05f), m).transform.rotation = q;
        for (int k = 0; k < 5; k++)
        {
            double th = k * 72 * Math.PI / 180.0;
            Beam(parent, At(new Vector3(0, 0.08f, 0)), At(new Vector3(0.22f * (float)Math.Cos(th), 0.02f, 0.22f * (float)Math.Sin(th))), 0.035, m);
        }
    }

    // 台形の柱（手前の幅 halfNear・奥は fan だけ広い。奥の端は z1）。面ごとに頂点を分け、模様は 1m 単位。高さは床の傾き Lift を足す
    static void Trapezoid(MeetingRoom room, Transform parent, string name, float y0, float y1, float z0, float z1, float halfNear, float fan, Texture2D t)
    {
        float Y(float y, float z) { return y + Lift(z); }
        float Hw(float z) { return halfNear + fan * (z - z0) / (z1 - z0); }
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, bool flip)
        {
            int k = v.Count;
            v.Add(a); v.Add(b); v.Add(c); v.Add(d);
            foreach (var p in new[] { a, b, c, d })
                uv.Add(Mathf.Abs(Vector3.Cross(b - a, d - a).y) > 0.5f * Vector3.Cross(b - a, d - a).magnitude ? new Vector2(p.x, p.z) : new Vector2(p.x + p.z, p.y));
            if (flip) tri.AddRange(new[] { k, k + 2, k + 1, k, k + 3, k + 2 });
            else tri.AddRange(new[] { k, k + 1, k + 2, k, k + 2, k + 3 });
        }
        var a0 = V(-Hw(z0), Y(y1, z0), z0); var a1 = V(Hw(z0), Y(y1, z0), z0); var a2 = V(Hw(z1), Y(y1, z1), z1); var a3 = V(-Hw(z1), Y(y1, z1), z1);
        var b0 = V(-Hw(z0), Y(y0, z0), z0); var b1 = V(Hw(z0), Y(y0, z0), z0); var b2 = V(Hw(z1), Y(y0, z1), z1); var b3 = V(-Hw(z1), Y(y0, z1), z1);
        Quad(a0, a3, a2, a1, false);
        Quad(b0, b1, b2, b3, false);
        Quad(b0, a0, a1, b1, false);
        Quad(b1, a1, a2, b2, false);
        Quad(b2, a2, a3, b3, false);
        Quad(b3, a3, a0, b0, false);
        var mesh = new Mesh();
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateNormals();
        // 部屋が作ったメッシュ。Release で消す（Share.Owned）。RoomRough も部屋のメッシュとして頂点色を直接入れる
        room.Share.Owned.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = Mat(t, Vector2.one);
    }

    static void Decorate(MeetingRoom room, Transform root, Texture2D texDark, Texture2D texLight, Texture2D texCeil, Texture2D texDesk, Texture2D texFelt)
    {
        var texWood = Keep(room, GrainTex(Hex("#A07A4E"), 9));
        var texMold = Keep(room, PaperTex(Hex("#D8CAA8"), 10));
        var texSeal = Keep(room, PaperTex(Hex("#9E2A2B"), 11));
        var texLeaf = Keep(room, PaperTex(Hex("#4F7D4C"), 12));
        var texPot = Keep(room, PaperTex(Hex("#B5653F"), 13));
        var texBooks = new[]
        {
            Keep(room, PaperTex(Hex("#8E2F2B"), 14)), Keep(room, PaperTex(Hex("#2F4A6E"), 15)),
            Keep(room, PaperTex(Hex("#C9A34A"), 16)), Keep(room, PaperTex(Hex("#3E6E5E"), 17)),
        };

        Surf(root, "name-plate", V(0, 2.9, BackZ - 0.03), V(2.0, 0.3, 0.06), texWood, false);
        Surf(root, "name-plate-band", V(0, 2.9, BackZ - 0.065), V(1.5, 0.11, 0.01), texDark, false);
        var hub = V(1.6, 2.9, BackZ - 0.05);
        Cylinder(root, "clock-rim", V(1.6, 2.9, BackZ - 0.015), 0.2, 0.03, Mat(texDark, Vector2.one)).transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        Cylinder(root, "clock-face", V(1.6, 2.9, BackZ - 0.035), 0.175, 0.02, Mat(texCeil, Vector2.one)).transform.rotation = Quaternion.Euler(90f, 0f, 0f);
        Beam(root, hub, hub + V(-0.078, 0.045, 0), 0.02, Mat(texDark, Vector2.one));
        Beam(root, hub, hub + V(0.121, 0.07, 0), 0.02, Mat(texDark, Vector2.one));
        Prim(PrimitiveType.Sphere, "clock-pin", root, hub, V(0.03, 0.03, 0.03), Mat(texDark, Vector2.one));

        // 額は頭より上・腰より上（人の板の頭は y 1.23m）
        Frame(root, 1.6f, texDesk, texLight, texFelt, false);
        Frame(root, 3.8f, texDesk, texLight, texSeal, true);

        // 観葉植物は手前の人の板より奥（z 5.0）。床の傾きの分だけ持ち上げる
        const float plantX = -2.65f, plantZ = 5.0f;
        float lift = Lift(plantZ);
        Cylinder(root, "plant-pot", V(plantX, 0.18 + lift, plantZ), 0.16, 0.36, Mat(texPot, Vector2.one));
        Beam(root, V(plantX, 0.36 + lift, plantZ), V(plantX, 1.0 + lift, plantZ), 0.03, Mat(texDesk, Vector2.one));
        var leafMat = Mat(texLeaf, Vector2.one);
        // 葉の玉: x のずれ・高さ・z のずれ・半径
        float[,] leaves =
        {
            { 0.00f, 1.02f, 0.00f, 0.17f }, { -0.13f, 1.20f, 0.04f, 0.16f }, { 0.12f, 1.28f, -0.03f, 0.17f },
            { -0.06f, 1.42f, 0.08f, 0.15f }, { 0.09f, 1.50f, 0.06f, 0.14f }, { -0.14f, 0.92f, -0.05f, 0.14f },
            { 0.15f, 0.95f, 0.07f, 0.14f }, { 0.00f, 1.66f, 0.00f, 0.12f }, { -0.08f, 1.30f, -0.12f, 0.13f },
            { 0.07f, 1.12f, -0.13f, 0.13f },
        };
        for (int k = 0; k < leaves.GetLength(0); k++)
        {
            float r = leaves[k, 3];
            Prim(PrimitiveType.Sphere, "plant-leaf", root, V(plantX + leaves[k, 0], leaves[k, 1] + lift, plantZ + leaves[k, 2]), V(2 * r, 2 * r, 2 * r), leafMat);
        }

        // 本棚（窓の手前側・z 1.1〜2.1）: 床に立てて壁へ付ける。脇の板は床まで・背板は壁・下は戸棚
        const float shelfZ0 = 1.1f, shelfZ1 = 2.1f;
        float[] shelfY = { 1.0f, 1.5f, 2.05f };
        Surf(root, "shelf-end", V(2.8, 1.05, shelfZ0 + 0.015), V(0.4, 2.1, 0.03), texDesk, false);
        Surf(root, "shelf-end", V(2.8, 1.05, shelfZ1 - 0.015), V(0.4, 2.1, 0.03), texDesk, false);
        Surf(root, "shelf-back", V(2.985, 1.05, (shelfZ0 + shelfZ1) / 2f), V(0.03, 2.1, shelfZ1 - shelfZ0), texDesk, false);
        Surf(root, "shelf-cabinet", V(2.8, 0.5, (shelfZ0 + shelfZ1) / 2f), V(0.4, 1.0, shelfZ1 - shelfZ0 - 0.06f), texDesk, false);
        Surf(root, "shelf-top", V(2.8, 2.115, (shelfZ0 + shelfZ1) / 2f), V(0.4, 0.03, shelfZ1 - shelfZ0), texDesk, true);
        foreach (float py in shelfY)
            Surf(root, "shelf-plank", V(2.8, py, (shelfZ0 + shelfZ1) / 2f), V(0.4, 0.03, shelfZ1 - shelfZ0), texDesk, true);
        // 本の背と書類（上向きの束）を 2 段に並べる。乱数は固定
        var rnd = new System.Random(18);
        for (int level = 0; level < 2; level++)
        {
            float baseY = shelfY[level] + 0.015f;
            float z = shelfZ0 + 0.03f;
            while (z < shelfZ1 - 0.05f)
            {
                if (rnd.NextDouble() < 0.12)
                {
                    Surf(root, "folder", V(2.85, baseY + 0.15, z + 0.025), V(0.22, 0.3, 0.05), texLight, false);
                    z += 0.06f;
                }
                else
                {
                    float w = 0.03f + (float)rnd.NextDouble() * 0.02f;
                    float h = 0.2f + (float)rnd.NextDouble() * 0.1f;
                    Surf(root, "book", V(2.85, baseY + h / 2, z + w / 2), V(0.22, h, w), texBooks[rnd.Next(texBooks.Length)], false);
                    z += w + 0.004f;
                }
            }
        }

        // 回り縁。画面の上端は奥の壁で y 約 4.39 なので、この帯は画面に出ない
        Surf(root, "molding-back", V(0, RoomHt - 0.06, BackZ - 0.03), V(RoomW, 0.12, 0.06), texMold, false);
        Surf(root, "molding-left", V(-2.97, RoomHt - 0.06, (FrontZ + BackZ) / 2f), V(0.06, 0.12, BackZ - FrontZ), texMold, false);
        Surf(root, "molding-right", V(2.97, RoomHt - 0.06, (FrontZ + BackZ) / 2f), V(0.06, 0.12, BackZ - FrontZ), texMold, false);
    }

    // 額: 木の枠（奥行き 4cm）に紙を入れる。1 枚は紙の下に緑の丘、もう 1 枚は右下に赤い印（賞状）
    static void Frame(Transform root, float zc, Texture2D wood, Texture2D paper, Texture2D accent, bool seal)
    {
        Surf(root, "frame", V(-2.98, 2.2, zc), V(0.04, 0.46, 0.6), wood, false);
        Surf(root, "frame-paper", V(-2.95, 2.2, zc), V(0.02, 0.38, 0.5), paper, false);
        if (seal)
            Cylinder(root, "frame-seal", V(-2.93, 2.12, zc + 0.12), 0.05, 0.01, Mat(accent, Vector2.one)).transform.rotation = Quaternion.Euler(0f, 0f, 90f);
        else
            Surf(root, "frame-hill", V(-2.93, 2.09, zc), V(0.01, 0.1, 0.44), accent, false);
    }

    // 窓のあるビル（窓の外の景色用）。明るい窓と暗い窓を決まった乱数で並べる
    static Texture2D BuildingTex(Color wall, Color lit, int seed)
    {
        const int W = 64, H = 128;
        var rnd = new System.Random(seed);
        var px = new Color[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = wall;
        var dark = Color.Lerp(wall, Color.black, 0.35f);
        for (int row = 0; row < 15; row++)
            for (int col = 0; col < 6; col++)
            {
                var c = rnd.NextDouble() < 0.5 ? lit : dark;
                for (int y = 0; y < 5; y++)
                    for (int x = 0; x < 6; x++)
                        px[(row * 8 + 6 + y) * W + col * 10 + 4 + x] = c;
            }
        var t = new Texture2D(W, H, TextureFormat.RGB24, true);
        t.SetPixels(px);
        t.wrapMode = TextureWrapMode.Clamp;
        t.filterMode = FilterMode.Bilinear;
        t.Apply(true);
        return t;
    }

    // 木の板: 横の筋（8 画素ごとに明るさ ±6%）
    static Texture2D GrainTex(Color c, int seed)
    {
        const int N = 256;
        var rnd = new System.Random(seed);
        var band = new float[N / 8];
        for (int i = 0; i < band.Length; i++)
            band[i] = 1f + (float)(rnd.NextDouble() * 2 - 1) * 0.06f;
        var f = new float[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                f[y * N + x] = band[y / 8];
        return Paint(N, c, f);
    }

    // 紙の模様: 画用紙（地の色に細かいむら ±4%・細い繊維の線 ±3%）
    static Texture2D PaperTex(Color c, int seed)
    {
        const int N = 256;
        var rnd = new System.Random(seed);
        var f = new float[N * N];
        for (int i = 0; i < f.Length; i++)
            f[i] = 1f + (float)(rnd.NextDouble() * 2 - 1) * 0.04f;
        for (int k = 0; k < 160; k++)
        {
            int x0 = rnd.Next(N), y0 = rnd.Next(N);
            double ang = rnd.NextDouble() * Math.PI;
            int len = 6 + rnd.Next(9);
            float g = rnd.Next(2) == 0 ? 1.03f : 0.97f;
            for (int t = 0; t < len; t++)
            {
                int x = (x0 + (int)Math.Round(Math.Cos(ang) * t)) & (N - 1);
                int y = (y0 + (int)Math.Round(Math.Sin(ang) * t)) & (N - 1);
                f[y * N + x] *= g;
            }
        }
        return Paint(N, c, f);
    }

    // 段ボール: 幅 6px の縦じま（じまごとに明るさ ±6%）
    static Texture2D CardTex(Color c, int seed)
    {
        const int N = 256;
        var rnd = new System.Random(seed);
        var band = new float[N / 6 + 1];
        for (int i = 0; i < band.Length; i++)
            band[i] = 1f + (float)(rnd.NextDouble() * 2 - 1) * 0.06f;
        var f = new float[N * N];
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
                f[y * N + x] = band[x / 6];
        return Paint(N, c, f);
    }

    // フェルト: 粗いむら ±7%（8 マスの粗い波に 32 マスの細かい波を少し足す・縁がつながる）。最小と最大を ±1 に合わせてから 7% を掛ける
    static Texture2D FeltTex(Color c, int seed)
    {
        const int N = 256;
        var rnd = new System.Random(seed);
        var coarse = Grid(rnd, 8);
        var fine = Grid(rnd, 32);
        var v = new float[N * N];
        float lo = float.MaxValue, hi = float.MinValue;
        for (int y = 0; y < N; y++)
            for (int x = 0; x < N; x++)
            {
                float s = 0.7f * Sample(coarse, 8, x, y, N) + 0.3f * Sample(fine, 32, x, y, N);
                v[y * N + x] = s;
                lo = Mathf.Min(lo, s);
                hi = Mathf.Max(hi, s);
            }
        var f = new float[N * N];
        for (int i = 0; i < f.Length; i++)
            f[i] = 1f + 0.07f * (2f * (v[i] - lo) / (hi - lo) - 1f);
        return Paint(N, c, f);
    }

    static float[] Grid(System.Random rnd, int cells)
    {
        var g = new float[cells * cells];
        for (int i = 0; i < g.Length; i++)
            g[i] = (float)(rnd.NextDouble() * 2 - 1);
        return g;
    }

    static float Sample(float[] g, int cells, int x, int y, int n)
    {
        float gx = (float)x / n * cells, gy = (float)y / n * cells;
        int x0 = (int)Math.Floor(gx), y0 = (int)Math.Floor(gy);
        float tx = Smooth(gx - x0), ty = Smooth(gy - y0);
        int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells;
        x0 %= cells;
        y0 %= cells;
        float a = g[y0 * cells + x0], b = g[y0 * cells + x1], c = g[y1 * cells + x0], d = g[y1 * cells + x1];
        return Mathf.Lerp(Mathf.Lerp(a, b, tx), Mathf.Lerp(c, d, tx), ty);
    }

    static float Smooth(float t)
    {
        return t * t * (3f - 2f * t);
    }

    static Texture2D Paint(int n, Color c, float[] f)
    {
        var px = new Color[n * n];
        for (int i = 0; i < px.Length; i++)
            px[i] = new Color(c.r * f[i], c.g * f[i], c.b * f[i], 1f);
        var t = new Texture2D(n, n, TextureFormat.RGB24, true);
        t.SetPixels(px);
        t.wrapMode = TextureWrapMode.Repeat;
        t.filterMode = FilterMode.Bilinear;
        t.anisoLevel = 4;
        t.Apply(true);
        return t;
    }

    static Vector3 V(double x, double y, double z)
    {
        return new Vector3((float)x, (float)y, (float)z);
    }
}

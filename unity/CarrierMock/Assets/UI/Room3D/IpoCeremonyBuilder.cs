using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 上場の式典の会場（回るチッカー・床の机とブース・上場記念のスクリーン・上場の鐘の場）を実行中に組む。描かない（描くのは IpoCeremonyView）。
// 寸法・色・配置・カメラの正本は unity/CarrierMock/ArtSource/ipo-ceremony/parts.md（Astra が描いた手本）。
// 演出の流れはユーザーの草案（タスク 20261119-e767ea10 の k2）。人の板は会議室と同じ板（meeting-person-<鍵>）を立たせて置く。
public sealed class IpoHall
{
    public GameObject Root;
    public Camera Camera;
    public HqMaterialShare Share;
    // 帯の字の絵を横に流す材質（mainTextureOffset.x を時刻で進める）。外面と内面
    public Material TickerOuter;
    public Material TickerInner;
    // 鐘の吊り点（Z 軸の回りに揺らす）と、宙に浮く木槌の根（位置と向きを演出が動かす）
    public Transform BellPivot;
    public Transform Hammer;
    // 鐘を鳴らす人の板（1 枚を人ごとに貼り替える）
    public Transform BellPerson;
    public Material BellPersonMaterial;
    // 記念スクリーンの前に並ぶ人の板と花束（左から）
    public readonly List<Transform> PhotoPeople = new List<Transform>();
    public readonly List<Transform> Bouquets = new List<Transform>();
    // 人の板と花束（光ありの絵では隠し、RoomRough が ID の深度で重ねる）
    public readonly List<Renderer> Plates = new List<Renderer>();
    public readonly List<Texture> Textures = new List<Texture>();
}

public enum IpoShot { Ticker, Screen, Bell }

public static class IpoCeremonyBuilder
{
    // 根拠: 本社 31・経営会議 30・取締役会 29（BoardView.Room3DLayer）の次の空き
    public const int RoomLayer = 28;
    public const string PersonPrefix = "person-";
    public const string BouquetPrefix = "bouquet-";

    // 配置: 中心床が原点・+Z が奥。チッカーの環は -Z に、スクリーンと鐘は +Z に置き、チッカーの撮影は -Z を向く（後の 2 つの場が映らない・ユーザー 11/19）
    static readonly Vector3 RingCenter = new Vector3(0f, 0f, -6f);
    // 根拠: ユーザー 11/19 の実寸（外周 53,376mm・内周 46,848mm・帯の高さ 384mm）。半径は周÷2π
    const float OuterRadius = 53.376f / (2f * Mathf.PI);
    const float InnerRadius = 46.848f / (2f * Mathf.PI);
    const float BandTall = 0.384f;
    // 環の帯の中心の高さ（ガラスの円筒の上端）と、環の下を支える柱の数・太さ。根拠: 東証のマーケットセンターの写真 ref2/06〜11
    const float TickerY = 4.6f;
    const int Columns = 12;
    const float ColumnRadius = 0.24f;
    const float HallHalfX = 15f;
    const float HallHalfZ = 18f;
    const float HallTall = 9f;
    static readonly Vector3 ScreenCenter = new Vector3(-4f, 2.5f, 11f);
    // 鐘の場の大きさの根拠: ユーザーが渡した東証の打鐘の写真（jojo.jpg）。鐘は口径 40cm ほどで顔の高さに吊り、細いアーチの台は低い台座に立つ
    static readonly Vector3 PodiumCenter = new Vector3(3.6f, 0f, 11.0f);
    const float PodiumHeight = 0.3f;
    const float ArchHeight = 1.85f;
    const float ArchHalf = 0.22f;
    const float BellTall = 0.70f;
    // 鐘の回転体（parts.md の口径 0.78）を写真の口径 0.4 m に縮める
    const float BellScale = 0.55f;
    // 人の板の 1 画素の実寸と、立った人のあご（板の行 470）の高さ。HqRoomBuilder.MakePlate と同じ k、あごは身長 1.7m 前後の目安
    const float PlateMeter = 0.0011f;
    const float ChinY = 1.45f;
    // 根拠: ArtSource/make-person-art.py の CHIN_ROW（板のあごの行）
    const int ChinRow = 470;
    // 帯の円周に「祝上場 社名」の 1 枚（2048×128）を繰り返す数。外周 53.4 m ÷ 0.384 m の帯で字の縦横比がつぶれない数
    const int TickerWraps = 8;

    // 人の板の位置（立つ所の床の点）。記念撮影は 5 人を左から、鐘はアーチの右に並んで立つ（jojo.jpg）
    public static readonly Vector3 BellPersonSpot = new Vector3(4.22f, 0f, 10.75f);
    const float PhotoZ = 8.7f;
    const float PhotoGap = 0.62f;

    // 撮影ごとのカメラ（位置・注視点・垂直画角）。立った人の板の下端（腰）が画面の下に出ないように寄せた
    public static (Vector3 Eye, Vector3 Look, float Fov) PoseOf(IpoShot shot)
    {
        switch (shot)
        {
            case IpoShot.Ticker: return (new Vector3(-4.5f, 1.4f, 6.5f), new Vector3(-2.5f, 4.6f, -6f), 58f);
            case IpoShot.Screen: return (new Vector3(-4f, 1.95f, 3.8f), new Vector3(-4f, 2.25f, 11f), 27f);
            // 鐘の場は鐘と打つ人だけが入る画角 22°（タスク 20261116-c8e56420 の版 24 の確認・58597ec2）
            default: return (new Vector3(3.95f, 1.85f, 7.6f), new Vector3(3.95f, 1.85f, 11f), 22f);
        }
    }

    public static void Aim(Camera camera, IpoShot shot)
    {
        var (eye, look, fov) = PoseOf(shot);
        camera.transform.position = eye;
        camera.transform.rotation = Quaternion.LookRotation(look - eye, Vector3.up);
        camera.fieldOfView = fov;
    }

    // ticker・screen・backdrop・podium は CeremonyText の絵。plate は人の板の絵（meeting-person-<鍵>）を返す。photoKeys は記念撮影の 5 人の鍵（左から）
    public static IpoHall Build(Texture ticker, Texture screen, Texture backdrop, Texture podium, Texture booth, Func<string, Texture2D> plate, IReadOnlyList<string> photoKeys)
    {
        var hall = new IpoHall { Root = new GameObject("IpoHall") };
        var share = new HqMaterialShare();
        hall.Share = share;
        try
        {
            BuildInto(hall, ticker, screen, backdrop, podium, booth, plate, photoKeys);
            foreach (var t in hall.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RoomLayer;
            foreach (var l in hall.Root.GetComponentsInChildren<Light>(true)) l.cullingMask = 1 << RoomLayer;
            hall.Camera.cullingMask = 1 << RoomLayer;
        }
        catch
        {
            Release(hall);
            throw;
        }
        return hall;
    }

    public static void Release(IpoHall hall)
    {
        if (hall == null) return;
        if (hall.Root != null) hall.Root.SetActive(false);
        MeetingRoomBuilder.Kill(hall.Root);
        if (hall.Share != null) foreach (var owned in hall.Share.Owned) MeetingRoomBuilder.Kill(owned);
        foreach (var t in hall.Textures) MeetingRoomBuilder.Kill(t);
    }

    static void BuildInto(IpoHall hall, Texture ticker, Texture screen, Texture backdrop, Texture podium, Texture booth, Func<string, Texture2D> plate, IReadOnlyList<string> photoKeys)
    {
        var share = hall.Share;
        var root = hall.Root.transform;

        // 会場: 吹き抜け 30×9×36（チッカーの環の直径 17 m が収まる）・生成りの壁・梁
        var wall = Lit(share, "#d4c9ac");
        float hx = HallHalfX, hz = HallHalfZ, ht = HallTall;
        Box(share, root, "floor", new Vector3(0f, -0.05f, 0f), new Vector3(hx * 2f, 0.1f, hz * 2f), Lit(share, "#b7ab92"));
        Box(share, root, "ceiling", new Vector3(0f, ht + 0.05f, 0f), new Vector3(hx * 2f, 0.1f, hz * 2f), Lit(share, "#d5c6a8"));
        Box(share, root, "wall-back", new Vector3(0f, ht / 2f, hz + 0.1f), new Vector3(hx * 2f, ht, 0.2f), wall);
        Box(share, root, "wall-front", new Vector3(0f, ht / 2f, -hz - 0.1f), new Vector3(hx * 2f, ht, 0.2f), wall);
        Box(share, root, "wall-left", new Vector3(-hx - 0.1f, ht / 2f, 0f), new Vector3(0.2f, ht, hz * 2f), wall);
        Box(share, root, "wall-right", new Vector3(hx + 0.1f, ht / 2f, 0f), new Vector3(0.2f, ht, hz * 2f), wall);
        var beam = Lit(share, "#b4a58c");
        for (var z = -hz + 0.4f; z <= hz; z += 1.2f) Box(share, root, "beam", new Vector3(0f, ht - 0.1f, z), new Vector3(hx * 2f, 0.24f, 0.2f), beam);
        // 窓: 1.8×3.4・枠 0.07。左右の壁と、チッカーの奥の壁の高い所
        var pane = Flat(share, "#f5efd5");
        var sash = Lit(share, "#9b9580");
        foreach (var z in new[] { -14f, -9f, -4f, 1f, 6f })
        {
            Window(share, root, new Vector3(-hx + 0.01f, 3.6f, z), Vector3.right, pane, sash);
            Window(share, root, new Vector3(hx - 0.01f, 3.6f, z), Vector3.left, pane, sash);
        }
        foreach (var x in new[] { -10f, -5f, 0f, 5f, 10f }) Window(share, root, new Vector3(x, 5.2f, -hz + 0.01f), Vector3.forward, pane, sash);

        BuildTicker(hall, root, ticker);
        BuildFloor(hall, root, booth);
        BuildScreen(hall, root, screen);
        BuildBell(hall, root, backdrop, podium);
        BuildPeople(hall, root, plate, photoKeys);

        // 光: 左の窓から差す大きな柔らかい光と、手前からの弱い補助光（parts.md「絵柄」・鏡面反射は抑える）
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.transform.SetParent(root, false);
        sun.type = LightType.Directional; sun.color = MeetingRoomBuilder.Hex("#FFE2B8"); sun.intensity = 1.05f;
        sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.45f;
        sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.55f, -0.55f, 0.6f));
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(root, false);
        fill.type = LightType.Directional; fill.color = MeetingRoomBuilder.Hex("#F2E6D2"); fill.intensity = 0.5f; fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.LookRotation(new Vector3(-0.2f, -0.3f, 1f));

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 60f; cam.aspect = 16f / 9f;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = MeetingRoomBuilder.Hex("#d4c9ac");
        hall.Camera = cam;
        Aim(cam, IpoShot.Ticker);
    }

    // 1 段の環（タスク 20261119-e767ea10 の k11）: 同じ高さに外面（半径 8.50）と内面（半径 7.46）の 2 面の帯（高さ 0.384・実寸）。
    // 2 面の間は上下を濃い灰の板でふさいだ箱形にし、その真下に白い丸柱を立てて床から環まで届かせる。柱の間はガラス（東証）
    static void BuildTicker(IpoHall hall, Transform root, Texture ticker)
    {
        var share = hall.Share;
        var ring = new GameObject("ticker").transform;
        ring.SetParent(root, false);
        ring.localPosition = RingCenter;
        hall.TickerOuter = TickerMaterial(share, ticker);
        hall.TickerInner = TickerMaterial(share, ticker);
        float y0 = TickerY - BandTall / 2f, y1 = TickerY + BandTall / 2f;
        const float skin = 0.02f;
        Mesh(share, ring, "ticker-outer", Band(share, OuterRadius, y0, y1, skin, TickerWraps), hall.TickerOuter);
        Mesh(share, ring, "ticker-inner", Band(share, InnerRadius + skin, y0, y1, skin, TickerWraps - 1), hall.TickerInner);
        var shell = Lit(share, "#55595c");
        const float plateTall = 0.05f;
        Mesh(share, ring, "ring-shell", Band(share, OuterRadius + 0.01f, y1, y1 + plateTall, OuterRadius - InnerRadius + 0.02f, 1), shell);
        Mesh(share, ring, "ring-shell", Band(share, OuterRadius + 0.01f, y0 - plateTall, y0, OuterRadius - InnerRadius + 0.02f, 1), shell);
        // 柱は 2 面の真ん中の円に立て、環の下の板に頭を付ける（モニターと柱が離れない）
        var mid = (OuterRadius + InnerRadius) / 2f;
        var underside = y0 - plateTall;
        var column = LitGloss(share, "#f2efe7", 0.15f);
        for (var i = 0; i < Columns; i++)
        {
            var a = (i + 0.5f) * Mathf.PI * 2f / Columns;
            Prim(share, ring, PrimitiveType.Cylinder, "column", new Vector3(Mathf.Cos(a) * mid, underside / 2f, Mathf.Sin(a) * mid), new Vector3(ColumnRadius * 2f, underside / 2f, ColumnRadius * 2f), column);
        }
        // 床の縁石と、その上から環の下の板までのガラス
        const float sill = 0.12f;
        Mesh(share, ring, "ring-base", Band(share, mid + 0.3f, 0f, sill, 0.6f, 1), Lit(share, "#d2c7ae"));
        Mesh(share, ring, "glass", Band(share, mid + 0.01f, sill, underside, 0.02f, 1), Glass(share, hall));
        // ガラスの中ほどの横の桟（東証の写真の腰の高さの枠）
        Mesh(share, ring, "glass-rail", Band(share, mid + 0.03f, 1.0f, 1.05f, 0.06f, 1), Lit(share, "#9aa0a0"));
    }

    // 床（タスク 20261119-e767ea10 の k12）: 環の中に東証の白い弧の机を 2 列、環の外に NYSE のブース（低い囲いの台・柱に束ねた画面・吊った丸い表示）。
    // 根拠: 東証の写真 ref2/06〜11（白い弧の机に画面）・NYSE の写真 ref2/01〜05（ブースの画面の束と丸い表示）。ブースの画面は通常の端末の画面（CeremonyText.Booth）
    static void BuildFloor(IpoHall hall, Transform root, Texture booth)
    {
        var share = hall.Share;
        var screen = Unlit(share, booth);
        var desk = LitGloss(share, "#f3f1ea", 0.12f);
        var deskTop = Lit(share, "#c9c6bd");
        var frame = Lit(share, "#2f3338");
        var floor = new GameObject("floor-desks").transform;
        floor.SetParent(root, false);
        floor.localPosition = RingCenter;
        // 机の列（半径・始めの角・終わりの角）。手前（+Z・撮影の側）に通り道を空ける
        foreach (var (r, a0, a1) in new[] { (3.0f, 120f, 420f), (5.2f, 110f, 250f), (5.2f, 290f, 430f) })
        {
            Mesh(share, floor, "desk-body", Arc(share, r - 0.35f, r + 0.35f, a0, a1, 0f, 0.72f), desk);
            Mesh(share, floor, "desk-top", Arc(share, r - 0.4f, r + 0.4f, a0, a1, 0.72f, 0.76f), deskTop);
            // 画面は弧の外寄りに 1.4 m おき、環の中心を向く
            var step = 1.4f / r * Mathf.Rad2Deg;
            for (var a = a0 + step / 2f; a < a1; a += step)
            {
                var rad = a * Mathf.Deg2Rad;
                var dir = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
                var face = Quaternion.LookRotation(dir, Vector3.up);
                var at = dir * (r + 0.2f) + new Vector3(0f, 0.94f, 0f);
                Box(share, floor, "desk-monitor", at + dir * 0.03f, new Vector3(0.56f, 0.36f, 0.04f), frame).transform.localRotation = face;
                Prim(share, floor, PrimitiveType.Quad, "booth-screen", at, new Vector3(0.52f, 0.32f, 1f), screen).transform.localRotation = face;
            }
        }
        foreach (var at in new[] { new Vector3(7.6f, 0f, 4.6f), new Vector3(-8.6f, 0f, 0.5f), new Vector3(11.6f, 0f, -3.5f), new Vector3(-11.8f, 0f, -5f), new Vector3(11.8f, 0f, -11.5f), new Vector3(-11.8f, 0f, -13f) })
            Booth(share, root, at, screen, frame);
    }

    // NYSE のブース 1 基: 開いた輪の台（外径 1.5・高さ 1.05）・中の柱・柱の回りに 2 段×4 面の画面・頭上の丸い表示と吊り棒
    static void Booth(HqMaterialShare share, Transform root, Vector3 at, Material screen, Material frame)
    {
        var booth = new GameObject("booth").transform;
        booth.SetParent(root, false);
        booth.localPosition = at;
        // 開いた口をホールの中心（チッカーの環）へ向ける
        var open = Mathf.Atan2(RingCenter.z - at.z, RingCenter.x - at.x) * Mathf.Rad2Deg;
        Mesh(share, booth, "booth-counter", Arc(share, 1.15f, 1.5f, open + 35f, open + 325f, 0f, 1.0f), Lit(share, "#e6e0d2"));
        Mesh(share, booth, "booth-top", Arc(share, 1.1f, 1.55f, open + 35f, open + 325f, 1.0f, 1.06f), Lit(share, "#4a5058"));
        Prim(share, booth, PrimitiveType.Cylinder, "booth-post", new Vector3(0f, 1.6f, 0f), new Vector3(0.22f, 1.6f, 0.22f), frame);
        // 画面の束の芯（画面の裏が付く太い箱。柱から画面が浮かない）
        for (var tier = 0; tier < 2; tier++)
            Prim(share, booth, PrimitiveType.Cube, "booth-hub", new Vector3(0f, 2.05f + tier * 0.44f, 0f), new Vector3(0.6f, 0.42f, 0.6f), frame).transform.localRotation = Quaternion.Euler(0f, 45f + tier * 45f, 0f);
        for (var tier = 0; tier < 2; tier++)
        for (var i = 0; i < 4; i++)
        {
            var a = (i * 90f + 45f + tier * 45f) * Mathf.Deg2Rad;
            var dir = new Vector3(Mathf.Cos(a), 0f, Mathf.Sin(a));
            var face = Quaternion.LookRotation(-dir, Vector3.up);
            var c = dir * 0.36f + new Vector3(0f, 2.05f + tier * 0.44f, 0f);
            Box(share, booth, "booth-frame", c - dir * 0.03f, new Vector3(0.64f, 0.4f, 0.05f), frame).transform.localRotation = face;
            Prim(share, booth, PrimitiveType.Quad, "booth-screen", c + dir * 0.001f, new Vector3(0.6f, 0.36f, 1f), screen).transform.localRotation = face;
        }
        Mesh(share, booth, "booth-ring", Band(share, 0.95f, 3.3f, 3.62f, 0.04f, 2), screen);
        Mesh(share, booth, "booth-ring-rim", Band(share, 0.97f, 3.62f, 3.68f, 0.1f, 1), frame);
        Mesh(share, booth, "booth-ring-rim", Band(share, 0.97f, 3.24f, 3.3f, 0.1f, 1), frame);
        foreach (var a in new[] { 0f, 120f, 240f })
        {
            var r = a * Mathf.Deg2Rad;
            var p = new Vector3(Mathf.Cos(r) * 0.9f, 3.68f, Mathf.Sin(r) * 0.9f);
            Beam(share, booth, "booth-rod", p, new Vector3(p.x, HallTall, p.z), 0.025f, frame);
        }
    }
    // 記念スクリーン（parts.md の 19〜22 行）: 面 5.6×3.15・枠 5.94×3.49×0.18・支柱 1.2×0.75×0.25・足 1.8×0.10×0.7
    static void BuildScreen(IpoHall hall, Transform root, Texture screen)
    {
        var share = hall.Share;
        Box(share, root, "screen-frame", ScreenCenter + new Vector3(0f, 0f, 0.09f), new Vector3(5.94f, 3.49f, 0.18f), Lit(share, "#454744"));
        var face = Prim(share, root, PrimitiveType.Quad, "screen-face", ScreenCenter + new Vector3(0f, 0f, -0.005f), new Vector3(5.6f, 3.15f, 1f), Unlit(share, screen));
        face.transform.localRotation = Quaternion.identity;
        var post = Lit(share, "#b2a99a");
        Box(share, root, "screen-post", new Vector3(ScreenCenter.x, 0.375f, ScreenCenter.z + 0.09f), new Vector3(1.2f, 0.75f, 0.25f), post);
        Box(share, root, "screen-foot", new Vector3(ScreenCenter.x, 0.05f, ScreenCenter.z + 0.09f), new Vector3(1.8f, 0.10f, 0.7f), Lit(share, "#8e8578"));
    }

    // 鐘の場（parts.md の 23〜30 行）: 市松の背景幕・赤い敷物・台座・アーチ・鐘・吊り金具・舌。木槌は宙に浮く（腕なし・草案の 3）
    static void BuildBell(IpoHall hall, Transform root, Texture backdrop, Texture podium)
    {
        var share = hall.Share;
        // 背景幕 4.8×2.85。1 タイル 1.2×1.2 で UV 4×2.375
        const float dropZ = 11.9f;
        var drop = Prim(share, root, PrimitiveType.Quad, "backdrop", new Vector3(4f, 0.18f + 1.425f, dropZ), new Vector3(4.8f, 2.85f, 1f), LitTex(share, backdrop, new Vector2(4f, 2.375f)));
        drop.transform.localRotation = Quaternion.identity;
        var foot = Lit(share, "#8b7968");
        Box(share, root, "backdrop-foot", new Vector3(1.62f, 1.5f, dropZ + 0.05f), new Vector3(0.035f, 3.0f, 0.035f), foot);
        Box(share, root, "backdrop-foot", new Vector3(6.38f, 1.5f, dropZ + 0.05f), new Vector3(0.035f, 3.0f, 0.035f), foot);
        Box(share, root, "carpet", new Vector3(4f, 0.006f, 10.7f), new Vector3(4.8f, 0.012f, 2.4f), Lit(share, "#ad514b"));
        Box(share, root, "carpet-edge", new Vector3(4f, 0.008f, 10.7f), new Vector3(4.7f, 0.012f, 2.3f), Lit(share, "#bc6357"));
        Box(share, root, "carpet-mid", new Vector3(4f, 0.010f, 10.7f), new Vector3(4.6f, 0.012f, 2.2f), Lit(share, "#ad514b"));

        // 台座: 白い低い台（下底 0.95×0.6・上底 0.9×0.55・高さ 0.3）。正面に取引所の印
        Mesh(share, root, "podium", Frustum(share, PodiumCenter, 0.95f, 0.6f, 0.9f, 0.55f, PodiumHeight), Lit(share, "#eee9d8"));
        var slope = Mathf.Atan2((0.6f - 0.55f) / 2f, PodiumHeight) * Mathf.Rad2Deg;
        var front = Prim(share, root, PrimitiveType.Quad, "podium-face", PodiumCenter + new Vector3(0f, PodiumHeight / 2f, -(0.6f + 0.55f) / 4f - 0.004f), new Vector3(0.84f, 0.28f, 1f), Unlit(share, podium));
        front.transform.localRotation = Quaternion.Euler(slope, 0f, 0f);

        // アーチの支柱: 外幅 0.44・台から 1.85・丸棒 0.04。直線の脚と上の半円
        var arch = Lit(share, "#7c6a52");
        var baseY = PodiumHeight;
        var legTop = baseY + ArchHeight - ArchHalf;
        foreach (var side in new[] { -1f, 1f })
            Beam(share, root, "arch", PodiumCenter + new Vector3(side * ArchHalf, baseY, 0f), PodiumCenter + new Vector3(side * ArchHalf, legTop, 0f), 0.04f, arch);
        const int arcSteps = 10;
        for (var i = 0; i < arcSteps; i++)
        {
            float a0 = Mathf.PI * i / arcSteps, a1 = Mathf.PI * (i + 1) / arcSteps;
            var p0 = PodiumCenter + new Vector3(Mathf.Cos(a0) * ArchHalf, legTop + Mathf.Sin(a0) * ArchHalf, 0f);
            var p1 = PodiumCenter + new Vector3(Mathf.Cos(a1) * ArchHalf, legTop + Mathf.Sin(a1) * ArchHalf, 0f);
            Beam(share, root, "arch", p0, p1, 0.04f, arch);
        }

        // 鐘: 吊り点はアーチの頂の少し下。回転体（parts.md の形を BellScale で縮める）・吊り金具の輪・舌
        var pivot = new GameObject("bell-pivot").transform;
        pivot.SetParent(root, false);
        pivot.localPosition = PodiumCenter + new Vector3(0f, baseY + ArchHeight - 0.05f, 0f);
        hall.BellPivot = pivot;
        var body = new GameObject("bell-body").transform;
        body.SetParent(pivot, false);
        body.localScale = Vector3.one * BellScale;
        // parts.md の #aba68a は窓の光で白く飛んだ（撮影 out1）。陰の色 #8b8c72 より暗い青銅に寄せる
        var bronze = LitGloss(share, "#6f6a4c", 0.2f);
        Mesh(share, body, "bell", Lathe(share, BellProfile(), 40), bronze);
        Prim(share, body, PrimitiveType.Cylinder, "bell-hanger", new Vector3(0f, 0.02f, 0f), new Vector3(0.08f, 0.04f, 0.08f), Lit(share, "#514f43"));
        Prim(share, body, PrimitiveType.Cylinder, "bell-tongue", new Vector3(0f, -0.07f - 0.15f, 0f), new Vector3(0.025f, 0.15f, 0.025f), Lit(share, "#817353"));
        Prim(share, body, PrimitiveType.Sphere, "bell-tongue", new Vector3(0f, -0.07f - 0.31f, 0f), new Vector3(0.07f, 0.07f, 0.07f), Lit(share, "#817353"));

        // 木槌（柄 0.022×0.26・頭 0.06×0.11）。根は柄の下端で、演出が位置と向きを決める
        var hammer = new GameObject("hammer").transform;
        hammer.SetParent(root, false);
        var wood = Lit(share, "#8a6a48");
        Prim(share, hammer, PrimitiveType.Cylinder, "hammer-handle", new Vector3(0f, HammerHead / 2f, 0f), new Vector3(0.022f, HammerHead / 2f, 0.022f), wood);
        var head = Prim(share, hammer, PrimitiveType.Cylinder, "hammer-head", new Vector3(0f, HammerHead, 0f), new Vector3(0.06f, 0.055f, 0.06f), Lit(share, "#a07a4e"));
        head.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        hall.Hammer = hammer;
        HammerAt(hall, 0f);
    }

    // 木槌の柄の下端から頭の中心までの長さ
    const float HammerHead = 0.27f;

    // 鐘の外側（上から口へ）と内側（口から上へ）の断面（中心からの半径・吊り点からの高さ・縮める前）。根拠: parts.md の寸法と東証の鐘の写真の形
    static List<Vector2> BellProfile()
    {
        var top = -0.07f;
        var outer = new[] { (0f, 0f), (0.15f, 0f), (0.19f, -0.03f), (0.215f, -0.10f), (0.225f, -0.25f), (0.245f, -0.40f), (0.29f, -0.52f), (0.35f, -0.62f), (0.385f, -0.68f), (0.39f, -BellTall) };
        var inner = new[] { (0.365f, -BellTall), (0.355f, -0.66f), (0.32f, -0.60f), (0.265f, -0.50f), (0.22f, -0.38f), (0.2f, -0.22f), (0.19f, -0.08f), (0f, -0.03f) };
        var profile = new List<Vector2>();
        foreach (var (r, y) in outer) profile.Add(new Vector2(r, top + y));
        foreach (var (r, y) in inner) profile.Add(new Vector2(r, top + y));
        return profile;
    }

    // 鐘の口の右の打点（吊り点の座標・揺れる前）
    public static Vector3 StrikePoint => new Vector3(0.36f, -0.07f - 0.58f, 0f) * BellScale;

    // 木槌の姿勢。t は 0 が構え（右上に引いた所）、1 が鐘の打点に頭が当たった所
    public static void HammerAt(IpoHall hall, float t)
    {
        var strike = hall.BellPivot.localPosition + StrikePoint + new Vector3(0.035f, 0f, -0.015f);
        var rest = strike + new Vector3(0.28f, 0.2f, -0.14f);
        // 頭が鐘を向くよう柄を傾ける（構えは立て気味、打つ所は横倒し）
        var tilt = Mathf.Lerp(-25f, 78f, t);
        hall.Hammer.localRotation = Quaternion.Euler(0f, 0f, tilt);
        var headOffset = hall.Hammer.localRotation * new Vector3(0f, HammerHead, 0f);
        hall.Hammer.localPosition = Vector3.Lerp(rest, strike, t) - headOffset;
    }
    static void BuildPeople(IpoHall hall, Transform root, Func<string, Texture2D> plate, IReadOnlyList<string> photoKeys)
    {
        var share = hall.Share;
        var first = photoKeys.Count > 0 ? photoKeys[photoKeys.Count - 1] : null;
        hall.BellPersonMaterial = Fade(share);
        hall.BellPerson = Person(hall, root, PersonPrefix + "bell", BellPersonSpot, hall.BellPersonMaterial, first == null ? null : Plate(hall, plate(first)));
        var bouquet = BouquetTexture();
        hall.Textures.Add(bouquet);
        var bouquetMaterial = Fade(share);
        bouquetMaterial.mainTexture = bouquet;
        for (var i = 0; i < photoKeys.Count; i++)
        {
            var x = ScreenCenter.x + (i - (photoKeys.Count - 1) / 2f) * PhotoGap;
            var material = Fade(share);
            var person = Person(hall, root, PersonPrefix + "photo-" + i, new Vector3(x, 0f, PhotoZ), material, Plate(hall, plate(photoKeys[i])));
            hall.PhotoPeople.Add(person);
            // 花束は胸の前（あごの 0.32 m 下）で、板の少し手前
            var flowers = Prim(share, root, PrimitiveType.Quad, BouquetPrefix + i, new Vector3(x + 0.05f, ChinY - 0.40f, PhotoZ - 0.06f), new Vector3(0.30f, 0.38f, 1f), bouquetMaterial);
            flowers.transform.localRotation = Quaternion.Euler(0f, 0f, -12f);
            flowers.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
            hall.Bouquets.Add(flowers.transform);
            hall.Plates.Add(flowers.GetComponent<Renderer>());
        }
    }

    static Transform Person(IpoHall hall, Transform root, string name, Vector3 spot, Material material, Texture2D picture)
    {
        var quad = Prim(hall.Share, root, PrimitiveType.Quad, name, Vector3.zero, Vector3.one, material).transform;
        quad.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        quad.GetComponent<Renderer>().receiveShadows = false;
        hall.Plates.Add(quad.GetComponent<Renderer>());
        SetPlate(quad, material, picture, spot);
        return quad;
    }

    // 板の絵を貼り、あご（行 470）が ChinY に来るよう立たせる
    public static void SetPlate(Transform quad, Material material, Texture2D picture, Vector3 spot)
    {
        material.mainTexture = picture;
        if (picture == null)
        {
            quad.gameObject.SetActive(false);
            return;
        }
        var w = picture.width * PlateMeter;
        var h = picture.height * PlateMeter;
        var bottom = ChinY - (picture.height - ChinRow) * PlateMeter;
        quad.localScale = new Vector3(w, h, 1f);
        quad.localPosition = new Vector3(spot.x, bottom + h / 2f, spot.z);
        quad.gameObject.SetActive(true);
    }

    // 板の絵（会議室の板）を、縮小の mipmap で白い縁が暗くならないよう透明な画素の RGB を白にして写す（HqRoomBuilder.MakePlate と同じ扱い）
    public static Texture2D Plate(IpoHall hall, Texture2D source)
    {
        if (source == null) return null;
        var pixels = source.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
            if (pixels[i].a == 0) pixels[i] = new Color32(255, 255, 255, 0);
        var t = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        t.SetPixels32(pixels);
        t.Apply();
        MeetingRoomBuilder.Kill(source);
        hall.Textures.Add(t);
        return t;
    }

    // 花束（包みの紙・赤と桃のばら・葉）。根拠: 判断の紙の参考（経営陣が胸にバラ）と草案の 4（5 人が花束を持つ）
    static Texture2D BouquetTexture()
    {
        const int w = 96, h = 120;
        var px = new Color32[w * h];
        var rnd = new System.Random(11);
        void Disc(float cx, float cy, float r, Color32 c, Color32 rim)
        {
            for (var y = (int)(cy - r - 1); y <= (int)(cy + r + 1); y++)
            for (var x = (int)(cx - r - 1); x <= (int)(cx + r + 1); x++)
            {
                if (x < 0 || y < 0 || x >= w || y >= h) continue;
                var d = Mathf.Sqrt((x - cx) * (x - cx) + (y - cy) * (y - cy));
                if (d <= r) px[y * w + x] = d > r - 2f ? rim : c;
            }
        }
        // 包み（下すぼまりの三角・下が y=0）
        for (var y = 0; y < 72; y++)
        {
            var half = 6f + y * 0.52f;
            for (var x = 0; x < w; x++)
                if (Mathf.Abs(x - w / 2f) <= half) px[y * w + x] = Mathf.Abs(x - w / 2f) > half - 2f ? new Color32(150, 135, 110, 255) : new Color32(244, 238, 222, 255);
        }
        for (var i = 0; i < 6; i++) Disc(20 + rnd.Next(56), 70 + rnd.Next(14), 9f, new Color32(92, 128, 78, 255), new Color32(60, 84, 52, 255));
        for (var i = 0; i < 9; i++)
        {
            var pink = i % 3 == 2;
            Disc(22 + rnd.Next(52), 76 + rnd.Next(34), 10f + rnd.Next(3), pink ? new Color32(226, 150, 160, 255) : new Color32(190, 62, 70, 255), pink ? new Color32(170, 96, 110, 255) : new Color32(120, 34, 42, 255));
        }
        var t = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        for (var i = 0; i < px.Length; i++) if (px[i].a == 0) px[i] = new Color32(255, 255, 255, 0);
        t.SetPixels32(px);
        t.Apply();
        return t;
    }

    // ---- 形

    static void Window(HqMaterialShare share, Transform root, Vector3 center, Vector3 inward, Material pane, Material sash)
    {
        var rot = Quaternion.LookRotation(-inward, Vector3.up);
        var glass = Prim(share, root, PrimitiveType.Quad, "window", center, new Vector3(1.8f, 3.4f, 1f), pane);
        glass.transform.localRotation = rot;
        var right = rot * Vector3.right;
        foreach (var (offset, size) in new[] { (right * 0.9f, new Vector3(0.07f, 3.4f, 0.07f)), (-right * 0.9f, new Vector3(0.07f, 3.4f, 0.07f)), (Vector3.zero, new Vector3(0.05f, 3.4f, 0.05f)) })
        {
            var bar = Box(share, root, "window-sash", center + offset + inward * 0.03f, size, sash);
            bar.transform.localRotation = rot;
        }
        foreach (var dy in new[] { -1.7f, 1.7f, 0.4f })
        {
            var bar = Box(share, root, "window-sash", center + new Vector3(0f, dy, 0f) + inward * 0.03f, new Vector3(1.87f, dy == 0.4f ? 0.05f : 0.07f, 0.07f), sash);
            bar.transform.localRotation = rot;
        }
    }

    // 円筒の帯（外面・内面・上下の縁）。外面は U=θ/2π×wraps、内面は U=−θ/2π×wraps（どちら側から見ても字が左から右へ読める・parts.md「動く文字と面」）
    static Mesh Band(HqMaterialShare share, float radius, float y0, float y1, float thick, int wraps)
    {
        const int seg = 128;
        float ro = radius, ri = Mathf.Max(0.01f, radius - thick);
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        void Strip(float r0, float r1, float ya, float yb, float u0, float u1, bool flip, float va, float vb)
        {
            var start = v.Count;
            for (var i = 0; i <= seg; i++)
            {
                var a = Mathf.PI * 2f * i / seg;
                var c = Mathf.Cos(a);
                var s = Mathf.Sin(a);
                var u = Mathf.Lerp(u0, u1, i / (float)seg);
                v.Add(new Vector3(c * r0, ya, s * r0)); uv.Add(new Vector2(u, va));
                v.Add(new Vector3(c * r1, yb, s * r1)); uv.Add(new Vector2(u, vb));
            }
            for (var i = 0; i < seg; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                if (flip) tri.AddRange(new[] { a, b, c, b, d, c });
                else tri.AddRange(new[] { a, c, b, b, c, d });
            }
        }
        Strip(ro, ro, y0, y1, 0f, wraps, true, 0f, 1f);
        Strip(ri, ri, y0, y1, 0f, -wraps, false, 0f, 1f);
        Strip(ri, ro, y1, y1, 0f, wraps, false, 0.98f, 0.98f);
        Strip(ri, ro, y0, y0, 0f, wraps, true, 0.02f, 0.02f);
        return Finish(share, "band", v, uv, tri);
    }

    // 弧の箱（内径 r0・外径 r1・角 a0〜a1 度・高さ y0〜y1）。外・内・上・下の面と両端のふた
    static Mesh Arc(HqMaterialShare share, float r0, float r1, float a0, float a1, float y0, float y1)
    {
        var seg = Mathf.Max(4, Mathf.CeilToInt((a1 - a0) / 4f));
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        Vector3 P(float r, float a, float y) => new Vector3(Mathf.Cos(a * Mathf.Deg2Rad) * r, y, Mathf.Sin(a * Mathf.Deg2Rad) * r);
        void Quad(Vector3 a, Vector3 b, Vector3 c, Vector3 d)
        {
            var s = v.Count;
            v.AddRange(new[] { a, b, c, d });
            uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
            tri.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
        }
        for (var i = 0; i < seg; i++)
        {
            float p = Mathf.Lerp(a0, a1, i / (float)seg), q = Mathf.Lerp(a0, a1, (i + 1) / (float)seg);
            Quad(P(r1, p, y0), P(r1, q, y0), P(r1, q, y1), P(r1, p, y1));
            Quad(P(r0, q, y0), P(r0, p, y0), P(r0, p, y1), P(r0, q, y1));
            Quad(P(r0, p, y1), P(r1, p, y1), P(r1, q, y1), P(r0, q, y1));
            Quad(P(r1, p, y0), P(r0, p, y0), P(r0, q, y0), P(r1, q, y0));
        }
        Quad(P(r0, a0, y0), P(r1, a0, y0), P(r1, a0, y1), P(r0, a0, y1));
        Quad(P(r1, a1, y0), P(r0, a1, y0), P(r0, a1, y1), P(r1, a1, y1));
        return Finish(share, "arc", v, uv, tri);
    }

    // 回転体（断面は中心からの半径・高さの折れ線）。面は外と内の両方へ向く順に並べる
    static Mesh Lathe(HqMaterialShare share, List<Vector2> profile, int seg)
    {
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        for (var k = 0; k < profile.Count - 1; k++)
        {
            var start = v.Count;
            for (var i = 0; i <= seg; i++)
            {
                var a = Mathf.PI * 2f * i / seg;
                float c = Mathf.Cos(a), s = Mathf.Sin(a);
                v.Add(new Vector3(c * profile[k].x, profile[k].y, s * profile[k].x)); uv.Add(new Vector2(i / (float)seg, k / (float)profile.Count));
                v.Add(new Vector3(c * profile[k + 1].x, profile[k + 1].y, s * profile[k + 1].x)); uv.Add(new Vector2(i / (float)seg, (k + 1) / (float)profile.Count));
            }
            for (var i = 0; i < seg; i++)
            {
                int a = start + i * 2, b = a + 1, c = a + 2, d = a + 3;
                tri.AddRange(new[] { a, c, b, b, c, d });
            }
        }
        return Finish(share, "lathe", v, uv, tri);
    }

    // 台形柱（下底 bw×bd・上底 tw×td・高さ h）。center は下底の中心
    static Mesh Frustum(HqMaterialShare share, Vector3 center, float bw, float bd, float tw, float td, float h)
    {
        Vector3 P(float x, float y, float z) => center + new Vector3(x, y, z);
        var b = new[] { P(-bw / 2, 0, -bd / 2), P(bw / 2, 0, -bd / 2), P(bw / 2, 0, bd / 2), P(-bw / 2, 0, bd / 2) };
        var t = new[] { P(-tw / 2, h, -td / 2), P(tw / 2, h, -td / 2), P(tw / 2, h, td / 2), P(-tw / 2, h, td / 2) };
        var v = new List<Vector3>();
        var uv = new List<Vector2>();
        var tri = new List<int>();
        void Quad(Vector3 a, Vector3 c, Vector3 d, Vector3 e)
        {
            var s = v.Count;
            v.AddRange(new[] { a, c, d, e });
            uv.AddRange(new[] { Vector2.zero, Vector2.right, Vector2.one, Vector2.up });
            tri.AddRange(new[] { s, s + 2, s + 1, s, s + 3, s + 2 });
        }
        for (var i = 0; i < 4; i++)
        {
            var j = (i + 1) % 4;
            Quad(b[i], b[j], t[j], t[i]);
        }
        Quad(t[0], t[1], t[2], t[3]);
        return Finish(share, "frustum", v, uv, tri);
    }

    static Mesh Finish(HqMaterialShare share, string name, List<Vector3> v, List<Vector2> uv, List<int> tri)
    {
        var mesh = new Mesh { name = "ipo-" + name };
        mesh.SetVertices(v);
        mesh.SetUVs(0, uv);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateNormals();
        mesh.RecalculateBounds();
        share.Owned.Add(mesh);
        return mesh;
    }

    static GameObject Mesh(HqMaterialShare share, Transform parent, string name, Mesh mesh, Material material)
    {
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = material;
        return go;
    }

    static GameObject Prim(HqMaterialShare share, Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material m)
    {
        // 組み込みのメッシュは全部品が同じ物を指す（RoomRough.Tag が部品ごとに複製する）
        return HqRoomBuilder.Prim(type, name, parent, pos, scale, m, Vector2.one);
    }

    static GameObject Box(HqMaterialShare share, Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Prim(share, parent, PrimitiveType.Cube, name, pos, size, m);

    static void Beam(HqMaterialShare share, Transform parent, string name, Vector3 a, Vector3 b, float thick, Material m)
    {
        var d = b - a;
        var go = Prim(share, parent, PrimitiveType.Cylinder, name, (a + b) * 0.5f, new Vector3(thick, d.magnitude / 2f, thick), m);
        go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d.normalized);
    }

    // ---- 材質（作った物は share.Owned に入れ、Release で消す）

    static Material Own(HqMaterialShare share, Material m)
    {
        share.Owned.Add(m);
        share.Made++;
        return m;
    }

    static Material Lit(HqMaterialShare share, string hex) => LitGloss(share, hex, 0.06f);

    static Material LitGloss(HqMaterialShare share, string hex, float gloss)
    {
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.color = MeetingRoomBuilder.Hex(hex);
        m.SetFloat("_Glossiness", gloss);
        return m;
    }

    static Material LitTex(HqMaterialShare share, Texture t, Vector2 tiling)
    {
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.color = Color.white;
        m.SetFloat("_Glossiness", 0.04f);
        m.mainTexture = t;
        m.mainTextureScale = tiling;
        return m;
    }

    // 帯は光る掲示（LED）なので無光で描く。Standard の自発光は WebGL の実行版で変種が落ちうるので使わない（強い発光・ブルームも使わない・parts.md）
    static Material TickerMaterial(HqMaterialShare share, Texture t) => Unlit(share, t);

    static Material Flat(HqMaterialShare share, string hex)
    {
        var m = Own(share, new Material(Shader.Find("Unlit/Color")));
        m.color = MeetingRoomBuilder.Hex(hex);
        return m;
    }

    static Material Unlit(HqMaterialShare share, Texture t)
    {
        var m = Own(share, new Material(Shader.Find("Unlit/Texture")));
        m.mainTexture = t;
        return m;
    }

    // ガラス（東証の柱の間）。透けは絵の不透明度 0.53 で、ID の絵の切り捨て（RoomRoughId の 0.5）を越えるので部品として残り、光ありの絵のまま描かれる
    static Material Glass(HqMaterialShare share, IpoHall hall)
    {
        var tint = new Texture2D(2, 2, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Repeat };
        tint.SetPixels32(new[] { new Color32(208, 224, 218, 136), new Color32(208, 224, 218, 136), new Color32(208, 224, 218, 136), new Color32(208, 224, 218, 136) });
        tint.Apply();
        hall.Textures.Add(tint);
        var m = Own(share, new Material(Shader.Find("Unlit/Transparent")));
        m.mainTexture = tint;
        return m;
    }

    static Material Fade(HqMaterialShare share)
    {
        var shader = Resources.Load<Shader>("Room3D/RoomFade");
        if (shader == null) throw new InvalidOperationException("Resources にシェーダーが無い: Room3D/RoomFade");
        var m = Own(share, new Material(shader));
        m.SetFloat("_Alpha", 1f);
        return m;
    }
}

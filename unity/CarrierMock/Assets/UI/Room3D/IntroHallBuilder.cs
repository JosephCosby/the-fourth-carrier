using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 始まりの演出（エレベーターの朝倉 → 廊下を歩く朝倉と秘書）の場を実行中に組む。描かない（描くのは IntroView）。
// 流れと台詞はユーザーの草案（タスク 20261202-838a43c1 の答えの補足・作るのは 20261202-16cf1f0a）。部品の名前は本社のラフ画の型（RoomRoughStyle.Hq）の前方一致に合わせる。
// 配置: エレベーターのかごの入口が原点（かごは +Z・x は左右）。廊下は入口の前（-Z の側）を x の負へ延びる（かごを降りた朝倉の右手）。秘書室の扉はかごの向かい（廊下の -Z の壁）
public sealed class IntroHall
{
    public GameObject Root;
    public Camera Camera;
    public HqMaterialShare Share;
    // かごの戸（左右。x を開く向きへずらす）
    public Transform DoorLeft;
    public Transform DoorRight;
    // 秘書室の扉（開くときは扉の蝶番の回りに回す）
    public Transform SecretaryDoor;
    public Transform Asakura;
    public Transform Secretary;
    public Material AsakuraMaterial;
    public Material SecretaryMaterial;
    // かごの奥の鏡（鏡のカメラの絵を貼る板）・鏡のカメラ・朝倉の背中の影絵（鏡にだけ映る）
    public MeshFilter Mirror;
    public GameObject MirrorOnlyRoot;
    public Camera MirrorCamera;
    public RenderTexture MirrorTexture;
    public Transform AsakuraBack;
    // 人の板（光ありの絵では隠し、RoomRough が ID の深度で重ねる）
    public readonly List<Renderer> Plates = new List<Renderer>();
    public readonly List<Texture> Textures = new List<Texture>();
}

public static class IntroHallBuilder
{
    // 根拠: 本社 31・経営会議 30・取締役会 29・式典 28（IpoCeremonyBuilder.RoomLayer）の次の空き
    public const int RoomLayer = 27;
    public const string PersonPrefix = "person-";

    // かごの内のり（幅 1.6・奥 1.5・高 2.4）。入口の開きは 1.0。根拠は乗用 11 人乗りの目安（幅 1,400〜1,600・奥 1,350〜1,500）
    public const float CarHalfW = 0.8f;
    public const float CarDepth = 1.5f;
    public const float CarTall = 2.4f;
    public const float DoorHalf = 0.5f;
    // 廊下（幅 2.4・天井 2.7）。-Z の壁に秘書室の扉。長さは繰り返しの 6 m の区画を 7 つ
    public const float HallWidth = 2.4f;
    public const float HallTall = 2.7f;
    public const float Bay = 6f;
    const int Bays = 7;
    // 秘書室の扉の中心（かごの向かい）
    public static readonly Vector3 SecretaryDoorSpot = new Vector3(0f, 0f, -HallWidth);

    // 人の板の 1 画素の実寸と、あご（板の行 470）の高さ。IpoCeremonyBuilder と同じ
    const float PlateMeter = 0.0011f;
    const int ChinRow = 470;
    public const float AsakuraChin = 1.45f;
    public const float SecretaryChin = 1.36f;

    public static IntroHall Build(Texture2D asakura, Texture2D secretary)
    {
        var hall = new IntroHall { Root = new GameObject("IntroHall") };
        hall.Share = new HqMaterialShare();
        try
        {
            BuildInto(hall, asakura, secretary);
            foreach (var t in hall.Root.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = t.name.StartsWith(MirrorHiddenPrefix, StringComparison.Ordinal) ? MirrorHiddenLayer : t.name == BackName ? MirrorOnlyLayer : RoomLayer;
            foreach (var l in hall.Root.GetComponentsInChildren<Light>(true)) l.cullingMask = (1 << RoomLayer) | (1 << MirrorHiddenLayer) | (1 << MirrorOnlyLayer);
            hall.Camera.cullingMask = (1 << RoomLayer) | (1 << MirrorHiddenLayer);
            hall.MirrorCamera.cullingMask = (1 << RoomLayer) | (1 << MirrorOnlyLayer);
        }
        catch
        {
            Release(hall);
            throw;
        }
        return hall;
    }

    public static void Release(IntroHall hall)
    {
        if (hall == null) return;
        if (hall.Root != null) hall.Root.SetActive(false);
        MeetingRoomBuilder.Kill(hall.Root);
        MeetingRoomBuilder.Kill(hall.MirrorOnlyRoot);
        if (hall.Share != null) foreach (var owned in hall.Share.Owned) MeetingRoomBuilder.Kill(owned);
        foreach (var t in hall.Textures) MeetingRoomBuilder.Kill(t);
    }

    static void BuildInto(IntroHall hall, Texture2D asakura, Texture2D secretary)
    {
        var share = hall.Share;
        var root = hall.Root.transform;
        BuildCar(hall, root);
        BuildHall(hall, root);

        hall.AsakuraMaterial = Fade(share);
        hall.Asakura = Person(hall, root, PersonPrefix + "asakura", hall.AsakuraMaterial, Plate(hall, asakura), AsakuraChin);
        hall.AsakuraBack = BackShadow(hall, root, hall.Asakura, hall.AsakuraMaterial.mainTexture as Texture2D);
        hall.SecretaryMaterial = Fade(share);
        hall.Secretary = Person(hall, root, PersonPrefix + "secretary", hall.SecretaryMaterial, Plate(hall, secretary), SecretaryChin);
        Place(hall.Asakura, new Vector3(0f, 0f, 0.95f));
        Place(hall.Secretary, SecretaryDoorSpot + new Vector3(0f, 0f, 0.3f));
        hall.Secretary.gameObject.SetActive(false);

        // 光: 天井の灯り（かご・廊下の区画ごと）と弱い補助光。本社と同じ暖かい白
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(root, false);
        fill.type = LightType.Directional; fill.color = MeetingRoomBuilder.Hex(IntroColors.FillLight); fill.intensity = 0.45f; fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.LookRotation(new Vector3(0.3f, -0.6f, 0.5f));
        Lamp(root, new Vector3(0f, CarTall - 0.15f, CarDepth / 2f), 4f, 1.6f);
        for (var i = 0; i < Bays; i++) Lamp(root, new Vector3(-i * Bay + 1.5f, HallTall - 0.15f, -HallWidth / 2f), 6f, 1.3f);

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 60f; cam.aspect = 16f / 9f;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = MeetingRoomBuilder.Hex(IntroColors.Wall);
        hall.Camera = cam;
    }

    // かご: 内装は人が添付した写真（20261202-c0de979b）を手本に。濃い灰の木目の板の壁・ステンレスの縁と幅木・奥の中央に縦長の鏡・丸い手すり・左の壁の操作盤・明るい灰の床。入口は z=0（戸は z=-0.03 で左右に引く）
    static void BuildCar(IntroHall hall, Transform root)
    {
        var share = hall.Share;
        var planks = Planks(hall);
        var wallMat = LitTex(share, planks, new Vector2(2f, 1f));
        var steel = LitGloss(share, IntroColors.Steel, 0.6f);
        float hw = CarHalfW, d = CarDepth, t = CarTall;
        Box(share, root, "floor-car", new Vector3(0f, -0.05f, d / 2f), new Vector3(hw * 2f, 0.1f, d), Lit(share, IntroColors.CarFloor));
        Box(share, root, "ceiling-car", new Vector3(0f, t + 0.05f, d / 2f), new Vector3(hw * 2f, 0.1f, d), Lit(share, IntroColors.CarCeiling));
        Box(share, root, "lamp-panel", new Vector3(0f, t - 0.01f, d / 2f), new Vector3(hw * 2f - 0.3f, 0.02f, d - 0.3f), Flat(share, IntroColors.CarLampPanel));
        Box(share, root, MirrorHiddenPrefix + "wall-car-back", new Vector3(0f, t / 2f, d + 0.05f), new Vector3(hw * 2f, t, 0.1f), wallMat);
        Box(share, root, "wall-car-left", new Vector3(-hw - 0.05f, t / 2f, d / 2f), new Vector3(0.1f, t, d), wallMat);
        Box(share, root, "wall-car-right", new Vector3(hw + 0.05f, t / 2f, d / 2f), new Vector3(0.1f, t, d), wallMat);
        // 入口の脇の壁（開きの外）と上の壁はステンレス
        var side = (hw - DoorHalf) / 2f;
        Box(share, root, "trim-car-front", new Vector3(-DoorHalf - side, t / 2f, 0.05f), new Vector3(side * 2f, t, 0.1f), steel);
        Box(share, root, "trim-car-front", new Vector3(DoorHalf + side, t / 2f, 0.05f), new Vector3(side * 2f, t, 0.1f), steel);
        Box(share, root, "trim-car-front", new Vector3(0f, (t + 2.1f) / 2f, 0.05f), new Vector3(DoorHalf * 2f, t - 2.1f, 0.1f), steel);
        // 幅木（床から 0.1）と四隅の縁
        Box(share, root, MirrorHiddenPrefix + "trim-kick", new Vector3(0f, 0.05f, d - 0.005f), new Vector3(hw * 2f, 0.1f, 0.012f), steel);
        foreach (var x in new[] { -1f, 1f })
        {
            Box(share, root, "trim-kick", new Vector3(x * (hw - 0.005f), 0.05f, d / 2f), new Vector3(0.012f, 0.1f, d), steel);
            Box(share, root, "trim-corner", new Vector3(x * (hw - 0.02f), t / 2f, d - 0.02f), new Vector3(0.04f, t, 0.04f), steel);
        }
        // 奥の鏡（幅 0.55・高 1.2・下端 0.75）。映り込みは描かず、明るい面とステンレスの縁で見せる
        BuildMirror(hall, root, new Vector3(0f, 1.35f, d - 0.014f), new Vector2(0.55f, 1.2f));
        Box(share, root, MirrorHiddenPrefix + "trim-mirror", new Vector3(0f, 1.35f, d - 0.008f), new Vector3(0.6f, 1.25f, 0.006f), steel);
        // 丸い手すり（高さ 0.85・左右と奥）と受け金具
        foreach (var x in new[] { -1f, 1f })
        {
            Prim(share, root, PrimitiveType.Cylinder, "rail", new Vector3(x * (hw - 0.06f), 0.85f, d / 2f), new Vector3(0.035f, (d - 0.3f) / 2f, 0.035f), steel).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            foreach (var z in new[] { 0.25f, d - 0.25f })
                Box(share, root, "rail-bracket", new Vector3(x * (hw - 0.03f), 0.85f, z), new Vector3(0.06f, 0.02f, 0.02f), steel);
        }
        Prim(share, root, PrimitiveType.Cylinder, MirrorHiddenPrefix + "rail", new Vector3(0f, 0.85f, d - 0.06f), new Vector3(0.035f, hw - 0.15f, 0.035f), steel).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        // 操作盤（左の壁の入口寄り・腰の高さ）: ステンレスの板・上に階の表示・丸い釦 2 列
        var panelAt = new Vector3(-hw + 0.012f, 1.08f, 0.38f);
        Box(share, root, "panel-buttons", panelAt, new Vector3(0.015f, 0.46f, 0.2f), steel);
        Box(share, root, "panel-floor", panelAt + new Vector3(0.008f, 0.16f, 0f), new Vector3(0.006f, 0.07f, 0.13f), Lit(share, IntroColors.PanelDisplay));
        Box(share, root, "panel-floor-lamp", panelAt + new Vector3(0.012f, 0.16f, 0.03f), new Vector3(0.004f, 0.035f, 0.03f), Flat(share, IntroColors.PanelDisplayLamp));
        var button = LitGloss(share, IntroColors.Button, 0.4f);
        for (var r = 0; r < 4; r++)
            foreach (var c in new[] { -0.045f, 0.045f })
                Prim(share, root, PrimitiveType.Cylinder, "button", panelAt + new Vector3(0.01f, 0.06f - r * 0.07f, c), new Vector3(0.03f, 0.004f, 0.03f), button).transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
        // 戸（2 枚）。みんちりえのエレベーターホールの絵の戸を手本に、ステンレスに縦長の窓
        hall.DoorLeft = ElevatorLeaf(share, root, new Vector3(-DoorHalf / 2f, 1.05f, -0.03f), steel);
        hall.DoorRight = ElevatorLeaf(share, root, new Vector3(DoorHalf / 2f, 1.05f, -0.03f), steel);
    }

    // 鏡の層: 26 は主のカメラだけ（奥の壁・鏡）、25 は鏡のカメラだけ（朝倉の背中の影絵）
    public const int MirrorHiddenLayer = 26;
    public const int MirrorOnlyLayer = 25;
    const string MirrorHiddenPrefix = "mirror-hidden-";
    const string BackName = "person-back-shadow";

    // 鏡の板（Quad の表は -Z を向くので回さない・鏡のカメラの絵を貼る）と鏡のカメラ。板の名前 panel-back はラフ画の処理で絵のまま残る部品
    static void BuildMirror(IntroHall hall, Transform root, Vector3 center, Vector2 size)
    {
        var quad = Prim(hall.Share, root, PrimitiveType.Quad, MirrorHiddenPrefix + "panel-back", center, new Vector3(size.x, size.y, 1f), null);
        hall.MirrorTexture = new RenderTexture(256, 512, 16, RenderTextureFormat.ARGB32) { name = "intro-mirror" };
        hall.MirrorTexture.Create();
        hall.Textures.Add(hall.MirrorTexture);
        var m = Own(hall.Share, new Material(Shader.Find("Unlit/Texture")));
        m.mainTexture = hall.MirrorTexture;
        quad.GetComponent<Renderer>().sharedMaterial = m;
        // 板のメッシュは UV を毎コマ書き換えるので、組み込みの Quad を複製して持つ
        var filter = quad.GetComponent<MeshFilter>();
        var mesh = UnityEngine.Object.Instantiate(filter.sharedMesh);
        hall.Share.Owned.Add(mesh);
        filter.sharedMesh = mesh;
        hall.Mirror = filter;
        var sheen = new Texture2D(128, 256, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        for (var y = 0; y < 256; y++)
            for (var x = 0; x < 128; x++)
            {
                var u = x + y * 0.5f;
                // 照りの帯の端はなだらかに上げ下げする
                var wide = Mathf.Clamp01(1f - Mathf.Abs(u - 108f) / 12f);
                var thin = Mathf.Clamp01(1f - Mathf.Abs(u - 140f) / 4f);
                var light = Mathf.Max(wide, thin * 0.8f);
                sheen.SetPixel(x, y, Color.Lerp(IntroColors.MirrorSheenDark, IntroColors.MirrorSheenBright, light));
            }
        sheen.Apply();
        hall.Textures.Add(sheen);
        var glassMat = Own(hall.Share, new Material(Shader.Find("Unlit/Transparent")));
        glassMat.mainTexture = sheen;
        var glass = Prim(hall.Share, root, PrimitiveType.Quad, MirrorHiddenPrefix + "panel-glass", center + new Vector3(0f, 0f, -0.002f), new Vector3(size.x, size.y, 1f), glassMat);
        var cam = new GameObject("MirrorCam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = MeetingRoomBuilder.Hex(IntroColors.MirrorBack);
        cam.nearClipPlane = 0.05f; cam.farClipPlane = 30f;
        hall.MirrorCamera = cam;
    }

    // 朝倉の背中（鏡に映る側）。板の絵の形だけを使った濃い影絵（後ろ姿の絵は無い・人物の絵は今のラフ画だけ）
    static Transform BackShadow(IntroHall hall, Transform root, Transform person, Texture2D front)
    {
        var material = Own(hall.Share, new Material(Shader.Find("Unlit/Transparent")));
        if (front != null)
        {
            var src = front.GetPixels32();
            var px = new Color32[src.Length];
            for (var i = 0; i < src.Length; i++)
            {
                var row = i / front.width;
                // 上（頭）は髪の黒、下は背広の濃い灰
                var hair = row > front.height * 0.62f;
                px[i] = new Color32(hair ? (byte)58 : (byte)96, hair ? (byte)52 : (byte)100, hair ? (byte)48 : (byte)112, (byte)(src[i].a * 0.85f));
            }
            var t = new Texture2D(front.width, front.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
            t.SetPixels32(px);
            t.Apply();
            hall.Textures.Add(t);
            material.mainTexture = t;
        }
        hall.MirrorOnlyRoot = new GameObject("IntroMirrorOnly");
        var quad = Prim(hall.Share, hall.MirrorOnlyRoot.transform, PrimitiveType.Quad, BackName, person.position, person.localScale, material).transform;
        quad.gameObject.layer = MirrorOnlyLayer;
        quad.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        return quad;
    }

    // 鏡を今の主のカメラに合わせて描く（毎コマ・主のカメラを描く前に呼ぶ）。鏡のカメラは鏡の面で折り返した位置から、鏡の板の 4 隅を見る向きに置き、
    // 板の UV は 4 隅を鏡のカメラの画面に写した位置にする（斜めから見ると少し歪むが、板が小さいので試作では足りる）
    public static void UpdateMirror(IntroHall hall, Camera main)
    {
        if (hall.Mirror == null) return;
        var plane = hall.Mirror.transform;
        var n = plane.forward; // 板の表（-Z）の向き。Quad の表は transform.forward の反対
        var p0 = plane.position;
        Vector3 Reflect(Vector3 v, bool point) { var d = Vector3.Dot(point ? v - p0 : v, n); return v - 2f * d * n; }
        var cam = hall.MirrorCamera;
        var eye = Reflect(main.transform.position, true);
        cam.transform.position = eye;
        cam.transform.rotation = Quaternion.LookRotation(Reflect(main.transform.forward, false), Reflect(main.transform.up, false));
        cam.fieldOfView = main.fieldOfView;
        cam.aspect = main.aspect;
        // 鏡のカメラは壁の向こう（奥）にいるので、鏡の面より手前は描かない（近い面を鏡までの距離に）
        cam.nearClipPlane = Mathf.Max(0.05f, Mathf.Abs(Vector3.Dot(eye - p0, n)) - 0.02f);
        // 朝倉の背中は朝倉の板と同じ所に、鏡のカメラへ向けて立てる
        if (hall.AsakuraBack != null)
        {
            hall.AsakuraBack.gameObject.SetActive(hall.Asakura.gameObject.activeSelf);
            hall.AsakuraBack.position = hall.Asakura.position;
            hall.AsakuraBack.localScale = hall.Asakura.localScale;
            Face(hall.AsakuraBack, eye);
        }
        var mesh = hall.Mirror.sharedMesh;
        var verts = mesh.vertices;
        var uv = new Vector2[verts.Length];
        for (var i = 0; i < verts.Length; i++)
        {
            var v = cam.WorldToViewportPoint(plane.TransformPoint(verts[i]));
            uv[i] = new Vector2(v.x, v.y);
        }
        mesh.uv = uv;
        cam.targetTexture = hall.MirrorTexture;
        cam.Render();
        cam.targetTexture = null;
    }

    // エレベーターの戸の 1 枚（幅 0.5・高 2.1）。中ほどに縦長の窓（幅 0.12・高 0.8）。窓は板の子なので戸と一緒に動く
    static Transform ElevatorLeaf(HqMaterialShare share, Transform root, Vector3 at, Material steel)
    {
        var leaf = Box(share, root, "door-car", at, new Vector3(DoorHalf, 2.1f, 0.04f), steel).transform;
        var glass = Prim(share, leaf, PrimitiveType.Cube, "window", new Vector3(0f, 0.12f, 0f), new Vector3(0.24f, 0.38f, 1.2f), Lit(share, IntroColors.DoorWindow)).transform;
        glass.localRotation = Quaternion.identity;
        return leaf;
    }

    // 濃い灰の木目の板（縦の板目・幅 0.2 m で 4 枚の繰り返し）。写真の壁の色
    static Texture2D Planks(IntroHall hall)
    {
        const int size = 128;
        var t = new Texture2D(size, size, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat };
        var rnd = new System.Random(7);
        var px = new Color32[size * size];
        var bandShade = new float[4];
        for (var b = 0; b < 4; b++) bandShade[b] = 0.9f + (float)rnd.NextDouble() * 0.2f;
        for (var y = 0; y < size; y++)
            for (var x = 0; x < size; x++)
            {
                var band = x / (size / 4);
                var grain = Mathf.PerlinNoise(x * 0.35f + band * 13f, y * 0.05f) * 0.12f + 0.88f;
                var v = 92f * bandShade[band] * grain;
                if (x % (size / 4) == 0) v *= 0.55f;
                var g = (byte)Mathf.Clamp(v, 0f, 255f);
                px[y * size + x] = new Color32(g, g, (byte)Mathf.Clamp(v * 1.04f, 0f, 255f), 255);
            }
        t.SetPixels32(px);
        t.Apply();
        hall.Textures.Add(t);
        return t;
    }

    static Material LitTex(HqMaterialShare share, Texture tex, Vector2 tiling)
    {
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.color = Color.white;
        m.SetFloat("_Glossiness", 0.12f);
        m.mainTexture = tex;
        m.mainTextureScale = tiling;
        return m;
    }

    // 廊下: クリームの壁・木の腰板・深い緑の床（本社と同じ色）。区画ごとに天井の灯りの板、両側に部屋の扉
    static void BuildHall(IntroHall hall, Transform root)
    {
        var share = hall.Share;
        var wall = Lit(share, IntroColors.Wall);
        var wainscot = Lit(share, IntroColors.Wainscot);
        var wood = Lit(share, IntroColors.Wood);
        var frame = Lit(share, IntroColors.DoorFrame);
        float w = HallWidth, ht = HallTall;
        float x0 = -Bays * Bay, x1 = 6.2f;
        float cx = (x0 + x1) / 2f, len = x1 - x0;
        Box(share, root, "floor-hall", new Vector3(cx, -0.05f, -w / 2f), new Vector3(len, 0.1f, w), Lit(share, IntroColors.HallFloor));
        Box(share, root, "rug", new Vector3(cx, 0.003f, -w / 2f), new Vector3(len, 0.004f, w - 0.6f), Lit(share, IntroColors.Rug));
        Box(share, root, "ceiling-hall", new Vector3(cx, ht + 0.05f, -w / 2f), new Vector3(len, 0.1f, w), Lit(share, IntroColors.HallCeiling));
        Box(share, root, "wall-hall-end", new Vector3(x0 - 0.05f, ht / 2f, -w / 2f), new Vector3(0.1f, ht, w), wall);
        Box(share, root, "wall-hall-end", new Vector3(x1 + 0.05f, ht / 2f, -w / 2f), new Vector3(0.1f, ht, w), wall);
        // かご側の壁（z=0）。入口の開きを除く
        float openL = -CarHalfW, openR = CarHalfW;
        Box(share, root, "wall-hall-car", new Vector3((x0 + openL) / 2f, ht / 2f, 0.05f), new Vector3(openL - x0, ht, 0.1f), wall);
        // 右の階段の口（みんちりえのエレベーターホールの左右反転・x=4.0〜5.6）
        const float stairL = 4.0f, stairR = 5.6f, stairTop = 2.3f;
        Box(share, root, "wall-hall-car", new Vector3((openR + stairL) / 2f, ht / 2f, 0.05f), new Vector3(stairL - openR, ht, 0.1f), wall);
        Box(share, root, "wall-hall-car", new Vector3((stairR + x1) / 2f, ht / 2f, 0.05f), new Vector3(x1 - stairR, ht, 0.1f), wall);
        Box(share, root, "wall-hall-car", new Vector3((stairL + stairR) / 2f, (ht + stairTop) / 2f, 0.05f), new Vector3(stairR - stairL, ht - stairTop, 0.1f), wall);
        Box(share, root, "wall-hall-car", new Vector3(0f, (ht + CarTall) / 2f, 0.05f), new Vector3(openR - openL, ht - CarTall, 0.1f), wall);
        Box(share, root, "wainscot", new Vector3((x0 + openL) / 2f, 0.45f, -0.01f), new Vector3(openL - x0, 0.9f, 0.04f), wainscot);
        Box(share, root, "wainscot", new Vector3((openR + stairL) / 2f, 0.45f, -0.01f), new Vector3(stairL - openR, 0.9f, 0.04f), wainscot);
        Box(share, root, "wainscot", new Vector3((stairR + x1) / 2f, 0.45f, -0.01f), new Vector3(x1 - stairR, 0.9f, 0.04f), wainscot);
        BuildStairs(hall, root, stairL, stairR, stairTop);
        BuildLanding(hall, root);
        // 入口の枠
        ElevatorJamb(share, root, 0f);
        // 向かいの壁（z=-w）と腰板
        const float gapL = -0.45f, gapR = 0.45f;
        Box(share, root, "wall-hall-far", new Vector3((x0 + gapL) / 2f, ht / 2f, -w - 0.05f), new Vector3(gapL - x0, ht, 0.1f), wall);
        Box(share, root, "wall-hall-far", new Vector3((gapR + x1) / 2f, ht / 2f, -w - 0.05f), new Vector3(x1 - gapR, ht, 0.1f), wall);
        Box(share, root, "wall-hall-far", new Vector3(0f, (ht + 2.1f) / 2f, -w - 0.05f), new Vector3(gapR - gapL, ht - 2.1f, 0.1f), wall);
        Box(share, root, "wainscot", new Vector3((x0 + gapL) / 2f, 0.45f, -w + 0.01f), new Vector3(gapL - x0, 0.9f, 0.04f), wainscot);
        Box(share, root, "wainscot", new Vector3((gapR + x1) / 2f, 0.45f, -w + 0.01f), new Vector3(x1 - gapR, 0.9f, 0.04f), wainscot);
        // 区画ごとの扉（両側・区画の 3 m の所）。秘書室の扉はかごの向かい（x=0）
        for (var i = 1; i < Bays; i++)
        {
            var x = -i * Bay + 3f;
            RoomDoor(share, root, new Vector3(x, 0f, -0.02f), 1f, wood, frame);
            RoomDoor(share, root, new Vector3(x, 0f, -w + 0.02f), -1f, wood, frame);
        }
        hall.SecretaryDoor = RoomDoor(share, root, new Vector3(SecretaryDoorSpot.x, 0f, -w + 0.02f), -1f, wood, frame, true);
        // 秘書室（扉の奥・幅 2.4・奥 1.6）。扉が開くと中が見える。向かいの壁のこの区間は扉の口を開ける
        var room = new Vector3(SecretaryDoorSpot.x, 0f, -w - 0.8f);
        Box(share, root, "floor-office", room + new Vector3(0f, -0.05f, 0f), new Vector3(2.4f, 0.1f, 1.6f), Lit(share, IntroColors.HallFloor));
        Box(share, root, "ceiling-office", room + new Vector3(0f, ht + 0.05f, 0f), new Vector3(2.4f, 0.1f, 1.6f), Lit(share, IntroColors.HallCeiling));
        Box(share, root, "wall-office", room + new Vector3(0f, ht / 2f, -0.85f), new Vector3(2.4f, ht, 0.1f), wall);
        Box(share, root, "wall-office", room + new Vector3(-1.25f, ht / 2f, 0f), new Vector3(0.1f, ht, 1.6f), wall);
        Box(share, root, "wall-office", room + new Vector3(1.25f, ht / 2f, 0f), new Vector3(0.1f, ht, 1.6f), wall);
        Box(share, root, "desk-office", room + new Vector3(0.6f, 0.37f, -0.4f), new Vector3(1.0f, 0.74f, 0.55f), wood);
        Lamp(root, room + new Vector3(0f, ht - 0.2f, 0f), 3f, 1.0f);
        // 天井の灯りの板（区画ごとに 2 枚）
        var lamp = Flat(share, IntroColors.LampPanel);
        for (var i = -1; i <= Bays; i++)
            foreach (var dx in new[] { 0f, 3f })
                Box(share, root, "lamp-panel", new Vector3(-i * Bay + dx, ht - 0.01f, -w / 2f), new Vector3(0.9f, 0.02f, 0.5f), lamp);
    }

    // エレベーターの口の額縁（ステンレス・幅 0.12）と、戸の上の表示の板（暗い帯に灯り）。cx は口の中心
    static void ElevatorJamb(HqMaterialShare share, Transform root, float cx)
    {
        var steel = LitGloss(share, IntroColors.Steel, 0.6f);
        foreach (var x in new[] { -1f, 1f })
            Box(share, root, "trim-jamb", new Vector3(cx + x * (CarHalfW + 0.06f), CarTall / 2f, -0.03f), new Vector3(0.12f, CarTall, 0.06f), steel);
        Box(share, root, "trim-jamb", new Vector3(cx, CarTall + 0.06f, -0.03f), new Vector3(CarHalfW * 2f + 0.24f, 0.12f, 0.06f), steel);
        Box(share, root, "panel-floor", new Vector3(cx, CarTall + 0.27f, -0.02f), new Vector3(0.9f, 0.22f, 0.04f), LitGloss(share, IntroColors.LandingPanel, 0.4f));
        Box(share, root, "panel-floor-lamp", new Vector3(cx, CarTall + 0.27f, -0.045f), new Vector3(0.6f, 0.05f, 0.01f), Flat(share, IntroColors.LandingPanelLamp));
    }

    // 2 基目のエレベーター（戸は閉じたまま・かごは無い）と、2 基の間の呼びボタン（みんちりえの絵の左右反転）
    static void BuildLanding(IntroHall hall, Transform root)
    {
        var share = hall.Share;
        var steel = LitGloss(share, IntroColors.Steel, 0.6f);
        const float second = 2.25f;
        ElevatorJamb(share, root, second);
        ElevatorLeaf(share, root, new Vector3(second - DoorHalf / 2f, 1.05f, -0.02f), steel);
        ElevatorLeaf(share, root, new Vector3(second + DoorHalf / 2f, 1.05f, -0.02f), steel);
        foreach (var x in new[] { -1f, 1f })
            Box(share, root, "trim-car-front", new Vector3(second + x * (DoorHalf + (CarHalfW - DoorHalf) / 2f), 1.15f, -0.015f), new Vector3(CarHalfW - DoorHalf, 2.3f, 0.02f), steel);
        var call = new Vector3(second / 2f, 1.1f, -0.015f);
        Box(share, root, "panel-buttons", call, new Vector3(0.12f, 0.2f, 0.02f), steel);
        foreach (var dy in new[] { 0.04f, -0.04f })
            Prim(share, root, PrimitiveType.Cylinder, "button", call + new Vector3(0f, dy, -0.012f), new Vector3(0.035f, 0.004f, 0.035f), LitGloss(share, IntroColors.Button, 0.4f)).transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
    }

    // 階段（口の奥へ上る 10 段・幅 1.4）と、暗い吹き抜けの壁、ステンレスの手すり。みんちりえの絵の階段の感じ（左右反転）
    static void BuildStairs(IntroHall hall, Transform root, float left, float right, float top)
    {
        var share = hall.Share;
        var dark = Lit(share, IntroColors.StairWall);
        var step = Lit(share, IntroColors.StairStep);
        var steel = LitGloss(share, IntroColors.Steel, 0.6f);
        float w = right - left, cx = (left + right) / 2f;
        const int steps = 10;
        const float rise = 0.17f, run = 0.28f;
        for (var i = 0; i < steps; i++)
            Box(share, root, "stair-step", new Vector3(cx, rise * (i + 0.5f), 0.35f + run * (i + 0.5f)), new Vector3(w - 0.1f, rise * (i + 1), run), step);
        var depth = 0.35f + run * steps + 0.6f;
        Box(share, root, "wall-stair", new Vector3(left - 0.05f, 2.2f, depth / 2f), new Vector3(0.1f, 4.4f, depth), dark);
        Box(share, root, "wall-stair", new Vector3(right + 0.05f, 2.2f, depth / 2f), new Vector3(0.1f, 4.4f, depth), dark);
        Box(share, root, "wall-stair", new Vector3(cx, 2.2f, depth + 0.05f), new Vector3(w + 0.2f, 4.4f, 0.1f), dark);
        Box(share, root, "floor-stair", new Vector3(cx, -0.05f, 0.2f), new Vector3(w, 0.1f, 0.5f), step);
        Box(share, root, "ceiling-stair", new Vector3(cx, 4.45f, depth / 2f), new Vector3(w + 0.2f, 0.1f, depth), dark);
        // 手すり（右の壁沿いに段と平行・高さ 0.85）と、口の脇の縦の柱
        var a = new Vector3(right - 0.12f, 0.85f + rise * 0.5f, 0.35f);
        var b = new Vector3(right - 0.12f, 0.85f + rise * (steps - 0.5f), 0.35f + run * steps);
        var mid = (a + b) / 2f;
        var rail = Prim(share, root, PrimitiveType.Cylinder, "rail", mid, new Vector3(0.04f, (b - a).magnitude / 2f, 0.04f), steel).transform;
        rail.localRotation = Quaternion.FromToRotation(Vector3.up, (b - a).normalized);
        Box(share, root, "rail-post", new Vector3(right - 0.12f, 0.45f, 0.38f), new Vector3(0.04f, 0.9f, 0.04f), steel);
        Lamp(root, new Vector3(cx, 3.6f, depth / 2f), 4f, 0.6f);
    }

    // 部屋の扉（幅 0.9・高 2.1）。facing は廊下へ向く側（+1 は -Z 向きの面が廊下・かご側の壁、-1 は向かいの壁）。扉の板の根を返す（蝶番は左の縁）
    static Transform RoomDoor(HqMaterialShare share, Transform root, Vector3 at, float facing, Material wood, Material frame, bool hingeRight = false)
    {
        var inward = -0.04f * facing;
        var side = hingeRight ? -1f : 1f;
        Box(share, root, "door-frame", at + new Vector3(-0.49f, 1.07f, inward), new Vector3(0.08f, 2.14f, 0.06f), frame);
        Box(share, root, "door-frame", at + new Vector3(0.49f, 1.07f, inward), new Vector3(0.08f, 2.14f, 0.06f), frame);
        Box(share, root, "door-frame", at + new Vector3(0f, 2.14f, inward), new Vector3(1.06f, 0.08f, 0.06f), frame);
        var hinge = new GameObject("door-hinge").transform;
        hinge.SetParent(root, false);
        hinge.localPosition = at + new Vector3(-0.45f * side, 0f, inward * 0.5f);
        Box(share, hinge, "door", new Vector3(0.45f * side, 1.05f, 0f), new Vector3(0.9f, 2.1f, 0.04f), wood);
        Box(share, hinge, "door-knob", new Vector3(0.8f * side, 1.0f, -0.03f * facing), new Vector3(0.06f, 0.06f, 0.04f), Lit(share, IntroColors.DoorKnob));
        Box(share, root, "nameplate-face", at + new Vector3(0.62f, 1.55f, inward), new Vector3(0.22f, 0.08f, 0.02f), Lit(share, IntroColors.Nameplate));
        return hinge;
    }

    static void Lamp(Transform root, Vector3 at, float range, float intensity)
    {
        var l = new GameObject("Lamp").AddComponent<Light>();
        l.transform.SetParent(root, false);
        l.transform.localPosition = at;
        l.type = LightType.Point; l.range = range; l.intensity = intensity; l.color = MeetingRoomBuilder.Hex(IntroColors.LampLight); l.shadows = LightShadows.None;
    }

    // 人の板を足元の点 spot に立てる（板の高さは Person で決めた localPosition.y を保つ）
    public static void Place(Transform person, Vector3 spot)
    {
        var p = person.localPosition;
        person.localPosition = new Vector3(spot.x, p.y, spot.z);
    }

    // 板をカメラへ向ける（縦の軸の回りだけ）
    public static void Face(Transform person, Vector3 eye)
    {
        var d = person.position - eye;
        d.y = 0f;
        if (d.sqrMagnitude > 1e-6f) person.rotation = Quaternion.LookRotation(d, Vector3.up);
    }

    static Transform Person(IntroHall hall, Transform root, string name, Material material, Texture2D picture, float chin)
    {
        var quad = Prim(hall.Share, root, PrimitiveType.Quad, name, Vector3.zero, Vector3.one, material).transform;
        var renderer = quad.GetComponent<Renderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        hall.Plates.Add(renderer);
        material.mainTexture = picture;
        if (picture == null)
        {
            quad.gameObject.SetActive(false);
            return quad;
        }
        var w = picture.width * PlateMeter;
        var h = picture.height * PlateMeter;
        var bottom = chin - (picture.height - ChinRow) * PlateMeter;
        quad.localScale = new Vector3(w, h, 1f);
        quad.localPosition = new Vector3(0f, bottom + h / 2f, 0f);
        return quad;
    }

    // 人の板の絵を替える（秘書の顔はシードから組むので、組めたら替える）。高さはあごの行で合わせ直す。picture は写したら呼び手が捨ててよい
    public static void SetPlate(IntroHall hall, Transform person, Texture2D picture)
    {
        var made = Plate(hall, picture);
        var renderer = person.GetComponent<Renderer>();
        renderer.sharedMaterial.mainTexture = made;
        var chin = person == hall.Asakura ? AsakuraChin : SecretaryChin;
        var w = made.width * PlateMeter;
        var h = made.height * PlateMeter;
        var bottom = chin - (made.height - ChinRow) * PlateMeter;
        person.localScale = new Vector3(w, h, 1f);
        person.localPosition = new Vector3(person.localPosition.x, bottom + h / 2f, person.localPosition.z);
    }

    // 透明な画素の RGB を白にして写す（IpoCeremonyBuilder.Plate と同じ扱い）
    static Texture2D Plate(IntroHall hall, Texture2D source)
    {
        if (source == null) return null;
        var pixels = source.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
            if (pixels[i].a == 0) pixels[i] = new Color32(255, 255, 255, 0);
        var t = new Texture2D(source.width, source.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, filterMode = FilterMode.Trilinear };
        t.SetPixels32(pixels);
        t.Apply();
        hall.Textures.Add(t);
        return t;
    }

    static GameObject Prim(HqMaterialShare share, Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material m)
        => HqRoomBuilder.Prim(type, name, parent, pos, scale, m, Vector2.one);

    static GameObject Box(HqMaterialShare share, Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Prim(share, parent, PrimitiveType.Cube, name, pos, size, m);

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

    static Material Flat(HqMaterialShare share, string hex)
    {
        var m = Own(share, new Material(Shader.Find("Unlit/Color")));
        m.color = MeetingRoomBuilder.Hex(hex);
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

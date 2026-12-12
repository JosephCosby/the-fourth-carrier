using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

// 根拠: 撮影用の旧コードの Build・Person と、そこから呼ぶ部品を実行中の C# に写した。寸法・色・光・材質・模様の値は元と同じ。
// Editor の場面作成・ShaderUtil・撮影（Capture・Shoot）は写していない（HqRoomView が持つ）。
public sealed class HqPreset
{
    public float CamY, Pitch, Fov, Yaw;
    public float DeskX, DeskZ0, DeskZ1, DeskW, DeskRot, BackZ, WinY0;

    // 根拠: 撮影用の旧コードの Preset("p1")
    public static readonly HqPreset P1 = new HqPreset { CamY = 1.2f, Pitch = 20f, Fov = 50f, Yaw = 0f, DeskX = -0.3f, DeskZ0 = 0.3f, DeskZ1 = 2.15f, DeskW = 3.4f, DeskRot = 0f, BackZ = 6.2f, WinY0 = 0.85f };

    // 根拠: 撮影用の旧コードの Preset("p2")
    public static readonly HqPreset P2 = new HqPreset { CamY = 1.3f, Pitch = 5f, Fov = 50f, Yaw = 0f, DeskX = -0.3f, DeskZ0 = 0.3f, DeskZ1 = 2.15f, DeskW = 3.4f, DeskRot = 0f, BackZ = 6.2f, WinY0 = 0.85f };
}

public readonly struct HqEnvironment
{
    public readonly AmbientMode Mode;
    public readonly Color Sky;
    public readonly Color Equator;
    public readonly Color Ground;
    public readonly bool Fog;
    public readonly Material Skybox;

    public HqEnvironment(AmbientMode mode, Color sky, Color equator, Color ground, bool fog, Material skybox)
    {
        Mode = mode;
        Sky = sky;
        Equator = equator;
        Ground = ground;
        Fog = fog;
        Skybox = skybox;
    }
}

public sealed class HqRoom
{
    public GameObject Root;
    public Camera Camera;
    public Light LampLight;
    public Transform Person;
    public Transform PersonShadow;
    public Texture2D PersonFade;
    public Color32[] PersonPixels;
    public Vector3 PersonBaseScale;
    public float PersonHeight;
    public float PersonBottom;
    // 久世の板（Build で作る）と、今貼っている人の鍵（null は久世）
    public HqPlate Kuze;
    public string PersonKey;
    // 測定用（rt3dfade）: FadeByShader のとき人の板の材質に、毎コマの a を _Alpha で入れる
    public Material PersonMaterial;
    public bool FadeByShader;
    // 測定用（rt3dshare）: 材質の共有の数えと、Dispose で解放する材質・メッシュ
    public HqMaterialShare Share;
}

// 人の板 1 枚ぶん。Fade は材質に貼る絵（縮小の mipmap つき）。Pixels は透明度を掛けて貼り直す元の画素（FadeByShader でない道）
public sealed class HqPlate
{
    public Texture2D Fade;
    public Color32[] Pixels;
    public float Height;
    public float Bottom;
    public Vector3 BaseScale;
}

// 測定用（rt3dshare）: 1 回の Build の間だけ使う。キーが同じ材質を 1 つにまとめる
// Requests は部品の要求の数（共有しなければ作られる数）、Made は実際に new した数
public sealed class HqMaterialShare
{
    public readonly Dictionary<(string, Texture, Color, float, Vector2), Material> Cache = new Dictionary<(string, Texture, Color, float, Vector2), Material>();
    public readonly List<UnityEngine.Object> Owned = new List<UnityEngine.Object>();
    public int Requests, Made, MeshesCopied;
}

public static class HqRoomBuilder
{
    // 縦横比（cam.aspect）だけに使う。描画の大きさは HqRoomView.TargetWidth（既定 960）で、高さは TargetWidth * 9 / 16 のため比は 16:9 のまま
    const int W = 1920, H = 1080;
    const float RoomW = 7f, RoomH = 3.2f;

    // 画面側の物と混ざらないよう、部屋の物・光・カメラはこの layer だけに置く（Unity の Project 設定の layer 表で 6〜31 は名前が無く空き）
    public const int RoomLayer = 31;

    // 測定用（URL の語 rt3dshare・rt3dfade・rt3dnofill）。HqProposalView.TryEnableRoom3D が Build の前に入れる。無ければ何も変えない
    public static bool ShareMaterials;
    public static bool FadeByShader;
    public static bool FillOff;

    // rt3dshare のときだけ Build の間に入る。部品関数が材質を共有する先
    internal static HqMaterialShare _share;

    // 根拠: 撮影時の環境（撮影用の旧コードの Build が設定していた RenderSettings）。画面全体の環境を変えないよう、部屋を描く間だけ当てて戻す
    public static HqEnvironment SaveEnvironment()
    {
        return new HqEnvironment(RenderSettings.ambientMode, RenderSettings.ambientSkyColor, RenderSettings.ambientEquatorColor, RenderSettings.ambientGroundColor, RenderSettings.fog, RenderSettings.skybox);
    }

    public static void ApplyEnvironment()
    {
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = Hex("#EDE6D8");
        RenderSettings.ambientEquatorColor = Hex("#CFC4B0");
        RenderSettings.ambientGroundColor = Hex("#7A6E60");
    }

    public static void RestoreEnvironment(HqEnvironment saved)
    {
        RenderSettings.skybox = saved.Skybox;
        RenderSettings.fog = saved.Fog;
        RenderSettings.ambientMode = saved.Mode;
        RenderSettings.ambientSkyColor = saved.Sky;
        RenderSettings.ambientEquatorColor = saved.Equator;
        RenderSettings.ambientGroundColor = saved.Ground;
    }

    // 根拠: Editor 版の Tag（scratch の PNG を読む）の実行版。Resources/Room3D/<name>.png.bytes（PNG のバイト列のまま）を読む
    // meeting-person-<鍵> は、顔の合成が ON で席のある人なら組んだ絵から作った板（FaceArt.PlateOf）。返らなければ焼き込みの板
    public static Texture2D LoadRuntimeTag(string name)
    {
        const string personPrefix = "meeting-person-";
        if (name.StartsWith(personPrefix, StringComparison.Ordinal))
        {
            var made = FaceArt.PlateOf(name.Substring(personPrefix.Length));
            if (made != null) return made;
        }
        var asset = Resources.Load<TextAsset>("Room3D/" + name + ".png");
        if (asset == null) throw new InvalidOperationException("Resources に無い: Room3D/" + name + ".png");
        var t = new Texture2D(2, 2, TextureFormat.RGB24, true);
        t.LoadImage(asset.bytes);
        return t;
    }

    // 部屋の layer だけを、画面側の有効なカメラと既存のライトから外す（部屋の内側のライトは部屋の layer だけを照らす）
    public static void ExcludeLayerFromScene(Transform roomRoot)
    {
        var bit = 1 << RoomLayer;
        foreach (var camera in Camera.allCameras) camera.cullingMask &= ~bit;
        foreach (var light in UnityEngine.Object.FindObjectsByType<Light>(FindObjectsSortMode.None))
        {
            if (roomRoot != null && light.transform.IsChildOf(roomRoot)) continue;
            light.cullingMask &= ~bit;
        }
    }

    // 根拠: 撮影用の旧コードの Build(c, true)。layer は部屋の物・光・カメラの全部に付け、シーンの他の物と混ざらないようにする
    public static HqRoom Build(HqPreset c, int layer, Func<string, Texture2D> load)
    {
        var room = new HqRoom();
        room.Root = new GameObject("Room");
        var share = ShareMaterials ? new HqMaterialShare() : null;
        _share = share;
        try
        {
            BuildInto(room, c, layer, load);
        }
        catch
        {
            // 組みかけの物を残すと layer 0 のまま本体カメラに映り、ライトは全レイヤーを照らす。Destroy は遅れて効くので先に止める
            room.Root.SetActive(false);
            UnityEngine.Object.Destroy(room.Root);
            if (share != null) foreach (var owned in share.Owned) UnityEngine.Object.Destroy(owned);
            throw;
        }
        finally
        {
            _share = null;
            if (share != null) share.Cache.Clear();
        }
        room.Share = share;
        return room;
    }

    static void BuildInto(HqRoom room, HqPreset c, int layer, Func<string, Texture2D> load)
    {
        var root = room.Root.transform;
        float bz = c.BackZ, hw = RoomW / 2f;
        // 会議室と同じ色: 壁はクリーム、腰板は明るい木、床は深い緑
        var wall = Noise(Hex("#EFE6CF"), 0.04f, 1);
        var ceil = Noise(Hex("#F4F0E6"), 0.03f, 2);
        var wood = Grain(Hex("#A07A4E"), 3, false);
        var deskWood = Grain(Hex("#8A5E3A"), 4, true);
        var floor = Felt(Hex("#3E5A4E"), 5);
        var rug = Noise(Hex("#2C4136"), 0.05f, 6);
        var dark = Noise(Hex("#2A2D33"), 0.03f, 7);
        var leather = Noise(Hex("#2A2A30"), 0.04f, 8);
        var paper = Noise(Hex("#F1EBDD"), 0.03f, 9);
        var metal = Noise(Hex("#B9B4A8"), 0.03f, 10);
        var leaf = Noise(Hex("#4F7D4C"), 0.08f, 11);
        var pot = Noise(Hex("#B5653F"), 0.04f, 12);
        var books = new[] { Noise(Hex("#8E2F2B"), 0.05f, 13), Noise(Hex("#2F4A6E"), 0.05f, 14), Noise(Hex("#C9A34A"), 0.05f, 15), Noise(Hex("#3E6E5E"), 0.05f, 16), Noise(Hex("#E3DCCB"), 0.05f, 17) };

        // 始まりの演出の部屋（IntroSpace）は前の壁を下げた分だけ床・天井・左右の壁・腰板を伸ばす。別の箱で継ぎ足すと継ぎ目にラフ画の線が出てちらついた（人の指摘）
        float zf = IntroSpace ? IntroFrontZ : -0.2f, zw = IntroSpace ? IntroFrontZ : 0f;
        float fl = bz + 0.2f - zf, fc = (zf + bz + 0.2f) / 2f, wl = bz - zw, wc = (zw + bz) / 2f;
        Box(root, "floor", V(0, -0.05, fc), V(RoomW + 0.2, 0.1, fl), floor, true);
        Box(root, "ceiling", V(0, RoomH + 0.025, fc), V(RoomW + 0.2, 0.05, fl), ceil, true);
        Box(root, "wall-left", V(-hw - 0.05, RoomH / 2, fc), V(0.1, RoomH + 0.1, fl), wall, false);
        Box(root, "wall-right", V(hw + 0.05, RoomH / 2, fc), V(0.1, RoomH + 0.1, fl), wall, false);
        Box(root, "wall-front", V(0, RoomH / 2, IntroSpace ? IntroFrontZ - 0.05f : -0.35), V(RoomW + 0.2, RoomH + 0.1, 0.1), wall, false);
        if (IntroSpace) IntroBack(root, wall, ceil, floor, wood, deskWood, books, leaf, pot, paper);

        // 奥の壁は窓の口を開ける。窓は左寄りの大きな 1 枚（右は人が立つので壁を残す）
        float wx0 = -1.9f, wx1 = 0.2f, wy0 = c.WinY0, wy1 = 2.75f;
        Box(root, "back-left", V((-hw + wx0) / 2 - 0.1, RoomH / 2, bz + 0.05), V(wx0 + hw + 0.2, RoomH + 0.1, 0.1), wall, false);
        Box(root, "back-right", V((wx1 + hw) / 2 + 0.1, RoomH / 2, bz + 0.05), V(hw - wx1 + 0.2, RoomH + 0.1, 0.1), wall, false);
        Box(root, "back-below", V((wx0 + wx1) / 2, wy0 / 2, bz + 0.05), V(wx1 - wx0, wy0, 0.1), wall, false);
        Box(root, "back-above", V((wx0 + wx1) / 2, (wy1 + RoomH + 0.05f) / 2, bz + 0.05), V(wx1 - wx0, RoomH + 0.05f - wy1, 0.1), wall, false);
        float fz = bz - 0.05f;
        Box(root, "sill", V((wx0 + wx1) / 2, wy0 + 0.02, bz - 0.12), V(wx1 - wx0 + 0.2, 0.04, 0.3), wood, true);
        Box(root, "frame-top", V((wx0 + wx1) / 2, wy1 - 0.03, fz), V(wx1 - wx0, 0.06, 0.08), wood, false);
        Box(root, "frame-l", V(wx0 + 0.03, (wy0 + wy1) / 2, fz), V(0.06, wy1 - wy0, 0.08), wood, false);
        Box(root, "frame-r", V(wx1 - 0.03, (wy0 + wy1) / 2, fz), V(0.06, wy1 - wy0, 0.08), wood, false);
        for (int i = 1; i < 3; i++) Box(root, "mullion", V(wx0 + (wx1 - wx0) * i / 3f, (wy0 + wy1) / 2, fz), V(0.05, wy1 - wy0, 0.06), wood, false);
        Box(root, "transom", V((wx0 + wx1) / 2, wy0 + (wy1 - wy0) * 0.68f, fz), V(wx1 - wx0, 0.05, 0.06), wood, false);
        Outside(root, bz, (wx0 + wx1) / 2);
        Blinds(root, (wx0 + wx1) / 2, wx1 - wx0, wy0, wy1, bz);

        Box(root, "wainscot-left", V(-hw + 0.01, 0.45, wc), V(0.02, 0.9, wl), wood, false);
        Box(root, "wainscot-right", V(hw - 0.01, 0.45, wc), V(0.02, 0.9, wl), wood, false);
        Box(root, "wainscot-back-l", V((-hw + wx0) / 2, 0.45, bz - 0.01), V(wx0 + hw, 0.9, 0.02), wood, false);
        Box(root, "wainscot-back-r", V((wx1 + hw) / 2, 0.45, bz - 0.01), V(hw - wx1, 0.9, 0.02), wood, false);
        Box(root, "wainscot-back-m", V((wx0 + wx1) / 2, Mathf.Min(0.9f, wy0) / 2, bz - 0.01), V(wx1 - wx0, Mathf.Min(0.9f, wy0), 0.02), wood, false);
        Box(root, "panel-back", V((wx1 + hw) / 2, RoomH / 2, bz - 0.026), V(hw - wx1, RoomH, 0.012), Planks(Hex("#9A6A44"), 61), false);
        Box(root, "wainscot-cap-l", V(-hw + 0.02, 0.91, wc), V(0.05, 0.03, wl), deskWood, true);
        Box(root, "wainscot-cap-r", V(hw - 0.02, 0.91, wc), V(0.05, 0.03, wl), deskWood, true);
        Box(root, "mold-l", V(-hw + 0.03, RoomH - 0.06, wc), V(0.06, 0.12, wl), ceil, false);
        Box(root, "mold-r", V(hw - 0.03, RoomH - 0.06, wc), V(0.06, 0.12, wl), ceil, false);
        Box(root, "mold-b", V(0, RoomH - 0.06, bz - 0.03), V(RoomW, 0.12, 0.06), ceil, false);
        var lampPanel = Unlit(Hex("#FFF6E0"));
        for (int i = 0; i < 2; i++)
            Prim(PrimitiveType.Cube, "ceil-light", root, V(-1.2 + i * 2.4, RoomH - 0.015, Mathf.Max(1.6f, bz * 0.45f)), V(1.2, 0.03, 0.6), lampPanel);

        // 左の壁: 本棚と額。右の壁: 扉・額・観葉植物（人の立つ所の奥）
        float shelfZ = Mathf.Min(bz - 1.2f, 3.2f);
        Bookshelf(root, V(-hw + 0.22, 0, shelfZ), deskWood, books);
        Frame(root, V(-hw + 0.03, 2.0, Mathf.Max(1.3f, shelfZ - 1.6f)), 1f, wood, paper, leaf);
        Door(root, V(hw - 0.03, 0, bz - 1.0f), deskWood, metal);
        Frame(root, V(hw - 0.03, 1.9, Mathf.Min(bz - 2.4f, 2.6f)), -1f, wood, paper, pot);
        Plant(root, V(hw - 0.4, 0, bz - 0.5f), pot, leaf);
        float crH = Mathf.Min(0.66f, c.WinY0 - 0.05f), crX = (wx0 + wx1) / 2, crZ = bz - 0.24f;
        var crWood = Grain(Hex("#5A3A26"), 70, true);
        Box(root, "cred-body", V(crX, crH / 2 + 0.03, crZ), V(2.4, crH - 0.06, 0.42), crWood, false);
        Box(root, "cred-top", V(crX, crH + 0.01, crZ), V(2.44, 0.04, 0.46), Grain(Hex("#6B4630"), 71, true), true);
        Box(root, "cred-plinth", V(crX, 0.03, crZ - 0.01), V(2.3, 0.06, 0.38), dark, false);
        for (int i = -1; i <= 2; i++)
            Box(root, "cred-line", V(crX + i * 0.6 - 0.3, crH / 2 + 0.03, crZ - 0.213), V(0.008, crH - 0.12, 0.004), dark, false);
        Orchid(root, V(crX + 0.55, crH + 0.03, crZ), leaf, Noise(Hex("#F4F1EA"), 0.02f, 62), Noise(Hex("#B08D3C"), 0.04f, 33), Noise(Hex("#C86AA0"), 0.03f, 63));
        Box(root, "nameplate", V(crX + 0.02, crH + 0.06, crZ - 0.1), V(0.38, 0.08, 0.05), wood, false, true);
        Prim(PrimitiveType.Quad, "nameplate-face", root, V(crX + 0.02, crH + 0.06, crZ - 0.1 - 0.0255), V(0.35, 0.07, 1), MatOwn(Tag(load, "nameplate"), Vector2.one));
        Trophy(root, V(crX - 0.85, crH + 0.03, crZ), Noise(Hex("#C9A34A"), 0.03f, 45));
        Shield(root, V(crX - 0.45, crH + 0.03, crZ), wood, Noise(Hex("#C9A34A"), 0.03f, 46));
        // 社長室の物: 壁の時計・社章・額・掛け軸、応接のソファと低いテーブル、本棚の上のトロフィーと盾
        var gold2 = Noise(Hex("#C9A34A"), 0.03f, 40);
        Clock(root, V(1.98, 1.58, bz), dark, ceil);
        Certificate(root, V(1.4, 1.38, bz), wood, paper, dark, gold2);
        Box(root, "scroll-frame", V(0.62, 1.25, bz - 0.03), V(0.46, 1.16, 0.04), deskWood, false, true);
        Prim(PrimitiveType.Quad, "scroll", root, V(0.62, 1.25, bz - 0.0555f), V(0.36, 0.99, 1), MatOwn(Tag(load, "scroll"), Vector2.one));
        Box(root, "pic-frame", V(2.7, 1.45, bz - 0.03), V(0.95, 0.65, 0.04), wood, false);
        Box(root, "pic-sky", V(2.7, 1.56, bz - 0.055), V(0.85, 0.34, 0.02), Noise(Hex("#9CC3E0"), 0.02f, 42), false);
        Box(root, "pic-hill", V(2.7, 1.3, bz - 0.055), V(0.85, 0.22, 0.02), leaf, false);
        Prim(PrimitiveType.Cylinder, "pic-sun", root, V(2.95, 1.6, bz - 0.07), V(0.1, 0.005, 0.1), Mat(gold2)).transform.rotation = Quaternion.Euler(90, 0, 0);
        var hide2 = Noise(Hex("#3A2B24"), 0.04f, 43);
        Sofa(root, V(1.1, 0, bz - 0.5f), 0f, hide2, 2);
        Box(root, "lounge-rug", V(1.1, 0.008, bz - 1.4f), V(2.3, 0.012, 1.7), Noise(Hex("#CBBFA6"), 0.04f, 65), true);
        Box(root, "lounge-rug-edge", V(1.1, 0.006, bz - 1.4f), V(2.38, 0.012, 1.78), Noise(Hex("#7B6A4A"), 0.04f, 66), true);
        LowTable(root, V(1.1, 0, bz - 1.5f), deskWood, wood, paper, books[1]);
        Plant(root, V(-hw + 0.5, 0, Mathf.Max(1.4f, shelfZ - 2.5f)), pot, leaf);

        // 社長の机（回すときは机ごと 1 つの親に入れる）
        var desk = new GameObject("Desk").transform;
        desk.SetParent(root, false);
        float dz = (c.DeskZ0 + c.DeskZ1) / 2f, dd = c.DeskZ1 - c.DeskZ0, dw = c.DeskW, dh = 0.74f;
        desk.position = V(c.DeskX, 0, dz);
        desk.rotation = Quaternion.Euler(0, c.DeskRot, 0);
        Box(desk, "top", V(0, dh - 0.03, 0), V(dw, 0.06, dd), deskWood, true);
        Box(desk, "top-edge", V(0, dh - 0.065, 0), V(dw - 0.04, 0.02, dd - 0.04), wood, true);
        Box(desk, "front-panel", V(0, dh * 0.55, -dd / 2 + 0.06), V(dw - 0.2, dh - 0.2, 0.03), wood, false);
        Box(desk, "leg-l", V(-dw / 2 + 0.08, dh / 2 - 0.03, 0), V(0.1, dh - 0.06, dd - 0.1), wood, false);
        Box(desk, "leg-r", V(dw / 2 - 0.08, dh / 2 - 0.03, 0), V(0.1, dh - 0.06, dd - 0.1), wood, false);
        Box(desk, "drawers", V(dw / 2 - 0.32, dh / 2 - 0.1, 0), V(0.5, dh - 0.22, dd - 0.14), wood, false);
        // 机の上: 吸取紙（革）・卓上ランプ・ペン立て・マグ・電話・名札
        float bw = Mathf.Min(1.4f, dw - 0.5f);
        float bz0 = Mathf.Min(-0.1f, 0.87f - dz);
        // 革の敷物: 厚み 3cm の茶の縁と、濃い緑の面、金の細い線
        var hide = Noise(Hex("#1E1E22"), 0.04f, 30);
        var stitch = Noise(Hex("#B9A98A"), 0.03f, 35);
        var gold = Noise(Hex("#C9A34A"), 0.03f, 31);
        Box(desk, "blotter", V(0, dh + 0.015, bz0), V(bw, 0.03, 0.55), hide, true);
        Box(desk, "blotter-inner", V(0, dh + 0.031, bz0), V(bw - 0.12, 0.004, 0.43), leather, true);
        Box(desk, "gold-n", V(0, dh + 0.034, bz0 + 0.2), V(bw - 0.1, 0.002, 0.006), stitch, true);
        Box(desk, "gold-s", V(0, dh + 0.034, bz0 - 0.2), V(bw - 0.1, 0.002, 0.006), stitch, true);
        Box(desk, "gold-l", V(-bw / 2 + 0.05, dh + 0.034, bz0), V(0.006, 0.002, 0.4), stitch, true);
        Box(desk, "gold-r", V(bw / 2 - 0.05, dh + 0.034, bz0), V(0.006, 0.002, 0.4), stitch, true);
        // 決裁の箱（未決・既決の 2 段）。紙の束が重なる左側に置く
        float lzq = dd / 2 - 0.3f;
        Tray(desk, V(Mathf.Max(-dw / 2 + 0.3f, -1.0f) + 0.55f, dh, lzq - 0.2), 0f, paper, dark, Tag(load, "tag-pending"));
        Tray(desk, V(Mathf.Max(-dw / 2 + 0.3f, -1.0f) + 0.55f, dh, lzq - 0.2), 0.11f, paper, dark, Tag(load, "tag-done"));
        float lx = Mathf.Max(-dw / 2 + 0.3f, -1.0f), lzp = dd / 2 - 0.3f, hx = Mathf.Min(dw / 2, 1.3f);
        var brassM = MatG(Noise(Hex("#B08D3C"), 0.04f, 33), 0.5f);
        Cyl(desk, "lamp-base", V(lx, dh + 0.02, lzp), 0.09, 0.04, brassM);
        Cyl(desk, "lamp-stem", V(lx, dh + 0.15, lzp), 0.012, 0.22, brassM);
        HalfCyl(desk, "lamp-shade", V(lx, dh + 0.27, lzp), 0.1f, 0.3f, MatG(Noise(Hex("#1F5A3E"), 0.03f, 20), 0.3f));
        Prim(PrimitiveType.Sphere, "lamp-bulb", desk, V(lx, dh + 0.26, lzp), V(0.05, 0.05, 0.05), Unlit(Hex("#FFE9B8")));
        var lampLight = new GameObject("lamp-light").AddComponent<Light>();
        lampLight.transform.SetParent(desk, false);
        lampLight.transform.localPosition = V(lx, dh + 0.24, lzp);
        lampLight.type = LightType.Point;
        lampLight.color = Hex("#FFD79A"); lampLight.intensity = 1.8f; lampLight.range = 2.2f; lampLight.shadows = LightShadows.Soft;
        room.LampLight = lampLight;
        Cyl(desk, "pen-cup", V(hx - 0.25, dh + 0.06, lzp), 0.045, 0.12, Mat(Noise(Hex("#2F4A6E"), 0.04f, 21)));
        for (int i = 0; i < 3; i++) Beam(desk, V(hx - 0.25 + (i - 1) * 0.015, dh + 0.12, lzp), V(hx - 0.25 + (i - 1) * 0.04, dh + 0.24, lzp + (i - 1) * 0.02), 0.01, Mat(i == 1 ? paper : dark));
        Cyl(desk, "mug", V(hx - 0.55, dh + 0.05, -0.05), 0.04, 0.09, Mat(paper));
        Phone(desk, V(hx - 0.85, dh, lzp - 0.1), dark, metal);
        // 敷物は床に馴染む暗い緑に、くすんだ金の縁
        Box(desk, "rug", V(0, 0.006, -0.4), V(dw + 1.4, 0.012, dd + 1.4), rug, true);
        float rw = dw + 1.4f, rd = dd + 1.4f;
        gold = Noise(Hex("#5E5A3C"), 0.03f, 32);
        Box(desk, "rug-edge-n", V(0, 0.008, -0.4 + rd / 2 - 0.05), V(rw - 0.1, 0.012, 0.04), gold, true);
        Box(desk, "rug-edge-s", V(0, 0.008, -0.4 - rd / 2 + 0.05), V(rw - 0.1, 0.012, 0.04), gold, true);
        Box(desk, "rug-edge-l", V(-rw / 2 + 0.05, 0.008, -0.4), V(0.04, 0.012, rd - 0.1), gold, true);
        Box(desk, "rug-edge-r", V(rw / 2 - 0.05, 0.008, -0.4), V(0.04, 0.012, rd - 0.1), gold, true);

        // 光: 窓から差す太陽（影つき）と、壁を見せる弱い補助光
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.transform.SetParent(root, false);
        sun.type = LightType.Directional; sun.color = Hex("#FFD3A0"); sun.intensity = 1.25f;
        sun.shadows = LightShadows.Soft; sun.shadowStrength = 0.7f;
        sun.transform.rotation = Quaternion.LookRotation(V(0.38, -0.5, -0.78));
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(root, false);
        fill.type = LightType.Directional; fill.color = Hex("#F2E6D2"); fill.intensity = 0.45f; fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.LookRotation(V(0.15, -0.35, 1));
        // 測定用（rt3dnofill）: 補助光を切る（出荷しない）
        if (FillOff) fill.enabled = false;

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.transform.position = V(0, c.CamY, 0);
        cam.transform.rotation = Quaternion.Euler(c.Pitch, c.Yaw, 0);
        cam.fieldOfView = c.Fov; cam.nearClipPlane = 0.05f; cam.farClipPlane = 200f; cam.aspect = W / (float)H;
        cam.clearFlags = CameraClearFlags.SolidColor; cam.backgroundColor = Hex("#1B2440");
        room.Camera = cam;

        Person(room, root, V(3.2, 0, 5.3), load);

        foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = layer;
        foreach (var l in root.GetComponentsInChildren<Light>(true)) l.cullingMask = 1 << layer;
        cam.cullingMask = 1 << layer;
    }

    // 根拠: 撮影用の旧コードの Person の fade 経路（Unlit/Transparent と fadeTex）。Cutout 経路は連番の作りに通らない（HqRoomView の枚数の式を参照）
    static void Person(HqRoom room, Transform root, Vector3 p, Func<string, Texture2D> load)
    {
        CountRequest();
        var m = FadeByShader ? Make(Res("Room3D/RoomFade")) : Make(Sh("Unlit/Transparent"));
        room.PersonMaterial = m;
        room.FadeByShader = FadeByShader;
        var personT = Prim(PrimitiveType.Quad, "person-kuze", root, V(p.x, 0, p.z), V(1, 1, 1), m).transform;
        personT.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        var sh = new Texture2D(64, 64, TextureFormat.RGBA32, false);
        for (int y = 0; y < 64; y++) for (int x = 0; x < 64; x++)
        {
            float r = Mathf.Sqrt((x - 31.5f) * (x - 31.5f) + (y - 31.5f) * (y - 31.5f)) / 32f;
            sh.SetPixel(x, y, new Color(0.08f, 0.07f, 0.06f, 0.55f * Mathf.Pow(Mathf.Clamp01(1f - r), 1.1f)));
        }
        sh.Apply(); sh.wrapMode = TextureWrapMode.Clamp;
        CountRequest();
        var sm = Make(Sh("Unlit/Transparent")); sm.mainTexture = sh;
        var shadowT = Prim(PrimitiveType.Quad, "person-shadow", root, V(p.x, 0.02, p.z), V(0.8, 0.46, 1), sm).transform;
        shadowT.rotation = Quaternion.Euler(90, 0, 0);
        shadowT.GetComponent<Renderer>().shadowCastingMode = ShadowCastingMode.Off;
        room.Person = personT;
        room.PersonShadow = shadowT;
        room.Kuze = MakePlate(room, Tag(load, "person-kuze"));
        room.PersonKey = null;
        ApplyPlate(room, room.Kuze);
    }

    // 人の板 1 枚ぶんを作る。透明な画素の RGB を白にし、縮小の mipmap を付ける。tex は画素を写したら捨てる
    static HqPlate MakePlate(HqRoom room, Texture2D tex)
    {
        if (!tex.isReadable) throw new InvalidOperationException("人の板は Read/Write を有効にする（GetPixels32 で読むため）: " + tex.name);
        float k = 0.0011f, w = tex.width * k;
        float personH = tex.height * k;
        var fadeSrc = tex.GetPixels32();
        // 根拠: 縮小の mipmap は透明な画素の RGB も平均する。人の板の透明な画素は #000000 なので、白い輪郭が暗くなる。透明な画素の RGB を白にして防ぐ
        for (int idx = 0; idx < fadeSrc.Length; idx++)
            if (fadeSrc[idx].a == 0) fadeSrc[idx] = new Color32(255, 255, 255, 0);
        // 根拠: 960 では人の板（幅 488px）を約 1/2.7 に縮めて描くため、縮小用の mipmap と trilinear で輪郭のギザつきを抑える（HQ の板だけ）
        var fadeTex = new Texture2D(tex.width, tex.height, TextureFormat.RGBA32, true);
        fadeTex.wrapMode = TextureWrapMode.Clamp;
        fadeTex.filterMode = FilterMode.Trilinear;
        // 測定用（rt3dfade）: 元の画素を 1 回だけ入れ、透明度は材質の _Alpha で掛ける（毎コマの画素の作り直しをしない）
        if (room.FadeByShader) { fadeTex.SetPixels32(fadeSrc); fadeTex.Apply(); }
        MeetingRoomBuilder.Kill(tex);
        float top = 1.735f + 118 * k;
        float personBottom = top - personH;
        return new HqPlate { Fade = fadeTex, Pixels = fadeSrc, Height = personH, Bottom = personBottom, BaseScale = new Vector3(w, personH, 1) };
    }

    // 人の板に plate の絵と大きさを貼る。材質は作り直さず mainTexture だけ替える（RoomRough.DrawPlates は材質の mainTexture を毎コマ読む）
    static void ApplyPlate(HqRoom room, HqPlate plate)
    {
        room.PersonMaterial.mainTexture = plate.Fade;
        room.PersonFade = plate.Fade;
        room.PersonPixels = plate.Pixels;
        room.PersonHeight = plate.Height;
        room.PersonBottom = plate.Bottom;
        room.PersonBaseScale = plate.BaseScale;
        room.Person.localScale = plate.BaseScale;
        var at = room.Person.position;
        room.Person.position = new Vector3(at.x, plate.Bottom + plate.Height / 2, at.z);
    }

    // 場面の起案者の板に替える（HqRoomView.SetPerson から。姿勢が休みのときだけ呼ぶ）。前に貼っていた起案者の絵は捨てる。久世の絵は持ち続ける
    public static void SetPerson(HqRoom room, string key, Texture2D tex)
    {
        var plate = MakePlate(room, tex);
        ReleaseCurrentPlate(room);
        room.PersonKey = key;
        ApplyPlate(room, plate);
    }

    // 久世の板に戻す（姿勢が休みのときだけ呼ぶ）。起案者の絵は捨てる
    public static void RestoreKuze(HqRoom room)
    {
        if (room.PersonKey == null) return;
        ReleaseCurrentPlate(room);
        room.PersonKey = null;
        ApplyPlate(room, room.Kuze);
    }

    static void ReleaseCurrentPlate(HqRoom room)
    {
        if (room.PersonFade != room.Kuze.Fade) MeetingRoomBuilder.Kill(room.PersonFade);
    }

    // 人の板の絵が Resources に入っているか（LoadRuntimeTag が投げる前に見る）
    // 人の板は実行中に顔から作る（LoadRuntimeTag と同じ順）。シードで作る人は Resources に絵が無く、Resources だけを見ると差し戻しの起案者の場面が出なくなった（タスク 20261118-11f110f2）
    public static bool HasRuntimeTag(string name) =>
        (name.StartsWith("meeting-person-", StringComparison.Ordinal) && FaceArt.HasPlate(name.Substring("meeting-person-".Length)))
        || Resources.Load<TextAsset>("Room3D/" + name + ".png") != null;

    // 根拠: 元の Tag は scratch の PNG を直接読んでいた。実行中は読み込みを呼び出し側に渡し、Assets に画像を足さない
    static Texture2D Tag(Func<string, Texture2D> load, string name)
    {
        var t = load(name);
        if (t == null) throw new InvalidOperationException("texture が無い: " + name);
        t.wrapMode = TextureWrapMode.Clamp; t.filterMode = FilterMode.Bilinear; t.anisoLevel = 4;
        return t;
    }

    // 根拠: 実行ビルドは Shader.Find の結果をビルドに含めない限り null を返す。Always Included Shaders か Resources の材料で含める
    static Shader Sh(string name)
    {
        var s = Shader.Find(name);
        if (s == null) throw new InvalidOperationException("シェーダーが無い: " + name);
        return s;
    }

    // 窓の外: 空の色の移り・窓のあるビル 2 層・通り（作り方は 会議撮影の旧パッチの MEETING_FIX を写した）
    static void Outside(Transform root, float bz, float cx)
    {
        var o = new GameObject("Outside").transform;
        o.SetParent(root, false);
        var sky = new Texture2D(1, 64, TextureFormat.RGB24, false);
        for (int y = 0; y < 64; y++)
        {
            float t = y / 63f;
            sky.SetPixel(0, y, t < 0.5f ? Color.Lerp(Hex("#E4F0F8"), Hex("#BFDCF0"), t * 2f) : Color.Lerp(Hex("#BFDCF0"), Hex("#5E9AD8"), (t - 0.5f) * 2f));
        }
        sky.Apply(); sky.wrapMode = TextureWrapMode.Clamp;
        Prim(PrimitiveType.Quad, "sky", o, V(cx, 26, bz + 150), V(600, 70, 1), UnlitTex(sky));
        var streetTile = new Vector2(120, 40);
        var cityM = UnlitTex(CityTex(), streetTile);
        var ground = Prim(PrimitiveType.Quad, "street", o, V(cx, -0.02, bz + 60), V(600, 200, 1), cityM, streetTile);
        ground.transform.rotation = Quaternion.Euler(90, 0, 0);
        var far = UnlitTex(BuildingTex(Hex("#B9C6DA"), Hex("#EAF3FB"), 31));
        var low = UnlitTex(BuildingTex(Hex("#A8B2C4"), Hex("#E6F0FA"), 33));
        float[] fx = { -60, -38, -18, 0, 20, 40, 62 }, fh = { 14, 22, 17, 26, 18, 23, 13 }, fw = { 18, 15, 20, 17, 19, 16, 18 };
        for (int i = 0; i < fx.Length; i++) Prim(PrimitiveType.Quad, "far", o, V(cx + fx[i], fh[i] / 2, bz + 90), V(fw[i], fh[i], 1), far);
        for (int i = 0; i < 9; i++)
        {
            float h = 2.4f + (i * 5 % 4) * 0.4f;
            Prim(PrimitiveType.Quad, "low", o, V(cx - 14 + i * 3.4f, h / 2, bz + 14), V(3.6, h, 1), low);
        }
        foreach (var r in o.GetComponentsInChildren<Renderer>()) { r.shadowCastingMode = ShadowCastingMode.Off; r.receiveShadows = false; }
    }

    // 昼の街を上から見た屋根と通り: 灰色の地に濃淡の四角
    static Texture2D CityTex()
    {
        const int N = 128;
        var r = new System.Random(36);
        var px = new Color[N * N];
        for (int i = 0; i < px.Length; i++) px[i] = Hex("#A3A6B0");
        for (int k = 0; k < 90; k++)
        {
            int x = r.Next(N - 8), y = r.Next(N - 8), w = 3 + r.Next(6), h = 3 + r.Next(6);
            var c = Hex(r.Next(2) == 0 ? "#868A97" : "#BDBFC8");
            for (int dy = 0; dy < h; dy++) for (int dx = 0; dx < w; dx++) px[(y + dy) * N + x + dx] = c;
        }
        var t = new Texture2D(N, N, TextureFormat.RGB24, true);
        t.SetPixels(px); t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Bilinear; t.Apply(true);
        return t;
    }

    // 窓のあるビル。明るい窓と暗い窓を決まった乱数で並べる
    static Texture2D BuildingTex(Color wall, Color lit, int seed)
    {
        const int W = 64, H = 128;
        var rnd = new System.Random(seed);
        var px = new Color[W * H];
        for (int i = 0; i < px.Length; i++) px[i] = wall;
        var dark = Color.Lerp(wall, Hex("#3C5A80"), 0.45f);
        for (int row = 0; row < 15; row++)
            for (int col = 0; col < 6; col++)
            {
                var c = rnd.NextDouble() < 0.2 ? lit : dark;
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

    // 横型ブラインド: 窓の上半分を羽根で覆い、羽根を少し開けて光を通す
    static void Blinds(Transform root, float cx, float w, float y0, float y1, float bz)
    {
        var slat = Noise(Hex("#E9E4D6"), 0.02f, 34);
        float low = y1 - 0.5f * (y1 - y0);
        Box(root, "blind-rail", V(cx, y1 - 0.03, bz - 0.14), V(w, 0.05, 0.06), slat, false);
        for (float y = y1 - 0.08f; y > low; y -= 0.05f)
            Box(root, "slat", V(cx, y, bz - 0.14), V(w - 0.06, 0.01, 0.075), slat, false).transform.rotation = Quaternion.Euler(-15, 0, 0);
        Box(root, "blind-bar", V(cx, low - 0.01, bz - 0.14), V(w - 0.06, 0.03, 0.04), slat, false);
        foreach (float fx in new[] { -0.3f, 0.3f })
            Box(root, "blind-cord", V(cx + w * fx, (y1 + low) / 2, bz - 0.18), V(0.006, y1 - low, 0.006), slat, false);
    }

    static Texture2D Planks(Color c, int seed)
    {
        const int N = 256; var r = new System.Random(seed); var f = new float[N * N];
        var tone = new float[N / 32];
        for (int i = 0; i < tone.Length; i++) tone[i] = 1f + (float)(r.NextDouble() * 2 - 1) * 0.08f;
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            f[y * N + x] = tone[x / 32] * (x % 32 < 2 ? 0.55f : 1f) * (1f + (float)(r.NextDouble() * 2 - 1) * 0.02f);
        return Build(N, c, f);
    }

    static Material MatG(Texture2D t, float gloss) { return Std(t, gloss, Vector2.one, true); }

    // 半円筒の笠（上が細く下が広い）。底は開き、内側も見える。軸は x
    static void HalfCyl(Transform parent, string name, Vector3 c, float r, float len, Material m)
    {
        const int n = 14;
        var v = new List<Vector3>();
        var tri = new List<int>();
        float h = len / 2f;
        for (int i = 0; i <= n; i++)
        {
            float a = Mathf.PI * i / n;
            v.Add(new Vector3(-h, r * Mathf.Sin(a), r * Mathf.Cos(a)));
            v.Add(new Vector3(h, r * Mathf.Sin(a), r * Mathf.Cos(a)));
        }
        void Add(int a, int b, int d, Vector3 outward)
        {
            if (Vector3.Dot(Vector3.Cross(v[b] - v[a], v[d] - v[a]), outward) < 0f) { int t = b; b = d; d = t; }
            tri.AddRange(new[] { a, b, d });
        }
        for (int i = 0; i < n; i++)
        {
            var dir = new Vector3(0, v[i * 2].y + v[i * 2 + 2].y, v[i * 2].z + v[i * 2 + 2].z);
            Add(i * 2, i * 2 + 1, i * 2 + 3, dir);
            Add(i * 2, i * 2 + 3, i * 2 + 2, dir);
        }
        int ci = v.Count;
        v.Add(new Vector3(-h, 0, 0)); v.Add(new Vector3(h, 0, 0));
        for (int i = 0; i < n; i++)
        {
            Add(ci, i * 2, i * 2 + 2, Vector3.left);
            Add(ci + 1, i * 2 + 1, i * 2 + 3, Vector3.right);
        }
        // 内側: 頂点を複製して逆向きに
        int off = v.Count, cnt = tri.Count;
        int vc = v.Count;
        for (int i = 0; i < vc; i++) v.Add(v[i]);
        for (int i = 0; i < cnt; i += 3) tri.AddRange(new[] { tri[i] + off, tri[i + 2] + off, tri[i + 1] + off });
        var mesh = new Mesh();
        mesh.SetVertices(v);
        mesh.SetTriangles(tri, 0);
        mesh.RecalculateNormals();
        if (_share != null) _share.Owned.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(parent, false);
        go.transform.localPosition = c;
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = m;
    }

    // 決裁の箱 1 段。lift は段の高さ。手前の壁に札を貼る
    static void Tray(Transform d, Vector3 c, float lift, Texture2D paper, Texture2D dark, Texture2D tag)
    {
        float w = 0.36f, dp = 0.28f, y = c.y + 0.07f + lift;
        var wood = Noise(Hex("#3A2E28"), 0.04f, 50);
        Box(d, "tray-bottom", V(c.x, y, c.z), V(w, 0.012, dp), wood, true);
        Box(d, "tray-l", V(c.x - w / 2 + 0.006, y + 0.03, c.z), V(0.012, 0.06, dp), wood, false);
        Box(d, "tray-r", V(c.x + w / 2 - 0.006, y + 0.03, c.z), V(0.012, 0.06, dp), wood, false);
        Box(d, "tray-back", V(c.x, y + 0.03, c.z + dp / 2 - 0.006), V(w, 0.06, 0.012), wood, false);
        Box(d, "tray-front", V(c.x, y + 0.015, c.z - dp / 2 + 0.006), V(w, 0.03, 0.012), wood, false);
        Box(d, "tray-papers", V(c.x, y + 0.03, c.z + 0.01), V(w - 0.05, 0.04, dp - 0.06), paper, true);
        Prim(PrimitiveType.Quad, "tray-tag", d, V(c.x, y + 0.016, c.z - dp / 2 - 0.0005f), V(0.09, 0.03, 1), MatOwn(tag, Vector2.one));
        if (lift > 0f)
            foreach (float sx in new[] { -1f, 1f })
                Box(d, "tray-post", V(c.x + sx * (w / 2 - 0.02f), c.y + 0.07f + lift / 2, c.z + dp / 2 - 0.02f), V(0.02, lift, 0.02), wood, false);
    }

    static void Phone(Transform d, Vector3 c, Texture2D dark, Texture2D metal)
    {
        Box(d, "phone-base", V(c.x, c.y + 0.03, c.z), V(0.22, 0.05, 0.18), dark, false);
        Box(d, "phone-keys", V(c.x, c.y + 0.057, c.z - 0.03), V(0.1, 0.006, 0.09), metal, true);
        Box(d, "phone-handset", V(c.x, c.y + 0.075, c.z + 0.04), V(0.2, 0.03, 0.05), dark, false);
        Box(d, "phone-ear", V(c.x - 0.09, c.y + 0.062, c.z + 0.04), V(0.05, 0.03, 0.06), dark, false);
        Box(d, "phone-mouth", V(c.x + 0.09, c.y + 0.062, c.z + 0.04), V(0.05, 0.03, 0.06), dark, false);
    }

    static void Clock(Transform root, Vector3 p, Texture2D dark, Texture2D face)
    {
        Cyl(root, "clock-rim", V(p.x, p.y, p.z - 0.02), 0.2, 0.04, Mat(dark)).transform.rotation = Quaternion.Euler(90, 0, 0);
        Cyl(root, "clock-face", V(p.x, p.y, p.z - 0.04), 0.175, 0.02, Mat(face)).transform.rotation = Quaternion.Euler(90, 0, 0);
        var hub = V(p.x, p.y, p.z - 0.055);
        Beam(root, hub, hub + V(-0.08, 0.05, 0), 0.02, Mat(dark));
        Beam(root, hub, hub + V(0.01, 0.12, 0), 0.014, Mat(dark));
    }

    // 額に入った表彰状: 白い紙に金の枠線、文字の行に見える線、赤い印
    static void Certificate(Transform root, Vector3 p, Texture2D wood, Texture2D paper, Texture2D ink, Texture2D gold)
    {
        float w = 0.62f, h = 0.46f, z = p.z - 0.03f;
        Box(root, "cert-frame", V(p.x, p.y, z), V(w, h, 0.04), wood, false);
        Box(root, "cert-paper", V(p.x, p.y, z - 0.022), V(w - 0.08, h - 0.08, 0.006), paper, false);
        float iw = w - 0.14f, ih = h - 0.14f, zz = z - 0.027f;
        Box(root, "cert-n", V(p.x, p.y + ih / 2, zz), V(iw, 0.008, 0.002), gold, false);
        Box(root, "cert-s", V(p.x, p.y - ih / 2, zz), V(iw, 0.008, 0.002), gold, false);
        Box(root, "cert-l", V(p.x - iw / 2, p.y, zz), V(0.008, ih, 0.002), gold, false);
        Box(root, "cert-r", V(p.x + iw / 2, p.y, zz), V(0.008, ih, 0.002), gold, false);
        Box(root, "cert-title", V(p.x, p.y + 0.12, zz), V(0.2, 0.026, 0.002), ink, false);
        for (int i = 0; i < 4; i++)
            Box(root, "cert-line", V(p.x, p.y + 0.05 - i * 0.045, zz), V(iw - 0.12 - (i == 3 ? 0.16f : 0f), 0.009, 0.002), ink, false);
        Cyl(root, "cert-seal", V(p.x + iw / 2 - 0.07, p.y - ih / 2 + 0.07, zz - 0.002), 0.03, 0.006, Mat(Noise(Hex("#B02A2B"), 0.03f, 41))).transform.rotation = Quaternion.Euler(90, 0, 0);
    }

    // 革の長椅子。seats=2 がソファ、1 が肘掛け椅子。yaw=0 は -z 向き（背は +z 側）。座面と背は席ごとのクッションに分け、前縁と肘掛けの上を丸くする
    // 始まりの演出（扉から椅子まで歩く・20261202-16cf1f0a）のときだけ立てる。前の壁を下げて椅子の後ろを広げ、飾り棚・額・植木と社長の椅子を置く。
    // 本編のカメラは椅子から奥（+Z）を向くので、立てなければ部屋は今のまま（人の答え「社長室を見えない部分雑に作ってるのがバレる」「椅子のスペースが狭い」「椅子がちゃっちい」）
    public static bool IntroSpace;
    const float IntroFrontZ = -1.6f;

    static void IntroBack(Transform root, Texture2D wall, Texture2D ceil, Texture2D floor, Texture2D wood, Texture2D deskWood, Texture2D[] books, Texture2D leaf, Texture2D pot, Texture2D paper)
    {
        float hw = RoomW / 2f, z0 = IntroFrontZ;
        Box(root, "wainscot-front", V(0, 0.45, z0 + 0.01), V(RoomW, 0.9, 0.02), wood, false);
        Box(root, "wainscot-cap-f", V(0, 0.91, z0 + 0.03), V(RoomW, 0.03, 0.05), deskWood, true);
        Box(root, "mold-f", V(0, RoomH - 0.06, z0 + 0.03), V(RoomW, 0.12, 0.06), ceil, false);
        // 椅子の後ろの左右に書棚、中央に額（社是の書）、右に風景の額、両隅に植木
        // 木目の書棚（取り込みの家具モデル Resources/Room3D/office-shelf-wood・公開リポジトリには含めない）を実寸（幅 0.8・高さ 0.79・奥 0.4 m・2 段）で左右に 2 台ずつ。
        // モデルの色は仮の色なので机と同じ木を当て、各段に本を詰める（空の箱に見えた・検収役）。無ければ手で組んだ飾り棚
        var shelves = new[] { -2.15f, -1.3f, 1.3f, 2.15f };
        if (PlaceModel(root, ShelfModel, V(shelves[0], 0, z0 + 0.22), 0.8f, 0f, Mat(deskWood), "back"))
        {
            for (int k = 1; k < shelves.Length; k++) PlaceModel(root, ShelfModel, V(shelves[k], 0, z0 + 0.22), 0.8f, 0f, Mat(deskWood), "back");
            int n = 0;
            for (int k = 0; k < shelves.Length; k++)
                foreach (var floorY in new[] { 0.06f, 0.43f })
                {
                    // 段の内のり 0.76 m に、幅 3〜5 cm・高さ 22〜28 cm の背表紙を 8 割ほど詰める（右の端は少し空ける）
                    var bx = shelves[k] - 0.36f;
                    while (bx < shelves[k] + 0.22f)
                    {
                        var w = 0.03f + (n * 7 % 5) * 0.005f;
                        var h = 0.22f + (n * 5 % 4) * 0.02f;
                        Box(root, "book", V(bx + w / 2, floorY + h / 2, z0 + 0.32), V(w - 0.002f, h, 0.2), books[n % books.Length], false);
                        bx += w;
                        n++;
                    }
                }
        }
        else
        {
            foreach (float x in new[] { -1.95f, 1.95f })
            {
                Box(root, "cred-body", V(x, 0.36, z0 + 0.25), V(2.0, 0.66, 0.42), deskWood, false);
                Box(root, "cred-top", V(x, 0.71, z0 + 0.25), V(2.04, 0.04, 0.46), deskWood, true);
            }
            for (int i = 0; i < 7; i++) Box(root, "book", V(-2.7 + i * 0.085, 0.85, z0 + 0.25), V(0.065, 0.24 + (i % 3) * 0.02, 0.2), books[i % books.Length], false);
        }
        Box(root, "frame-art", V(0, 1.78, z0 + 0.03), V(1.3, 0.82, 0.04), wood, false);
        Box(root, "scroll", V(0, 1.78, z0 + 0.055), V(1.14, 0.66, 0.01), paper, false);
        Box(root, "frame-art", V(1.95, 1.62, z0 + 0.03), V(0.76, 0.52, 0.04), wood, false);
        Box(root, "pic-sky", V(1.95, 1.69, z0 + 0.055), V(0.64, 0.24, 0.01), Noise(Hex(IntroColors.LandscapeSky), 0.02f, 53), false);
        Box(root, "pic-hill", V(1.95, 1.52, z0 + 0.055), V(0.64, 0.16, 0.01), leaf, false);
        Plant(root, V(-hw + 0.4, 0, z0 + 0.4), pot, leaf);
        Plant(root, V(hw - 0.4, 0, z0 + 0.4), pot, leaf);
        PresidentChair(root, V(0, 0, -0.15));
    }

    // 社長の椅子。人が送った写真のメッシュの事務椅子を手本にする（人「社長の椅子はこれを忠実に再現して。」）: 黒いメッシュの上下 2 段の背と頭当て、
    // 背の後ろの磨いたアルミの Y 字の背骨、黒い肘掛け、メッシュの座面、磨いたアルミの 5 本脚と黒いキャスター、座面の下にしまったオットマン。
    // 寸法は写真の SIZE の図（cm）: 座面高 48・座幅 51.5・座の奥 43・背の上幅 52.5・腰の背の幅 32.5（下）〜43・脚の径 66.5・肘の高さ 68・頭当ての上 128。
    // 前は +Z（机の側）。座った目（0, 1.2, 0）は背の前で、座面と肘掛けより上
    static void PresidentChair(Transform root, Vector3 p)
    {
        var g = new GameObject("president-chair").transform;
        g.SetParent(root, false);
        g.localPosition = p;
        var mesh = MatG(MeshTexture(), 0.15f);
        mesh.mainTextureScale = new Vector2(6f, 6f);
        var black = MatG(Noise(Hex(IntroColors.ChairBlack), 0.02f, 50), 0.3f);
        var alu = MatG(Noise(Hex(IntroColors.ChairAluminum), 0.015f, 49), 0.85f);
        alu.SetFloat("_Metallic", 0.85f);
        // 人が用意したモデルがあればそれを使う（無ければ下の手で組んだ椅子）
        var model = Resources.Load<GameObject>(ChairModel);
        if (model != null && ModelChair(g, model, mesh, black, alu)) return;
        // 5 本脚（中心 0.05 から先 0.31 へ下がる）と黒いキャスター
        for (int i = 0; i < 5; i++)
        {
            var turn = Quaternion.Euler(0, i * 72f + 36f, 0);
            Bar(g, "chair-leg", turn * V(0, 0.11, 0.04), turn * V(0, 0.07, 0.31), 0.05f, 0.04f, alu);
            foreach (float wx in new[] { -0.018f, 0.018f })
                Cyl(g, "chair-caster", turn * V(wx, 0.033, 0.32), 0.033, 0.016, black).transform.localRotation = turn * Quaternion.Euler(0, 0, 90);
            Prim(PrimitiveType.Cube, "chair-caster-arm", g, turn * V(0, 0.05, 0.32), V(0.02, 0.05, 0.05), black).transform.localRotation = turn;
            Prim(PrimitiveType.Cube, "chair-caster-arm", g, turn * V(0, 0.07, 0.315), V(0.03, 0.04, 0.04), black);
        }
        Cyl(g, "chair-hub", V(0, 0.11, 0), 0.06, 0.06, alu);
        Cyl(g, "chair-post", V(0, 0.27, 0), 0.028, 0.3, black);
        Cyl(g, "chair-post-cover", V(0, 0.2, 0), 0.034, 0.14, alu);
        // 座の下の機構（黒）と、しまったオットマン（座面の前の下の黒い箱）
        Prim(PrimitiveType.Cube, "chair-mech", g, V(0, 0.4, 0.0), V(0.26, 0.06, 0.28), black);
        Prim(PrimitiveType.Cube, "chair-ottoman", g, V(0, 0.33, 0.12), V(0.36, 0.06, 0.16), black);
        // 座面（メッシュ・黒い縁・前は丸く落ちる）
        Prim(PrimitiveType.Cube, "chair-seat-frame", g, V(0, 0.45, 0.0), V(0.515, 0.04, 0.43), black);
        Prim(PrimitiveType.Cube, "chair-mesh-seat", g, V(0, 0.472, 0.0), V(0.48, 0.012, 0.4), mesh);
        Prim(PrimitiveType.Cylinder, "chair-seat-roll", g, V(0, 0.455, 0.215), V(0.05, 0.2575, 0.05), black).transform.localRotation = Quaternion.Euler(0, 0, 90);
        // 背骨: 座の後ろの機構から上へ。後ろから見ると下が左右に開く Y 字（磨いたアルミ）
        var back = new GameObject("chair-back-root").transform;
        back.SetParent(g, false);
        back.localPosition = V(0, 0.48, -0.2);
        back.localRotation = Quaternion.Euler(-9, 0, 0);
        Tube(g, "chair-spine", new[] { V(0, 0.40, 0.02), V(0, 0.36, -0.12), V(0, 0.38, -0.24), V(0, 0.46, -0.3) }, 0.06f, 0.035f, alu);
        foreach (float sx in new[] { -1f, 1f })
            Tube(back, "chair-spine", new[] { V(sx * 0.17, 0.02, -0.06), V(sx * 0.12, 0.14, -0.09), V(sx * 0.05, 0.3, -0.12), V(0, 0.42, -0.13) }, 0.035f, 0.022f, alu);
        Tube(back, "chair-spine", new[] { V(0, 0.0, -0.1), V(0, 0.42, -0.13), V(0, 0.8, -0.12), V(0, 0.98, -0.09), V(0, 1.02, -0.04) }, 0.05f, 0.025f, alu);
        // 腰の背（下の段・幅 0.325〜0.43・高 0.24）と上の背（幅 0.525・高 0.4）。黒い縁の中にメッシュ。少し前へ丸める
        Panel(back, "chair-lumbar", V(0, 0.15, 0), 0.43f, 0.24f, 0.325f, mesh, black, 0.07f);
        Panel(back, "chair-upper", V(0, 0.58, -0.02), 0.525f, 0.4f, 0.46f, mesh, black, 0.06f);
        // 頭当て（幅 0.3・高 0.14）
        Panel(back, "chair-head", V(0, 0.95, 0.0), 0.3f, 0.14f, 0.27f, mesh, black, 0.05f);
        // 肘掛け（黒の L 字の支えと台・座面の脇から立つ。台の上は 0.68）
        foreach (float sx in new[] { -1f, 1f })
        {
            Prim(PrimitiveType.Cube, "chair-arm-base", g, V(sx * 0.2, 0.42, -0.02), V(0.16, 0.03, 0.06), black);
            Tube(g, "chair-arm-post", new[] { V(sx * 0.16, 0.42, -0.06), V(sx * 0.28, 0.43, -0.07), V(sx * 0.3, 0.55, -0.05), V(sx * 0.3, 0.645, -0.03) }, 0.045f, 0.07f, black);
            Prim(PrimitiveType.Cube, "chair-arm", g, V(sx * 0.3, 0.665, 0.0), V(0.085, 0.035, 0.26), black).transform.localRotation = Quaternion.Euler(4, 0, 0);
        }
    }

    // 黒い縁（太さ 0.025）の中にメッシュを張った板。中心 c・上の幅 w・高さ h・下の幅 wb。左右の縁は下の幅へすぼむ
    const string ShelfModel = "Room3D/office-shelf-wood";

    // 取り込んだ家具のモデルを、床の点 foot に幅 width（m・モデルの大きい横の辺）で置く。向きは yaw°。全部の部品に material を当て、
    // 名前はラフ画の型の前方一致（例: back は木目の線）に合わせる。モデルが無ければ偽
    static bool PlaceModel(Transform root, string path, Vector3 foot, float width, float yaw, Material material, string partName)
    {
        var model = Resources.Load<GameObject>(path);
        if (model == null) return false;
        var holder = new GameObject(partName + "-model").transform;
        holder.SetParent(root, false);
        holder.localPosition = foot;
        holder.localRotation = Quaternion.Euler(0, yaw, 0);
        var go = UnityEngine.Object.Instantiate(model, holder, false);
        var renderers = go.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) { UnityEngine.Object.DestroyImmediate(holder.gameObject); return false; }
        var b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        var size = Mathf.Max(b.size.x, b.size.z);
        if (size <= 0f) { UnityEngine.Object.DestroyImmediate(holder.gameObject); return false; }
        go.transform.localScale *= width / size;
        b = renderers[0].bounds;
        foreach (var r in renderers) b.Encapsulate(r.bounds);
        go.transform.position -= new Vector3(b.center.x, b.min.y, b.center.z) - holder.position;
        foreach (var r in renderers)
        {
            var mats = new Material[r.sharedMaterials.Length];
            for (int i = 0; i < mats.Length; i++) mats[i] = material;
            r.sharedMaterials = mats;
            r.gameObject.name = partName;
        }
        return true;
    }

    // 社長の椅子のモデル（取り込みの家具モデル Resources/Room3D/president-chair・公開リポジトリには含めない。無ければ下の手で組んだ椅子）
    const string ChairModel = "Room3D/president-chair";
    // モデルの単位はインチ（高さ 46.4 = 1.18 m・幅 24.5 = 62 cm）
    const float ChairModelScale = 0.0254f;

    // モデルを床に置き、中心を g に合わせる。座面と背（モデルの灰色の部品）は黒いメッシュ、5 本脚は磨いたアルミ、ほかは黒。
    // 部品の名前はラフ画の型に合わせる（chair-mesh・chair-leg は絵のまま残す・RoomRoughStyle.Intro）
    static bool ModelChair(Transform g, GameObject model, Material mesh, Material black, Material alu)
    {
        var chair = UnityEngine.Object.Instantiate(model, g, false);
        chair.name = "chair-model";
        chair.transform.localScale = Vector3.one * ChairModelScale;
        var renderers = chair.GetComponentsInChildren<Renderer>(true);
        if (renderers.Length == 0) { UnityEngine.Object.Destroy(chair); return false; }
        var bounds = renderers[0].bounds;
        foreach (var r in renderers) bounds.Encapsulate(r.bounds);
        var foot = g.InverseTransformPoint(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
        chair.transform.localPosition -= foot;
        foreach (var r in renderers)
        {
            var name = r.gameObject.name;
            var gray = r.sharedMaterial != null && r.sharedMaterial.color.grayscale > 0.3f;
            var leg = name.StartsWith("Line0", StringComparison.Ordinal) && name.CompareTo("Line03") >= 0 && name.CompareTo("Line07") <= 0;
            r.sharedMaterial = gray ? mesh : leg ? alu : black;
            r.gameObject.name = gray ? "chair-mesh" : leg ? "chair-leg" : "chair-part";
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.On;
        }
        return true;
    }

    // 曲面のメッシュの背（左右へ行くほど前へ巻く・手本の写真の背の丸み）。中心 c・上の幅 w・高さ h・下の幅 wb・巻き curve（端の前への出 m）。
    // 縁は曲面の上下と左右の端に沿う黒い管（短い棒を継ぐ）
    static void Panel(Transform parent, string name, Vector3 c, float w, float h, float wb, Material mesh, Material frame, float curve = 0.06f)
    {
        const int nx = 10, ny = 6;
        Vector3 At(float u, float v)
        {
            var width = Mathf.Lerp(wb, w, v);
            var x = (u - 0.5f) * width;
            var t = x / (w / 2f);
            // 上下の真ん中を少し後ろへ（腰と肩の当たる所の窪み）
            var z = curve * t * t - 0.015f * Mathf.Sin(v * Mathf.PI);
            return c + new Vector3(x, (v - 0.5f) * h, z);
        }
        var verts = new List<Vector3>();
        var uvs = new List<Vector2>();
        var tris = new List<int>();
        for (int j = 0; j <= ny; j++)
            for (int i = 0; i <= nx; i++)
            {
                verts.Add(At(i / (float)nx, j / (float)ny) - parent.InverseTransformPoint(parent.position));
                uvs.Add(new Vector2(i / (float)nx, j / (float)ny));
            }
        for (int j = 0; j < ny; j++)
            for (int i = 0; i < nx; i++)
            {
                int k = j * (nx + 1) + i;
                // 両面に張る（前から見ても後ろから見ても網に見える）
                tris.AddRange(new[] { k, k + nx + 1, k + 1, k + 1, k + nx + 1, k + nx + 2 });
                tris.AddRange(new[] { k, k + 1, k + nx + 1, k + 1, k + nx + 2, k + nx + 1 });
            }
        var m = new Mesh { name = name + "-mesh" };
        m.SetVertices(verts);
        m.SetUVs(0, uvs);
        m.SetTriangles(tris, 0);
        m.RecalculateNormals();
        m.RecalculateBounds();
        var go = new GameObject("chair-mesh");
        go.transform.SetParent(parent, false);
        go.AddComponent<MeshFilter>().sharedMesh = m;
        go.AddComponent<MeshRenderer>().sharedMaterial = mesh;
        // 縁: 上下は曲面に沿って 10 本、左右は 6 本の短い棒
        for (int i = 0; i < nx; i++)
        {
            Bar(parent, name + "-frame", At(i / (float)nx, 1f), At((i + 1) / (float)nx, 1f), 0.024f, 0.03f, frame);
            Bar(parent, name + "-frame", At(i / (float)nx, 0f), At((i + 1) / (float)nx, 0f), 0.024f, 0.03f, frame);
        }
        for (int j = 0; j < ny; j++)
            foreach (float u in new[] { 0f, 1f })
                Bar(parent, name + "-frame", At(u, j / (float)ny), At(u, (j + 1) / (float)ny), 0.026f, 0.03f, frame);
    }

    // 点の列を短い棒で継いだ管（曲がった背骨・肘の支え）
    static void Tube(Transform parent, string name, Vector3[] points, float w, float d, Material m)
    {
        for (int i = 0; i < points.Length - 1; i++) Bar(parent, name, points[i], points[i + 1], w, d, m);
    }

    // a から b へ渡す角の棒（幅 w・奥 d）
    static void Bar(Transform parent, string name, Vector3 a, Vector3 b, float w, float d, Material m)
    {
        var dir = b - a;
        var go = Prim(PrimitiveType.Cube, name, parent, (a + b) / 2, V(w, dir.magnitude, d), m);
        go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, dir.normalized);
    }

    // 黒いメッシュの目（暗い地に細かい格子）
    static Texture2D MeshTexture()
    {
        const int n = 16;
        var t = new Texture2D(n, n, TextureFormat.RGB24, true) { wrapMode = TextureWrapMode.Repeat, filterMode = FilterMode.Bilinear };
        for (int y = 0; y < n; y++)
            for (int x = 0; x < n; x++)
                t.SetPixel(x, y, (x % 4 == 0 || y % 4 == 0) ? IntroColors.MeshThread : IntroColors.MeshGap);
        t.Apply();
        return t;
    }

    static void Sofa(Transform root, Vector3 p, float yaw, Texture2D hide, int seats)
    {
        var g = new GameObject("sofa").transform;
        g.SetParent(root, false);
        g.position = p;
        g.rotation = Quaternion.Euler(0, yaw, 0);
        var m = MatG(hide, 0.3f);
        var feet = Mat(Noise(Hex("#15151A"), 0.02f, 44));
        float bw = seats * 0.8f + 0.12f, half = bw / 2f;
        foreach (float fx in new[] { -half + 0.1f, half - 0.1f }) foreach (float fz in new[] { -0.33f, 0.33f })
            Cyl(g, "sofa-foot", V(fx, 0.03, fz), 0.03, 0.06, feet);
        Prim(PrimitiveType.Cube, "sofa-base", g, V(0, 0.17, 0), V(bw, 0.22, 0.84), m);
        Prim(PrimitiveType.Cube, "sofa-back", g, V(0, 0.56, 0.37), V(bw, 0.6, 0.12), m);
        for (int k = 0; k < seats; k++)
        {
            float x = (k - (seats - 1) / 2f) * 0.8f;
            Prim(PrimitiveType.Cube, "sofa-seat", g, V(x, 0.34, -0.06), V(0.78, 0.12, 0.64), m);
            Prim(PrimitiveType.Cylinder, "sofa-seat-roll", g, V(x, 0.34, -0.38), V(0.12, 0.39, 0.12), m).transform.localRotation = Quaternion.Euler(0, 0, 90);
            Prim(PrimitiveType.Cube, "sofa-back-cushion", g, V(x, 0.62, 0.26), V(0.78, 0.46, 0.14), m).transform.localRotation = Quaternion.Euler(12, 0, 0);
        }
        foreach (float sx in new[] { -1f, 1f })
        {
            Prim(PrimitiveType.Cube, "sofa-arm", g, V(sx * (half + 0.04f), 0.29, 0), V(0.17, 0.4, 0.84), m);
            Prim(PrimitiveType.Cylinder, "sofa-arm-roll", g, V(sx * (half + 0.04f), 0.49, 0), V(0.17, 0.42, 0.17), m).transform.localRotation = Quaternion.Euler(90, 0, 0);
        }
    }

    static void LowTable(Transform root, Vector3 p, Texture2D top, Texture2D leg, Texture2D paper, Texture2D book)
    {
        Box(root, "lt-top", V(p.x, 0.4, p.z), V(0.9, 0.05, 0.5), top, true);
        Box(root, "lt-shelf", V(p.x, 0.12, p.z), V(0.86, 0.04, 0.46), top, true);
        foreach (float sx in new[] { -1f, 1f }) foreach (float sz in new[] { -1f, 1f })
            Box(root, "lt-leg", V(p.x + sx * 0.4, 0.19, p.z + sz * 0.2), V(0.07, 0.38, 0.07), leg, false);
        Box(root, "lt-book", V(p.x - 0.2, 0.44, p.z), V(0.26, 0.04, 0.19), book, true);
        Cyl(root, "lt-cup", V(p.x + 0.25, 0.46, p.z + 0.05), 0.035, 0.07, Mat(paper));
    }

    static void Trophy(Transform root, Vector3 p, Texture2D gold)
    {
        Cyl(root, "trophy-base", V(p.x, p.y + 0.02, p.z), 0.06, 0.04, Mat(gold));
        Cyl(root, "trophy-stem", V(p.x, p.y + 0.11, p.z), 0.015, 0.14, Mat(gold));
        Cyl(root, "trophy-cup", V(p.x, p.y + 0.24, p.z), 0.065, 0.14, Mat(gold));
    }

    static void Shield(Transform root, Vector3 p, Texture2D wood, Texture2D gold)
    {
        var s = Box(root, "shield", V(p.x, p.y + 0.13, p.z), V(0.04, 0.26, 0.22), wood, false);
        s.transform.rotation = Quaternion.Euler(-12, 0, 0);
        Box(root, "shield-plate", V(p.x + 0.025, p.y + 0.14, p.z), V(0.01, 0.12, 0.14), gold, false).transform.rotation = Quaternion.Euler(-12, 0, 0);
    }

    static void Bookshelf(Transform root, Vector3 p, Texture2D dark, Texture2D[] books)
    {
        float w = 1.5f, h = 2.0f, d = 0.38f;
        Box(root, "shelf-back", V(p.x - d / 2 + 0.01, h / 2, p.z), V(0.02, h, w), dark, false);
        Box(root, "shelf-top", V(p.x, h, p.z), V(d, 0.04, w + 0.04), dark, true);
        Box(root, "shelf-l", V(p.x, h / 2, p.z - w / 2), V(d, h, 0.03), dark, false);
        Box(root, "shelf-r", V(p.x, h / 2, p.z + w / 2), V(d, h, 0.03), dark, false);
        var rnd = new System.Random(5);
        for (int lv = 0; lv < 5; lv++)
        {
            float y = 0.04f + lv * 0.48f;
            Box(root, "plank", V(p.x, y, p.z), V(d, 0.03, w), dark, true);
            float z = p.z - w / 2 + 0.05f;
            while (z < p.z + w / 2 - 0.08f)
            {
                float t = 0.03f + (float)rnd.NextDouble() * 0.03f, bh = 0.24f + (float)rnd.NextDouble() * 0.14f;
                if (rnd.NextDouble() < 0.1) { z += 0.12f; continue; }
                Box(root, "book", V(p.x + 0.02, y + 0.015 + bh / 2, z + t / 2), V(d * 0.75f, bh, t), books[rnd.Next(books.Length)], false);
                z += t + 0.004f;
            }
        }
    }

    static void Door(Transform root, Vector3 p, Texture2D wood, Texture2D metal)
    {
        Box(root, "door-frame", V(p.x - 0.01, 1.05, p.z), V(0.04, 2.1, 1.0), wood, false);
        Box(root, "door", V(p.x - 0.03, 1.0, p.z), V(0.04, 2.0, 0.88), wood, false);
        Box(root, "door-panel-u", V(p.x - 0.055, 1.45, p.z), V(0.015, 0.75, 0.62), wood, false);
        Box(root, "door-panel-l", V(p.x - 0.055, 0.55, p.z), V(0.015, 0.7, 0.62), wood, false);
        Prim(PrimitiveType.Sphere, "knob", root, V(p.x - 0.09, 1.0, p.z - 0.34), V(0.07, 0.07, 0.07), Mat(metal));
    }

    // s は壁から部屋へ向かう側（左の壁 +1・右の壁 -1）
    static void Frame(Transform root, Vector3 p, float s, Texture2D wood, Texture2D paper, Texture2D accent)
    {
        Box(root, "frame", V(p.x, p.y, p.z), V(0.04, 0.5, 0.7), wood, false);
        Box(root, "frame-paper", V(p.x + s * 0.025, p.y, p.z), V(0.02, 0.42, 0.6), paper, false);
        Box(root, "frame-art", V(p.x + s * 0.04, p.y - 0.06, p.z), V(0.01, 0.14, 0.52), accent, false);
    }

    static void Plant(Transform root, Vector3 p, Texture2D pot, Texture2D leaf)
    {
        Cyl(root, "pot", V(p.x, 0.2, p.z), 0.18, 0.4, Mat(pot));
        var leaf2 = Noise(Hex("#3F6B3E"), 0.08f, 60);
        for (int i = 0; i < 14; i++)
        {
            float yaw = i * 137.5f * Mathf.Deg2Rad, tilt = (10 + (i % 5) * 8) * Mathf.Deg2Rad, len = 0.6f + ((i * 37) % 10) / 10f * 0.55f;
            var d = new Vector3(Mathf.Sin(tilt) * Mathf.Cos(yaw), Mathf.Cos(tilt), Mathf.Sin(tilt) * Mathf.Sin(yaw));
            var go = Prim(PrimitiveType.Sphere, "leaf", root, V(p.x, 0.4, p.z) + d * len / 2f, V(0.11, len, 0.02), Mat(i % 2 == 0 ? leaf : leaf2));
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, d);
        }
    }

    // 胡蝶蘭: 真鍮の鉢、幅広の葉、弧を描く茎に白い花
    static void Orchid(Transform root, Vector3 p, Texture2D leaf, Texture2D white, Texture2D brass, Texture2D pink)
    {
        Cyl(root, "orchid-pot", V(p.x, p.y + 0.06, p.z), 0.07, 0.12, MatG(brass, 0.5f));
        for (int i = 0; i < 4; i++)
        {
            float yaw = (i * 95 + 20) * Mathf.Deg2Rad, tilt = 65 * Mathf.Deg2Rad;
            var d = new Vector3(Mathf.Sin(tilt) * Mathf.Cos(yaw), Mathf.Cos(tilt), Mathf.Sin(tilt) * Mathf.Sin(yaw));
            var go = Prim(PrimitiveType.Sphere, "orchid-leaf", root, V(p.x, p.y + 0.13, p.z) + d * 0.12f, V(0.08, 0.24, 0.015), Mat(leaf));
            go.transform.rotation = Quaternion.FromToRotation(Vector3.up, d);
        }
        Vector3 At(float t) { return V(p.x + 0.4 * Mathf.Pow(t, 1.5f), p.y + 0.14 + 0.72 * t - 0.26 * t * t, p.z); }
        var stem = Mat(Noise(Hex("#3F6B3E"), 0.04f, 64));
        for (int i = 0; i < 10; i++) Beam(root, At(i / 10f), At((i + 1) / 10f), 0.014, stem);
        for (int i = 0; i < 6; i++)
        {
            float t = 0.3f + i * 0.13f, sz = 1.25f - i * 0.1f;
            var c = At(t) + V(0, 0.03, -0.025);
            for (int k = 0; k < 5; k++)
            {
                float ang = 90f + k * 72f, rad = ang * Mathf.Deg2Rad;
                var pe = Prim(PrimitiveType.Sphere, "orchid-petal", root, c + V(Mathf.Cos(rad) * 0.045 * sz, Mathf.Sin(rad) * 0.045 * sz, 0), V(0.095 * sz, 0.06 * sz, 0.012), Mat(white));
                pe.transform.rotation = Quaternion.Euler(0, 0, ang);
            }
            Prim(PrimitiveType.Sphere, "orchid-heart", root, c + V(0, 0, -0.012), V(0.03 * sz, 0.03 * sz, 0.014), Mat(pink));
        }
        Prim(PrimitiveType.Sphere, "orchid-bud", root, At(1f) + V(0.01, 0.025, 0), V(0.035, 0.05, 0.035), Mat(white));
    }

    // 模様
    static Texture2D Noise(Color c, float amp, int seed)
    {
        const int N = 256; var r = new System.Random(seed); var f = new float[N * N];
        for (int i = 0; i < f.Length; i++) f[i] = 1f + (float)(r.NextDouble() * 2 - 1) * amp;
        return Build(N, c, f);
    }

    static Texture2D Grain(Color c, int seed, bool alongZ)
    {
        const int N = 256; var r = new System.Random(seed); var band = new float[N / 4]; var f = new float[N * N];
        for (int i = 0; i < band.Length; i++) band[i] = 1f + (float)(r.NextDouble() * 2 - 1) * 0.07f;
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++) f[y * N + x] = band[(alongZ ? x : y) / 4] * (1f + (float)(r.NextDouble() * 2 - 1) * 0.015f);
        return Build(N, c, f);
    }

    static Texture2D Felt(Color c, int seed)
    {
        const int N = 256; var r = new System.Random(seed); var f = new float[N * N];
        var g8 = new float[64]; var g32 = new float[1024];
        for (int i = 0; i < g8.Length; i++) g8[i] = (float)(r.NextDouble() * 2 - 1);
        for (int i = 0; i < g32.Length; i++) g32[i] = (float)(r.NextDouble() * 2 - 1);
        for (int y = 0; y < N; y++) for (int x = 0; x < N; x++)
            f[y * N + x] = 1f + 0.06f * (0.7f * Samp(g8, 8, x, y, N) + 0.3f * Samp(g32, 32, x, y, N)) + (float)(r.NextDouble() * 2 - 1) * 0.015f;
        return Build(N, c, f);
    }

    static float Samp(float[] g, int cells, int x, int y, int n)
    {
        float gx = (float)x / n * cells, gy = (float)y / n * cells;
        int x0 = (int)Mathf.Floor(gx), y0 = (int)Mathf.Floor(gy);
        float tx = gx - x0, ty = gy - y0; tx = tx * tx * (3 - 2 * tx); ty = ty * ty * (3 - 2 * ty);
        int x1 = (x0 + 1) % cells, y1 = (y0 + 1) % cells; x0 %= cells; y0 %= cells;
        return Mathf.Lerp(Mathf.Lerp(g[y0 * cells + x0], g[y0 * cells + x1], tx), Mathf.Lerp(g[y1 * cells + x0], g[y1 * cells + x1], tx), ty);
    }

    static Texture2D Build(int n, Color c, float[] f)
    {
        var px = new Color[n * n];
        for (int i = 0; i < px.Length; i++) px[i] = new Color(c.r * f[i], c.g * f[i], c.b * f[i], 1f);
        var t = new Texture2D(n, n, TextureFormat.RGB24, true);
        t.SetPixels(px); t.wrapMode = TextureWrapMode.Repeat; t.filterMode = FilterMode.Bilinear; t.anisoLevel = 4; t.Apply(true);
        return t;
    }

    // 部品
    static Material Mat(Texture2D t) { return Mat(t, Vector2.one); }
    static Material Mat(Texture2D t, Vector2 tiling) { return Std(t, 0.08f, tiling, true); }
    // 名札・札・巻物など、後から材質を変える部品は共有から外す（rt3dshare）
    static Material MatOwn(Texture2D t, Vector2 tiling) { return Std(t, 0.08f, tiling, false); }
    internal static Material Unlit(Color c)
    {
        if (_share == null) { var m = new Material(Sh("Unlit/Color")); m.color = c; return m; }
        _share.Requests++;
        var key = ("Unlit/Color", (Texture)null, c, 0f, Vector2.zero);
        if (_share.Cache.TryGetValue(key, out var found)) return found;
        var created = Make(Sh("Unlit/Color")); created.color = c;
        _share.Cache.Add(key, created);
        return created;
    }
    internal static Material UnlitTex(Texture2D t) { return UnlitTex(t, Vector2.one); }
    static Material UnlitTex(Texture2D t, Vector2 tiling)
    {
        if (_share == null) { var m = new Material(Sh("Unlit/Texture")); m.mainTexture = t; m.mainTextureScale = tiling; return m; }
        _share.Requests++;
        var key = ("Unlit/Texture", (Texture)t, Color.white, 0f, Vector2.zero);
        if (_share.Cache.TryGetValue(key, out var found)) return found;
        var created = Make(Sh("Unlit/Texture")); created.mainTexture = t;
        _share.Cache.Add(key, created);
        return created;
    }

    // 測定用（rt3dshare）: 語が無いときは従来どおり呼ぶたびに材質を作る。共有するときタイルは材質に入れず、呼び出し側が同じ値を Prim の tile に渡す
    internal static Material Std(Texture2D t, float gloss, Vector2 tiling, bool share)
    {
        if (_share == null)
        {
            var m = new Material(Sh("Standard")); m.color = Color.white; m.SetFloat("_Glossiness", gloss);
            m.mainTexture = t; m.mainTextureScale = tiling; return m;
        }
        _share.Requests++;
        var key = ("Standard", (Texture)t, Color.white, gloss, Vector2.zero);
        if (share && _share.Cache.TryGetValue(key, out var found)) return found;
        var created = Make(Sh("Standard"));
        created.color = Color.white; created.SetFloat("_Glossiness", gloss); created.mainTexture = t;
        if (share) _share.Cache.Add(key, created);
        return created;
    }

    // 材質を作る。rt3dshare のときは作った数（after）と、Dispose で解放する一覧に入れる
    static Material Make(Shader shader)
    {
        var m = new Material(shader);
        if (_share != null) { _share.Made++; _share.Owned.Add(m); }
        return m;
    }

    // 材質の要求の数（before）。共有しなければ作られる数に当たる
    static void CountRequest() { if (_share != null) _share.Requests++; }

    // 人の板の透明度を掛けるシェーダー。Resources に置いてビルドに入れる（Shader.Find は実行ビルドで null になりうる）
    static Shader Res(string path)
    {
        var s = Resources.Load<Shader>(path);
        if (s == null) throw new InvalidOperationException("Resources にシェーダーが無い: " + path);
        return s;
    }

    // 根拠: GameObject.CreatePrimitive は物理モジュールの無い WebGL の実行ビルドでコライダーを足せず、呼ぶたびに「Can't add component because class '...Collider' doesn't exist!」を出す（ビルド 353〜355 で部屋を作る 1 回に 118 件）。組み込みのメッシュを種類ごとに 1 回だけ取り、以後は MeshFilter＋MeshRenderer だけの物を作る
    static readonly System.Collections.Generic.Dictionary<PrimitiveType, Mesh> PrimitiveMeshes = new System.Collections.Generic.Dictionary<PrimitiveType, Mesh>();
    internal static GameObject NewPrimitive(PrimitiveType type)
    {
        if (!PrimitiveMeshes.TryGetValue(type, out var mesh) || mesh == null)
        {
            // 根拠: 組み込みの Cylinder.fbx は CreatePrimitive の円柱と寸法が違い、カップ・ランプの台・時計が大きくなった（Editor の画素比較・平均差 3.0）。同じメッシュを取るため CreatePrimitive から取り出す
            var tmp = GameObject.CreatePrimitive(type);
            mesh = tmp.GetComponent<MeshFilter>().sharedMesh;
            if (Application.isPlaying) UnityEngine.Object.Destroy(tmp); else UnityEngine.Object.DestroyImmediate(tmp);
            PrimitiveMeshes[type] = mesh;
        }
        var go = new GameObject("prim");
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>();
        return go;
    }

    static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material m)
    {
        return Prim(type, name, parent, pos, scale, m, Vector2.one);
    }

    // tile は rt3dshare のときだけ、この部品の複製したメッシュの UV に掛ける（材質には入れていない）
    internal static GameObject Prim(PrimitiveType type, string name, Transform parent, Vector3 pos, Vector3 scale, Material m, Vector2 tile)
    {
        var go = NewPrimitive(type);
        go.name = name; go.transform.SetParent(parent, false); go.transform.localPosition = pos; go.transform.localScale = scale;
        go.GetComponent<Renderer>().sharedMaterial = m;
        if (_share != null && tile != Vector2.one) TileMesh(go, tile);
        return go;
    }

    // 測定用（rt3dshare）: 組み込みのメッシュは全部品が同じ物を指すので、部品ごとに複製して UV に uv * tile を掛ける（mainTextureScale と同じ式。オフセットは 0）
    static void TileMesh(GameObject go, Vector2 tile)
    {
        var filter = go.GetComponent<MeshFilter>();
        var src = filter.sharedMesh;
        if (!src.isReadable) throw new InvalidOperationException("組み込みメッシュを読めない（UV を掛けられない）: " + src.name);
        var uv = src.uv;
        var scaled = new Vector2[uv.Length];
        for (int i = 0; i < uv.Length; i++) scaled[i] = new Vector2(uv[i].x * tile.x, uv[i].y * tile.y);
        var copy = UnityEngine.Object.Instantiate(src);
        copy.uv = scaled;
        filter.sharedMesh = copy;
        _share.Owned.Add(copy);
        _share.MeshesCopied++;
    }

    // 模様の 1 枚は 1m。flat は水平の面。own は名札・札・巻物など、後から材質を変える物（共有から外す）
    static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Texture2D t, bool flat, bool own = false)
    {
        var uv = flat ? new Vector2(size.x, size.z) : new Vector2(Mathf.Max(size.x, size.z), size.y);
        return Prim(PrimitiveType.Cube, name, parent, pos, size, own ? MatOwn(t, uv) : Mat(t, uv), uv);
    }

    static GameObject Cyl(Transform parent, string name, Vector3 c, double radius, double height, Material m)
    {
        return Prim(PrimitiveType.Cylinder, name, parent, c, V(2 * radius, height / 2, 2 * radius), m);
    }

    static void Beam(Transform parent, Vector3 a, Vector3 b, double thick, Material m)
    {
        var d = b - a; var go = Prim(PrimitiveType.Cube, "beam", parent, (a + b) * 0.5f, new Vector3((float)thick, d.magnitude, (float)thick), m);
        go.transform.localRotation = Quaternion.FromToRotation(Vector3.up, d / d.magnitude);
    }

    static Color Hex(string hex) { Color c; if (!ColorUtility.TryParseHtmlString(hex, out c)) throw new ArgumentException(hex); return c; }
    static Vector3 V(double x, double y, double z) { return new Vector3((float)x, (float)y, (float)z); }
}

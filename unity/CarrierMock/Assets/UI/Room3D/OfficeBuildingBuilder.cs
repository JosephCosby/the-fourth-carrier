using System;
using System.Collections.Generic;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.Rendering;

// 社内の風景（OfficeView の断面）の建物を、手前の壁を外した 3D で組む。描かない（描くのは OfficeBuildingView）。裁定 20261203-b66d55ac・タスク 20261203-c6640a35。
// 画面の断面は 52px の等間隔の階（部屋 48px＋床の厚み 4px・屋上 24px・幅 628px）なので、カメラは正射影で少し見下ろし、手前の面の階の間隔が 52px になる縮尺で写す。
// 座標: x は断面の左端が 0（右へ正）、y は歩道の高さが 0、z は手前の切り口が 0（奥へ正）。1 画素は断面の画素（OfficeView の office__section の中の位置）
public sealed class OfficeBuilding
{
    public GameObject Root;
    public Camera Camera;
    public HqMaterialShare Share;
    public readonly List<Renderer> Plates = new List<Renderer>();
    public readonly List<Texture> Textures = new List<Texture>();
    // 声の話し手の頭の上の位置（断面の画素）。印と当たりをここに置く
    public readonly Dictionary<string, Vector2> Heads = new Dictionary<string, Vector2>();
}

// 階の中身。Kinds は階の部署（家具の置き方を決める）、People は座らせる人（Plate が null の人は置かない）
public sealed class OfficeFloorSpec
{
    public int Number;
    public DepartmentKind[] Kinds;
    public readonly List<OfficeSeat> People = new List<OfficeSeat>();
}

public sealed class OfficeSeat
{
    public string Key;
    // 席の中心（断面の画素の x）
    public float X;
    public Texture2D Plate;
    // 声の話し手なら声の番号（Heads の鍵）。ほかは null
    public string VoiceId;
}

public static class OfficeBuildingBuilder
{
    // 根拠: 本社 31・経営会議 30・取締役会 29・式典 28・演出 27/26/25 の次の空き（HqRoomBuilder の注記どおり 6〜31 は Project の layer 表で空き）
    public const int RoomLayer = 24;
    public const string PersonPrefix = "person-";

    // 断面の画素（OfficeView の office__section・office__row と同じ値）
    public const float SectionWidth = 628f;
    public const float SectionHeight = 364f;
    public const float RowPitch = 52f;
    public const float SlabPixels = 4f;
    public const float RoofPixels = 24f;
    public const float GroundTop = 336f;
    const float CoreRight = 56f;
    const float InnerLeft = 64f;
    const float InnerRight = 620f;
    // 席と部署の目印を置く幅（断面の画素）。広げた階の帯に写る部屋の左 6 割（RoomLeft 72 ＋ 帯 640 の半分）の内側
    const float WorkLeft = 84f;
    const float WorkRight = 388f;
    // 階の高さ 3.2m（事務所ビルの階高の目安 3.0〜4.0m の低い側）・奥行き 7m・見下ろし 7°
    public const float StoryMeters = 3.2f;
    const float Depth = 7f;
    const float Pitch = 7f;
    // 人の板の 1 画素の実寸と、あご（板の行 470）の高さ。座った人のあごは 1.18m（IpoCeremonyBuilder の立った人 1.45m から座高の差を引いた目安）
    const float PlateMeter = 0.0011f;
    const int ChinRow = 470;
    const float SeatedChin = 1.18f;
    // 人は机の奥（机の天板が板の下を隠す）
    const float DeskZ = 2.6f;
    const float PersonZ = 3.25f;

    // 1m が断面の何画素か（手前の面の階の間隔が 52px になる縮尺）
    public static float PixelsPerMeter => RowPitch / (StoryMeters * Mathf.Cos(Pitch * Mathf.Deg2Rad));
    static float Slab => StoryMeters * SlabPixels / RowPitch;
    static float M(float pixels) => pixels / PixelsPerMeter;

    public static OfficeBuilding Build(IList<OfficeFloorSpec> floors)
    {
        var building = new OfficeBuilding { Root = new GameObject("OfficeBuilding"), Share = new HqMaterialShare() };
        try
        {
            BuildInto(building, floors);
            foreach (var t in building.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RoomLayer;
            foreach (var l in building.Root.GetComponentsInChildren<Light>(true)) l.cullingMask = 1 << RoomLayer;
            building.Camera.cullingMask = 1 << RoomLayer;
            MeasureHeads(building, floors);
        }
        catch
        {
            Release(building);
            throw;
        }
        return building;
    }

    public static void Release(OfficeBuilding building)
    {
        if (building == null) return;
        if (building.Root != null) building.Root.SetActive(false);
        MeetingRoomBuilder.Kill(building.Root);
        if (building.Share != null) foreach (var owned in building.Share.Owned) MeetingRoomBuilder.Kill(owned);
        foreach (var t in building.Textures) MeetingRoomBuilder.Kill(t);
    }

    static void BuildInto(OfficeBuilding building, IList<OfficeFloorSpec> floors)
    {
        var share = building.Share;
        var root = building.Root.transform;
        var n = floors.Count;
        var left = 0f;
        var right = M(SectionWidth);
        var inL = M(InnerLeft);
        var inR = M(InnerRight);
        var top = n * StoryMeters + Slab;

        var concrete = Lit(share, OfficeColors.Concrete);
        Box(root, "ground", new Vector3(right / 2f, -0.05f, Depth / 2f - 2f), new Vector3(right + 20f, 0.1f, Depth + 12f), Lit(share, OfficeColors.Ground));
        Box(root, "core", new Vector3(M(CoreRight) / 2f, top / 2f, Depth / 2f), new Vector3(M(CoreRight), top, Depth), Lit(share, OfficeColors.Core));
        Box(root, "pillar-left", new Vector3((M(CoreRight) + inL) / 2f, top / 2f, 0.2f), new Vector3(inL - M(CoreRight), top, 0.4f), concrete);
        Box(root, "pillar-right", new Vector3((inR + right) / 2f, top / 2f, Depth / 2f), new Vector3(right - inR, top, Depth), concrete);
        // 床の厚み（1 階の下〜屋上）
        for (var i = 0; i <= n; i++)
            Box(root, "slab-" + i, new Vector3((left + right) / 2f, i * StoryMeters + Slab / 2f, Depth / 2f), new Vector3(right - left, Slab, Depth), concrete);
        Roof(building, root, inL, inR, top);

        var wall = Lit(share, OfficeColors.Wall);
        var glass = Flat(share, OfficeColors.Window);
        var mullion = Lit(share, OfficeColors.Mullion);
        for (var i = 0; i < n; i++)
        {
            var spec = floors[n - 1 - i];
            var y = i * StoryMeters + Slab;
            var tall = StoryMeters - Slab;
            var floorMat = Lit(share, OfficeColors.FloorOf(spec.Kinds));
            Box(root, "floor-" + spec.Number, new Vector3((inL + inR) / 2f, y + 0.005f, Depth / 2f), new Vector3(inR - inL, 0.01f, Depth), floorMat);
            Box(root, "wall-back-" + spec.Number, new Vector3((inL + inR) / 2f, y + tall / 2f, Depth + 0.05f), new Vector3(inR - inL, tall, 0.1f), wall);
            Box(root, "wall-left-" + spec.Number, new Vector3(inL + 0.05f, y + tall / 2f, Depth / 2f), new Vector3(0.1f, tall, Depth), wall);
            // 奥の窓の帯（腰 0.9m〜2.5m）と縦の枠 1.8m おき
            Box(root, "sky-" + spec.Number, new Vector3((inL + inR) / 2f, y + 1.7f, Depth - 0.01f), new Vector3(inR - inL - 0.6f, 1.6f, 0.02f), glass);
            for (var x = inL + 0.3f; x <= inR - 0.3f; x += 1.8f)
                Box(root, "mullion", new Vector3(x, y + 1.7f, Depth - 0.03f), new Vector3(0.08f, 1.6f, 0.04f), mullion);
            Furnish(building, root, spec, y, inL, inR);
        }

        // 光: 正面の上から差す光（床の厚みの影が部屋の奥へ落ちない浅い角度）と補助光
        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.transform.SetParent(root, false);
        sun.type = LightType.Directional; sun.color = MeetingRoomBuilder.Hex(OfficeColors.Sun); sun.intensity = 1.05f; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.35f, -0.22f, 1f));
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(root, false);
        fill.type = LightType.Directional; fill.color = MeetingRoomBuilder.Hex(OfficeColors.FillLight); fill.intensity = 0.4f; fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.LookRotation(new Vector3(-0.4f, -0.5f, 0.6f));

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = MeetingRoomBuilder.Hex(OfficeColors.Sky);
        var k = PixelsPerMeter;
        cam.orthographicSize = SectionHeight / 2f / k;
        cam.aspect = SectionWidth / SectionHeight;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 120f;
        var rotation = Quaternion.Euler(Pitch, 0f, 0f);
        cam.transform.localRotation = rotation;
        var up = rotation * Vector3.up;
        var forward = rotation * Vector3.forward;
        // 断面の (314, 182) が絵の真ん中。手前の面の歩道の線が断面の GroundTop
        cam.transform.localPosition = Vector3.right * (SectionWidth / 2f / k) + up * ((GroundTop - SectionHeight / 2f) / k) - forward * 50f;
        building.Camera = cam;
    }

    // 屋上: 手すりの立ち上がり・空調の機械・通信のアンテナの柱
    static void Roof(OfficeBuilding building, Transform root, float inL, float inR, float top)
    {
        var share = building.Share;
        var concrete = Lit(share, OfficeColors.Concrete);
        Box(root, "roof", new Vector3((inL + inR) / 2f, top + 0.01f, Depth / 2f), new Vector3(inR - inL, 0.02f, Depth), Lit(share, OfficeColors.Roof));
        Box(root, "parapet", new Vector3(M(SectionWidth) / 2f, top + 0.45f, 0.1f), new Vector3(M(SectionWidth) - M(CoreRight), 0.9f, 0.2f), concrete);
        var machine = Lit(share, OfficeColors.Equipment);
        for (var i = 0; i < 3; i++)
            Box(root, "equipment", new Vector3(inR - 3f - i * 2.4f, top + 0.5f, Depth - 2f), new Vector3(1.8f, 1.0f, 1.4f), machine);
        var mast = Lit(share, OfficeColors.Mast);
        var mx = inL + 4f;
        Prim(root, PrimitiveType.Cylinder, "mast", new Vector3(mx, top + 0.7f, Depth - 2.5f), new Vector3(0.14f, 0.7f, 0.14f), mast);
        for (var i = 0; i < 3; i++)
        {
            var a = i * 120f * Mathf.Deg2Rad;
            Box(root, "mast-panel", new Vector3(mx + Mathf.Sin(a) * 0.22f, top + 1.1f, Depth - 2.5f - Mathf.Cos(a) * 0.22f), new Vector3(0.22f, 0.5f, 0.08f), mast)
                .transform.localRotation = Quaternion.Euler(0f, i * 120f, 0f);
        }
    }

    // 階の家具を部署の種類で置き、人を席に座らせる。広げた階の帯に写るのは部屋の左 6 割（OfficeView の office__zoom は帯 1080 のうち左 640）なので、
    // 席と部署の目印（奥の壁ぎわ）はそこに置き、右の 4 割には打合せの机と鉢植えを置く
    static void Furnish(OfficeBuilding building, Transform root, OfficeFloorSpec spec, float y, float inL, float inR)
    {
        var share = building.Share;
        var has = new HashSet<DepartmentKind>(spec.Kinds ?? Array.Empty<DepartmentKind>());
        var workL = M(WorkLeft);
        var workR = M(WorkRight);
        var back = Depth - 0.6f;
        if (has.Contains(DepartmentKind.Network))
        {
            var rack = Lit(share, OfficeColors.Rack);
            var lamp = Flat(share, OfficeColors.RackLamp);
            for (var i = 0; i < 6; i++)
            {
                var x = workR - 0.6f - i * 0.75f;
                Box(root, "rack", new Vector3(x, y + 1.0f, back), new Vector3(0.65f, 2.0f, 0.9f), rack);
                for (var j = 0; j < 4; j++) Box(root, "rack-lamp", new Vector3(x - 0.18f + j * 0.12f, y + 1.5f - j * 0.3f, back - 0.46f), new Vector3(0.05f, 0.03f, 0.01f), lamp);
            }
        }
        if (has.Contains(DepartmentKind.Secretariat) || has.Contains(DepartmentKind.StrategyLegal))
        {
            var cx = workR - 3f;
            Prim(root, PrimitiveType.Cylinder, "top-table", new Vector3(cx, y + 0.72f, back - 1.2f), new Vector3(1.8f, 0.02f, 1.8f), Lit(share, OfficeColors.Wood));
            Prim(root, PrimitiveType.Cylinder, "leg-table", new Vector3(cx, y + 0.36f, back - 1.2f), new Vector3(0.12f, 0.36f, 0.12f), Lit(share, OfficeColors.DeskBody));
        }
        if (has.Contains(DepartmentKind.HumanResources) || has.Contains(DepartmentKind.Finance) || has.Contains(DepartmentKind.StrategyLegal))
        {
            Shelves(building, root, workL + 3f, y, back);
            Shelves(building, root, workL + 5f, y, back);
        }
        if (has.Contains(DepartmentKind.Sales) || has.Contains(DepartmentKind.SalesPlanning))
        {
            var board = Lit(share, OfficeColors.Board);
            Box(root, "board", new Vector3(workR - 2.5f, y + 1.3f, Depth - 0.04f), new Vector3(2.4f, 1.0f, 0.03f), board);
            Box(root, "board", new Vector3(workL + 4f, y + 1.3f, Depth - 0.04f), new Vector3(1.6f, 1.0f, 0.03f), board);
        }
        Plant(building, root, new Vector3(workL - 0.6f, y, back));
        // 右の 4 割: 打合せの机と鉢植え（1 階は入口の扉と待合の長いす）
        var right = (workR + inR) / 2f;
        if (has.Contains(DepartmentKind.CustomerCare))
        {
            var door = Flat(share, OfficeColors.Door);
            Box(root, "door", new Vector3(inR - 2.2f, y + 1.15f, Depth - 0.02f), new Vector3(0.95f, 2.3f, 0.04f), door);
            Box(root, "door", new Vector3(inR - 1.2f, y + 1.15f, Depth - 0.02f), new Vector3(0.95f, 2.3f, 0.04f), door);
            var bench = Lit(share, OfficeColors.Chair);
            Box(root, "bench", new Vector3(right - 2f, y + 0.22f, 3f), new Vector3(2.4f, 0.44f, 0.5f), bench);
            Box(root, "bench", new Vector3(right + 1.5f, y + 0.22f, 3f), new Vector3(2.4f, 0.44f, 0.5f), bench);
        }
        else
        {
            var wood = Lit(share, OfficeColors.Wood);
            Box(root, "top-meeting", new Vector3(right, y + 0.72f, 3.6f), new Vector3(3.2f, 0.05f, 1.2f), wood);
            Box(root, "leg-meeting", new Vector3(right, y + 0.36f, 3.6f), new Vector3(2.8f, 0.7f, 0.1f), Lit(share, OfficeColors.DeskBody));
        }
        Plant(building, root, new Vector3(inR - 0.8f, y, back));

        var deskTop = LitGloss(share, OfficeColors.DeskTop, 0.2f);
        var deskBody = Lit(share, OfficeColors.DeskBody);
        var monitor = Lit(share, OfficeColors.Monitor);
        var chair = Lit(share, OfficeColors.Chair);
        var seatXs = new List<float>();
        foreach (var person in spec.People) seatXs.Add(M(person.X));
        if (has.Contains(DepartmentKind.CustomerCare))
        {
            // 1 階の窓口: 机の代わりに長いカウンター（人はその奥）
            Box(root, "counter", new Vector3((workL + workR) / 2f, y + 0.5f, DeskZ), new Vector3(workR - workL, 1.0f, 0.6f), Lit(share, OfficeColors.Counter));
            Box(root, "top-counter", new Vector3((workL + workR) / 2f, y + 1.02f, DeskZ), new Vector3(workR - workL + 0.2f, 0.04f, 0.8f), Lit(share, OfficeColors.Wood));
        }
        else
        {
            for (var x = workL + 0.8f; x < workR; x += 1.6f)
                if (!seatXs.Exists(s => Mathf.Abs(s - x) < 0.8f)) Desk(root, x, y, deskTop, deskBody, monitor, chair);
            foreach (var x in seatXs) Desk(root, x, y, deskTop, deskBody, monitor, chair);
        }
        foreach (var person in spec.People) Person(building, root, person, y);
    }

    // 机（天板・前の幕板）・モニター（人の顔にかからないよう左へずらす）・椅子の背（人の後ろ）
    static void Desk(Transform root, float x, float y, Material top, Material body, Material monitor, Material chair)
    {
        Box(root, "desk-top", new Vector3(x, y + 0.72f, DeskZ), new Vector3(1.4f, 0.04f, 0.7f), top);
        Box(root, "desk-body", new Vector3(x, y + 0.42f, DeskZ - 0.33f), new Vector3(1.36f, 0.56f, 0.03f), body);
        Box(root, "monitor", new Vector3(x - 0.4f, y + 0.92f, DeskZ + 0.12f), new Vector3(0.5f, 0.28f, 0.03f), monitor);
        Box(root, "monitor", new Vector3(x - 0.4f, y + 0.8f, DeskZ + 0.14f), new Vector3(0.06f, 0.12f, 0.04f), monitor);
        Box(root, "chair-back", new Vector3(x, y + 0.9f, PersonZ + 0.35f), new Vector3(0.5f, 0.6f, 0.06f), chair);
    }

    static void Shelves(OfficeBuilding building, Transform root, float x, float y, float z)
    {
        var share = building.Share;
        var shelf = Lit(share, OfficeColors.Shelf);
        Box(root, "shelf", new Vector3(x, y + 0.9f, z), new Vector3(1.8f, 1.8f, 0.4f), shelf);
        var books = new Material[OfficeColors.Books.Length];
        for (var i = 0; i < books.Length; i++) books[i] = Lit(share, OfficeColors.Books[i]);
        for (var row = 0; row < 3; row++)
            for (var i = 0; i < 7; i++)
                Box(root, "book", new Vector3(x - 0.75f + i * 0.24f, y + 0.4f + row * 0.55f, z - 0.22f), new Vector3(0.16f, 0.36f, 0.04f), books[(row * 3 + i) % books.Length]);
    }

    static void Plant(OfficeBuilding building, Transform root, Vector3 at)
    {
        var share = building.Share;
        Prim(root, PrimitiveType.Cylinder, "pot", at + new Vector3(0f, 0.25f, 0f), new Vector3(0.45f, 0.25f, 0.45f), Lit(share, OfficeColors.Pot));
        var leaf = Lit(share, OfficeColors.Leaf);
        Prim(root, PrimitiveType.Sphere, "leaf", at + new Vector3(0f, 0.95f, 0f), new Vector3(0.8f, 0.9f, 0.8f), leaf);
        Prim(root, PrimitiveType.Sphere, "leaf", at + new Vector3(0.15f, 1.35f, 0.05f), new Vector3(0.55f, 0.6f, 0.55f), leaf);
    }

    // 人の板（座ったあごの高さで、机の奥に立てる）。絵は透明な画素の色を白にして写す（IntroHallBuilder.Plate と同じ扱い）
    static void Person(OfficeBuilding building, Transform root, OfficeSeat seat, float y)
    {
        if (seat.Plate == null) return;
        var pixels = seat.Plate.GetPixels32();
        for (var i = 0; i < pixels.Length; i++) if (pixels[i].a == 0) pixels[i] = OfficeColors.PlateClear;
        var tex = new Texture2D(seat.Plate.width, seat.Plate.height, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp };
        tex.SetPixels32(pixels);
        tex.Apply(true, true);
        building.Textures.Add(tex);
        var material = Fade(building.Share);
        material.mainTexture = tex;
        var quad = Prim(root, PrimitiveType.Quad, PlateName(seat), Vector3.zero, Vector3.one, material).transform;
        var renderer = quad.GetComponent<Renderer>();
        renderer.shadowCastingMode = ShadowCastingMode.Off;
        renderer.receiveShadows = false;
        building.Plates.Add(renderer);
        var w = tex.width * PlateMeter;
        var h = tex.height * PlateMeter;
        var bottom = y + SeatedChin - (tex.height - ChinRow) * PlateMeter;
        quad.localScale = new Vector3(w, h, 1f);
        quad.localPosition = new Vector3(M(seat.X), bottom + h / 2f, PersonZ);
        // 板は正射影のカメラに向ける（見下ろしの角だけ傾ける）
        quad.localRotation = Quaternion.Euler(Pitch, 0f, 0f);
    }

    // 板の名前（人の鍵と席の x。同じ人が 2 つの声の話し手でも席ごとに分ける）
    static string PlateName(OfficeSeat seat) => PersonPrefix + seat.Key + "@" + Mathf.RoundToInt(seat.X);

    // 声の話し手の頭の上（板の上端の中心）を断面の画素で測る
    static void MeasureHeads(OfficeBuilding building, IList<OfficeFloorSpec> floors)
    {
        foreach (var spec in floors)
            foreach (var seat in spec.People)
            {
                if (seat.VoiceId == null) continue;
                var renderer = building.Plates.Find(r => r.name == PlateName(seat));
                if (renderer == null) continue;
                var t = renderer.transform;
                var head = t.position + t.up * (t.lossyScale.y / 2f);
                var v = building.Camera.WorldToViewportPoint(head);
                building.Heads[seat.VoiceId] = new Vector2(v.x * SectionWidth, (1f - v.y) * SectionHeight);
            }
    }

    static GameObject Prim(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 scale, Material m)
        => HqRoomBuilder.Prim(type, name, parent, pos, scale, m, Vector2.one);

    static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Prim(parent, PrimitiveType.Cube, name, pos, size, m);

    static Material Own(HqMaterialShare share, Material m)
    {
        share.Owned.Add(m);
        share.Made++;
        return m;
    }

    static Material Lit(HqMaterialShare share, string hex) => LitGloss(share, hex, 0.06f);

    static Material LitGloss(HqMaterialShare share, string hex, float gloss)
    {
        var key = ("office-lit", (Texture)null, MeetingRoomBuilder.Hex(hex), gloss, Vector2.one);
        share.Requests++;
        if (share.Cache.TryGetValue(key, out var cached)) return cached;
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.color = key.Item3;
        m.SetFloat("_Glossiness", gloss);
        share.Cache[key] = m;
        return m;
    }

    static Material Flat(HqMaterialShare share, string hex)
    {
        var key = ("office-flat", (Texture)null, MeetingRoomBuilder.Hex(hex), 0f, Vector2.one);
        share.Requests++;
        if (share.Cache.TryGetValue(key, out var cached)) return cached;
        var m = Own(share, new Material(Shader.Find("Unlit/Color")));
        m.color = key.Item3;
        share.Cache[key] = m;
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

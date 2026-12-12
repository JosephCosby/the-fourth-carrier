using System;
using UnityEngine;
using UnityEngine.Rendering;

// タイトルの外の 2 場面（丘の上の鉄塔の基地局・街角の携帯ショップ）を実行中に組んで 1 回描く本物の 3D（20261126-be165178 の答え・muse の参考の絵の構図）。
// 部屋の層（28〜31）と別の層で組み、描いたら全部捨てる。電波の輪は絵ではなくタイトルの画面が重ねて動かす（Tower が電波の出る点を返す）
public static class TitleSceneBuilder
{
    public const int Layer = 27;
    public const int Width = 960;
    public const int Height = 540;

    public sealed class Still
    {
        public RenderTexture Picture;
        // 鉄塔の場面は電波の出る点、ショップの場面は看板の帯の中央（絵の中の 0〜1・左下が原点）
        public Vector2 Source;
    }

    public static Still Tower() => Shoot(BuildTower);

    // sign: 看板の店名の字の絵（null なら字の無い帯）。高さは字の絵の 1 行（印 96px と社名 56px）が帯の高さの 7 割に収まる比（根拠: なし（PM の値））。
    // 幅は最長の社名（CompanyNameRule の 10 字）の行 96+24+560=680px が収まる幅（640 では 20px はみ出した・review3 R1）
    public const int SignWidth = 768, SignHeight = 166;
    public static Color SignGround => C("c36");

    public static Still Shop(Texture sign) => Shoot((root, cam) => BuildShop(root, cam, sign));

    static Still Shoot(Func<Transform, Camera, Vector3?> build)
    {
        var root = new GameObject("title-scene").transform;
        var saved = HqRoomBuilder.SaveEnvironment();
        RenderTexture msaa = null;
        RoomRough rough = null;
        try
        {
            var cam = new GameObject("cam").AddComponent<Camera>();
            cam.transform.SetParent(root, false);
            cam.enabled = false;
            cam.cullingMask = 1 << Layer;
            cam.clearFlags = CameraClearFlags.SolidColor;
            var source = build(root, cam);
            foreach (var t in root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = Layer;
            MeetingRoomBuilder.ExcludeLayerFromScene(root, Layer);
            msaa = new RenderTexture(Width, Height, 24, RenderTextureFormat.ARGB32) { antiAliasing = 4 };
            var picture = new RenderTexture(Width, Height, 0, RenderTextureFormat.ARGB32);
            void ShootLit(RenderTexture dst)
            {
                cam.targetTexture = msaa;
                cam.Render();
                cam.targetTexture = null;
                Graphics.Blit(msaa, dst);
            }
            // 部屋と同じラフ加工をかける。かけられなければ光ありの絵のまま
            rough = RoomRough.TryCreate(root.gameObject, cam, RoomRoughStyle.Outdoor);
            var drawn = false;
            if (rough != null)
            {
                drawn = rough.Render(picture, ShootLit);
                if (!drawn) Debug.LogWarning("[rt3d] タイトルの外の場面のラフ加工が動かない: " + rough.FailReason);
                rough.Dispose();
            }
            if (!drawn) ShootLit(picture);
            Debug.Log("[rt3d] title outdoor path=" + (drawn ? "runtime" : "plain"));
            var still = new Still { Picture = picture };
            if (source.HasValue)
            {
                var v = cam.WorldToViewportPoint(source.Value);
                still.Source = new Vector2(v.x, v.y);
            }
            return still;
        }
        finally
        {
            HqRoomBuilder.RestoreEnvironment(saved);
            // ラフ加工が部品ごとに複製したメッシュは root を捨てても残る（owned を渡さないので全部品ぶん）。例外の途中でも放す。Dispose は 2 回呼んでも安全
            if (rough != null)
            {
                rough.Dispose();
                rough.ReleaseCopies();
            }
            if (msaa != null) { msaa.Release(); MeetingRoomBuilder.Kill(msaa); }
            // 捨てるのは自分で作った材質と絵だけ（Kenney の模型の材質は素材の物で、壊さない）
            foreach (var o in Made) MeetingRoomBuilder.Kill(o);
            Made.Clear();
            // 実行中の Destroy はコマの終わりまで残るので、次の場面に写り込まないよう先に隠す
            root.gameObject.SetActive(false);
            MeetingRoomBuilder.Kill(root.gameObject);
        }
    }

    // 場面の色は Resources/Room3D/title-scene-colors.txt（名前=#RRGGBB）から読む（絵の色の表。UI の色はトークン）
    static System.Collections.Generic.Dictionary<string, Color> _colors;

    static Color C(string name)
    {
        if (_colors == null)
        {
            _colors = new System.Collections.Generic.Dictionary<string, Color>();
            var asset = Resources.Load<TextAsset>("Room3D/title-scene-colors");
            if (asset == null) throw new InvalidOperationException("Resources に無い: Room3D/title-scene-colors");
            foreach (var line in asset.text.Split(NewLine))
            {
                var kv = line.Trim().Split('=');
                if (kv.Length == 2 && ColorUtility.TryParseHtmlString(kv[1].Trim(), out var c)) _colors[kv[0].Trim()] = c;
            }
        }
        if (!_colors.TryGetValue(name, out var color)) throw new InvalidOperationException("色の表に無い: " + name);
        return color;
    }

    static readonly char[] NewLine = { (char)10 };

    static void Ambient(string sky, string equator, string ground)
    {
        RenderSettings.skybox = null;
        RenderSettings.fog = false;
        RenderSettings.ambientMode = AmbientMode.Trilight;
        RenderSettings.ambientSkyColor = C(sky);
        RenderSettings.ambientEquatorColor = C(equator);
        RenderSettings.ambientGroundColor = C(ground);
    }

    // 夕暮れの郊外の丘。頂に格子の鉄塔、てっぺんにアンテナの束、麓と奥に灯りの点いた家
    static Vector3? BuildTower(Transform root, Camera cam)
    {
        Ambient("c01", "c02", "c03");
        cam.backgroundColor = C("c04");
        cam.fieldOfView = 38f;
        cam.transform.position = new Vector3(0f, 3.6f, -27f);
        cam.transform.rotation = Quaternion.Euler(-6f, 0f, 0f);
        cam.farClipPlane = 400f;
        Sun(root, "c05", 0.55f, new Vector3(8f, -60f, 0f));
        // 空は上の藍から地平の淡い橙へ細い帯を重ねて移す（色の継ぎ目を目立たせない）
        var skyTop = C("c06");
        var skyLow = C("c07");
        const int steps = 128;
        var sky = new Texture2D(1, steps, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (var i = 0; i < steps; i++) sky.SetPixel(0, i, Color.Lerp(skyLow, skyTop, Mathf.Pow(i / (float)(steps - 1), 0.7f)));
        sky.Apply();
        Made.Add(sky);
        var skyMat = Make("Unlit/Texture");
        skyMat.mainTexture = sky;
        Quad(root, new Vector3(0f, 95f, 160f), new Vector3(420f, 210f, 1f), skyMat).name = "sky";
        for (var i = 0; i < 7; i++)
            Blob(root, new Vector3(-90f + i * 30f, -6f, 120f + (i % 2) * 10f), new Vector3(60f, 22f + (i % 3) * 6f, 30f), "c08");
        // 丘
        Blob(root, new Vector3(0f, -9f, 14f), new Vector3(34f, 24f, 26f), "c09");
        Blob(root, new Vector3(-20f, -10f, 6f), new Vector3(40f, 14f, 22f), "c10");
        Blob(root, new Vector3(22f, -11f, 4f), new Vector3(36f, 16f, 20f), "c11");
        // 鉄塔（四本の脚が上ですぼまる格子）
        var steel = Lit("c12", 0.3f);
        var top = new Vector3(0f, 18.5f, 14f);
        var baseY = 2.6f;
        const float baseHalf = 1.6f, topHalf = 0.35f;
        var corners = new[] { new Vector2(-1, -1), new Vector2(1, -1), new Vector2(1, 1), new Vector2(-1, 1) };
        Vector3 At(Vector2 c, float t) => new Vector3(c.x * Mathf.Lerp(baseHalf, topHalf, t), Mathf.Lerp(baseY, top.y - 2f, t), 14f + c.y * Mathf.Lerp(baseHalf, topHalf, t));
        const int levels = 7;
        for (var k = 0; k < 4; k++)
        {
            Beam(root, At(corners[k], 0f), At(corners[k], 1f), 0.09f, steel);
            var n = corners[(k + 1) % 4];
            for (var l = 0; l < levels; l++)
            {
                float a = l / (float)levels, b = (l + 1) / (float)levels;
                Beam(root, At(corners[k], a), At(n, b), 0.04f, steel);
                Beam(root, At(n, a), At(corners[k], b), 0.04f, steel);
                Beam(root, At(corners[k], b), At(n, b), 0.05f, steel);
            }
        }
        Beam(root, At(Vector2.zero, 1f), top, 0.06f, steel);
        // 携帯の基地局に特有の細長い板のアンテナ（斜め 4 方向に 2 枚ずつ（左右どちらの輪郭にも板が出る）・腕で塔から外へ張り出す）を上下 2 段に。遠目でも形が残るよう実物より太く長くした（根拠: なし（PM の値））
        // 板は照明を受けない灰白（夕日を受けると骨組みと同じ褐色に沈んだ・terra-three A-04）。塔から離して背景を間に見せる
        var panel = Unlit("c33");
        foreach (var (y, radius, tall, perSector) in new[] { (top.y - 1.6f, 1.45f, 2.6f, 2), (top.y - 4.6f, 1.55f, 2.0f, 1) })
        {
            for (var sector = 0; sector < 4; sector++)
            {
                for (var j = 0; j < perSector; j++)
                {
                    var yaw = sector * 90f + (perSector == 1 ? 0f : (j == 0 ? -16f : 16f)) + 45f;
                    var ang = yaw * Mathf.Deg2Rad;
                    var p = new Vector3(Mathf.Sin(ang) * radius, y, 14f + Mathf.Cos(ang) * radius);
                    Box(root, p, new Vector3(0.55f, tall, 0.14f), panel, Quaternion.Euler(0f, yaw, 0f));
                    Beam(root, new Vector3(0f, y + tall * 0.3f, 14f), p + new Vector3(0f, tall * 0.3f, 0f), 0.04f, steel);
                    Beam(root, new Vector3(0f, y - tall * 0.3f, 14f), p - new Vector3(0f, tall * 0.3f, 0f), 0.04f, steel);
                }
            }
        }
        var dish = Lit("c14", 0.3f);
        foreach (var (y, side) in new[] { (11.5f, 1f), (8.5f, -1f) })
        {
            var d = Cyl(root, new Vector3(side * 0.9f, y, 13.6f), new Vector3(0.55f, 0.06f, 0.55f), dish);
            d.transform.rotation = Quaternion.Euler(0f, 0f, 90f);
        }
        // 頂の柵と小屋
        Box(root, new Vector3(0f, 2.75f, 14f), new Vector3(4.2f, 0.3f, 4.2f), Lit("c15", 0.1f));
        Box(root, new Vector3(1.9f, 3.2f, 15.2f), new Vector3(0.9f, 0.9f, 0.7f), Lit("c16", 0.1f));
        // 家と木と柵は Kenney の City Kit (Suburban)（CC0・Resources/TitleKenney）。窓の灯りは照明を受けない暖色の板を家の正面に重ねる
        var rng = new System.Random(7);
        var glow = Unlit("c24");
        void House(Vector3 p, float width, float yaw)
        {
            var house = Spawn(root, "suburban/building-type-" + (char)('a' + rng.Next(8)), p, yaw, width);
            if (house == null) return;
            var b = Bounds(house);
            var face = Quaternion.Euler(0f, 0f, 0f);
            for (var w = 0; w < 2; w++)
            {
                if (rng.NextDouble() < 0.2) continue;
                var at = new Vector3(p.x + (w == 0 ? -0.22f : 0.22f) * width, b.min.y + b.size.y * 0.3f, b.min.z - 0.03f);
                Quad(root, at, new Vector3(0.16f * width, 0.13f * width, 1f), glow, face).name = "glow";
            }
        }
        for (var i = 0; i < 9; i++) House(new Vector3(-13f + i * 3.4f + (float)rng.NextDouble(), -1.3f - (i % 3) * 0.4f, -2f - (i % 2) * 1.6f), 2.2f, (float)rng.NextDouble() * 20f - 10f);
        for (var i = 0; i < 16; i++) House(new Vector3(-40f + i * 5.4f, -0.4f + (float)rng.NextDouble(), 34f + (i % 3) * 6f), 2.8f, (float)rng.NextDouble() * 20f - 10f);
        for (var i = 0; i < 14; i++) Spawn(root, i % 3 == 0 ? "suburban/tree-small" : "suburban/tree-large", new Vector3(TreeX(-16f + i * 2.5f + (float)rng.NextDouble()), -0.6f, 1f + (float)rng.NextDouble() * 3f), (float)rng.NextDouble() * 360f, 1.6f + (float)rng.NextDouble() * 0.6f);
        for (var i = 0; i < 4; i++) Spawn(root, "suburban/fence-1x3", new Vector3(-1.5f + i * 1.0f, 2.9f, 12f), 0f, 1.0f);
        return top;
    }

    // 交差点の角の携帯ショップ（曇りの昼）。白い看板の帯・店先・中の端末の棚・のぼり 3 本・横断歩道・信号の柱
    static Vector3? BuildShop(Transform root, Camera cam, Texture sign)
    {
        Ambient("c26", "c27", "c28");
        cam.backgroundColor = C("c29");
        cam.fieldOfView = 38f;
        cam.transform.position = new Vector3(-1.5f, 1.6f, -4.5f);
        cam.transform.rotation = Quaternion.Euler(2f, 34f, 0f);
        cam.farClipPlane = 200f;
        Sun(root, "c30", 0.7f, new Vector3(50f, 30f, 0f));
        // 道と歩道
        Box(root, new Vector3(0f, -0.05f, 0f), new Vector3(80f, 0.1f, 80f), Lit("c31", 0.05f));
        Box(root, new Vector3(5f, 0.05f, 4.5f), new Vector3(14f, 0.15f, 4f), Lit("c32", 0.05f));
        Box(root, new Vector3(-1.2f, 0.05f, 12f), new Vector3(3.6f, 0.15f, 20f), Lit("c32", 0.05f));
        var white = Lit("c33", 0.05f);
        for (var i = 0; i < 7; i++) Box(root, new Vector3(3f, 0.01f, 1.6f - i * 0.75f), new Vector3(6f, 0.02f, 0.4f), white);
        for (var i = 0; i < 4; i++) Box(root, new Vector3(-3.6f - i * 0.75f, 0.01f, 8f), new Vector3(0.4f, 0.02f, 5f), white);
        // 店の建物は Kenney の City Kit (Commercial)。1 階の前に店先を組む
        // 建物の前面は店先の奥（z 6.6）に揃える（中心で置くと奥行きの分だけ前へ出て、看板と棚を呑んだ）
        var shopBuilding = Spawn(root, "commercial/building-c", new Vector3(6f, 0f, 9f), 180f, 9.4f);
        if (shopBuilding != null)
        {
            var sb = Bounds(shopBuilding);
            shopBuilding.transform.position += new Vector3(0f, 0f, 6.6f - sb.min.z);
        }
        Spawn(root, "commercial/building-f", new Vector3(16f, 0f, 9.5f), 180f, 9f);
        // 看板の帯。社名は遊びで決まるので、字の絵を帯の前の面に貼る（画面に重ねた字は看板と傾きが合わなかった・ユーザーの v41 の指摘）
        Box(root, new Vector3(6f, 2.75f, 6.1f), new Vector3(9.2f, 0.9f, 0.25f), Lit("c36", 0.1f));
        if (sign != null)
        {
            var signMat = Make("Unlit/Texture");
            signMat.mainTexture = sign;
            const float signTall = 0.86f;
            Quad(root, new Vector3(7.55f, 2.75f, 5.96f), new Vector3(signTall * SignWidth / SignHeight, signTall, 1f), signMat).name = "sign";
        }
        // 看板の印（端末の形の濃い縦長と電波の 3 本の弧の代わりの段）
        Box(root, new Vector3(4.6f, 2.75f, 5.96f), new Vector3(0.32f, 0.58f, 0.02f), Unlit("c37"));
        for (var i = 0; i < 3; i++) Box(root, new Vector3(5.05f + i * 0.2f, 2.6f + i * 0.1f, 5.96f), new Vector3(0.1f, 0.22f + i * 0.2f, 0.02f), Unlit("c37"));
        // ガラスの店先（中が明るい）と中の棚・端末
        Box(root, new Vector3(6f, 1.15f, 8.8f), new Vector3(8.8f, 2.3f, 0.1f), Unlit("c38"));
        var shelf = Lit("c39", 0.1f);
        var phone = Unlit("c40");
        for (var s = 0; s < 4; s++)
        {
            var x = 2.6f + s * 2.2f;
            Box(root, new Vector3(x, 1.1f, 8.6f), new Vector3(1.8f, 1.8f, 0.3f), shelf);
            for (var r = 0; r < 3; r++)
                for (var c = 0; c < 5; c++)
                    Box(root, new Vector3(x - 0.66f + c * 0.33f, 0.6f + r * 0.5f, 8.42f), new Vector3(0.22f, 0.38f, 0.02f), phone);
        }
        Box(root, new Vector3(4.5f, 0.45f, 7.6f), new Vector3(3f, 0.9f, 0.7f), Lit("c41", 0.4f));
        Box(root, new Vector3(4.5f, 0.92f, 7.6f), new Vector3(3f, 0.04f, 0.7f), Unlit("c42"));
        // 店先は開け放し（ガラスを置くとラフ加工で手前のガラスだけが描かれ、棚と端末が消えた）。枠だけ置く
        var frame = Lit("c52", 0.3f);
        for (var i = 0; i < 5; i++) Box(root, new Vector3(1.6f + i * 2.2f, 1.2f, 6.55f), new Vector3(0.08f, 2.4f, 0.08f), frame);
        // 人（客と店員）
        Person(root, new Vector3(3.6f, 0f, 8.0f), "c44");
        Person(root, new Vector3(7.6f, 0f, 8.2f), "c45");
        // のぼり 3 本を 2 色で（5f85d09b の答え: 5 色は多い）
        var colors = new[] { "c46", "c47", "c46" };
        for (var i = 0; i < colors.Length; i++)
        {
            var x = 2.6f + i * 1.0f;
            var z = 5.4f;
            Beam(root, new Vector3(x, 0f, z), new Vector3(x, 2.9f, z), 0.025f, Lit("c51", 0.3f));
            Box(root, new Vector3(x + 0.22f, 1.75f, z), new Vector3(0.42f, 2.0f, 0.02f), Lit(colors[i], 0.05f));
        }
        // 信号・電柱・街灯・奥の町並みは Kenney の City Kit (Roads)・(Commercial)
        Spawn(root, "roads/traffic-light", new Vector3(8.4f, 0f, 4.6f), 270f, 1.6f);
        Spawn(root, "roads/electricity-pole", new Vector3(-1.3f, 0f, 9f), 0f, 1.2f);
        Spawn(root, "roads/light-square", new Vector3(11f, 0f, 5.6f), 180f, 1.0f);
        var rng = new System.Random(11);
        for (var i = 0; i < 6; i++)
            Spawn(root, "commercial/low-detail-building-" + (char)('a' + rng.Next(4)), new Vector3(-6f - (float)rng.NextDouble() * 2f, 0f, 14f + i * 5f), 90f, 4.5f);
        for (var i = 0; i < 3; i++)
            Spawn(root, "commercial/building-" + (char)('d' + i), new Vector3(24f + i * 8f, 0f, 10f + i), 180f, 7.5f);
        return null;
    }

    // Kenney の模型を出し、横幅が width になるよう同じ比で縮め、底を at.y・中心を at の x・z に置く。無ければ null
    static GameObject Spawn(Transform root, string name, Vector3 at, float yaw, float width)
    {
        var prefab = Resources.Load<GameObject>("TitleKenney/" + name);
        if (prefab == null)
        {
            Debug.LogWarning("TitleSceneBuilder: 素材が無い: " + name);
            return null;
        }
        var g = UnityEngine.Object.Instantiate(prefab, root, false);
        g.transform.rotation = Quaternion.Euler(0f, yaw, 0f);
        g.transform.position = Vector3.zero;
        g.transform.localScale = Vector3.one;
        var b = Bounds(g);
        var span = Mathf.Max(b.size.x, b.size.z);
        if (span > 0f) g.transform.localScale = Vector3.one * (width / span);
        b = Bounds(g);
        g.transform.position = new Vector3(at.x - b.center.x, at.y - b.min.y, at.z - b.center.z);
        return g;
    }

    static Bounds Bounds(GameObject g)
    {
        var rs = g.GetComponentsInChildren<Renderer>(true);
        if (rs.Length == 0) return new Bounds(g.transform.position, Vector3.zero);
        var b = rs[0].bounds;
        foreach (var r in rs) b.Encapsulate(r.bounds);
        return b;
    }

    // 鉄塔の脚の前（x が ±2.5 の内）には木を置かない（塔の足元を隠さない）
    static float TreeX(float x) => Mathf.Abs(x) < 2.5f ? Mathf.Sign(x == 0f ? 1f : x) * 2.5f : x;

    static void Person(Transform root, Vector3 at, string coat)
    {
        Box(root, at + new Vector3(0f, 0.75f, 0f), new Vector3(0.42f, 1.0f, 0.28f), Lit(coat, 0.05f));
        Box(root, at + new Vector3(0f, 0.15f, 0f), new Vector3(0.32f, 0.3f, 0.22f), Lit("c59", 0.05f));
        var head = HqRoomBuilder.NewPrimitive(PrimitiveType.Sphere);
        Place(root, head, at + new Vector3(0f, 1.42f, 0f), new Vector3(0.24f, 0.28f, 0.24f), Lit("c60", 0.1f));
    }

    static void Sun(Transform root, string color, float intensity, Vector3 euler)
    {
        var sun = new GameObject("sun").AddComponent<Light>();
        sun.transform.SetParent(root, false);
        sun.type = LightType.Directional;
        sun.color = C(color);
        sun.intensity = intensity;
        sun.shadows = LightShadows.Soft;
        sun.shadowStrength = 0.45f;
        sun.cullingMask = 1 << Layer;
        sun.transform.rotation = Quaternion.Euler(euler);
    }

    static readonly System.Collections.Generic.List<UnityEngine.Object> Made = new System.Collections.Generic.List<UnityEngine.Object>();

    static Material Make(string shaderName)
    {
        var shader = Shader.Find(shaderName);
        if (shader == null) throw new InvalidOperationException("シェーダーが無い: " + shaderName);
        var m = new Material(shader);
        Made.Add(m);
        return m;
    }

    static Material Lit(string hex, float smooth)
    {
        var m = Make("Standard");
        m.color = C(hex);
        m.SetFloat("_Glossiness", smooth);
        return m;
    }

    static Material Unlit(string hex)
    {
        var m = Make("Unlit/Color");
        m.color = C(hex);
        return m;
    }


    static int _parts;

    static GameObject Place(Transform root, GameObject g, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
    {
        // ラフ加工は同じ名前の部品の境に線を引かないので、組んだ部品は 1 つずつ別の名前にする
        g.name = "part-" + (++_parts);
        g.transform.SetParent(root, false);
        g.transform.position = pos;
        g.transform.rotation = rot ?? Quaternion.identity;
        g.transform.localScale = scale;
        var col = g.GetComponent<Collider>();
        if (col != null) MeetingRoomBuilder.Kill(col);
        g.GetComponent<Renderer>().sharedMaterial = m;
        return g;
    }

    static GameObject Box(Transform root, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        => Place(root, HqRoomBuilder.NewPrimitive(PrimitiveType.Cube), pos, scale, m, rot);

    static GameObject Cyl(Transform root, Vector3 pos, Vector3 scale, Material m)
        => Place(root, HqRoomBuilder.NewPrimitive(PrimitiveType.Cylinder), pos, scale, m);

    static GameObject Quad(Transform root, Vector3 pos, Vector3 scale, Material m, Quaternion? rot = null)
        => Place(root, HqRoomBuilder.NewPrimitive(PrimitiveType.Quad), pos, scale, m, rot);

    static GameObject Blob(Transform root, Vector3 pos, Vector3 scale, string hex)
        => Place(root, HqRoomBuilder.NewPrimitive(PrimitiveType.Sphere), pos, scale, Lit(hex, 0.02f));

    // a から b への細い角材
    static void Beam(Transform root, Vector3 a, Vector3 b, float thick, Material m)
    {
        var d = b - a;
        Box(root, (a + b) / 2f, new Vector3(thick, d.magnitude, thick), m, Quaternion.FromToRotation(Vector3.up, d.normalized));
    }
}

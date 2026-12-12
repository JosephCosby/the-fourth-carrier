using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// サービスエリア（1 つの州を広げた地図）の地形を 3D で組む。描かない（描くのは AreaTerrainView）。裁定 20261203-b66d55ac・タスク 20261203-c6640a35。
// 置き場は AreaLayout（区分と州の番号で決まる固定の形・928×344 の絵の座標）。
// 地表の色分け（電波の強さ）・川・道・線路・混雑の斜線・地下の圏外の経路は地形の面に描き、山は起伏、家・ビル・モール・鉄塔・木は立体で置く。
// カメラは正射影で斜めに見下ろし、高さ 0 の点が地図の絵と同じ画素に写る（声の印・札の UI の座標がそのまま使える）
public sealed class AreaTerrain
{
    public GameObject Root;
    public Camera Camera;
    public HqMaterialShare Share;
    public readonly List<UnityEngine.Object> Made = new List<UnityEngine.Object>();
}

public static class AreaTerrainBuilder
{
    // 根拠: 全国地図 23 の次の空き（HqRoomBuilder の注記どおり 6〜31 は Project の layer 表で空き）
    public const int RoomLayer = 22;
    public const float PlaneWidth = 928f;
    public const float PlaneHeight = 344f;
    const float Unit = 0.1f;
    const float Pitch = AreaLayout.Pitch;
    // 地形の格子の間隔（画素）
    const int Step = 3;

    static float Sin => Mathf.Sin(Pitch * Mathf.Deg2Rad);

    // 最後に地表の絵を塗るのにかかった時間（ミリ秒・検査の記録用）
    public static double LastPaintMs { get; private set; }
    // 最後に組んだ街の数え（検査の記録用）: 家・中層・街区の棟の数と、街区の楕円からの遠さの帯ごとの屋根の割合・上の端で切れる箱
    public static string LastCity { get; private set; }

    // 組んでいる間の配置（Build の中だけで使う）
    static AreaLayout _layout;

    public static AreaTerrain Build(AreaLayout layout)
    {
        var terrain = new AreaTerrain { Root = new GameObject("AreaTerrain"), Share = new HqMaterialShare() };
        _layout = layout;
        try
        {
            BuildInto(terrain);
            foreach (var t in terrain.Root.GetComponentsInChildren<Transform>(true)) t.gameObject.layer = RoomLayer;
            foreach (var l in terrain.Root.GetComponentsInChildren<Light>(true)) l.cullingMask = 1 << RoomLayer;
            terrain.Camera.cullingMask = 1 << RoomLayer;
        }
        catch
        {
            Release(terrain);
            throw;
        }
        finally
        {
            _layout = null;
        }
        return terrain;
    }

    public static void Release(AreaTerrain terrain)
    {
        if (terrain == null) return;
        if (terrain.Root != null) terrain.Root.SetActive(false);
        MeetingRoomBuilder.Kill(terrain.Root);
        if (terrain.Share != null) foreach (var owned in terrain.Share.Owned) MeetingRoomBuilder.Kill(owned);
        foreach (var made in terrain.Made) MeetingRoomBuilder.Kill(made);
    }

    static void BuildInto(AreaTerrain terrain)
    {
        var share = terrain.Share;
        var root = terrain.Root.transform;
        var occupied = new bool[(int)PlaneWidth * (int)PlaneHeight];
        var paintWatch = System.Diagnostics.Stopwatch.StartNew();
        var map = Paint(occupied);
        // 道・川・線路・経路の画素（ビルが奥の線を隠さないかを見る）。街路は隠れてよい（街路ごとに高さを抑えると大都市の芯が低くまばらになった・Sol の検収 20261204）
        var lines = new bool[occupied.Length];
        Reserve(lines, _layout.RiverUpper, 4f);
        Reserve(lines, _layout.RiverLower, 6f);
        Reserve(lines, _layout.Highway, 7f);
        Reserve(lines, _layout.CoastRoad, 5f);
        Reserve(lines, _layout.RailWest, 4f);
        Reserve(lines, _layout.RailEast, 4f);
        // 網の線と高速鉄道も手前のビルに隠させない（支線が建物の奥で途切れて見えた・Codex のレビュー 9788541d）
        foreach (var line in _layout.RailLines) Reserve(lines, line, 4f);
        Reserve(lines, _layout.Shinkansen, 5f);
        Reserve(lines, _layout.RouteWest, 6f);
        Reserve(lines, _layout.RoutePoints, 16f);
        LastPaintMs = paintWatch.Elapsed.TotalMilliseconds;
        terrain.Made.Add(map);
        var ground = Own(share, new Material(Shader.Find("Standard")));
        ground.mainTexture = map;
        ground.SetFloat("_Glossiness", 0.02f);
        var mesh = TerrainMesh();
        terrain.Made.Add(mesh);
        var go = new GameObject("terrain");
        go.transform.SetParent(root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = ground;
        var a = Foot(-100f, -100f);
        var b = Foot(PlaneWidth + 100f, PlaneHeight + 100f);
        Box(root, "sea", new Vector3((a.x + b.x) / 2f, -0.08f, (a.z + b.z) / 2f), new Vector3(b.x - a.x, 0.1f, Mathf.Abs(a.z - b.z)), Flat(share, AreaColors.Sea));

        var layout = _layout;
        var random = new System.Random(layout.DecorSeed);
        var tree = Lit(share, MapColors.Tree);
        foreach (var forest in layout.Forests)
            for (var i = 0; i < 26; i++)
            {
                var p = new Vector2(forest.xMin + (float)random.NextDouble() * forest.width, forest.yMin + (float)random.NextDouble() * forest.height);
                if (Taken(occupied, p)) continue;
                if (TopCut(p, 10f)) continue;
                Cone(terrain, root, "tree", p, 3.5f, 10f, tree);
                // 木の上に家を建てない（屋根に木が重なって見えた・検収 20261204）
                Claim(occupied, p, 5f, 5f);
            }
        for (var i = 0; i < 60; i++)
        {
            var p = new Vector2((float)random.NextDouble() * PlaneWidth, 20f + (float)random.NextDouble() * (PlaneHeight - 40f));
            if (layout.Hills(p.x) <= 0f) continue;
            if (Taken(occupied, p) || layout.Ground(p.x, p.y) >= 30f) continue;
            if (TopCut(p, 8f)) continue;
            Cone(terrain, root, "tree", p, 3f, 8f, tree);
            Claim(occupied, p, 4f, 4f);
        }
        // 家とビルは木と別の流れ（州の人口で家の数が変わっても木は動かない）
        random = new System.Random(layout.HouseSeed);
        var house = Lit(share, MapColors.House);
        // 屋根は 56 画素の区画ごとに近い色へ寄せ、3 割は隣の色にずらす。家の大きさも散らす（同じ大きさ・同じ色の小屋根の反復が集合体恐怖症のように見えた・人の答え 20261204-9e354145。似た小粒の高コントラストな反復が不快さを強める: Cole & Wilkins 2013、Le et al. 2015）
        var roofs = new Material[MapColors.RoofTones.Length];
        for (var i = 0; i < roofs.Length; i++) roofs[i] = Lit(share, MapColors.RoofTones[i]);
        // 建物の模型（Resources/AreaKenney・公開リポジトリには含めない・ASSETS.md）が無いときの代わりの箱と切妻
        _fallbackHouse = house;
        _fallbackRoof = roofs[0];
        Material RoofAt(Vector2 p)
        {
            var cell = ((int)(p.x / 56f) * 73856093 ^ (int)(p.y / 56f) * 19349663 ^ layout.HouseSeed) & 0x7fffffff;
            return roofs[(cell + (random.NextDouble() < 0.3 ? 1 : 0)) % roofs.Length];
        }
        // 区画ごとの値（0〜1）: 屋根の色と、庭・空き地で家並みを抜く区画に使う
        float Cell(Vector2 p, float size) => (((int)(p.x / size) * 73856093 ^ (int)(p.y / size) * 19349663 ^ layout.HouseSeed) & 0xffff) / 65536f;
        // 建物は Kenney の City Kit（CC0・Resources/AreaKenney）の模型。箱と板では本物の建物に見えなかった（人の答え 20261204-97fb2729 の後の発話）
        var suburb = Models(share, "suburban", "building-type-");
        // 街区と中層は背の割に細い模型を除く（立てた板に見えた・Sol の検収 20261204）
        // 街の建物は Kenney の商業ビルに、Quaternius の Ultimate Textured Building Pack（CC0）の 26 棟を落ち着いた 6 色の質感で、Kenney の Modular Buildings の家並みを混ぜる（型が少なく同じ建物が並んで見えた・人の発話「他にも素材ないかね」）
        var shops = Array.FindAll(Concat(Models(share, "commercial", "building-"), Palettes(share, Models(share, "quaternius", ""), "Light", "Light2", "Grey", "Dark", "Red", "Blue", "Yellow", "DarkBlue", "Green"), Models(share, "modular", "building-sample-house-")), m => m.Box.size.y <= 1.8f * Mathf.Max(m.Box.size.x, m.Box.size.z));
        var towersKit = Concat(Models(share, "commercial", "building-skyscraper-"), Models(share, "modular", "building-sample-tower-"));
        void Home(Vector2 p) => PutHouse(suburb, p, 5.5f + (float)random.NextDouble() * 2.5f, (float)random.Next(4) * 90f, random);
        // 大都市の芯（街区の内側と駅の回り）は中層の街。家並みは声の「住宅地」の一角だけ先に置き、ほかは街区の建物と通りに面した列で埋める
        var metro = layout.Type == AreaLayout.Kind.Metro;
        bool Inner(Vector2 p) => metro && (layout.UrbanRadius(p.x, p.y) < 0.8f || Vector2.Distance(p, layout.Station) < 110f);
        foreach (var area in layout.HouseAreas)
            for (var y = area.yMin + 4f; y < area.yMax; y += 10f)
                for (var x = area.xMin + 4f; x < area.xMax; x += 10f)
                {
                    var p = new Vector2(x + (float)random.NextDouble() * 3f, y + (float)random.NextDouble() * 3f);
                    if (Taken(occupied, p) || layout.MallArea.Contains(p) || TopCut(p, 6f) || (Inner(p) && !layout.Homes.Contains(p))) continue;
                    // 急な斜面には建てない（箱の足が斜面に埋まって細くつぶれて見えた・検収 20261204）
                    if (Steep(p)) continue;
                    Home(p);
                    Claim(occupied, p, 7f, 6f);
                }
        var building = Lit(share, MapColors.Building);
        _fallbackBox = building;
        // ビルも区画ごとに近い灰を寄せる（同じ灰の箱が連なり 1 つの塊に見えた・Sol の検収 20261204）
        var buildings = new Material[MapColors.BuildingTones.Length];
        for (var i = 0; i < buildings.Length; i++) buildings[i] = Lit(share, MapColors.BuildingTones[i]);
        Material BuildingAt(Vector2 p) => buildings[(int)(Cell(p, 40f) * buildings.Length) % buildings.Length];
        var glass = Lit(share, MapColors.BuildingGlass);
        // 大都市ほど高く密に（区分の倍率と間隔）、人口の多い州ほど高い（家の多さ 0〜2）
        // モールの際のビルは箱に隠れて細い切れ端に見えた（検収 20261204）。奥は箱の高さの分まで避ける
        var nearMall = Rect.MinMaxRect(layout.MallArea.xMin - 8f, layout.MallArea.yMin - 14f, layout.MallArea.xMax + 8f, layout.MallArea.yMax + 6f);
        var tall = layout.BuildingTall * (0.8f + 0.1f * layout.HouseLevel);
        var step = layout.BuildingStep;
        // 大都市のビル街は箱を大きく（空撮で芯は大きな建物が詰まる・Sol の検収 20261204）
        var foot = metro ? new Vector2(11f, 9f) : new Vector2(9f, 8f);
        void Downtown(Rect area, float scale)
        {
            for (var y = area.yMin + 6f; y < area.yMax; y += step)
                for (var x = area.xMin + 6f; x < area.xMax; x += step)
                {
                    var p = new Vector2(x + (float)random.NextDouble() * 3f, y + (float)random.NextDouble() * 3f);
                    if (Taken(occupied, p) || nearMall.Contains(p)) continue;
                    // 一番高いのは駅前の数街区で、離れるほど低い（高いビルが中央を挟んで帯に続き、都心の位置が分からなかった・Sol の検収 20261204）
                    var near = Mathf.Clamp01(1f - Vector2.Distance(p, layout.Station) / 140f);
                    // 奥（上）の線を隠す高さなら低くし、8 に足りなければ建てない（道・線路・経路の丸がビルの陰で途切れて見えた・検収 20261204）
                    var h = Mathf.Min((10f + (float)random.NextDouble() * 12f + near * near * 30f) * tall * scale, Clearance(lines, p));
                    if (h < 8f) continue;
                    if (TopCut(p, h)) continue;
                    // 高層は低い台座に一回り細い塔を載せる（箱だけでは中層と高層の見分けがつかなかった・Sol の検収 20261204）
                    PutKit(h > 18f && towersKit.Length > 0 ? towersKit : shops, random, p, foot.x, foot.y, h, (float)random.Next(4) * 90f);
                    Claim(occupied, p, foot.x + 1f, foot.y + 1f);
                }
        }
        Downtown(layout.BuildingArea, 1f);
        // 副都心は主都心より一回り低く（Sol の検収 20261204）
        foreach (var sub in layout.SubCenters) Downtown(sub, 0.75f);
        // 街の広がり: 街区の外へも区分の届く所まで家を薄めながら置く。大都市の芯の近くと駅の回りは中層のビル（空撮で高層の塊の間を中層の街が埋める・調べ 20261203-ac719603）。
        // 先に街路の両側へ道に面して並べ、残りを格子で埋める（格子だけだと道から離れた家が点々と並び、街区が面でつながって見えなかった・Sol の検収 20261204）
        int houses = 0, mids = 0;
        bool Free(Vector2 p, float chance, float boost)
        {
            if (chance >= Mathf.Min(1f, layout.Urban(p.x, p.y) * boost) * (0.85f + 0.075f * layout.HouseLevel)) return false;
            if (Busy(occupied, p, 0.5f, 0.5f) || nearMall.Contains(p) || layout.BuildingArea.Contains(p) || Within(layout.SubCenters, p) || Within(layout.Forests, p)) return false;
            return layout.SeaDepth(p.x, p.y) <= -16f && p.y <= PlaneHeight - 6f && !Steep(p);
        }
        bool Place(Vector2 p, float chance, float rise, float boost)
        {
            if (!Free(p, chance, boost)) return false;
            // 奥の線を隠すほど高くできない所は家にする（空けると芯のほうが郊外よりまばらに見えた・Sol の検収 20261204）
            var inner = Inner(p);
            var h = inner ? Mathf.Min((10f + rise * 12f) * tall, Clearance(lines, p)) : 0f;
            if (h >= 6f && !TopCut(p, h))
            {
                // 芯の中層は通りに面して大きな箱を連ねる（小さな屋根が都心まで続き、広い住宅地に見えた・Sol の検収 20261204）
                var mw = 8f + (float)random.NextDouble() * 4f;
                var md = 6f + (float)random.NextDouble() * 3f;
                PutKit(shops, random, p, mw, md, h, 0f);
                Claim(occupied, p, mw + 0.5f, md + 0.5f);
                mids++;
                return true;
            }
            if (TopCut(p, 6f)) return false;
            Home(p);
            Claim(occupied, p, 7f, 6f);
            houses++;
            return true;
        }
        // 大都市の芯は街区ごとに 1〜2 棟の大きな建物（通りに面した小さな箱の列は柵のように見え、奥行きが出なかった・Sol の検収 20261204）
        var yaw = Mathf.Atan2(Mathf.Sin(layout.BlockAngle) / Sin, Mathf.Cos(layout.BlockAngle)) * Mathf.Rad2Deg;
        var axis = new Vector2(Mathf.Cos(layout.BlockAngle), Mathf.Sin(layout.BlockAngle));
        var across = new Vector2(-axis.y, axis.x);
        var masses = 0;
        bool Open(Vector2 c, float hu, float hn)
        {
            for (var a = -1f; a <= 1f; a += 0.5f)
                for (var b = -1f; b <= 1f; b += 1f)
                {
                    var q = c + axis * (a * hu) + across * (b * hn);
                    var x = (int)q.x;
                    var y = (int)q.y;
                    if (x < 0 || y < 0 || x >= (int)PlaneWidth || y >= (int)PlaneHeight || occupied[y * (int)PlaneWidth + x]) return false;
                    if (nearMall.Contains(q) || layout.BuildingArea.Contains(q) || Within(layout.SubCenters, q) || Within(layout.Forests, q) || layout.SeaDepth(q.x, q.y) > -12f) return false;
                }
            return true;
        }
        foreach (var block in layout.Blocks)
        {
            var center = new Vector2(block.x, block.y);
            var pick = (float)random.NextDouble();
            var rise = (float)random.NextDouble();
            var rise2 = (float)random.NextDouble();
            if (!Inner(center) || Steep(center)) continue;
            // 1 棟か、長い向きに 2 棟（街区ごとに形と高さを変える）
            var parts = pick < 0.45f ? new[] { (0f, 1f) } : new[] { (-0.52f, 0.46f), (0.52f, 0.46f) };
            var deep = pick < 0.2f ? 0.7f : 1f;
            for (var i = 0; i < parts.Length; i++)
            {
                var hu = block.z * parts[i].Item2;
                var hn = block.w * deep;
                var c = center + axis * (block.z * parts[i].Item1);
                // 線路・経路の脇や斜めの横の街路に掛かるときは一回り小さくして建てる
                if (!Open(c, hu, hn))
                {
                    hu *= 0.65f;
                    hn *= 0.75f;
                    if (!Open(c, hu, hn)) continue;
                }
                var h = Mathf.Min((10f + (i == 0 ? rise : rise2) * 16f) * tall, Clearance(lines, c));
                if (h < 6f || TopCut(c - across * hn, h)) continue;
                // 街区の長い向きに模型を比のまま 1〜3 棟並べる（1 棟に引き伸ばすと板に見えた・Sol の検収 20261204）
                var pieces = Mathf.Clamp(Mathf.RoundToInt(hu * 2f / 14f), 1, 3);
                for (var j = 0; j < pieces; j++)
                    PutKit(shops, random, c + axis * (hu * 2f * ((j + 0.5f) / pieces - 0.5f)), hu * 2f / pieces - 1f, hn * 2f, h, yaw);
                Claim(occupied, c, (hu + hn * Mathf.Abs(axis.y)) * 2f, (hn + hu * Mathf.Abs(axis.y)) * 2f);
                masses++;
            }
        }
        foreach (var street in layout.Streets)
        {
            var along = street[1] - street[0];
            var length = along.magnitude;
            if (length < 12f) continue;
            along /= length;
            var side = new Vector2(-along.y, along.x);
            var mid = Inner((street[0] + street[1]) / 2f);
            // 芯の外は通りに沿って 1〜5 軒を 1 棟の長屋にまとめる（小屋根が 1 軒ずつ粒に立って並んだ・Sol の検収 20261204。地図の簡略化は道で区切った建物群を 1 つにまとめる: Esri Map Generalization）
            var yawRow = Mathf.Atan2(along.y / Sin, along.x) * Mathf.Rad2Deg;
            var fa = Mathf.Sqrt(along.x * along.x + along.y * along.y / (Sin * Sin));
            var fc = Mathf.Sqrt(along.y * along.y + along.x * along.x / (Sin * Sin));
            foreach (var k in new[] { -7.5f, 7.5f })
            {
                var run = new List<Vector2>();
                var want = 1 + random.Next(5);
                var gap = false;
                void Flush()
                {
                    if (run.Count > 0)
                    {
                        var c = (run[0] + run[run.Count - 1]) / 2f;
                        var len = Vector2.Distance(run[0], run[run.Count - 1]) + 5.5f + (float)random.NextDouble() * 1.5f;
                        var deep = 4.5f + (float)random.NextDouble() * 1.5f;
                        // 長屋の並びは通りに面して隙間なく模型を並べる（1 棟に引き伸ばすと模型の形が崩れる）
                        foreach (var q in run) PutHouse(suburb, q, 7.6f + (float)random.NextDouble() * 1.2f, yawRow + (k > 0f ? 180f : 0f), random);
                        foreach (var q in run) Claim(occupied, q, 7f, 6f);
                        houses += run.Count;
                    }
                    run.Clear();
                    want = 1 + random.Next(5);
                    // 長屋の後に 2 割で 1 区画あける（似た長さの棟が縞に続いた・Sol の検収 20261204）
                    gap = random.NextDouble() < 0.2;
                }
                for (var t = 5f; t < length - 4f; t += mid ? 11f : 9f)
                {
                    var p = street[0] + along * t + side * k;
                    var chance = (float)random.NextDouble();
                    var rise = (float)random.NextDouble();
                    if (Inner(p))
                    {
                        Flush();
                        Place(p, chance, rise, 1.25f);
                        continue;
                    }
                    if (gap)
                    {
                        gap = false;
                        continue;
                    }
                    if (Free(p, chance, 1.25f) && !TopCut(p, 6f))
                    {
                        run.Add(p);
                        if (run.Count >= want) Flush();
                    }
                    else Flush();
                }
                Flush();
            }
        }
        // 残りの格子は街路の近くだけ（道から離れた所に家が等間隔に点々と並んで見えた・Sol の検収 20261204）
        var nearStreet = new bool[occupied.Length];
        foreach (var street in layout.Streets) Reserve(nearStreet, street, 34f);
        for (var y = 8f; y < PlaneHeight - 4f; y += 10f)
            for (var x = 8f; x < PlaneWidth - 4f; x += 10f)
                // 芯の外は 48 画素の区画の 2 割を数軒分まとめて庭・広場として抜く（小さな四角が等しく詰まって見え、1 軒ずつの抜けでは切れなかった・Sol の検収 20261204）
                if ((nearStreet[(int)y * (int)PlaneWidth + (int)x] || layout.Type == AreaLayout.Kind.Valley) && (Inner(new Vector2(x, y)) || Cell(new Vector2(x, y), 48f) >= 0.2f))
                    Place(new Vector2(x + (float)random.NextDouble() * 4f, y + (float)random.NextDouble() * 4f), (float)random.NextDouble(), (float)random.NextDouble(), 1f);
        // 屋根の割合: 平地（山地と海を除く）の面積に対する箱の足元の面積の和を、街区の楕円からの遠さの帯（0.8 まで・1 まで・外）ごとに
        var flat = new float[3];
        for (var y = 2f; y < PlaneHeight; y += 4f)
            for (var x = 2f; x < PlaneWidth; x += 4f)
                if (layout.SeaDepth(x, y) < 0f && layout.Hills(x) < 0.3f) flat[Band(layout.UrbanRadius(x, y))] += 16f;
        LastCity = L.F("家 {0}・中層 {1}・街区の棟 {2}・屋根の割合 芯 {3}%・縁 {4}%・外 {5}%・上の端で切れる箱 {6}・建物の型 {7}・高層の型 {8}・家の型 {9}", houses, mids, masses, Mathf.RoundToInt(Roofs[0] * 100f / Mathf.Max(1f, flat[0])), Mathf.RoundToInt(Roofs[1] * 100f / Mathf.Max(1f, flat[1])), Mathf.RoundToInt(Roofs[2] * 100f / Mathf.Max(1f, flat[2])), CutBoxes, shops.Length, towersKit.Length, suburb.Length);
        Roofs[0] = Roofs[1] = Roofs[2] = 0f;
        CutBoxes = 0;
        FlushStacks(terrain, root);
        // モール（奥行きは外形の 0.72 倍＝旧の絵のモールの外形 55 に箱の奥行き 40 の比。手前に駐車場の余白が残る）
        var mall = layout.MallArea;
        var depth = mall.height * 0.72f;
        Block(root, "mall", new Vector2(mall.center.x, mall.yMax - depth / 2f - 2f), mall.width, depth, 16f, Lit(share, AreaColors.Mall));
        Block(root, "mall-roof", new Vector2(mall.center.x, mall.yMax - depth / 2f - 2f), mall.width - 8f, depth - 8f, 2f, Lit(share, AreaColors.MallRoof), 16f);
        var tower = Lit(share, AreaColors.Tower);
        var panel = Lit(share, MapColors.House);
        foreach (var at in layout.Towers) Tower(root, at, tower, panel);
        // 駅舎: 幹線の駅は大きく、網の駅（RailStops）は小さく（人の答え 20261205-52e118d6）。幹線の終わりにも駅舎（線路が途中で切れたように見えた・検収 20261204）
        var stationBody = Lit(share, AreaColors.Mall);
        // 駅の屋根は赤茶（モールと同じ灰の屋根では街の建物と見分けられなかった・Sol の検収 20261205）
        var stationRoof = Lit(share, MapColors.RoofTones[0]);
        var rail = layout.RailEast;
        // 山間は街外れの駅 1 つだけ（線路の終わりの駅舎が街の中の 2 つ目の駅に見えた・Sol の検収 20261205）
        // 島（鉄道なし）は駅舎の代わりに港の桟橋と待合所
        if (layout.NoRail)
        {
            // 桟橋は岸から海へ突き出す（岸の上だけでは道が途切れたように見えた・Sol の検収 20261205）
            var seaward = layout.Station + (layout.Station - new Vector2(layout.CityFocusX, layout.Station.y)).normalized * 16f;
            // 桟橋は道の縁の濃い色にし、脇に定期船（道路と同じ色で道が途切れたように見えた・Sol の検収 20261205）
            Block(root, "station", seaward, 30f, 5f, 1.2f, Lit(share, AreaColors.RoadEdge));
            Block(root, "mall", seaward + new Vector2(0f, 8f), 20f, 6f, 3f, Lit(share, AreaColors.Road));
            Block(root, "station-roof", layout.Station + new Vector2(-14f, 0f), 12f, 8f, 4f, stationRoof, 4f);
        }
        else foreach (var at in layout.Type == AreaLayout.Kind.Valley ? new[] { layout.Station } : new[] { layout.Station, rail[rail.Length - 1] })
        {
            // 山間の終着駅は一回り大きく（街外れの灰色の箱が駅と読めなかった・Sol の検収 20261205）
            var big = layout.Type == AreaLayout.Kind.Valley ? 1.5f : 1f;
            var hall = Beside(layout, at, 6f * big);
            Block(root, "station", hall, 16f * big, 8f * big, 6f, stationBody);
            Block(root, "station-roof", hall, 17f * big, 9f * big, 1.5f, stationRoof, 6f);
        }
        // 臨海線の先の港の岸壁（地方中核・線路の先に港が無く港に着く線と読めなかった・Sol の検収 20261205）
        if (layout.Place == AreaLayout.Market.Port && layout.RailLines.Length > 0)
        {
            var freight = layout.RailLines[layout.RailLines.Length - 1];
            var quay = freight[freight.Length - 1];
            if (layout.SeaDepth(quay.x, quay.y) > -40f)
            {
                Block(root, "station", quay, 34f, 12f, 1.5f, Lit(share, AreaColors.Road));
                Block(root, "mall", quay + new Vector2(-10f, -12f), 22f, 10f, 7f, stationBody);
            }
        }
        // 乗換駅: 2 本以上の線が交わる・接する所は網の駅より一回り大きく（環状線の乗換駅が分からなかった・Sol の検収 20261205 v6e）
        var transfers = Transfers(layout);
        foreach (var at in transfers)
        {
            if (Vector2.Distance(at, layout.Station) < 30f || NearRoute(layout, at)) continue;
            Block(root, "station", at, 15f, 8f, 5f, stationBody);
            Block(root, "station-roof", at, 16f, 9f, 1.4f, stationRoof, 5f);
            // 屋根の上に白い帯（同じ屋根の色では大きさだけで普通の駅と見分けにくかった・Sol の検収 20261205 v12）
            Block(root, "station-roof", at, 16f, 3f, 1f, Lit(share, AreaColors.Road), 6.4f);
        }
        foreach (var at in layout.RailStops)
        {
            if (Vector2.Distance(at, layout.Station) < 12f || Vector2.Distance(at, rail[rail.Length - 1]) < 12f) continue;
            if (transfers.Exists(t => Vector2.Distance(t, at) < 28f)) continue;
            // 地下の経路の上には駅舎を置かない（赤い破線を追いにくかった・Sol の検収 20261205）
            if (NearRoute(layout, at)) continue;
            Block(root, "station", at, 11f, 6f, 4f, stationBody);
            Block(root, "station-roof", at, 12f, 7f, 1.2f, stationRoof, 4f);
        }

        var sun = new GameObject("Sun").AddComponent<Light>();
        sun.transform.SetParent(root, false);
        sun.type = LightType.Directional; sun.color = MeetingRoomBuilder.Hex(MapColors.Sun); sun.intensity = 0.65f; sun.shadows = LightShadows.Soft;
        sun.transform.rotation = Quaternion.LookRotation(new Vector3(0.6f, -0.65f, 0.45f));
        var fill = new GameObject("Fill").AddComponent<Light>();
        fill.transform.SetParent(root, false);
        fill.type = LightType.Directional; fill.color = MeetingRoomBuilder.Hex(MapColors.FillLight); fill.intensity = 0.15f; fill.shadows = LightShadows.None;
        fill.transform.rotation = Quaternion.LookRotation(new Vector3(-0.5f, -0.6f, -0.4f));

        var cam = new GameObject("Cam").AddComponent<Camera>();
        cam.transform.SetParent(root, false);
        cam.enabled = false;
        cam.orthographic = true;
        cam.clearFlags = CameraClearFlags.SolidColor;
        cam.backgroundColor = MeetingRoomBuilder.Hex(AreaColors.Sea);
        cam.orthographicSize = PlaneHeight / 2f * Unit;
        cam.aspect = PlaneWidth / PlaneHeight;
        cam.nearClipPlane = 0.1f; cam.farClipPlane = 400f;
        var rotation = Quaternion.Euler(Pitch, 0f, 0f);
        cam.transform.localRotation = rotation;
        var up = rotation * Vector3.up;
        cam.transform.localPosition = new Vector3(PlaneWidth / 2f * Unit, 0f, 0f) + up * (-PlaneHeight / 2f * Unit) - rotation * Vector3.forward * 150f;
        terrain.Camera = cam;
    }

    // 地図の絵の画素 (px, py) の高さ 0 の点（カメラでは絵と同じ画素に写る）
    static Vector3 Foot(float px, float py) => new Vector3(px * Unit, 0f, -py * Unit / Sin);

    // 地表の点（起伏の高さを足す）
    static Vector3 Surface(float px, float py) => Foot(px, py) + Vector3.up * (_layout.Ground(px, py) * Unit);

    static Mesh TerrainMesh()
    {
        // 絵の外まで Margin 画素ずつ広げる（端の切り口が見えた）
        const int Margin = 24;
        var nx = ((int)PlaneWidth + Margin * 2) / Step + 1;
        var ny = ((int)PlaneHeight + Margin * 2) / Step + 1;
        var vertices = new Vector3[nx * ny];
        var uv = new Vector2[nx * ny];
        for (var j = 0; j < ny; j++)
            for (var i = 0; i < nx; i++)
            {
                var px = i * Step - Margin;
                var py = j * Step - Margin;
                vertices[j * nx + i] = Surface(px, py);
                uv[j * nx + i] = new Vector2(px / PlaneWidth, 1f - py / PlaneHeight);
            }
        var triangles = new int[(nx - 1) * (ny - 1) * 6];
        var t = 0;
        for (var j = 0; j + 1 < ny; j++)
            for (var i = 0; i + 1 < nx; i++)
            {
                int a = j * nx + i, b = a + 1, c = a + nx, d = c + 1;
                // 地図の y は奥（-z）へ写すので、上から見て時計回りになる並び
                triangles[t++] = a; triangles[t++] = b; triangles[t++] = c;
                triangles[t++] = b; triangles[t++] = d; triangles[t++] = c;
            }
        var mesh = new Mesh { name = "terrain", indexFormat = UnityEngine.Rendering.IndexFormat.UInt32 };
        mesh.vertices = vertices;
        mesh.uv = uv;
        mesh.triangles = triangles;
        mesh.RecalculateNormals();
        return mesh;
    }

    // 地表の絵（928×344）。occupied は道・川・線路の画素（家やビルを置かない所）
    // 塗り・混雑・線・転送のミリ秒（検査の記録用）
    public static double[] LastPaintSteps { get; private set; }
    // 塗りと線だけ（テクスチャの転送は前の描画との GPU の待ちで 3〜280ms ぶれるので除く）
    public static double LastPaintCpuMs { get; private set; }

    static Texture2D Paint(bool[] occupied)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var layout = _layout;
        var w = (int)PlaneWidth;
        var h = (int)PlaneHeight;
        var px = new Color32[w * h];
        Color32 C(string hex) => MeetingRoomBuilder.Hex(hex);
        var ground = C(AreaColors.Ground);
        var hill = C(AreaColors.Hill);
        var rock = C(AreaColors.Rock);
        var signal = new Color32[AreaColors.Signal.Length];
        for (var i = 0; i < signal.Length; i++) signal[i] = C(AreaColors.Signal[i]);
        var sea = C(AreaColors.Sea);
        // 塗りは 32 万画素あるので、列ごとの山地の強さ・行ごとの岸・4 画素おきの高さを先に出して読む（毎画素で起伏を出すと Editor で 0.5〜1 秒かかった）
        var hills = new float[w];
        for (var x = 0; x < w; x++) hills[x] = layout.Hills(x);
        const int Cell = 4;
        int gw = w / Cell + 2, gh = h / Cell + 2;
        var grid = new float[gw * gh];
        for (var gy = 0; gy < gh; gy++)
            for (var gx = 0; gx < gw; gx++) grid[gy * gw + gx] = layout.Ground(gx * Cell, gy * Cell);
        var towers = layout.Towers;
        var reach2 = layout.TowerReach * layout.TowerReach;
        var sc = layout.StrongCenter;
        var sr = layout.StrongRadius;
        for (var y = 0; y < h; y++)
        {
            int gy = y / Cell;
            var fy = (y - gy * Cell) / (float)Cell;
            for (var x = 0; x < w; x++)
            {
                if (layout.IsSea(x, y))
                {
                    px[(h - 1 - y) * w + x] = sea;
                    continue;
                }
                var c = Color32.Lerp(ground, hill, hills[x]);
                int gx = x / Cell;
                var fx = (x - gx * Cell) / (float)Cell;
                var top = Mathf.Lerp(grid[gy * gw + gx], grid[gy * gw + gx + 1], fx);
                var bottom = Mathf.Lerp(grid[(gy + 1) * gw + gx], grid[(gy + 1) * gw + gx + 1], fx);
                var height = Mathf.Lerp(top, bottom, fy);
                if (height > 28f) c = Color32.Lerp(c, rock, Mathf.Clamp01((height - 28f) / 18f));
                // 電波: 一番近い基地局からの近さで 3 段（遠い順に淡・中・濃）
                var near = float.MaxValue;
                for (var i = 0; i < towers.Length; i++)
                {
                    float dx = x - towers[i].x, dy = y - towers[i].y;
                    var d = dx * dx + dy * dy * 2.2f;
                    if (d < near) near = d;
                }
                if (near < reach2)
                {
                    var reach = 1f - Mathf.Sqrt(near) / layout.TowerReach;
                    c = signal[reach > 0.55f ? 2 : reach > 0.3f ? 1 : 0];
                }
                float ex = (x - sc.x) / sr.x, ey = (y - sc.y) / sr.y;
                var e = ex * ex + ey * ey;
                if (e < 1f) c = Color32.Lerp(c, signal[3], Mathf.Clamp01((1f - e) * 2f));
                px[(h - 1 - y) * w + x] = c;
            }
        }
        // 田畑: 区画ごとに向きの違う縞（電波の色の上にも透かして見せる）。家や木を置かない
        var fieldA = C(AreaColors.Field);
        var fieldB = C(AreaColors.FieldDark);
        for (var f = 0; f < layout.Fields.Length; f++)
        {
            var r = layout.Fields[f];
            for (var y = Mathf.Max(0, (int)r.yMin); y <= Mathf.Min(h - 1, (int)r.yMax); y++)
                for (var x = Mathf.Max(0, (int)r.xMin); x <= Mathf.Min(w - 1, (int)r.xMax); x++)
                {
                    if (layout.SeaDepth(x, y) > -4f) continue;
                    var rim = x == (int)r.xMin || x == (int)r.xMax || y == (int)r.yMin || y == (int)r.yMax;
                    var band = ((f % 2 == 0 ? x : y) / 4) % 2 == 0;
                    var at = (h - 1 - y) * w + x;
                    px[at] = Color32.Lerp(px[at], rim || band ? fieldB : fieldA, rim ? 0.7f : 0.55f);
                    occupied[y * w + x] = true;
                }
        }
        var tMain = watch.Elapsed.TotalMilliseconds;
        var congestion = C(AreaColors.Congestion);
        var box = Bounds(layout.CongestionArea);
        for (var y = Mathf.Max(0, (int)box.yMin); y <= Mathf.Min(h - 1, (int)box.yMax); y++)
            for (var x = Mathf.Max(0, (int)box.xMin); x <= Mathf.Min(w - 1, (int)box.xMax); x++)
                if ((x + y) % 8 < 2 && Inside(new Vector2(x, y), layout.CongestionArea))
                    px[(h - 1 - y) * w + x] = Color32.Lerp(px[(h - 1 - y) * w + x], congestion, 0.55f);
        var tCong = watch.Elapsed.TotalMilliseconds;
        var river = C(AreaColors.River);
        Line(px, occupied, layout.RiverUpper, 4f, river, true);
        Line(px, occupied, layout.RiverLower, 6f, river, true);
        var street = C(AreaColors.Street);
        foreach (var s in layout.Streets) Line(px, occupied, s, 2f, street, true);
        var edge = C(AreaColors.RoadEdge);
        var road = C(AreaColors.Road);
        Line(px, occupied, layout.Highway, 7f, edge, true);
        Line(px, occupied, layout.Highway, 5f, road, true);
        Line(px, occupied, layout.CoastRoad, 5f, edge, true);
        Line(px, occupied, layout.CoastRoad, 3f, road, true);
        var rail = C(AreaColors.Rail);
        // 線路が川を渡る所に橋の床（線路が水面を直に横切って見えた・検収 20261204）
        // 鉄道の無い島（辺境）は RailWest が一周道路なので道として描く
        if (layout.NoRail)
        {
            Line(px, occupied, layout.RailWest, 5f, edge, true);
            Line(px, occupied, layout.RailWest, 3f, road, true);
        }
        else
        {
            Bridges(px, layout.RailWest, layout);
            Bridges(px, layout.RailEast, layout);
            // 地方都市の幹線は一段太く（支線との差が 2.5 と 1.8 では見分けにくかった・Sol の検収 20261205 v6e）
            var mainWidth = layout.Type == AreaLayout.Kind.Town ? 3.4f : 2.5f;
            Line(px, occupied, layout.RailWest, mainWidth, rail, true);
            Line(px, occupied, layout.RailEast, mainWidth, rail, true);
            Ties(px, layout.RailWest, rail);
            Ties(px, layout.RailEast, rail);
        }
        // 幹線のほかの線（大都市の網・地方都市の支線）。地方都市の支線（私鉄・第三セクター）は一段細く
        var branchWidth = layout.Type == AreaLayout.Kind.Town ? 1.6f : 2.5f;
        foreach (var line in layout.RailLines)
        {
            Bridges(px, line, layout);
            Line(px, occupied, line, branchWidth, rail, true);
            Ties(px, line, rail);
        }
        // 地下鉄（都心）は中空の線（破線では赤い破線の地下圏外と紛れた・Sol の検収 20261205）
        foreach (var line in layout.Subways)
        {
            Line(px, occupied, line, 4f, rail, false);
            Line(px, occupied, line, 1.8f, road, false);
        }
        // 高速鉄道は地形図の JR の描き方（太い線に白い破線）。帯は道路に、枕木の線は在来線と同じに見えた（Sol の検収 20261205）
        if (layout.Shinkansen.Length >= 2)
        {
            Bridges(px, layout.Shinkansen, layout);
            Line(px, occupied, layout.Shinkansen, 4.5f, rail, true);
            Dashed(px, layout.Shinkansen, 2f, C(AreaColors.Road));
        }
        var route = C(AreaColors.Route);
        Dashed(px, layout.RouteWest, 3f, route);
        // 峠の地下の区間も両端に丸（凡例の「丸は経路の点」と同じ形にする・丸の無い破線が地下か迷われた・検収 20261204）
        if (layout.RouteWest.Length >= 2)
        {
            Ring(px, layout.RouteWest[0], 6f, 2.5f, route);
            Ring(px, layout.RouteWest[layout.RouteWest.Length - 1], 6f, 2.5f, route);
        }
        // 破線の下に舗装の色の縁を敷く（線路・混雑の斜線・屋根の上で赤い破線を追えなかった・Sol の検収 20261204）
        // 駅の所の経路の点は、線路の脇へ寄せた駅舎と反対側へずらす（駅舎が経路の丸を覆った・Sol の検収 20261205 v17）
        var drawn = (Vector2[])layout.RoutePoints.Clone();
        if (!layout.NoRail)
        {
            var away = Beside(layout, layout.Station, 6f * (layout.Type == AreaLayout.Kind.Valley ? 1.5f : 1f)) - layout.Station;
            if (away.sqrMagnitude > 0f)
                for (var i = 0; i < drawn.Length; i++)
                    if (Vector2.Distance(drawn[i], layout.Station) < 4f) drawn[i] = layout.Station - away.normalized * 7f;
        }
        Line(px, occupied, drawn, 10f, C(AreaColors.Road), false);
        Dashed(px, drawn, 4f, route);
        foreach (var p in drawn) Ring(px, p, 7f, 3f, route);
        // 線路の脇には家やビルを置かない（家が線路敷に建って見えた・検収 20261204）
        Reserve(occupied, layout.RailWest, 16f);
        Reserve(occupied, layout.RailEast, 16f);
        foreach (var line in layout.RailLines) Reserve(occupied, line, 14f);
        Reserve(occupied, layout.Shinkansen, 12f);
        // 経路の回りには家やビルを置かない（隠れて経路を追えなかった・Sol の検収 20261203）
        Reserve(occupied, layout.RouteWest, 12f);
        Reserve(occupied, layout.RoutePoints, 16f);
        var tLines = watch.Elapsed.TotalMilliseconds;
        var tex = new Texture2D(w, h, TextureFormat.RGBA32, true) { wrapMode = TextureWrapMode.Clamp, name = "area-ground" };
        tex.SetPixels32(px);
        tex.Apply(true, true);
        LastPaintCpuMs = tLines;
        LastPaintSteps = new[] { tMain, tCong - tMain, tLines - tCong, watch.Elapsed.TotalMilliseconds - tLines };
        return tex;
    }

    static void Line(Color32[] px, bool[] occupied, Vector2[] points, float width, Color32 color, bool mark)
    {
        for (var i = 0; i + 1 < points.Length; i++) Segment(px, occupied, points[i], points[i + 1], width, color, mark);
    }

    static void Segment(Color32[] px, bool[] occupied, Vector2 a, Vector2 b, float width, Color32 color, bool mark)
    {
        var w = (int)PlaneWidth;
        var h = (int)PlaneHeight;
        var r = width / 2f;
        var x0 = Mathf.Max(0, (int)(Mathf.Min(a.x, b.x) - r - 1));
        var x1 = Mathf.Min(w - 1, (int)(Mathf.Max(a.x, b.x) + r + 1));
        var y0 = Mathf.Max(0, (int)(Mathf.Min(a.y, b.y) - r - 1));
        var y1 = Mathf.Min(h - 1, (int)(Mathf.Max(a.y, b.y) + r + 1));
        var ab = b - a;
        var len2 = Mathf.Max(ab.sqrMagnitude, 1e-4f);
        // 斜めの線は行ごとに線の近くの x だけ見る（外接の箱を全部なめると、大都市の街路で塗りが 350ms を超えた）
        var steep = Mathf.Abs(ab.y) > 1f;
        var spread = steep ? (r + 1.5f) * Mathf.Sqrt(len2) / Mathf.Abs(ab.y) : 0f;
        for (var y = y0; y <= y1; y++)
        {
            int from = x0, to = x1;
            if (steep)
            {
                var at = a.x + (y - a.y) * ab.x / ab.y;
                from = Mathf.Max(x0, (int)(at - spread));
                to = Mathf.Min(x1, (int)(at + spread) + 1);
            }
            for (var x = from; x <= to; x++)
            {
                var p = new Vector2(x, y);
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / len2);
                var d = Vector2.Distance(p, a + ab * t);
                if (d > r) continue;
                var k = (h - 1 - y) * w + x;
                px[k] = Color32.Lerp(px[k], color, Mathf.Clamp01(r - d + 0.5f));
                if (mark && occupied != null) occupied[y * w + x] = true;
            }
        }
    }

    static void Bridges(Color32[] px, Vector2[] rail, AreaLayout layout)
    {
        var deck = MeetingRoomBuilder.Hex(AreaColors.RoadEdge);
        for (var i = 0; i + 1 < rail.Length; i++)
        {
            var len = Vector2.Distance(rail[i], rail[i + 1]);
            for (var d = 0f; d < len; d += 1f)
            {
                var p = Vector2.Lerp(rail[i], rail[i + 1], d / len);
                if (Near(p, layout.RiverUpper, 4f) || Near(p, layout.RiverLower, 5f))
                {
                    var n = new Vector2(-(rail[i + 1] - rail[i]).y, (rail[i + 1] - rail[i]).x).normalized * 5f;
                    Segment(px, null, p - n, p + n, 2.5f, deck, false);
                }
            }
        }
    }

    static bool Near(Vector2 p, Vector2[] line, float r)
    {
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var ab = line[i + 1] - line[i];
            var t = Mathf.Clamp01(Vector2.Dot(p - line[i], ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            if (Vector2.Distance(p, line[i] + ab * t) <= r) return true;
        }
        return false;
    }

    // 線路の枕木（12 画素おきの短い横棒）
    static void Ties(Color32[] px, Vector2[] points, Color32 color)
    {
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var n = new Vector2(-(b - a).y, (b - a).x).normalized * 3.5f;
            var steps = Mathf.Max(1, (int)(Vector2.Distance(a, b) / 6f));
            for (var s = 0; s < steps; s++)
            {
                var c = Vector2.Lerp(a, b, (s + 0.5f) / steps);
                Segment(px, null, c - n, c + n, 1f, color, false);
            }
        }
    }

    // 破線（8 画素描いて 5 画素あける）
    static void Dashed(Color32[] px, Vector2[] points, float width, Color32 color)
    {
        var phase = 0f;
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var len = Vector2.Distance(a, b);
            for (var d = 0f; d < len; d += 1f)
            {
                if ((phase + d) % 13f < 8f)
                {
                    var p = Vector2.Lerp(a, b, d / len);
                    Segment(px, null, p, p, width, color, false);
                }
            }
            phase += len;
        }
    }

    static void Ring(Color32[] px, Vector2 c, float radius, float width, Color32 color)
    {
        const int Sides = 24;
        for (var i = 0; i < Sides; i++)
        {
            var a0 = i * Mathf.PI * 2f / Sides;
            var a1 = (i + 1) * Mathf.PI * 2f / Sides;
            Segment(px, null, c + new Vector2(Mathf.Cos(a0), Mathf.Sin(a0)) * radius, c + new Vector2(Mathf.Cos(a1), Mathf.Sin(a1)) * radius, width, color, false);
        }
    }

    // 置けない所にする（描かない）
    // 地下の経路（街の経路と峠の区間）の破線と端の丸に駅舎を掛けない（峠の区間の端の丸に駅舎が掛かった・Sol の検収 20261205 v21）
    static bool NearRoute(AreaLayout layout, Vector2 at)
    {
        if (NearLine(layout.RoutePoints, at, 20f) || NearLine(layout.RouteWest, at, 20f)) return true;
        if (layout.RoutePoints.Any(q => Vector2.Distance(q, at) < 32f)) return true;
        return layout.RouteWest.Length >= 2 && (Vector2.Distance(layout.RouteWest[0], at) < 32f || Vector2.Distance(layout.RouteWest[layout.RouteWest.Length - 1], at) < 32f);
    }

    // 駅舎は線路の脇に建てる。地下の経路が駅を通るときは、経路から遠い側へ寄せる（駅舎が赤い破線を覆い経路が駅で途切れて見えた・Sol の検収 20261205 v15。駅舎は線路の片側に建つ: 側式・島式ホームの駅の配置）
    static Vector2 Beside(AreaLayout layout, Vector2 at, float gap)
    {
        if (!NearLine(layout.RoutePoints, at, 20f)) return at;
        var rail = layout.RailWest.Concat(layout.RailEast).ToArray();
        var near = 0;
        for (var i = 1; i < rail.Length; i++) if (Vector2.Distance(rail[i], at) < Vector2.Distance(rail[near], at)) near = i;
        var along = (rail[Mathf.Min(near + 1, rail.Length - 1)] - rail[Mathf.Max(near - 1, 0)]).normalized;
        var side = new Vector2(-along.y, along.x);
        var best = at;
        var far = -1f;
        // 経路が線路に沿うときは脇へ、線路を横切るときは線路に沿って寄せる（どちらでも経路から遠い方）
        foreach (var shift in new[] { side, -side, along, -along })
        {
            var p = at + shift * (gap + 6f);
            // 経路より下（画面の手前）の駅舎は高さの分だけ上へ伸びて経路に掛かるので避ける
            var d = Distance(layout.RoutePoints, p) - (shift.y > 0.3f ? 10f : 0f);
            if (d > far) { far = d; best = p; }
        }
        return best;
    }

    static float Distance(Vector2[] line, Vector2 p)
    {
        var best = float.MaxValue;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var ab = line[i + 1] - line[i];
            var t = Mathf.Clamp01(Vector2.Dot(p - line[i], ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            best = Mathf.Min(best, Vector2.Distance(p, line[i] + ab * t));
        }
        return best;
    }

    // 線どうしの交点と、線の端がほかの線に接する所（幹線は西と東を 1 本として数える）
    static List<Vector2> Transfers(AreaLayout layout)
    {
        var nets = new List<Vector2[]> { layout.RailWest.Concat(layout.RailEast.Skip(1)).ToArray() };
        nets.AddRange(layout.RailLines);
        nets.AddRange(layout.Subways);
        var found = new List<Vector2>();
        void Add(Vector2 p)
        {
            if (p.x < 8f || p.y < 8f || p.x > AreaLayout.Width - 8f || p.y > AreaLayout.Height - 8f) return;
            if (found.TrueForAll(q => Vector2.Distance(q, p) > 34f)) found.Add(p);
        }
        for (var i = 0; i < nets.Count; i++)
            for (var j = i + 1; j < nets.Count; j++)
            {
                for (var a = 0; a + 1 < nets[i].Length; a++)
                    for (var b = 0; b + 1 < nets[j].Length; b++)
                        if (Cross(nets[i][a], nets[i][a + 1], nets[j][b], nets[j][b + 1], out var p)) Add(p);
                foreach (var end in new[] { nets[j][0], nets[j][nets[j].Length - 1] }) if (NearLine(nets[i], end, 6f)) Add(end);
                foreach (var end in new[] { nets[i][0], nets[i][nets[i].Length - 1] }) if (NearLine(nets[j], end, 6f)) Add(end);
            }
        return found;
    }

    static bool Cross(Vector2 a, Vector2 b, Vector2 c, Vector2 d, out Vector2 p)
    {
        p = default;
        var r = b - a;
        var q = d - c;
        var den = r.x * q.y - r.y * q.x;
        if (Mathf.Abs(den) < 1e-5f) return false;
        var t = ((c.x - a.x) * q.y - (c.y - a.y) * q.x) / den;
        var u = ((c.x - a.x) * r.y - (c.y - a.y) * r.x) / den;
        if (t < 0f || t > 1f || u < 0f || u > 1f) return false;
        p = a + r * t;
        return true;
    }

    static bool NearLine(Vector2[] line, Vector2 p, float within)
    {
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var ab = line[i + 1] - line[i];
            var t = ab.sqrMagnitude > 0f ? Mathf.Clamp01(Vector2.Dot(p - line[i], ab) / ab.sqrMagnitude) : 0f;
            if (Vector2.Distance(p, line[i] + ab * t) < within) return true;
        }
        return false;
    }

    static void Reserve(bool[] occupied, Vector2[] points, float width)
    {
        var w = (int)PlaneWidth;
        for (var i = 0; i + 1 < points.Length; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var ab = b - a;
            var len2 = Mathf.Max(ab.sqrMagnitude, 1e-4f);
            var r = width / 2f;
            for (var y = Mathf.Max(0, (int)(Mathf.Min(a.y, b.y) - r)); y <= Mathf.Min((int)PlaneHeight - 1, (int)(Mathf.Max(a.y, b.y) + r)); y++)
                for (var x = Mathf.Max(0, (int)(Mathf.Min(a.x, b.x) - r)); x <= Mathf.Min(w - 1, (int)(Mathf.Max(a.x, b.x) + r)); x++)
                {
                    var q = new Vector2(x, y);
                    var t = Mathf.Clamp01(Vector2.Dot(q - a, ab) / len2);
                    if (Vector2.Distance(q, a + ab * t) <= r) occupied[y * w + x] = true;
                }
        }
    }

    // 置いた物の足元を置けない所にする（家とビルが重ならない）
    static void Claim(bool[] occupied, Vector2 p, float w, float d)
    {
        var width = (int)PlaneWidth;
        for (var y = Mathf.Max(0, (int)(p.y - d / 2f - 1f)); y <= Mathf.Min((int)PlaneHeight - 1, (int)(p.y + d / 2f + 1f)); y++)
            for (var x = Mathf.Max(0, (int)(p.x - w / 2f - 1f)); x <= Mathf.Min(width - 1, (int)(p.x + w / 2f + 1f)); x++)
                occupied[y * width + x] = true;
    }

    // p に建てる箱が奥の線を隠さない高さ（絵の上で高さ h は h·sin45 だけ上に写る）
    static float Clearance(bool[] lines, Vector2 p)
    {
        var w = (int)PlaneWidth;
        for (var up = 6; up < 40; up += 2)
        {
            var y = (int)p.y - up;
            if (y < 0) break;
            for (var dx = -4; dx <= 4; dx += 4)
            {
                var x = Mathf.Clamp((int)p.x + dx, 0, w - 1);
                if (lines[y * w + x]) return (up - 4) / Sin;
            }
        }
        return float.MaxValue;
    }

    // 木の先が絵の上の端で切れる
    static bool TopCut(Vector2 p, float height) => p.y - (_layout.Ground(p.x, p.y) + height) * Sin < 3f;

    static bool Taken(bool[] occupied, Vector2 p)
    {
        var w = (int)PlaneWidth;
        for (var dy = -3; dy <= 3; dy += 3)
            for (var dx = -3; dx <= 3; dx += 3)
            {
                int x = (int)p.x + dx, y = (int)p.y + dy;
                if (x < 0 || y < 0 || x >= w || y >= (int)PlaneHeight) return true;
                if (occupied[y * w + x]) return true;
            }
        return _layout.SeaDepth(p.x, p.y) > -6f;
    }

    // 基地局の鉄塔: 細る柱・アンテナの板 3 枚・足場
    static void Tower(Transform root, Vector2 at, Material steel, Material panel)
    {
        var foot = Surface(at.x, at.y);
        const float Tall = 54f;
        for (var i = 0; i < 4; i++)
        {
            var y0 = i * Tall / 4f;
            var width = (2.4f - i * 0.4f) * Unit;
            Prim(root, PrimitiveType.Cube, "tower", foot + new Vector3(0f, (y0 + Tall / 8f) * Unit, 0f), new Vector3(width, Tall / 4f * Unit, width), steel);
        }
        Prim(root, PrimitiveType.Cube, "tower", foot + new Vector3(0f, Tall * 0.78f * Unit, 0f), new Vector3(0.5f, 0.06f, 0.5f), steel);
        for (var i = 0; i < 3; i++)
        {
            var a = i * 120f;
            var dir = Quaternion.Euler(0f, a, 0f) * Vector3.forward;
            Prim(root, PrimitiveType.Cube, "tower-panel", foot + new Vector3(0f, Tall * 0.9f * Unit, 0f) + dir * 0.18f, new Vector3(0.18f, 0.5f, 0.05f), panel)
                .transform.localRotation = Quaternion.Euler(0f, a, 0f);
        }
    }

    static bool Steep(Vector2 p) => Mathf.Abs(_layout.Ground(p.x - 4f, p.y) - _layout.Ground(p.x + 4f, p.y)) + Mathf.Abs(_layout.Ground(p.x, p.y - 4f) - _layout.Ground(p.x, p.y + 4f)) > 3f;

    // 箱の足元（中心と四隅）のどこかが道・川・線路・海岸や置いた物に掛かる（中心だけ見ると家の端が川に掛かった・Sol の検収 20261204）
    static bool Busy(bool[] occupied, Vector2 p, float halfW, float halfD) =>
        Taken(occupied, p) || Taken(occupied, p + new Vector2(-halfW, -halfD)) || Taken(occupied, p + new Vector2(halfW, -halfD)) || Taken(occupied, p + new Vector2(-halfW, halfD)) || Taken(occupied, p + new Vector2(halfW, halfD));

    static bool Within(Rect[] areas, Vector2 p)
    {
        foreach (var r in areas) if (r.Contains(p)) return true;
        return false;
    }

    // 屋根の張り出しと厚みは小さく（壁の明るい縁と屋根の濃い面が 1 軒ずつ縁取りに見えた・Sol の検収 20261204）
    // Kenney の模型（部品ごとの面・材・模型の中での置き方と、全体の外形）
    sealed class Model
    {
        public readonly List<(Mesh mesh, int sub, Material mat, Matrix4x4 local)> Parts = new List<(Mesh, int, Material, Matrix4x4)>();
        public Bounds Box;
    }

    // 素材集ごとに 1 回だけ読む（州を描き直すたびにフォルダごと読むと組む時間が倍になった）
    static readonly Dictionary<string, GameObject[]> Kits = new Dictionary<string, GameObject[]>();

    // contains は名前に含む語（KayKit の歩道の台が無い方だけを選ぶなど）
    static Model[] Models(HqMaterialShare share, string kit, string prefix, string contains = "")
    {
        var list = new List<Model>();
        if (!Kits.TryGetValue(kit, out var prefabs)) Kits[kit] = prefabs = Resources.LoadAll<GameObject>("AreaKenney/" + kit);
        foreach (var prefab in prefabs)
        {
            if (!prefab.name.StartsWith(prefix, StringComparison.Ordinal) || !prefab.name.Contains(contains)) continue;
            if (prefix == "building-" && prefab.name.StartsWith("building-skyscraper-", StringComparison.Ordinal)) continue;
            var root = prefab.transform;
            var top = Matrix4x4.TRS(Vector3.zero, root.localRotation, root.localScale) * root.worldToLocalMatrix;
            var model = new Model();
            var first = true;
            foreach (var filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                var mesh = filter.sharedMesh;
                var renderer = filter.GetComponent<MeshRenderer>();
                if (mesh == null || renderer == null) continue;
                var local = top * filter.transform.localToWorldMatrix;
                for (var i = 0; i < mesh.subMeshCount; i++)
                {
                    var source = renderer.sharedMaterials[Mathf.Min(i, renderer.sharedMaterials.Length - 1)];
                    // OBJ の取り込みで色の地図が材に付かないときは素材集の Textures から拾う（KayKit は glTF から OBJ に変えて置いた）
                    var texture = source != null && source.mainTexture != null ? source.mainTexture : Resources.LoadAll<Texture2D>("AreaKenney/" + kit + "/Textures").FirstOrDefault();
                    model.Parts.Add((mesh, i, Textured(share, texture, kit == "suburban" ? "house" : "building"), local));
                }
                var b = mesh.bounds;
                for (var c = 0; c < 8; c++)
                {
                    var corner = local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3((c & 1) == 0 ? -1f : 1f, (c & 2) == 0 ? -1f : 1f, (c & 4) == 0 ? -1f : 1f)));
                    if (first) { model.Box = new Bounds(corner, Vector3.zero); first = false; }
                    else model.Box.Encapsulate(corner);
                }
            }
            if (model.Parts.Count > 0) list.Add(model);
        }
        list.Sort((a, b) => a.Box.size.y.CompareTo(b.Box.size.y));
        return list.ToArray();
    }

    // 模型の色は質感の地図のまま、光沢だけ地図の材にそろえる
    // part は手描き風の線の太さを決める名前（RoomRoughStyle.Area の InkWeights）
    static Material Textured(HqMaterialShare share, Texture texture, string part)
    {
        var key = ("area-kenney-" + part, texture, default(Color), 0.05f, Vector2.one);
        share.Requests++;
        if (share.Cache.TryGetValue(key, out var cached)) return cached;
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.name = part;
        m.mainTexture = Muted(share, texture, part == "house" ? 0.25f : 0f);
        m.SetFloat("_Glossiness", 0.05f);
        share.Cache[key] = m;
        return m;
    }

    // 模型の色の地図をくすませ、暖かい灰へ寄せる。家は 2.5 割（青緑の屋根がおもちゃのように強く、粒が立って見えた・Sol の検収 20261204）、
    // ビルはくすませない（素材の色のまま見せる・人の答え 20261205-adc553c1「アセットに色があるはずなのになんで灰色単色なのか」）。読めない絵はそのまま
    static Texture Muted(HqMaterialShare share, Texture texture, float amount)
    {
        // くすませ 0 でもミップ無しの写しにする（元の質感をそのまま使うと、描き直すたびに数画素ずれた）
        if (!(texture is Texture2D source) || !source.isReadable) return texture;
        var pixels = source.GetPixels32();
        for (var i = 0; i < pixels.Length; i++)
        {
            var c = pixels[i];
            var gray = (c.r * 0.3f + c.g * 0.59f + c.b * 0.11f);
            pixels[i] = new Color32((byte)Mathf.Clamp(Mathf.Lerp(c.r, gray + 8f, amount), 0f, 255f), (byte)Mathf.Clamp(Mathf.Lerp(c.g, gray + 3f, amount), 0f, 255f), (byte)Mathf.Clamp(Mathf.Lerp(c.b, gray - 6f, amount), 0f, 255f), c.a);
        }
        var muted = new Texture2D(source.width, source.height, TextureFormat.RGBA32, false) { filterMode = source.filterMode, wrapMode = source.wrapMode, name = source.name + "-muted" };
        muted.SetPixels32(pixels);
        muted.Apply(false, true);
        share.Owned.Add(muted);
        return muted;
    }

    static Model Pick(Model[] models, System.Random random) => models[random.Next(models.Length)];

    // 模型の素材集が無いときに使う代わりの材（BuildCity の最初に決める）
    static Material _fallbackHouse, _fallbackRoof, _fallbackBox;

    // 模型が無ければ（素材集を入れていない）箱を置く
    static void PutKit(Model[] kit, System.Random random, Vector2 at, float w, float d, float h, float yaw)
    {
        if (kit.Length > 0) PutBox(Pick(kit, random), at, w, d, h, yaw);
        else Stack(at, w, d, h, _fallbackBox, 0f, yaw);
    }

    static Model[] Concat(params Model[][] lists)
    {
        var all = new List<Model>();
        foreach (var list in lists) all.AddRange(list);
        return all.ToArray();
    }

    // 同じ模型を質感の色違いで増やす（Quaternius は質感の絵を差し替えて色を変える作り）
    static Model[] Palettes(HqMaterialShare share, Model[] models, params string[] names)
    {
        var all = new List<Model>();
        foreach (var name in names)
        {
            var texture = Resources.Load<Texture2D>("AreaKenney/quaternius/Textures/Texture_" + name);
            if (texture == null) continue;
            var material = Textured(share, texture, "building");
            foreach (var model in models)
            {
                var copy = new Model { Box = model.Box };
                foreach (var part in model.Parts) copy.Parts.Add((part.mesh, part.sub, material, part.local));
                all.Add(copy);
            }
        }
        return all.Count > 0 ? all.ToArray() : models;
    }

    // 家は横幅 w に合わせ、奥行と高さは模型の比のまま
    static void PutHouse(Model[] models, Vector2 at, float w, float yaw, System.Random random)
    {
        if (models.Length == 0) { House(at, _fallbackHouse, _fallbackRoof, w, w * 0.75f, yaw); return; }
        var model = Pick(models, random);
        var span = Mathf.Max(model.Box.size.x, model.Box.size.z);
        var k = w / Mathf.Max(span, 1e-4f);
        PutModel(model, at, model.Box.size.x * k, model.Box.size.z * k, model.Box.size.y * k, yaw);
    }

    // 箱の代わりの建物: 足元 w×d に模型の比のまま収め、高さ h へは縦だけ 0.8〜1.6 倍まで伸ばす（足元に合わせて引き延ばすと細長い板に見えた・Sol の検収 20261204）
    static void PutBox(Model model, Vector2 at, float w, float d, float h, float yaw)
    {
        var size = model.Box.size;
        var k = Mathf.Min(w / Mathf.Max(size.x, 1e-4f), d / Mathf.Max(size.z, 1e-4f));
        var natural = size.y * k;
        PutModel(model, at, size.x * k, size.z * k, natural * Mathf.Clamp(h / Mathf.Max(natural, 1e-4f), 0.8f, 1.6f), yaw);
    }

    static void PutModel(Model model, Vector2 at, float w, float d, float h, float yaw)
    {
        var foot = Surface(at.x, at.y);
        var size = model.Box.size;
        var place = Matrix4x4.TRS(foot, Quaternion.Euler(0f, yaw, 0f), new Vector3(w * Unit, h * Unit, d * Unit / Sin))
            * Matrix4x4.Scale(new Vector3(1f / Mathf.Max(size.x, 1e-4f), 1f / Mathf.Max(size.y, 1e-4f), 1f / Mathf.Max(size.z, 1e-4f)))
            * Matrix4x4.Translate(new Vector3(-model.Box.center.x, -model.Box.min.y, -model.Box.center.z));
        // 模型の実寸で上の端に掛かるなら置かない（置く前の判定は箱の高さで見ていて、背の高い模型が切れた）
        if (at.y - d / 2f - (_layout.Ground(at.x, at.y) + h) * Sin < 0f) return;
        foreach (var part in model.Parts)
        {
            if (!Stacks.TryGetValue(part.mat, out var list)) Stacks[part.mat] = list = new List<CombineInstance>();
            list.Add(new CombineInstance { mesh = part.mesh, subMeshIndex = part.sub, transform = place * part.local });
        }
        Roofs[Band(_layout.UrbanRadius(at.x, at.y))] += w * d;
    }

    // 屋根は棟のある切妻（平らな板では上から用途が分からず、小さな四角の粒に見えた・Sol の検収 20261204）。棟は長い辺（w）に沿う
    static void House(Vector2 p, Material house, Material roof, float w, float d, float yaw = 0f)
    {
        Stack(p, w, d, 3f, house, 0f, yaw);
        StackMesh(Gable, p, w + 0.4f, d + 0.6f, 2.2f, roof, 3f, yaw);
    }

    static Mesh _gable;
    // 切妻の屋根の形（幅 1・奥行 1・高さ 1、底は -0.5・棟は +0.5 で x に沿う）。面ごとに頂点を分けて角を立てる
    static Mesh Gable
    {
        get
        {
            if (_gable != null) return _gable;
            Vector3 a = new Vector3(-0.5f, -0.5f, -0.5f), b = new Vector3(0.5f, -0.5f, -0.5f), c = new Vector3(0.5f, -0.5f, 0.5f), e = new Vector3(-0.5f, -0.5f, 0.5f);
            Vector3 r0 = new Vector3(-0.5f, 0.5f, 0f), r1 = new Vector3(0.5f, 0.5f, 0f);
            var v = new[] { a, r0, r1, b, e, c, r1, r0, a, e, r0, b, r1, c };
            var t = new[] { 0, 1, 2, 0, 2, 3, 4, 5, 6, 4, 6, 7, 8, 9, 10, 11, 12, 13 };
            _gable = new Mesh { name = "gable", vertices = v, triangles = t };
            _gable.RecalculateNormals();
            _gable.RecalculateBounds();
            return _gable;
        }
    }

    // 家とビルは大都市で数千になるので、材ごとに 1 つの面へまとめる（1 つずつの物にすると数千の物と描画の呼び出しになる）
    static readonly Dictionary<Material, List<CombineInstance>> Stacks = new Dictionary<Material, List<CombineInstance>>();
    static Mesh _cube;

    static readonly float[] Roofs = new float[3];
    static int CutBoxes;
    static int Band(float r) => r < 0.8f ? 0 : r < 1f ? 1 : 2;

    static void Stack(Vector2 at, float w, float d, float h, Material m, float lift = 0f, float yaw = 0f)
    {
        if (_cube == null) _cube = Resources.GetBuiltinResource<Mesh>("Cube.fbx");
        StackMesh(_cube, at, w, d, h, m, lift, yaw);
    }

    static void StackMesh(Mesh mesh, Vector2 at, float w, float d, float h, Material m, float lift = 0f, float yaw = 0f)
    {
        if (!Stacks.TryGetValue(m, out var list)) Stacks[m] = list = new List<CombineInstance>();
        var foot = Surface(at.x, at.y);
        list.Add(new CombineInstance { mesh = mesh, transform = Matrix4x4.TRS(foot + new Vector3(0f, (lift + h / 2f) * Unit, 0f), Quaternion.Euler(0f, yaw, 0f), new Vector3(w * Unit, h * Unit, d * Unit / Sin)) });
        if (lift == 0f) Roofs[Band(_layout.UrbanRadius(at.x, at.y))] += w * d;
        if (at.y - d / 2f - (_layout.Ground(at.x, at.y) + lift + h) * Sin < 0f) CutBoxes++;
    }

    // 1 つの面は頂点 65535 まで（模型ごとに頂点の数が違うので数えて切る）
    static void FlushStacks(AreaTerrain terrain, Transform root)
    {
        var order = 0;
        foreach (var pair in Stacks)
            for (var start = 0; start < pair.Value.Count;)
            {
                var end = start;
                for (var verts = 0; end < pair.Value.Count && verts + pair.Value[end].mesh.vertexCount <= 65000; end++) verts += pair.Value[end].mesh.vertexCount;
                end = Mathf.Max(end, start + 1);
                var mesh = new Mesh { name = "stack" };
                mesh.CombineMeshes(pair.Value.GetRange(start, end - start).ToArray(), true, true);
                start = end;
                terrain.Made.Add(mesh);
                // 名前に含む語で手描き風の線の太さが決まる（頭に置くと斜線も掛かるので後ろに置く。"stack" のままだと地形と同じ太い線で家が 1 軒ずつ縁取られた・Sol の検収 20261204）
                var go = new GameObject("stack-" + (pair.Key.name.Length > 0 ? pair.Key.name : "building"));
                go.transform.SetParent(root, false);
                // まとまりごとにごくわずかに持ち上げ、重なった模型の面の手前の順を決めておく（同じ奥行きの面が描くたびに入れ替わり、描き直すと数十画素ずれた）
                go.transform.localPosition = Vector3.up * (0.0004f * order++);
                go.AddComponent<MeshFilter>().sharedMesh = mesh;
                go.AddComponent<MeshRenderer>().sharedMaterial = pair.Key;
                // 家は影を落とさない（家の数だけ小さな影が並び、粒の模様を強めた）
                if (pair.Key.name == "house") go.GetComponent<MeshRenderer>().shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            }
        Stacks.Clear();
    }

    // 地表に立つ箱（w×d は絵の画素・h は高さの画素・lift は地表からの浮き）
    static void Block(Transform root, string name, Vector2 at, float w, float d, float h, Material m, float lift = 0f)
    {
        var foot = Surface(at.x, at.y);
        Prim(root, PrimitiveType.Cube, name, foot + new Vector3(0f, (lift + h / 2f) * Unit, 0f), new Vector3(w * Unit, h * Unit, d * Unit / Sin), m);
    }

    static void Cone(AreaTerrain terrain, Transform root, string name, Vector2 at, float radius, float height, Material m)
    {
        const int Sides = 8;
        var vertices = new List<Vector3> { new Vector3(0f, height * Unit, 0f) };
        var triangles = new List<int>();
        for (var i = 0; i < Sides; i++)
        {
            var a = i * Mathf.PI * 2f / Sides;
            vertices.Add(new Vector3(Mathf.Cos(a) * radius * Unit, 0f, Mathf.Sin(a) * radius * Unit / Sin));
        }
        for (var i = 0; i < Sides; i++) { triangles.Add(1 + i); triangles.Add(0); triangles.Add(1 + (i + 1) % Sides); }
        var mesh = new Mesh { name = name };
        mesh.SetVertices(vertices);
        mesh.SetTriangles(triangles, 0);
        mesh.RecalculateNormals();
        terrain.Made.Add(mesh);
        var go = new GameObject(name);
        go.transform.SetParent(root, false);
        go.AddComponent<MeshFilter>().sharedMesh = mesh;
        go.AddComponent<MeshRenderer>().sharedMaterial = m;
        go.transform.localPosition = Surface(at.x, at.y);
    }

    static bool Inside(Vector2 p, Vector2[] shape)
    {
        var inside = false;
        for (int i = 0, j = shape.Length - 1; i < shape.Length; j = i++)
            if ((shape[i].y > p.y) != (shape[j].y > p.y) && p.x < (shape[j].x - shape[i].x) * (p.y - shape[i].y) / (shape[j].y - shape[i].y) + shape[i].x)
                inside = !inside;
        return inside;
    }

    static Vector2[] P(params float[] xy)
    {
        var points = new Vector2[xy.Length / 2];
        for (var i = 0; i < points.Length; i++) points[i] = new Vector2(xy[i * 2], xy[i * 2 + 1]);
        return points;
    }

    static Rect Bounds(Vector2[] points)
    {
        var min = points[0];
        var max = points[0];
        foreach (var p in points) { min = Vector2.Min(min, p); max = Vector2.Max(max, p); }
        return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
    }

    static Rect R(float x0, float y0, float x1, float y1) => Rect.MinMaxRect(x0, y0, x1, y1);

    static GameObject Prim(Transform parent, PrimitiveType type, string name, Vector3 pos, Vector3 size, Material m) => HqRoomBuilder.Prim(type, name, parent, pos, size, m, Vector2.one);

    static GameObject Box(Transform parent, string name, Vector3 pos, Vector3 size, Material m) => Prim(parent, PrimitiveType.Cube, name, pos, size, m);

    static Material Own(HqMaterialShare share, Material m)
    {
        share.Owned.Add(m);
        share.Made++;
        return m;
    }

    static Material Lit(HqMaterialShare share, string hex)
    {
        var key = ("area-lit", (Texture)null, MeetingRoomBuilder.Hex(hex), 0.05f, Vector2.one);
        share.Requests++;
        if (share.Cache.TryGetValue(key, out var cached)) return cached;
        var m = Own(share, new Material(Shader.Find("Standard")));
        m.color = key.Item3;
        m.SetFloat("_Glossiness", 0.05f);
        share.Cache[key] = m;
        return m;
    }

    static Material Flat(HqMaterialShare share, string hex)
    {
        var m = Own(share, new Material(Shader.Find("Unlit/Color")));
        m.color = MeetingRoomBuilder.Hex(hex);
        return m;
    }
}

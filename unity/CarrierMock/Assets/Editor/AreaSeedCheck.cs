using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;
using UnityEngine.UIElements;

// 出力: scratch/area-seed/（check.txt と撮影の PNG・タスク 20261203-ac719603）
// サービスエリアの地形（AreaLayout）が対局の種と州で変わり同じ種なら同じになること、全国地図の形（MapGeometry）と地形図の重ね絵（MapTerrain）を確かめる。
// 描かずに数百の種で形の決まり（単純な多角形・鉄塔が州の中・札が枠の中で重ならない・声が地物の上）を確かめ、2 種 × 2 州を 3D で描いて保存する
public static class AreaSeedCheck
{
    private static int _total;
    private static int _passed;
    private static readonly List<string> Lines = new List<string>();
    private static string _out;
    private static double _firstOpenMs, _warmOpenMs;

    public static void Run()
    {
        _out = Path.GetFullPath(Path.Combine(Application.dataPath, "../../../scratch/area-seed"));
        Directory.CreateDirectory(_out);
        Lines.Add("# サービスエリアと全国地図の種 " + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
        try
        {
            NationalShapes();
            NationalLabels();
            AreaShapes();
            Render();
        }
        catch (Exception e)
        {
            Ok("例外なく終わる", false, e.ToString());
        }
        Lines.Add($"合計 {_passed}/{_total}");
        File.WriteAllLines(Path.Combine(_out, "check.txt"), Lines);
        Debug.Log("[area-seed] " + _passed + "/" + _total + " → " + _out);
        EditorApplicationExit(_passed == _total ? 0 : 1);
    }

    private static void EditorApplicationExit(int code) => UnityEditor.EditorApplication.Exit(code);

    private static void Ok(string name, bool ok, string detail = "")
    {
        _total++;
        if (ok) _passed++;
        Lines.Add((ok ? "OK   " : "NG   ") + name + (detail.Length > 0 ? "（" + detail + "）" : ""));
    }

    private const int Seeds = 400;

    private static void NationalShapes()
    {
        int legacy = 0, bad = 0, weakTower = 0, outside = 0;
        var t0 = DateTime.Now;
        var badSeeds = new List<long>();
        for (long seed = 1; seed <= Seeds; seed++)
        {
            var g = MapGeometry.For(seed);
            if (g.IsLegacy) { legacy++; continue; }
            foreach (var pair in g.Shapes)
                foreach (var shape in pair.Value)
                {
                    if (shape.Length < 3 || !MapGeometry.Simple(shape)) { bad++; badSeeds.Add(seed); }
                    if (pair.Key == "suzuna") continue;
                    foreach (var p in shape) if (p.x < 0f || p.x > MapGeometry.PlaneWidth || p.y < 0f || p.y > 350f) outside++;
                }
            foreach (var pair in g.TowerBase)
            {
                var shape = g.Shapes[pair.Key][0];
                if (!MapGeometry.Inside(pair.Value, shape) || MapGeometry.EdgeDistance(pair.Value, shape) < 24f) weakTower++;
            }
            foreach (var (at, r) in g.Islets)
                if (at.x + r > MapGeometry.PlaneWidth || at.y + r > 350f) outside++;
        }
        var ms = (DateTime.Now - t0).TotalMilliseconds / Seeds;
        Ok("全国地図: 種で作れない（旧の形に戻る）種が 5% 以下", legacy <= Seeds / 20, legacy + " / " + Seeds);
        Ok("全国地図: どの区画も単純な多角形", bad == 0, bad + " 件" + (badSeeds.Count > 0 ? " 種 " + string.Join(",", badSeeds.Distinct().Take(8)) : ""));
        Ok("全国地図: 鉄塔が州の中で縁から 24px 以上", weakTower == 0, weakTower + " 件");
        Ok("全国地図: 陸と小島が地図面の中（凡例の上）", outside == 0, outside + " 点");
        Ok("全国地図: 1 つ作るのにかかる時間が 30ms 以下", ms <= 30, ms.ToString("0.0") + "ms");
        Ok("全国地図: 同じ種なら同じ形", Same(MapGeometry.For(4242), MapGeometry.For(4242)));
        Ok("全国地図: どの対局も同じ島国の形で、旧の形に戻らない", !MapGeometry.Current.IsLegacy && Same(MapGeometry.Current, MapGeometry.For(20261206)));
        // 海岸のトゲ: 外形の頂点で、隣の 2 辺のなす角が 70° 未満の所（細い角は地形図で岬でなく線の折り返しに見えた・Sol の検収 sol-2）
        var spikes = new List<string>();
        foreach (var coast in MapGeometry.Current.Coasts)
            for (var i = 0; i < coast.Length; i++)
            {
                var p = coast[i];
                var a = coast[(i + coast.Length - 1) % coast.Length] - p;
                var c = coast[(i + 1) % coast.Length] - p;
                if (Vector2.Angle(a, c) < 70f) spikes.Add($"({p.x:0},{p.y:0}) {Vector2.Angle(a, c):0}°");
            }
        Ok("全国地図: 海岸に細いトゲが無い", spikes.Count == 0, spikes.Count + " 点 " + string.Join(" ", spikes.Take(8)));
        DrawnBorders();
    }

    // 州境を折れ線にした形（Drawn）: どの多角形も自己交差せず、別の州の辺と海岸の外形を横切らない（両側の州で折れ線がずれると辺が交わる）
    private static void DrawnBorders()
    {
        var layout = MapGeometry.Current;
        var polygons = new List<(string Key, Vector2[] Shape)>();
        foreach (var pair in layout.Drawn)
            if (pair.Key != "suzuna") foreach (var shape in pair.Value) polygons.Add((pair.Key, shape));
        int self = 0, between = 0, coast = 0;
        foreach (var (_, shape) in polygons) if (!MapGeometry.Simple(shape)) self++;
        static bool Crosses(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
        {
            static float O(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            return O(a, b, c) * O(a, b, d) < 0f && O(c, d, a) * O(c, d, b) < 0f;
        }
        static bool AnyCross(Vector2[] s, Vector2[] t)
        {
            for (var i = 0; i < s.Length; i++)
                for (var j = 0; j < t.Length; j++)
                    if (Crosses(s[i], s[(i + 1) % s.Length], t[j], t[(j + 1) % t.Length])) return true;
            return false;
        }
        // 辺が重なる所は浮動小数の誤差で交わって見えるので、食い込みが Slack 以下なら数えない。食い込みの深さ（画素）: 一方の頂点が相手の中にあるときの縁までの距離の最大
        const float Slack = 1f;
        var detail = new List<string>();
        float Depth(Vector2[] shape, Vector2[] other, bool outside)
        {
            var deepest = 0f;
            foreach (var p in shape)
                if (MapGeometry.Inside(p, other) != outside) deepest = Mathf.Max(deepest, MapGeometry.EdgeDistance(p, other));
            return deepest;
        }
        for (var i = 0; i < polygons.Count; i++)
            for (var j = i + 1; j < polygons.Count; j++)
                if (AnyCross(polygons[i].Shape, polygons[j].Shape))
                {
                    var depth = Mathf.Max(Depth(polygons[i].Shape, polygons[j].Shape, false), Depth(polygons[j].Shape, polygons[i].Shape, false));
                    if (depth <= Slack) continue;
                    between++;
                    detail.Add($"{polygons[i].Key}×{polygons[j].Key} 深さ {depth:0.0}");
                }
        foreach (var (key, shape) in polygons)
            foreach (var outline in new[] { layout.Main, layout.West })
                if (AnyCross(shape, outline))
                {
                    var depth = Depth(shape, outline, true);
                    if (depth <= Slack) continue;
                    coast++;
                    detail.Add($"{key}×海岸 外へ {depth:0.0}");
                }
        Ok("全国地図: 州境の折れ線が自己交差せず、隣の州と海岸を横切らない", self + between + coast == 0, $"自己交差 {self}・州どうし {between}・海岸 {coast} {string.Join(" ", detail)}");
    }

    // 電波が広がった所を、次にサービスエリアの全国の絵を開いたときだけ光らせる（桜井さんレビュー k22・絵は MapView.CoverageAtlas）。色は USS から来るので、塗りの作り直しは反射で呼ぶ
    private static void CoverageGlow()
    {
        GameRun.ResetAll();
        GameRun.StartNew(4242);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        int Open(int bump)
        {
            var atlas = new MapView.CoverageAtlas(_ => { });
            atlas.Refresh(GameRun.ReadWorld);
            var regions = (Array)typeof(MapView.CoverageAtlas).GetField("_regions", flags).GetValue(atlas);
            if (bump > 0)
            {
                var values = (MapRegions.Values)regions.GetValue(0).GetType().GetField("Values").GetValue(regions.GetValue(0));
                values.CoverageBp = Math.Min(10000, values.CoverageBp + bump);
            }
            var coverage = typeof(MapView.CoverageAtlas).GetField("_coverage", flags).GetValue(atlas);
            coverage.GetType().GetMethod("Refresh").Invoke(coverage, new object[] { regions, Color.magenta });
            return atlas.LastNewCells;
        }
        var same = Open(0);
        var again = Open(0);
        var grown = Open(2000);
        Ok("サービスエリアの全国: 電波が広がった所だけを次に開いたときに光らせる（変わらなければ光らない）", again == 0 && grown > 0, "同じ値で " + again + " 升・1 州を 20 ポイント上げて " + grown + " 升（1 回目 " + same + "）");
        GameRun.ResetAll();
    }

    private static bool Same(MapGeometry.Layout a, MapGeometry.Layout b)
    {
        foreach (var pair in a.Shapes)
        {
            var other = b.Shapes[pair.Key];
            if (other.Length != pair.Value.Length) return false;
            for (var i = 0; i < other.Length; i++)
                if (!other[i].SequenceEqual(pair.Value[i])) return false;
        }
        return a.TowerBase.All(p => b.TowerBase[p.Key] == p.Value) && a.Islets.SequenceEqual(b.Islets);
    }

    // 札（州名）が枠の中で互いに重ならない（地図を本当に組んで札の置き場を読む）
    private static void NationalLabels()
    {
        int overlaps = 0, outside = 0, seeds = 0, labels = 0, ownLand = 0;
        var detail = new List<string>();
        // 初めて地図を開くときの準備: 描く形（小島の外形と道まで）・地形図の場と絵（1 回だけ）・地図の組み立て。地形図の絵は Render で足す
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var fresh = MapGeometry.For(20261206);
        _ = fresh.Roads.Count + fresh.IsletShapes.Length;
        _firstOpenMs = watch.Elapsed.TotalMilliseconds;
        foreach (var seed in new long[] { 4242, 777, 11, 22, 33, 44, 55, 66 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            watch.Restart();
            var map = new MapView();
            // 1 回目の組み立ては Editor の JIT（本番の IL2CPP に無い）を含むので、2 回目を測る
            if (seeds == 1) _warmOpenMs = watch.Elapsed.TotalMilliseconds;
            var rects = map.Root.Query<Button>(className: "map__name").ToList()
                .Select(b => new Rect(b.style.left.value.value, b.style.top.value.value, b.style.width.value.value, b.style.height.value.value)).ToList();
            seeds++;
            var areas = MapRegions.Areas.Where(a => a.Slugs[0] != "suzuna").ToArray();
            var shapes = MapGeometry.Current.Drawn;
            for (var i = 0; i < rects.Count; i++)
            {
                var r = rects[i];
                labels++;
                Vector2[] corners = { r.center, new(r.xMin + 3f, r.yMin + 3f), new(r.xMax - 3f, r.yMin + 3f), new(r.xMin + 3f, r.yMax - 3f), new(r.xMax - 3f, r.yMax - 3f) };
                var land = areas.SelectMany(a => a.Slugs.SelectMany(s => shapes[s])).ToList();
                if (i < areas.Length && MapView.LabelPoints(r).All(c => land.Any(shape => MapGeometry.Inside(c, shape))) && areas[i].Slugs.SelectMany(s => shapes[s]).Any(shape => MapGeometry.Inside(r.center, shape))) ownLand++;
                if (r.xMin < 0f || r.xMax > MapGeometry.PlaneWidth || r.yMin < 0f || r.yMax + 22f > 350f) { outside++; detail.Add(seed + ":" + i + " 外 " + r); }
                for (var j = i + 1; j < rects.Count; j++)
                    if (r.Overlaps(rects[j])) { overlaps++; detail.Add(seed + ":" + i + "×" + j); }
            }
            map.Dispose();
        }
        Ok("全国地図の札: 枠の中（凡例の上）", outside == 0, outside + " 件 / " + seeds + " 種 " + string.Join(" ", detail.Take(6)));
        Ok("全国地図の札: 札どうしが重ならない", overlaps == 0, overlaps + " 件");
        CoverageGlow();
        // 海岸をまたぐと名前が海に浮いて見えた（Sol の検収 sol-3〜5）。州境をまたぐと隣の州の札に見えた（検収 20261204）ので真ん中は自分の州に置く。本島の真ん中の細い区画（マッコル州）は州名が丸ごと収まる所が都市の記号に掛かるので、端が隣の州の陸に出るのはよい
        Ok("全国地図の札: 州名が海にはみ出さず、真ん中が自分の州", ownLand == labels, ownLand + " / " + labels);
        GameRun.ResetAll();
    }

    private static void AreaShapes()
    {
        const int AreaSeeds = 300;
        int notSame = 0, moved = 0, outside = 0, tagHits = 0, coastFar = 0, passFar = 0, wet = 0, allSameMirror = 0, noVary = 0, extras = 0, covered = 0, backtrack = 0, markFar = 0, ringHits = 0, tagCovered = 0, pinCovered = 0, markCovered = 0;
        var t0 = DateTime.Now;
        var made = 0;
        var tagReach = 0f;
        var farDetail = new List<string>();
        int mallRail = 0, dryField = 0, wetRoute = 0, pinsClose = 0, somNotMetro = 0;
        int valeSea = 0, valeAll = 0;
        int metroNet = 0, metroAll = 0, townBranch = 0, townAll = 0, townHigh = 0, valleyOff = 0, valleyAll = 0, railWet = 0;
        var kinds = new Dictionary<AreaLayout.Kind, int>();
        var downtown = new Dictionary<AreaLayout.Kind, float>();
        var fieldCount = new Dictionary<AreaLayout.Kind, int>();
        var built = new Dictionary<AreaLayout.Kind, (float sum, int n)>();
        var shapes = new HashSet<(AreaLayout.Market, Vector2)>();
        for (long seed = 1; seed <= AreaSeeds; seed++)
        {
            var mirrors = new HashSet<bool>();
            for (var area = 0; area < 6; area++)
            {
                var a = AreaLayout.For(seed, area, 2, 1);
                var next = AreaLayout.For(seed + 1, area, 2, 1);
                // 街の形は種で変えない（区分と州の番号で決まる 1 枚・人の答え 20261204-97fb2729）。同じ区分の別の州は別の形
                if (a.Place != next.Place || !(a.Highway.SequenceEqual(next.Highway) && a.Pins.SequenceEqual(next.Pins))) noVary++;
                shapes.Add((a.Place, a.Highway[2]));
                made++;
                var again = AreaLayout.For(seed, area, 2, 1);
                if (!a.Highway.SequenceEqual(again.Highway) || !a.Pins.SequenceEqual(again.Pins)) notSame++;
                // 電波の段と家の多さを変えても地形と木・街は動かない（基地局が増えるだけ）
                var other = AreaLayout.For(seed, area, 4, 2);
                if (!a.Highway.SequenceEqual(other.Highway) || !a.RiverLower.SequenceEqual(other.RiverLower) || !a.Pins.SequenceEqual(other.Pins) || a.DecorSeed != other.DecorSeed) moved++;
                extras += other.Towers.Length - other.CityTowers;
                // 街の区分と芯: 種を変えるとモールと住宅地が動く・モールを線路が貫かない・田畑は陸・地下の経路は陸・街の番号札は離れる
                if (area >= 1) kinds[a.Type] = (kinds.TryGetValue(a.Type, out var k) ? k : 0) + 1;
                if (area == 0 && a.Type != AreaLayout.Kind.Metro) somNotMetro++;
                // 鉄道網（人の答え 20261205-52e118d6）: 大都市は 3 本以上の網と短い駅間、地方都市は支線、山間は街外れの 1 駅。線路は海に入らない
                // 型ごとに足した線が 1 本も欠けない（追加の線が 1 本でも残れば通り、欠落を見逃した・Codex のレビュー 9788541d）
                if (a.Type == AreaLayout.Kind.Metro) { metroAll++; if (a.RailStops.Length >= 6 && (a.Place == AreaLayout.Market.Core ? a.RailLines.Length >= 3 && a.Subways.Length >= 2 : a.RailLines.Length >= 2)) metroNet++; }
                if (a.Type == AreaLayout.Kind.Town) { townAll++; if (a.RailLines.Length >= (a.Place == AreaLayout.Market.Port ? 2 : 1)) townBranch++; if (a.Shinkansen.Length >= 2) townHigh++; }
                // 山間（VALE）は内陸の谷: 地図のどこにも海が無い（人の答え 20261205-adc553c1）
                if (a.Place == AreaLayout.Market.Vale)
                {
                    valeAll++;
                    for (var y = 4f; y < AreaLayout.Height; y += 16f)
                        for (var x = 4f; x < AreaLayout.Width; x += 16f)
                            if (a.SeaDepth(x, y) > 0f) { valeSea++; y = AreaLayout.Height; break; }
                }
                if (a.Type == AreaLayout.Kind.Valley) { valleyAll++; if (a.RailLines.Length == 0 && a.RailStops.Length == 1 && a.UrbanRadius(a.Station.x, a.Station.y) >= 1f) valleyOff++; }
                foreach (var line in a.RailLines.Append(a.Shinkansen)) if (line.Any(q => a.SeaDepth(q.x, q.y) > -20f)) railWet++;
                downtown[a.Type] = (downtown.TryGetValue(a.Type, out var d) ? d : 0f) + a.BuildingArea.width * a.BuildingArea.height;
                fieldCount[a.Type] = (fieldCount.TryGetValue(a.Type, out var fc) ? fc : 0) + a.Fields.Length;
                // 市街地の割合: 陸の格子のうち家の詰まりが 0.25 以上の所（空撮で半径 8 km の円の市街地は大都市 45〜85%・地方都市 20〜55%・山間 1〜9%・調べ 20261203-ac719603）
                // 島（辺境）は陸が狭く割合の目安が違う（水面が 6〜8 割・city-rail-form.md §7 FARN）ので数えない
                if (a.Place != AreaLayout.Market.Farn)
                {
                    var (bs, bn) = built.TryGetValue(a.Type, out var b) ? b : (0f, 0);
                    for (var y = 8f; y < AreaLayout.Height; y += 16f)
                        for (var x = 8f; x < AreaLayout.Width; x += 16f)
                            if (a.SeaDepth(x, y) < -8f) { bs += a.Urban(x, y) >= 0.25f ? 1f : 0f; bn++; }
                    built[a.Type] = (bs, bn);
                }
                if (a.RailEast.Any(q => new Rect(a.MallArea.x - 2f, a.MallArea.y - 2f, a.MallArea.width + 4f, a.MallArea.height + 4f).Contains(q))) mallRail++;
                foreach (var f in a.Fields) if (a.SeaDepth(f.center.x, f.center.y) > -10f) dryField++;
                foreach (var q in a.RoutePoints) if (a.SeaDepth(q.x, q.y) > -8f) wetRoute++;
                for (var i = 2; i <= 5; i++)
                    for (var j = 0; j < AreaLayout.Voices; j++)
                        if (j != i && Vector2.Distance(a.Pins[i], a.Pins[j]) < 22f) pinsClose++;
                mirrors.Add(a.Mirror);
                for (var i = 0; i < AreaLayout.Voices; i++)
                {
                    var p = a.Pins[i];
                    if (p.x < 0f || p.x > AreaLayout.Width || p.y < 0f || p.y > AreaLayout.Height) outside++;
                    for (var j = i + 1; j < AreaLayout.Voices; j++) if (a.Tags[i].Overlaps(a.Tags[j])) tagHits++;
                    foreach (var q in a.RouteDrawn) if (a.Tags[i].Overlaps(new Rect(q.x - 8f, q.y - 8f, 16f, 16f))) { covered++; ringHits++; }
                    foreach (var c in AreaLayout.Covered)
                    {
                        if (a.Tags[i].Overlaps(c)) { covered++; tagCovered++; }
                        if (new Rect(a.Pins[i].x - 14f, a.Pins[i].y - 14f, 28f, 28f).Overlaps(c)) { covered++; pinCovered++; }
                        if (new Rect(a.Marks[i].x - 14f, a.Marks[i].y - 14f, 28f, 28f).Overlaps(c)) { covered++; markCovered++; }
                    }
                }
                // 声の地点: 海岸道路は岸の近く、峠道は道の上、街の 4 つは陸の上
                var coast = a.SeaDepth(a.Pins[6].x, a.Pins[6].y);
                if (!a.Inland && (coast < -48f || coast > 6f)) coastFar++;
                if (Distance(a.Pins[0], a.Highway) > 63f) passFar++;
                // 地物から置いた印は線の上（起伏で上に写る分を見込む）
                if (Distance(a.Marks[0], a.Highway) > 45f || Distance(a.Marks[1], a.RailWest) > 45f || Distance(a.Marks[6], a.CoastRoad) > 16f) { markFar++; if (farDetail.Count < 6) farDetail.Add(seed + "/" + area + " " + a.Type + " " + Distance(a.Marks[0], a.Highway).ToString("0") + "・" + Distance(a.Marks[1], a.RailWest).ToString("0") + "・" + Distance(a.Marks[6], a.CoastRoad).ToString("0") + " 印" + a.Marks[0] + a.Marks[1] + a.Marks[6]); }
                for (var i = 0; i < AreaLayout.Voices; i++) tagReach = Mathf.Max(tagReach, Vector2.Distance(a.Tags[i].center, a.Pins[i]));
                // 川の上流は街へ向かって一方向に進む（折り返すと輪や三角に見える）
                var end = a.RiverUpper[a.RiverUpper.Length - 1].x;
                if (a.Mirror ? a.RiverUpper.Min(q => q.x) < end - 25f : a.RiverUpper.Max(q => q.x) > end + 25f) backtrack++;
                for (var i = 2; i <= 5; i++) if (a.SeaDepth(a.Pins[i].x, a.Pins[i].y) > 0f) wet++;
            }
            if (mirrors.Count < 2) allSameMirror++;
        }
        var ms = (DateTime.Now - t0).TotalMilliseconds / (made * 3);
        Ok("サービスエリア: 同じ種と州なら同じ配置", notSame == 0, notSame + " 件");
        Ok("サービスエリア: 電波の段・家の多さを変えても地形・声の地点・木の種が動かない", moved == 0, moved + " 件");
        Ok("サービスエリア: 段 4 では基地局が平均 3 本以上増える", extras >= made * 3, (extras / (float)made).ToString("0.0") + " 本");
        Ok("サービスエリア: 種を変えても州が同じなら同じ市場の型と同じ形（地図の種類は市場の型から）", noVary == 0, noVary + " 件");
        var perKind = shapes.GroupBy(x => x.Item1).Select(g => g.Key + " " + g.Count()).ToArray();
        Ok("サービスエリア: 6 州が 6 つの市場の型で、形がみな違う", shapes.Count == 6 && shapes.Select(x => x.Item1).Distinct().Count() == 6, string.Join("・", perKind));
        Ok("サービスエリア: 声の札が絵の中", outside == 0, outside + " 件");
        Ok("サービスエリア: 状態の札どうしが重ならない", tagHits == 0, tagHits + " 件");
        Ok("サービスエリア: 声の札・印・状態の札が凡例と「模式図」の札と地下の経路の丸に掛からない", covered == 0, covered + " 件（丸 " + ringHits + "・札 " + tagCovered + "・番号 " + pinCovered + "・印 " + markCovered + "）");
        Ok("サービスエリア: 川の上流が街の手前で折り返さない", backtrack == 0, backtrack + " 件");
        Ok("サービスエリア: 海岸道路の声が岸から 48px 以内の陸", coastFar == 0, coastFar + " 件");
        Ok("サービスエリア: 峠道の声が道から 63px 以内（線の 18px 上＋起伏で持ち上がる分）", passFar == 0, passFar + " 件");
        Ok("サービスエリア: 峠道・山側の線路・海岸道路の印がその線の上", markFar == 0, markFar + " 件 " + string.Join(" ／ ", farDetail));
        Ok("サービスエリア: 状態の札が番号札から 140px 以内", tagReach <= 140f, "最大 " + tagReach.ToString("0") + "px");
        Ok("サービスエリア: 街の 4 つの声が陸の上", wet == 0, wet + " 件");
        Ok("サービスエリア: 6 州の海の向きが全部同じになる種が 10% 以下", allSameMirror <= AreaSeeds / 10, allSameMirror + " / " + AreaSeeds);
        Ok("サービスエリア: 配置 1 つを作る時間が 20ms 以下", ms <= 20, ms.ToString("0.0") + "ms");
        float Share(AreaLayout.Kind k) => built.TryGetValue(k, out var v) && v.n > 0 ? v.sum / v.n : 0f;
        Ok("サービスエリア: 市街地が陸に占める割合が大都市 6 割以上・地方都市 2〜5 割・山間 1 割未満", Share(AreaLayout.Kind.Metro) >= 0.6f && Share(AreaLayout.Kind.Town) >= 0.2f && Share(AreaLayout.Kind.Town) <= 0.5f && Share(AreaLayout.Kind.Valley) < 0.1f,
            "大都市 " + Share(AreaLayout.Kind.Metro).ToString("0%") + "・地方都市 " + Share(AreaLayout.Kind.Town).ToString("0%") + "・山間 " + Share(AreaLayout.Kind.Valley).ToString("0%"));
        Ok("サービスエリア: 鉄道網が区分で違う（都心は環状線と私鉄 2 本と地下鉄 2 本・近郊は私鉄 2 本・駅はどちらも 6 以上・地方中核は支線と臨海線・地方は支線・地方都市はみな高速鉄道・山間は街外れの 1 駅だけ）・網の線路は海に入らない", metroNet == metroAll && townBranch == townAll && townHigh == townAll && valleyOff == valleyAll && railWet == 0,
            "大都市 " + metroNet + "/" + metroAll + "・地方都市の支線 " + townBranch + "/" + townAll + "（高速鉄道 " + townHigh + "）・山間 " + valleyOff + "/" + valleyAll + "・海に入る線 " + railWet);
        Ok("サービスエリア: 山間（VALE）の州は海に面さない内陸の谷", valeAll > 0 && valeSea == 0, "海のある州 " + valeSea + "/" + valeAll);
        Ok("サービスエリア: 州の区分が 3 つとも出る（ソム州は大都市）", kinds.Count == 3 && somNotMetro == 0, string.Join("・", kinds.OrderBy(x => x.Key).Select(x => x.Key + " " + x.Value)) + "・ソム州の外れ " + somNotMetro);
        var metro = downtown[AreaLayout.Kind.Metro] / (AreaSeeds * 2 + kinds.GetValueOrDefault(AreaLayout.Kind.Metro));
        var town = downtown[AreaLayout.Kind.Town] / kinds[AreaLayout.Kind.Town];
        var valley = downtown[AreaLayout.Kind.Valley] / kinds[AreaLayout.Kind.Valley];
        Ok("サービスエリア: ビル街は大都市 > 地方都市 > 山間", metro > town && town > valley, "平均の面積 " + metro.ToString("0") + "・" + town.ToString("0") + "・" + valley.ToString("0"));
        Ok("サービスエリア: 田畑は地方都市と山間に多い", fieldCount[AreaLayout.Kind.Town] > kinds[AreaLayout.Kind.Town] * 2 && fieldCount[AreaLayout.Kind.Valley] > kinds[AreaLayout.Kind.Valley], "地方都市 " + fieldCount[AreaLayout.Kind.Town] + "・山間 " + fieldCount[AreaLayout.Kind.Valley] + "・大都市 " + fieldCount[AreaLayout.Kind.Metro]);
        Lines.Add("区分: " + string.Join("　", new long[] { 4242, 777 }.Select(sd => sd + " " + string.Join("・", Enumerable.Range(0, 6).Select(ar => AreaLayout.MarketOf(ar))))));
        Ok("サービスエリア: 線路がモールを貫かない", mallRail == 0, mallRail + " 件");
        Ok("サービスエリア: 田畑と地下の経路が陸の上", dryField == 0 && wetRoute == 0, "田畑 " + dryField + "・経路 " + wetRoute);
        Ok("サービスエリア: 街の 4 つの番号札がほかの番号札から 22px 以上", pinsClose == 0, pinsClose + " 件");
    }

    private static float Distance(Vector2 p, Vector2[] line)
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

    // 2 種 × 2 州の地形と 2 種の島を 3D で描いて保存する。同じ種と州を描き直すと同じ絵
    private static void Render()
    {
        var shots = new (long Seed, int Area)[] { (4242, 2), (4242, 0), (777, 2), (777, 0), (4242, 5), (4242, 3) };
        var times = new List<string>();
        var assemble = new List<double>();
        // 1 枚目は JIT と GPU の初回の準備で塗りが 2 倍前後に延びる（初回の値は別に記録し、時間の判定は 2 枚目から）
        AreaTerrainView.Target(AreaLayout.For(1, 3, 2, 1));
        Lines.Add($"初回: 塗りと線 {AreaTerrainBuilder.LastPaintCpuMs:0}ms・全体 {AreaTerrainView.LastBuildMs:0}ms");
        Color32[] first = null;
        foreach (var (seed, area) in shots)
        {
            var layout = AreaLayout.For(seed, area, 2, 1);
            var rt = AreaTerrainView.Target(layout);
            Ok("サービスエリアの地形を組める（種 " + seed + "・州 " + area + "）", rt != null);
            if (rt == null) return;
            times.Add(seed + "/" + area + " " + AreaTerrainView.LastBuildMs.ToString("0") + "ms");
            var steps = AreaTerrainBuilder.LastPaintSteps;
            Lines.Add($"内訳 {seed}/{area}: 組む {AreaTerrainView.LastAssembleMs:0}ms（地表の絵 {AreaTerrainBuilder.LastPaintMs:0}ms：塗り {steps[0]:0}・混雑 {steps[1]:0}・線 {steps[2]:0}・転送 {steps[3]:0}）・全体 {AreaTerrainView.LastBuildMs:0}ms・{AreaTerrainBuilder.LastCity}");
            assemble.Add(AreaTerrainBuilder.LastPaintCpuMs);
            var px = Save(rt, $"area-{seed}-{area}.png");
            if (seed == 4242 && area == 2) first = px;
        }
        Ok("サービスエリア: 地表の塗りと線（転送を除く）が Editor で 1 つ 350ms 以下", assemble.All(ms => ms <= 350), string.Join("・", assemble.Select(ms => ms.ToString("0") + "ms")));
        var redo = AreaTerrainView.Target(AreaLayout.For(4242, 2, 2, 1));
        var again = Save(redo, "area-4242-2-again.png");
        Ok("サービスエリア: 同じ種と州を描き直すと同じ絵", Diff(first, again) == 0, "違う画素 " + Diff(first, again));
        var other = Load("area-777-2.png");
        // 街の形は種で変えない（人の答え 20261204-97fb2729）。4242/2 と 777/2 はどちらも山間
        Ok("サービスエリア: 種が違っても区分と州が同じなら同じ絵", Diff(first, other) == 0, "違う画素 " + Diff(first, other));
        var state = Load("area-4242-0.png");
        Ok("サービスエリア: 州が違うと絵が違う", Diff(first, state) > first.Length / 10, "違う画素 " + Diff(first, state));

        // 全国地図の平らな地形図の重ね絵（人の答え 20261206-4908b61b の A）。島の形はどの対局も同じなので場は 1 回だけ数える
        var palette = new MapTerrain.Palette();
        ColorUtility.TryParseHtmlString("#29485a", out palette.Shade);
        ColorUtility.TryParseHtmlString("#fff9e9", out palette.Light);
        ColorUtility.TryParseHtmlString("#e2d5b6", out palette.High);
        ColorUtility.TryParseHtmlString("#9e9ea2", out palette.Urban);
        ColorUtility.TryParseHtmlString("#34343c", out palette.Town);
        // 時間は回によってぶれる（216〜649ms）ので 3 回測って最小を取る
        double field = double.MaxValue, paint = double.MaxValue;
        for (var k = 0; k < 3; k++)
        {
            MapTerrain.Forget();
            MapTerrain.HeightAt(Vector2.zero);
            MapTerrain.Texture(palette);
            field = Math.Min(field, MapTerrain.LastFieldMs);
            paint = Math.Min(paint, MapTerrain.LastPaintMs);
        }
        var terrain = MapTerrain.Texture(palette);
        // 絵は読めない形で持つので、写してから保存する
        var copy = RenderTexture.GetTemporary(terrain.width, terrain.height, 0, RenderTextureFormat.ARGB32);
        Graphics.Blit(terrain, copy);
        Save(copy, "terrain.png");
        RenderTexture.ReleaseTemporary(copy);
        var openMs = _firstOpenMs + field + paint + _warmOpenMs;
        times.Add($"全国地図を初めて開く準備 {openMs:0}ms（形 {_firstOpenMs:0}・地形図の場 {field:0}・地形図の絵 {paint:0}・組み立て {_warmOpenMs:0}）");
        Ok("全国地図: 初めて開く準備（形・組み立て・地形図）が Editor で 300ms 以下", openMs <= 300, openMs.ToString("0") + "ms");
        Ok("全国地図: 同じ配色なら地形図を作り直さない", MapTerrain.Texture(palette) == terrain);
        Lines.Add("時間: " + string.Join("・", times));
    }

    private static readonly Dictionary<string, Color32[]> Saved = new Dictionary<string, Color32[]>();

    private static Color32[] Save(RenderTexture rt, string name)
    {
        var previous = RenderTexture.active;
        RenderTexture.active = rt;
        var tex = new Texture2D(rt.width, rt.height, TextureFormat.RGBA32, false);
        tex.ReadPixels(new Rect(0, 0, rt.width, rt.height), 0, 0);
        tex.Apply();
        RenderTexture.active = previous;
        File.WriteAllBytes(Path.Combine(_out, name), tex.EncodeToPNG());
        var px = tex.GetPixels32();
        UnityEngine.Object.DestroyImmediate(tex);
        Saved[name] = px;
        return px;
    }

    private static Color32[] Load(string name) => Saved[name];

    private static int Diff(Color32[] a, Color32[] b)
    {
        if (a == null || b == null || a.Length != b.Length) return int.MaxValue;
        var n = 0;
        for (var i = 0; i < a.Length; i++)
            if (Mathf.Abs(a[i].r - b[i].r) + Mathf.Abs(a[i].g - b[i].g) + Mathf.Abs(a[i].b - b[i].b) > 12) n++;
        return n;
    }
}

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

public sealed class MapView
{
    private const int SelectionMilliseconds = 200;
    private const int PageTurnMilliseconds = 200;
    private const float WideScale = 480f / 652f;
    // 広い紙のとき地図の枠は絵の縮めた高さに合わせ（上下に空き帯を出さない）、右の紙の上端に揃える（画面の掃き出し N4）。Map.uss の .map__stage--wide と同じ値
    private const float StageTop = 88f;
    private const float StageHeight = 394f;
    private const float WideStageTop = 88f;
    private const float WideStageHeight = 298f;

    // 地図の議題と帯と値の入力元（画面を組む前に 1 つ選ぶ）。本編は MeetingController.PendingMapTopic と本編の帯と今の世界、序章は台本の議題と序章の帯（世界は読まず値は「—」）。
    public sealed class MapSource
    {
        public static readonly MapSource Meeting = new MapSource
        {
            Topic = () => MeetingController.PendingMapTopic,
            SetTopic = topic => MeetingController.PendingMapTopic = topic,
            Header = () => AppHeader.BuildMap("map"),
            World = () => GameRun.ReadWorld,
        };

        public Func<WorldState> World;
        public Func<string> Topic;
        public Action<string> SetTopic;
        public Func<VisualElement> Header;
        // 議題の番号の札（序章の固定の値）。null は本編の番号（期から引く）
        public string AgendaTag;
        // 全国集計の押しを出さない（序章の地図）。本編は出す
        public bool NationalOff;
    }

    private readonly MapSource _source;

    private readonly VisualElement _root;
    private readonly Dictionary<int, Label> _agendaTags = new Dictionary<int, Label>();

    private VisualElement _header;
    private VisualElement _stage;
    private VisualElement _world;
    private RegionOutline _outline;
    private StateFill _fill;
    // 平らな地形図（人の答え 20261206-4908b61b の A）: 陸と海岸・州境はベクタ、陰影と市街地は MapTerrain の絵
    private LandLayer _land;
    private LandLayer _lines;
    private VisualElement _relief;
    private static MapTerrain.Palette _terrain;
    private static Color _landColor, _coastColor, _borderColor, _roadMinorColor;
    private readonly List<Rect> _nameRects = new List<Rect>();
    private Button _isle;
    private Silhouette _isleFigure;
    private VisualElement _panel;
    private VisualElement _panelShadow;
    private VisualElement _compact;
    private VisualElement _wide;
    private Label _name;
    private Label _branch;
    private Label _figHead;
    private Button _reportEntry;
    private Button _meetingTopicButton;
    private VisualElement _compactNational;
    private Button _overviewTab;
    private Button _reportTab;
    private VisualElement _fig;
    private Silhouette _figSilhouette;
    private VisualElement _figTower;
    private VisualElement _figBandHost;
    private VisualElement _figList;
    private Label _figCoverage;
    private VisualElement _bodyHost;
    private VisualElement _bodyPage;
    private VisualElement _president;
    // 既定はベレ州（開幕の新聞「ベレ州で4社目の免許」）
    private int _selectedIndex = 2;
    private int _figTowerLevel = -1;
    private Face _face;
    private AreaView _area;
    private MotionFlag _bodyTurning;
    private MotionFlag _detailTurning;
    private bool _detail;

    private enum Face { Overview, Report, National }

    // 赤と緑は危機の指標だけ（docs/showcase/play-intent.md）。地形の緑とも見分けられるよう、砂色から青灰へ濃くする（タスク 20261013-f47978c2）
    // 色は Map.uss の .map の変数（役 data-seq-*）から読む（20261123-9700ab78）
    private static readonly Color[] QualityColors = new Color[5];
    private static Color _pen, _silhouetteLine, _hoverTint;

    // 会社の印と色の鍵（WorldNames.Companies と同じ並び・0 が自社）。Core は自社と他社 6 社で、動く社はシードで変わる
    private static readonly string[] CompanyKeys = WorldNames.CompanyKeys;
    private static MapGeometry.Layout Geometry => MapGeometry.Current;
    // 旧の形（PNG の絵）の札（幅は州名の字数×13＋57（太字の実測は 1 字 約13px）・高さ18。「自社 8%」まで 1 行に入れる）は h2-map3-deco の建物・木・山と重ならない位置を画像の透明度で測って決めた。凡例（y 358〜）にも掛からない。
    // 種で作った形では NameAt が鉄塔・ほかの札・枠と重ならない所を選ぶ
    private static readonly Dictionary<string, Vector2> NameOffset = new Dictionary<string, Vector2>
    {
        { "sumie", new Vector2(-83.8f, -81.2f) }, { "kitaho", new Vector2(-68f, 40f) }, { "kirimo", new Vector2(-56f, 28f) },
        { "howa", new Vector2(-30f, 28f) }, { "towa", new Vector2(-56f, 28f) }, { "seio", new Vector2(-50f, 28f) },
        { "minato", new Vector2(-88f, -74f) }, { "sango", new Vector2(-71.4f, -79.2f) }
    };

    private const int BusyUtilizationPct = MapRegions.BusyUtilizationPct;
    // 都市の記号の径・州名の字の幅（太字 14px の実測で 1 字 14px・数字と空白は約 7.5px）と左右の余白・高さ（記号の径は Map.uss の .map__city と同じ値。州名の札の高さはここから札に直に入れる）
    private const float CityMark = 12f, NameGlyph = 14f, ValueGlyph = 7.6f, NamePad = 8f, NameHeight = 20f;

    private sealed class Region
    {
        public readonly int Index;
        public readonly MapRegions.Area Area;
        public MapRegions.Values Values;
        public readonly List<RegionHit> Hits = new List<RegionHit>();
        public VisualElement Mast;
        public VisualElement BusyIcon;
        public VisualElement PlanIcon;

        public Region(int index, MapRegions.Area area)
        {
            Index = index;
            Area = area;
        }

        public string Slug => Area.Slugs[0];
        // 地図の札は州の名前に、稟議と新聞が使う地域の名前（WorldNames.Markets）を添える。同じ場所に 2 つの名前があり、稟議・新聞と地図がつながらなかった（桜井さんレビュー 20261209-dcd364c5 の画面 7）
        public string Name => Area.Name + " · " + WorldNames.Markets[Area.Market];
        public Vector2[][] Shapes
        {
            get
            {
                var shapes = new List<Vector2[]>();
                foreach (var slug in Area.Slugs) shapes.AddRange(MapGeometry.Current.Drawn[slug]);
                return shapes.ToArray();
            }
        }
        public bool IsIsland => Slug == "suzuna";
        public bool Busy => Values != null && Values.UtilizationPct >= BusyUtilizationPct;
        public bool HasPlan => Values != null && Values.Plans.Count > 0;
        public int Level
        {
            get
            {
                return MapRegions.CoverageLevel(Values);
            }
        }
        public Color Color => QualityColors[Level];
    }

    private readonly Region[] Regions = BuildRegions();

    private static Region[] BuildRegions()
    {
        var regions = new Region[MapRegions.Areas.Length];
        for (var i = 0; i < regions.Length; i++) regions[i] = new Region(i, MapRegions.Areas[i]);
        return regions;
    }

    private void ReadColors()
    {
        for (var i = 0; i < QualityColors.Length; i++)
        {
            var level = i;
            UiRole.Watch(_root, "--map-q" + i, c => { QualityColors[level] = c; LaterMarks(); });
        }
        UiRole.Watch(_root, "--map-pen", c => { _pen = c; _outline?.MarkDirtyRepaint(); });
        UiRole.Watch(_root, "--map-silhouette-line", c => _silhouetteLine = c);
        UiRole.Watch(_root, "--map-hover", c => _hoverTint = c);
        // 地形図の色（Map.uss の --map-land 〜 --map-town）
        UiRole.Watch(_root, "--map-land", c => { _landColor = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-coast", c => { _coastColor = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-border", c => { _borderColor = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-road-minor", c => { _roadMinorColor = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-relief-shade", c => { _terrain.Shade = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-relief-light", c => { _terrain.Light = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-high", c => { _terrain.High = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-urban", c => { _terrain.Urban = c; LaterTerrain(); });
        UiRole.Watch(_root, "--map-town", c => { _terrain.Town = c; LaterTerrain(); });
    }

    private static void Trace(Painter2D painter, Vector2[] points, Vector2 offset, float scale)
    {
        painter.BeginPath();
        painter.MoveTo(offset + points[0] * scale);
        for (var i = 1; i < points.Length; i++) painter.LineTo(offset + points[i] * scale);
        painter.ClosePath();
    }

    private static bool Inside(Vector2 point, Vector2[] polygon)
    {
        var inside = false;
        for (int i = 0, j = polygon.Length - 1; i < polygon.Length; j = i++)
        {
            var a = polygon[i];
            var b = polygon[j];
            if ((a.y > point.y) != (b.y > point.y) && point.x < (b.x - a.x) * (point.y - a.y) / (b.y - a.y) + a.x)
                inside = !inside;
        }
        return inside;
    }

    // 州の形で押せる。マウスを載せたときの全面の色は HoverTint が長方形で塗るので、ここで消して形どおりに薄く明るくする（州の地は地形図が持つ）
    private sealed class RegionHit : Button
    {
        private readonly Vector2[][] _shapes;
        private bool _over;

        public RegionHit(Action onClick, Vector2[][] shapes) : base(onClick)
        {
            _shapes = shapes;
            generateVisualContent += Paint;
            RegisterCallback<PointerOverEvent>(_ => SetOver(true));
            RegisterCallback<PointerOutEvent>(_ => SetOver(false));
        }

        public override bool ContainsPoint(Vector2 localPoint)
        {
            foreach (var shape in _shapes)
                if (Inside(localPoint, shape)) return true;
            return false;
        }

        private void SetOver(bool over)
        {
            style.backgroundColor = StyleKeyword.Null;
            style.unityBackgroundImageTintColor = StyleKeyword.Null;
            _over = over;
            MarkDirtyRepaint();
        }

        private void Paint(MeshGenerationContext context)
        {
            if (!_over) return;
            var painter = context.painter2D;
            var hover = _hoverTint;
            hover.a *= 0.3f;
            painter.fillColor = hover;
            foreach (var shape in _shapes)
            {
                Trace(painter, shape, Vector2.zero, 1f);
                painter.Fill();
            }
        }
    }

    // 道: 細い線で、わずかに曲げて引く（まっすぐな線は鉄塔どうしの回線に見えた・Sol の検収 sol-map11）
    private static void Roads(Painter2D painter)
    {
        if (Geometry.Roads.Count == 0) return;
        void Path()
        {
            painter.BeginPath();
            foreach (var (a, b) in Geometry.Roads)
            {
                var bend = ((Mathf.Abs(a.x * 12.9898f + b.y * 78.233f) % 1f) - 0.5f) * 0.16f;
                var mid = (a + b) / 2f + new Vector2(a.y - b.y, b.x - a.x) * bend;
                painter.MoveTo(a);
                painter.QuadraticCurveTo(mid, b);
            }
            painter.Stroke();
        }
        // 縁取りの太い道は下地が強すぎ、電波の図より街道の地図に見えた（Sol の比較 sol-cmp）。細い 1 本にする
        painter.strokeColor = _roadMinorColor;
        painter.lineWidth = 1f;
        Path();
    }

    // 陸の地色（Fill）か、海岸と州境の線（Lines）。陰影の絵（MapTerrain）を挟んで下と上に 1 枚ずつ敷く
    private sealed class LandLayer : VisualElement
    {
        private readonly bool _lines;
        // 海岸線（島の外形）と州境（ほかの州と接する辺。1 つの州に束ねた 2 区画の間は引かない）
        private static List<Vector2[]> _coasts;
        private static List<(Vector2 A, Vector2 B)> _borders;

        public LandLayer(bool lines)
        {
            _lines = lines;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        // 辺の両端が同じ州境の線の上にある
        public static bool IsBorder(Vector2 a, Vector2 b)
        {
            Measure();
            foreach (var (p, q) in _borders)
                if (Near(a, p, q) && Near(b, p, q)) return true;
            return false;
        }

        private static bool Near(Vector2 x, Vector2 p, Vector2 q)
        {
            var pq = q - p;
            var t = Mathf.Clamp01(Vector2.Dot(x - p, pq) / Mathf.Max(pq.sqrMagnitude, 1e-4f));
            return Vector2.Distance(x, p + pq * t) < 1f;
        }

        private static void Measure()
        {
            if (_borders != null) return;
            var areas = MapRegions.Areas.Where(a => a.Slugs[0] != "suzuna").Select(a => a.Slugs.SelectMany(slug => Geometry.Drawn[slug]).ToList()).ToList();
            _coasts = Geometry.Coasts?.ToList();
            _borders = new List<(Vector2, Vector2)>();
            var edges = new List<(Vector2, Vector2)>();
            for (var k = 0; k < areas.Count; k++)
                foreach (var shape in areas[k])
                    for (var i = 0; i < shape.Length; i++)
                    {
                        var a = shape[i];
                        var b = shape[(i + 1) % shape.Length];
                        var mid = (a + b) / 2f;
                        var border = areas.Where((_, other) => other != k).Any(other => other.Any(o => MapGeometry.EdgeDistance(mid, o) < 0.6f));
                        // 州境は両側の州から 1 回ずつ見つかるので、番号の小さい州の側だけ取る
                        if (border && !areas.Take(k).Any(other => other.Any(o => MapGeometry.EdgeDistance(mid, o) < 0.6f))) _borders.Add((a, b));
                        else if (!border) edges.Add((a, b));
                    }
            // 外形の無い旧の形は、州境でない辺を海岸にする
            if (_coasts == null) _coasts = edges.Select(e => new[] { e.Item1, e.Item2 }).ToList();
        }

        private void Paint(MeshGenerationContext context)
        {
            if (_landColor.a <= 0f) return;
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            painter.lineCap = LineCap.Round;
            if (!_lines)
            {
                painter.fillColor = _landColor;
                // 陸は島の外形で 1 回に塗る（州ごとに塗ると隣どうしの縁のにじみが州境に細い直線の継ぎ目として残った・Sol の検収 sol-border）。外形の無い旧の形は州ごと
                if (Geometry.Coasts != null)
                {
                    foreach (var shape in Geometry.Coasts)
                    {
                        Trace(painter, shape, Vector2.zero, 1f);
                        painter.Fill();
                    }
                    return;
                }
                foreach (var pair in Geometry.Shapes)
                {
                    if (pair.Key == "suzuna") continue;
                    foreach (var shape in pair.Value)
                    {
                        Trace(painter, shape, Vector2.zero, 1f);
                        painter.Fill();
                    }
                }
                foreach (var (at, r) in Geometry.Islets)
                {
                    painter.BeginPath();
                    painter.Arc(at, r, 0f, 360f);
                    painter.Fill();
                }
                return;
            }
            Measure();
            Roads(painter);
            // 海岸は細い実線、州境はさらに細い破線（実在のエリアマップ・地形図の県境の見え方。太い線は盤面の区切りに見えた・Sol の検収 sol-1）
            painter.strokeColor = _coastColor;
            painter.lineWidth = 1f;
            foreach (var coast in _coasts)
            {
                painter.BeginPath();
                painter.MoveTo(coast[0]);
                for (var i = 1; i < coast.Length; i++) painter.LineTo(coast[i]);
                if (coast.Length > 2) painter.ClosePath();
                painter.Stroke();
            }
            // 州境は濃い灰（実在のエリアマップの行政界・虎の巻 carrier-area-map-elements.md）。淡い灰の 1px・4px 刻みは陰影と道に紛れ、陸を押すとどの州か読めなかった
            // 破線の下に陸の色の細い縁を敷く（州を人口カバー率の段で塗ると、紺の州どうしの境が濃い灰の破線では沈んだ・Sol の検収 20261207-d4d198db）
            painter.strokeColor = new Color(_landColor.r, _landColor.g, _landColor.b, 0.7f);
            painter.lineWidth = 2.5f;
            painter.BeginPath();
            foreach (var (a, b) in _borders) { painter.MoveTo(a); painter.LineTo(b); }
            painter.Stroke();
            painter.strokeColor = _borderColor;
            painter.lineWidth = 1.25f;
            painter.lineCap = LineCap.Butt;
            painter.BeginPath();
            const float Dash = 5f, Gap = 3f;
            var phase = 0f;
            foreach (var (a, b) in _borders)
            {
                var length = Vector2.Distance(a, b);
                var dir = (b - a) / Mathf.Max(length, 1e-4f);
                for (var t = -phase; t < length; t += Dash + Gap)
                {
                    var from = Mathf.Max(t, 0f);
                    var to = Mathf.Min(t + Dash, length);
                    if (to > from) { painter.MoveTo(a + dir * from); painter.LineTo(a + dir * to); }
                }
                phase = (phase + length) % (Dash + Gap);
            }
            painter.Stroke();
            if (Geometry.IsletShapes != null) return;
            painter.strokeColor = _coastColor;
            painter.lineWidth = 1f;
            foreach (var (at, r) in Geometry.Islets)
            {
                painter.BeginPath();
                painter.Arc(at, r, 0f, 360f);
                painter.Stroke();
            }
        }
    }

    // 自社の電波が届く所（判断 20261206-1a767a57 の案 1）。地図面を升目に分け、州ごとに人の密度の高い升から順に塗り、塗った升の人の和が州の人口カバー率に届いたら止める。
    // 人の多い所から先に届く（nPerf の実測で 3 社とも人口カバー率が面積カバー率より 14〜23 ポイント高い・@IT 2026-10）
    private sealed class CoverageLayer : VisualElement
    {
        // 升目の大きさ（画素）。塗りは升目の絵を地図面いっぱいに引き伸ばし、間を滑らかにつないで縁を丸める（四角い升のまま描くと陣取りの盤に見えた・Sol の検収 sol-map2）
        private const int Cell = 2;
        private const float Base = 0.02f;
        // 州ごとに人の多い順に並べた升（形はどの対局も同じなので 1 回だけ並べる）
        private readonly List<(int X, int Y, float People)>[] _cells;
        // 陸の升（ぼかした塗りを海へはみ出させない）
        private readonly bool[] _land;
        // 前に地図を開いたときに塗った升（0〜1）。次に開いたとき、増えた升にピンクが広がって見えるようにする（桜井さんレビュー: 基地局を建てても塗りが黙って変わるだけでは、ご褒美が見えない・判断 20261206-1a767a57 の案 1「色が広がるのが見える」）
        private static float[] _seen;
        // _seen を覚えた対局（別の対局・新しく始めた対局の塗りとは比べない）
        private static long _seenSeed;
        private bool _glowDone;
        // 次の塗り直しで、前に見たときから広がった所を光らせる（サービスエリアの画面は閉じても捨てないので、開くたびに呼ぶ・レビュー rev-blue P2）
        public void ArmGlow() => _glowDone = false;
        private readonly VisualElement _glow;
        private Texture2D _glowTexture;
        // 最後に光らせた升の数（AreaSeedCheck が読む）
        public int LastNewCells;
        // 光らせる長さ（描き始めて 0.4 秒待ってから 1.2 秒で消す。目で拾える長さで、操作は止めない）
        public const int GlowDelayMs = 400, GlowFadeMs = 1200;
        private readonly int _width = Mathf.CeilToInt(MapGeometry.PlaneWidth / Cell);
        private readonly int _height = Mathf.CeilToInt(MapGeometry.PlaneHeight / Cell);
        private Texture2D _texture;

        public CoverageLayer(Region[] regions)
        {
            pickingMode = PickingMode.Ignore;
            RegisterCallback<DetachFromPanelEvent>(_ => { Release(); ReleaseGlow(); });
            _glow = new VisualElement { pickingMode = PickingMode.Ignore };
            _glow.AddToClassList("map__art");
            Add(_glow);
            var geometry = MapGeometry.Current;
            var random = new System.Random(MapGeometry.Mix(20261206, 0x636f));
            _cells = new List<(int, int, float)>[regions.Length];
            _land = new bool[_width * _height];
            for (var r = 0; r < regions.Length; r++)
            {
                var region = regions[r];
                _cells[r] = new List<(int, int, float)>();
                if (region.IsIsland) continue;
                // 町は島の家並みと同じ（MapGeometry.Towns）。都市ほど人が多く広い
                var towns = geometry.Towns.Where(t => region.Area.Slugs.Contains(t.Slug)).Select(t => (At: t.At, Weight: t.Size, Spread: 6f + 16f * t.Size)).ToList();
                foreach (var shape in region.Shapes)
                {
                    var min = shape[0]; var max = shape[0];
                    foreach (var q in shape) { min = Vector2.Min(min, q); max = Vector2.Max(max, q); }
                    for (var y = Mathf.Max(0, (int)(min.y / Cell)); y <= Mathf.Min(_height - 1, (int)(max.y / Cell)); y++)
                        for (var x = Mathf.Max(0, (int)(min.x / Cell)); x <= Mathf.Min(_width - 1, (int)(max.x / Cell)); x++)
                        {
                            var at = new Vector2((x + 0.5f) * Cell, (y + 0.5f) * Cell);
                            // 州の内外は地形図の州の升目で引く（州境を折って点が増えた多角形で升ごとに判定すると、地図を初めて開く準備が 300ms を超えた）。2 区画の州は外枠が重なるので、入れた升は飛ばす
                            if (MapTerrain.AreaAt(at) != r || _land[y * _width + x]) continue;
                            var people = Base * (1f + (float)random.NextDouble());
                            foreach (var (town, weight, spread) in towns)
                                people += weight * Mathf.Exp(-(town - at).sqrMagnitude / (2f * spread * spread));
                            // 人は平野に住む（山の高い所ほど少ない）
                            people *= 1f - 0.7f * MapTerrain.HeightAt(at);
                            // 升ごとの揺らぎ（実在のエリアマップは大きな色面の周りに細かな点や筋が散り、中に抜けが残る・虎の巻 carrier-area-map-elements.md。揺らぎが無いと町の回りの丸い塊になった）
                            people *= 0.45f + 1.1f * (float)random.NextDouble();
                            _cells[r].Add((x, y, people));
                            _land[y * _width + x] = true;
                        }
                }
                _cells[r].Sort((a, b) => b.People.CompareTo(a.People));
            }
        }

        public void Refresh(Region[] regions, Color fill)
        {
            var mask = new float[_width * _height];
            for (var r = 0; r < regions.Length; r++)
            {
                if (regions[r].IsIsland || regions[r].Values == null) continue;
                var mine = _cells[r];
                var goal = mine.Sum(c => c.People) * Mathf.Clamp01(regions[r].Values.CoverageBp / 10000f);
                var sum = 0f;
                foreach (var cell in mine)
                {
                    if (sum >= goal) break;
                    sum += cell.People;
                    mask[cell.Y * _width + cell.X] = 1f;
                }
            }
            // 縁をぼかしてから締め直す（升の階段が地形図の中で粗く見えた・Sol の検収 sol-1）
            mask = Blur(mask);
            var pixels = new Color32[_width * _height];
            var edges = new float[_width * _height];
            // 値の無い地図（序章）は覚えも比べもしない
            var known = regions.Any(r => !r.IsIsland && r.Values != null);
            if (_seen != null && _seenSeed != GameRun.MasterSeed) _seen = null;
            var glow = _glowDone || _seen == null || !known ? null : new Color32[_width * _height];
            LastNewCells = 0;
            for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                {
                    var i = y * _width + x;
                    var m = _land[i] ? mask[i] : 0f;
                    // 絵の行は下から上（地図面の y は上から下）
                    // ぼかした縁を締め直す（ぼかすだけでは霧のように薄まって届く所の端が読めなかった・Sol の検収 sol-5）
                    var edge = Mathf.SmoothStep(0f, 1f, Mathf.InverseLerp(0.3f, 0.6f, m));
                    edges[i] = edge;
                    if (edge > 0f) pixels[(_height - 1 - y) * _width + x] = new Color(fill.r, fill.g, fill.b, 0.55f * edge);
                    // 前に見たときに無かった所は、開いた直後は陸の色で覆い、消えるにつれてピンクが現れる（濃いピンクで光らせると周りもピンクで塗りムラに見え、どこが広がったか追えなかった・Sol の検収 sol-glow2）
                    if (glow != null && edge > 0.5f && _seen[i] < 0.5f)
                    {
                        glow[(_height - 1 - y) * _width + x] = new Color(_landColor.r, _landColor.g, _landColor.b, edge);
                        LastNewCells++;
                    }
                }
            if (known)
            {
                _seen = edges;
                _seenSeed = GameRun.MasterSeed;
            }
            if (!_glowDone)
            {
                _glowDone = true;
                if (LastNewCells > 0) Glow(glow);
            }
            Release();
            _texture = new Texture2D(_width, _height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _texture.SetPixels32(pixels);
            _texture.Apply(false, true);
            style.backgroundImage = new StyleBackground(_texture);
        }

        // 3×3 の平均
        private float[] Blur(float[] source)
        {
            var result = new float[source.Length];
            for (var y = 0; y < _height; y++)
                for (var x = 0; x < _width; x++)
                {
                    float sum = 0f; var count = 0;
                    for (var dy = -1; dy <= 1; dy++)
                        for (var dx = -1; dx <= 1; dx++)
                        {
                            int nx = x + dx, ny = y + dy;
                            if (nx < 0 || ny < 0 || nx >= _width || ny >= _height) continue;
                            sum += source[ny * _width + nx];
                            count++;
                        }
                    result[y * _width + x] = sum / count;
                }
            return result;
        }

        private void Glow(Color32[] pixels)
        {
            _glowTexture = new Texture2D(_width, _height, TextureFormat.RGBA32, false) { filterMode = FilterMode.Bilinear, wrapMode = TextureWrapMode.Clamp };
            _glowTexture.SetPixels32(pixels);
            _glowTexture.Apply(false, true);
            _glow.style.backgroundImage = new StyleBackground(_glowTexture);
            _glow.style.opacity = 1f;
            // 数え始めるのは地図の大きさが決まって描き始めてから（開いた直後は地図の組み立てで描画が止まり、0.25 秒後に始めると止まっている間に光り終えていた）
            void Fade() => _glow.schedule.Execute(() => _glow.experimental.animation.Start(1f, 0f, GlowFadeMs, (e, v) => e.style.opacity = v).OnCompleted(ReleaseGlow)).ExecuteLater(GlowDelayMs);
            if (_glow.layout.width > 0f) Fade();
            else
            {
                EventCallback<GeometryChangedEvent> ready = null;
                ready = _ =>
                {
                    _glow.UnregisterCallback(ready);
                    Fade();
                };
                _glow.RegisterCallback(ready);
            }
        }

        private void ReleaseGlow()
        {
            if (_glowTexture == null) return;
            _glow.style.backgroundImage = StyleKeyword.Null;
            UnityEngine.Object.Destroy(_glowTexture);
            _glowTexture = null;
        }

        private void Release()
        {
            if (_texture == null) return;
            style.backgroundImage = StyleKeyword.Null;
            UnityEngine.Object.Destroy(_texture);
            _texture = null;
        }
    }

    // 州を自社の人口カバー率の段の色（水色〜紺）で塗る。陰影の絵の下に敷く（人の書き足し 20261207-ec84099e「普通の全国地図は以前のように水色から紺色のカラースケールにしてほしい。分かりづらいから。」）
    private sealed class StateFill : VisualElement
    {
        private readonly Region[] _regions;

        public StateFill(Region[] regions)
        {
            _regions = regions;
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        private void Paint(MeshGenerationContext context)
        {
            var painter = context.painter2D;
            foreach (var region in _regions)
            {
                // 値の無い地図（序章）は塗らない（全州が最低の段に見えた・レビュー rev-blue P1）
                if (region.IsIsland || region.Values == null || region.Color.a <= 0f) continue;
                painter.fillColor = region.Color;
                foreach (var shape in region.Shapes)
                {
                    Trace(painter, shape, Vector2.zero, 1f);
                    painter.Fill();
                }
            }
        }
    }

    // サービスエリアの「全国」の絵（人の書き足し 20261207-ec84099e「ピンクはサービスエリアの全国地図においてほしいというつもりだった。」）。
    // 実在の各社のエリアマップと同じく、陸・陰影・自社の電波が届く所の塗り・海岸と州境と、州の都市と州名だけ（虎の巻 carrier-area-map-elements.md）。州名か陸を押すと pick(州の番号)。大きさは地図面（MapGeometry.PlaneWidth×PlaneHeight）
    public sealed class CoverageAtlas : VisualElement
    {
        private readonly Region[] _regions = BuildRegions();
        private readonly CoverageLayer _coverage;
        private readonly LandLayer _land, _lines;
        private readonly VisualElement _relief;
        private Color _fill;
        private bool _later;

        public CoverageAtlas(Action<int> pick)
        {
            pickingMode = PickingMode.Ignore;
            AddToClassList("map-atlas");
            var sheet = Resources.Load<StyleSheet>("Map/Map");
            if (sheet != null) styleSheets.Add(sheet);
            _land = new LandLayer(false);
            _land.AddToClassList("map__art");
            Add(_land);
            _relief = Ignored("map__art map__relief");
            Add(_relief);
            _coverage = new CoverageLayer(_regions);
            _coverage.AddToClassList("map__art");
            Add(_coverage);
            _lines = new LandLayer(true);
            _lines.AddToClassList("map__art");
            Add(_lines);
            foreach (var region in _regions)
            {
                if (region.IsIsland) continue;
                var index = region.Index;
                var hit = new RegionHit(() => pick(index), region.Shapes);
                hit.AddToClassList("map__btn");
                hit.AddToClassList("map__hit");
                Add(hit);
            }
            foreach (var region in _regions)
            {
                if (region.IsIsland) continue;
                var index = region.Index;
                var tower = Geometry.TowerBase[region.Slug];
                var mark = CityMark - region.Area.Market;
                var city = Ignored("map__city map__city--m" + region.Area.Market);
                Place(city, tower.x - mark / 2f, tower.y - mark / 2f);
                Add(city);
                var name = Button(region.Name, () => pick(index), "map__text map__name");
                name.style.width = region.Name.Length * NameGlyph + NamePad;
                name.style.height = NameHeight;
                Place(name, tower.x + mark / 2f + 2f, tower.y - NameHeight / 2f);
                Add(name);
            }
            UiRole.Watch(this, "--map-coverage", c => { _fill = c; Later(); });
            UiRole.Watch(this, "--map-land", c => { _landColor = c; Later(); });
            UiRole.Watch(this, "--map-coast", c => { _coastColor = c; Later(); });
            UiRole.Watch(this, "--map-border", c => { _borderColor = c; Later(); });
            UiRole.Watch(this, "--map-road-minor", c => { _roadMinorColor = c; Later(); });
            UiRole.Watch(this, "--map-relief-shade", c => { _terrain.Shade = c; Later(); });
            UiRole.Watch(this, "--map-relief-light", c => { _terrain.Light = c; Later(); });
            UiRole.Watch(this, "--map-high", c => { _terrain.High = c; Later(); });
            UiRole.Watch(this, "--map-urban", c => { _terrain.Urban = c; Later(); });
            UiRole.Watch(this, "--map-town", c => { _terrain.Town = c; Later(); });
        }

        // 最後に光らせた升の数（AreaSeedCheck が読む）
        public int LastNewCells => _coverage.LastNewCells;

        // 開くたび・期をまたいだときに今の値で塗り直す（前に開いたときから広がった所が光る）
        public void Refresh(WorldState world)
        {
            foreach (var region in _regions) region.Values = MapRegions.Of(world, region.Area.Market);
            _coverage.ArmGlow();
            Later();
        }

        // 色の変数は 1 つずつ届くので、描き直しは次のフレームに 1 回にまとめる（MapView.LaterMarks と同じ）
        private void Later()
        {
            if (_later) return;
            _later = true;
            schedule.Execute(() =>
            {
                _later = false;
                _land.MarkDirtyRepaint();
                _lines.MarkDirtyRepaint();
                if (_terrain.Ready) _relief.style.backgroundImage = new StyleBackground(MapTerrain.Texture(_terrain));
                if (_fill.a > 0f) _coverage.Refresh(_regions, _fill);
            });
        }
    }

    private sealed class RegionOutline : VisualElement
    {
        private Vector2[][] _shapes;

        public RegionOutline()
        {
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        public void SetShapes(Vector2[][] shapes)
        {
            _shapes = shapes?.Select(Tidy).ToArray();
            MarkDirtyRepaint();
        }

        // 海岸の側だけ 4px より近い点と 35° より鋭い角を間引く
        // （海岸の細かな点を太い線で引くと、継ぎ目ごとに枠の外へ点や突起がはみ出した。1.5px では残った・Sol の検収 sol-fix・sol-dots。州境の点まで間引くと破線と枠がずれた・sol-border）
        private static Vector2[] Tidy(Vector2[] shape)
        {
            var points = new List<(Vector2 At, bool Keep)>();
            for (var i = 0; i < shape.Length; i++)
            {
                var a = shape[i];
                var b = shape[(i + 1) % shape.Length];
                if (!LandLayer.IsBorder(a, b))
                {
                    if (points.Count == 0 || points[points.Count - 1].Keep || Vector2.Distance(points[points.Count - 1].At, a) >= 4f) points.Add((a, false));
                    continue;
                }
                points.Add((a, true));
            }
            for (var removed = true; removed && points.Count > 3;)
            {
                removed = false;
                for (var i = 0; i < points.Count; i++)
                {
                    if (points[i].Keep) continue;
                    var p = points[i].At;
                    if (Vector2.Angle(points[(i + points.Count - 1) % points.Count].At - p, points[(i + 1) % points.Count].At - p) >= 35f) continue;
                    points.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            // 州境の点も、1px 未満の点と 15° より鋭い折り返しだけは外す（太い線で引くと、そこから短い線が枠の外へ飛び出した・Sol の検収 sol-panel4・9。破線とのずれは 1px 未満）
            for (var removed = true; removed && points.Count > 3;)
            {
                removed = false;
                for (var i = 0; i < points.Count; i++)
                {
                    var p = points[i].At;
                    var before = points[(i + points.Count - 1) % points.Count].At;
                    var after = points[(i + 1) % points.Count].At;
                    if (Vector2.Distance(before, p) >= 1f && Vector2.Angle(before - p, after - p) >= 15f) continue;
                    points.RemoveAt(i);
                    removed = true;
                    break;
                }
            }
            return points.Select(x => x.At).ToArray();
        }

        private void Paint(MeshGenerationContext context)
        {
            if (_shapes == null) return;
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            foreach (var shape in _shapes)
            {
                // 選んだ州は細い線と薄い縁で囲むだけにする（塗ると電波のピンクがくすみ、太い縁は州を切り抜いて貼ったように見えた・Sol の検収 sol-state）
                Trace(painter, shape, Vector2.zero, 1f);
                painter.strokeColor = new Color(_pen.r, _pen.g, _pen.b, 0.18f);
                painter.lineWidth = 5f;
                painter.Stroke();
                painter.strokeColor = _pen;
                painter.lineWidth = 2f;
                painter.Stroke();
            }
        }
    }

    private sealed class Silhouette : VisualElement
    {
        private readonly Vector2 _inset;
        private Vector2[][] _shapes;
        private Color _fill;

        public Silhouette(float insetX, float insetY)
        {
            _inset = new Vector2(insetX, insetY);
            pickingMode = PickingMode.Ignore;
            generateVisualContent += Paint;
        }

        public void Set(Vector2[][] shapes, Color fill)
        {
            _shapes = shapes;
            _fill = fill;
            MarkDirtyRepaint();
        }

        private void Paint(MeshGenerationContext context)
        {
            if (_shapes == null) return;
            var min = new Vector2(float.MaxValue, float.MaxValue);
            var max = new Vector2(float.MinValue, float.MinValue);
            foreach (var shape in _shapes)
                foreach (var point in shape)
                {
                    min = Vector2.Min(min, point);
                    max = Vector2.Max(max, point);
                }
            var area = contentRect;
            var size = max - min;
            var scale = Mathf.Min((area.width - 2f * _inset.x) / size.x, (area.height - 2f * _inset.y) / size.y);
            var offset = area.center - (min + size * 0.5f) * scale;
            var painter = context.painter2D;
            painter.lineJoin = LineJoin.Round;
            foreach (var shape in _shapes)
            {
                Trace(painter, shape, offset, scale);
                painter.fillColor = _fill;
                painter.Fill();
                painter.strokeColor = _silhouetteLine;
                painter.lineWidth = 1.5f;
                painter.Stroke();
            }
        }
    }

    public VisualElement Root => _root;

    public MapView() : this(null) { }

    public MapView(MapSource source)
    {
        _source = source ?? MapSource.Meeting;
        _root = Box("map");
        WoodGrain.Apply(_root);
        ReadColors();
        ScreenTag.Mark(_root, 19, "架空国家の地図");
        _root.name = "mapView";
        var stylesheet = Resources.Load<StyleSheet>("Map/Map");
        if (stylesheet == null)
            Debug.LogWarning("MapView: Map.uss could not be loaded from Resources.");
        else
            _root.styleSheets.Add(stylesheet);
        // 詳細の窓の縁・角丸は共通部品（Parts.uss の .parts-window-frame・8433855e A-05）。Map.uss の後に足す
        Parts.AttachTokens(_root);
        Build();
    }

    public void Show()
    {
        _root.style.opacity = StyleKeyword.Null;
        _root.style.translate = StyleKeyword.Null;
        // 帯の金の札は組んだ時点の値で固まる。地図は MeetingController が使い回すので開くたびに入れ直す（rv-map-info 1）
        AppHeader.SetCash(_header, AppHeader.CashText());
        // 議題の番号は期で変わる。地図は使い回すので開くたびに今の期の番号にし、札の見え方も今の選びに合わせる（rv-map-info 6）
        RefreshMeetingTopic();
        // 州の値・全国集計の営業CFは閉じた期で変わる。組み直さないと閉期の後も前期の値が残る（R-01）
        LoadValues();
        RefreshMarks();
        // 開くたびに全国の面から始める（州は地図で選ぶ・判断 20261118-13895201 の A）。序章の地図は全国を出さない
        if (!_source.NationalOff && !_detail) _face = Face.National;
        if (!_bodyTurning && !_detailTurning) ApplySelection(false);
    }

    private Region Selected => Regions[_selectedIndex];

    private WorldState World => _source.World?.Invoke();

    private void LoadValues()
    {
        var world = World;
        foreach (var region in Regions) region.Values = MapRegions.Of(world, region.Area.Market);
    }

    // 州の塗り・鉄塔の色・混み合う印・計画の印を今の値にする
    private void RefreshMarks()
    {
        foreach (var region in Regions)
        {
            if (region.BusyIcon != null) region.BusyIcon.style.display = region.Busy ? DisplayStyle.Flex : DisplayStyle.None;
            if (region.PlanIcon != null) region.PlanIcon.style.display = region.HasPlan ? DisplayStyle.Flex : DisplayStyle.None;
        }
        _fill?.MarkDirtyRepaint();
        var island = Regions[Regions.Length - 1];
        _isleFigure?.Set(island.Shapes, island.Color);
    }

    // 色の変数は 1 つずつ解決の知らせが来るので、塗り直しは次のフレームに 1 回にまとめる（開くたびに電波の塗りを最大 7 回・テーマの切替で途中の配色の地形図を 1 枚ずつ作っていた・df48b2aa k1・k13）
    private bool _marksLater;
    private bool _terrainLater;

    private void LaterMarks()
    {
        if (_marksLater) return;
        _marksLater = true;
        _root.schedule.Execute(() => { _marksLater = false; RefreshMarks(); });
    }

    private void LaterTerrain()
    {
        if (_terrainLater) return;
        _terrainLater = true;
        _root.schedule.Execute(() => { _terrainLater = false; RefreshTerrain(); });
    }

    // 地形図の色（Map.uss の変数）がそろったら陸と線を描き、陰影の絵を敷く
    private void RefreshTerrain()
    {
        _land?.MarkDirtyRepaint();
        _lines?.MarkDirtyRepaint();
        if (_relief == null || !_terrain.Ready) return;
        _relief.style.backgroundImage = new StyleBackground(MapTerrain.Texture(_terrain));
    }

    // MeetingController が画面を捨てる前に呼ぶ（閉じるだけのときは呼ばない）
    public void Dispose()
    {
        _root.RemoveFromHierarchy();
    }

    private void Build()
    {
        _root.Clear();
        LoadValues();
        _header = _source.Header();
        _root.Add(_header);
        _root.Add(BuildStage());
        _panelShadow = Ignored("map__panel-shadow parts-window-frame__shadow");
        _root.Add(_panelShadow);
        _root.Add(BuildPanel());
        _root.Add(BuildFooter());
        ApplySelection(false);
    }

    private VisualElement BuildStage()
    {
        _stage = Box("map__stage");
        // 州の当たりや札でない所（海・地図の地）を押したら全国の面（州の当たりは自分の押しで州を選ぶ）
        _stage.RegisterCallback<ClickEvent>(evt =>
        {
            if (evt.target == _stage || evt.target == _world) ShowNational();
        });
        _world = Box("map__world");
        _land = new LandLayer(false);
        _land.AddToClassList("map__art");
        _world.Add(_land);
        _fill = new StateFill(Regions);
        _fill.AddToClassList("map__art");
        _world.Add(_fill);
        _relief = Ignored("map__art map__relief");
        _world.Add(_relief);
        _lines = new LandLayer(true);
        _lines.AddToClassList("map__art");
        _world.Add(_lines);
        RefreshTerrain();
        foreach (var region in Regions)
        {
            if (region.IsIsland) continue;
            var target = region;
            var hit = new RegionHit(() => SelectRegion(target), region.Shapes);
            hit.AddToClassList("map__btn");
            hit.AddToClassList("map__hit");
            region.Hits.Add(hit);
            _world.Add(hit);
        }
        _outline = new RegionOutline();
        _outline.AddToClassList("map__art");
        _world.Add(_outline);
        _nameRects.Clear();
        _nameLabels.Clear();
        foreach (var region in Regions)
            if (!region.IsIsland) AddMarkers(region);
        PlaceAgendaTags();
        _stage.Add(_world);
        _stage.Add(Ignored("map__frame"));
        _stage.Add(BuildLegend());
        var note = Text(L.T("模式図"), "map__text map__note");
        _stage.Add(note);
        _stage.Add(BuildIsle());
        return _stage;
    }

    private void AddMarkers(Region region)
    {
        var tower = Geometry.TowerBase[region.Slug];
        // 州の中心都市は地図の都市の記号（二重丸）。鉄塔の駒や札の板は陣取りの盤に見えた（Sol の検収 sol-2・実在のエリアマップに鉄塔の絵は無い）
        // 記号の径は市場の大きさで 12〜7px（Map.uss の .map__city--m* と同じ値）。塗りは陸の色（州の塗りが人口カバー率の段の色なので、同じ色では丸が沈む）
        var city = Ignored("map__city map__city--m" + region.Area.Market);
        var mark = CityMark - region.Area.Market;
        Place(city, tower.x - mark / 2f, tower.y - mark / 2f);
        _world.Add(city);
        region.Mast = city;
        var target = region;
        // 州名に州の人口カバー率を添える（C13: 全国の地図は地域境界と地域ごとの代表値）
        // 州名の横に人口カバー率の数字（意味は凡例の 2 行目）。1 行で陸に収まらない州（斜めの島など）だけ数字を 2 行目に回す。どの州も 2 行にすると北東の細い先と真ん中の細い区画で都市の丸を避けて陸に収まる所が無かった
        var value = region.Values == null ? string.Empty : CoverageText(region.Values);
        var nameWidth = region.Name.Length * NameGlyph + (value.Length == 0 ? 0f : (value.Length + 1) * ValueGlyph) + NamePad;
        var nameHeight = NameHeight;
        var text = value.Length == 0 ? region.Name : region.Name + " " + value;
        if (!NameAt(region, tower, nameWidth, nameHeight, 2, out var at) && value.Length > 0)
        {
            nameWidth = Mathf.Max(region.Name.Length * NameGlyph, value.Length * ValueGlyph) + NamePad;
            nameHeight = NameHeight * 2f - 4f;
            text = region.Name + "\n" + value;
            NameAt(region, tower, nameWidth, nameHeight, 4, out at);
        }
        var name = Button(text, () => SelectRegion(target), "map__text map__name");
        name.style.width = nameWidth;
        name.style.height = nameHeight;
        Place(name, tower.x + at.x, tower.y + at.y);
        CountUp(name, region, text.Substring(0, text.Length - value.Length));
        _world.Add(name);
        var agendaTag = Text(AgendaTagText(), "map__agenda-tag");
        _nameLabels[region.Index] = new Rect(tower.x + at.x, tower.y + at.y, nameWidth, nameHeight);
        _world.Add(agendaTag);
        _agendaTags.Add(region.Index, agendaTag);
        region.BusyIcon = Ignored("map__icon map__icon--busy");
        // 混雑は州の印なので州名の右（州名のために空けた帯の中）に付ける（鉄塔の横ではその鉄塔だけが混む印に見えた・Sol の検収 sol-map6。左は都市の記号に掛かる）
        Place(region.BusyIcon, tower.x + at.x + nameWidth + 2f, tower.y + at.y + 2f);
        region.BusyIcon.style.display = region.Busy ? DisplayStyle.Flex : DisplayStyle.None;
        _world.Add(region.BusyIcon);
        region.PlanIcon = Ignored("map__icon map__icon--plan");
        Place(region.PlanIcon, tower.x + at.x + nameWidth + 2f, tower.y + at.y + nameHeight);
        region.PlanIcon.style.display = region.HasPlan ? DisplayStyle.Flex : DisplayStyle.None;
        _world.Add(region.PlanIcon);
    }

    // 議題の札の置き場。州名の札の下・上の左寄せ・右寄せのうち、枠の内で、ほかの州の札・都市の記号・自分の印に掛からない最初の所（真下に決め打ちすると隣の州の都市の丸が札の字に掛かり、隣の州名の札と接して隣の州の札に見えた・20261207-e0b3d903）
    private const float AgendaTagWidth = 84f, AgendaTagHeight = 18f;
    // 札の 15 点のうち 1 点が自分の州の陸の外に出る重さ（都市の記号に全部掛かる重さ 4×16×16 より小さく、札の半分の面積より大きい）
    private const float OffLandCost = 60f;
    private readonly Dictionary<int, Rect> _nameLabels = new Dictionary<int, Rect>();

    private void PlaceAgendaTags()
    {
        const float Edge = 4f, Legend = 346f, Gap = 1f, Icon = 18f;
        foreach (var region in Regions)
        {
            if (region.IsIsland || !_nameLabels.TryGetValue(region.Index, out var label)) continue;
            var below = label.yMax + Gap;
            var above = label.yMin - Gap - AgendaTagHeight;
            var middle = label.center.y - AgendaTagHeight / 2f;
            Vector2[] candidates =
            {
                new(label.xMin, below), new(label.xMax - AgendaTagWidth, below), new(label.xMin, above), new(label.xMax - AgendaTagWidth, above),
                new(label.xMax + Icon + 4f, middle), new(label.xMin - AgendaTagWidth - 4f, middle),
            };
            // 掛かる物の面積の和が一番小さい所（どこも掛からなければ先の候補が勝つ）
            var chosen = candidates[0];
            var best = float.MaxValue;
            foreach (var at in candidates)
            {
                var tag = new Rect(at.x, at.y, AgendaTagWidth, AgendaTagHeight);
                if (tag.xMin < Edge || tag.xMax > MapGeometry.PlaneWidth - Edge || tag.yMin < Edge || tag.yMax > Legend) continue;
                var cost = Covered(tag, new Rect(label.xMax + 2f, label.yMin, Icon, label.height + Icon));
                // 海や隣の州に出る分（海岸をまたぐと札が海に浮き、どの州の札か迷った）
                foreach (var point in LabelPoints(tag)) if (MapTerrain.AreaAt(point) != region.Index) cost += OffLandCost;
                foreach (var other in Regions)
                {
                    if (other.IsIsland) continue;
                    var t = Geometry.TowerBase[other.Slug];
                    // 都市の記号は字が隠れるので重く数える
                    cost += 4f * Covered(tag, new Rect(t.x - CityMark / 2f - 2f, t.y - CityMark / 2f - 2f, CityMark + 4f, CityMark + 4f));
                    if (other.Index != region.Index && _nameLabels.TryGetValue(other.Index, out var name))
                        cost += Covered(tag, new Rect(name.x - 2f, name.y - 2f, name.width + Icon + 4f, name.height + 4f));
                }
                if (cost >= best) continue;
                best = cost;
                chosen = at;
                if (cost <= 0f) break;
            }
            Place(_agendaTags[region.Index], chosen.x, chosen.y);
        }
    }

    private static float Covered(Rect a, Rect b)
    {
        var w = Mathf.Min(a.xMax, b.xMax) - Mathf.Max(a.xMin, b.xMin);
        var h = Mathf.Min(a.yMax, b.yMax) - Mathf.Max(a.yMin, b.yMin);
        return w > 0f && h > 0f ? w * h : 0f;
    }

    // 札（州名・議題の札・計画の印の 40px の帯）の置き場。候補を順に試し、枠の外・鉄塔とその混雑の印・置いた札に掛からない最初の所
    // 前に地図を開いたときの州の人口カバー率（州の番号→万分率）と、その対局の種
    private static readonly Dictionary<int, int> SeenCoverage = new Dictionary<int, int>();
    private static long _seenCoverageSeed;

    // 前に見たときより人口カバー率が上がった州は、州名の数字を前の値から今の値へ、塗りが広がるのと同じ間に数え上げる（初めから今の値だと、塗りの変化を基地局の結果と結びつけにくかった・Sol の検収 sol-glow3）
    private static void CountUp(Button name, Region region, string head)
    {
        if (region.Values == null) return;
        if (_seenCoverageSeed != GameRun.MasterSeed) { SeenCoverage.Clear(); _seenCoverageSeed = GameRun.MasterSeed; }
        var now = region.Values.CoverageBp;
        var had = SeenCoverage.TryGetValue(region.Index, out var before);
        SeenCoverage[region.Index] = now;
        if (!had || before >= now) return;
        string Text(int bp) => head + CoverageText(new MapRegions.Values { CoverageBp = bp });
        name.text = Text(before);
        void Run() => name.schedule.Execute(() => name.experimental.animation.Start(0f, 1f, CoverageLayer.GlowFadeMs, (e, t) => name.text = Text(Mathf.RoundToInt(Mathf.Lerp(before, now, t))))
            .OnCompleted(() => name.text = Text(now))).ExecuteLater(CoverageLayer.GlowDelayMs);
        if (name.layout.width > 0f) Run();
        else
        {
            EventCallback<GeometryChangedEvent> ready = null;
            ready = _ =>
            {
                name.UnregisterCallback(ready);
                Run();
            };
            name.RegisterCallback(ready);
        }
    }

    // 州名の札の置き場（都市の記号からのずれ）。maxPass までの段で見つかれば true（見つからなければ候補の先頭）
    private bool NameAt(Region region, Vector2 tower, float width, float height, int maxPass, out Vector2 found)
    {
        found = default;
        if (Geometry.IsLegacy) { found = NameOffset[region.Slug]; return true; }
        // 札の下の議題の札は議題の州 1 つにしか出ないので帯に含めない（含めると隣の州名の帯とぶつかり、細い区画で置けなかった）。地図の地名と同じく記号の右・左・下・上に添える（離れた札から引き出し線を引くと、線の先がどこを指すか迷った・Sol の検収 sol-2）
        const float Plan = 20f, Edge = 4f, Legend = 346f, Gap = CityMark / 2f + 3f;
        var band = height + 2f;
        var half = height / 2f;
        Vector2[] candidates =
        {
            new(Gap, -half), new(-width - Gap, -half), new(-width / 2f, Gap), new(-width / 2f, -Gap - band),
            new(Gap, -half + 16f), new(Gap, -half - 16f), new(-width - Gap, -half + 16f), new(-width - Gap, -half - 16f),
            new(-width / 2f - 24f, Gap), new(-width / 2f + 24f, Gap), new(-width / 2f - 24f, -Gap - band), new(-width / 2f + 24f, -Gap - band),
            // 島は左下から右上へ斜めに長いので、右上と左下へずらした所も試す
            new(Gap + 6f, -half - 30f), new(-width - Gap - 6f, -half + 30f), new(Gap + 12f, -half - 44f), new(-width - Gap - 12f, -half + 44f),
        };
        // 先に州名が自分の州の陸に収まる候補（海岸をまたぐと名前が海に浮いた・Sol の検収 sol-3）、次に真ん中が自分の州で海に出ない候補（細い区画）、次にほかの州に掛からない（州境をまたぐと隣の州の札に見えた・検収 20261204）候補、無ければどこでも
        // 決まった候補で陸に収まらないときは、州の中を 5px の格子で探し、州名の真ん中が都市に近い順に試す（斜めに細い島では記号の脇に収まらなかった）
        var grid = new List<Vector2>();
        for (var dy = -100f; dy <= 100f; dy += 5f)
            for (var dx = -width - 110f; dx <= 110f; dx += 5f)
                grid.Add(new Vector2(dx, dy));
        grid.Sort((p, q) => (p + new Vector2(width / 2f, half)).sqrMagnitude.CompareTo((q + new Vector2(width / 2f, half)).sqrMagnitude));
        // 段: 0 札と右の印まで自分の州の陸 → 1 札が自分の州の陸 → 2 真ん中が自分の州で海に出ない → 3 ほかの州に掛からない → 4 どこでも（右の印が海岸に掛かると陸の端の記号に見えた・Sol の検収 sol-review）
        for (var pass = 0; pass <= maxPass; pass++)
        foreach (var at in pass <= 2 ? candidates.Concat(grid) : candidates)
        {
            var rect = new Rect(tower.x + at.x, tower.y + at.y, width + Plan, band);
            if (rect.xMin < Edge || rect.xMax > MapGeometry.PlaneWidth - Edge || rect.yMin < Edge || rect.yMax > Legend) continue;
            var label = new Rect(tower.x + at.x, tower.y + at.y, width, height);
            // 段 0〜2 はどれも真ん中が自分の州。先に 1 点で振り落とす（格子の候補ごとに 15 点を引くと組み立てが 95ms に伸びた）
            if (pass <= 2 && MapTerrain.AreaAt(label.center) != region.Index) continue;
            if (pass == 0 && !OnOwnLand(new Rect(label.x, label.y, width + Plan, height), region)) continue;
            if (pass == 1 && !OnOwnLand(label, region)) continue;
            if (pass == 2 && !OnLandCentered(label, region)) continue;
            if (pass == 3 && OnOtherRegion(label, region)) continue;
            var free = true;
            foreach (var other in Regions)
            {
                if (other.IsIsland) continue;
                var t = Geometry.TowerBase[other.Slug];
                // 都市の記号と比べるのは州名と印の行だけ（議題の札の段まで含めると、細い区画で記号を避けられる所が無かった）
                if (new Rect(rect.x, rect.y, rect.width, height).Overlaps(new Rect(t.x - CityMark / 2f, t.y - CityMark / 2f, CityMark, CityMark))) { free = false; break; }
            }
            foreach (var placed in _nameRects) if (rect.Overlaps(placed)) { free = false; break; }
            if (!free) continue;
            _nameRects.Add(rect);
            found = at;
            return true;
        }
        found = candidates[0];
        return false;
    }

    // 州名の札の縁と中の 5×3 の点（四隅と真ん中だけでは辺の途中の海峡・入り江を見逃し、縁から 2px 内では札の角が海に出た・Sol の検収 sol-pct）
    public static Vector2[] LabelPoints(Rect rect)
    {
        var points = new Vector2[15];
        for (var j = 0; j < 3; j++)
            for (var i = 0; i < 5; i++)
                points[j * 5 + i] = new Vector2(Mathf.Lerp(rect.xMin + 0.5f, rect.xMax - 0.5f, i / 4f), Mathf.Lerp(rect.yMin + 0.5f, rect.yMax - 0.5f, j / 2f));
        return points;
    }

    // 州名の札がどれも自分の州の陸に載る
    private static bool OnOwnLand(Rect rect, Region own) => LabelPoints(rect).All(p => MapTerrain.AreaInside(p) == own.Index);

    // 州名の札がどれも陸（どの州でも）に載り、真ん中は自分の州
    private static bool OnLandCentered(Rect rect, Region own) =>
        MapTerrain.AreaAt(rect.center) == own.Index && LabelPoints(rect).All(MapTerrain.LandInside);

    // 札の上の点のどれかが、ほかの州の陸に載る
    private static bool OnOtherRegion(Rect rect, Region own) =>
        LabelPoints(rect).Any(p => { var area = MapTerrain.AreaAt(p); return area >= 0 && area != own.Index; });


    private static VisualElement BuildLegend()
    {
        var legend = Box("map__legend");

        var power = Box("map__legend-row");
        // 州の塗りは自社の人口カバー率の段（水色〜紺・人の書き足し 20261207-ec84099e。電波の届く所のピンクはサービスエリアの全国の絵 CoverageAtlas）
        power.Add(Text(L.T("州の色＝人口カバー率"), "map__text map__flow map__legend-text"));
        power.Add(Text(L.T("低"), "map__text map__flow map__legend-text map__legend-gap map__legend-end"));
        for (var q = 0; q < QualityColors.Length; q++) power.Add(Box("map__swatch map__legend-step map__swatch--q" + q));
        power.Add(Text(L.T("高"), "map__text map__flow map__legend-text map__legend-end"));
        power.Add(Box("map__icon map__icon--busy map__legend-gap"));
        // 混雑は回線の使用率が閾値を超えた州（MapRegions.BusyUtilizationPct）。「混み合う」では何が混むのか分からなかった（Sol の検収 sol-state 15）
        power.Add(Text(L.T("＝回線が混む州"), "map__text map__flow map__legend-text"));
        power.Add(Box("map__icon map__icon--plan map__legend-gap"));
        power.Add(Text(L.T("＝計画のある州"), "map__text map__flow map__legend-text"));
        // 州境の破線（道と交わる所で州を分ける線だと読めなかった・Sol の検収 sol-review2）
        var border = Box("map__legend-border map__legend-gap");
        for (var d = 0; d < 3; d++) border.Add(Box("map__legend-dash"));
        power.Add(border);
        power.Add(Text(L.T("＝州境"), "map__text map__flow map__legend-text"));
        legend.Add(power);

        // 地図の記号（州の都市の丸・町の点・道）。初見で丸と点と線の意味が分からなかった（Sol の検収 sol-4・5）。実在のエリアマップは記号を凡例で地図の下に置く（虎の巻 carrier-area-map-elements.md）
        var marks = Box("map__legend-row");
        marks.Add(Box("map__city map__city--m2 map__legend-city"));
        marks.Add(Text(L.T("＝州の都市"), "map__text map__flow map__legend-text"));
        marks.Add(Box("map__legend-town map__legend-gap"));
        marks.Add(Text(L.T("＝町"), "map__text map__flow map__legend-text"));
        marks.Add(Box("map__legend-road map__legend-gap"));
        marks.Add(Text(L.T("＝道"), "map__text map__flow map__legend-text"));
        // 州名に添えた数字の意味（裸の % では何の割合か分からなかった・Sol の検収 sol-review）
        marks.Add(Text(L.T("州名の数字＝人口カバー率"), "map__text map__flow map__legend-text map__legend-gap"));
        legend.Add(marks);
        return legend;
    }

    private Button BuildIsle()
    {
        var island = Regions[Regions.Length - 1];
        _isle = Button(L.F("{0}を見る →", island.Area.Name), () => SelectRegion(island), "map__isle");
        _isleFigure = new Silhouette(1f, 1f);
        _isleFigure.AddToClassList("map__isle-figure");
        _isleFigure.Set(island.Shapes, island.Color);
        _isle.Add(_isleFigure);
        var agendaTag = Text(AgendaTagText(), "map__agenda-tag map__agenda-tag--isle");
        _isle.Add(agendaTag);
        _agendaTags.Add(island.Index, agendaTag);
        return _isle;
    }

    private static VisualElement BuildShareBar(Region region, string classNames, bool tick)
    {
        var bar = Box(classNames);
        var shares = region.Values?.Shares;
        long total = 0;
        if (shares != null) foreach (var share in shares) total += share.Subs;
        if (total > 0)
            foreach (var share in shares)
            {
                var segment = Box("map__share map__share--" + CompanyKeys[share.Company]);
                segment.style.flexGrow = share.Subs;
                bar.Add(segment);
            }
        var own = shares != null && shares.Count > 0 && shares[0].Company == MapRegions.Player ? shares[0].Subs : 0;
        if (tick && total > 0 && own > 0)
        {
            // 自社の区画は幅を足さず、値どおりの幅の白い枠で示す（枠は絶対配置なので帯の比率を変えない）。
            var mark = Box("map__selfmark");
            mark.style.width = new Length(100f * own / total, LengthUnit.Percent);
            bar.Add(mark);
            // 自社の区画の真上に置く小さな三角旗。区画の幅は変えずに、細い自社の位置を示す。
            var flag = Box("map__self-flag");
            flag.style.left = new Length(50f * own / total, LengthUnit.Percent);
            bar.Add(flag);
        }
        bar.Add(Box("map__share-frame"));
        bar.pickingMode = PickingMode.Ignore;
        return bar;
    }

    private VisualElement BuildPanel()
    {
        _panel = Box("map__panel parts-window-frame");
        _name = Text(string.Empty, "map__serif map__p-name");
        _branch = Text(string.Empty, "map__p-branch map__when-wide");
        _panel.Add(_name);
        _panel.Add(_branch);
        var close = PaperClose.Create(() => SetDetail(false));
        close.AddToClassList("map__when-wide");
        _panel.Add(close);
        // タブは広い紙だけ。狭い紙は図 1 枚で、まとまりの無い所にタブを置かない（NN/g Tabs, Used Right・虎の巻 b2-tabs-tables-names.md）。広げる入口「詳細 ›」と選ばれたタブ「州の詳細」が並ぶと同じ物に見える
        _overviewTab = Button(L.T("州の詳細"), () => SwitchFace(Face.Overview), "map__tab map__tab--overview map__when-wide");
        _reportTab = Button(L.T("州の報告"), () => SwitchFace(Face.Report), "map__tab map__tab--report map__when-wide");
        _panel.Add(_overviewTab);
        _panel.Add(_reportTab);
        _panel.Add(BuildCompact());
        _panel.Add(BuildWide());
        return _panel;
    }

    // 会社の行の間。図の高さ 186 を 4 社の行で埋め、指の操作で縮んでも行を読み分けられる間にする（b5-contrast-and-touch-targets.md §2）
    private const float FigRowPitch = 21f, FigListHeight = 90f;

    private VisualElement BuildCompact()
    {
        _compact = Ignored("map__group map__group--compact map__when-compact");
        _fig = Box("map__fig");
        _figSilhouette = new Silhouette(8f, 4f);
        _figSilhouette.AddToClassList("map__fig-sil");
        _fig.Add(_figSilhouette);
        _figTower = Ignored("map__tower");
        Place(_figTower, 46f, 4f);
        _fig.Add(_figTower);
        _figBandHost = Ignored("map__fig-band-host");
        _fig.Add(_figBandHost);
        _figCoverage = Put(Text(string.Empty, "map__text map__text--dim"), 132f, 17f, 112f);
        _fig.Add(_figCoverage);
        // 見出しは帯の真上に中央で置き、州の中の自社の順位を添える。順位はシェアと同じ枠の中に置く（枠で囲んだ物が 1 つの組に読まれる・NN/g Common Region・虎の巻 b1-buttons-grouping-terms-sources.md）
        _figHead = Put(Text(L.T("会社別シェア"), "map__text map__text--bold map__text--head map__fig-head"), 10f, 56f, 226f);
        _fig.Add(_figHead);
        _figList = Ignored("map__fig-list");
        _fig.Add(_figList);
        _fig.pickingMode = PickingMode.Ignore;
        _compact.Add(_fig);
        // 全国の面（地図を開いたとき・海を押したとき）。狭い紙に全国の集計を出す（判断 20261118-13895201 の A）
        _compactNational = Ignored("map__fig map__compact-national");
        _compact.Add(_compactNational);
        _compact.Add(Button(L.T("詳細 ›"), () => SetDetail(true), "map__detail-btn"));
        _meetingTopicButton = Button(string.Empty, ToggleMeetingTopic, "map__entry map__entry--meeting");
        _compact.Add(_meetingTopicButton);
        // 地域報告は広い紙で読む。めったに使わない物は 2 段目に置き、そこへの道を分かりやすくする（NN/g Progressive Disclosure・b1）。社長の一言「現地の声も読もう。」の行き先
        _reportEntry = Button(L.T("州の報告を読む ›"), () => SwitchFace(Face.Report), "map__entry map__entry--report");
        _compact.Add(_reportEntry);
        return _compact;
    }

    private VisualElement BuildWide()
    {
        _wide = Ignored("map__group map__group--wide map__when-wide");
        _bodyHost = Box("map__body");
        _wide.Add(_bodyHost);
        // 全国集計の札は置かない。地図の州の無い所（海）を押すと全国の面を出す（ShowNational・タスク 20261118-73e1fe2c）
        return _wide;
    }



    private VisualElement BuildBodyPage()
    {
        switch (_face)
        {
            case Face.Report: return BuildReportPage();
            case Face.National: return BuildNationalFrame();
            default: return BuildOverviewPage();
        }
    }

    private const string NoValue = MapRegions.NoValue;

    private static string ShareText(long subs, long total) => MapRegions.ShareText(subs, total);

    private static string ManText(long count) => Units.Man(Units.Count((long)Math.Round(count / 10_000m, 0, MidpointRounding.AwayFromZero)));

    private static string CoverageText(MapRegions.Values v) => MapRegions.CoverageText(v);

    private static string CongestionWord(int utilizationPct) => MapRegions.CongestionWord(utilizationPct);

    private static string DollarText(double dollars) => L.F("{0}ドル", Units.Fixed((decimal)dollars, 1, 1));

    // 承認済みの設備の稟議の種類の名（InfoView の増強の計画と同じ 3 種）
    private static string PlanName(ProposalKind kind) =>
        kind == ProposalKind.CongestionRelief ? L.T("混雑の解消") : kind == ProposalKind.OutOfCoverageExpansion ? L.T("圏外地域への拡大") : L.T("価値の向上");

    private VisualElement BuildOverviewPage()
    {
        var page = Box("map__page");
        var v = Selected.Values;
        var metrics = new[]
        {
            (L.T("加入可能人口"), v == null ? NoValue : ManText(v.Addressable), false),
            (L.T("人口カバー"), CoverageText(v), false),
            (L.T("設備の使用率"), v == null ? NoValue : v.UtilizationPct + "%", Selected.Busy),
            (L.T("通信品質"), v == null ? NoValue : L.F("{0}／100", v.QualityPct), false),
            (L.T("自社の加入者"), v == null ? NoValue : ManText(v.OwnSubs), false)
        };
        for (var i = 0; i < metrics.Length; i++)
        {
            var x = (i % 3) * 140f;
            var y = (i / 3) * 36f;
            page.Add(Put(Text(metrics[i].Item1, "map__text map__text--dim"), x, y, 132f));
            page.Add(Put(Text(metrics[i].Item2, "map__text map__text--bold" + (metrics[i].Item3 ? " map__text--warn" : " map__text--value")), x, y + 18f, 132f));
        }
        page.Add(Put(Text(L.T("会社別シェア"), "map__text map__text--bold map__text--head"), 0f, 74f, 420f));
        var bar = BuildShareBar(Selected, "map__page-bar", false);
        Place(bar, 0f, 94f);
        page.Add(bar);
        if (v == null) return page;
        for (var i = 0; i < v.Shares.Count; i++)
        {
            var share = v.Shares[i];
            var y = 100f + 18f * i;
            var own = share.Company == MapRegions.Player;
            page.Add(CompanyMark(CompanyKeys[share.Company], 0f, y));
            page.Add(Put(Text(WorldNames.Company(share.Company), "map__text" + (own ? " map__text--bold map__text--value" : string.Empty)), own ? 12f : 18f, y, 300f));
            page.Add(Put(Text(ShareText(share.Subs, v.TotalSubs), "map__text map__text--right"), 340f, y, 80f));
        }
        return page;
    }

    private static VisualElement CompanyMark(string key, float x, float y)
    {
        if (key != "self")
        {
            var rivalMark = new RivalMark(key);
            rivalMark.AddToClassList("map__rival-mark");
            Place(rivalMark, x, y + 2f);
            return rivalMark;
        }

        var mark = Box("map__mark map__share--" + key);
        Place(mark, x, y + 6f);
        return mark;
    }

    private static VisualElement CompanyKeyMark(string key, float x, float y)
    {
        if (key != "self")
        {
            var rivalMark = new RivalMark(key);
            rivalMark.AddToClassList("map__key-rival-mark");
            Place(rivalMark, x, y - 3f);
            return rivalMark;
        }

        var swatch = Box("map__key-swatch map__share--" + key);
        Place(swatch, x, y);
        return swatch;
    }

    // 地域報告: 承認済みの設備の計画・電波の評判（ringi-spec §11.3 の式・MapRegions）・料金と混雑。
    // 社員の声と支社は Core が全国の部署にしか持たない（DepartmentState・EmployeeVoice の RegionId が -1）ので州には出さない DEFER(D-65)。前期比は市場ごとの前期の値が Core に無い DEFER(D-66)
    private VisualElement BuildReportPage()
    {
        var page = Box("map__page");
        var v = Selected.Values;
        page.Add(Put(Text(L.F("進行中の計画　{0}", (v == null ? NoValue : L.F("{0}件", v.Plans.Count))), "map__text map__text--bold map__text--head map__h24"), 0f, 0f, 212f));
        if (v != null)
        {
            for (var i = 0; i < Math.Min(3, v.Plans.Count); i++)
                page.Add(Put(Text(PlanName(v.Plans[i].Kind), "map__text"), 0f, 26f + 18f * i, 212f));
        }
        page.Add(Put(Text(L.T("電波の評判"), "map__text map__text--bold map__text--head map__h24"), 0f, 100f, 212f));
        if (v != null)
        {
            var rows = new[]
            {
                L.F("屋内・地下 {0}（推定）", v.IndoorWeakness),
                L.F("混雑 {0}", v.CongestionWeakness),
                L.F("圏外 {0}", v.NoServiceWeakness),
            };
            for (var i = 0; i < rows.Length; i++)
                page.Add(Put(Text(rows[i], "map__text"), 0f, 126f + 18f * i, 212f));
            page.Add(Put(Text(L.T("0＝不満なし・100＝最も弱い"), "map__text map__text--dim"), 0f, 180f, 212f));
        }
        page.Add(Put(Text(L.T("料金と混雑"), "map__text map__text--bold map__text--head map__h24"), 216f, 0f, 204f));
        if (v == null) return page;
        var rivalCheaper = v.CheapestRival > 0 && (v.OwnPrice < 0 || v.CheapestRivalPrice < v.OwnPrice);
        page.Add(Put(Text(v.CheapestRival > 0 ? L.F("最安 {0} {1}", WorldNames.Company(v.CheapestRival), DollarText(v.CheapestRivalPrice)) : L.T("他社の料金なし"), "map__text" + (rivalCheaper ? " map__text--warn" : string.Empty)), 216f, 26f, 204f));
        page.Add(Put(Text(L.F("自社 {0}（1加入者・1四半期）", (v.OwnPrice < 0 ? NoValue : DollarText(v.OwnPrice))), "map__text"), 216f, 44f, 204f));
        page.Add(Put(Text(L.F("混雑：{0}／使用率 {1}%", CongestionWord(v.UtilizationPct), v.UtilizationPct), "map__text"), 216f, 62f, 204f));
        page.Add(Put(Text(L.F("自社シェア {0}", ShareText(v.OwnSubs, v.TotalSubs)), "map__text map__text--value"), 216f, 80f, 204f));
        return page;
    }

    // 広い紙の全国の面。狭い紙（RefreshTabs の _compactNational）と同じ枠に集計を入れ、紙の見出しの下へ詰める（画面の掃き出し N4）
    private VisualElement BuildNationalFrame()
    {
        var frame = Box("map__national-frame");
        var page = BuildNationalPage(WideNationalWidth, WideNationalPitch);
        // 「詳細 ›」で広げても中身が狭い紙と同じだった（20261202-5c23c528 の B29）。広い紙には州ごとの数字の表を足す
        AddStateTable(page, WideNationalWidth, WideNationalPitch * 9f + NationalGroupGap * 2f, WideNationalPitch);
        frame.Add(page);
        return frame;
    }

    // 州ごとの表: 州・自社シェア・人口カバー・混雑・計画（地図の州を 1 つずつ開かずに並べて比べる）。列の幅は 404px を割る
    private static readonly float[] StateColumns = { 112f, 76f, 76f, 76f, 64f };

    private void AddStateTable(VisualElement page, float width, float top, float pitch)
    {
        page.Add(Put(Text(L.T("州ごと"), "map__text map__text--bold map__text--head"), 0f, top, width));
        AddStateRow(page, top + pitch, pitch, new[] { L.T("州"), L.T("自社シェア"), L.T("人口カバー"), L.T("混雑"), L.T("計画") }, "map__text map__text--dim");
        for (var i = 0; i < Regions.Length; i++)
        {
            var v = Regions[i].Values;
            var share = v == null || v.TotalSubs <= 0 ? NoValue : MapRegions.ShareText(v.OwnSubs, v.TotalSubs);
            var cells = new[] { Regions[i].Name, share, v == null ? NoValue : CoverageText(v), v == null ? NoValue : CongestionWord(v.UtilizationPct), v == null || v.Plans.Count == 0 ? NoValue : L.F("{0}件", v.Plans.Count) };
            AddStateRow(page, top + pitch * (i + 2), pitch, cells, "map__text");
        }
    }

    private static void AddStateRow(VisualElement page, float y, float pitch, string[] cells, string classes)
    {
        var x = 0f;
        for (var c = 0; c < cells.Length; c++)
        {
            page.Add(Put(Text(cells[c], classes + (c == 0 ? string.Empty : " map__text--right")), x, y, StateColumns[c]));
            x += StateColumns[c];
        }
    }

    // 全国の面の中の幅（枠の幅から左右 8 ずつ）と行の間。狭い紙は州の面のボタンが無い分、行を広げて縦に伸ばす（紙の下の 4 割が空いた・Sol の検収 sol-panel 1-1）
    private const float WideNationalWidth = 404f, WideNationalPitch = 18f, CompactNationalWidth = 232f, CompactNationalPitch = 26f;

    private const float NationalLabelWidth = 84f, NationalGroupGap = 16f;

    private VisualElement BuildNationalPage(float width, float pitch)
    {
        var page = Box("map__page");
        var world = World;
        var busy = 0;
        var planned = 0;
        foreach (var region in Regions)
        {
            if (region.Busy) busy++;
            if (region.HasPlan) planned++;
        }
        // 「集計」と「承認済み計画」の 2 つの塊。項目名は左、数字は右揃え（数字の列は右揃え・虎の巻 b4-ui-guidelines.md。「：」の後に左揃えでは数字の右端がばらついた・Sol の検収 sol-panel 1-3）。
        // 字の大きさは本文で揃える。格付・凡例の説明（色＝人口カバー率・混雑＝使用率）は出さない
        page.Add(Put(Text(L.T("集計"), "map__text map__text--bold map__text--head"), 0f, 0f, 170f));
        var rows = new[]
        {
            (L.T("全社の加入者"), L.F("{0}人", Units.Man(CoreLoop.SubscribersManTextOf(world)))),
            (L.T("営業利益"), L.F("{0}ドル／四半期", FinancialStatements.OperatingIncomeOkuText())),
            (L.T("人口カバー"), CoreLoop.NationalCoverageTextOf(world)),
            (L.T("混雑"), world == null ? NoValue : L.F("{0}州", busy)),
            (L.T("計画のある州"), world == null ? NoValue : L.F("{0}州", planned)),
        };
        for (var i = 0; i < rows.Length; i++)
        {
            page.Add(Put(Text(rows[i].Item1, "map__text"), 0f, pitch * (i + 1), NationalLabelWidth));
            page.Add(Put(Text(rows[i].Item2, "map__text map__text--right map__text--value"), NationalLabelWidth, pitch * (i + 1), width - NationalLabelWidth));
        }
        page.Add(Put(Text(L.T("承認済みの稟議"), "map__text map__text--bold map__text--head"), 0f, pitch * (rows.Length + 1) + NationalGroupGap, width));
        page.Add(Put(Text(L.F("設備 {0}", InfoView.ApprovedNetworkText()), "map__text map__text--dim"), 0f, pitch * (rows.Length + 2) + NationalGroupGap, width));
        // 会社の印と人口カバー率の色の札は地図の下の凡例と同じなので、全国の面には出さない（タスク 20261118-73e1fe2c）
        return page;
    }

    // 州の中の自社の順位（presence のある社の中・加入者の多い順）
    private static string RankText(Region region)
    {
        var v = region.Values;
        if (v == null) return NoValue;
        if (v.Shares.Count == 0 || v.Shares[0].Company != MapRegions.Player) return L.T("自社は未参入");
        var rank = 1;
        foreach (var share in v.Shares)
            if (share.Company != MapRegions.Player && share.Subs > v.Shares[0].Subs) rank++;
        return L.F("{0}社中{1}位{2}", v.Shares.Count, rank, (rank == 1 ? L.T("（首位）") : string.Empty));
    }

    private VisualElement BuildFooter()
    {
        var footer = Box("map__footer");
        _president = President.Line(string.Empty);
        _president.style.left = 12f;
        _president.style.top = 0f;
        footer.Add(_president);
        return footer;
    }

    private void SelectRegion(Region region)
    {
        if (_bodyTurning || _detailTurning) return;
        // 全国集計の面で州を押したら州の詳細へ移る。選んでいる州をもう一度押したときも移る（rv-map-info 8）
        if (_face == Face.National) _face = Face.Overview;
        else if (region.Index == _selectedIndex) return;
        _selectedIndex = region.Index;
        ApplySelection(true);
    }

    private void ApplySelection(bool animate)
    {
        var region = Selected;
        _outline.SetShapes(region.IsIsland || _face == Face.National ? null : region.Shapes);
        _isle.EnableInClassList("map__isle--selected", region.IsIsland);
        // 州は Core の市場（情報・統計の市場の表と稟議の題は市場の型で言う）
        _branch.text = L.F("市場：{0}", WorldNames.Market(region.Area.Market));
        _figHead.text = region.Values == null ? L.T("会社別シェア") : L.F("会社別シェア（{0}）", RankText(region));
        // 分母は州の人口。実在の義務と各社の公表は「人口カバー率」の語で言う（虎の巻 realism-telecom.md N-2）
        _figCoverage.text = L.F("人口カバー {0}", CoverageText(region.Values));
        RefreshMeetingTopic();
        // 押せる所を言葉で教える（初見の遊び手役が 5 回とも州名・都市の丸・陸のどこを押すか迷った・人の答え 20261207-38eb8fce の A）
        President.SetLine(_president, region.HasPlan
            ? L.T("現地の声も読もう。")
            : L.T("州の名前か陸を押して見てみよう。"));
        _figSilhouette.Set(region.Shapes, region.Color);
        if (_figTowerLevel >= 0) _figTower.RemoveFromClassList("map__tower--q" + _figTowerLevel);
        _figTowerLevel = region.Level;
        _figTower.AddToClassList("map__tower--q" + _figTowerLevel);
        _figBandHost.Clear();
        var band = BuildShareBar(region, "map__fig-band", true);
        _figBandHost.Add(band);
        _figList.Clear();
        var shares = region.Values?.Shares;
        // 5 社以上の州は一覧（高さ 90）に収まるよう間を詰める（参入で会社が増える）
        var pitch = shares != null && shares.Count > 4 ? Mathf.Min(FigRowPitch, (FigListHeight - 18f) / (shares.Count - 1)) : FigRowPitch;
        for (var i = 0; shares != null && i < shares.Count; i++)
        {
            var company = shares[i].Company;
            var cell = Ignored("map__fig-cell");
            cell.style.top = i * pitch;
            cell.Add(CompanyKeyMark(CompanyKeys[company], 4f, company == MapRegions.Player ? 4f : 5f));
            var bold = company == MapRegions.Player ? " map__text--bold" : string.Empty;
            cell.Add(Put(Text(WorldNames.Company(company), "map__text" + bold), 22f, 0f, 130f));
            cell.Add(Put(Text(ShareText(shares[i].Subs, region.Values.TotalSubs), "map__text map__text--right" + bold), 156f, 0f, 74f));
            _figList.Add(cell);
        }
        RefreshTabs();
        ReplaceBody(animate && _detail);
        if (!animate) return;
        AnimateSelection(_outline);
        AnimateSelection(_fig);
    }

    // 地図の議題の位置（MeetingController.MapAgendaIndex の 2）。番号は MeetingController.AgendaNumber と同じ式で作る（rv-map-info 6）
    private const int MapAgendaPosition = 2;

    // 方針の議題が無いのは期 16 だけ（MeetingController.LeftAgendaTitles・FirstAgendaIndex）。その期は番号が 1 つ詰まる
    private string AgendaTagText() => _source.AgendaTag ??
        L.F("会議の議題{0}", (MapAgendaPosition + 1 - (GameRun.IsTermEndPeriod(GameRun.PeriodNumber) ? 1 : 0)));

    // 議題の鍵は州の名と市場の番号だけ（値は期で動くので鍵に入れない。MeetingController は先頭の名だけを読む）
    private static string MeetingTopic(Region region) => region.Name + "|" + region.Area.Market;

    private void ToggleMeetingTopic()
    {
        var topic = MeetingTopic(Selected);
        var adding = _source.Topic() != topic;
        _source.SetTopic(adding ? topic : null);
        RefreshMeetingTopic();
        // 押した手応え: 入れたら書く音と札が弾んで出る、外したら紙を置く音（押して何も起きないように見えた・桜井さんレビュー 5f8b3e8a k7・桜井 0 章・3 章）
        Sfx.Play(adding ? Sfx.Cue.Pen : Sfx.Cue.Place);
        if (adding) Pop(_agendaTags[Selected.Index]);
    }

    private const int PopMilliseconds = 220;
    private const float PopFrom = 0.6f;

    private static void Pop(VisualElement tag)
    {
        tag.style.scale = new Scale(new Vector3(PopFrom, PopFrom, 1f));
        tag.experimental.animation.Start(0f, 1f, PopMilliseconds, (e, t) =>
        {
            // 少し大きく出て戻る（1.0 を 1 割越えてから収まる）
            var s = Mathf.LerpUnclamped(PopFrom, 1f, 1f + 0.1f * Mathf.Sin(Mathf.PI * t) - (1f - t) * (1f - t));
            e.style.scale = new Scale(new Vector3(s, s, 1f));
        }).OnCompleted(() => tag.style.scale = StyleKeyword.Null);
    }

    private void RefreshMeetingTopic()
    {
        if (_meetingTopicButton == null) return;
        var current = _source.Topic();
        var added = current == MeetingTopic(Selected);
        // ボタンは動詞で、押すと何が起きるかを言う（Apple HIG Writing・虎の巻 b3-ui-text-office-floors.md）。議題にするのは次の経営会議。
        // 入れた後は選ばれたタブと同じ藍の地で「入れた」状態を見せる（灰の面が押せないボタンに見えた・桜井さんレビュー 5f8b3e8a k7）
        _meetingTopicButton.text = added ? L.T("議題に入れた（押すと外す）") : L.T("次の経営会議の議題にする");
        _meetingTopicButton.EnableInClassList("map__entry--added", added);
        // マウスを載せた間の色（HoverTint が押す前の色から直に塗る）を外し、替わった状態の色を出す
        _meetingTopicButton.style.backgroundColor = StyleKeyword.Null;
        foreach (var region in Regions)
        {
            var tag = _agendaTags[region.Index];
            tag.text = AgendaTagText();
            tag.EnableInClassList("map__agenda-tag--visible", current == MeetingTopic(region));
        }
    }

    private void RefreshTabs()
    {
        // 狭い紙は、全国の面なら全国の集計、州の面なら州の図を出す。全国の面では地図の議題の札と州の縁取りを出さない
        var national = _face == Face.National && !_detail;
        if (_compactNational != null)
        {
            _compactNational.Clear();
            if (national) _compactNational.Add(BuildNationalPage(CompactNationalWidth, CompactNationalPitch));
            _compactNational.style.display = national ? DisplayStyle.Flex : DisplayStyle.None;
            _fig.style.display = national ? DisplayStyle.None : DisplayStyle.Flex;
            _meetingTopicButton.style.display = national ? DisplayStyle.None : StyleKeyword.Null;
            if (national) _outline.SetShapes(null);
            // 州の報告の入口と州の面のタブは全国では意味が無いので隠す
            _reportEntry.style.display = national ? DisplayStyle.None : StyleKeyword.Null;
            _overviewTab.style.display = national ? DisplayStyle.None : StyleKeyword.Null;
            _reportTab.style.display = national ? DisplayStyle.None : StyleKeyword.Null;
        }
        _overviewTab.EnableInClassList("map__tab--active", _face == Face.Overview);
        _reportTab.EnableInClassList("map__tab--active", _face == Face.Report);
        _name.text = _face == Face.National ? L.T("全国") : Selected.Name;
        _branch.EnableInClassList("map__p-branch--off", _face == Face.National);
    }

    private void ShowNational()
    {
        if (_source.NationalOff || _face == Face.National) return;
        Sfx.Play(Sfx.Cue.Paper);
        SwitchFace(Face.National);
    }

    private void SwitchFace(Face face)
    {
        if (_bodyTurning || _detailTurning) return;
        if (!_detail)
        {
            _face = face;
            RefreshTabs();
            // 全国は狭い紙のまま出す。地域報告は広い紙で
            if (face == Face.Report) SetDetail(true);
            return;
        }
        if (face == _face) return;
        _face = face;
        RefreshTabs();
        ReplaceBody(true);
    }

    private void SetDetail(bool open)
    {
        if (_bodyTurning || _detailTurning || open == _detail) return;
        _detail = open;
        _detailTurning = true;
        if (!open)
        {
            _face = Face.Overview;
            RefreshTabs();
        }
        ApplyGeometry(open ? 0f : 1f);
        _panel.EnableInClassList("map__panel--wide", open);
        _stage.EnableInClassList("map__stage--wide", open);
        _world.EnableInClassList("map__world--wide", open);
        _panelShadow.EnableInClassList("map__panel-shadow--wide", open);
        if (open) ReplaceBody(false);
        var arriving = open ? _wide : _compact;
        arriving.style.opacity = 0f;
        _panel.experimental.animation.Start(0f, 1f, PageTurnMilliseconds, (element, t) =>
        {
            ApplyGeometry(open ? t : 1f - t);
            arriving.style.opacity = t;
        }).OnCompleted(() =>
        {
            ClearGeometry();
            arriving.style.opacity = StyleKeyword.Null;
            _detailTurning = false;
        });
    }

    private void ApplyGeometry(float k)
    {
        _stage.style.width = Mathf.Lerp(652f, 480f, k);
        _stage.style.top = Mathf.Lerp(StageTop, WideStageTop, k);
        _stage.style.height = Mathf.Lerp(StageHeight, WideStageHeight, k);
        _panel.style.left = Mathf.Lerp(676f, 504f, k);
        _panelShadow.style.left = Mathf.Lerp(679f, 507f, k);
        _panelShadow.style.width = Mathf.Lerp(272f, 444f, k);
        _panel.style.width = Mathf.Lerp(272f, 444f, k);
        var scale = Mathf.Lerp(1f, WideScale, k);
        _world.style.scale = new Scale(new Vector2(scale, scale));
    }

    private void ClearGeometry()
    {
        _stage.style.width = StyleKeyword.Null;
        _stage.style.top = StyleKeyword.Null;
        _stage.style.height = StyleKeyword.Null;
        _panel.style.left = StyleKeyword.Null;
        _panelShadow.style.left = StyleKeyword.Null;
        _panelShadow.style.width = StyleKeyword.Null;
        _panel.style.width = StyleKeyword.Null;
        _world.style.scale = StyleKeyword.Null;
    }

    private void ReplaceBody(bool animate)
    {
        var incoming = BuildBodyPage();
        var outgoing = _bodyPage;
        if (!animate || outgoing == null || _bodyHost.panel == null)
        {
            _bodyHost.Clear();
            _bodyHost.Add(incoming);
            _bodyPage = incoming;
            return;
        }

        _bodyTurning = true;
        _bodyHost.Add(incoming);
        SetPaperTurn(incoming, 1f, 0f);
        incoming.experimental.animation.Start(0f, 1f, PageTurnMilliseconds, (element, t) =>
        {
            SetPaperTurn(element, 1f - t, t);
            if (outgoing.parent == _bodyHost) SetPaperTurn(outgoing, -t, 1f - t);
        }).OnCompleted(() =>
        {
            ClearPaperTurn(incoming);
            if (outgoing.parent == _bodyHost) outgoing.RemoveFromHierarchy();
            _bodyPage = incoming;
            _bodyTurning = false;
        });
    }

    private static void SetPaperTurn(VisualElement paper, float offset, float opacity)
    {
        paper.style.translate = new Translate(36f * offset, 0f);
        paper.style.rotate = new Rotate(1.5f * offset);
        paper.style.opacity = opacity;
    }

    private static void ClearPaperTurn(VisualElement paper)
    {
        paper.style.translate = StyleKeyword.Null;
        paper.style.rotate = StyleKeyword.Null;
        paper.style.opacity = StyleKeyword.Null;
    }

    private static void AnimateSelection(VisualElement target)
    {
        if (target == null || target.panel == null) return;
        target.style.opacity = 0.55f;
        target.experimental.animation.Start(0.55f, 1f, SelectionMilliseconds, (element, t) => element.style.opacity = t)
            .OnCompleted(() => target.style.opacity = StyleKeyword.Null);
    }

    public void CloseChildScreens()
    {
        if (_area != null && _area.Root.parent != null) _area.Root.RemoveFromHierarchy();
    }

    public void OpenArea()
    {
        if (_area != null && _area.Root.parent != null) return;
        _area ??= new AreaView(() => World, () => Selected.Area);
        _root.Add(_area.Root);
        _area.Show();
    }

    private static T Put<T>(T element, float x, float y, float width) where T : VisualElement
    {
        element.style.left = x;
        element.style.top = y;
        element.style.width = width;
        return element;
    }

    private static void Place(VisualElement element, float x, float y)
    {
        element.style.left = x;
        element.style.top = y;
    }

    private static VisualElement Ignored(string classNames)
    {
        var element = Box(classNames);
        element.pickingMode = PickingMode.Ignore;
        return element;
    }

    private static VisualElement Box(string classNames)
    {
        var element = new VisualElement();
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) element.AddToClassList(className);
        return element;
    }

    private static Label Text(string value, string classNames)
    {
        var label = new Label(value) { pickingMode = PickingMode.Ignore };
        label.AddToClassList("map__label");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) label.AddToClassList(className);
        return label;
    }

    private static Button Button(string text, Action action, string classNames)
    {
        var button = new Button(action) { text = text };
        button.AddToClassList("map__btn");
        foreach (var className in classNames.Split(' '))
            if (!string.IsNullOrEmpty(className)) button.AddToClassList(className);
        return button;
    }
}

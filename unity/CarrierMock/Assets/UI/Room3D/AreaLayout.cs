using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

// サービスエリアの地形の配置（描かない。組むのは AreaTerrainBuilder）。対局の種と州の番号（全国は -1）から作る（タスク 20261203-ac719603・案 A 20261203-d47e31ee）。
// 種で変える物: 海岸（東西の向き・位置・傾き・長さ）・山地の幅と山・森・川・道・線路・街の区分と芯（街区の大きさと向き・駅・ビル街・モール・住宅地・混雑・地下の経路）・田畑。
// 街の区分（大都市・地方都市・山間）で置く物と密度を変える（人の答え 20261204-9627cef6）。屋内・地下・混雑の重ね絵は AreaLayerArt がこの配置から描く。
// 家の数は州の人口の順位、基地局の数は電波の段（MapRegions.CoverageLevel）。
// 乱数は形・木・家で流れを分ける（人口や電波の段が変わった期に木や街が動かない）。座標は地図の絵の画素（928×344・y は下向き）
public sealed class AreaLayout
{
    public const float Width = 928f;
    public const float Height = 344f;
    // カメラの見下ろしの角（AreaTerrainBuilder）。高さ h の地表は絵の上で h·cos だけ上に写る
    public const float Pitch = 45f;
    public const int Voices = 7;

    // 形の系統（街の作り方の 3 つ）。市場の型（Market）から決まる
    public enum Kind { Metro, Town, Valley }
    // 市場の型（州と 1 対 1・Core の市場 CORE・RING・PORT・BELT・VALE・FARN の順・WorldNames.Markets）。地図の種類は種で決めず市場の型から決める（人の答え 20261205-286be22d「なんで市場と街の区分の二重管理になってるんだ？」）
    public enum Market { Core, Ring, Port, Belt, Vale, Farn }

    public bool IsLegacy;
    public bool Mirror;
    public Kind Type;
    public Market Place;
    // 海の無い内陸（山間）。作る間は海岸を山すその線として使い、出来上がりでは海を消して東も山にする（人の答え 20261205-adc553c1「山間とはいいつつ、海に面してるのも謎」）
    public bool Inland;
    // 内陸の谷の東の山すその立ち上がり（canon の x）。0 なら海岸だった線を使う
    float _ridge;
    // 島々（辺境 FARN）: (中心 x, 中心 y, 半径 x, 半径 y) と岸の波の位相。null なら海岸の線で海を決める
    Vector4[] _islands;
    float[] _islandPhase;
    // 鉄道の無い州（辺境の島）。RailWest は島の一周道路を入れ、線路でなく道として描く。Station は港
    public bool NoRail;
    public float CityFocusX;
    // 街の芯の基地局の数（電波の段で足す局は別）・ビルの高さの倍率と間隔
    public int CityTowers;
    public float BuildingTall = 1f, BuildingStep = 15f;
    // 屋内の層で囲む住宅地（声「住宅地」）と、地下の経路のうち駅の点の番号（そこまでが圏外の区間）
    public Rect Homes;
    public int RouteStation;
    // 地下の経路の点を高さの分だけ持ち上げた、絵の上の位置（重ね絵と状態の札の避け先）
    public Vector2[] RouteDrawn = new Vector2[0];
    public Rect[] Fields = new Rect[0];
    public int DecorSeed;
    public int HouseSeed;
    // 家の多さ 0〜2（州の人口の順位）
    public int HouseLevel;

    public float HillEdge;
    // 山の頂（x は鏡にする前・y・高さ・広がりの画素）
    public Vector4[] Peaks;
    public Rect[] Forests;
    // 大都市の副都心（ビル街より低いビルの塊）
    public Rect[] SubCenters = new Rect[0];
    // 街区の中心 x・y と、長い街路に沿う向き（BlockAngle・ラジアン）と横の半分の長さ
    public Vector4[] Blocks = new Vector4[0];
    public float BlockAngle;
    // 街の駅（RailEast の駅の点）
    public Vector2 Station;
    public Rect[] HouseAreas;
    public Rect BuildingArea;
    public Rect MallArea;
    public Vector2[] RiverUpper, RiverLower, Highway, CoastRoad, RailWest, RailEast, CongestionArea, RouteWest, RoutePoints, Towers;
    // 幹線（RailWest・RailEast）のほかの線路・駅の点（幹線の駅 Station を含む）・高速鉄道（無ければ空）
    public Vector2[][] RailLines = new Vector2[0][];
    public Vector2[] RailStops = new Vector2[0];
    public Vector2[] Shinkansen = new Vector2[0];
    // 地下鉄（都心だけ・破線で描く）
    public Vector2[][] Subways = new Vector2[0][];
    public Vector2[][] Streets;
    public Vector2 StrongCenter, StrongRadius;
    public float TowerReach;
    // 声 7 地点（AreaView の Voices の並び）の札・印・状態の札
    public Vector2[] Pins = new Vector2[Voices];
    public Vector2[] Marks = new Vector2[Voices];
    public Rect[] Tags = new Rect[Voices];

    // 海岸の x（鏡にする前の東の海の岸）を y の整数ごとに持つ
    const int CoastFrom = -48;
    float[] _coast;
    // 街区の楕円（鏡にする前の中心 x・y と半径 ra・rb）と長い向き・街の届く遠さと詰まり
    Vector4 _urban;
    Vector2 _urbanAxis;
    float _reach, _sprawl;

    // 街区の楕円の中心からの遠さ（楕円の縁で 1）
    public float UrbanRadius(float x, float y) => UrbanRadiusCanon(CanonX(x), y);

    float UrbanRadiusCanon(float cx, float y)
    {
        var d = new Vector2(cx - _urban.x, y - _urban.y);
        float a = Vector2.Dot(d, _urbanAxis) / _urban.z, b = (d.y * _urbanAxis.x - d.x * _urbanAxis.y) / _urban.w;
        return Mathf.Sqrt(a * a + b * b);
    }

    // 家の詰まり 0〜1（楕円の中は 1、外は区分の届く遠さまで薄れる）。山地の縁は行ごとに揺らして薄める（同じ x で切ると縦一直線の境目に見えた・Sol の検収 20261204）。
    // 郊外の街路と家は同じこの値で止める（別の条件で止めると家並みの先まで格子が続いた）
    public float Urban(float x, float y) => UrbanCanon(CanonX(x), y);

    float UrbanCanon(float cx, float y)
    {
        var r = UrbanRadiusCanon(cx, y);
        var level = r <= 1f ? 1f : _sprawl * Mathf.Sqrt(Mathf.Clamp01((_reach - r) / (_reach - 1f)));
        var wobble = 18f * Mathf.Sin(y * 0.05f + HouseSeed % 7) + 14f * Mathf.Sin(y * 0.13f + HouseSeed % 5);
        var hills = Mathf.Clamp01((HillEdge + 20f - (cx - wobble)) / 60f);
        return level * Mathf.Clamp01(1f - hills / 0.4f);
    }

    public string Key;

    // 旧の声の札・印・状態の札（h5-atlas の上で決めた値。716×280 の座標は 928×344 に直してある）。状態の札は番号札からの向きと幅をここから引き継ぐ
    static readonly Vector2[] OldPins = { V(110, 117), V(250, 100), V(528, 158), V(210, 172), V(340, 187), V(435, 191), V(607, 172) };
    static readonly Vector2[] OldMarks = { V(135, 150), V(270, 132), V(500, 138), V(240, 192), V(300, 212), V(480, 205), V(577, 190) };
    static readonly Rect[] OldTags =
    {
        new Rect(67, 118, 48, 20), new Rect(360, 99, 58, 20), new Rect(665, 143, 96, 20), new Rect(154, 204, 96, 20),
        new Rect(470, 218, 48, 20), new Rect(520, 190, 96, 20), new Rect(814, 181, 48, 20)
    };

    static Vector2 V(float x, float y) => new Vector2(x * Width / 716f, y * Height / 280f);

    // 区分ごとの街の大きさ（W・H は街区の楕円の幅と高さ）・ビル街とモールの大きさ・街路の間隔・地下の経路の長さと点の数・混雑の広さ・
    // 街の基地局の数・山地の幅・街の西端の下限と散らばり・山と森と田畑の数・ビルの高さと間隔・電波の強い所の広さ
    sealed class Plan
    {
        public float W0, W1, H0, H1, Down, DownH, MallW, MallH, Spacing, Route, CongX, CongY, Hill0, Hill1, MinLeft, Spread, Tall, Step, Strong, Reach, Sprawl;
        public int Routes, Towers, Peak0, Peak1, Forest0, Forest1, Field0, Field1, Homes, Subs, Parks;
    }

    // 大都市はビル街とモールが大きく街路が密で地下の経路が長い。地方都市は中くらいの街と田畑。山間は山地が広く、小さな町に低いビルが少し（Kind の並び）。
    // Reach・Sprawl は街区の外へ家が続く遠さ（楕円の半径の倍）と詰まり。空撮で市街地は大都市が陸の 6〜8 割・地方都市が 3〜5 割・山間が 1 割未満（調べ 20261203-ac719603）
    static readonly Plan[] Plans =
    {
        new Plan { W0 = 620, W1 = 700, H0 = 226, H1 = 250, Down = 0.26f, DownH = 0.42f, MallW = 84, MallH = 52, Spacing = 24, Route = 360, Routes = 6, CongX = 104, CongY = 50, Towers = 3, Hill0 = 150, Hill1 = 170, MinLeft = 110, Spread = 50, Peak0 = 2, Peak1 = 5, Forest0 = 0, Forest1 = 1, Field0 = 0, Field1 = 1, Tall = 1.3f, Step = 13, Strong = 58, Homes = 3, Reach = 2.4f, Sprawl = 0.9f, Subs = 2, Parks = 2 },
        // 近郊（RING）: 大都市の系統で、ビル街は小さく低く、住宅地が広い（私鉄沿線の住宅地・city-rail-form.md §2 補）
        new Plan { W0 = 600, W1 = 680, H0 = 220, H1 = 246, Down = 0.16f, DownH = 0.3f, MallW = 76, MallH = 46, Spacing = 26, Route = 300, Routes = 5, CongX = 80, CongY = 40, Towers = 2, Hill0 = 160, Hill1 = 190, MinLeft = 130, Spread = 70, Peak0 = 2, Peak1 = 5, Forest0 = 0, Forest1 = 2, Field0 = 0, Field1 = 2, Tall = 0.75f, Step = 14, Strong = 52, Homes = 3, Reach = 2.6f, Sprawl = 1f, Subs = 1, Parks = 3 },
        new Plan { W0 = 360, W1 = 420, H0 = 136, H1 = 156, Down = 0.3f, DownH = 0.46f, MallW = 72, MallH = 44, Spacing = 32, Route = 240, Routes = 4, CongX = 72, CongY = 36, Towers = 2, Hill0 = 200, Hill1 = 280, MinLeft = 210, Spread = 200, Peak0 = 4, Peak1 = 9, Forest0 = 2, Forest1 = 5, Field0 = 3, Field1 = 6, Tall = 0.8f, Step = 15, Strong = 46, Homes = 3, Reach = 1.7f, Sprawl = 0.5f, Subs = 0, Parks = 0 },
        // 地方（BELT）: 地方都市の系統で、町は小さく田畑が広い（平野の農村と宿場町・city-rail-form.md §7 BELT）
        new Plan { W0 = 260, W1 = 320, H0 = 104, H1 = 124, Down = 0.28f, DownH = 0.42f, MallW = 64, MallH = 40, Spacing = 34, Route = 200, Routes = 4, CongX = 56, CongY = 28, Towers = 1, Hill0 = 220, Hill1 = 300, MinLeft = 240, Spread = 200, Peak0 = 3, Peak1 = 7, Forest0 = 2, Forest1 = 5, Field0 = 5, Field1 = 9, Tall = 0.6f, Step = 17, Strong = 40, Homes = 2, Reach = 1.5f, Sprawl = 0.45f, Subs = 0, Parks = 0 },
        // 山間（VALE）: 町は谷に沿う細長い家並みで、北と南の谷底は川沿いの田（city-rail-form.md §7 VALE）
        new Plan { W0 = 130, W1 = 160, H0 = 84, H1 = 100, Down = 0.3f, DownH = 0.42f, MallW = 56, MallH = 34, Spacing = 40, Route = 150, Routes = 3, CongX = 44, CongY = 24, Towers = 1, Hill0 = 330, Hill1 = 420, MinLeft = 330, Spread = 180, Peak0 = 7, Peak1 = 12, Forest0 = 4, Forest1 = 8, Field0 = 2, Field1 = 5, Tall = 0.55f, Step = 19, Strong = 36, Homes = 2, Reach = 1.3f, Sprawl = 0.45f, Subs = 0, Parks = 0 },
        // 辺境（FARN）: 今は山間と同じ（島々の作りは次の段）
        new Plan { W0 = 180, W1 = 226, H0 = 84, H1 = 100, Down = 0.3f, DownH = 0.42f, MallW = 56, MallH = 34, Spacing = 40, Route = 150, Routes = 3, CongX = 44, CongY = 24, Towers = 1, Hill0 = 330, Hill1 = 420, MinLeft = 330, Spread = 180, Peak0 = 7, Peak1 = 12, Forest0 = 4, Forest1 = 8, Field0 = 2, Field1 = 5, Tall = 0.55f, Step = 19, Strong = 36, Homes = 2, Reach = 1.3f, Sprawl = 0.45f, Subs = 0, Parks = 0 },
    };

    // 州の市場の型（MapRegions.Areas の Market と同じ番号）
    public static Market MarketOf(int area) => (Market)Mathf.Clamp(area, 0, (int)Market.Farn);

    // 市場の型の形の系統: 都心・近郊は大都市、地方中核・地方は地方都市、山間・辺境は山間
    public static Kind KindOf(Market market) => market <= Market.Ring ? Kind.Metro : market <= Market.Belt ? Kind.Town : Kind.Valley;

    // 3D の地形を組めないとき（PNG の旧の絵のまま）の声の置き場
    public static readonly AreaLayout Legacy = MakeLegacy();

    static AreaLayout MakeLegacy()
    {
        var layout = new AreaLayout { IsLegacy = true, CityFocusX = 440f * Width / 716f, Key = "legacy" };
        for (var i = 0; i < Voices; i++)
        {
            layout.Pins[i] = OldPins[i];
            layout.Marks[i] = OldMarks[i];
            layout.Tags[i] = OldTags[i];
        }
        return layout;
    }

    // area は州の番号（MapRegions.Areas の並び）、coverageLevel は自社の電波の段、houseLevel は家の多さ 0〜2
    // 街の形は対局の種で変えず、市場の型ごとに 1 枚（人の答え 20261204-97fb2729・20261205-286be22d）。形の種は系統の今の形を引き継ぐ（都心は今のソム州の形）
    public static readonly long[] Crafted = { 11, 11, 23, 23, 37, 37 };

    public static AreaLayout For(long seed, int area, int coverageLevel, int houseLevel)
    {
        var market = MarketOf(area);
        var kind = KindOf(market);
        var shape = Crafted[(int)market];
        var random = new System.Random(MapGeometry.Mix(shape, 0x6172, area + 1));
        float F(float a, float b) => a + (float)random.NextDouble() * (b - a);
        var plan = Plans[(int)market];
        var layout = new AreaLayout
        {
            Key = market + "|" + area + "|" + coverageLevel + "|" + houseLevel,
            DecorSeed = MapGeometry.Mix(shape, 0x7472, area + 1),
            HouseSeed = MapGeometry.Mix(shape, 0x686f, area + 1),
            HouseLevel = Mathf.Clamp(houseLevel, 0, 2),
            Mirror = random.NextDouble() < 0.5,
            Type = kind,
            Place = market,
            CityTowers = plan.Towers,
            BuildingTall = plan.Tall,
            BuildingStep = plan.Step,
        };

        // 海岸: 岸の位置・傾き・波打ち。岸の続く長さ（from〜to）の外は陸が張り出す（湾・岬）
        var coastBase = F(800f, 872f);
        var slant = F(-0.14f, 0.14f);
        float a1 = F(6f, 16f), f1 = F(0.02f, 0.05f), p1 = F(0f, 6.28f), a2 = F(2f, 6f), f2 = F(0.08f, 0.14f), p2 = F(0f, 6.28f);
        var from = random.NextDouble() < 0.45 ? F(-60f, 10f) : F(30f, 110f);
        var to = random.NextDouble() < 0.45 ? F(334f, 400f) : F(230f, 310f);
        if (to - from < 180f) to = from + 180f;
        layout._coast = new float[(int)Height - CoastFrom * 2 + 1];
        for (var i = 0; i < layout._coast.Length; i++)
        {
            var y = i + CoastFrom;
            var bend = y < from ? (from - y) * (from - y) / 30f : y > to ? (y - to) * (y - to) / 30f : 0f;
            layout._coast[i] = coastBase + slant * (y - Height / 2f) + a1 * Mathf.Sin(f1 * y + p1) + a2 * Mathf.Sin(f2 * y + p2) + bend;
        }

        // 街区: 傾けた楕円（半径 ra・rb・長い街路の向き u）。岸から 34px 以上内側、下の凡例の上
        var ra = F(plan.W0, plan.W1) / 2f;
        var rb = F(plan.H0, plan.H1) / 2f;
        var theta = F(-0.22f, 0.22f);
        // 山間の町は谷に沿って南北に細長い（東西に長い楕円では谷底が地図の 3 割の平地になった・scratch/area-metro/probe）
        if (market == Market.Vale) theta += Mathf.PI / 2f;
        var u = new Vector2(Mathf.Cos(theta), Mathf.Sin(theta));
        var n = new Vector2(-u.y, u.x);
        var halfW = Mathf.Sqrt(ra * ra * u.x * u.x + rb * rb * u.y * u.y);
        var halfH = Mathf.Sqrt(ra * ra * u.y * u.y + rb * rb * u.x * u.x);
        var cy = F(halfH + 34f, Height - halfH - 58f);
        var nearCoast = float.MaxValue;
        for (var y = cy - halfH - 10f; y <= cy + halfH + 10f; y += 2f) nearCoast = Mathf.Min(nearCoast, layout.CoastCanon(y));
        var cxMax = nearCoast - 34f - halfW;
        var cxMin = Mathf.Max(halfW + plan.MinLeft, cxMax - plan.Spread);
        // 湾で岸が迫ると大都市の楕円が西の山地まで食い込むので、岸までの幅に縮める
        if (cxMin > cxMax && kind == Kind.Metro)
        {
            ra *= Mathf.Max(0.7f, (nearCoast - 34f - plan.MinLeft) / (2f * halfW));
            halfW = Mathf.Sqrt(ra * ra * u.x * u.x + rb * rb * u.y * u.y);
            halfH = Mathf.Sqrt(ra * ra * u.y * u.y + rb * rb * u.x * u.x);
            cxMax = nearCoast - 34f - halfW;
            cxMin = Mathf.Max(halfW + plan.MinLeft, cxMax - plan.Spread);
        }
        var cx = cxMin < cxMax ? F(cxMin, cxMax) : cxMax;
        var center = new Vector2(cx, cy);
        var core = Rect.MinMaxRect(cx - halfW, cy - halfH, cx + halfW, cy + halfH);
        var cityLeft = core.xMin;
        layout._urban = new Vector4(cx, cy, ra, rb);
        layout._urbanAxis = u;
        layout._reach = plan.Reach;
        layout._sprawl = plan.Sprawl;
        bool InCore(Vector2 p)
        {
            var d = p - center;
            float x = Vector2.Dot(d, u) / ra, y = Vector2.Dot(d, n) / rb;
            return x * x + y * y <= 1f;
        }

        // 山地（西の帯）: 幅と山。山間は街のすぐ西まで山が迫る
        layout.HillEdge = Mathf.Clamp(F(plan.Hill0, plan.Hill1), 150f, Mathf.Max(150f, cityLeft + 30f));
        // 山間は西の山すそが町の西の縁まで来る（山すそが町から 200px 離れ、間が空き地の平地になった）
        if (market == Market.Vale) layout.HillEdge = Mathf.Max(layout.HillEdge, cityLeft - 20f);
        var peaks = new List<Vector4>();
        var peakCount = random.Next(plan.Peak0, plan.Peak1);
        for (var tries = 0; tries < 300 && peaks.Count < peakCount; tries++)
        {
            var p = new Vector4(F(16f, layout.HillEdge - 40f), F(30f, Height - 30f), F(30f, 55f), F(26f, 38f));
            var apart = true;
            foreach (var q in peaks) if (Vector2.Distance(p, q) < 42f) { apart = false; break; }
            if (apart) peaks.Add(p);
        }
        layout.Peaks = peaks.ToArray();
        var forests = new List<Rect>();
        var forestCount = random.Next(plan.Forest0, plan.Forest1);
        for (var tries = 0; tries < 80 && forests.Count < forestCount; tries++)
        {
            var w = F(50f, 90f);
            var h = F(34f, 46f);
            var r = new Rect(F(6f, Mathf.Max(8f, layout.HillEdge - w)), F(20f, Height - 20f - h), w, h);
            var apart = r.xMax < cityLeft - 4f;
            foreach (var o in forests) if (r.Overlaps(o)) apart = false;
            if (apart) forests.Add(r);
        }
        layout.Forests = forests.ToArray();

        // ビル街（街区の中で海寄り）と、その上か下の端に掛かるモール。駅はビル街の西の端
        var down = new Vector2(plan.Down * ra * 2f, plan.DownH * rb * 2f);
        var downCenter = center + u * (F(0f, 0.3f) * ra) + n * (F(-0.15f, 0.15f) * rb);
        layout.BuildingArea = new Rect(downCenter - down / 2f, down);
        var mallTop = random.NextDouble() < 0.5;
        var station = new Vector2(layout.BuildingArea.xMin + F(0f, down.x * 0.35f), downCenter.y + F(-0.3f, 0.3f) * down.y);

        // 線路: 駅を通る斜めの線（向きは種）。海に入る手前で止める
        var psi = F(0.18f, 0.42f) * (random.NextDouble() < 0.5 ? 1f : -1f);
        var dir = new Vector2(Mathf.Cos(psi), Mathf.Sin(psi));
        // 線路の網だけの乱数（足しても街の形の乱数の並びを変えない）
        var railRandom = new System.Random(MapGeometry.Mix(shape, 0x7261, area + 1));
        float R(float a, float b) => a + (float)railRandom.NextDouble() * (b - a);
        // 山間の駅は街から外れた所に 1 つだけ（人の答え 20261205-52e118d6「街から外れてる所に1駅あるだけ」）。線路の向きに沿って山側へずらす
        if (kind == Kind.Valley)
        {
            station -= dir * ra * R(0.5f, 0.7f);
            for (var i = 0; i < 40 && layout.UrbanRadiusCanon(station.x, station.y) < 1.15f; i++) station -= dir * 8f;
        }
        // 西の端は山地の縁より東（大都市の街区が山地まで広がると、山側の線路が凡例の下の短い区間だけになった）
        var lw = Mathf.Max(40f, Mathf.Min(ra * F(0.7f, 1f), (station.x - Mathf.Max(110f, layout.HillEdge + 30f)) / dir.x));
        var le = ra * F(0.6f, 0.95f);
        var railCity = new List<Vector2>();
        foreach (var t in new[] { -lw, -lw * 2f / 3f, -lw / 3f, 0f, le / 3f, le * 2f / 3f, le })
        {
            var p = station + dir * t;
            if (t > 0f && (layout.SeaDepthCanon(p.x, p.y) > -24f || p.y < 12f || p.y > Height - 12f)) break;
            railCity.Add(p);
        }
        // 街路: 長い向き u の平行線と、少し傾いた横の線（楕円で切る）。たまに抜けを作る
        var streets = new List<Vector2[]>();
        for (var off = -rb + plan.Spacing * 0.6f; off < rb; off += plan.Spacing)
        {
            var half = ra * Mathf.Sqrt(Mathf.Max(0f, 1f - off * off / (rb * rb)));
            if (half < 14f) continue;
            var o = center + n * off;
            streets.Add(new[] { o - u * half, o + u * half });
        }
        var crossAngle = theta + Mathf.PI / 2f + F(-0.3f, 0.3f);
        var cross = new Vector2(Mathf.Cos(crossAngle), Mathf.Sin(crossAngle));
        for (var s = -ra + plan.Spacing * 0.7f; s < ra; s += plan.Spacing * 1.25f)
        {
            var skip = random.NextDouble() < 0.15;
            var o = center + u * s;
            float t0 = float.MaxValue, t1 = float.MinValue;
            for (var t = -2f * rb; t <= 2f * rb; t += 2f)
                if (InCore(o + cross * t)) { t0 = Mathf.Min(t0, t); t1 = Mathf.Max(t1, t); }
            if (!skip && t1 - t0 > 16f) streets.Add(new[] { o + cross * t0, o + cross * t1 });
        }
        // 郊外の街路: 街区の外も家の続く所まで粗い格子（道の無い所に家が等間隔に並んで見えた・Sol の検収 20261204）。陸の上で、山地と街区の中は通さない
        if (kind != Kind.Valley)
        {
            // 家の詰まりが 0.45 を割る所で止める（家並みの切れた先まで格子が続き、空き地に方眼を敷いたように見えた・Sol の検収 20261204）
            var edge = plan.Reach;
            float Reach(Vector2 p)
            {
                var d = p - center;
                float x = Vector2.Dot(d, u) / ra, y = Vector2.Dot(d, n) / rb;
                return Mathf.Sqrt(x * x + y * y);
            }
            void Runs(Vector2 o, Vector2 along, float half)
            {
                var run = new List<Vector2>();
                for (var t = -half; t <= half + 0.1f; t += 4f)
                {
                    var p = o + along * t;
                    var r = Reach(p);
                    var ok = r >= 0.97f && layout.UrbanCanon(p.x, p.y) >= 0.45f && p.y > -10f && p.y < Height + 10f && SeaDepthCanon(layout, p) < -14f;
                    if (ok) run.Add(p);
                    if ((!ok || t + 4f > half + 0.1f) && run.Count > 0)
                    {
                        if (run.Count >= 6) streets.Add(new[] { run[0], run[run.Count - 1] });
                        run.Clear();
                    }
                }
            }
            for (var off = -rb * edge; off <= rb * edge; off += plan.Spacing * 1.7f) Runs(center + n * off, u, ra * edge);
            for (var s = -ra * edge; s <= ra * edge; s += plan.Spacing * 2.1f) Runs(center + u * s, cross, rb * edge * 1.3f);
        }
        layout.Streets = streets.ToArray();
        // 街区（長い街路と横の街路に囲まれた所）の中心と半分の長さ。大都市の芯はここに大きな建物を建てる（AreaTerrainBuilder）
        var cells = new List<Vector4>();
        var cot = Vector2.Dot(cross, u) / Vector2.Dot(cross, n);
        var halfN = plan.Spacing / 2f - 4.5f;
        var halfU = plan.Spacing * 0.625f - 3.5f - Mathf.Abs(cot) * halfN;
        for (var off = -rb + plan.Spacing * 0.6f; off + plan.Spacing < rb; off += plan.Spacing)
        {
            var mid = off + plan.Spacing / 2f;
            for (var s = -ra + plan.Spacing * 0.7f; s < ra; s += plan.Spacing * 1.25f)
            {
                var c = center + u * (s + plan.Spacing * 0.625f + mid * cot) + n * mid;
                if (halfU > 4f && InCore(c)) cells.Add(new Vector4(c.x, c.y, halfU, halfN));
            }
        }
        layout.Blocks = cells.ToArray();
        layout.BlockAngle = theta;

        // 道: 西の端から峠を越えて街を横切り、海岸へ
        var hOff = F(-0.35f, 0.35f) * rb;
        var bow = F(-8f, 8f);
        var cityHighway = new Vector2[7];
        for (var i = 0; i < cityHighway.Length; i++)
        {
            var k = i / (cityHighway.Length - 1f);
            cityHighway[i] = center + u * (-ra + 2f * ra * k) + n * (hOff + bow * Mathf.Sin(k * Mathf.PI));
        }
        var passX = Mathf.Min(layout.HillEdge * F(0.35f, 0.6f), cityLeft - 60f);
        var yEntry = F(140f, 250f);
        var junctionY = Mathf.Clamp(cityHighway[cityHighway.Length - 1].y + F(10f, 50f), Mathf.Max(from, 0f) + 30f, Mathf.Min(to, Height) - 30f);
        var junction = new Vector2(layout.CoastCanon(junctionY) - 16f, junctionY);
        var highway = new List<Vector2> { new Vector2(-24f, yEntry), new Vector2(passX * 0.5f, yEntry + F(-14f, 14f)), new Vector2(passX, F(cityHighway[0].y - 40f, cityHighway[0].y + 30f)) };
        highway.AddRange(cityHighway);
        highway.Add((cityHighway[cityHighway.Length - 1] + junction) / 2f + new Vector2(0f, F(-6f, 10f)));
        highway.Add(junction);
        layout.Highway = Wiggle(highway, random, 22f, 3f);
        // 海岸道路: 岸に沿って 15px 内側
        var coastRoad = new List<Vector2>();
        for (var y = Mathf.Max(from + 8f, 4f); y <= Mathf.Min(to - 8f, Height - 4f); y += 18f) coastRoad.Add(new Vector2(layout.CoastCanon(y) - 15f, y));
        layout.CoastRoad = coastRoad.ToArray();
        // 地下の圏外の経路（西）: 峠の前後の道に沿う
        var routeWest = new List<Vector2>();
        foreach (var p in layout.Highway) if (p.x >= passX * 0.4f && p.x <= passX * 1.35f) routeWest.Add(p + new Vector2(0f, -6f));
        layout.RouteWest = routeWest.Count >= 2 ? routeWest.ToArray() : new Vector2[0];

        // 地下の経路（声「駅から先」）: 駅を通って長い向きに延びる。駅より西が圏外の区間
        var su = Vector2.Dot(station - center, u);
        // 西の端は山地の手前で止める（山の上では高さの分だけ上に描かれ、地下の経路が山を越えて見えた・コードレビュー 20261204）
        var start = Mathf.Max(-plan.Route * F(0.45f, 0.6f), (layout.HillEdge + 10f - center.x) / u.x - su);
        var route = new List<Vector2>();
        var stationIndex = 0;
        for (var i = 0; i < plan.Routes; i++)
        {
            var t = start + plan.Route * i / (plan.Routes - 1f);
            // 経路は駅を通る（駅から横にずらすと丸が鉄道から離れて見えた・人の答え 20261205-adc553c1）。揺れは小さく
            var p = station + u * t + n * (F(-6f, 6f) * 0.4f);
            if (route.Count >= 2 && (layout.SeaDepthCanon(p.x, p.y) > -20f || p.x > Width - 20f)) break;
            if (Mathf.Abs(t) < Mathf.Abs(start + plan.Route * stationIndex / (plan.Routes - 1f))) stationIndex = i;
            route.Add(new Vector2(Mathf.Max(p.x, 20f), p.y));
        }
        // 駅に一番近い点は駅そのものに置く（経路の丸が駅から始まる）
        if (route.Count > 0) route[stationIndex] = station;
        layout.RoutePoints = route.ToArray();
        layout.RouteStation = Mathf.Clamp(stationIndex, 1, route.Count - 1);

        // 川: 山地の上か下の端から、街の南か北を回って海へ
        var south = random.NextDouble() < 0.65;
        var fromTop = random.NextDouble() < 0.5;
        // 源は街の西端より西（東に置くと街の手前で折り返して輪や三角に見えた・検収 20261204）
        var sx = Mathf.Clamp(F(layout.HillEdge - 90f, layout.HillEdge + 30f), 30f, Mathf.Max(32f, cityLeft - 70f));
        var bank = south ? core.yMax + F(14f, 30f) : core.yMin - F(16f, 30f);
        bank = Mathf.Clamp(bank, 14f, Height - 14f);
        var mouthY = Mathf.Clamp(bank + F(-12f, 30f), Mathf.Max(from, 0f) + 24f, Mathf.Min(to, Height) - 24f);
        var upper = new List<Vector2> { new Vector2(sx, fromTop ? -24f : Height + 24f), new Vector2(Mathf.Min(sx + F(-20f, 20f), cityLeft - 45f), fromTop ? F(50f, 90f) : Height - F(50f, 90f)), new Vector2(cityLeft - F(10f, 30f), bank) };
        var lower = new List<Vector2> { upper[upper.Count - 1], new Vector2(cx, bank + F(-8f, 8f)), new Vector2(core.xMax + 10f, (bank + mouthY) / 2f), new Vector2(layout.CoastCanon(mouthY) + 6f, mouthY) };
        layout.RiverUpper = Wiggle(upper, random, 24f, 6f);
        layout.RiverLower = Wiggle(lower, random, 30f, 6f);

        // モールは駅から線路沿いに進んだ所の、線路の脇（線路に垂直に箱の半幅＋12px ずらす。線路が街の中で直線なので貫かない）。
        // 側と進む量を種の順に試し、地下の経路に掛からない所へ（箱の陰に経路の丸が隠れた・検収 20261204）。箱の高さで奥（上）が隠れる分も広げて見る
        var mallTries = new List<Vector2>();
        var go0 = F(0.3f, 0.7f);
        foreach (var sideSign in new[] { mallTop ? -1f : 1f, mallTop ? 1f : -1f })
            foreach (var go in new[] { go0, 0.2f, 0.5f, 0.8f, 1.1f })
            {
                var across = new Vector2(-dir.y, dir.x) * sideSign;
                var halfAcross = (plan.MallW * Mathf.Abs(across.x) + plan.MallH * Mathf.Abs(across.y)) / 2f + 12f;
                mallTries.Add(station + dir * (go * down.x + plan.MallW * 0.3f) + across * halfAcross);
            }
        foreach (var tried in mallTries)
        {
            var c = tried;
            // 海に掛かるなら駅の方へ戻す
            for (var tries = 0; tries < 8 && layout.SeaDepthCanon(c.x + plan.MallW / 2f, c.y) > -10f; tries++) c -= dir * 12f;
            var rect = new Rect(c.x - plan.MallW / 2f, c.y - plan.MallH / 2f, plan.MallW, plan.MallH);
            layout.MallArea = rect;
            var shade = Rect.MinMaxRect(rect.xMin - 10f, rect.yMin - 24f, rect.xMax + 10f, rect.yMax + 10f);
            // 川もまたがない（箱が川の上に建って見えた・検収 20261204）
            if (!Hits(layout.RoutePoints, shade) && !Hits(layout.RiverUpper, shade) && !Hits(layout.RiverLower, shade)) break;
        }

        // 住宅地: ビル街の西（声「住宅地」）・東・モールと反対の側。人口の多い州は郊外にも
        var blocks = layout.BuildingArea;
        var homes = Rect.MinMaxRect(core.xMin + halfW * 0.12f, cy - halfH * 0.6f, Mathf.Max(blocks.xMin - 8f, core.xMin + halfW * 0.12f + 40f), cy + halfH * 0.7f);
        var houses = new List<Rect> { homes };
        var east = Rect.MinMaxRect(blocks.xMax + 6f, downCenter.y - down.y * 0.6f, core.xMax - halfW * 0.08f, downCenter.y + down.y * 0.6f);
        if (east.width >= 24f) houses.Add(east);
        var below = layout.MallArea.center.y < blocks.center.y;
        var side = below ? Rect.MinMaxRect(blocks.xMin, blocks.yMax + 6f, blocks.xMin + down.x * 0.7f, Mathf.Min(core.yMax, blocks.yMax + 46f)) : Rect.MinMaxRect(blocks.xMin, Mathf.Max(core.yMin, blocks.yMin - 46f), blocks.xMin + down.x * 0.7f, blocks.yMin - 6f);
        if (plan.Homes >= 3 && side.height >= 16f) houses.Add(side);
        var suburbs = new[]
        {
            new Rect(cityLeft - 58f, cy + F(-24f, 24f) - 18f, 46f, 36f),
            new Rect(cx + F(-80f, 60f), core.yMin - 44f, 64f, 32f),
        };
        for (var i = 0; i < layout.HouseLevel; i++)
            if (suburbs[i].yMin >= 8f && suburbs[i].xMin >= 8f) houses.Add(suburbs[i]);
        layout.HouseAreas = houses.ToArray();

        // 屋内の層で囲む住宅の一角: 住宅地の中で線路と大通りに掛からない 56×32（無ければ住宅地の中心）。住宅地ごと囲むと道と線路まで斜線が掛かり、どの家の話か分からなかった（検収 20261204）
        layout.Homes = new Rect(homes.center.x - 28f, homes.center.y - 16f, 56f, 32f);
        foreach (var dy in new[] { 0f, -24f, 24f })
            foreach (var dx in new[] { 0f, -30f, 30f, -60f, 60f })
            {
                var block = new Rect(homes.center.x - 28f + dx, homes.center.y - 16f + dy, 56f, 32f);
                var room = new Rect(block.x - 4f, block.y - 4f, block.width + 8f, block.height + 8f);
                if (!homes.Contains(block.min) || !homes.Contains(block.max) || Hits(railCity.ToArray(), room) || Hits(layout.Highway, room)) continue;
                layout.Homes = block;
                goto homesChosen;
            }
        homesChosen:

        // 大都市の副都心と公園（空撮で高層の塊は主と副の数か所に分かれ、間を中層の街と公園が埋める・調べ 20261203-ac719603）
        Rect Grow(Rect r, float g) => new Rect(r.x - g, r.y - g, r.width + g * 2f, r.height + g * 2f);
        var keepOut = new List<Rect> { Grow(layout.BuildingArea, 16f), Grow(layout.MallArea, 14f), Grow(layout.Homes, 10f) };
        bool Free(Rect r)
        {
            if (r.xMin < 12f || r.yMin < 12f || r.yMax > Height - 12f || !InCore(r.center)) return false;
            if (layout.SeaDepthCanon(r.xMax, r.yMin) > -20f || layout.SeaDepthCanon(r.xMax, r.yMax) > -20f) return false;
            foreach (var o in keepOut) if (o.Overlaps(r)) return false;
            var wide = Grow(r, 8f);
            foreach (var q in layout.RoutePoints) if (wide.Contains(q)) return false;
            return !Hits(railCity.ToArray(), wide) && !wide.Contains(station);
        }
        var subs = new List<Rect>();
        var parks = new List<Rect>(layout.Forests);
        var parkCount = 0;
        for (var tries = 0; tries < 120 && (subs.Count < plan.Subs || parkCount < plan.Parks); tries++)
        {
            var sub = subs.Count < plan.Subs;
            var size = sub ? (subs.Count == 0 ? new Vector2(92f, 48f) : new Vector2(70f, 40f)) : new Vector2(F(44f, 64f), F(28f, 38f));
            var at = center + u * (F(-0.8f, 0.8f) * ra) + n * (F(-0.7f, 0.7f) * rb);
            var r = new Rect(at - size / 2f, size);
            if (!Free(r)) continue;
            keepOut.Add(Grow(r, 12f));
            if (sub) subs.Add(r);
            else { parks.Add(r); parkCount++; }
        }
        layout.SubCenters = subs.ToArray();
        layout.Forests = parks.ToArray();

        // 夕方の混雑: 駅からビル街へ寄った所の、ゆがんだ楕円
        var busy = Vector2.Lerp(station, downCenter, 0.45f);
        var congestion = new Vector2[9];
        for (var i = 0; i < congestion.Length; i++)
        {
            var angle = i * Mathf.PI * 2f / congestion.Length + F(-0.15f, 0.15f);
            var scale = F(0.85f, 1.15f);
            congestion[i] = busy + new Vector2(Mathf.Cos(angle) * plan.CongX * scale, Mathf.Sin(angle) * plan.CongY * scale);
        }
        layout.CongestionArea = congestion;

        // 田畑: 山地と街の間の平地（街区・海・山の上を避ける）
        var fields = new List<Rect>();
        var fieldCount = random.Next(plan.Field0, plan.Field1);
        var grown = new Rect(core.x - 14f, core.y - 14f, core.width + 28f, core.height + 28f);
        for (var tries = 0; tries < 80 && fields.Count < fieldCount; tries++)
        {
            var w = F(44f, 90f);
            var h = F(26f, 46f);
            var r = new Rect(F(layout.HillEdge - 30f, Mathf.Max(layout.HillEdge, nearCoast - 60f - w)), F(16f, Height - 60f - h), w, h);
            var ok = !r.Overlaps(grown) && layout.SeaDepthCanon(r.xMax, r.yMin) < -20f && layout.SeaDepthCanon(r.xMax, r.yMax) < -20f && layout.GroundCanon(r.center.x, r.center.y) < 14f;
            foreach (var o in fields) if (r.Overlaps(o)) ok = false;
            if (ok) fields.Add(r);
        }
        layout.Fields = fields.ToArray();

        // 線路: 西の端から山地を通って駅へ
        // 下から入るときも凡例の帯（y 272〜）より上（海が西の州では右下の凡例の下を通り、山側の線路の印が線から押し出された）
        // 海が西の州（鏡）は山地が東になり、下から入ると右下の凡例に掛かって山側の線路の印が押し出されたので上から入れる
        var low = random.NextDouble() >= 0.5 && !layout.Mirror;
        var yRail = low ? F(214f, 246f) : F(40f, 100f);
        // 駅へは街の線路の向きのまま入る（折れ目が定規で折ったように見えた・検収 20261204）。角は丸める
        var into = (railCity[1] - railCity[0]).normalized;
        var railWest = new List<Vector2> { new Vector2(-24f, yRail), new Vector2(railCity[0].x * F(0.3f, 0.5f), yRail + F(-18f, 18f)), railCity[0] - into * 60f, railCity[0] };
        // 線路は揺らさない（起伏の上に貼ると揺れが増して波打って見えた・検収 20261204）
        layout.RailWest = Smooth(Wiggle(railWest, random, 40f, 0f), 4);
        layout.RailEast = railCity.ToArray();
        layout.Station = station;
        BuildRailNetwork(layout, market, station, dir, center, ra, rb, R);
        if (market == Market.Vale) ValleyFloor(layout, center, halfW, R);
        // モールは網の線（環状線・私鉄・支線・高速鉄道）もまたがない。網は置いた後にできるので、掛かれば同じ候補から選び直す（モールの屋根の下で支線が隠れた・Sol の検収 20261205 v9）
        bool MallBlocked(Rect rect, bool others)
        {
            var shade = Rect.MinMaxRect(rect.xMin - 10f, rect.yMin - 24f, rect.xMax + 10f, rect.yMax + 10f);
            if (layout.RailLines.Any(l => Hits(l, shade)) || Hits(layout.Shinkansen, shade)) return true;
            if (!others) return false;
            if (Hits(layout.RoutePoints, shade) || Hits(layout.RiverUpper, shade) || Hits(layout.RiverLower, shade) || Hits(layout.RailWest, rect) || Hits(layout.RailEast, rect)) return true;
            if (rect.Overlaps(layout.BuildingArea) || rect.Overlaps(layout.Homes) || layout.SubCenters.Any(r => r.Overlaps(rect)) || layout.SeaDepthCanon(rect.xMax, rect.center.y) > -10f) return true;
            return rect.yMin < 12f || rect.yMax > Height - 60f;
        }
        if (MallBlocked(layout.MallArea, false))
            foreach (var tried in mallTries)
            {
                var rect = new Rect(tried.x - plan.MallW / 2f, tried.y - plan.MallH / 2f, plan.MallW, plan.MallH);
                if (!MallBlocked(rect, true)) { layout.MallArea = rect; break; }
            }
        // 道と線路は谷を通す（山の頂が道の上にあると、峠の札と印が起伏の分だけ線から大きく外れた）
        var keep = new List<Vector4>();
        foreach (var peak in layout.Peaks)
            if (LineDistance(layout.Highway, peak) > peak.w * 0.8f && LineDistance(layout.RailWest, peak) > peak.w * 0.8f) keep.Add(peak);
        layout.Peaks = keep.ToArray();

        if (market == Market.Farn) Islands(layout, center, ra, rb, R);

        // 川が横切る田畑は外す（畑の上を川が通って見えた・検収 20261204）
        var dryFields = new List<Rect>();
        foreach (var f in layout.Fields)
        {
            var shore = new Rect(f.x - 6f, f.y - 6f, f.width + 12f, f.height + 12f);
            if (!Hits(layout.RiverUpper, shore) && !Hits(layout.RiverLower, shore)) dryFields.Add(f);
        }
        layout.Fields = dryFields.ToArray();

        // 基地局: 街の局（区分の数・西から順）と、電波の段の数だけ道と線路の上に足す（置き場の順は種で決め、段が上がっても前の局は動かない）
        var cityTowers = new[] { center - u * (ra * 0.55f) + n * (F(-0.3f, 0.3f) * rb), downCenter + n * (F(-0.2f, 0.2f) * down.y), center + u * (ra * 0.62f) + n * (F(-0.3f, 0.3f) * rb) };
        var towers = new List<Vector2>();
        if (plan.Towers == 1) towers.Add(cityTowers[1]);
        else for (var i = 0; i < plan.Towers; i++) towers.Add(cityTowers[i]);
        // 街の局はモールの陰と地下の経路の丸の上を避けて西へずらす（局がモールと経路に重なって形が読めなかった・検収 20261204）
        for (var i = 0; i < towers.Count; i++)
            for (var tries = 0; tries < 4; tries++)
            {
                var m = layout.MallArea;
                var bad = Rect.MinMaxRect(m.xMin - 12f, m.yMin - 14f, m.xMax + 12f, m.yMax + 12f).Contains(towers[i]);
                foreach (var q in layout.RoutePoints) if (Vector2.Distance(q, towers[i]) < 14f) bad = true;
                if (!bad) break;
                towers[i] -= u * 30f;
            }
        // 局が地下の経路の破線の上なら、経路から離れる向きへ横にずらす（鉄塔が破線を横切り経路が途切れて見えた・Sol の検収 20261205 v22）
        // 塔は高さ 54 の分だけ画面の上へ伸びるので、足元の真上（y が小さい側）に経路・線路（街の局は道も）が来る所と、頭が上端で切れる所も避ける。道と線路の脇の局は線の奥（上）に建てる（手前に建てると線路を隠した・Sol の検収 20261205 v24）
        bool Hides(Vector2[] line, Vector2 p)
        {
            for (var i = 0; i + 1 < line.Length; i++)
            {
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(line[i], line[i + 1]) / 3f));
                for (var k = 0; k <= steps; k++)
                {
                    var q = Vector2.Lerp(line[i], line[i + 1], (float)k / steps);
                    if (Mathf.Abs(q.x - p.x) < 9f && q.y > p.y - 44f && q.y < p.y + 10f) return true;
                }
            }
            return false;
        }
        bool RouteHidden(Vector2 p) => p.y < 50f || Hides(layout.RoutePoints, p) || Hides(layout.RouteWest, p) || Hides(layout.RailWest, p) || Hides(layout.RailEast, p) || layout.RailLines.Any(l => Hides(l, p));
        bool CityHidden(Vector2 p) => RouteHidden(p) || Hides(layout.Highway, p) || Hides(layout.CoastRoad, p);
        for (var i = 0; i < towers.Count; i++)
            if (CityHidden(towers[i]))
                foreach (var shift in new[] { n * 20f, -n * 20f, u * 24f, -u * 24f, n * 40f, -n * 40f })
                    if (!CityHidden(towers[i] + shift)) { towers[i] += shift; break; }
        layout.StrongCenter = homes.center;
        layout.StrongRadius = new Vector2(plan.Strong, plan.Strong * 0.52f);
        var candidates = new List<Vector2>();
        foreach (var line in new[] { layout.Highway, layout.RailWest, layout.RailEast, layout.CoastRoad }.Concat(layout.RailLines))
            for (var i = 0; i + 1 < line.Length; i++)
                for (var t = 0.125f; t < 1f; t += 0.25f) candidates.Add(Vector2.Lerp(line[i], line[i + 1], t) + new Vector2(0f, -12f));
        for (var i = candidates.Count - 1; i > 0; i--)
        {
            var j = random.Next(i + 1);
            (candidates[i], candidates[j]) = (candidates[j], candidates[i]);
        }
        var extra = 0;
        foreach (var c in candidates)
        {
            if (extra >= Mathf.Clamp(coverageLevel, 0, 4)) break;
            if (c.x < 16f || c.x > Width - 16f || c.y < 16f || c.y > Height - 16f || layout.SeaDepthCanon(c.x, c.y) > -12f || layout.GroundCanon(c.x, c.y) > 26f || RouteHidden(c) || layout.SeaDepthCanon(c.x, c.y - 36f) > -12f) continue;
            var apart = true;
            foreach (var o in towers) if (Vector2.Distance(o, c) < 110f) { apart = false; break; }
            if (!apart) continue;
            towers.Add(c);
            extra++;
        }
        layout.Towers = towers.ToArray();
        layout.TowerReach = 135f;
        layout.CityFocusX = cx;

        // 声: 峠道は西の道の一番高い所、山側の線路は山地の縁の線路、海岸道路は岸の道の中ほど。街の 4 つはモール・住宅地・地下の経路の圏外の区間・駅
        var mall = layout.MallArea;
        var hole = (route[layout.RouteStation - 1] + route[layout.RouteStation]) / 2f;
        var away = Vector2.Dot(n, hole - center) >= hOff ? n : -n;
        // 線の上の 3 つの番号札は線の 18px 上（線に載ると丸の下で線が切れて見えた・検収 20261204）。印は線の上に残す
        layout.Pins[0] = Highest(layout, layout.Highway, cityLeft - 20f) + Vector2.down * 18f;
        layout.Pins[1] = Nearest(layout.RailWest, Mathf.Min(layout.HillEdge - 20f, railCity[0].x - 30f)) + Vector2.down * 18f;
        // モールと住宅の番号札は囲いの外の上、印は建物の上（番号が囲いの縁を隠した・検収 20261204）
        layout.Pins[2] = new Vector2(mall.center.x, mall.yMin - 26f);
        // 番号札は経路の帯の外（経路の上に載ると区間が切れて見えた・検収 20261204）。駅から先の札と印は経路を挟んで両側、駅前の札はその反対側
        layout.Pins[3] = new Vector2(layout.Homes.center.x, layout.Homes.yMin - 18f);
        layout.Pins[4] = hole + away * 22f;
        layout.Pins[5] = station - away * 24f;
        layout.Pins[6] = CoastMiddle(layout.CoastRoad, (Mathf.Max(from, 40f) + Mathf.Min(to, Height - 40f)) / 2f) + Vector2.down * 18f;
        layout.Marks[2] = mall.center;
        layout.Marks[3] = layout.Homes.center;
        layout.Marks[4] = hole - away * 22f;
        layout.Marks[5] = busy + new Vector2(plan.CongX * 0.4f, 0f);
        // 島（鉄道なし）: 一周道路の声は道の西の端、海沿いの声は道の南の端（同じ道なので 2 つが同じ所に重なった）、港の声は港の脇、トンネルの声は陸の経路の上
        if (layout.NoRail)
        {
            var ring = layout.CoastRoad;
            Vector2 West() { var b = ring[0]; foreach (var q in ring) if (q.x < b.x) b = q; return b; }
            Vector2 South() { var b = ring[0]; foreach (var q in ring) if (q.y > b.y) b = q; return b; }
            layout.Pins[1] = West() + Vector2.down * 18f;
            layout.Pins[6] = South() + Vector2.down * 18f;
            layout.Pins[5] = layout.Station + Vector2.down * 22f;
            layout.Marks[5] = layout.Station;
            var rs = layout.RoutePoints;
            var tunnel = rs.Length >= 2 ? (rs[layout.RouteStation - 1] + rs[layout.RouteStation]) / 2f : center;
            layout.Pins[4] = tunnel + Vector2.down * 22f;
            layout.Marks[4] = tunnel;
        }
        // 街の番号札が海に出たら街の中心へ寄せる（モールの上が岸の曲がりで海になることがあった）
        for (var i = 2; i <= 5; i++)
            for (var tries = 0; tries < 12 && layout.SeaDepthCanon(layout.Pins[i].x, layout.Pins[i].y) > -8f; tries++)
                layout.Pins[i] += (center - layout.Pins[i]).normalized * 10f;
        // 街の 4 つの番号札は互いに 34px 離す（印も同じだけ動かす）
        for (var round = 0; round < 6; round++)
            for (var i = 2; i <= 5; i++)
                for (var j = 0; j < Voices; j++)
                {
                    if (j == i) continue;
                    var d = layout.Pins[i] - layout.Pins[j];
                    var dist = d.magnitude;
                    if (dist >= 34f) continue;
                    var push = (dist < 0.01f ? Vector2.down : d / dist) * (34f - dist);
                    layout.Pins[i] += push;
                    layout.Marks[i] += push;
                }
        // 押し合いで海に出た札は、もう一度陸へ寄せる（島の州で起きた）
        for (var i = 2; i <= 5; i++)
            for (var tries = 0; tries < 12 && layout.SeaDepthCanon(layout.Pins[i].x, layout.Pins[i].y) > -8f; tries++)
                layout.Pins[i] += (center - layout.Pins[i]).normalized * 10f;
        // 地物から置いた 3 つの印は、その線（道・線路・海岸道路）の上を札から少し進んだ所（旧の絵の上の相対位置のままだと住宅地や空き地に落ちた・検収 20261204）
        layout.Marks[0] = Along(layout.Highway, layout.Pins[0], 42f, layout.Pins, layout.Mirror);
        layout.Marks[1] = Along(layout.RailWest, layout.Pins[1], 42f, layout.Pins, layout.Mirror);
        layout.Marks[6] = Along(layout.CoastRoad, layout.Pins[6], 42f, layout.Pins, layout.Mirror);
        // 状態の札は旧の絵の番号札からの向きと幅のまま置き、Settle で重なりを解く
        for (var i = 0; i < Voices; i++) layout.Tags[i] = Move(OldTags[i], layout.Pins[i] - OldPins[i]);
        // 高さの分だけ絵の上で上にずらす
        var lift = Mathf.Cos(Pitch * Mathf.Deg2Rad);
        for (var i = 0; i < Voices; i++)
        {
            var up = layout.GroundCanon(layout.Pins[i].x, layout.Pins[i].y) * lift;
            layout.Pins[i].y -= up;
            layout.Tags[i].y -= up;
            layout.Marks[i].y -= layout.GroundCanon(layout.Marks[i].x, layout.Marks[i].y) * lift;
        }
        layout.RouteDrawn = Array.ConvertAll(layout.RoutePoints, p => new Vector2(p.x, p.y - layout.GroundCanon(p.x, p.y) * lift));
        // 山間は内陸の谷: 海を消し、海岸の線から東を山すそにする。線路は街外れの駅を通り抜けて東の山へ入る（途中駅・city-rail-form.md §4）
        if (market == Market.Vale) layout.Inland = true;
        if (layout.Mirror) layout.Flip();
        layout.Settle();
        // 番号札がほかの声の印（圏外・弱い・混雑の図記号）や線路・道の合流に重なったら、上へ逃がす（印の × が隠れた・Sol の検収 20261205）
        for (var round = 0; round < 4; round++)
            for (var i = 0; i < Voices; i++)
                for (var j = 0; j < Voices; j++)
                    if (i != j && Vector2.Distance(layout.Pins[i], layout.Marks[j]) < 20f)
                    {
                        // 逃がした先がほかの番号札から 22px 未満になるなら動かさない
                        var dest = layout.Pins[i] + Vector2.down * 14f;
                        var clear = dest.y > 8f;
                        for (var k = 0; k < Voices; k++) if (k != i && Vector2.Distance(dest, layout.Pins[k]) < 22f) clear = false;
                        if (clear) layout.Pins[i] = dest;
                    }
        // 番号札と印が経路・道・線路を隠すなら、近くで隠す量が一番少ない所へ逃がす（札が破線や線路を隠して追えなかった・Sol の検収 20261205 v7・v28）。
        // 線の上に置いた印（峠道・山側の線路・海岸道路）はその線の上を滑らせる。状態の札は逃がした後の番号札に付ける
        var lines = layout.ShownLines();
        for (var i = 0; i < Voices; i++) layout.Pins[i] = layout.Escape(lines, i, true);
        for (var i = 0; i < Voices; i++) layout.Marks[i] = layout.Escape(lines, i, false);
        layout.PlaceTags(lines);
        return layout;
    }

    // 折れ線が rect に入る（4px 刻みで見る）
    static bool Hits(Vector2[] line, Rect rect)
    {
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(line[i], line[i + 1]) / 4f));
            for (var k = 0; k <= steps; k++)
                if (rect.Contains(Vector2.Lerp(line[i], line[i + 1], (float)k / steps))) return true;
        }
        return false;
    }

    // 線分 a–b と c–d が交わる（端が触れるだけは数えない）
    static bool SegmentsCross(Vector2 a, Vector2 b, Vector2 c, Vector2 d)
    {
        float Side(Vector2 p, Vector2 q, Vector2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
        return Side(a, b, c) * Side(a, b, d) < 0f && Side(c, d, a) * Side(c, d, b) < 0f;
    }

    // 線分 a–b が折れ線と交わる
    static bool Crosses(Vector2 a, Vector2 b, Vector2[] line)
    {
        for (var k = 0; k + 1 < line.Length; k++)
        {
            if (Mathf.Max(a.x, b.x) < Mathf.Min(line[k].x, line[k + 1].x) || Mathf.Min(a.x, b.x) > Mathf.Max(line[k].x, line[k + 1].x)) continue;
            if (SegmentsCross(a, b, line[k], line[k + 1])) return true;
        }
        return false;
    }

    // 折れ線が rect を通る（線分ごとに rect で切り取る。4px 刻みで見る Hits より速い）
    static bool Crosses(Vector2[] line, Rect rect)
    {
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var a = line[i];
            var d = line[i + 1] - a;
            float t0 = 0f, t1 = 1f;
            bool Clip(float p, float q)
            {
                if (Mathf.Abs(p) < 1e-6f) return q >= 0f;
                var r = q / p;
                if (p < 0f) { if (r > t1) return false; if (r > t0) t0 = r; }
                else { if (r < t0) return false; if (r < t1) t1 = r; }
                return true;
            }
            if (Clip(-d.x, a.x - rect.xMin) && Clip(d.x, rect.xMax - a.x) && Clip(-d.y, a.y - rect.yMin) && Clip(d.y, rect.yMax - a.y)) return true;
        }
        return false;
    }

    static float LineDistance(Vector2[] line, Vector2 p)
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

    // 鏡（海を西に）。海岸・山地の帯・山の頂は CanonX で読むのでそのまま
    // 市場の型ごとの鉄道網（人の答え 20261205-52e118d6・adc553c1。根拠 city-rail-form.md §2・§2 補・§3・§7）。駅間は地図の 1km＝Km で測る。
    // 都心: 芯を囲む環状線（駅間 1.15km）・芯を通る地下鉄 2 本（0.9km・破線）・環状線のターミナルから外へ私鉄 2 本（1.2km）
    // 近郊: 幹線と並ぶ私鉄 2 本（1.2km）。地方中核: 幹線（市街地 2km）・港への臨海線・私鉄 1 本（1.4km）・郊外の新幹線の新駅（中心から約 5km）
    // 地方: 幹線（3km）・支線 1 本（1.4km）・新幹線は通過。山間・島は ValleyFloor・Islands が作る
    const float Km = 58f;
    static void BuildRailNetwork(AreaLayout layout, Market market, Vector2 station, Vector2 dir, Vector2 center, float ra, float rb, Func<float, float, float> R)
    {
        var lines = new List<Vector2[]>();
        var subways = new List<Vector2[]>();
        var stops = new List<Vector2> { station };
        Vector2 Turn(Vector2 d, float a) => new Vector2(d.x * Mathf.Cos(a) - d.y * Mathf.Sin(a), d.x * Mathf.Sin(a) + d.y * Mathf.Cos(a));
        bool Off(Vector2 p) => layout.SeaDepthCanon(p.x, p.y) > -24f || p.x < 4f || p.x > Width - 4f || p.y < 12f || p.y > Height - 12f;
        // through を通る向き d の線を、陸の上だけ 20px ごとに。海や縁で切れたら、through の側の切れ端だけ残す。
        // toEdge: 絵の縁で切れた端は縁の外まで伸ばす（縁の手前で止まると行き先なく終わって見えた・検収 Sol v32）。
        // 岸で止まる端は岸に沿って曲げない（曲げると番号札の間を通り札を押し出した）
        bool Edge(Vector2 p) => p.x < 4f || p.x > Width - 4f || p.y < 12f || p.y > Height - 12f;
        List<Vector2> Walk(Vector2 from, Vector2 d)
        {
            var pts = new List<Vector2>();
            for (var p = from + d * 20f; pts.Count < 120; p += d * 20f)
            {
                if (Edge(p))
                {
                    // 浅い角度で縁に向かうと 1 歩では絵の中に残るので、絵の外へ出るまで足す。外へ出る前に岸から 24px に入るなら伸ばさない（線路は海に入れない）
                    var tail = new List<Vector2>();
                    for (var k = 0; k < 12 && p.x > -8f && p.x < Width + 8f && p.y > -8f && p.y < Height + 8f; k++, p += d * 20f) tail.Add(p);
                    tail.Add(p);
                    if (tail.TrueForAll(q => layout.SeaDepthCanon(q.x, q.y) <= -24f)) pts.AddRange(tail);
                    break;
                }
                if (Off(p)) break;
                pts.Add(p);
            }
            return pts;
        }
        Vector2[] Track(Vector2 through, Vector2 d, float back, float ahead, bool toEdge = false)
        {
            if (toEdge && !Off(through))
            {
                var behind = Walk(through, -d);
                behind.Reverse();
                behind.Add(through);
                behind.AddRange(Walk(through, d));
                return behind.ToArray();
            }
            var pts = new List<Vector2>();
            for (var t = -back; t <= ahead + 0.1f; t += 20f)
            {
                var p = through + d * t;
                if (!Off(p)) { pts.Add(p); continue; }
                if (t > 0f) break;
                pts.Clear();
            }
            return pts.ToArray();
        }
        // 地図の上の札・凡例の帯・線の凡例の箱（Covered）の下に隠れる長さ。鏡のときは箱を元の向きへ写す（線はまだ鏡にする前の座標）
        float Hidden(Vector2[] line)
        {
            var hidden = 0f;
            for (var i = 0; i + 1 < line.Length; i++)
                for (var k = 0; k < 5; k++)
                {
                    var p = Vector2.Lerp(line[i], line[i + 1], (k + 0.5f) / 5f);
                    if (layout.Mirror) p.x = Width - p.x;
                    for (var c = 0; c < Covered.Length; c++)
                        if (new Rect(Covered[c].x - 6f, Covered[c].y - 6f, Covered[c].width + 12f, Covered[c].height + 12f).Contains(p)) { hidden += Vector2.Distance(line[i], line[i + 1]) / 5f; break; }
                }
            return hidden;
        }
        // 箱の下を長く通る線は、通る点を駅の反対側へ移すか向きを少し振って、隠れる長さが最も短いものに替える
        // （凡例は地図の要素を覆わない所に置く: open.maricopa.edu/gist/chapter/3-3-cartographic-principles・Ordnance Survey「map legends」。箱は動かさず線を避けた）。
        // 乱数は引かない（引くと後の家並みまで変わる）。長さが元の 8 割を切る案は採らない。
        // passing（地方を通過する新幹線）は、両端が絵の縁から 24px 以内で箱に隠れない案だけを採る
        // （岸の手前で終わる案は終点に見えた・検収 Sol v34。箱の下を少し減らすだけの案は札を線の上へ押した）
        Vector2[] Shown(Vector2[] throughs, Vector2 d, float back, float ahead, bool passing = false)
        {
            bool Near(Vector2 p) => p.x < 24f || p.x > Width - 24f || p.y < 24f || p.y > Height - 24f;
            bool Through(Vector2[] line) => line.Length >= 2 && Near(line[0]) && Near(line[line.Length - 1]);
            var best = Track(throughs[0], d, back, ahead, true);
            var bestHidden = Hidden(best);
            var length = best.Length;
            // 振れの小さい案から、同じ振れなら元の通る点に近い案から試す（反対側は街の芯を横切り札を押し出した）
            foreach (var turn in new[] { 0f, 0.12f, -0.12f, 0.25f, -0.25f })
            {
                if (bestHidden <= 10f) break;
                foreach (var through in throughs)
                {
                    var line = Track(through, Turn(d, turn), back, ahead, true);
                    var hidden = Hidden(line);
                    if (line.Length >= 3 && line.Length >= length * 0.8f && (!passing || Through(line) && hidden <= 10f) && hidden < bestHidden - 20f) { best = line; bestHidden = hidden; }
                    if (bestHidden <= 10f) break;
                }
            }
            return best;
        }
        void Stops(Vector2[] line, float spacing)
        {
            var next = 0f;
            var walked = 0f;
            for (var i = 1; i < line.Length; i++)
            {
                var len = Vector2.Distance(line[i - 1], line[i]);
                for (; next <= walked + len; next += spacing)
                {
                    var p = Vector2.Lerp(line[i - 1], line[i], len > 0f ? (next - walked) / len : 0f);
                    if (stops.TrueForAll(s => Vector2.Distance(s, p) > spacing * 0.6f)) stops.Add(p);
                }
                walked += len;
            }
        }
        Vector2 NearestOn(Vector2[] line, Vector2 to)
        {
            var best = line[0];
            foreach (var p in line) if (Vector2.Distance(p, to) < Vector2.Distance(best, to)) best = p;
            return best;
        }
        switch (market)
        {
            case Market.Core:
            {
                Stops(layout.RailEast, 1.15f * Km);
                var loop = new List<Vector2>();
                var rx = Mathf.Min(3.3f * Km, ra * 0.8f);
                var ry = Mathf.Min(2.4f * Km, rb * 0.8f);
                for (var a = 0f; a <= 360.1f; a += 10f)
                {
                    var p = center + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad) * rx, Mathf.Sin(a * Mathf.Deg2Rad) * ry);
                    if (!Off(p)) loop.Add(p);
                }
                if (loop.Count >= 6)
                {
                    lines.Add(loop.ToArray());
                    Stops(loop.ToArray(), 1.15f * Km);
                    // 環状線のターミナル（西寄りの 2 か所）から外へ私鉄
                    foreach (var a in new[] { 180f - R(15f, 35f), 180f + R(15f, 35f) })
                    {
                        var term = center + new Vector2(Mathf.Cos(a * Mathf.Deg2Rad) * rx, Mathf.Sin(a * Mathf.Deg2Rad) * ry);
                        var line = Track(term, (term - center).normalized, 0f, 2000f);
                        if (line.Length < 3) continue;
                        lines.Add(line);
                        Stops(line, 1.2f * Km);
                    }
                }
                foreach (var angle in new[] { R(1.0f, 1.4f), -R(0.5f, 0.8f) })
                {
                    var sub = Track(center, Turn(dir, angle), ra * 0.9f, ra * 0.9f);
                    if (sub.Length < 3) continue;
                    subways.Add(sub);
                    Stops(sub, 0.9f * Km);
                }
                break;
            }
            case Market.Ring:
            {
                Stops(layout.RailEast, 1.2f * Km);
                foreach (var off in new[] { R(60f, 90f), -R(60f, 90f) })
                {
                    var line = Shown(new[] { station + Turn(dir, Mathf.PI / 2f) * off }, Turn(dir, R(-0.15f, 0.15f)), 2000f, 2000f);
                    if (line.Length < 3) continue;
                    lines.Add(line);
                    Stops(line, 1.2f * Km);
                }
                break;
            }
            case Market.Port:
            case Market.Belt:
            {
                Stops(layout.RailEast, (market == Market.Port ? 2f : 3f) * Km);
                var branch = Track(station, Turn(dir, R(0.7f, 1.1f) * (R(0f, 1f) < 0.5f ? 1f : -1f)), 0f, ra * R(0.9f, 1.2f));
                if (branch.Length >= 3)
                {
                    lines.Add(branch);
                    Stops(branch, 1.4f * Km);
                }
                if (market == Market.Port)
                {
                    // 臨海鉄道: 駅から東の港（海）へ
                    var freight = Track(station, new Vector2(1f, R(-0.25f, 0.25f)).normalized, 0f, 2000f);
                    if (freight.Length >= 3) lines.Add(freight);
                }
                // 新幹線: 地方中核は中心から約 5km の郊外の新駅、地方は通過（city-rail-form.md §3）
                var side = Turn(dir, Mathf.PI / 2f) * R(60f, 100f);
                var high = Shown(new[] { station + side, station + side * 0.6f, station + side * 0.3f, station - side }, Turn(dir, R(-0.2f, 0.2f)), 2000f, 2000f, market == Market.Belt);
                if (high.Length >= 3)
                {
                    layout.Shinkansen = high;
                    if (market == Market.Port)
                    {
                        var far = NearestOn(high, station + dir * 5f * Km);
                        stops.Add(far);
                    }
                }
                break;
            }
        }
        layout.RailLines = lines.ToArray();
        layout.Subways = subways.ToArray();
        layout.RailStops = stops.ToArray();
    }

    // 山間（VALE）の谷底: 西の山地の縁と東の山すそ（海岸だった線）の間を南北に通る軸に、川・線路・国道を並べる。駅は街の脇の途中駅。
    // 根拠: city-rail-form.md §4（鉄道・国道・川は谷底に並び、駅は段丘の下の途中駅）。人の答え 20261205-adc553c1「山間とはいいつつ、海に面してるのも謎」
    static void ValleyFloor(AreaLayout layout, Vector2 center, float halfW, Func<float, float, float> R)
    {
        float Left(float y) => layout.HillEdge + 40f;
        float Right(float y) => layout.CoastCanon(y) - 60f;
        var ax = Mathf.Clamp(center.x + halfW + R(18f, 30f), Left(center.y), Right(center.y));
        var phase = R(0f, 6.28f);
        float Axis(float y) => Mathf.Clamp(ax + 10f * Mathf.Sin(y * 0.018f + phase), Left(y), Right(y));
        Vector2[] Along(float offset, float from, float to)
        {
            var pts = new List<Vector2>();
            for (var y = from; y <= to + 0.1f; y += 20f) pts.Add(new Vector2(Axis(y) + offset, y));
            return pts.ToArray();
        }
        var station = new Vector2(Axis(center.y) + 16f, center.y);
        // 駅は街から外れた所（街の楕円の外）
        for (var i = 0; i < 30 && layout.UrbanRadiusCanon(station.x, station.y) < 1.15f; i++) station.x += 6f;
        var rail = Along(station.x - Axis(center.y), -24f, Height + 24f);
        var cut = 0;
        while (cut < rail.Length - 1 && rail[cut + 1].y <= station.y) cut++;
        rail[cut] = station;
        layout.RailWest = rail.Take(cut + 1).ToArray();
        layout.RailEast = rail.Skip(cut).ToArray();
        var river = Along(-4f, -24f, Height + 24f);
        var half = river.Length / 2;
        layout.RiverUpper = river.Take(half + 1).ToArray();
        layout.RiverLower = river.Skip(half).ToArray();
        layout.CoastRoad = Along(-26f, -24f, Height + 24f);
        // 峠道の街の側の端は谷底の国道につなぐ（建物も分岐も無い所で行き止まりに見えた・Sol の検収 20261205）
        // 国道より先（川と線路の向こうの山すそ）へは伸ばさない（伸びた先が斜面の手前で行き止まりに見えた・Sol の検収 20261205 v7）
        var toFloor = layout.Highway.TakeWhile(p => p.x < Axis(p.y) - 26f).ToArray();
        var pass = toFloor[toFloor.Length - 1];
        layout.Highway = toFloor.Concat(new[] { new Vector2(Axis(pass.y) - 26f, pass.y) }).ToArray();
        // 地下の経路は新しい駅を通るように平行に移す
        if (layout.RoutePoints.Length > 0)
        {
            var delta = station - layout.RoutePoints[layout.RouteStation];
            layout.RoutePoints = Array.ConvertAll(layout.RoutePoints, p => p + delta);
        }
        layout.Station = station;
        // 東の山すそは谷底の東の縁から立ち上がる（海岸だった線のままでは谷底の東に広い平地が残った・Sol の検収 20261205）
        layout._ridge = Mathf.Max(station.x, ax) + 70f;
        // 谷の両際に高い山の頂を並べて壁にする（山はあったが高さ 8〜18 で、谷底が幅の 4 割の平地に見えた・Sol の検収 20261205・scratch/area-metro/probe）
        var walls = new List<Vector4>(layout.Peaks);
        for (var y = R(16f, 40f); y < Height - 16f; y += R(50f, 70f))
        {
            walls.Add(new Vector4(layout._ridge + R(20f, 60f), y, R(30f, 45f), R(36f, 50f)));
            walls.Add(new Vector4(layout.HillEdge - R(20f, 60f), y + R(-15f, 15f), R(30f, 45f), R(36f, 50f)));
        }
        layout.Peaks = walls.ToArray();
        // 田は谷底の川沿い、町の北と南（谷を狭めたら山すその外の田が置けなくなった）
        var paddies = new List<Rect>(layout.Fields);
        for (var y = R(14f, 30f); y < Height - 60f; y += R(44f, 56f))
        {
            var h = R(26f, 36f);
            var x0 = layout.HillEdge + 24f;
            var w = Mathf.Min(R(44f, 70f), Axis(y + h / 2f) - 34f - x0);
            var r = new Rect(x0, y, w, h);
            if (w < 36f || layout.UrbanRadiusCanon(r.center.x, r.center.y) < 1.25f || layout.UrbanRadiusCanon(r.xMax, r.yMin) < 1f || layout.UrbanRadiusCanon(r.xMax, r.yMax) < 1f) continue;
            if (paddies.Any(o => o.Overlaps(r)) || layout.GroundCanon(r.xMin, r.center.y) >= 4f || layout.GroundCanon(r.center.x, r.center.y) >= 4f) continue;
            paddies.Add(r);
        }
        layout.Fields = paddies.ToArray();
        layout.RailLines = new Vector2[0][];
        layout.RailStops = new[] { station };
        layout.Shinkansen = new Vector2[0];
    }

    // 辺境（FARN・ニエリ諸島）の島々: 街を載せる主島と小島 2〜3。鉄道は無く、主島に一周道路と峠道、駅の代わりに港（定期船）。
    // 根拠: city-rail-form.md §4 補・§7 FARN（島の鉄道は無いのが普通・港の背後に集落・一周道路と峠道・水面が 6〜8 割）。人の答え「離島はないね。」（20261205-286be22d で読み直した）
    static void Islands(AreaLayout layout, Vector2 center, float ra, float rb, Func<float, float, float> R)
    {
        var main = new Vector4(center.x, center.y, ra + R(80f, 110f), rb + R(60f, 80f));
        var list = new List<Vector4> { main };
        for (var tries = 0; tries < 40 && list.Count < 4; tries++)
        {
            var c = new Vector4(R(60f, Width - 60f), R(50f, Height - 70f), R(34f, 70f), R(26f, 48f));
            var apart = true;
            foreach (var o in list)
                if (Mathf.Abs(c.x - o.x) < c.z + o.z + 30f && Mathf.Abs(c.y - o.y) < c.w + o.w + 24f) apart = false;
            foreach (var cover in Covered)
                if (new Rect(c.x - c.z, c.y - c.w, c.z * 2f, c.w * 2f).Overlaps(cover)) apart = false;
            if (apart) list.Add(c);
        }
        layout._islands = list.ToArray();
        layout._islandPhase = new float[list.Count];
        for (var i = 0; i < list.Count; i++) layout._islandPhase[i] = R(0f, 6.28f);
        bool Land(Vector2 p) => layout.SeaDepthCanon(p.x, p.y) < -6f;
        Vector2[] OnLand(Vector2[] line) => Array.FindAll(line ?? new Vector2[0], Land);
        // 一周道路（岸の 0.8 の内側）と港（主島の東の岸・定期船）
        var ring = new List<Vector2>();
        for (var a = 0f; a <= 360f; a += 12f)
        {
            var rad = a * Mathf.Deg2Rad;
            ring.Add(new Vector2(main.x + Mathf.Cos(rad) * main.z * 0.8f, main.y + Mathf.Sin(rad) * main.w * 0.8f));
        }
        var road = ring.FindAll(p => Land(p)).ToArray();
        layout.CoastRoad = road;
        layout.RailWest = road.Length >= 2 ? road : new[] { center, center + Vector2.right };
        layout.RailEast = new[] { layout.RailWest[layout.RailWest.Length - 1], layout.RailWest[layout.RailWest.Length - 1] + Vector2.right };
        var port = new Vector2(main.x + main.z * 0.86f, main.y + R(-0.2f, 0.2f) * main.w);
        for (var i = 0; i < 20 && !Land(port); i++) port += (new Vector2(main.x, main.y) - port).normalized * 6f;
        layout.Station = port;
        layout.NoRail = true;
        layout.RailLines = new Vector2[0][];
        layout.RailStops = new[] { port };
        layout.Shinkansen = new Vector2[0];
        // 峠道は主島の西の岸から街へ（海の上の区間は外す）
        var highway = OnLand(layout.Highway);
        layout.Highway = highway.Length >= 2 ? highway : new[] { new Vector2(main.x - main.z * 0.8f, main.y), center };
        var upper = OnLand(layout.RiverUpper);
        var lower = OnLand(layout.RiverLower);
        layout.RiverUpper = upper.Length >= 2 ? upper : new[] { center + new Vector2(-main.z * 0.5f, -main.w * 0.3f), center + new Vector2(-main.z * 0.3f, -main.w * 0.1f) };
        layout.RiverLower = lower.Length >= 2 ? lower : new[] { layout.RiverUpper[layout.RiverUpper.Length - 1], layout.RiverUpper[layout.RiverUpper.Length - 1] + new Vector2(20f, 30f) };
        // 川は岸まで延ばして海へ注がせる（岸の手前で切れて見えた・Sol の検収 20261205）
        var mouth = layout.RiverLower[layout.RiverLower.Length - 1];
        var outward = (mouth - new Vector2(main.x, main.y)).normalized;
        for (var i = 0; i < 30 && Land(mouth); i++) mouth += outward * 6f;
        layout.RiverLower = layout.RiverLower.Concat(new[] { mouth + outward * 6f }).ToArray();
        // 地下の経路（島ではトンネル）は陸の区間だけ
        var route = OnLand(layout.RoutePoints);
        if (route.Length >= 2)
        {
            layout.RoutePoints = route;
            layout.RouteStation = Mathf.Clamp(layout.RouteStation, 1, route.Length - 1);
        }
        layout.Peaks = Array.FindAll(layout.Peaks, pk => Land(new Vector2(pk.x, pk.y)));
        layout.Forests = Array.FindAll(layout.Forests, f => Land(f.center));
        layout.Fields = Array.FindAll(layout.Fields, f => Land(f.center));
    }

    void Flip()
    {
        Vector2 M(Vector2 p) => new Vector2(Width - p.x, p.y);
        Vector2[] A(Vector2[] a) => Array.ConvertAll(a, M);
        Rect MR(Rect r) => new Rect(Width - r.xMax, r.yMin, r.width, r.height);
        Forests = Array.ConvertAll(Forests, MR);
        HouseAreas = Array.ConvertAll(HouseAreas, MR);
        Fields = Array.ConvertAll(Fields, MR);
        Homes = MR(Homes);
        BuildingArea = MR(BuildingArea);
        SubCenters = Array.ConvertAll(SubCenters, MR);
        Station = M(Station);
        Blocks = Array.ConvertAll(Blocks, b => new Vector4(Width - b.x, b.y, b.z, b.w));
        BlockAngle = -BlockAngle;
        MallArea = MR(MallArea);
        RiverUpper = A(RiverUpper); RiverLower = A(RiverLower); Highway = A(Highway); CoastRoad = A(CoastRoad);
        RailWest = A(RailWest); RailEast = A(RailEast); CongestionArea = A(CongestionArea); RouteWest = A(RouteWest);
        RoutePoints = A(RoutePoints); RouteDrawn = A(RouteDrawn); Towers = A(Towers);
        Streets = Array.ConvertAll(Streets, A);
        RailLines = Array.ConvertAll(RailLines, A);
        Subways = Array.ConvertAll(Subways, A);
        RailStops = A(RailStops);
        Shinkansen = A(Shinkansen);
        StrongCenter = M(StrongCenter);
        CityFocusX = Width - CityFocusX;
        for (var i = 0; i < Voices; i++)
        {
            Pins[i] = M(Pins[i]);
            Marks[i] = M(Marks[i]);
            Tags[i] = MR(Tags[i]);
        }
    }

    // 地図の上に重なる札（Area.uss の area__note・area__legend・area__key の箱。地図の絵の座標）。声の札・印・状態の札はここを避ける
    public static readonly Rect[] Covered = { new Rect(8f, 6f, 56f, 18f), new Rect(12f, 298f, 348f, 30f), new Rect(531f, 272f, 385f, 56f) };
    const float Edge = 12f;

    // 番号札と印を絵の中に収め、上に重なる札を避け、街の番号札どうしを離す
    void Settle()
    {
        for (var i = 0; i < Voices; i++)
        {
            // 番号札は絵の端から 24px 内側（端に寄ると指で隣の印まで隠れた・検収 20261204）
            Pins[i] = Clear(Clamp(Pins[i], 24f), 18f);
            Marks[i] = Clear(Clamp(Marks[i], 16f), 16f);
        }
        // 街の 4 つの番号札は、絵の上の位置で互いに 34px 離す（高さで持ち上げた後と上の札を避けた後に近づいた・印も同じだけ動かす）
        for (var round = 0; round < 6; round++)
            for (var i = 2; i <= 5; i++)
                for (var j = 0; j < Voices; j++)
                {
                    if (j == i) continue;
                    var d = Pins[i] - Pins[j];
                    var dist = d.magnitude;
                    if (dist >= 34f) continue;
                    var push = (dist < 0.01f ? Vector2.down : d / dist) * (34f - dist);
                    var moved = Clear(Clamp(Pins[i] + push, 16f), 18f);
                    Marks[i] = Clear(Clamp(Marks[i] + (moved - Pins[i]), 16f), 16f);
                    Pins[i] = moved;
                }
    }

    // 状態の札は番号札の右・左・上・下、次に元の置き場から近い順に試す。番号札から 130px を超える所・ほかの状態の札・上に重なる札・経路の丸に掛かる所は使わず、
    // 残りは番号札からの離れ・番号札と印と鉄塔とモールに掛かる（記号が隠れた・建物の札に見えた）・ほかの番号札の方が近い（よその札に見えた）・海に出る・線を隠す
    // （v28 で札が番号から離れ、海上に出た・Sol の検収 20261205）を足し合わせて一番軽い所へ置く
    void PlaceTags(Vector2[][] lines)
    {
        MakeSolid();
        for (var i = 0; i < Voices; i++)
        {
            var start = Tags[i];
            var w = start.width;
            var bases = new[] { new Rect(Pins[i].x + 16f, Pins[i].y - 10f, w, 20f), new Rect(Pins[i].x - 16f - w, Pins[i].y - 10f, w, 20f), new Rect(Pins[i].x - w / 2f, Pins[i].y - 40f, w, 20f), new Rect(Pins[i].x - w / 2f, Pins[i].y + 20f, w, 20f), start };
            // 軽い重さ（離れ・よその札の方が近い）を先に全部に付けて軽い順に試し、重い判定（海・掛かり・線）は今の一番より軽い候補にだけ足す（配置 1 つを 20ms 以内に作る）
            var tries = new List<(Rect t, float cost)>();
            var seen = new HashSet<Vector2Int>();
            foreach (var origin in bases)
                foreach (var d in TagMoves)
                {
                    var t = origin;
                    t.x = Mathf.Clamp(t.x + d.x, Edge, Width - t.width - Edge);
                    t.y = Mathf.Clamp(t.y + d.y, Edge, Height - t.height - Edge);
                    if (Vector2.Distance(t.center, Pins[i]) > 130f || !seen.Add(new Vector2Int(Mathf.RoundToInt(t.x), Mathf.RoundToInt(t.y)))) continue;
                    var cost = new Vector2(Mathf.Max(t.xMin - Pins[i].x, 0f, Pins[i].x - t.xMax), Mathf.Max(t.yMin - Pins[i].y, 0f, Pins[i].y - t.yMax)).magnitude * 0.4f;
                    if (!Owned(t, i)) cost += 40f;
                    tries.Add((t, cost));
                }
            tries.Sort((x, y) => x.cost.CompareTo(y.cost));
            var best = start;
            var bestCost = float.MaxValue;
            foreach (var (t, light) in tries)
            {
                if (light >= bestCost) break;
                if (Collides(t, i, false)) continue;
                var cost = light;
                if (SeaDepth(t.xMin, t.yMin) > -2f || SeaDepth(t.xMax, t.yMin) > -2f || SeaDepth(t.center.x, t.center.y) > -2f || SeaDepth(t.xMin, t.yMax) > -2f || SeaDepth(t.xMax, t.yMax) > -2f) cost += 60f;
                if (cost < bestCost && Collides(t, i, true)) cost += 100f;
                if (cost >= bestCost) continue;
                for (var k = 0; k < lines.Length; k++) if (NearBounds(k, t, 0f) && Crosses(lines[k], t)) { cost += 25f; break; }
                // 番号札と状態の札の間を線が通ると、札がその線の説明に見えた（Sol の検収 20261205 v29・v30）
                if (cost < bestCost)
                {
                    var span = Rect.MinMaxRect(Mathf.Min(Pins[i].x, t.center.x), Mathf.Min(Pins[i].y, t.center.y), Mathf.Max(Pins[i].x, t.center.x), Mathf.Max(Pins[i].y, t.center.y));
                    for (var k = 0; k < lines.Length; k++) if (NearBounds(k, span, 0f) && Crosses(Pins[i], t.center, lines[k])) { cost += 20f; break; }
                }
                if (cost < bestCost) { bestCost = cost; best = t; }
            }
            Tags[i] = best;
        }
    }

    // 絵の上に描く線（高さの分だけ持ち上げた鏡の後の座標）。地下の経路は 2 本分に数えて強く避ける
    Vector2[][] ShownLines()
    {
        var lift = Mathf.Cos(Pitch * Mathf.Deg2Rad);
        Vector2[] Up(Vector2[] a) => a == null ? null : Array.ConvertAll(a, p => new Vector2(p.x, p.y - Ground(p.x, p.y) * lift));
        var lines = new List<Vector2[]> { RouteDrawn, RouteDrawn, Up(RouteWest), Up(Highway), Up(RailWest), Up(RailEast), Up(CoastRoad), Up(Shinkansen) };
        foreach (var line in RailLines) lines.Add(Up(line));
        var shown = lines.Where(l => l != null && l.Length >= 2).ToArray();
        _lineBounds = Array.ConvertAll(shown, l =>
        {
            var r = new Rect(l[0], Vector2.zero);
            foreach (var q in l) r = Rect.MinMaxRect(Mathf.Min(r.xMin, q.x), Mathf.Min(r.yMin, q.y), Mathf.Max(r.xMax, q.x), Mathf.Max(r.yMax, q.y));
            return r;
        });
        return shown;
    }

    Rect[] _lineBounds;

    // 折れ線の囲いが rect から margin 以内に来る（遠い線を先に外して配置を 20ms 以内に作る）
    bool NearBounds(int k, Rect rect, float margin) => _lineBounds[k].xMin - margin <= rect.xMax && _lineBounds[k].xMax + margin >= rect.xMin && _lineBounds[k].yMin - margin <= rect.yMax && _lineBounds[k].yMax + margin >= rect.yMin;

    float Cover(Vector2[][] lines, Vector2 p, float r)
    {
        var sum = 0f;
        var at = new Rect(p, Vector2.zero);
        for (var k = 0; k < lines.Length; k++)
        {
            if (!NearBounds(k, at, r)) continue;
            // r より遠い線分は囲いで先に外す
            var line = lines[k];
            var near = r;
            for (var j = 0; j + 1 < line.Length; j++)
            {
                var a = line[j];
                var b = line[j + 1];
                if (p.x < Mathf.Min(a.x, b.x) - near || p.x > Mathf.Max(a.x, b.x) + near || p.y < Mathf.Min(a.y, b.y) - near || p.y > Mathf.Max(a.y, b.y) + near) continue;
                var ab = b - a;
                var t = Mathf.Clamp01(Vector2.Dot(p - a, ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
                near = Mathf.Min(near, Vector2.Distance(p, a + ab * t));
            }
            sum += r - near;
        }
        foreach (var q in RouteDrawn) sum += Mathf.Max(0f, r + 6f - Vector2.Distance(q, p));
        return sum;
    }

    static readonly Vector2[] EscapeMoves = MakeEscapeMoves();

    static Vector2[] MakeEscapeMoves()
    {
        var moves = new List<Vector2>();
        foreach (var r in new[] { 12f, 22f, 32f })
            for (var k = 0; k < 8; k++) moves.Add(new Vector2(Mathf.Cos(k * Mathf.PI / 4f), Mathf.Sin(k * Mathf.PI / 4f)) * r);
        return moves.ToArray();
    }

    // 番号札（pin）か印を、線を隠す量と海に出る量が減る近くの所へ動かした先。半径は番号札の丸（影を含む）と印の絵の大きさ。
    // 線の上に置いた印は、その線の上で番号札から 26〜70px の所だけを試す（自分の線に載るのは地点の記号として残す・線から外すと家や空き地に落ちた・検収 20261204）。
    // 番号札と印を結ぶ線が地下の経路やほかの声の結ぶ線と新しく交わる所は使わない（結ぶ線が経路を横切り、どの印の札か迷った・Sol の検収 20261205 v30）
    Vector2 Escape(Vector2[][] lines, int i, bool pin)
    {
        var at = pin ? Pins[i] : Marks[i];
        var r = pin ? 16f : 15f;
        float Wet(Vector2 q) => pin ? Mathf.Max(0f, SeaDepth(q.x, q.y) + r) * 0.5f : 0f;
        // 初めから結ぶ線が交わっているときは、交わりが解ける所を選ぶ（島の 1 と 2 の結ぶ線が交差し札と印の組を取り違えた・Sol v31）
        const float Knot = 40f;
        var tangledAt = Tangled(at);
        var cost = Cover(lines, at, r) + Wet(at) + (Knotted(at) ? Knot : 0f);
        if (cost <= 0f) return at;
        var tries = new List<Vector2>();
        var own = pin ? null : lines.FirstOrDefault(l => l != RouteDrawn && LineDistance(l, at) < 3f);
        if (own != null)
        {
            for (var k = 0; k + 1 < own.Length; k++)
            {
                var steps = Mathf.Max(1, Mathf.CeilToInt(Vector2.Distance(own[k], own[k + 1]) / 6f));
                for (var s = 0; s < steps; s++)
                {
                    var q = Vector2.Lerp(own[k], own[k + 1], (float)s / steps);
                    var gap = Vector2.Distance(q, Pins[i]);
                    if (gap >= 26f && gap <= 70f) tries.Add(q);
                }
            }
            cost -= r;
        }
        else foreach (var d in EscapeMoves) tries.Add(at + d);
        var best = at;
        var seaAt = Mathf.Max(SeaDepth(at.x, at.y), -6f);
        (Vector2, Vector2) Ends(Vector2 q) => pin ? (q, Marks[i]) : (Pins[i], q);
        // 解くのは後から動かす側（先の番号の印は道の上で動ける幅が狭く、動かすと経路の丸に掛かった・Sol v36）
        bool Knotted(Vector2 q)
        {
            var (a, b) = Ends(q);
            for (var j = 0; j < i; j++) if (SegmentsCross(a, b, Pins[j], Marks[j])) return true;
            return false;
        }
        bool Tangled(Vector2 q)
        {
            var (a, b) = Ends(q);
            for (var j = 0; j < Voices; j++) if (j != i && SegmentsCross(a, b, Pins[j], Marks[j])) return true;
            return Crosses(a, b, RouteDrawn);
        }
        foreach (var q in tries)
        {
            if (q.x < 16f || q.x > Width - 16f || q.y < 16f || q.y > Height - 16f) continue;
            var room = true;
            foreach (var c in Covered) if (new Rect(q.x - r, q.y - r, r * 2f, r * 2f).Overlaps(c)) room = false;
            for (var j = 0; j < Voices; j++)
            {
                if (j != i && Vector2.Distance(q, Pins[j]) < 24f) room = false;
                if ((pin || j != i) && Vector2.Distance(q, Marks[j]) < 22f) room = false;
            }
            var reach = Vector2.Distance(q, Pins[i]);
            if (!pin && (reach > 70f || reach < 26f)) room = false;
            // 海の側へは寄せない。海岸道路の番号札は岸から 44px より内陸へ入れない
            var sea = SeaDepth(q.x, q.y);
            if (sea > seaAt || (pin && i == 6 && !Inland && sea < -44f)) room = false;
            if (!room || (!tangledAt && Tangled(q))) continue;
            // 動かす先がほかの声の結ぶ線に乗るか、印が経路の丸（半径 9px）に掛かるなら重くする（印の × と経路の端の丸がくっついて見えた・Sol v31・v36）
            var onStop = !pin && RouteDrawn.Any(p => Vector2.Distance(q, p) < r + 9f) ? Knot * 0.75f : 0f;
            var onLeader = false;
            for (var j = 0; j < Voices; j++) if (j != i && LineDistance(new[] { Pins[j], Marks[j] }, q) < r) onLeader = true;
            var c2 = Cover(lines, q, r) - (own != null ? r : 0f) + Wet(q) + Vector2.Distance(q, at) * 0.03f + (Knotted(q) || onLeader ? Knot : 0f) + onStop;
            if (c2 < cost) { cost = c2; best = q; }
        }
        return best;
    }

    static Vector2 Clear(Vector2 p, float r)
    {
        foreach (var c in Covered)
            if (new Rect(p.x - r, p.y - r, r * 2f, r * 2f).Overlaps(c)) p.y = c.yMin - r - 2f >= r ? c.yMin - r - 2f : c.yMax + r + 2f;
        return p;
    }

    static readonly Vector2[] TagMoves = MakeTagMoves();

    static Vector2[] MakeTagMoves()
    {
        var moves = new List<Vector2>();
        for (var ring = 0; ring <= 4; ring++)
            for (var dy = -ring; dy <= ring; dy++)
                for (var dx = -ring; dx <= ring; dx++)
                    if (Mathf.Max(Mathf.Abs(dx), Mathf.Abs(dy)) == ring) moves.Add(new Vector2(dx * 30f, dy * 24f));
        return moves.ToArray();
    }

    // 上に重なる札・先に置いた状態の札・地下の経路の丸（隠すと経路を追えない）・番号札と印（記号が隠れた）・鉄塔とモール（建物の札に見えた）に掛かる（検収 20261204）
    bool Collides(Rect t, int upTo, bool all)
    {
        foreach (var c in Covered) if (t.Overlaps(c)) return true;
        var grown = new Rect(t.x - 2f, t.y - 2f, t.width + 4f, t.height + 4f);
        for (var j = 0; j < upTo; j++) if (grown.Overlaps(Tags[j])) return true;
        foreach (var p in RouteDrawn) if (grown.Overlaps(new Rect(p.x - 9f, p.y - 9f, 18f, 18f))) return true;
        if (!all) return false;
        for (var j = 0; j < Voices; j++)
            if (grown.Overlaps(new Rect(Pins[j].x - 13f, Pins[j].y - 13f, 26f, 26f)) || grown.Overlaps(new Rect(Marks[j].x - 13f, Marks[j].y - 13f, 26f, 26f))) return true;
        if (IsLegacy) return false;
        foreach (var r in _solid) if (grown.Overlaps(r)) return true;
        return false;
    }

    // 状態の札が避ける鉄塔（高さで上に伸びた分）・住宅地・モール（足は高さの分だけ持ち上げる）
    Rect[] _solid = new Rect[0];

    void MakeSolid()
    {
        var lift = Mathf.Cos(Pitch * Mathf.Deg2Rad);
        var solid = new List<Rect>();
        foreach (var p in Towers)
        {
            var foot = p.y - Ground(p.x, p.y) * lift;
            solid.Add(new Rect(p.x - 6f, foot - 40f, 12f, 42f));
        }
        solid.Add(new Rect(Homes.x, Homes.y - 6f, Homes.width, Homes.height + 6f));
        var mallFoot = MallArea.yMax - Ground(MallArea.center.x, MallArea.yMax) * lift;
        solid.Add(Rect.MinMaxRect(MallArea.xMin, MallArea.yMin - 14f, MallArea.xMax, mallFoot));
        _solid = solid.ToArray();
    }

    bool Owned(Rect t, int i)
    {
        var own = Vector2.Distance(t.center, Pins[i]);
        for (var j = 0; j < Voices; j++) if (j != i && Vector2.Distance(t.center, Pins[j]) < own) return false;
        return true;
    }

    static Vector2 Clamp(Vector2 p, float margin) => new Vector2(Mathf.Clamp(p.x, margin, Width - margin), Mathf.Clamp(p.y, margin, Height - margin));

    float CanonX(float x) => Mirror ? Width - x : x;

    // 鏡にする前の海岸の x
    public float CoastCanon(float y) => Inland ? CoastRawCanon(y) + 4000f : CoastRawCanon(y);

    float CoastRawCanon(float y)
    {
        var f = Mathf.Clamp(y - CoastFrom, 0f, _coast.Length - 1);
        var i = Mathf.Min((int)f, _coast.Length - 2);
        return Mathf.Lerp(_coast[i], _coast[i + 1], f - i);
    }

    // 岸からの沖への距離（陸は負）
    public float SeaDepth(float x, float y) => SeaDepthCanon(CanonX(x), y);
    float SeaDepthCanon(float x, float y) => _islands != null ? IslandSea(x, y) : x - CoastCanon(y);

    // 島の外までの近さ（画素・陸は負）。楕円の正規の距離に岸の波を掛ける
    float IslandSea(float x, float y)
    {
        var best = float.MaxValue;
        for (var i = 0; i < _islands.Length; i++)
        {
            var c = _islands[i];
            var dx = (x - c.x) / c.z;
            var dy = (y - c.y) / c.w;
            var a = Mathf.Atan2(dy, dx);
            var r = 1f + 0.12f * Mathf.Sin(3f * a + _islandPhase[i]) + 0.06f * Mathf.Sin(7f * a + _islandPhase[i] * 1.7f);
            best = Mathf.Min(best, (Mathf.Sqrt(dx * dx + dy * dy) - r) * Mathf.Min(c.z, c.w));
        }
        return best;
    }
    static float SeaDepthCanon(AreaLayout layout, Vector2 p) => layout.SeaDepthCanon(p.x, p.y);

    // SeaDepth(x, y) > 0 と同じ答え。島の岸の波は正規の半径 0.82〜1.18 の間なので、その外と内は三角関数を使わずに決める（島の州の地表の塗りで毎画素の Atan2 が塗りの 3 倍の時間を食った・20261207-4d0ec640）
    public bool IsSea(float x, float y)
    {
        if (_islands == null) return SeaDepth(x, y) > 0f;
        var cx = CanonX(x);
        for (var i = 0; i < _islands.Length; i++)
        {
            var c = _islands[i];
            var dx = (cx - c.x) / c.z;
            var dy = (y - c.y) / c.w;
            var d2 = dx * dx + dy * dy;
            if (d2 < IslandSureLand2) return false;
            if (d2 > IslandSureSea2) continue;
            var a = Mathf.Atan2(dy, dx);
            var r = 1f + 0.12f * Mathf.Sin(3f * a + _islandPhase[i]) + 0.06f * Mathf.Sin(7f * a + _islandPhase[i] * 1.7f);
            if ((Mathf.Sqrt(d2) - r) * Mathf.Min(c.z, c.w) <= 0f) return false;
        }
        return true;
    }

    // 岸の半径 1 ± (0.12 + 0.06) の外側に余裕を取った 2 乗
    const float IslandSureLand2 = 0.8f * 0.8f;
    const float IslandSureSea2 = 1.2f * 1.2f;

    // 山地の帯の強さ 0〜1（地の色を山の色に寄せる）
    public float Hills(float x) => Mathf.Max(Mathf.Clamp01((HillEdge + 20f - CanonX(x)) / 60f), Inland ? Mathf.Clamp01((CanonX(x) - RidgeCanon(Height / 2f) + 60f) / 60f) : 0f);

    float RidgeCanon(float y) => _ridge > 0f ? Mathf.Min(_ridge, CoastRawCanon(y)) : CoastRawCanon(y);

    // 起伏（画素）。山の頂のふくらみと、山地の低い丘。海岸線より沖は海の下
    public float Ground(float px, float py) => GroundCanon(CanonX(px), py);

    float GroundCanon(float cx, float py)
    {
        var h = 0f;
        foreach (var peak in Peaks)
        {
            var d2 = ((cx - peak.x) * (cx - peak.x) + (py - peak.y) * (py - peak.y)) / (peak.w * peak.w);
            h = Mathf.Max(h, peak.z * Mathf.Exp(-d2));
        }
        var hills = Mathf.Clamp01((HillEdge - cx) / 120f);
        h += hills * (6f + 4f * Mathf.Sin(cx * 0.05f) * Mathf.Cos(py * 0.07f));
        if (Inland)
        {
            // 東の山すそ（海岸だった線から東へ 120px かけて上がる）
            var east = Mathf.Clamp01((cx - RidgeCanon(py) + 40f) / 120f);
            return h + east * (8f + 5f * Mathf.Sin(cx * 0.04f + 1f) * Mathf.Cos(py * 0.06f));
        }
        // 岸は 8 画素かけて海の下へ下げる（段にすると格子の階段が見えた）
        if (_islands != null)
        {
            // 島の内側ほど高い（主島は西寄りに山）
            for (var i = 0; i < _islands.Length; i++)
            {
                var c = _islands[i];
                var dx = (cx - (c.x - (i == 0 ? c.z * 0.35f : 0f))) / c.z;
                var dy = (py - c.y) / c.w;
                h = Mathf.Max(h, Mathf.Clamp01(1f - Mathf.Sqrt(dx * dx + dy * dy)) * (i == 0 ? 16f : 9f));
            }
        }
        var sea = Mathf.Clamp01((SeaDepthCanon(cx, py) + 2f) / 8f);
        return Mathf.Lerp(h, -4f, sea);
    }

    static Vector2 Highest(AreaLayout layout, Vector2[] line, float maxX)
    {
        var best = line[0];
        var bestH = float.MinValue;
        for (var i = 0; i + 1 < line.Length; i++)
            for (var t = 0f; t < 1f; t += 0.1f)
            {
                var p = Vector2.Lerp(line[i], line[i + 1], t);
                if (p.x < 20f || p.x > maxX) continue;
                var h = layout.GroundCanon(p.x, p.y);
                if (h > bestH) { bestH = h; best = p; }
            }
        return best;
    }

    // 線の上で p から道のり d だけ前か後ろの点のうち、ほかの札から遠いほう
    static Vector2 Along(Vector2[] line, Vector2 p, float d, Vector2[] pins, bool mirror)
    {
        var lengths = new float[line.Length];
        for (var i = 1; i < line.Length; i++) lengths[i] = lengths[i - 1] + Vector2.Distance(line[i - 1], line[i]);
        var at = 0f;
        var best = float.MaxValue;
        for (var i = 0; i + 1 < line.Length; i++)
        {
            var ab = line[i + 1] - line[i];
            var t = Mathf.Clamp01(Vector2.Dot(p - line[i], ab) / Mathf.Max(ab.sqrMagnitude, 1e-4f));
            var dist = Vector2.Distance(p, line[i] + ab * t);
            if (dist < best) { best = dist; at = lengths[i] + t * ab.magnitude; }
        }
        Vector2 PointAt(float s)
        {
            s = Mathf.Clamp(s, 0f, lengths[lengths.Length - 1]);
            for (var i = 0; i + 1 < line.Length; i++)
                if (s <= lengths[i + 1]) return Vector2.Lerp(line[i], line[i + 1], (s - lengths[i]) / Mathf.Max(lengths[i + 1] - lengths[i], 1e-4f));
            return line[line.Length - 1];
        }
        float Room(Vector2 q)
        {
            var room = q.x < 16f || q.x > Width - 16f || q.y < 16f || q.y > Height - 16f ? -1000f : 0f;
            // 上に重なる札に掛かると Settle で線から押し出される（鏡の後の座標で見る）
            var shown = new Rect((mirror ? Width - q.x : q.x) - 16f, q.y - 16f, 32f, 32f);
            foreach (var c in Covered) if (shown.Overlaps(c)) room -= 500f;
            var nearest = float.MaxValue;
            foreach (var o in pins) if (o != p) nearest = Mathf.Min(nearest, Vector2.Distance(o, q));
            return room + nearest;
        }
        var pick = PointAt(at + d);
        foreach (var along in new[] { at - d, at + d * 1.5f, at - d * 1.5f, at + d * 2f, at - d * 2f })
        {
            var q = PointAt(along);
            if (Room(q) > Room(pick) + 0.01f && (Room(pick) < 0f || Mathf.Abs(along - at) <= d)) pick = q;
        }
        return pick;
    }

    static Vector2 Nearest(Vector2[] line, float x)
    {
        var best = line[0];
        for (var i = 0; i + 1 < line.Length; i++)
            for (var t = 0f; t <= 1f; t += 0.05f)
            {
                var p = Vector2.Lerp(line[i], line[i + 1], t);
                if (p.x >= 0f && Mathf.Abs(p.x - x) < Mathf.Abs(best.x - x)) best = p;
            }
        return best;
    }

    static Vector2 CoastMiddle(Vector2[] road, float y)
    {
        var best = road[0];
        foreach (var p in road) if (Mathf.Abs(p.y - y) < Mathf.Abs(best.y - y)) best = p;
        return best;
    }

    // 角を丸める（Chaikin・端の点は残す）
    static Vector2[] Smooth(Vector2[] points, int rounds)
    {
        var line = new List<Vector2>(points);
        for (var r = 0; r < rounds; r++)
        {
            var next = new List<Vector2> { line[0] };
            for (var i = 0; i + 1 < line.Count; i++)
            {
                next.Add(Vector2.Lerp(line[i], line[i + 1], 0.25f));
                next.Add(Vector2.Lerp(line[i], line[i + 1], 0.75f));
            }
            next.Add(line[line.Count - 1]);
            line = next;
        }
        return line.ToArray();
    }

    // 線を細かく割って横に揺らす（道・川を手描きの線に見せる）。端の点は動かさない
    static Vector2[] Wiggle(List<Vector2> points, System.Random random, float step, float amount)
    {
        var result = new List<Vector2> { points[0] };
        for (var i = 0; i + 1 < points.Count; i++)
        {
            var a = points[i];
            var b = points[i + 1];
            var n = Mathf.Max(1, Mathf.RoundToInt(Vector2.Distance(a, b) / step));
            var normal = new Vector2(-(b - a).y, (b - a).x).normalized;
            for (var k = 1; k <= n; k++)
            {
                var p = Vector2.Lerp(a, b, (float)k / n);
                if (k < n) p += normal * ((float)random.NextDouble() * 2f - 1f) * amount;
                result.Add(p);
            }
        }
        return result.ToArray();
    }

    static Rect Move(Rect r, Vector2 d) => new Rect(r.x + d.x, r.y + d.y, r.width, r.height);
}

using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Economy;
using Carrier.Core.Model;

// 地図の州＝Core の 6 市場（docs/concept.md の用語「州＝マーケット（地域）」）。地図の絵の 9 区画を市場ごとに 1〜2 つ束ね、値はすべて WorldState から出す。
// 束ね方は絵の上で隣り合う区画を、市場の人口の比（NewGameWorld.KappaPct）の大きい順に地図の中心から当てた
public static class MapRegions
{
    public sealed class Area
    {
        public int Market;
        public string Name;
        // 先頭の区画に鉄塔と州の名を置く
        public string[] Slugs;
    }

    public static readonly Area[] Areas =
    {
        new Area { Market = 0, Name = L.T("ソム州"), Slugs = new[] { "seio" } },
        new Area { Market = 1, Name = L.T("ミキタミ州"), Slugs = new[] { "towa", "howa" } },
        new Area { Market = 2, Name = L.T("ベレ州"), Slugs = new[] { "minato", "sango" } },
        new Area { Market = 3, Name = L.T("スリマ州"), Slugs = new[] { "sumie", "kitaho" } },
        new Area { Market = 4, Name = L.T("マッコル州"), Slugs = new[] { "kirimo" } },
        new Area { Market = 5, Name = L.T("ニエリ諸島"), Slugs = new[] { "suzuna" } },
    };

    public const int Player = 0;

    public sealed class Share
    {
        public int Company;
        public long Subs;
    }

    public sealed class Values
    {
        public long Addressable;
        public int CoverageBp;
        public int QualityPct;
        public int UtilizationPct;
        public long OwnSubs;
        public long TotalSubs;
        // 動いていて、この市場に presence のある会社（情報・統計の市場の表と同じ条件）。自社が先頭
        public List<Share> Shares = new List<Share>();
        public List<DepartmentState> Departments = new List<DepartmentState>();
        public List<EmployeeVoice> Voices = new List<EmployeeVoice>();
        // 評判の弱さ 0〜100（Core の CustomerSignalAdapter・ringi-spec §11.3。型 7 の起案と同じ式）
        public int IndoorWeakness;
        public int CongestionWeakness;
        public int NoServiceWeakness;
        public List<ProposalState> Plans = new List<ProposalState>();
        // 市場の料金（1 加入者・1 期・ドル）。自社と、他社のうち最も安い社。無いときは -1
        public double OwnPrice = -1;
        public int CheapestRival = -1;
        public double CheapestRivalPrice = -1;
    }

    // 色の区分（自社の人口カバー率 %）。established-start の 3 シード×1〜16 期の実測で州のカバーは 28〜77% に散る（scratch の測定・タスク 20261114-ce6bbec6）
    public static readonly int[] CoverageBounds = { 40, 50, 60, 70 };

    // 電波の段 0〜4（全国地図の州の色・サービスエリアの基地局の数）
    public static int CoverageLevel(Values v)
    {
        if (v == null) return 0;
        var level = 0;
        while (level < CoverageBounds.Length && v.CoverageBp >= CoverageBounds[level] * 100) level++;
        return level;
    }

    public const string NoValue = "—";
    // 設備の使用率（負荷÷容量）。100% で QualityIndex.Headroom が 0 になり品質が下がるので、そこからを混み合う州と言う
    public const int BusyUtilizationPct = 100;

    // 市場のシェア（情報・統計の市場の表の ShareText と同じ丸め）
    public static string ShareText(long subs, long total) =>
        total <= 0 ? L.T("算出不可") : Units.Fixed((decimal)subs * 100m / total, 1, 1) + "%";

    public static string CoverageText(Values v) => v == null ? NoValue : (v.CoverageBp / 100m).ToString("0.0", CultureInfo.InvariantCulture) + "%";

    public static string CongestionWord(int utilizationPct) => utilizationPct >= BusyUtilizationPct ? L.T("高") : utilizationPct >= 80 ? L.T("中") : L.T("低");

    // 承認済みで実施を待つ設備の稟議（InfoView.ApprovedNetworkText と同じ種類）
    public static bool IsNetworkPlan(ProposalState p) =>
        p.Status == ProposalStatus.Approved &&
        (p.Kind == ProposalKind.CongestionRelief || p.Kind == ProposalKind.OutOfCoverageExpansion || p.Kind == ProposalKind.ValueUpgrade);

    public static Values Of(WorldState s, int market)
    {
        if (s == null) return null;
        var v = new Values();
        for (var seg = 0; seg < Dim.Segments; seg++) v.Addressable += s.N[WorldState.IdxMS(market, seg)];
        v.CoverageBp = (int)(s.Cov[WorldState.IdxCM(Player, market)].Raw * 10_000 / Fx.OneRaw);
        v.QualityPct = (int)(QualityIndex.Quality100(s, Player, market).Raw / Fx.OneRaw);
        v.UtilizationPct = (int)(BusinessEconomy.Utilization(s, Player, market).Raw * 100 / Fx.OneRaw);
        v.OwnSubs = CoreLoop.SubsInMarketOf(s, Player, market);
        v.TotalSubs = CoreLoop.MarketTotalSubsOf(s, market);
        for (var c = 0; c < Dim.Companies; c++)
        {
            if (!CoreLoop.CompanyActiveOf(s, c) || !CoreLoop.CoverageMeetsOf(s, c, market)) continue;
            v.Shares.Add(new Share { Company = c, Subs = CoreLoop.SubsInMarketOf(s, c, market) });
            if (!CoreLoop.TryWeightedPriceCuOf(s, c, market, out var cu)) continue;
            var dollars = cu / global::Money.CuPerDollar;
            if (c == Player) v.OwnPrice = dollars;
            else if (v.CheapestRival < 0 || dollars < v.CheapestRivalPrice)
            {
                v.CheapestRival = c;
                v.CheapestRivalPrice = dollars;
            }
        }
        var g = s.Governance;
        foreach (var d in g.Departments) if (d.RegionId == market) v.Departments.Add(d);
        foreach (var voice in g.Voices) if (voice.RegionId == market) v.Voices.Add(voice);
        v.IndoorWeakness = Carrier.Core.Governance.CustomerSignalAdapter.Weakness(s, market, SignalKind.Indoor);
        v.NoServiceWeakness = Carrier.Core.Governance.CustomerSignalAdapter.Weakness(s, market, SignalKind.NoService);
        v.CongestionWeakness = Carrier.Core.Governance.CustomerSignalAdapter.Weakness(s, market, SignalKind.Congestion);
        foreach (var p in g.Proposals) if (p.RegionId == market && IsNetworkPlan(p)) v.Plans.Add(p);
        return v;
    }
}

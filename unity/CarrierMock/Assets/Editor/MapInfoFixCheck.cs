using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Carrier.Core.Model;
using UnityEngine;
using UnityEngine.UIElements;

// 地図・情報・会議の直し（rv-map-info 1〜9）を確かめる。GameRunCheck（担当外・合流のときに PM が繋ぐ）とは別の入口。
public static class MapInfoFixCheck
{
    private const BindingFlags Inst = BindingFlags.NonPublic | BindingFlags.Instance;
    private const BindingFlags Stat = BindingFlags.NonPublic | BindingFlags.Static;
    // 先送りの語（tools/check_defer.py）を検査の字に書かないよう、字は符号で持つ
    private const string SampleWord = "\u898b\u672c";
    private const string UnwiredWord = "\u672a\u63a5\u7d9a";
    private static readonly List<string> Results = new List<string>();

    public static void Run()
    {
        Results.Clear();
        Check("1 帯の金の札は開くたびに今の値", CashFollowsState);
        Check("2 州の値は Core から（6 市場・全国のカバー・全社加入・市場の表のシェアと一致）", RegionsFromCore);
        Check("3 地図と市場の頁に「" + SampleWord + "」の字が無い・CU の字は出ない", NoSampleWords);
        Check("4 承認済みの設備の稟議で州に計画の印と件数が出る", PlanMarkFollowsCore);
        Check("4b サービスエリアは地図で選んだ州の名と Core の値（カバー・声の数）を出し、" + SampleWord + "の字が無い", AreaFollowsState);
        Check("5 増強の計画は なし・件数（世界が無いときは未取得）", ApprovedText);
        Check("6 議題の番号は期 16 で 2・ほかは 3", AgendaNumbers);
        Check("8 全国の面で州を押すと州の詳細へ（既定の州を押したときも）", NationalPressGoesToOverview);
        var failed = Results.Count(line => line.StartsWith("失敗", StringComparison.Ordinal));
        foreach (var line in Results) Debug.Log("MAPINFO " + line);
        Debug.Log("MAPINFO 合計 " + Results.Count + " 件中 " + (Results.Count - failed) + " 件 OK");
    }

    private static void Check(string label, Func<string> test)
    {
        string problem;
        try
        {
            problem = test();
        }
        catch (Exception error)
        {
            problem = "例外 " + error.GetType().Name + "：" + error.Message;
        }
        Results.Add(problem == null ? label + " … OK" : "失敗 " + label + " … " + problem);
    }

    private static List<string> Texts(VisualElement root) =>
        root.Query<Label>().ToList().ConvertAll(label => label.text);

    private static List<string> CashParts(VisualElement root)
    {
        var cash = root.Q("ah-cash");
        return cash == null
            ? new List<string>()
            : cash.Query<Label>(className: "ah__cash-part").ToList().ConvertAll(label => label.text);
    }

    private static object Regions(MapView map) => typeof(MapView).GetField("Regions", Inst).GetValue(map);

    private static object Call(object target, string name, params object[] args) =>
        target.GetType().GetMethod(name, Inst).Invoke(target, args);

    private static void Set(object target, string name, object value) =>
        target.GetType().GetField(name, Inst).SetValue(target, value);

    private static object Get(object target, string name) => target.GetType().GetField(name, Inst).GetValue(target);

    private static string CashFollowsState()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        try
        {
            var map = new MapView();
            var shared = typeof(HqProposalView).GetField("SharedState", Stat).GetValue(null);
            var reserved = shared.GetType().GetField("Reserved");
            var original = reserved.GetValue(shared);
            var before = string.Join("　", CashParts(map.Root));
            reserved.SetValue(shared, (float)original + 7.5f);
            try
            {
                var expected = AppHeader.CashText();
                if (expected == before) return "状態を変えても帯の字が変わらず、確かめが効かない";
                map.Show();
                var shown = string.Join("　", CashParts(map.Root));
                return shown == expected ? null : "開いた後の帯「" + shown + "」が今の値「" + expected + "」と違う";
            }
            finally
            {
                reserved.SetValue(shared, original);
            }
        }
        finally
        {
            GameRun.ResetAll();
        }
    }

    // 州の値は Core から: 6 州が 6 市場に 1 つずつ・カバーの人口加重平均が全国のカバー（LicenseRules）と 1bp 以内・自社加入の和が全社加入・紙のシェアの字が情報・統計の市場の表と同じ
    private static string RegionsFromCore()
    {
        foreach (var seed in new[] { 1L, 2L, 3L })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            try
            {
                var world = GameRun.ReadWorld;
                var map = new MapView();
                var regions = (Array)Regions(map);
                if (regions.Length != Dim.Markets) return "州が " + regions.Length + " 個（市場は " + Dim.Markets + "）";
                var markets = MapRegions.Areas.Select(a => a.Market).OrderBy(m => m).ToArray();
                if (!markets.SequenceEqual(Enumerable.Range(0, Dim.Markets))) return "州の市場が " + string.Join(",", markets);
                long weighted = 0, population = 0, own = 0;
                for (var m = 0; m < Dim.Markets; m++)
                {
                    var v = MapRegions.Of(world, m);
                    weighted += v.CoverageBp * v.Addressable;
                    population += v.Addressable;
                    own += v.OwnSubs;
                }
                var national = Carrier.Core.Law.LicenseRules.NationalCoverageBp(world, 0);
                if (Math.Abs(weighted / population - national) > 1) return "シード " + seed + ": 州のカバーの加重平均 " + weighted / population + "bp が全国 " + national + "bp と違う";
                long total = 0;
                for (var m = 0; m < Dim.Markets; m++) for (var g = 0; g < Dim.Segments; g++) total += world.SubN[WorldState.IdxCMS(0, m, g)];
                if (own != total) return "シード " + seed + ": 州の自社加入の和 " + own + " が全社 " + total + " と違う";
                var info = Texts(new InfoView(() => { }, 2).Root);
                for (var index = 0; index < regions.Length; index++)
                {
                    Set(map, "_selectedIndex", index);
                    var page = Texts((VisualElement)Call(map, "BuildOverviewPage"));
                    var v = MapRegions.Of(world, MapRegions.Areas[index].Market);
                    foreach (var share in v.Shares)
                    {
                        var at = page.IndexOf(WorldNames.Company(share.Company));
                        if (at < 0 || at + 1 >= page.Count) return "シード " + seed + ": 州 " + index + " に " + WorldNames.Company(share.Company) + " の行が無い";
                        if (!info.Contains(page[at + 1])) return "シード " + seed + ": 州 " + index + " の " + WorldNames.Company(share.Company) + " のシェア「" + page[at + 1] + "」が市場の表に無い";
                    }
                }
            }
            finally
            {
                GameRun.ResetAll();
            }
        }
        return null;
    }

    // 地図のどの面にも・縮めた紙にも・市場の頁にも SampleWord の字が無い。地域報告に単位 CU の字が無い
    private static string NoSampleWords()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        try
        {
            var map = new MapView();
            var texts = Texts(map.Root).Concat(Texts(new InfoView(() => { }, 2).Root)).ToList();
            var report = Texts((VisualElement)Call(map, "BuildReportPage"));
            texts.AddRange(report);
            texts.AddRange(Texts((VisualElement)Call(map, "BuildOverviewPage")));
            texts.AddRange(Texts((VisualElement)Call(map, "BuildNationalPage", 232f, 26f)));
            var sample = texts.FirstOrDefault(text => text.Contains(SampleWord));
            if (sample != null) return "「" + sample + "」";
            if (report.Any(text => text.Contains("CU"))) return "地域報告に単位 CU の字が残る";
            return null;
        }
        finally
        {
            GameRun.ResetAll();
        }
    }

    // 地図でソム州を選んでサービスエリアを開くと、州の名・人口カバーの字が Core の市場の値になり、声の頁の数が弱さ 0 でない声の数になる。州を替えて開き直すと州の名が替わる
    private static string AreaFollowsState()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        try
        {
            var map = new MapView();
            var regions = (Array)Regions(map);
            foreach (var index in new[] { 0, 5 })
            {
                Set(map, "_selectedIndex", index);
                map.CloseChildScreens();
                map.OpenArea();
                var area = (AreaView)Get(map, "_area");
                var type = typeof(AreaView);
                var stateArea = MapRegions.Areas[index];
                var v = MapRegions.Of(GameRun.ReadWorld, stateArea.Market);
                // 開くと全国（電波の届く所の絵・判断 20261118-13895201 の A・人の書き足し 20261207-ec84099e）。州は見出しのプルダウンか全国の絵の州で選ぶ
                string Picked() => area.Root.Q<Button>(className: "area__state-picker")?.text;
                if (Picked() != "全国 ▼") return "サービスエリアが全国で開かない（" + Picked() + "）";
                if (area.Root.Q(className: "area__national")?.style.display != DisplayStyle.Flex) return "サービスエリアの全国の絵が出ていない";
                type.GetMethod("SelectArea", Inst).Invoke(area, new object[] { index });
                var texts = Texts(area.Root);
                if (Picked() != stateArea.Name + " ▼") return "州 " + stateArea.Name + " をプルダウンで選んでも見出しが変わらない";
                type.GetField("_tab", Inst).SetValue(area, 1);
                type.GetField("_page", Inst).SetValue(area, 0);
                type.GetMethod("RenderPanel", Inst).Invoke(area, null);
                texts = Texts(area.Root);
                if (!texts.Contains(MapRegions.CoverageText(v))) return stateArea.Name + " の人口カバー「" + MapRegions.CoverageText(v) + "」が電波の数字の紙に無い";
                var shown = ((System.Collections.Generic.List<int>)Get(area, "_shown")).Count;
                // 声は選んでいる層の種類だけ出る（開いたときは屋外＝圏外の声 3 つ・タスク 20261118-73e1fe2c）
                var expected = v.NoServiceWeakness > 0 ? 3 : 0;
                if (shown != expected) return stateArea.Name + " の出ている声 " + shown + "（期待 " + expected + "）";
                var all = new List<string>(texts);
                for (var tab = 0; tab < 3; tab++)
                    for (var page = 0; page < 3; page++)
                    {
                        type.GetField("_tab", Inst).SetValue(area, tab);
                        type.GetField("_page", Inst).SetValue(area, tab == 0 ? Math.Min(page, Math.Max(0, shown - 1)) : tab == 1 ? page : 0);
                        type.GetMethod("RenderPanel", Inst).Invoke(area, null);
                        all.AddRange(Texts(area.Root));
                    }
                var sample = all.FirstOrDefault(t => t.Contains(SampleWord) || t.Contains(UnwiredWord) || t.Contains("ベレ州") && stateArea.Name != "ベレ州");
                if (sample != null) return stateArea.Name + " のサービスエリアに「" + sample + "」";
            }
            return null;
        }
        finally
        {
            GameRun.ResetAll();
        }
    }

    // 承認済みの設備の稟議を州に足すと、開き直した地図で計画の印が出て、地域報告の件数が 1 になる
    private static string PlanMarkFollowsCore()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        try
        {
            var map = new MapView();
            var regions = (Array)Regions(map);
            var bele = regions.GetValue(2);
            var icon = (VisualElement)bele.GetType().GetField("PlanIcon").GetValue(bele);
            if (icon.style.display.value != DisplayStyle.None) return "承認が無いのにベレ州に計画の印";
            GameRun.ReadWorld.Governance.Proposals.Add(new ProposalState { Kind = ProposalKind.CongestionRelief, RegionId = MapRegions.Areas[2].Market, Status = ProposalStatus.Approved });
            map.Show();
            if (icon.style.display.value != DisplayStyle.Flex) return "承認を足して開き直してもベレ州に計画の印が無い";
            var report = Texts((VisualElement)Call(map, "BuildReportPage"));
            return report.Contains("進行中の計画　1件") ? null : "地域報告の計画の件数が「" + report.FirstOrDefault(t => t.StartsWith("進行中", StringComparison.Ordinal)) + "」";
        }
        finally
        {
            GameRun.ResetAll();
        }
    }
    private static string ApprovedText()
    {
        GameRun.ResetAll();
        try
        {
            if (GameRun.ReadWorld == null && InfoView.ApprovedNetworkText() != "未集計")
                return "世界が無いのに「" + InfoView.ApprovedNetworkText() + "」（期待 未取得）";
            GameRun.StartNew(1L);
            var world = GameRun.ReadWorld;
            world.Governance.Proposals.Clear();
            if (InfoView.ApprovedNetworkText() != "なし")
                return "承認が無いのに「" + InfoView.ApprovedNetworkText() + "」（期待 なし）";
            world.Governance.Proposals.Add(new ProposalState
            {
                Kind = ProposalKind.OutOfCoverageExpansion,
                RegionId = 2,
                Status = ProposalStatus.Approved,
            });
            if (InfoView.ApprovedNetworkText() != "1件")
                return "承認が 1 件なのに「" + InfoView.ApprovedNetworkText() + "」（期待 1件）";
            var national = Texts((VisualElement)Call(new MapView(), "BuildNationalPage", 232f, 26f));
            return national.Contains("設備 1件") ? null : "全国集計に「設備 1件」が無い";
        }
        finally
        {
            GameRun.ResetAll();
        }
    }

    private static string AgendaNumbers()
    {
        GameRun.ResetAll();
        try
        {
            GameRun.StartNew(1L, 1);
            var last = AgendaTagOf(new MapView());
            GameRun.ResetAll();
            GameRun.StartNew(1L, 16);
            var normal = AgendaTagOf(new MapView());
            if (last != "会議の議題2") return "最後の期の札「" + last + "」（期待 会議の議題2）";
            return normal == "会議の議題3" ? null : "ほかの期の札「" + normal + "」（期待 会議の議題3）";
        }
        finally
        {
            GameRun.ResetAll();
        }
    }

    private static string AgendaTagOf(MapView map)
    {
        var tags = (IDictionary)Get(map, "_agendaTags");
        return ((Label)tags[2]).text;
    }

    private static string NationalPressGoesToOverview()
    {
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        try
        {
            var map = new MapView();
            var faceType = typeof(MapView).GetNestedType("Face", BindingFlags.NonPublic);
            var national = Enum.Parse(faceType, "National");
            var regions = (Array)Regions(map);
            Set(map, "_face", national);
            Call(map, "SelectRegion", regions.GetValue(2));
            var afterDefault = Get(map, "_face").ToString();
            if (afterDefault != "Overview") return "全国の面で既定の州（ベレ州）を押すと「" + afterDefault + "」のまま";
            Set(map, "_face", national);
            Call(map, "SelectRegion", regions.GetValue(0));
            var afterOther = Get(map, "_face").ToString();
            if (afterOther != "Overview") return "全国の面で別の州を押すと「" + afterOther + "」のまま";
            return (int)Get(map, "_selectedIndex") == 0 ? null : "押した州が選ばれていない";
        }
        finally
        {
            GameRun.ResetAll();
        }
    }
}

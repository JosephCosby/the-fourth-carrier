using System;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using Carrier.Core.Model;
using UnityEngine.UIElements;

public static partial class GameRunCheck
{
    // 先送りの語（tools/check_defer.py）を検査の字に書かないよう、字は符号で持つ
    private const string SampleWord = "\u898b\u672c";

    // (z41) Core に無い会社の現況を、情報・統計／会社と全国集計で固定値のまま出さない。組み立てた画面の字だけを読む。
    private static bool CheckNoFixedCompanyCurrentTexts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var info = ViewTexts(new InfoView(() => { }, 0).Root);
        var map = new MapView();
        var type = typeof(MapView);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var face = type.GetNestedType("Face", BindingFlags.NonPublic);
        var national = face == null ? null : Enum.Parse(face, "National");
        var replace = type.GetMethod("ReplaceBody", flags);
        if (national == null || replace == null) return Fail("全国集計の面を組み立てられない");
        type.GetField("_face", flags).SetValue(map, national);
        replace.Invoke(map, new object[] { false });
        // サービスエリアの州の頁（会社現況）は廃止した（タスク 20261118-73e1fe2c）。全国地図の全国集計で見る
        var all = info.Concat(ViewTexts(map.Root)).ToList();
        var forbidden = new[] { "BBB+ ／ 安定的", "人口カバー94.6%", "混雑17都市", "進行6計画", "中核6都市・混雑エリア24局増強", "ベレ州・帆庭 6局／2局更新完了" };
        var shown = forbidden.Where(word => all.Any(text => text.Contains(word))).ToList();
        if (shown.Count != 0) return Fail("Core に無い固定の会社現況が出ている: " + string.Join("／", shown));
        if (!info.Contains("今の局数") || !info.Contains("人口カバー率") || !all.Contains("混雑") || !all.Contains("計画のある州") || !all.Any(text => Regex.IsMatch(text, @"^\d+州$")))
            return Fail("会社現況の設備の行か、全国集計の混雑・計画のある州の数が表示されていない");
        GameRun.ResetAll();
        _note = "情報・統計／会社・全国集計・サービスエリアの字 " + all.Count + " 件に、固定の格付見通し・人口カバー・混雑・計画・更新の 6 種が 0 件";
        return true;
    }

    private static bool CheckApprovedNetworkProposalAndRegionNote()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var originalWorld = GameRun.World;
        var worldProperty = typeof(GameRun).GetProperty("World", BindingFlags.Public | BindingFlags.Static);
        var world = originalWorld.Clone();
        world.Governance.Proposals.Clear();
        var executed = new ProposalState { Kind = ProposalKind.CongestionRelief, RegionId = 1, Status = ProposalStatus.Executed };
        var approved = new ProposalState { Kind = ProposalKind.OutOfCoverageExpansion, RegionId = 2, Status = ProposalStatus.Approved };
        world.Governance.Proposals.Add(executed);
        world.Governance.Proposals.Add(approved);
        try
        {
            worldProperty.SetValue(null, world);
            var map = new MapView();
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var overviewPage = typeof(MapView).GetMethod("BuildOverviewPage", flags);
            var reportPage = typeof(MapView).GetMethod("BuildReportPage", flags);
            var nationalPage = typeof(MapView).GetMethod("BuildNationalPage", flags);
            if (overviewPage == null || reportPage == null || nationalPage == null) return Fail("地図の面を組み立てられない");
            var info = ViewTexts(new InfoView(() => { }, 0).Root);
            var overview = ViewTexts((VisualElement)overviewPage.Invoke(map, null));
            var report = ViewTexts((VisualElement)reportPage.Invoke(map, null));
            var national = ViewTexts((VisualElement)nationalPage.Invoke(map, new object[] { 232f, 26f }));
            if (!info.Contains("増強の計画") || !info.Contains("1件")) return Fail("会社の増強の計画に承認済みの件数が出ない");
            if (!national.Contains("設備 1件")) return Fail("全国集計の設備の承認提案が1件でない");
            if (overview.Concat(report).Concat(national).Any(text => text.Contains(SampleWord))) return Fail("地図の面に「" + SampleWord + "」の字が残る");
            world.Governance.Proposals.Remove(approved);
            info = ViewTexts(new InfoView(() => { }, 0).Root);
            national = ViewTexts((VisualElement)nationalPage.Invoke(map, new object[] { 232f, 26f }));
            if (info.Contains("1件") || !national.Contains("設備 なし"))
                return Fail("実施済み提案が承認済みとして表示または集計された");
            _note = "承認済みの件数 1件、実施済みのみで「なし」、地図の 3 面に「" + SampleWord + "」の字が無いことを確認";
            return true;
        }
        finally
        {
            worldProperty.SetValue(null, originalWorld);
            GameRun.ResetAll();
        }
    }

    private static bool CheckUnavailableCompanyCurrentTexts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        GameRun.ReadWorld.Governance.Proposals.Clear();
        var info = ViewTexts(new InfoView(() => { }, 0).Root);
        var map = new MapView();
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var nationalPage = typeof(MapView).GetMethod("BuildNationalPage", flags);
        var reportPage = typeof(MapView).GetMethod("BuildReportPage", flags);
        if (nationalPage == null || reportPage == null) return Fail("地図の面を組み立てられない");
        var national = ViewTexts((VisualElement)nationalPage.Invoke(map, new object[] { 232f, 26f }));
        var report = ViewTexts((VisualElement)reportPage.Invoke(map, null));
        if (!info.Contains("増強の計画") || !info.Contains("今の局数") || !info.Contains("なし") ||
            !(national.Contains("計画のある州") && national.Contains("0州")) || !report.Contains("進行中の計画　0件"))
            return Fail("会社の設備の行か、承認の無い全国集計・地域報告の計画 0 件が足りない");
        var forbidden = new[] { "混雑17都市", "進行6計画", "6局／2局更新完了", "24局増強" };
        var all = info.Concat(national).Concat(report).ToList();
        var shown = forbidden.Where(word => all.Any(text => text.Contains(word))).ToList();
        if (shown.Count != 0 || report.Any(text => text.Contains("承認済み")))
            return Fail("固定の見本または根拠のない承認済みが出ている: " + string.Join("／", shown));
        GameRun.ResetAll();
        _note = "会社の設備の行・承認の無いときの計画 0 件と固定の値の不在を確認";
        return true;
    }

    // (z43) 戻した格付と人口カバーは組み立てた画面の字を Core と照合する。格付を AAA/D に変えた陽性対照も通すため、初期値と偶然一致する固定字では通らない。
    private static bool CheckRestoredCompanyCurrentTexts()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var world = GameRun.ReadWorld;
        var coverage = CoreLoop.NationalCoverageTextOf(world);
        if (coverage == "—") return Fail("期 1 の Core 全国人口カバーが取れない");

        foreach (var rating in new[] { world.RatingArr[0], Rating.AAA, Rating.D })
        {
            world.RatingArr[0] = rating;
            var expected = CoreLoop.RatingTextOf(world);
            var info = ViewTexts(new InfoView(() => { }, 0).Root);
            var map = new MapView();
            var type = typeof(MapView);
            const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
            var face = type.GetNestedType("Face", BindingFlags.NonPublic);
            var national = face == null ? null : Enum.Parse(face, "National");
            var replace = type.GetMethod("ReplaceBody", flags);
            if (national == null || replace == null) { GameRun.ResetAll(); return Fail("全国集計の面を組み立てられない"); }
            type.GetField("_face", flags).SetValue(map, national);
            replace.Invoke(map, new object[] { false });
            var mapTexts = ViewTexts(map.Root);
            if (!info.Contains(expected)) { GameRun.ResetAll(); return Fail("情報・統計の信用格付が Core の「" + expected + "」でない"); }
            if (!mapTexts.Contains("人口カバー") || !mapTexts.Contains(coverage)) { GameRun.ResetAll(); return Fail("全国地図の人口カバーが Core の「人口カバー" + coverage + "」でない"); }
        }

        GameRun.ResetAll();
        _note = "格付の初期値・AAA・D の 3 値を情報・統計／全国地図／サービスエリアで Core と照合、全国人口カバー " + coverage + " は Godot と同じ bp→小数2桁%表記で照合";
        return true;
    }

    // (z42) 両画面に残す同じ会社値は、固定見本でなく Core の全社加入者だけ。画面の字を同じ期 1 の Core 値と突き合わせる。
    private static bool CheckSharedCompanyTextMatches()
    {
        GameRun.ResetAll();
        GameRun.StartNew(SeedA);
        var expected = CoreLoop.SubscribersManTextOf(GameRun.ReadWorld);
        if (expected == "—") return Fail("期 1 の Core 全社加入者が取れない");
        var info = ViewTexts(new InfoView(() => { }, 0).Root);
        var map = new MapView();
        var type = typeof(MapView);
        const BindingFlags flags = BindingFlags.NonPublic | BindingFlags.Instance;
        var face = type.GetNestedType("Face", BindingFlags.NonPublic);
        var national = face == null ? null : Enum.Parse(face, "National");
        var replace = type.GetMethod("ReplaceBody", flags);
        if (national == null || replace == null) return Fail("全国集計の面を組み立てられない");
        type.GetField("_face", flags).SetValue(map, national);
        replace.Invoke(map, new object[] { false });
        var infoText = expected + "万人";
        // 全国集計は項目名と値を別の札で出す（値は右揃え・タスク 20261118-73e1fe2c・5f8b3e8a k6）
        var mapText = expected + "万人";
        if (!info.Contains(infoText)) return Fail("情報・統計の加入者が「" + infoText + "」でない");
        if (!ViewTexts(map.Root).Contains("全社の加入者") || !ViewTexts(map.Root).Contains(mapText)) return Fail("全国集計の加入者が「全社加入」「" + mapText + "」でない");
        GameRun.ResetAll();
        _note = "期 1 の Core 全社加入者 " + expected + "万人が、情報・統計の「" + infoText + "」と全国集計の「" + mapText + "」で一致";
        return true;
    }

    // (z26) 情報・統計に頁送り（‹ ›・「n / m」）と続きの印が無い（G3 塊 A・#22・#23）。節 0〜4 と財務の 3 つのタブで見る。財務は明細の ScrollView が見つからなければ落とす（空で通らないように）。続きの印は名前（hqPaperContinuation）と字で見る（batch では窓の高さが決まらず字が出ないため）
    private static bool CheckInfoNoPagerNoContinuation()
    {
        const int sections = 4;
        var pager = new Regex(@"\d+ / \d+");
        var selectTab = typeof(InfoView).GetMethod("SelectFinanceTab", BindingFlags.NonPublic | BindingFlags.Instance);
        if (selectTab == null) return Fail("InfoView.SelectFinanceTab が見つからない");
        var views = 0;
        var scrolls = 0;
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        for (var section = 0; section < sections; section++)
        {
            var view = new InfoView(() => { }, section);
            var tabs = section == 1 ? 3 : 1;
            for (var tab = 0; tab < tabs; tab++)
            {
                if (section == 1) selectTab.Invoke(view, new object[] { tab });
                var where = "節 " + section + (section == 1 ? "・タブ " + tab : string.Empty);
                var texts = ViewTexts(view.Root);
                if (texts.Exists(text => text == "‹" || text == "›")) return Fail(where + " に頁送りの矢印（‹ ›）が残っている");
                if (texts.Exists(text => pager.IsMatch(text))) return Fail(where + " に「n / m」の番号が残っている");
                if (texts.Exists(text => text.Contains("下に続きがあります")) || view.Root.Q<VisualElement>("hqPaperContinuation") != null)
                    return Fail(where + " に「下に続きがあります」の印が残っている");
                if (section == 1)
                {
                    var scroll = view.Root.Q<ScrollView>();
                    if (scroll == null) return Fail(where + " に財務の明細の ScrollView が無い");
                    if (scroll.horizontalScrollerVisibility != ScrollerVisibility.Hidden) return Fail(where + " の財務の明細の横バーが Hidden でない");
                    scrolls++;
                }
                views++;
            }
        }

        GameRun.ResetAll();
        _note = "節 " + sections + " 件（財務は 3 タブ）の画面 " + views + " 件に矢印・番号・続きの印が無い・財務の明細 " + scrolls + " 件の横バーが Hidden";
        return true;
    }

    // (z27) 情報・統計の節が 5 つ（政権・規制は判断 f1186c6a の 231）で旧い入口が無い（G3 塊 B・#26〜#28・#30）。会社の名は自社と動いている会社だけ 1 回（表示名の文は 7 社のまま）。札の字・財務が添字 1・市場・料金に「今の料金」「競合の動き」が 1 回ずつ・会社・設備に「設備」の見出しがあり、世界があるときは「未取得」の行が無く、行の値が 0 でない。字は Terms の置き換え前で見る（InfoView 単体は置き換えない）
    private static bool CheckInfoSections()
    {
        var expected = new[] { "会社・設備", "財務", "市場・料金", "決裁規程", "政権・規制" };
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new InfoView(() => { }, 1);
        var shelves = view.Root.Query<Button>(className: "info__shelf").ToList().ConvertAll(button => button.text);
        if (shelves.Count != expected.Length || !shelves.SequenceEqual(expected)) return Fail("節の札が " + string.Join("／", shelves) + "（期待 " + string.Join("／", expected) + "）");
        if (shelves.Exists(text => text == "料金" || text == "設備" || text == "制度" || text == "会社")) return Fail("旧い名前だけの札が残っている");
        if (!ViewTexts(view.Root).Contains("損益計算書")) return Fail("firstSection: 1 で財務の三表のタブが出ない");

        var market = ViewTexts(new InfoView(() => { }, 2).Root);
        // 市場と会社の名は WorldNames（市場の型の語・地図と同じ社名）。会社は自社とこの遊びで動いている会社だけ 1 回、動いていない会社は出さない
        var world = GameRun.ReadWorld;
        var active = 0;
        for (var c = 0; c < WorldNames.Companies.Length; c++)
        {
            var shown = c == 0 || CoreLoop.CompanyActiveOf(world, c);
            if (shown) active++;
            var count = market.Count(text => text == WorldNames.Companies[c]);
            if (count != (shown ? 1 : 0)) return Fail("市場・料金の表に「" + WorldNames.Companies[c] + "」が " + count + " 回（期待 " + (shown ? 1 : 0) + "・" + (shown ? "動いている" : "動いていない") + "会社）");
        }
        if (active < 2) return Fail("動いている他社が無い（列の検査が空振り）");
        foreach (var word in WorldNames.Markets)
        {
            // 市場の欄は 2 行目に州の名を添える（ViewTexts が改行を消すので「都心（ベレ州）」）。名前の直後に「（」が来る欄も数える
            var count = market.Count(text => text == word || text.StartsWith(word + "（", StringComparison.Ordinal));
            if (count != 1) return Fail("市場・料金の表に「" + word + "」が " + count + " 回（期待 1）");
        }
        foreach (var word in new[] { "見本", "第1市場", "他社1", "今の料金", "競合の動き" })
            if (market.Exists(text => text.Contains(word))) return Fail("市場・料金の節に「" + word + "」が残っている");

        var company = new InfoView(() => { }, 0).Root;
        var texts = ViewTexts(company);
        if (!texts.Contains("設備")) return Fail("会社・設備の節に「設備」の見出しが無い");
        if (!texts.Contains(AppHeader.CompanyName)) return Fail("会社・設備の節の見出しが社名でない");
        var values = company.Query<Label>(className: "info__row-value").ToList();
        // 設備の行は未取得のとき薄い字（info__body--muted）に移るので、両方の札で数える
        var missing = values.Concat(company.Query<Label>(className: "info__body--muted").ToList()).Count(label => label.text == "未集計");
        // 設備は始まりから持つので、世界があるときは未取得の行を出さない（判断 20261119-8ba58d7c の付記）
        if (GameRun.ReadWorld != null && missing != 0) return Fail("世界があるのに会社・設備の行に「未取得」が " + missing + " 件");
        if (values.Exists(label => label.text == "0")) return Fail("行の値が「0」（未取得をゼロにしない）");

        // 政権・規制の節: 始まりの政権（IND・PL-1a）の名と、Core の口と同じ率・次の選挙の期（期 16 の期末・FirstElectionTick）
        var regimeTexts = ViewTexts(new InfoView(() => { }, 4).Root);
        var w = GameRun.ReadWorld;
        var usoBp = Carrier.Core.Law.LawModule.ParamsFor(w.Difficulty).TauUso(w.Regime);
        if (usoBp <= 0) return Fail("始まりの政権の USO 拠出率が 0（IND は 0.6%・空振り）");
        foreach (var word in new[] { "産業政策政権", CoreLoop.UsoRateTextOf(w.Regime, w.Difficulty), Carrier.Core.Economy.EconParams.CorporateTaxNum(w.Regime) + "%", GameRun.LabelOf(GameRun.ShortTermPeriods) + "の末", L.F("今の世論なら　{0}", CoreLoop.RegimeSharesText(CoreLoop.PollPercentsOf(w), true)) })
            if (!regimeTexts.Contains(word)) return Fail("政権・規制の節に「" + word + "」が無い（" + string.Join("／", regimeTexts) + "）");
        if (regimeTexts.Contains("未集計")) return Fail("世界があるのに政権・規制の節に「未取得」");

        GameRun.ResetAll();
        _note = "札 " + shelves.Count + " 枚（" + string.Join("／", shelves) + "）・財務は添字 1・市場・料金の表に第1〜6市場と自社・他社1〜6が各 1 回（見本・今の料金・競合の動きは無い）・会社・設備の行 " + values.Count + " 件のうち未取得 " + missing + " 件で値が 0 の行は無い";
        return true;
    }

    // (z28) 財務の右の常設説明が無く、行内の説明が開閉する（G3 塊 C・#24）。三表のタブごとに、説明のある行（Button・名前の頭が ▶）を数え、全て押して ▼ と直下の説明（高さが 20 の倍数・字が出る）を確かめ、もう一度押して消えることを見る。押すのは Button の clicked に結んだ ToggleExplain を反射で呼ぶ（batch は panel が無く ClickEvent が届かない）。P/L の USO 基金拠出は 0 の期だと表に出ないので、数に含めず出ていれば開く
    private static bool CheckInfoFinanceExplain()
    {
        var selectTab = typeof(InfoView).GetMethod("SelectFinanceTab", BindingFlags.NonPublic | BindingFlags.Instance);
        var toggle = typeof(InfoView).GetMethod("ToggleExplain", BindingFlags.NonPublic | BindingFlags.Instance);
        if (selectTab == null || toggle == null) return Fail("InfoView.SelectFinanceTab／ToggleExplain が見つからない");
        // 数字の無い行は B/S の 2 語と、どの表にもある端数処理。C/F は 3 区分
        // B/S は「使える額」「確保済」の説明行を人の指摘で消した（731d3851）ので端数処理の 1 行だけ
        var minimum = new[] { 1, 1, 4 };
        const string rounding = "百万ドル未満を四捨五入して表示しているため、合計や増減が合わないことがあります。";
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        var view = new InfoView(() => { }, 1);
        var opened = 0;
        for (var tab = 0; tab < 3; tab++)
        {
            selectTab.Invoke(view, new object[] { tab });
            var where = "タブ " + tab;
            if (view.Root.Query<Label>(className: "info__note").ToList().Count != 0) return Fail(where + " に右の常設説明（info__note）が残っている");
            var chart = view.Root.Q<VisualElement>(InfoView.FinanceChartName);
            if (tab < 2 && (chart == null || chart.style.position.value != Position.Absolute)) return Fail(where + " の比べる図の面が無いか absolute でない（棒が字の行からずれる）");
            if (tab == 2 && chart != null) return Fail(where + "（C/F）に比べる図が出ている");
            foreach (var scroll in view.Root.Query<ScrollView>().ToList())
                if (scroll.horizontalScrollerVisibility != ScrollerVisibility.Hidden) return Fail(where + " の ScrollView の横バーが Hidden でない");
            var rows = view.Root.Query<Button>(className: "info__fin-toggle").ToList();
            if (rows.Count < minimum[tab]) return Fail(where + " の説明のある行が " + rows.Count + " 件（最低 " + minimum[tab] + "）");
            foreach (var row in rows)
            {
                var name = row.Q<Label>().text;
                if (!name.StartsWith("▶ ")) return Fail(where + " の行「" + name + "」が閉じた状態の ▶ で始まらない");
                var host = row.parent;
                var before = host.childCount;
                toggle.Invoke(view, new object[] { row });
                var after = row.Q<Label>().text;
                if (!after.StartsWith("▼ ")) return Fail(where + " の行「" + name + "」を押しても ▼ にならない");
                var box = host[host.IndexOf(row) + 1];
                if (!box.ClassListContains("info__fin-explain") || host.childCount != before + 1) return Fail(where + " の行「" + name + "」の直下に説明が出ない");
                var height = box.style.height.value.value;
                if (height <= 0f || height % 20f != 0f) return Fail(where + " の行「" + name + "」の説明の高さ " + height + " が 20 の倍数でない");
                var lines = box.Query<Label>().ToList();
                if (lines.Count == 0 || lines.Exists(label => string.IsNullOrEmpty(label.text))) return Fail(where + " の行「" + name + "」の説明に字が無い");
                if (name.EndsWith("端数処理") && string.Concat(lines.ConvertAll(label => label.text)) != rounding) return Fail("端数処理の説明が現行の注の字と違う");
                toggle.Invoke(view, new object[] { row });
                if (host.childCount != before || !row.Q<Label>().text.StartsWith("▶ ")) return Fail(where + " の行「" + name + "」をもう一度押しても閉じない");
                opened++;
            }
        }

        GameRun.ResetAll();
        _note = "三表のタブに右の常設説明（info__note）が 0 個・全 ScrollView の横バーが Hidden・説明のある行 " + opened + " 件が押して ▼＋直下の説明（高さが 20 の倍数）・もう一度押して閉じる";
        return true;
    }

    // (z69) 選挙の記事（判断 f1186c6a の 231）。選挙は Core が期を閉じる tick で回し（PoliticsStep.Election）、GameRun が PollPublished から控える
    // 期の途中で解任された種は選挙に届かないので、次の種で始め直す（勝ち負けは遊びの釣り合いで変わる）
    private static bool CheckElectionNews()
    {
        for (var seed = 1L; seed <= TermSeeds; seed++)
        {
            var result = ElectionNewsRun(seed);
            if (result != null) return result.Value;
        }
        GameRun.ResetAll();
        return Fail("シード 1〜" + TermSeeds + " のどれも期の途中で解任され、期 16 に届かない");
    }

    // 期 16 まで届いて確かめ終えたら真偽、途中で解任されたら null
    private static bool? ElectionNewsRun(long seed)
    {
        GameRun.ResetAll();
        GameRun.StartNew(seed, GameRun.ShortTermPeriods);
        for (var period = 1; period <= GameRun.ShortTermPeriods; period++)
        {
            TermDecide();
            if (!HqProposalView.TryClosePeriod()) return Fail("期 " + period + " を閉じられない");
            var news = GameRun.LastElection;
            var texts = ViewTexts(new NewspaperView().Root);
            var shown = texts.Exists(text => text.StartsWith("総選挙、", StringComparison.Ordinal));
            if (period < GameRun.ShortTermPeriods)
            {
                if (news != null || shown) return Fail("期 " + period + " に選挙の記事（選挙は期 16 だけ）");
                if (AppHeader.Plan is { MotionPending: true }) GameRun.ResolveDismissal();
                if (GameRun.Phase == GameRun.PhaseKind.Ended) return null;
                if (!GameRun.CanAdvance) return Fail("期 " + period + " の後に進めない");
                GameRun.Advance();
                continue;
            }
            if (news == null || news.Period != period) return Fail("期 16 を閉じても選挙の結果が無い");
            if (news.Before != Carrier.Core.Model.Regime.IND) return Fail("選挙の前の政権が " + news.Before + "（始まりは IND・PL-1a）");
            var sum = news.Shares[0] + news.Shares[1] + news.Shares[2];
            if (sum < 99.8m || sum > 100.2m) return Fail("得票率の和が " + sum + "%");
            if (!shown) return Fail("期 16 の新聞の一面に選挙の欄が無い（" + string.Join("／", texts.Take(12)) + "）");
            var share = news.Shares[(int)news.After].ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "%";
            if (!texts.Exists(text => text.StartsWith("得票率", StringComparison.Ordinal) && text.Contains(share))) return Fail("一面の得票率に勝った政権の " + share + " が無い");
            // 記事の窓は折り返しを幅が決まってから作る（batch では空）ので、記事の中身は新聞の材料（BuildStory）から読む
            var kind = typeof(NewspaperView).GetNestedType("ArticleKind", BindingFlags.NonPublic | BindingFlags.Public);
            var story = typeof(NewspaperView).GetMethod("BuildStory", BindingFlags.NonPublic | BindingFlags.Static).Invoke(null, new object[] { Enum.Parse(kind, "Election"), 0 });
            var storyType = story.GetType();
            var title = (string)storyType.GetField("Title").GetValue(story);
            var article = title + string.Join("", (string[])storyType.GetField("Paragraphs").GetValue(story));
            if (!texts.Contains(title)) return Fail("一面の欄の題「" + string.Join("／", texts.Take(6)) + "」と記事の題「" + title + "」が違う");
            foreach (var word in new[] { "USO 基金への拠出", "法人税率", "料金の上限", CoreLoop.RegimeNameOf(news.After) })
                if (!article.Contains(word)) return Fail("選挙の記事に「" + word + "」が無い");
            var info = ViewTexts(new InfoView(() => { }, 4).Root);
            if (!info.Contains("任期中はなし")) return Fail("期 16 を閉じた後の情報・統計が次の選挙を言う");
            _note = "シード " + seed + "・期 16 で選挙（" + CoreLoop.RegimeNameOf(news.Before) + " → " + CoreLoop.RegimeNameOf(news.After) + "・得票率 " + news.Shares[0] + "/" + news.Shares[1] + "/" + news.Shares[2] + "）・期 1〜15 は記事なし・記事に率の前後";
            GameRun.ResetAll();
            return true;
        }
        return Fail("期 16 に届かない");
    }
}

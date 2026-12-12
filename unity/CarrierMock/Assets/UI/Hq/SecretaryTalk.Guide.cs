using System;
using System.Collections.Generic;
using System.Globalization;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;

// 秘書の「操作を教えてほしい」「この稟議をどう見るか」「数字の読み方を教えてほしい」。問いは分類→項目の 2 段（画面の案 版 11 の G と LABEL）。
// 文は画面の案の文を、画面と Core に合わせて直した文（照合の表 scratch/dec097/secretary/tree/check.md・20261121-e9d2ddff）。数字は持ち主から読み、
// 文の前提（品質の行がある・紙を開いている・1 つの市場の案など）が成り立たない項目は並べない（新しい文は足さない）
public sealed partial class SecretaryTalk
{
    private static readonly string Top = L.T("最初に戻る");
    // 「分類」は何を指すか分かりにくい（20261121-eaea139a k1）。行き先の画面の問い（どの話題か）で言う
    private static readonly string GroupBack = L.T("話題を選び直す");
    private static readonly string SameGroup = L.T("ほかを聞く");

    // 話を進めない戻る系（画面の案の NAV）。答えの列に混ぜず、下の帯の左に控えめに置く
    private static readonly HashSet<string> NavLabels = new HashSet<string>
    {
        SameGroup, L.T("ほかにも頼む"), L.T("稟議を頼む"), GroupBack, Top,
    };

    // 今いる最初の問いの話題（howto・judge・read）と分類。戻る系の行き先に使う
    private string _curTop;
    private Group _curGroup;

    private sealed class Group
    {
        public readonly string Name;
        public readonly string Key;
        public readonly string[] Leaves;
        public Group(string name, string key, params string[] leaves) { Name = name; Key = key; Leaves = leaves; }
    }

    // 関連書類（h_doc）は画面に無いので外した（check.md の h_doc）
    private static readonly Dictionary<string, (string Say, Group[] Groups)> Tops = new Dictionary<string, (string, Group[])>
    {
        ["howto"] = (L.T("どこが分かりにくいでしょうか。"), new[]
        {
            new Group(L.T("稟議の決め方"), "g_h_dec", "h_dec", "h_ret", "h_cond"),
            new Group(L.T("本社の画面"), "g_h_hq", "h_tray", "h_circ", "h_office", "h_hr"),
            new Group(L.T("ほかの画面"), "g_h_other", "h_map", "h_info", "h_cash"),
            new Group(L.T("四半期と目標"), "g_h_term", "h_goal", "h_meet", "h_next"),
        }),
        ["judge"] = (null, new[]
        {
            new Group(L.T("お金と目標"), "g_j_money", "j_cash", "j_goal", "j_others"),
            new Group(L.T("見込みの確かさ"), "g_j_sure", "j_who", "j_bad", "j_rival"),
            new Group(L.T("決め方"), "g_j_how", "j_no", "j_cond", "j_ret"),
        }),
        ["read"] = (L.T("稟議書の数字を、どの画面で確かめるか説明します。"), new[]
        {
            new Group(L.T("稟議書の要点"), "g_r_paper", "r_gain", "r_diff", "r_pay"),
            new Group(L.T("州の数字"), "g_r_state", "r_share", "r_quality", "r_util"),
            new Group(L.T("会社の数字"), "g_r_co", "r_margin", "r_rating"),
            new Group(L.T("練習してみる"), "q1"),
        }),
    };

    private static readonly Dictionary<string, string> LeafLabels = new Dictionary<string, string>
    {
        ["h_dec"] = L.T("決裁の4つの判断"), ["h_ret"] = L.T("差し戻しの理由"), ["h_cond"] = L.T("条件付き承認"), ["h_tray"] = L.T("未決箱と頁送り"),
        ["h_cash"] = L.T("使える額と確保済み"), ["h_goal"] = L.T("年度の目標"), ["h_meet"] = L.T("経営会議と方針"), ["h_circ"] = L.T("回覧"),
        ["h_office"] = L.T("社内と社員の声"), ["h_hr"] = L.T("人事情報"), ["h_map"] = L.T("全国地図"), ["h_info"] = L.T("情報・統計"), ["h_next"] = L.T("四半期の進め方"),
        ["j_cash"] = L.T("お金は足りるか"), ["j_goal"] = L.T("目標に効くか"), ["j_who"] = L.T("見込みは当てになるか"), ["j_bad"] = L.T("不利な点は"),
        ["j_no"] = L.T("承認しないとどうなる"), ["j_rival"] = L.T("他社はどう出るか"), ["j_cond"] = L.T("条件を付けるなら"), ["j_ret"] = L.T("差し戻すなら"),
        ["j_others"] = L.T("ほかの稟議との兼ね合い"), ["r_gain"] = L.T("効果・負担の読み方"), ["r_share"] = L.T("シェアのポイント"), ["r_quality"] = L.T("品質の点"),
        ["r_pay"] = L.T("今四半期の申請額"), ["r_margin"] = L.T("営業利益率"), ["r_diff"] = L.T("1年後・しない場合との差"), ["r_util"] = L.T("使用率と混雑"),
        ["r_rating"] = L.T("格付と借入"), ["q1"] = L.T("練習してみる"),
    };

    // 秘書が見る稟議（開いている紙、無ければ机の表紙）と、紙を開いているか
    private (HqProposalView.Proposal Proposal, ProposalState State, bool Open) Target()
    {
        var (proposal, open) = _target?.Invoke() ?? (null, false);
        if (proposal == null || proposal.Completed || proposal.CoreId == 0) return (null, null, false);
        var state = GameRun.World?.Governance.Proposals.Find(x => x.Id == proposal.CoreId && x.Version == proposal.CoreVersion);
        return state == null ? (null, null, false) : (proposal, state, open);
    }

    private bool HasTarget => Target().Proposal != null;

    private void Topic(string top)
    {
        var (say, groups) = Tops[top];
        _curTop = top;
        _curGroup = null;
        if (top == "judge") say = Target().Proposal is { } p ? L.F("{0}ですね。私から「承認すべき」とは言いません。何が気になりますか。", p.Title) : null;
        if (say == null) { Root(); return; }
        var choices = new List<Choice>();
        foreach (var group in groups)
        {
            var g = group;
            if (g.Key == "q1")
            {
                if (Leaf("q1").HasValue) choices.Add(new Choice(g.Name, () => Node("q1")));
                continue;
            }
            if (g.Leaves.Length == 0 || !Array.Exists(g.Leaves, k => Leaf(k).HasValue)) continue;
            choices.Add(new Choice(g.Name, () => Category(top, g)));
        }
        choices.Add(new Choice(Top, Root, true));
        Say(say, choices.ToArray());
    }

    private void Category(string top, Group group)
    {
        _curTop = top;
        _curGroup = group;
        var choices = new List<Choice>();
        foreach (var key in group.Leaves)
        {
            var k = key;
            if (Leaf(k).HasValue) choices.Add(new Choice(LeafLabels[k], () => Node(k)));
        }
        choices.Add(new Choice(GroupBack, () => Topic(top), true));
        Say(L.F("{0}ですね。どれを聞きますか。", group.Name), choices.ToArray());
    }

    // 項目を出す。上の段へ戻る札の代わりに、今いる分類の「同じ話題のほかを聞く」と「話題を選び直す」をどの項目にも付ける（答えから進んだ先の項目も同じ分類にいるとみなす。20261121-eaea139a k1）
    private void Node(string key)
    {
        var leaf = Leaf(key);
        if (!leaf.HasValue) { Root(); return; }
        var (say, chips) = leaf.Value;
        var choices = new List<Choice>();
        string top = null;
        Group home = null;
        foreach (var pair in Tops)
            foreach (var g in pair.Value.Groups)
                if (g.Key != "q1" && Array.IndexOf(g.Leaves, key) >= 0) { top = pair.Key; home = g; }
        if (home != null) { _curTop = top; _curGroup = home; }
        top = _curTop;
        home = _curGroup;
        foreach (var (label, next) in chips)
        {
            if (top != null && Tops.ContainsKey(next)) continue;
            if (next != "root" && !Tops.ContainsKey(next) && !Leaf(next).HasValue) continue;
            var n = next;
            choices.Add(new Choice(label, () => Go(n), NavLabels.Contains(label)));
        }
        if (top != null)
        {
            var t = top;
            var h = home;
            if (h != null) choices.Add(new Choice(SameGroup, () => Category(t, h), true));
            choices.Add(new Choice(GroupBack, () => Topic(t), true));
        }
        Say(say, choices.ToArray());
    }

    private void Go(string key)
    {
        if (key == "root") Root();
        else if (Tops.ContainsKey(key)) Topic(key);
        else Node(key);
    }

    private static (string, string)[] Chips(params (string, string)[] chips) => chips;

    // 項目の文と答え。前提が成り立たないときは null（並べない）
    private (string Say, (string Label, string Next)[] Chips)? Leaf(string key)
    {
        var (p, s, open) = Target();
        var single = s != null && s.RegionId >= 0 && s.RegionId < WorldNames.Markets.Length && ProposalGenerator.BundleRegions(s).Count < 2;
        var market = single ? WorldNames.Market(s.RegionId) : string.Empty;
        var area = single ? AreaName(s.RegionId) : string.Empty;
        switch (key)
        {
            // ── 操作を教えてほしい ──
            case "h_dec": return (L.T("承認はそのまま実行、条件付き承認は額や中身に条件を付けて実行、差し戻しは理由を付けて書き直させます。却下すると、この案は実施されません。"), Chips((L.T("差し戻しは何回まで"), "h_dec2"), (L.T("ほかを聞く"), "howto")));
            case "h_dec2": return (L.T("同じ案の差し戻しは、同じ四半期のうち3回までです。3回目の後は、承認か却下のほか、翌四半期まで保留にもできます。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_ret": return (L.T("差し戻すときは、直したい所の理由を選びます。起案者が書き直し、同じ四半期のうちに新しい版が戻ります。押せない理由は、その案では直せない所で、理由がボタンに出ます。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_cond": return (L.T("条件付き承認では、「設備を2割削る」のような条件を選びます。削った分だけ効果も小さくなります。値下げの割合を削る条件は、支出でなく売上の減りを小さくします。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_tray": return (L.T("左の未決箱に、今四半期に決める稟議が並んでいます。5件を超えると頁が分かれるので、下の矢印で送ってください。太い枠の稟議書が今開いている稟議です。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_cash": return (L.T("使える額は、現金から、もう承認して払う予定のお金（確保済み）を引いた額です。稟議の承認は、使える額の中で考えてください。足りないときは借入の稟議が要ります。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_goal": return (L.T("画面の下に今年度の目標が並びます。年度末の取締役会で判定されます。上の帯には、判定まであと何四半期かが出ています。届かない年が続くと、解職の議案が出ます。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_meet": return (L.T("「経営会議を開く」で四半期を締めます。会議で方針に重みを置くと、翌四半期の起案の向きが変わります。届く稟議の欄で、どの稟議が上がってきそうか分かります。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_circ": return (L.T("回覧は、社長の決裁が要らない、専決で決まった稟議の結果です。読んでおくと、部署が何をしたかが分かります。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_office": return (L.T("社内の画面では、部署ごとの人数と、残業・人手不足・職場の老朽の声が分かります。声が続く部署は士気が下がり、辞める人が増えます。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_hr": return (L.T("人事情報では、課長・部長の能力と人物評、年収が分かります。稟議の起案者の人物評は、見込みの癖を知るのに役立ちます。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_map": return (L.T("全国地図の「州の詳細」で州ごとのシェア・カバー・通信品質、「州の報告」で最安の料金と使用率・混雑、増強の計画が分かります。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_info": return (L.T("情報・統計には、会社・設備（信用格付を含む）、財務（損益計算書・貸借対照表・キャッシュ・フロー計算書）、市場・料金、決裁規程、政権・規制の棚があります。"), Chips((L.T("ほかを聞く"), "howto")));
            case "h_next": return (L.T("稟議を全部決めたら、下の帯の「経営会議を開く」から四半期を締めます。決めていない稟議は、翌四半期へ持ち越されます。"), Chips((L.T("ほかを聞く"), "howto")));

            // ── この稟議をどう見るか ──
            case "j_cash":
            {
                if (p == null) return null;
                var (before, after, cost) = CashOf(p);
                // 申請額が億の丸めに消える案は 2 択が同じ字になるので問わない
                if (Money.ShowOkuFine(after) == Money.ShowOkuFine(before + cost)) return null;
                return (L.F("上の帯の「使える額」を見てください。今は{0}ドルです。この稟議の今四半期の申請額{1}を引くと、どれくらい残るでしょう。", Units.Oku(Money.ShowOkuFine(before)), ProposalBridge.DisplayCost(p)),
                    Chips((L.F("約{0}ドル", Units.Oku(Money.ShowOkuFine(after))), "j_cash_ok"), (L.F("約{0}ドル", Units.Oku(Money.ShowOkuFine(before + cost))), "j_cash_ng")));
            }
            case "j_cash_ok":
                if (p == null) return null;
                // 「4 期の支出」の行が無い案（今期で払い終わる）には来期以降の払いの文を言わない
                return (FourQuarterShown(s) ? L.T("そのとおりです。ただし翌四半期以降の払いもあります。稟議書の見込みの頁の「1年の支出」で、次の3四半期を含む払いも見ると安心です。") : L.T("そのとおりです。"), Chips((L.T("ほかを聞く"), "judge")));
            case "j_cash_ng":
            {
                if (p == null) return null;
                var (before, after, _) = CashOf(p);
                return (L.F("足すのではなく、引きます。使える額{0}ドルから申請額{1}を引いて、約{2}ドルが残ります。", Units.Oku(Money.ShowOkuFine(before)), ProposalBridge.DisplayCost(p), Units.Oku(Money.ShowOkuFine(after))), Chips((L.T("ほかを聞く"), "judge")));
            }
            case "j_goal":
                // 柱は売上・EBITDA（案 D・20261122-70a69eed）。印の決め方は ProposalBridge.GoalMarksOf と同じ
                if (!open || !single) return null;
                return (L.T("下の帯の目標①は売上、目標②は EBITDA です。見込みの頁でシェアが有利で減収の無い案は売上に、営業キャッシュフローが有利な案は EBITDA に効きます。稟議書の「目標① ↑」の印でも分かります。"),
                    Chips((L.T("ほかを聞く"), "judge")));
            case "j_who":
            {
                if (!open || p.ProposerKey == null) return null;
                var traits = PersonTraits.LabelsOfKey(p.ProposerKey);
                // 2・3 文目は「見込みが楽観的」と「書類が正確」の両方があるときの文（ほかの組み合わせの文は画面の案に無い）
                if (!traits.Contains(L.T("見込みが楽観的")) || !traits.Contains(L.T("書類が正確"))) return null;
                return (L.F("稟議書の「人物評」を見てください。{0}は「{1}」です。数字の計算は確かですが、効果は大きめに出がちです。", p.Proposer, string.Join(L.Sep, traits)),
                    Chips((L.T("どれくらい割り引く"), "j_who2"), (L.T("ほかの人の癖は"), "j_who3"), (L.T("ほかを聞く"), "judge")));
            }
            case "j_who2": return p == null ? null : (L.T("決まった割合はありません。"), Chips((L.T("ほかを聞く"), "judge")));
            case "j_who3": return !open ? null : (L.T("人事情報で、課長・部長ごとの人物評が見られます。「見込みが楽観的」とある方の案は、効果を少し割り引いて見てもよいでしょう。"), Chips((L.T("ほかを聞く"), "judge")));
            case "j_bad":
                // 償却で利益率が下がるのは設備の案（混雑の解消・圏外の拡大）
                if (!open || s.Forecast.ProfitMarginDeltaBp >= 0 || (s.Kind != ProposalKind.CongestionRelief && s.Kind != ProposalKind.OutOfCoverageExpansion)) return null;
                return (L.F("見込みの内訳に「利益率 {0}」とあります。設備は償却が何年も続くため、利益率は少し下がります。情報・統計の「会社・設備」の棚の、信用格付の下の説明（利益率）と並べて見てください。", ProposalBridge.PointText(s.Forecast.ProfitMarginDeltaBp)), Chips((L.T("ほかを聞く"), "judge")));
            case "j_no":
                if (!single || s.Kind != ProposalKind.CongestionRelief) return null;
                return (L.F("要点の数字は「しない場合との差」です。承認しなければ{0}の混雑は残り、苦情が続くと解約が増えます。全国地図の「州の報告」で、{1}の使用率がどれくらいかを見てください。", market, area), Chips((L.T("ほかを聞く"), "judge")));
            case "j_rival":
                if (!single) return null;
                return (L.F("全国地図の「州の詳細」で{0}の各社のシェアが、「州の報告」で最安の料金が分かります。混雑していると、安い他社へ移るお客様が出ます。", area), Chips((L.T("ほかを聞く"), "judge")));
            case "j_cond":
                if (p == null || ProposalBridge.ConditionOptions(p).Count == 0) return null;
                return (L.T("額を削る条件なら、今四半期の申請額が減り、効果の見込みも計算し直されます。お金は気になるけれど案はよい、というときに使ってください。"), Chips((L.T("ほかを聞く"), "judge")));
            case "j_ret":
                // 人事の稟議は差し戻しの札の名が替わる（ProposalBridge.ReturnCards）
                if (s == null || OrganizationStep.IsOrganizationKind(s.Kind)) return null;
                return (L.T("見込みが楽観的だと思われたら「見込みを見直す」で数字の出し直しを、対象の市場が違うと思われたら「対象を変える」を選んでください。"), Chips((L.T("ほかを聞く"), "judge")));
            case "j_others":
            {
                var others = HqProposalView.PendingProposalCount - 1;
                if (p == null || others <= 0) return null;
                return (L.F("未決箱にはほかに {0}件あります。全部を承認すると使える額を超えないか、上の帯と未決箱の申請額を足して見てください。", others.ToString(CultureInfo.InvariantCulture)), Chips((L.T("ほかを聞く"), "judge")));
            }

            // ── 数字の読み方を教えてほしい ──
            case "r_gain": return (L.T("効果は緑、負担は赤で書いてあります。どちらも「承認した場合の1年後」と「承認しない場合の1年後」の差です。効果が負担に見合うかを、目標と使える額に照らして決めてください。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_share":
                // 差の字は開いている（表紙の）稟議のシェアの差。無い案では例の数が無いので並べない
                if (!single || s.Forecast.ShareDeltaBp == 0) return null;
                return (L.F("シェアの「{0}」は、その市場の人口に占める自社の加入者の割合が{1}上がるという意味です。今の値は、全国地図の「州の詳細」の「自社の加入者」を「加入可能人口」で割ると分かります。", ProposalBridge.PointText(s.Forecast.ShareDeltaBp), ProposalBridge.PointText(s.Forecast.ShareDeltaBp)),
                    Chips((L.T("全国のシェアとの関係"), "r_share2"), (L.T("ほかを聞く"), "read")));
            case "r_share2": return (L.T("州のシェアは、その州の大きさの分だけ全国に効きます。州の大きさは「州の詳細」の加入可能人口で確認してください。加入者が増えれば、下の帯の目標①の売上も伸びます。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_quality": return (L.T("品質は100点満点です。州ごとの点は全国地図の「州の詳細」の通信品質に出ています。品質が下がると解約が増え、売上に響きます。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_pay": return (L.T("今四半期の申請額は、承認すると確保済みに入るお金です。上の帯の「使える額」と比べてください。翌四半期以降の払いは確保済みに入らず、稟議書の見込みの頁の「1年の支出」に出ます。見てください。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_margin":
            {
                var world = GameRun.ReadWorld;
                if (s == null || s.Forecast.ProfitMarginDeltaBp == 0 || world == null) return null;
                var nowBps = CreditRating.Explain(world, MapRegions.Player).MarginBps;
                if (!nowBps.HasValue) return null;
                return (L.F("営業利益率は、売上に対する本業の利益の割合です。今の値は情報・統計の「会社・設備」の棚の、信用格付の下の説明（利益率）に出ています。{0} なら、今 {1} のとき {2} になる見込みです。", ProposalBridge.PointText(s.Forecast.ProfitMarginDeltaBp), BpsText(nowBps.Value), BpsText(nowBps.Value + s.Forecast.ProfitMarginDeltaBp)), Chips((L.T("ほかを聞く"), "read")));
            }
            case "r_diff": return (L.T("要点の数字は「承認した場合の1年後」と「しない場合の1年後」の差です。今の値からの増え方ではありません。放っておけば下がる数字は、下がらずに済んだ分が効果になります。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_util": return (L.T("使用率は、局の容量をお客様がどれだけ使っているかです。全国地図の「州の報告」に州ごとに出ています。100%に達すると混雑の苦情が出始めます。"), Chips((L.T("ほかを聞く"), "read")));
            case "r_rating":
            {
                // 最後の文は上場前だけの文（CreditRating の上場前の財務の段）
                var world = GameRun.ReadWorld;
                var listed = world != null && world.CompaniesArr[MapRegions.Player].Listed;
                return (L.F("信用格付は、情報・統計の「会社・設備」の棚に出ています。下がると借入の利率が上がります。{0}", (listed ? string.Empty : L.T("上場の前の今は、格付で財務が一番重く見られます。"))), Chips((L.T("ほかを聞く"), "read")));
            }
            case "q1":
                // 取締役会待ちになる稟議は承認しても予約しない（使える額が減らない）ので練習に使わない。2 問目は市場の品質を問うので 1 つの市場の案だけ
                if (p == null || p.WaitsBoard || !single) return null;
                {
                    var (before, after, _) = CashOf(p);
                    if (Money.ShowOkuFine(after) == Money.ShowOkuFine(before)) return null;
                    return (L.T("練習です。この稟議を承認したら、使える額はいくら残るでしょう。上の帯を見て答えてください。"),
                        Chips((L.F("約{0}ドル", Units.Oku(Money.ShowOkuFine(after))), "q1_ok"), (L.F("約{0}ドル", Units.Oku(Money.ShowOkuFine(before))), "q1_ng"), (L.T("分からない"), "r_pay")));
                }
            case "q1_ok":
                if (!single) return null;
                return (L.F("正解です。では次です。{0}（{1}）の今の通信品質は、どの画面で確かめられるでしょう。", market, area),
                    Chips((L.T("全国地図の「州の詳細」"), "q2_ok"), (L.T("情報・統計の「財務」"), "q2_ng"), (L.T("社内"), "q2_ng")));
            case "q1_ng":
            {
                if (p == null) return null;
                var (before, after, _) = CashOf(p);
                return (L.F("{0}ドルは承認する前の額です。承認すると今四半期の申請額{1}が出ていくので、約{2}ドルになります。", Units.Oku(Money.ShowOkuFine(before)), ProposalBridge.DisplayCost(p), Units.Oku(Money.ShowOkuFine(after))), Chips((L.T("もう一度"), "q1"), (L.T("話題を選び直す"), "read")));
            }
            case "q2_ok": return (L.T("そのとおりです。これで、この稟議は自分で見られます。困ったときだけ呼んでください。"), Chips((L.T("話題を選び直す"), "read"), (Top, "root")));
            case "q2_ng": return (L.T("州ごとの品質は全国地図の「州の詳細」にあります。情報・統計や社内には、州ごとの品質は出ていません。"), Chips((L.T("もう一度"), "q1_ok"), (L.T("話題を選び直す"), "read")));
        }
        return null;
    }

    // 上の帯と同じ使える額と、この稟議を承認した後の使える額（画面の承認の試算 HqProposalView.OutcomeOf と同じ足し引き）
    private static (float Before, float After, float Cost) CashOf(HqProposalView.Proposal p)
    {
        var cost = float.Parse(p.Cost, CultureInfo.InvariantCulture);
        var capacity = HqProposalView.CashCapacity;
        var reserved = HqProposalView.ReservedCash;
        var before = Money.ShownUsable(capacity, HqProposalView.BeginningCash, reserved);
        var after = !p.ReservesOnApproval ? before : Money.ShownUsable(capacity - cost, HqProposalView.BeginningCash, reserved + cost);
        return (before, after, cost);
    }

    // 見込みの頁に「4 期の支出」の行が出るか（ProposalBridge の見込みの表と同じ条件）
    private static bool FourQuarterShown(ProposalState s) =>
        s != null && s.Kind != ProposalKind.LiquidityDefense && s.Kind != ProposalKind.CapitalRaise
        && s.Forecast.FourQuarterSpend.Raw > 0 && s.Forecast.FourQuarterSpend.Raw != s.Forecast.CurrentQuarterSpend.Raw;

    private static string AreaName(int market)
    {
        foreach (var a in MapRegions.Areas)
            if (a.Market == market) return a.Name;
        return string.Empty;
    }

    // 画面の利益率と同じ小数 1 桁（CoreLoop.RatingBasisTextOf）
    private static string BpsText(long bps) => Math.Round(bps / 100m, 1, MidpointRounding.AwayFromZero).ToString("0.0", CultureInfo.InvariantCulture) + "%";
}

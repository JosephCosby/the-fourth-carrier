using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine.UIElements;

// 三面 年次表彰（goal-system §3）。年度末の号だけ頁を 1 つ足す。値は Core の判定の記録（WorldState.Award・Awards.Judge）を写すだけで、画面で判定しない。
// 賞の名前・理由・条件の文は goal-system §2.2 の表、社長の一言は §3.2 の 3（賞ごとに 1 文・数値なし）が根拠。
// 効果（世論・信任・採用）は Core の Awards.ApplyEffects が持つが、§3 は画面に出すと決めていないので書かない。
public sealed partial class NewspaperView
{
    private sealed class AwardText
    {
        // 正式名（見出し）とやさしい名前（下に小さく添える）。正式名は手本の表彰の名づけ方に倣った架空の名（goal-system §2 の手本の欄・判断 20261125-bb114f7c の 1A）
        public readonly string FormalName;
        public readonly string Name;
        public readonly string Reason;
        public readonly string[] Conditions;
        public readonly string PresidentLine;
        // 落ちた条件の番号（AwardRecord.FailedCondition）ごとの自社の行。{0} は自社の値・{1} は閾値（整形済み）
        public readonly string[] Failed;

        public AwardText(string formalName, string name, string reason, string[] conditions, string presidentLine, string[] failed)
        {
            FormalName = formalName;
            Name = name;
            Reason = reason;
            Conditions = conditions;
            PresidentLine = presidentLine;
            Failed = failed;
        }
    }

    // 賞は実在の表彰に手本のある物だけ（判断 20261125-cc611ff1 の 1A・手本は goal-system §2.2）。認定の賞（働きやすい・育成）は基準を満たせば受賞、調査の賞は 1 位。
    // 認定は何社でも（2A）だが、AI は材料が無く測らない DEFER(D-121) ので「何社でも」とは書かない
    private static readonly Dictionary<int, AwardText> AwardTexts = new Dictionary<int, AwardText>
    {
        [Awards.Workplace] = new AwardText(L.T("健康職場優良企業認定"), L.T("働きやすい会社の認定"), L.T("士気・残業の声・離職率が基準内"),
            new[] { L.T("社員の士気（0〜100・人数で重みをつけた年平均）が60以上"), L.T("「残業が多い」声が四半期あたり平均1件未満"), L.T("離職率が年6%以下") },
            L.T("働く人を大事にしてきたのが伝わった。"),
            new[] { L.T("社員の士気 {0}／必要 {1}"), L.T("「残業が多い」声が四半期あたり平均1件以上"), L.T("離職率が年6%を超えた") }),
        [Awards.Growth] = new AwardText(L.T("年間急成長企業賞"), L.T("売上がいちばん伸びた会社の賞"), L.T("売上の伸び率が全社で最大"),
            new[] { L.T("最大3年前の年の売上から、今年の売上までの伸び率が全社でいちばん高い"), L.T("売上が伸びている（伸び率がプラス）") },
            L.T("売上が伸びたのは、現場が売り込んだおかげだ。"),
            new[] { L.T("{1}年の売上の伸び {0}・伸びていない"), L.T("{1}年の売上の伸び {0}・他社のほうが高い") }),
        [Awards.Quality] = new AwardText(L.T("通信品質満足度調査 第1位"), L.T("電波の満足度がいちばん高い会社"), L.T("全国の通信品質がいちばん高い"),
            new[] { L.T("全国の通信品質（人口で重みをつけた年平均）が全社でいちばん高い") },
            L.T("電波を磨き続けた現場の成果だ。"),
            new[] { L.T("通信品質 {0}／1位の会社 {1}") }),
        [Awards.Retention] = new AwardText(L.T("顧客満足度調査 第1位"), L.T("お客様の満足度がいちばん高い会社"), L.T("解約率が全社でいちばん低い"),
            new[] { L.T("解約率の年平均が全社でいちばん低い（満足しているお客様ほど解約しない）") },
            L.T("お客様に選ばれ続けているのは誇りだ。"),
            new[] { L.T("解約率 {0}／いちばん低い会社 {1}") }),
        [Awards.Training] = new AwardText(L.T("人材育成優良企業認定"), L.T("人を育てた会社の認定"), L.T("研修が行き届き、離職が減った"),
            new[] { L.T("すべての部署の研修の行き届きが80%以上"), L.T("離職率が前の年度より低い") },
            L.T("人を育てるのは時間がかかるが、報われた。"),
            new[] { L.T("研修の行き届き いちばん低い部署 {0}／必要 {1}"), L.T("離職率が前の年度より下がっていない") }),
    };

    // 文化は不変（WebGL で ja-JP の文化データが無いと静的初期化が例外になり新聞が開けなくなりうる・Common/Money.cs の PriceCu と同じ理由）。出す字は数字・小数点だけ
    private static readonly CultureInfo Ja = CultureInfo.InvariantCulture;

    // 自社の値と閾値の字（AwardRecord の単位は Awards.Judge の各賞の作りに合わせる）
    private static (string Value, string Threshold) AwardValueText(AwardRecord r)
    {
        switch (r.AwardId)
        {
            // 売上の伸びの閾値の欄は比べた年数
            case Awards.Growth: return (PercentText(r.PlayerValue / 10000m), r.Threshold.ToString(Ja));
            case Awards.Quality: return (DecimalText(FxRatio(r.PlayerValue), 2), DecimalText(FxRatio(r.Threshold), 2));
            case Awards.Retention: return (PercentText(FxRatio(r.PlayerValue)), PercentText(FxRatio(r.Threshold)));
            case Awards.Training: return (r.PlayerValue.ToString(Ja) + "%", r.Threshold.ToString(Ja) + "%");
            default: return (r.PlayerValue.ToString(Ja), r.Threshold.ToString(Ja));
        }
    }

    private static decimal FxRatio(long raw) => raw / (decimal)Fx.OneRaw;
    // 割合の汎用の整形口が Common に無い（docs/conventions/components.md）ので、桁を丸めてから不変の文化で字にする（十進の桁数は丸めの桁にそろう）
    // 負号は U+2212（docs/conventions/format.md の増減の符号）
    private static string DecimalText(decimal v, int digits)
    {
        var rounded = Math.Round(v, digits, MidpointRounding.AwayFromZero);
        return rounded < 0m ? "\u2212" + (-rounded).ToString(Ja) : rounded.ToString(Ja);
    }
    private static string PercentText(decimal ratio) => DecimalText(ratio * 100m, 1) + "%";
    private static string PointText(decimal pt) => DecimalText(pt, 1) + "pt";

    // 表の受賞社の欄は 2 社まで並べ、3 社以上は先頭の 1 社と「ほかN社」（全部は読み物に出す）
    private static string WinnersText(List<string> winners) =>
        winners.Count == 0 ? L.T("受賞社なし") : winners.Count <= 2 ? string.Join(L.Sep, winners) : L.F("{0} ほか{1}社", winners[0], (winners.Count - 1));

    private static string CompanyLabel(int c) => c == 0 ? AppHeader.CompanyName : WorldNames.Company(c);

    // 年度末の号の三面。判定の記録が無い号（年度末でない・序章・記録の無い古いセーブ）は null
    private static NewspaperAwards AwardsOfIssue()
    {
        var world = GameRun.ReadWorld;
        if (world?.Award == null || GameRun.ClosedYearPillarsOf(IssuePeriod()) == null || world.Award.Records.Count == 0) return null;
        var year = world.Award.Records.Max(r => r.YearIndex);
        var records = world.Award.Records.Where(r => r.YearIndex == year).ToList();
        var rows = new List<NewspaperAwardRow>();
        foreach (var r in records)
        {
            if (!AwardTexts.TryGetValue(r.AwardId, out var text)) continue;
            var winners = new List<string>();
            for (var c = 0; c < Dim.Companies; c++) if ((r.WinnersMask & (1 << c)) != 0) winners.Add(c == 0 ? L.F("{0}（自社）", CompanyLabel(c)) : CompanyLabel(c));
            var self = Awards.PlayerWon(r);
            rows.Add(new NewspaperAwardRow
            {
                FormalName = text.FormalName,
                Name = text.Name,
                Winners = WinnersText(winners),
                AllWinners = winners.Count == 0 ? (r.AwardId == Awards.Growth && r.Threshold == 0 ? L.T("該当なし（比べる前の年の売上がまだ無い）") : L.T("受賞社なし（条件を満たした会社が無い）")) : string.Join(L.Sep, winners),
                Reason = text.Reason,
                Self = self,
                Conditions = text.Conditions,
                SelfMeasure = SelfMeasureOf(r, text, self),
            });
        }
        // 自社の受賞を上に寄せる（朱の囲みの行を最初に見せる）。ほかは判定の順
        rows = rows.Where(x => x.Self).Concat(rows.Where(x => !x.Self)).ToList();
        var mine = rows.Count(x => x.Self);
        return new NewspaperAwards
        {
            Title = L.F("{0}年度 年次表彰", GameRun.YearOfIndex(year)),
            SelfLine = L.F("{0}　全{1}賞・行を押すと条件と自社の数字", (mine == 0 ? L.T("自社の受賞なし") : L.F("自社の受賞 {0}件", mine)), rows.Count),
            Rows = rows.ToArray(),
        };
    }

    private static string SelfMeasureOf(AwardRecord r, AwardText text, bool self)
    {
        if (!r.PlayerEligible) return r.AwardId == Awards.Growth ? L.T("比べる前の年の売上がまだ無い（次の年度から比べる）") : L.T("自社は測れる値がなかった");
        var (value, threshold) = AwardValueText(r);
        // 受賞した賞も主な値を並べる（goal-system §3.1「自社の測定値と閾値を並べる」を受賞の側にも当てる。判定の記録は主な値 1 つだけを持つ）
        // 売上の伸びの落ちた理由の文は「伸びていない」を含むので、受賞した行は値だけを並べる
        if (self && r.AwardId == Awards.Growth) return L.F("{1}年の売上の伸び {0}　条件をすべて満たした", value, threshold);
        if (self) return L.F("{0}条件をすべて満たした", (text.Failed[0].Contains("{0}") ? string.Format(Ja, text.Failed[0], value, threshold) + "　" : string.Empty));
        if (r.FailedCondition <= 0 || r.FailedCondition > text.Failed.Length) return L.T("自社は測れる値がなかった");
        return string.Format(Ja, text.Failed[r.FailedCondition - 1], value, threshold);
    }

    // 年次表彰の授与の場面（RestSceneScript.Award）が読む。この号で自社が受賞した賞の正式名（判定の順）と、先頭の賞の社長の一言（三面と同じ文）。受賞が無ければ null
    public static (List<string> Names, string PresidentLine)? SelfAwardsForScene()
    {
        var ids = SelfAwardIds();
        if (ids.Count == 0) return null;
        return (ids.Select(id => AwardTexts[id].FormalName).ToList(), AwardTexts[ids[0]].PresidentLine);
    }

    // 自社が受賞した賞の名前（判定の順）。一面の帯と社長の一言に使う
    private static IReadOnlyList<int> SelfAwardIds()
    {
        var world = GameRun.ReadWorld;
        if (world?.Award == null || GameRun.ClosedYearPillarsOf(IssuePeriod()) == null || world.Award.Records.Count == 0) return Array.Empty<int>();
        var year = world.Award.Records.Max(r => r.YearIndex);
        return world.Award.Records.Where(r => r.YearIndex == year && Awards.PlayerWon(r) && AwardTexts.ContainsKey(r.AwardId)).Select(r => r.AwardId).ToList();
    }

    // 取締役会の議長の冒頭の一言（BoardMainInput.SelfAwarded）
    internal static bool SelfAwardedThisIssue() => SelfAwardIds().Count > 0;

    // 一面の小さな帯（§3.2 の 1）。見出しの上の判定の字の右の 1 行に収めるため、賞の名前は三面に譲って件数だけを出す
    private static string[] AwardBandsOfIssue()
    {
        var count = SelfAwardIds().Count;
        return count == 0 ? Array.Empty<string>() : new[] { L.F("年次表彰 {0}賞受賞　詳しく見る ›", count) };
    }

    // 三面の社長の一言（受賞した最初の賞の 1 文。受賞なしは読み方の案内）
    private static string AwardPresidentLine()
    {
        var ids = SelfAwardIds();
        return ids.Count > 0 ? AwardTexts[ids[0]].PresidentLine : L.T("選ばれなかった賞は、行を押すと理由が読める。");
    }

    private const int AwardPage = 2;

    private VisualElement BuildAwardsFace()
    {
        var data = _source.Awards();
        var face = Box("newspaper__award-face newspaper__reveal");
        face.Add(Text(data.Title + "　" + data.SelfLine, "newspaper__face-line"));
        // 列の幅は text_width で測った最長の字（賞の名 252px・受賞社 252px・条件 224px＋押印と › の 44px）に、縦の送りの枠（約 20px）を除いた幅で足りるように決めた
        var weights = new[] { 290f, 260f, 280f };
        face.Add(FaceRow(new[] { L.T("賞"), L.T("受賞社"), L.T("条件の要約") }, weights, true));
        var rows = new ScrollView(ScrollViewMode.Vertical);
        rows.AddToClassList("newspaper__award-rows");
        rows.horizontalScrollerVisibility = ScrollerVisibility.Hidden;
        foreach (var row in data.Rows)
        {
            var line = Box("newspaper__award-row");
            line.AddManipulator(new Clickable(() => OpenAward(row)));
            line.EnableInClassList("newspaper__award-row--self", row.Self);
            var name = Box("newspaper__award-names");
            name.style.flexGrow = weights[0];
            name.pickingMode = PickingMode.Ignore;
            name.Add(AwardCell(row.FormalName, 0f, "newspaper__award-name"));
            name.Add(AwardCell(row.Name, 0f, "newspaper__award-plain"));
            line.Add(name);
            line.Add(AwardCell(row.Winners, weights[1], "newspaper__award-winners"));
            line.Add(AwardCell(row.Reason, weights[2], "newspaper__award-reason"));
            if (row.Self) line.Add(Box("newspaper__award-seal"));
            line.Add(AwardCell("›", 0f, "newspaper__award-more"));
            rows.Add(line);
        }
        face.Add(rows);
        return face;
    }

    private static Label AwardCell(string value, float weight, string className)
    {
        var cell = Text(value, "newspaper__face-cell " + className);
        cell.style.flexGrow = weight;
        cell.pickingMode = PickingMode.Ignore;
        return cell;
    }

    private void OpenAward(NewspaperAwardRow row)
    {
        var content = Box("newspaper__reader-expense-content");
        content.Add(ReaderFact(L.T("どんな賞"), row.Name));
        content.Add(ReaderFact(L.T("受賞社"), row.AllWinners));
        for (var i = 0; i < row.Conditions.Length; i++) content.Add(ReaderFact(i == 0 ? L.T("選ばれる条件") : string.Empty, row.Conditions[i]));
        content.Add(ReaderFact(L.T("自社"), row.SelfMeasure));
        OpenReader(L.T("三面 年次表彰"), row.FormalName, content);
    }
}

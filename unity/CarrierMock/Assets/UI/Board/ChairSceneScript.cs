using System;
using System.Collections.Generic;

// 議長の場面の台本。世界を変えない純粋な関数で、数字・段・判定は呼び手（BoardMainInput）が Core の値から渡す。
// 流し方は採決の演出と同じ（DismissalVoteMovie・描けている取締役会の絵に寄り、1 字ずつ出して押すと進む）。台詞は議長が告げ、必要なときだけ 1 人が一言そえる。
// 文は docs/governance/goal-system.md の §1.2・§1.3・§4.1 と、16 期の窓（MeetingController.OpenGateChoice）の事実だけから作り、信任値と個別の票は言わない。
// 行は全角 12 字×4 行まで（吹き出しの幅 336px・HqProposalView.WrapLinesFor の折り返しで数えた。やさしい言葉の置き換え後も 4 行以内）。
// 流すのは短縮の 16 期まで。17 期の最初の取締役会だけは中計を告げる（中計の間の段階・判定の起き方は確かめていないので出さない・BoardMainInput.OpeningScene）
public static class ChairSceneScript
{
    public enum Kind { FinalNotice, YearVerdict, Gate, Detection, Midterm }

    // 場面 1 つ。Skippable は右上の「スキップ」を出すか（毎年出る場面は 2 回目から・分かれ道は最初から）
    public sealed class Scene
    {
        public readonly Kind Kind;
        public readonly List<DismissalVoteScript.Beat> Beats;
        public readonly bool Skippable;

        public Scene(Kind kind, List<DismissalVoteScript.Beat> beats, bool skippable)
        {
            Kind = kind;
            Beats = beats;
            Skippable = skippable;
        }
    }

    private const string Enomoto = "enomoto";
    private const string Mizuno = "mizuno";

    // 場面ごとに「この期は流した」を覚える（取締役会を開き直しても繰り返さない）。ゲームをやり直したら戻す（GameRun.ResetAll）。続きから（AutoSave）は期の始めの値を保存する
    private static readonly Dictionary<Kind, int> PlayedPeriod = new Dictionary<Kind, int>();

    public static void ResetPlayed() => PlayedPeriod.Clear();

    // 続きから（AutoSave）が保存する「流した期」（場面と期の対の並び）
    public static int[] SavePlayed()
    {
        var pairs = new List<int>();
        foreach (var pair in PlayedPeriod)
        {
            pairs.Add((int)pair.Key);
            pairs.Add(pair.Value);
        }
        return pairs.ToArray();
    }

    public static void LoadPlayed(int[] pairs)
    {
        PlayedPeriod.Clear();
        for (var i = 0; i + 1 < pairs.Length; i += 2) PlayedPeriod[(Kind)pairs[i]] = pairs[i + 1];
    }

    // その期に初めてなら true を返して覚える。seenBefore はこのゲームで前に流したことがあるか（スキップを出す条件）
    public static bool Take(Kind kind, int period, out bool seenBefore)
    {
        seenBefore = PlayedPeriod.ContainsKey(kind);
        if (PlayedPeriod.TryGetValue(kind, out var last) && last == period) return false;
        PlayedPeriod[kind] = period;
        return true;
    }

    private static DismissalVoteScript.Beat ChairBeat(Func<string, string> nameOf, string text) =>
        new DismissalVoteScript.Beat(DismissalVoteScript.Chair, L.F("{0}｜議長", nameOf(DismissalVoteScript.Chair)), text, DismissalVoteScript.BeatKind.Chair);

    private static DismissalVoteScript.Beat RemarkBeat(Func<string, string> nameOf, string portrait, string text) =>
        new DismissalVoteScript.Beat(portrait, L.F("{0}｜取締役", nameOf(portrait)), text, DismissalVoteScript.BeatKind.Remark);

    // 中計の始まり（17 期の最初の取締役会）。中計は Core の AnnualReview が決めるので、選ばせずに決まった目標を告げる（ユーザーの答え 06f2045b）。
    // 目標は取締役会の計画の紙と同じ字（AppHeader.PillarsOf）。最終年度の値（FiscalPillarView.T・基準＋標準幅×3）
    public static List<DismissalVoteScript.Beat> Midterm(Func<string, string> nameOf, IReadOnlyList<AppHeader.PlanPillar> pillars)
    {
        var beats = new List<DismissalVoteScript.Beat> { ChairBeat(nameOf, L.T("中期経営計画が\n決まった。\n3年で、ここまで\n伸ばしてほしい。")) };
        var lines = new List<string>();
        foreach (var pillar in pillars) lines.Add(pillar.Name + " " + pillar.TargetShown);
        if (lines.Count > 0) beats.Add(ChairBeat(nameOf, L.F("3年後の目標は、\n{0}\nだ。", string.Join("\n", lines))));
        return beats;
    }

    // 最終通知（goal-system §1.3 段階 3・§4.1）。
    // 榎本の一言は §4.1 の「営業側で、シェアを立て直す案を出します」から、柱にシェアが無い（§1.2: 売上・EBITDA・ROE）ので「立て直しの案」に直した
    public static List<DismissalVoteScript.Beat> FinalNotice(Func<string, string> nameOf, Func<string, bool> seated)
    {
        var beats = new List<DismissalVoteScript.Beat>
        {
            ChairBeat(nameOf, L.T("このままでは、\n年度末の判定で、\n解職が議題に上る。\n残りは1四半期だ。"))
        };
        if (seated(Enomoto)) beats.Add(RemarkBeat(nameOf, Enomoto, L.T("営業側で、\n立て直しの案を出します。")));
        return beats;
    }

    // 年度計画の判定の講評（goal-system §1.2 の判定 3 つ・§4.1 の解除）。verdict は 0 達成・1 ぎりぎり・2 未達（FiscalPlanView.LastVerdict）。
    // noticeLifted は先の予告が今回の達成で外れたとき、noticeStanding は予告が今も立っているとき、trainingYear は 1 年目の創業計画、
    // nextYearAhead は次に「来年度の線」がある（最後の期は無い）とき。外因は Core が 0 固定（fiscal-plan.md 28 行）なので外因の台詞は置かない
    public static List<DismissalVoteScript.Beat> YearVerdict(Func<string, string> nameOf, Func<string, bool> seated, int verdict,
        bool noticeLifted, bool noticeStanding, bool trainingYear, bool nextYearAhead, string verdictWord)
    {
        var head = L.F("今年度の計画は、\n{0}と判定する。", verdictWord);
        var beats = new List<DismissalVoteScript.Beat>();
        if (verdict == 0)
        {
            beats.Add(ChairBeat(nameOf, head + (noticeLifted ? L.T("\n先の予告は解除する。") : string.Empty)));
            if (nextYearAhead && seated(Mizuno)) beats.Add(RemarkBeat(nameOf, Mizuno, L.T("来年度の線は、\n今年より高くなります。")));
        }
        else if (verdict == 1)
        {
            beats.Add(ChairBeat(nameOf, L.F("{0}\n未達には数えない。", head)));
            if (noticeStanding) beats.Add(ChairBeat(nameOf, L.T("予告は残る。\n解除は、達成だけだ。")));
        }
        else
        {
            beats.Add(ChairBeat(nameOf, head + (trainingYear ? L.T("\n1年目の未達は、\n解職の判断に数えない。") : string.Empty)));
        }
        return beats;
    }

    // 裏の手の発覚（misconduct.md §7・§8）。発覚した期の次の取締役会の頭で、水野が知らせ、議長が経緯を問う。
    // 罰と経路は新聞の短信（NewsBriefs.AddMisconduct）に任せ、ここでは言わない。議長が第三者委員会を求めるのは、発覚の後に取締役会が調査を主導する実例
    // （Sunbeam・東芝の第三者委員会・虎の巻 misconduct-realism-check.md 3-3・6-2）。重大で解職の議案が立つ期は採決の演出に任せて流さない
    public static List<DismissalVoteScript.Beat> Detection(Func<string, string> nameOf, Func<string, bool> seated)
    {
        var beats = new List<DismissalVoteScript.Beat>();
        if (seated(Mizuno)) beats.Add(RemarkBeat(nameOf, Mizuno, L.T("社長、例の件が\n外に出ました。\n今朝の新聞にも\n載っています。")));
        beats.Add(ChairBeat(nameOf, L.T("朝倉君、\n誰が、いつから\n知っていたのか。")));
        beats.Add(ChairBeat(nameOf, L.T("第三者委員会を\n置くべきだ。\n経緯は、\n包み隠さず出せ。")));
        return beats;
    }

    // 16 期の分かれ道（goal-system §1.4・窓の文と同じ事実）。endResultWord は終えたときの結果の語（終えられないときは null）。
    // yearEnd は 16 期の年度・continueFrom は続けて評価が始まる年度・deadline は上場の期限の年度（どれも GameRun.LabelOf から作る）
    public static List<DismissalVoteScript.Beat> Gate(Func<string, string> nameOf, string yearEnd, string endResultWord, string continueFrom, string deadline)
    {
        var beats = new List<DismissalVoteScript.Beat>
        {
            ChairBeat(nameOf, L.F("朝倉君、{0}を終えた。\nここで区切るか、\n続けるか。\n決めるのは君だ。", yearEnd))
        };
        if (endResultWord != null) beats.Add(ChairBeat(nameOf, L.F("区切れば、結果は\n「{0}」だ。", endResultWord)));
        beats.Add(ChairBeat(nameOf, L.F("続ければ、{0}から\n中期経営計画で評価する。\n上場の期限は{1}末だ。", continueFrom, deadline)));
        return beats;
    }
}

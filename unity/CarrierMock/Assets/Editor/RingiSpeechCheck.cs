using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Carrier.Core.Governance;
using UnityEditor;
using UnityEngine;

public static class RingiSpeechCheck
{
    private sealed class Sample
    {
        public string Group;
        public RingiSpeech.Line Line;
        public bool Deterministic;
        public Sample(string group, RingiSpeech.Line line, bool deterministic = true) { Group = group; Line = line; Deterministic = deterministic; }
    }

    public static void Run()
    {
        var lines = new List<string>();
        var actual = ActualValues();
        var observed = actual.titles.Count;
        // 3 シード × 8 期では出ない種類がある（実測 6/9）。出なかった種類は ProposalBridge と同じ題の作り方で補い、9 種すべてを展開する
        var titleOf = typeof(ProposalBridge).GetMethod("TitleOf", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static, null, new[] { typeof(Carrier.Core.Model.ProposalKind), typeof(int) }, null);
        var kinds = Enum.GetValues(typeof(Carrier.Core.Model.ProposalKind));
        foreach (Carrier.Core.Model.ProposalKind kind in kinds)
        {
            var title = (string)titleOf.Invoke(null, new object[] { kind, 0 });
            if (!actual.titles.Any(x => KindTitle(x) == KindTitle(title))) actual.titles.Add(title);
        }
        var samples = BuildSamples(actual.titles, actual.cost);
        var production = Verify(samples);
        // 題は同じ種類でも地域・額で変わるので、種類の数（KindTitle）で全種を覆ったかを見る
        var covered = actual.titles.Select(KindTitle).Distinct().Count();
        var ok = production.Count == 0 && covered >= kinds.Length;
        lines.Add((ok ? "OK" : "NG") + " 本番 " + samples.Count + "件 種類 " + covered + "/" + kinds.Length + "・題 " + actual.titles.Count + "（実測 " + observed + "・表から補った " + (actual.titles.Count - observed) + "）" + (production.Count == 0 ? string.Empty : " 赤: " + string.Join("・", production.Distinct())));
        lines.Add("創作 " + samples.Count(x => x.Line.SourceTag == "創作") + "件");

        var broken = new[]
        {
            new { Name = "穴の置換漏れ", Expected = "穴", Data = Replace(samples, 0, new RingiSpeech.Line("{案件}", samples[0].Line.SourceTag)) },
            new { Name = "禁止語の混入", Expected = "禁止語", Data = Replace(samples, 0, new RingiSpeech.Line("了解しました。", samples[0].Line.SourceTag)) },
            new { Name = "タグ欠け", Expected = "タグ", Data = Replace(samples, 0, new RingiSpeech.Line(samples[0].Line.Text, string.Empty)) },
            new { Name = "41字の行", Expected = "行長", Data = Replace(samples, 0, new RingiSpeech.Line(new string('あ', 41), samples[0].Line.SourceTag)) },
            new { Name = "語の途中で改行", Expected = "改行", Data = Replace(samples, 0, new RingiSpeech.Line("第1市場の市\n場の獲得、8.0億ドルの承認をお願いいたします。", samples[0].Line.SourceTag)) },
            new { Name = "全群を1文に潰す", Expected = "系列", Data = CollapseGroups(samples, _ => true) },
            new { Name = "開く文の群を1文に潰す", Expected = "系列", Data = CollapseGroups(samples, group => group.StartsWith("open|", StringComparison.Ordinal)) },
            new { Name = "返事の群を1文に潰す", Expected = "系列", Data = CollapseGroups(samples, group => group.StartsWith("reply|", StringComparison.Ordinal)) },
            new { Name = "返事の頭だけ消す", Expected = "系列", Data = ReplyHeadsRemoved(samples) },
            new { Name = "決定性の揺れ", Expected = "決定性", Data = ReplaceDeterminism(samples, 0) }
        };
        foreach (var item in broken)
        {
            var errors = Verify(item.Data);
            var detected = errors.Any(x => x == item.Expected);
            lines.Add((detected ? "OK" : "NG") + " 壊れた版 " + item.Name + " → " + item.Expected);
            if (!detected) ok = false;
        }
        // 画面が _decisionNote に入れる選択肢の字をそのまま渡す（直す前は短い名だけを渡す検査で通っていた）
        var choiceFailures = ChoiceFailures(out var choiceNote);
        lines.Add((choiceFailures.Count == 0 ? "OK" : "NG") + " 画面の選択肢の字 " + choiceNote + " から、写し・社長の文・返事の理由" + (choiceFailures.Count == 0 ? string.Empty : " 赤: " + string.Join("・", choiceFailures)));
        if (choiceFailures.Count > 0) ok = false;
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        File.WriteAllLines(Path.Combine(root, "scratch/dec097/unityroom/speech-check.txt"), lines);
        if (!ok) EditorApplication.Exit(1);
    }

    private static (List<string> titles, string cost) ActualValues()
    {
        var titles = new List<string>();
        var cost = string.Empty;
        foreach (var seed in new long[] { 950301, 424242, 197711 })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            for (var period = 0; period < 8; period++)
            {
                foreach (var proposal in ProposalBridge.Build())
                {
                    var kind = KindTitle(proposal.Title);
                    if (!titles.Any(title => KindTitle(title) == kind)) titles.Add(proposal.Title);
                    var displayCost = ProposalBridge.DisplayCost(proposal);
                    if (displayCost.Length > cost.Length) cost = displayCost;
                }
                if (period == 7) continue;
                foreach (var proposal in ProposalBridge.Build()) ProposalBridge.Decide(proposal, HqProposalView.Decision.Approve, out _);
                if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) break;
                GameRun.Advance();
            }
        }
        return (titles, cost);
    }

    // 選択肢（HqProposalView.DecisionOptions）の字を、空を除く 7 通りの組で渡す。社長の文は 費用内訳 → 検証方法 → 実施内容 の順で型を選び、返事には理由を選択肢の順に「・」でつないで入れる
    private static List<string> ChoiceFailures(out string note)
    {
        var failures = new List<string>();
        var options = ChoiceOptions();
        note = options.Count + " 件（" + string.Join("・", options.Select(option => option.Text)) + "）";
        if (options.Count != 3) failures.Add("選択肢の数 " + options.Count);
        var shortOf = typeof(RingiSpeech).GetMethod("ShortNameOf", System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Static);
        if (shortOf == null) failures.Add("RingiSpeech.ShortNameOf が無い（選択肢の字から短い名を引く口）");
        foreach (var option in options)
        {
            // 期待する短い名は選択肢の名（費用内訳を足す など）から取る。写しを読む RingiSpeech の表とは別に決める
            var expected = ShortNameOfLabel(option.Label);
            if (shortOf == null) continue;
            var got = (string)shortOf.Invoke(null, new object[] { option.Text });
            if (got != expected) failures.Add("字「" + option.Text + "」の短い名「" + got + "」（想定 " + expected + "）");
        }
        for (var mask = 1; mask < (1 << options.Count); mask++)
        {
            var chosen = new List<(string Label, string Text)>();
            for (var i = 0; i < options.Count; i++) if ((mask & (1 << i)) != 0) chosen.Add(options[i]);
            var names = chosen.Select(option => ShortNameOfLabel(option.Label)).ToList();
            var joined = string.Join("・", names);
            var request = new RingiSpeech.Request(GameRun.MasterSeed, 1, "テスト案件", "0.1億ドル未満", 1, chosen.Select(option => option.Text).ToList());
            var president = RingiSpeech.President(RingiSpeech.Judgment.Return, request).Text;
            var reply = RingiSpeech.Reply(RingiSpeech.Judgment.Return, request).Text;
            var wanted = names.Contains("費用内訳") ? "内訳を見せてほしい" : names.Contains("検証方法") ? "確かめられるようにしてほしい" : "判断できない";
            if (!president.Contains(wanted)) failures.Add("社長の文「" + president + "」（理由 " + joined + "・想定 " + wanted + "）");
            if (!reply.Contains(joined + "を直して")) failures.Add("返事「" + reply + "」に理由「" + joined + "」が入らない");
        }
        return failures;
    }

    private static string ShortNameOfLabel(string label) => label.Replace("の追加", string.Empty).Replace("の明確化", string.Empty);

    // HqProposalView.DecisionOptions（private static）の名と字。口が無いときは空
    private static List<(string Label, string Text)> ChoiceOptions()
    {
        var result = new List<(string Label, string Text)>();
        var method = typeof(HqProposalView).GetMethod("DecisionOptions", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
        if (method == null) return result;
        foreach (var item in (System.Collections.IEnumerable)method.Invoke(null, null))
        {
            var label = (string)item.GetType().GetField("Item1").GetValue(item);
            var text = (string)item.GetType().GetField("Item2").GetValue(item);
            result.Add((label, text));
        }
        return result;
    }

    private static string KindTitle(string title)
    {
        for (var market = 1; market <= 6; market++)
            title = title.Replace("第" + market + "市場の", string.Empty);
        return title;
    }

    private static List<Sample> BuildSamples(List<string> titles, string cost)
    {
        var result = new List<Sample>();
        foreach (var title in titles)
        foreach (RingiSpeech.Judgment judgment in Enum.GetValues(typeof(RingiSpeech.Judgment)))
        foreach (var reasons in ReasonSets())
        foreach (var returns in new[] { 0, 1, 2 })
        foreach (var recorded in new[] { false, true })
        for (var number = 1; number <= 10; number++)
        {
            var shownReasons = recorded ? reasons : Array.Empty<string>();
            var request = new RingiSpeech.Request(GameRun.MasterSeed, number, title, cost, returns, shownReasons);
            var once = RingiSpeech.AllLines(request, judgment).ToArray();
            var twice = RingiSpeech.AllLines(request, judgment).ToArray();
            for (var i = 0; i < once.Length; i++)
            {
                // 群は番号で型が変わるかを見る単位。開く文は差し戻しの無い稟議だけ（R8 は理由で字が変わり、混ぜると E4/E2 の片方だけの退行が隠れる）。返事は判断・題・理由ごと
                var group = i == 0 ? (returns == 0 ? "open|" + title : null) : i == 2 ? "reply|" + judgment + "|" + title + "|" + string.Join("・", shownReasons) : null;
                result.Add(new Sample(group, once[i]));
                if (once[i].Text != twice[i].Text || once[i].SourceTag != twice[i].SourceTag)
                    result.Add(new Sample(null, once[i], false));
            }
        }
        return result;
    }

    private static List<string> Verify(IEnumerable<Sample> source)
    {
        var samples = source.ToList();
        var errors = new List<string>();
        foreach (var sample in samples)
        {
            if (string.IsNullOrEmpty(sample.Line.Text) || sample.Line.Text.Contains("{")) errors.Add("穴");
            if (!LineLimit(sample.Line.Text)) errors.Add("行長");
            if (Forbidden(sample.Line.Text)) errors.Add("禁止語");
            if (string.IsNullOrEmpty(sample.Line.SourceTag)) errors.Add("タグ");
            if (!sample.Deterministic) errors.Add("決定性");
            if (sample.Line.Text.Contains("\n") && !BreaksAfterPunctuation(sample.Line.Text)) errors.Add("改行");
        }
        foreach (var group in samples.Where(x => !string.IsNullOrEmpty(x.Group)).Select(x => x.Group).Distinct())
            if (samples.Where(x => x.Group == group).Select(x => x.Line.Text).Distinct().Count() < 2) errors.Add("系列");
        return errors.Distinct().ToList();
    }

    private static bool LineLimit(string text) => text.Split('\n').Length <= 2 && text.Split('\n').All(line => line.Length <= 40);
    // 語（題・金額・定型句）の途中で割れていないことを、改行の直前が読点・句点かどうかで見る
    private static bool BreaksAfterPunctuation(string text)
    {
        var at = text.IndexOf('\n');
        return at > 0 && (text[at - 1] == '、' || text[at - 1] == '。');
    }
    private static List<Sample> Replace(List<Sample> source, int index, RingiSpeech.Line line)
    {
        var copy = source.Select(x => new Sample(x.Group, x.Line, x.Deterministic)).ToList();
        copy[index] = new Sample(copy[index].Group, line, copy[index].Deterministic);
        return copy;
    }
    private static List<Sample> CollapseGroups(List<Sample> source, Func<string, bool> target)
    {
        var copy = source.Select(x => new Sample(x.Group, x.Line, x.Deterministic)).ToList();
        foreach (var group in copy.Where(x => !string.IsNullOrEmpty(x.Group) && target(x.Group)).Select(x => x.Group).Distinct().ToArray())
        {
            var first = copy.First(x => x.Group == group).Line;
            for (var i = 0; i < copy.Count; i++) if (copy[i].Group == group) copy[i] = new Sample(group, first, copy[i].Deterministic);
        }
        return copy;
    }
    private static List<Sample> ReplyHeadsRemoved(List<Sample> source)
    {
        return source.Select(x => x.Group != null && x.Group.StartsWith("reply|", StringComparison.Ordinal)
            ? new Sample(x.Group, new RingiSpeech.Line(x.Line.Text.Replace("承りました。", "承知いたしました。").Replace("かしこまりました。", "承知いたしました。"), x.Line.SourceTag), x.Deterministic)
            : new Sample(x.Group, x.Line, x.Deterministic)).ToList();
    }
    private static List<Sample> ReplaceDeterminism(List<Sample> source, int index)
    {
        var copy = source.Select(x => new Sample(x.Group, x.Line, x.Deterministic)).ToList();
        copy[index] = new Sample(copy[index].Group, copy[index].Line, false);
        return copy;
    }
    private static IEnumerable<string[]> ReasonSets()
    {
        yield return new[] { "費用内訳" }; yield return new[] { "実施内容" }; yield return new[] { "検証方法" };
        yield return new[] { "費用内訳", "実施内容" }; yield return new[] { "費用内訳", "検証方法" }; yield return new[] { "実施内容", "検証方法" }; yield return new[] { "費用内訳", "実施内容", "検証方法" };
    }
    private static bool Forbidden(string value) => value.Contains("了解") || value.Contains("取り急ぎ") || value.Contains("させていただ") || value.Contains("致し");
}

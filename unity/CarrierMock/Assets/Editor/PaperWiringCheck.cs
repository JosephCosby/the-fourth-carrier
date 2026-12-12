using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using UnityEngine;

// 新聞の結線（Fable code-cycle #1・#4）を値で検査する。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod PaperWiringCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/tutorial-test/paper-wiring.txt
public static class PaperWiringCheck
{
    private const BindingFlags Any = BindingFlags.NonPublic | BindingFlags.Public | BindingFlags.Static;

    public static void Run()
    {
        var lines = new List<string>();
        var type = typeof(NewspaperView);
        var kindType = type.GetNestedType("ArticleKind", BindingFlags.NonPublic);
        var storyType = type.GetNestedType("ArticleStory", BindingFlags.NonPublic);
        var expenseType = type.GetNestedType("Expense", BindingFlags.NonPublic);
        var buildStory = type.GetMethod("BuildStory", Any, null, new[] { kindType, typeof(int) }, null);
        var buildExpenses = type.GetMethod("BuildExpenses", Any);
        var labels = type.GetMethod("ExpenseLabels", Any);
        var addResult = typeof(GameRun).GetMethod("AddResult", Any);
        var afterDecision = Enum.ToObject(kindType, 1);

        var storyOk = 0;
        var storyTried = 0;
        var labelOk = 0;
        var labelTried = 0;
        foreach (var seed in new long[] { 950301L, 424242L, 1L })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            GameRun.CloseQuarter();
            // 取締役会待ちを可決した稟議の行（番号が前期のもので、行の位置と合わない）を 1 行足す
            var rows = GameRun.ProposalResults;
            if (rows.Count < 2) continue;
            addResult.Invoke(null, new object[] { new GameRun.ProposalResult(1, "007", -1, 1, "承認", "実行された", 1f, 1f, false, "別の稟議の題", "検査") });
            var outcomes = HqProposalView.ProposalOutcomes;

            for (var i = 1; i < rows.Count; i++)
            {
                if (rows[i].Title == rows[0].Title) continue;
                storyTried++;
                if (buildStory != null && StoryText(buildStory.Invoke(null, new[] { afterDecision, (object)i }), storyType).Contains(rows[i].Title)) storyOk++;
            }

            var expenses = (Array)buildExpenses.Invoke(null, null);
            for (var i = 0; i < expenses.Length; i++)
            {
                labelTried++;
                var got = ((string, string))labels.Invoke(null, new[] { expenses.GetValue(i), (object)(i + 1) });
                if (got.Item1 == outcomes[i].Number && got.Item2 == rows[i].Title) labelOk++;
            }
        }

        lines.Add((storyTried > 0 && storyOk == storyTried ? "OK " : "NG ") + "(1) 新聞 1 面の 2 枚目以降の札の記事は、押した稟議の題で組まれる（" + storyTried + " 件中 " + storyOk + " 件）");
        lines.Add((labelTried > 0 && labelOk == labelTried ? "OK " : "NG ") + "(4) 支出の行の番号は outcome.Number・名は稟議の題（可決した前期の行を含めて " + labelTried + " 件中 " + labelOk + " 件）");
        // (5) 見えずに進む出来事の短信（NewsBriefs・20261122-22583943）: 稟議を決めずに 16 期進め、短信の種類と記事の組み立てを数える
        var briefsKind = Enum.ToObject(kindType, 4);
        var titles = new HashSet<string>();
        int briefPeriods = 0, briefStoryOk = 0;
        foreach (var seed in new long[] { 2L, 3L })
        {
            GameRun.ResetAll();
            GameRun.StartNew(seed);
            for (var period = 1; period <= 16; period++)
            {
                GameRun.CloseQuarter();
                if (GameRun.Phase != GameRun.PhaseKind.Closed) break;
                if (GameRun.LastBriefs.Count > 0)
                {
                    briefPeriods++;
                    foreach (var b in GameRun.LastBriefs) titles.Add(b.Title);
                    if (buildStory != null && StoryText(buildStory.Invoke(null, new[] { briefsKind, (object)0 }), storyType).Contains(GameRun.LastBriefs[0].Title)) briefStoryOk++;
                }
                if (!GameRun.CanAdvance) break;
                GameRun.OpenPendingPeriod();
                GameRun.Advance();
            }
        }
        lines.Add((briefPeriods > 0 && briefStoryOk == briefPeriods && titles.Contains("周波数オークションを告知") ? "OK " : "NG ") + "(5) 短信: 短信のある期 " + briefPeriods + " 期で一面の題が記事に載る " + briefStoryOk + " 期・題 " + string.Join("／", titles));
        // (6) 実行されなかった理由（k37・rationale.md「1 コード 1 文」）: Reason* の文は全部あり別々で、承認したのに実行されなかった行は新聞の「残った課題」の一言と承認の記事に理由が出る
        var reasonText = typeof(GameRun).GetMethod("ReasonText", Any);
        var texts = typeof(Carrier.Core.Governance.GovernanceFlow).GetFields(BindingFlags.Public | BindingFlags.Static)
            .Where(f => f.IsLiteral && f.Name.StartsWith("Reason", StringComparison.Ordinal) && (int)f.GetRawConstantValue() != Carrier.Core.Governance.GovernanceFlow.ReasonNone)
            .Select(f => (string)reasonText.Invoke(null, new object[] { (int)f.GetRawConstantValue() })).ToList();
        GameRun.ResetAll();
        GameRun.StartNew(1L);
        GameRun.CloseQuarter();
        var kept = (string)reasonText.Invoke(null, new object[] { Carrier.Core.Governance.GovernanceFlow.ReasonKeptCashForBid });
        addResult.Invoke(null, new object[] { new GameRun.ProposalResult(1, "008", -2, 1, "承認", "実行されなかった（" + kept + "）", 1f, 0f, false, "見送った設備", "検査") { ReasonNote = kept } });
        var last = HqProposalView.ProposalOutcomes[HqProposalView.ProposalOutcomes.Count - 1];
        var amount = (string)type.GetMethod("AmountSentence", Any).Invoke(null, new object[] { HqProposalView.ProposalOutcomes.Count - 1 });
        var reasonsOk = texts.All(t => t.Length > 0) && texts.Distinct().Count() == texts.Count;
        lines.Add((reasonsOk && last.NotExecuted && last.Note == "入札の資金を残し見送った" && amount.Contains(kept) && !amount.Contains("確保") ? "OK " : "NG ") + "(6) 実行されなかった理由: 文 " + texts.Count + " 種（空 " + texts.Count(t => t.Length == 0) + "・重なり " + (texts.Count - texts.Distinct().Count()) + "）・残った課題の一言「" + last.Note + "」・承認の記事「" + amount + "」");
        var passed = lines.Count(line => line.StartsWith("OK ", StringComparison.Ordinal));
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        var dir = Path.Combine(root, "scratch/dec097/tutorial-test");
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "paper-wiring.txt"), string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        GameRun.ResetAll();
    }

    private static string StoryText(object story, Type storyType)
    {
        var sb = new StringBuilder();
        sb.Append((string)storyType.GetField("Title").GetValue(story));
        foreach (var p in (string[])storyType.GetField("Paragraphs").GetValue(story)) sb.Append(p);
        return sb.ToString();
    }
}

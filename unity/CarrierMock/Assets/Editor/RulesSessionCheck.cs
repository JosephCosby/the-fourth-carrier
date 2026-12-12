using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using UnityEngine;

// 専決の割合の値・規程の改定の段（Core の発効待ち）・議題 02 の文を、画面を開かずに値で検査する。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod RulesSessionCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/limits/wp6a-check.txt（OK/NG の行・ExpectedItems 件）
public static class RulesSessionCheck
{
    private const string DefaultDir = "scratch/dec097/limits";
    private const string CheckName = "wp6a-check.txt";
    private const int ExpectedItems = 15;
    private const long Seed = 950301L;

    public static void Run()
    {
        var lines = new List<string>();
        lines.Add(Line("(a)", "新規ゲームの規程は Core の初期値（課長 20・部長 10・執行役員 20）で、下書きは現行と同じ", () =>
        {
            Fresh(false);
            var g = GameRun.ReadWorld.Governance;
            return Same(RulesSession.Current, 20, 10, 20) && RulesSession.Draft.Equals(RulesSession.Current)
                && Same(LimitValues.Initial(), g.DelegationChiefPct, g.DelegationDirectorPct, g.DelegationExecutivePct);
        }));
        lines.Add(Line("(b)1", "範囲外（−10・110）を拒否し、理由の文を返す・値は変えない", () =>
            Refused(OfficerRank.SectionChief, -10, "割合は0〜100%です。") && Refused(OfficerRank.ExecutiveOfficer, 110, "割合は0〜100%です。")));
        lines.Add(Line("(b)2", "5 刻みでない（部長 57）を拒否", () => Refused(OfficerRank.Director, 57, "割合は5%刻みにしてください。")));
        lines.Add(Line("(b)3", "役職の順の制約は無い（課長 100・部長 0・執行役員 50 を受け入れる・PL 裁定）", () =>
            LimitValues.TryCreate(100, 0, 50, out var v, out _) && Same(v, 100, 0, 50)));
        lines.Add(Line("(c)", "Draft を変えても Current（Core）は変わらない", () =>
        {
            Fresh(true);
            var g = GameRun.ReadWorld.Governance;
            return Same(RulesSession.Current, 20, 10, 20) && Same(RulesSession.Draft, 20, 10, 50) && g.DelegationExecutivePct == 20 && g.PendingExecutivePct == -1;
        }));
        lines.Add(Line("(d)", "提出した後の TrySetDraft は「取締役会へ提出済みです。」で拒否し、Submitted は変わらない・二重の Submit も同じ理由", () =>
        {
            Fresh(true);
            var first = RulesSession.Submit(out _);
            LimitValues.TryCreate(50, 100, 50, out var next, out _);
            var refused = !RulesSession.TrySetDraft(next, out var reason) && reason == "取締役会へ提出済みです。";
            var second = !RulesSession.Submit(out var again) && again == "取締役会へ提出済みです。";
            return first && refused && second && Same(RulesSession.Submitted.Value, 20, 10, 50);
        }));
        lines.Add(Line("(e)", "可決で Core に発効待ち（Pending*Pct）ができ、施行中（Delegation*Pct）と版は変わらない", () =>
        {
            Fresh(true);
            var g = GameRun.ReadWorld.Governance;
            var version = g.RuleVersion;
            var ok = RulesSession.Submit(out _) && RulesSession.Approve();
            return ok && g.PendingExecutivePct == 50 && g.DelegationExecutivePct == 20 && g.RuleVersion == version
                && RulesSession.PendingEffective.HasValue && Same(RulesSession.PendingEffective.Value, 20, 10, 50) && Same(RulesSession.Current, 20, 10, 20);
        }));
        lines.Add(Line("(f)", "次の期へ進むと Core の割合が可決の値になり版が 1 上がる・段は編集に戻り、もう一度の StartNextQuarter は何も変えない", () =>
        {
            Fresh(true);
            var version = GameRun.ReadWorld.Governance.RuleVersion;
            RulesSession.Submit(out _);
            RulesSession.Approve();
            if (!HqProposalView.TryClosePeriod() || !GameRun.CanAdvance) return false;
            GameRun.Advance();
            var g = GameRun.World.Governance;
            var switched = g.DelegationExecutivePct == 50 && g.PendingExecutivePct == -1 && g.RuleVersion == version + 1 && Same(RulesSession.Current, 20, 10, 50);
            var history = RulesSession.History.Count;
            return switched && !RulesSession.PendingEffective.HasValue && RulesSession.Draft.Equals(RulesSession.Current)
                && !RulesSession.StartNextQuarter() && RulesSession.History.Count == history && RulesSession.TrySetDraft(RulesSession.Current, out _);
        }));
        lines.Add(Line("(g)", "否決で段が編集に戻り、案の値は残り、Core に発効待ちを置かない", () =>
        {
            Fresh(true);
            var ok = RulesSession.Submit(out _) && RulesSession.Reject();
            return ok && !RulesSession.Submitted.HasValue && Same(RulesSession.Draft, 20, 10, 50) && GameRun.ReadWorld.Governance.PendingExecutivePct == -1
                && RulesSession.Submit(out _);
        }));
        lines.Add(Line("(h)", "採決の票は Core（BoardVote.TallyRuleRevision）と同じで、出席 5 人の賛否の和", () =>
        {
            Fresh(true);
            var mine = RulesSession.Tally().Value;
            var core = BoardVote.TallyRuleRevision(GameRun.ReadWorld);
            return mine.Yes == core.Yes && mine.No == core.No && mine.Passed == core.Passed && mine.Yes + mine.No == BoardVote.Attendees;
        }));
        lines.Add(Line("(i)", "議題 02 の行は変えた役職だけを PL 裁定の形で出す（設備単独の限度額は Core の CapexLimit を今期U換算）", () =>
        {
            Fresh(true);
            var rows = RulesPresentation.BuildBoardAgenda(RulesSession.Current, RulesSession.Draft);
            var dollars = ProposalDelegation.CapexLimit(GameRun.ReadWorld, OfficerRank.ExecutiveOfficer, 50).Raw / Money.CuPerDollar;
            var expected = "専決改定：執行役員 20% → 50%（設備単独 " + RulesPresentation.DollarText(dollars) + "まで）・翌四半期から施行";
            return rows.Length == 1 && rows[0] == expected && RulesPresentation.BuildBoardAgenda(RulesSession.Current, RulesSession.Current).Length == 0;
        }));
        lines.Add(Line("(j)", "0% にする行は「専決なし」・限度額の字は 1 万ドル未満と万ドルで書き分ける", () =>
        {
            Fresh(false);
            LimitValues.TryCreate(0, 10, ProposalDelegation.InitialExecutivePct, out var none, out _);
            var rows = RulesPresentation.BuildBoardAgenda(RulesSession.Current, none);
            return rows.Length == 1 && rows[0] == "専決改定：課長 20% → 0%（専決なし）・翌四半期から施行"
                && RulesPresentation.DollarText(9_999) == "1万ドル未満" && RulesPresentation.DollarText(4_200_000) == "420万ドル"
                && RulesPresentation.CapexLimitText(OfficerRank.Director, 0) == "専決なし";
        }));
        lines.Add(Line("(m)", "本物の順（期を閉じ、会議で次の期を起案した後に取締役会で可決し、期を進める）: 期首に Core の割合と版が変わり、机の判断待ち＝可決の後に数えた NextPeriodDecidableCount、机の承認は版の食い違いで断られない", () =>
        {
            Fresh(true);
            if (!HqProposalView.TryClosePeriod()) return false;
            GameRun.OpenPendingPeriod();
            var version = GameRun.PendingWorld.Governance.RuleVersion;
            if (!RulesSession.Submit(out _) || !RulesSession.Approve()) return false;
            var expected = ProposalBridge.NextPeriodDecidableCount();
            if (!GameRun.CanAdvance) return false;
            GameRun.Advance();
            var g = GameRun.World.Governance;
            var desk = g.Proposals.Count(p => GameRun.IsDecidable(p.Status));
            var approved = false;
            foreach (var row in ProposalBridge.Build())
            {
                if (approved) break;
                approved = ProposalBridge.Decide(row, HqProposalView.Decision.Approve, out var reason);
                if (!approved && reason != null && reason.Contains("版")) return false;
            }
            return g.DelegationExecutivePct == 50 && g.RuleVersion == version + 1 && desk == expected && approved;
        }));
        lines.Add(Line("(k)", "世界が無いとき（タイトル）は初期値で、可決できない", () =>
        {
            GameRun.ResetAll();
            var noWorld = GameRun.ReadWorld == null && Same(RulesSession.Current, 20, 10, 20) && !RulesSession.PendingEffective.HasValue;
            RulesSession.TrySetDraft(Revised(), out _);
            var submitted = RulesSession.Submit(out _);
            var refused = !RulesSession.Approve() && !RulesSession.Tally().HasValue;
            RulesSession.ResetForNewGame();
            return noWorld && submitted && refused;
        }));
        lines.Add(Line("(l)", "始め直すと段・案・記録が消える（Core の世界は新しい初期値）", () =>
        {
            Fresh(true);
            RulesSession.Submit(out _);
            RulesSession.Approve();
            GameRun.ResetAll();
            GameRun.StartNew(Seed);
            return !RulesSession.Submitted.HasValue && !RulesSession.PendingEffective.HasValue && RulesSession.History.Count == 0
                && RulesSession.Draft.Equals(RulesSession.Current) && Same(RulesSession.Current, 20, 10, 20);
        }));

        GameRun.ResetAll();
        if (lines.Count != ExpectedItems) throw new InvalidOperationException("検査の件数が " + lines.Count + "（" + ExpectedItems + " のはず）");
        var passed = lines.FindAll(line => line.StartsWith("OK ")).Count;
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");

        var dir = OutputDir();
        Directory.CreateDirectory(dir);
        var checkPath = Path.Combine(dir, CheckName);
        File.WriteAllText(checkPath, string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("RulesSessionCheck: " + passed + " / " + ExpectedItems + " OK を書いた: " + checkPath);
    }

    // 検査で使う改定案（執行役員だけ 0 → 50%・課長と部長は初期値）
    public static LimitValues Revised()
    {
        if (!LimitValues.TryCreate(20, 10, 50, out var v, out var reason)) throw new InvalidOperationException(reason);
        return v;
    }

    // 新しいゲームを始め、規程の段を空にする。revised なら下書きを改定案にする
    private static void Fresh(bool revised)
    {
        GameRun.ResetAll();
        GameRun.StartNew(Seed);
        if (revised && !RulesSession.TrySetDraft(Revised(), out var reason)) throw new InvalidOperationException("下書きを改定案にできない: " + reason);
    }

    private static bool Refused(OfficerRank rank, int pct, string expectedReason)
    {
        var before = LimitValues.Initial();
        return !before.TryWith(rank, pct, out var after, out var reason) && reason == expectedReason && before.Equals(after);
    }

    private static string Line(string item, string text, Func<bool> test)
    {
        try
        {
            return (test() ? "OK " : "NG ") + item + " " + text;
        }
        catch (Exception e)
        {
            return "NG " + item + " " + text + " 例外 " + e.GetType().Name + ": " + e.Message.Replace('\n', ' ');
        }
    }

    private static bool Same(LimitValues values, int chief, int director, int executive) =>
        values.ChiefPct == chief && values.DirectorPct == director && values.ExecutivePct == executive;

    private static string OutputDir()
    {
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        return Path.GetFullPath(Path.Combine(root, DefaultDir));
    }
}

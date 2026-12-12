using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Model;
using UnityEngine;

// 経営会議の議題 1 の方針が Core の ConfirmedPolicies へ書かれ、次の起案に効くかを値で検査する（タスク 20261110 の P0 #1・#4）。
// 回し方: Unity -batchmode -projectPath <unity/CarrierMock> -executeMethod MeetingWiringCheck.Run -quit -logFile <log>
// 出力: scratch/dec097/tutorial-test/meeting-wiring.txt
// 流れ: 期 1 を閉じる → 会議の確定（WritePolicies）→ 次の期へ（進む前の OpenPendingPeriod が札で起案し、札を消す）→ 期 2 を閉じる。方針なしで同じシードを回した世界と、期 2・期 3 の稟議の並びを比べる。
public static class MeetingWiringCheck
{
    private static readonly long[] Seeds = { 950301L, 424242L, 1L, 2L, 3L };
    // 利益率・シェア・通信品質・コスト削減・育成・顧客不満
    private static readonly string[] Nation = { "全国", "全国", "全国", "全国", "全国", "全国" };

    private sealed class Run1
    {
        public List<PolicyCard> Written;
        public List<PolicyCard> AfterAdvance;
        public List<PolicyCard> AfterNextClose;
        public string PeriodTwo;
        public string DraftScores;
        public string PeriodThree;
        public string KindsThree;
        public int RewrittenCount = -1;
    }

    public static void Run()
    {
        var lines = new List<string>();
        var counts = new[] { 0, 3, 3, 0, 0, 0 };
        var weak = new[] { 0, 2, 2, 0, 0, 0 };
        var unwired = new[] { 0, 0, 0, 3, 0, 0 };
        var people = new[] { 0, 0, 0, 0, 3, 0 };
        var scoped = new[] { "全国", "全国", "ベレ州", "全国", "全国", "全国" };
        var differ = 0;
        var same2 = 0;
        var cleared = 0;
        var weakSame = 0;
        var unwiredSame = 0;
        foreach (var seed in Seeds)
        {
            var baseline = Play(seed, null, null);
            var played = Play(seed, counts, Nation);
            var weakRun = Play(seed, weak, Nation);
            var unwiredRun = Play(seed, unwired, Nation);
            if (played.PeriodTwo == baseline.PeriodTwo) same2++;
            if (played.PeriodThree != baseline.PeriodThree) differ++;
            if (weakRun.DraftScores == baseline.DraftScores) weakSame++;
            if (unwiredRun.PeriodThree == baseline.PeriodThree) unwiredSame++;
            if (played.AfterNextClose != null && played.AfterNextClose.Count == 0) cleared++;
        }

        var scopedRun = Play(Seeds[0], counts, scoped);
        var n = Seeds.Length;
        var cardsOk = 0;
        foreach (var seed in Seeds)
        {
            var r = Play(seed, counts, Nation);
            if (r.Written != null && r.Written.Count == 5 && r.AfterAdvance != null && r.AfterAdvance.Count == 0 && r.Written.All(c => c.Strength == 3 && c.RegionId == -1)) cardsOk++;
        }
        lines.Add(Line("(1)", "会議を確定すると、シェア（3 型）と通信品質（2 型）の重み 3 が ConfirmedPolicies に 5 枚（強さ 3・全国）入り、次の期の起案（GameRun.OpenPendingPeriod）に使われて消える（シード" + n + " 本中 " + cardsOk + " 本）", cardsOk == n));
        lines.Add(Line("(2)", "方針の無い世界と比べて、期 2 の稟議（確定の前に作られた分）は変わらない（シード " + n + " 本中 " + same2 + " 本）", same2 == n));
        lines.Add(Line("(3)", "方針（強さ 3）を書くと期 3 の稟議の並び・点数が変わる（シード " + n + " 本中 " + differ + " 本・1 本以上で合格）", differ >= 1));
        lines.Add(Line("(4)", "強さ 2 の重みでも次の起案の候補の起案得点が変わる（採られる顔ぶれは強さ 3 ほど動かない・シード " + n + " 本中 " + (n - weakSame) + " 本で変化・1 本以上で合格）", weakSame < n));
        lines.Add(Line("(5)", "対応する型が Core に無い方針（コスト削減）は札を書かず、期 3 の稟議も変えない（シード " + n + " 本中 " + unwiredSame + " 本で同じ）", unwiredSame == n));
        var peopleRun = Play(Seeds[0], people, Nation);
        lines.Add(Line("(5b)", "育成（人）は採用・研修・職場の更新・昇進・課長の中途採用の 5 型に強さ 3 の札を書く（policy.md の対応表の 12〜14）", peopleRun.Written != null && peopleRun.Written.Count == 5 && peopleRun.Written.All(c => c.Strength == 3 && c.RegionId == -1)));
        lines.Add(Line("(6)", "『ベレ州』の指定は Core の市場に対応が無いので札にしない（通信品質を外すと 3 枚）", scopedRun.Written != null && scopedRun.Written.Count == 3));
        lines.Add(Line("(7)", "次の起案に使った後は札が消え、その次の期へ持ち越さない（シード " + n + " 本中 " + cleared + " 本）", cleared == n));
        var kindsSame = 0;
        var rewriteOk = 0;
        foreach (var seed in Seeds)
        {
            var baseline = Play(seed, null, null);
            var played = Play(seed, counts, Nation);
            // 方針は部署の候補の順を変えるので種類は入れ替わってよく（policy.md:83・ringi-spec §2.4）、件数（部署の起案点で決まる）だけを比べる
            if (Count(played.KindsThree) == Count(baseline.KindsThree)) kindsSame++;
            if (played.RewrittenCount == 1) rewriteOk++;
        }

        lines.Add(Line("(8)", "同じ閉じた期に会議を 2 回確定しても、札は後の確定の分だけ（5 枚の後に顧客不満 3 個を書くと 1 枚・シード " + n + " 本中 " + rewriteOk + " 本）", rewriteOk == n));
        lines.Add(Line("(9)", "方針で期 3 の稟議の件数は変わらない（変わるのは順・歪み・予測・点数。シード " + n + " 本中 " + kindsSame + " 本で同じ）", kindsSame == n));
        lines.Add(Line("(10)", "「前回と同じにする」は直前の期の確定の重みを返し、2 期前・別の対局では返さない（203）", RepeatLastWorks()));
        var passed = lines.Count(line => line.StartsWith("OK ", StringComparison.Ordinal));
        lines.Add("合計 " + lines.Count + " 件中 " + passed + " 件 OK");
        var root = Path.GetFullPath(Path.Combine(Application.dataPath, "..", "..", ".."));
        var dir = Path.GetFullPath(Path.Combine(root, "scratch/dec097/tutorial-test"));
        Directory.CreateDirectory(dir);
        File.WriteAllText(Path.Combine(dir, "meeting-wiring.txt"), string.Join("\n", lines) + "\n", new UTF8Encoding(false));
        Debug.Log("MeetingWiringCheck: " + passed + " / " + lines.Count + " (合計行を含む)");
    }

    private static int Count(string kinds) => string.IsNullOrEmpty(kinds) ? 0 : kinds.Split(',').Length;

    private static bool RepeatLastWorks()
    {
        var type = typeof(MeetingController);
        var flags = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
        var remember = type.GetMethod("RememberCounts", flags);
        var last = type.GetMethod("LastConfirmedCounts", flags);
        var counts = new[] { 1, 2, 3, 0, 0, 0 };
        GameRun.StartNew(Seeds[0]);
        GameRun.CloseQuarter();
        remember.Invoke(null, new object[] { counts });
        var sameClosed = last.Invoke(null, null) == null;
        if (!GameRun.CanAdvance) return false;
        GameRun.Advance();
        GameRun.CloseQuarter();
        var next = (int[])last.Invoke(null, null);
        var nextOk = next != null && next.SequenceEqual(counts);
        if (!GameRun.CanAdvance) return false;
        GameRun.Advance();
        GameRun.CloseQuarter();
        var twoAgo = last.Invoke(null, null) == null;
        GameRun.StartNew(Seeds[1]);
        GameRun.CloseQuarter();
        var otherGame = last.Invoke(null, null) == null;
        return sameClosed && nextOk && twoAgo && otherGame;
    }

    private static Run1 Play(long seed, int[] counts, string[] scopes)
    {
        GameRun.StartNew(seed);
        var r = new Run1();
        GameRun.CloseQuarter();
        if (counts != null) MeetingController.WritePolicies(counts, scopes);
        r.Written = GameRun.PendingWorld.Governance.Meeting.ConfirmedPolicies.ToList();
        r.PeriodTwo = Fingerprint(GameRun.PendingWorld);
        // 札を書いた閉じた期の世界で、次の起案の全候補（採る前）の起案得点を読む。札は型の合う候補に 0.6×5×強さ・偏り・歪みの率で効く（ringi-spec §2.4・policy.md の F）
        r.DraftScores = string.Join(",", Carrier.Core.Governance.ProposalGenerator.Drafts(GameRun.PendingWorld, Carrier.Core.Governance.ProposalEstimator.Default).Select(d => (int)d.Proposal.Kind + ":" + d.Score));
        if (counts != null)
        {
            MeetingController.WritePolicies(new[] { 0, 0, 0, 0, 0, 3 }, Nation);
            r.RewrittenCount = GameRun.PendingWorld.Governance.Meeting.ConfirmedPolicies.Count;
            MeetingController.WritePolicies(counts, scopes);
        }
        if (!GameRun.CanAdvance) return r;
        GameRun.Advance();
        r.AfterAdvance = GameRun.World.Governance.Meeting.ConfirmedPolicies.ToList();
        GameRun.CloseQuarter();
        r.PeriodThree = Fingerprint(GameRun.PendingWorld);
        r.KindsThree = string.Join(",", GameRun.PendingWorld.Governance.Proposals.Select(p => (int)p.Kind).OrderBy(k => k));
        r.AfterNextClose = GameRun.PendingWorld.Governance.Meeting.ConfirmedPolicies.ToList();
        return r;
    }

    private static string Fingerprint(WorldState world)
    {
        var sb = new StringBuilder();
        foreach (var p in world.Governance.Proposals)
            sb.Append(p.Id).Append('|').Append((int)p.Kind).Append('|').Append(p.RegionId).Append('|').Append(p.SubjectiveCompanyScore).Append('|')
              .Append(p.Forecast.ShareDeltaBp).Append('|').Append(p.Forecast.ProfitMarginDeltaBp).Append('|').Append(p.Forecast.Width).Append('|').Append(p.Actions.Count).Append(';');
        return sb.ToString();
    }

    private static string Line(string id, string text, bool ok) => (ok ? "OK " : "NG ") + id + " " + text;
}

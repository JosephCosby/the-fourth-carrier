using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 却下の抑止（e6c35f3a k1）の前後を比べる測り。PROBE_OUT を指定したときだけ書く（通常の試験では何もしない）
    public sealed class RejectionSuppressionProbe
    {
        [Fact]
        [Trait("Category", "Probe")]
        public void Measure()
        {
            string? path = Environment.GetEnvironmentVariable("PROBE_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var sb = new StringBuilder();
            sb.AppendLine("policy\tseed\tdesk_by_period\tempty_run\tmotion_periods\tdismissed_at\tmin_cash\tlisted\tapproved_by_period\tapproved_decisions");
            foreach (string policy in new[] { "reject", "reject-none", "reject-2", "alternate", "alternate-none", "alternate-2", "alternate-pres", "approve" })
            {
                for (int seed = 1; seed <= 8; seed++)
                {
                    WorldState s = GovernanceScenario.Start(seed);
                    var desk = new List<int>();
                    int run = 0, maxRun = 0, motions = 0, dismissed = 0;
                    long minCash = long.MaxValue;
                    var approvedBy = new List<int>();
                    var presRejected = new HashSet<int>();
                    for (int period = 1; period <= 16; period++)
                    {
                        List<ProposalState> open = GovernanceScenario.Open(s);
                        desk.Add(open.Count);
                        run = open.Count == 0 ? run + 1 : 0; maxRun = Math.Max(maxRun, run);
                        int i = 0;
                        foreach (ProposalState p in open)
                        {
                            ProposalDecisionKind k = policy.StartsWith("reject") ? ProposalDecisionKind.Rejected : policy == "approve" ? ProposalDecisionKind.Approved : (i % 2 == 1 ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected);
                            GovernanceScenario.Decide(s, p, k); i++;
                            if (k == ProposalDecisionKind.Rejected) presRejected.Add(p.SeriesId);
                        }
                        // 取締役会の議案（総資産の 1% を超える設備投資など・3478798a）は、却下の方針でなければ取締役会で可決する（可決しないと設備投資が実行されず、
                        // 全部承認でも会社が縮んで解職が 8 回中 8 回に見えた・タスク 20261126-2bfa2d83）
                        if (!policy.StartsWith("reject"))
                            foreach (int board in s.Governance.DecisionStates.Where(x => x.Kind == ProposalDecisionKind.WaitingBoard).Select(x => x.ProposalId).Distinct().ToList())
                                GovernanceFlow.ResolveBoard(s, board, true);
                        approvedBy.Add(s.Governance.DecisionStates.Count(x => x.Kind == ProposalDecisionKind.Approved && x.DecidedTick.Value == s.Tick.Value));
                        s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
                        // 比べる版: 社長の却下だけ（-pres・専決の却下が書いた抑止を消す）・抑止なし（-none）・2 期だけ（-2）
                        if (policy == "alternate-pres") s.Governance.RejectionSuppressions.RemoveAll(x => !presRejected.Contains(x.SeriesId));
                        if (policy.EndsWith("-none")) s.Governance.RejectionSuppressions.Clear();
                        if (policy.EndsWith("-2")) { int t = s.Tick.Value; s.Governance.RejectionSuppressions.RemoveAll(x => x.RejectedQuarter.Value + 2 < t); }
                        GovernanceFlow.OpenPeriod(s);
                        if (policy == "alternate-pres") s.Governance.RejectionSuppressions.RemoveAll(x => !presRejected.Contains(x.SeriesId));
                        minCash = Math.Min(minCash, s.Cash[0].Raw);
                        // 解職の議案は採決する（否決なら続け、可決なら遊びが終わる）。票を読むだけだと議案が残って次の期が止まり、否決の後を測れていなかった（2bfa2d83 の review.md P1-1）
                        if (s.FiscalPlan.MotionPending)
                        {
                            motions++;
                            if (DismissalVote.Resolve(s).Passed) { dismissed = period; break; }
                        }
                    }
                    sb.AppendLine(policy + "\t" + seed + "\t" + string.Join(",", desk) + "\t" + maxRun + "\t" + motions + "\t" + dismissed + "\t" + minCash + "\t" + (s.ListedSince != null) + "\t" + string.Join(",", approvedBy) + "\t" + s.Governance.DecisionStates.Count(x => x.Kind == ProposalDecisionKind.Approved));
                }
            }
            File.WriteAllText(path, sb.ToString());
        }
    }
}

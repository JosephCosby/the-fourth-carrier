using System;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 年度計画の柱ごとの達成度と判定を、全部承認する方針で 8 シード・16 期測る（2bfa2d83）。PROBE_OUT を指定したときだけ書く
    public sealed class PlanMissProbe
    {
        [Fact]
        [Trait("Category", "Probe")]
        public void Measure()
        {
            string? path = Environment.GetEnvironmentVariable("PROBE_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var sb = new StringBuilder();
            sb.AppendLine("seed\tperiod\tpillar\tB\tT\tX\tach\tverdict_after\tstage\tdismissed");
            for (int seed = 1; seed <= 8; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                int dismissed = 0;
                for (int period = 1; period <= 16; period++)
                {
                    foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
                    // 取締役会の議案（総資産の 1% を超える設備投資など）も可決する（遊ぶ人が取締役会で承認するのと同じ）
                    foreach (var d in s.Governance.DecisionStates.Where(x => x.Kind == ProposalDecisionKind.WaitingBoard).Select(x => x.ProposalId).Distinct().ToList()) GovernanceFlow.ResolveBoard(s, d, true);
                    FiscalPlanView before = FiscalPlanView.Read(s);
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
                    GovernanceFlow.OpenPeriod(s);
                    // 解職の議案は採決する（否決なら続け、可決なら遊びが終わる）。票を読むだけだと議案が残って次の期が止まった（review.md P1-1）
                    if (s.FiscalPlan.MotionPending && DismissalVote.Resolve(s).Passed) dismissed = period;
                    FiscalPlanView after = FiscalPlanView.Read(s);
                    if (period % 4 != 0 && dismissed == 0) continue;
                    for (int i = 0; i < before.PillarCount; i++)
                    {
                        FiscalPillarView v = before.Pillars[i];
                        sb.AppendLine(seed + "\t" + period + "\t" + v.Id + "\t" + v.B + "\t" + v.T + "\t" + v.X + "\t" + v.Achievement.Raw * 100 / Fx.OneRaw + "\t" + after.LastVerdict + "\t" + after.Stage + "\t" + dismissed);
                    }
                    if (dismissed != 0) break;
                }
            }
            File.WriteAllText(path, sb.ToString());
        }
    }
}

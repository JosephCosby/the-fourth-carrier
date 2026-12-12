using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 年次表彰の閾値を決める測り（goal-system §2.1・§7.5「Core の分布を測ってから確定」）。PROBE_OUT を指定したときだけ書く。
    // 年度末ごとに全社の測定値（1 行 1 社）と、今の閾値での判定を TSV に出す。閾値は後から表で当て直す。
    public sealed class AwardDistributionProbe
    {
        [Fact]
        [Trait("Category", "Probe")]
        public void Measure()
        {
            string? path = Environment.GetEnvironmentVariable("PROBE_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var sb = new StringBuilder();
            var dismissals = new StringBuilder();
            sb.AppendLine("policy\tseed\tyear\tcompany\tsubs\trevenue_growth_bp\tgrowth_years\tquality\tchurn\tmorale\toverwork_x100\tturnover_bp\tprev_turnover_bp\tmin_training\twon");
            foreach (string policy in new[] { "approve", "alternate" })
            {
                for (int seed = 1; seed <= 8; seed++)
                {
                    WorldState s = GovernanceScenario.Start(seed);
                    for (int period = 1; period <= 16; period++)
                    {
                        int i = 0;
                        foreach (ProposalState p in GovernanceScenario.Open(s))
                        {
                            ProposalDecisionKind k = policy == "approve" || i % 2 == 1 ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected;
                            GovernanceScenario.Decide(s, p, k); i++;
                        }
                        // 解職の議案が出ていたら採決し、否決なら続ける（可決で終わる）。可決の数と期を解職率として出す
                        if (s.FiscalPlan.MotionPending)
                        {
                            DismissalResult vote = GovernanceFlow.ResolveDismissal(s);
                            if (vote.Passed) { dismissals.AppendLine(policy + "\t" + seed + "\t" + period); break; }
                        }
                        if (GovernanceFlow.IsQuarterBlocked(s)) break;
                        AwardState? before = s.Award?.Clone();
                        int head = (int)Awards.Headcount(s.Governance);
                        WorldState next = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
                        if (next.FiscalPlan.LastClosedPlanQuarter == 3)
                        {
                            // 部署の人数は回した後の頭数で測るので、回す前の頭数を渡す（Step と同じ）
                            AwardMeasure m = Awards.MeasureAfter(next, before, head);
                            int year = next.FiscalPlan.LastClosedPlanYearIndex;
                            var won = new int[Dim.Companies];
                            foreach (AwardRecord r in next.Award!.Records)
                                if (r.YearIndex == year)
                                    for (int c = 0; c < Dim.Companies; c++) if ((r.WinnersMask & (1 << c)) != 0) won[c] |= 1 << r.AwardId;
                            for (int c = 0; c < Dim.Companies; c++)
                            {
                                AwardCompanyMeasure x = m.Companies[c];
                                if (!x.Measured) continue;
                                AwardPlayerMeasure pm = m.Player;
                                bool me = c == 0;
                                sb.AppendLine(string.Join("\t", new object[]
                                {
                                    policy, seed, year, c, x.Subs, x.RevenueGrowthBp, x.GrowthYears, F(x.QualityRaw), F(x.ChurnRaw),
                                    me ? pm.MoraleAvg : "", me ? pm.OverworkAvgX100 : "", me ? pm.TurnoverBp : "", me ? pm.PrevTurnoverBp : "", me ? pm.MinTraining : "",
                                    won[c],
                                }));
                            }
                        }
                        s = next;
                        GovernanceFlow.OpenPeriod(s);
                    }
                }
            }
            File.WriteAllText(path, sb.ToString());
            File.WriteAllText(path + ".dismissed.tsv", "policy\tseed\tperiod\n" + dismissals);
        }

        private static string F(long raw) => (raw / (double)Fx.OneRaw).ToString("0.####", System.Globalization.CultureInfo.InvariantCulture);
    }
}

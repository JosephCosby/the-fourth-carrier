using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Economy;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 裏の手（タスク 20261125-31b37642）を入れる前の土台の測り: 解職の経路・懸念の立つ期・免許の違反・上場。PROBE_OUT を指定したときだけ書く
    public sealed class MisconductBaselineProbe
    {
        [Fact]
        [Trait("Category", "Probe")]
        public void Measure()
        {
            string? path = Environment.GetEnvironmentVariable("PROBE_OUT");
            if (string.IsNullOrEmpty(path)) return;
            var sb = new StringBuilder();
            sb.AppendLine("policy\tseed\tend\tend_period\tmotion_reason\tconcern_periods\tfirst_concern\tstage_by_period\tviolations\tmin_cash_ratio_pct");
            foreach (string policy in new[] { "approve", "alternate", "smart", "none" })
            {
                for (int seed = 1; seed <= 12; seed++)
                {
                    WorldState s = EstablishedStart.CreateFromSeed(seed);
                    ShortTerm.PrepareShowcase(s);
                    for (int t = 0; t < 4; t++) s = Tick.Run(s, GovernanceScenario.NoCommands).Next;
                    GovernanceFlow.OpenPeriod(s);
                    string end = "term", reason = "-";
                    int endPeriod = 40, concern = 0, firstConcern = 0;
                    var stages = new List<int>();
                    long minRatio = long.MaxValue;
                    for (int period = 1; period <= 40; period++)
                    {
                        int i = 0;
                        foreach (ProposalState p in GovernanceScenario.Open(s))
                        {
                            bool ipo = p.Kind == ProposalKind.CapitalRaise;
                            bool ok = policy switch
                            {
                                "approve" => true,
                                "alternate" => i % 2 == 1,
                                "smart" => ipo || p.Forecast.ProfitMarginDeltaBp > 0,
                                _ => false,
                            };
                            i++;
                            if (policy == "none") continue;
                            GovernanceScenario.Decide(s, p, ok ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected);
                        }
                        s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false).Next;
                        GovernanceFlow.OpenPeriod(s);
                        FiscalPlanState f = s.FiscalPlan;
                        stages.Add(f.DismissalStage);
                        if (f.DismissalStage >= 1) { concern++; if (firstConcern == 0) firstConcern = period; }
                        long cost = Sr.Read(s, Sr.C6_OperatingExpense, 1);
                        if (cost > 0) minRatio = Math.Min(minRatio, s.Cash[0].Raw * 100 / cost);
                        if (s.ListedSince != null) { end = "listed"; endPeriod = period; break; }
                        if (f.MotionPending)
                        {
                            DismissalResult r = DismissalVote.Resolve(s);
                            if (s.FiscalPlan.Dismissed) { end = "dismissed"; endPeriod = period; reason = f.LastMotionReason.ToString(); break; }
                        }
                    }
                    int violations = 0;
                    foreach (Carrier.Core.Model.License lic in s.Licenses) if (lic.Holder == s.CompaniesArr[0].Id) violations += lic.Violations;
                    sb.AppendLine(policy + "\t" + seed + "\t" + end + "\t" + endPeriod + "\t" + reason + "\t" + concern + "\t" + firstConcern + "\t" + string.Join(",", stages) + "\t" + violations + "\t" + (minRatio == long.MaxValue ? -1 : minRatio));
                }
            }
            File.WriteAllText(path, sb.ToString());
        }
    }
}

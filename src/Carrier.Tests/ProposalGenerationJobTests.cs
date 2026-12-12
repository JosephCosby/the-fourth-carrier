using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 期首の起案を小刻みに進める仕事（ProposalGenerationJob・PL 裁定 answer-v2 の D）は、一括の Generate と同じ稟議を作り、最後の 1 歩まで世界を変えない
    public class ProposalGenerationJobTests
    {
        [Fact]
        public void Job_MakesTheSameProposalsAsOneShotGenerate_AndChangesNothingUntilTheLastStep()
        {
            int compared = 0, maxSteps = 0;
            for (int seed = 1; seed <= 3; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                for (int q = 0; q < 4; q++)
                {
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, openPeriod: false).Next;
                    WorldState a = s.Clone(), b = s.Clone();
                    ProposalGenerator.Generate(a, ProposalEstimator.Default);

                    var job = new ProposalGenerationJob(b, ProposalEstimator.Default);
                    int before = b.Governance.Proposals.Count, steps = 0;
                    while (!job.Step())
                    {
                        steps++;
                        Assert.Equal(before, b.Governance.Proposals.Count);
                        Assert.Equal(s.Governance.GeneratedThroughTick, b.Governance.GeneratedThroughTick);
                    }

                    maxSteps = System.Math.Max(maxSteps, steps);
                    Assert.Equal(a.Governance.Proposals.Count, b.Governance.Proposals.Count);
                    for (int i = 0; i < a.Governance.Proposals.Count; i++)
                    {
                        ProposalState x = a.Governance.Proposals[i], y = b.Governance.Proposals[i];
                        Assert.Equal(x.Id, y.Id);
                        Assert.Equal(x.SeriesId, y.SeriesId);
                        Assert.Equal(x.Kind, y.Kind);
                        Assert.Equal(x.RegionId, y.RegionId);
                        Assert.Equal(x.SegmentId, y.SegmentId);
                        Assert.Equal(x.DrafterOfficerId, y.DrafterOfficerId);
                        Assert.Equal(x.Forecast, y.Forecast);
                        Assert.Equal(x.Actions.Count, y.Actions.Count);
                        for (int k = 0; k < x.Actions.Count; k++) Assert.Equal(x.Actions[k], y.Actions[k]);
                        compared++;
                    }

                    Assert.Equal(a.Governance.NextProposalSeriesId, b.Governance.NextProposalSeriesId);
                    Assert.Equal(a.Governance.GeneratedThroughTick, b.Governance.GeneratedThroughTick);
                    s = b;
                    GovernanceScenario.DecideAlternately(s);
                }
            }

            Assert.True(compared > 0);
            // 予測の 1 歩は Tick.Run 1 回まで。一括のときの全予測（候補×4 期）が多数の歩に分かれる
            Assert.True(maxSteps > 20, "steps " + maxSteps);
        }
    }
}

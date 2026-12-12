using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Ledger;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    // 稟議の地域（題に出る RegionId）と束の設備・料金の地域が食い違わない（束の先頭の地域が作れず 1 地域だけ残った稟議で食い違った・版 18 の通しプレイ B）。差し戻しの札も混ぜる
    public class ProposalRegionConsistencyTests
    {
        private readonly ITestOutputHelper _out;
        public ProposalRegionConsistencyTests(ITestOutputHelper o) { _out = o; }

        [Fact]
        public void TitleRegion_MatchesBundleRegions_WithReturnsAndCards()
        {
            var bad = new List<string>();
            int seen = 0;
            for (int seed = 1; seed <= 12; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                for (int period = 1; period <= 16; period++)
                {
                    foreach (ProposalState p in s.Governance.Proposals)
                    {
                        if (p.RegionId < 0 || ProposalGenerator.BundleRegions(p).Count > 1) continue;
                        seen++;
                        foreach (var a in p.Actions)
                            if ((a.CommandId == 1 || a.CommandId == 3) && a.Target0 != p.RegionId)
                            { bad.Add($"seed{seed} t{s.Tick.Value} id{p.Id} v{p.Version} kind{p.Kind} purpose{p.Purpose} region{p.RegionId} act{a.CommandId}->{a.Target0} orig{p.OriginalProposalId} ret{p.ReturnCardId}"); break; }
                    }
                    int i = 0;
                    var cards = (ReturnCardKind[])System.Enum.GetValues(typeof(ReturnCardKind));
                    foreach (ProposalState p in GovernanceScenario.Open(s))
                    {
                        int k = (i++ + seed) % 4;
                        if (k == 2)
                        {
                            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
                            ProposalDecisionService.DecideByPresident(s, new ProposalDecisionRequest
                            {
                                ProposalId = p.Id, ExpectedVersion = p.Version,
                                ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Returned,
                                ReturnCard = cards[(i + period) % cards.Length],
                            });
                        }
                        else GovernanceScenario.Decide(s, p, k == 1 ? ProposalDecisionKind.Rejected : ProposalDecisionKind.Approved);
                    }
                    foreach (ProposalState p in s.Governance.Proposals)
                    {
                        if (p.RegionId < 0 || ProposalGenerator.BundleRegions(p).Count > 1) continue;
                        foreach (var a in p.Actions)
                            if ((a.CommandId == 1 || a.CommandId == 3) && a.Target0 != p.RegionId)
                            { bad.Add($"after seed{seed} t{s.Tick.Value} id{p.Id} v{p.Version} kind{p.Kind} region{p.RegionId} act{a.CommandId}->{a.Target0} ret{p.ReturnCardId}"); break; }
                    }
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                }
            }
            _out.WriteLine("seen " + seen + " bad " + bad.Count);
            foreach (var b in bad.Distinct().Take(30)) _out.WriteLine(b);
            Assert.True(bad.Count == 0, "bad " + bad.Count + " " + string.Join(" | ", bad.Distinct().Take(8)));
        }
    }
}

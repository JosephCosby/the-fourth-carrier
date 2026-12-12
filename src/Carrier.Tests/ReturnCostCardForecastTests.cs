using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 差し戻しの札「費用」（束の各行を 8 割に）の第 2 版の見込みは、案の地域・客層で測り直す（20261208-a2443c5c の k7）
    public class ReturnCostCardForecastTests
    {
        [Fact]
        public void CostCard_OnAProposalOutsideRegionZero_LowersItsForecastEffect()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            ShortTerm.PrepareShowcase(s);
            for (int i = 0; i < 4; i++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            GovernanceFlow.OpenPeriod(s);
            // 付加価値（値上げと設備）で地域 0 以外の案。設備を 8 割にすると、真の見込みはシェアか品質が下がる
            ProposalState? found = s.Governance.Proposals.FirstOrDefault(x => x.Kind == ProposalKind.ValueUpgrade && x.RegionId != 0 && x.Actions.Count > 0);
            Assert.True(found != null, "seed 1 の期 1 に地域 0 以外の付加価値の案が無い（起案が変わった）");
            ProposalState p = found!;
            ProposalForecast before = p.Forecast;
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            p = s.Governance.Proposals.Find(x => x.Id == p.Id)!;
            var req = new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version,
                ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = ProposalDecisionKind.Returned, ReturnCard = ReturnCardKind.Cost,
            };
            Assert.Equal(DecisionOutcome.Ok, ProposalDecisionService.DecideByPresident(s, req));
            ProposalState next = s.Governance.Proposals.Last();
            Assert.Equal(p.Id, next.OriginalProposalId);
            Assert.Equal(p.Version + 1, next.Version);
            Assert.True(next.Forecast.FourQuarterSpend.Raw < before.FourQuarterSpend.Raw);
            Assert.True(next.Forecast.ShareDeltaBp < before.ShareDeltaBp || next.Forecast.QualityDelta < before.QualityDelta,
                $"share {before.ShareDeltaBp}->{next.Forecast.ShareDeltaBp} quality {before.QualityDelta}->{next.Forecast.QualityDelta}");
        }
    }
}

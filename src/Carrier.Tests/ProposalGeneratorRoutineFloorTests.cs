using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §2.2 定例の起案（起案の下限）: 期首に 1 件も起案されない期は、営業企画部がシェアの最も低い市場×客層の地域獲得を 1 件書く
    public class ProposalGeneratorRoutineFloorTests
    {
        private static WorldState NoCandidatesLeft(out int lowestMarket, out int lowestSegment)
        {
            WorldState s = EstablishedStart.CreateFromSeed(4);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, Array.Empty<ICommand>()).Next;
            // どの市場×客層もシェア 25% 以上（地域獲得の必要度 0）。1 か所だけ少し低くする
            lowestMarket = 1; lowestSegment = 2;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    s.SubN[WorldState.IdxCMS(0, m, g)] = s.N[m * Dim.Segments + g] * (m == lowestMarket && g == lowestSegment ? 26 : 30) / 100;
            GovernanceState gov = s.Governance;
            for (int i = 0; i < gov.Departments.Count; i++)
            {
                DepartmentState d = gov.Departments[i];
                if (d.Kind == DepartmentKind.SalesPlanning) { d.ProposalWorkPoints = 100000; d.ProposalWorkOverdraft = 0; }
                else d.ProposalWorkOverdraft = 1000000000;
                gov.Departments[i] = d;
            }
            // 残る候補はすべて同じ鍵の未決の稟議があるので重複で落ちる
            foreach (ScoredDraft draft in ProposalGenerator.Drafts(s, null))
                gov.Proposals.Add(new ProposalState
                {
                    Id = gov.NextProposalId++, SeriesId = gov.NextProposalSeriesId++, Version = 1, Status = ProposalStatus.Drafted,
                    Kind = draft.Proposal.Kind, LeadDepartmentId = draft.Proposal.LeadDepartmentId, RegionId = draft.Proposal.RegionId, SegmentId = draft.Proposal.SegmentId,
                    Actions = draft.Proposal.Actions,
                });
            return s;
        }

        [Fact]
        public void EmptyPeriod_DraftsOneRoutineAcquisition_AtTheLowestShare()
        {
            WorldState s = NoCandidatesLeft(out int market, out int segment);
            ProposalGenerator.Generate(s);
            var drafted = s.Governance.Proposals.FindAll(p => p.DraftedTick.Value == s.Tick.Value);
            ProposalState p = Assert.Single(drafted);
            Assert.Equal(ProposalKind.CoreRegionAcquisition, p.Kind);
            Assert.Equal(market, p.RegionId);
            Assert.Equal(segment, p.SegmentId);
            Assert.Equal(DepartmentKind.SalesPlanning, s.Governance.Departments.Find(d => d.Id == p.LeadDepartmentId).Kind);
        }

        [Fact]
        public void NoWorkInSalesPlanning_DraftsNothing()
        {
            WorldState s = NoCandidatesLeft(out _, out _);
            int i = s.Governance.Departments.FindIndex(d => d.Kind == DepartmentKind.SalesPlanning);
            DepartmentState d = s.Governance.Departments[i];
            d.ProposalWorkOverdraft = 1000000000;
            s.Governance.Departments[i] = d;
            ProposalGenerator.Generate(s);
            Assert.DoesNotContain(s.Governance.Proposals, p => p.DraftedTick.Value == s.Tick.Value);
        }
    }
}

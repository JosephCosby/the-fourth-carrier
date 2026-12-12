using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // ringi-spec §12.1（次期着任・着任期 50%・翌期 100%・研修中 80%）と §11.1 の会議に載せた声への部長の返事（97-ringi-design 309 行）
    public class OrganizationArrivalTests
    {
        private static ProposalState Executed(ProposalKind kind, OrganizationEffectKind effect, int department, int quantity) => new ProposalState
        {
            Kind = kind,
            Status = ProposalStatus.Executed,
            Actions = new List<ProposalAction> { new ProposalAction { OrganizationEffect = effect, OrganizationTargetId = department, Quantity = quantity } },
        };

        private static DepartmentState Network(WorldState s) => s.Governance.Departments.Find(d => d.Kind == DepartmentKind.Network);

        [Fact]
        public void Hire_ArrivesAtTheEndOfTheQuarter_WorksHalfTheNext_ThenFull()
        {
            WorldState s = GovernanceScenario.Start(1, open: false);
            DepartmentState d = Network(s);
            int hires = d.EmployeeCount / 2;
            OrganizationStep.ApplyExecuted(s.Governance, Executed(ProposalKind.Hire, OrganizationEffectKind.Hire, d.Id, hires));
            int before = d.EmployeeCount;
            OrganizationStep.Run(s);
            DepartmentState after = Network(s);
            Assert.InRange(after.EmployeeCount, before + hires - before / 10, before + hires);
            Assert.Equal(hires, OrganizationStep.StaffingOf(s.Governance, d.Id).NewHires);
            int halfLoad = OrganizationStep.LoadPercent(s, after);
            s.Governance.Staffing.Clear();
            int fullLoad = OrganizationStep.LoadPercent(s, after);
            Assert.True(halfLoad > fullLoad, $"着任の期の新人は半分の作業: {halfLoad} > {fullLoad}");
            s.Governance.Staffing.Add(new DepartmentStaffing { DepartmentId = d.Id, NewHires = hires });
            OrganizationStep.Run(s);
            Assert.Equal(0, OrganizationStep.StaffingOf(s.Governance, d.Id).NewHires);
        }

        [Fact]
        public void Training_CutsCapacityTo80Percent_ForTheExecutedQuarterOnly()
        {
            WorldState s = GovernanceScenario.Start(1, open: false);
            DepartmentState d = Network(s);
            int normal = OrganizationStep.LoadPercent(s, d);
            OrganizationStep.ApplyExecuted(s.Governance, Executed(ProposalKind.Training, OrganizationEffectKind.Train, d.Id, 0));
            int training = OrganizationStep.LoadPercent(s, Network(s));
            Assert.InRange(training, normal * 100 / 80 - 1, normal * 100 / 80 + 1);
            OrganizationStep.Run(s);
            Assert.False(OrganizationStep.StaffingOf(s.Governance, d.Id).TrainingThisQuarter);
        }

        [Fact]
        public void AgendaVoices_GetAReplyFromTheDirector_AfterTheNextDrafting()
        {
            WorldState s = GovernanceScenario.Start(1, open: false);
            GovernanceState g = s.Governance;
            DepartmentState d = Network(s);
            g.NextVoiceId = System.Math.Max(g.NextVoiceId, 1);
            int weak = g.NextVoiceId++, strong = g.NextVoiceId++;
            g.Voices.Add(new EmployeeVoice { Id = weak, DepartmentId = d.Id, RegionId = -1, Kind = VoiceKind.TrainingGap, RaisedTick = s.Tick, Strength = 5 });
            g.Voices.Add(new EmployeeVoice { Id = strong, DepartmentId = d.Id, RegionId = -1, Kind = VoiceKind.Overwork, RaisedTick = s.Tick, Strength = 90 });
            g.Meeting.AgendaVoiceIds.Add(weak);
            g.Meeting.AgendaVoiceIds.Add(strong);
            GovernanceFlow.OpenPeriod(s);

            VoiceReplyRecord w = OrganizationStep.ReplyOf(s.Governance, weak);
            Assert.Equal(VoiceReplyKind.Declined, w.Reply);
            Assert.Equal(VoiceDeclineReason.TooWeak, w.DeclineReason);
            Assert.Equal(s.Tick, w.ReplyTick);

            VoiceReplyRecord r = OrganizationStep.ReplyOf(s.Governance, strong);
            EmployeeVoice v = s.Governance.Voices.Find(x => x.Id == strong);
            Assert.NotEqual(VoiceReplyKind.None, r.Reply);
            Assert.Equal(v.RelatedProposalId != 0, r.Reply == VoiceReplyKind.Drafted);
            Assert.Empty(s.Governance.Meeting.AgendaVoiceIds);
        }

        [Fact]
        public void VoicesOffTheAgenda_GetNoReply()
        {
            WorldState s = GovernanceScenario.Start(1);
            foreach (EmployeeVoice v in s.Governance.Voices) Assert.Equal(VoiceReplyKind.None, OrganizationStep.ReplyOf(s.Governance, v.Id).Reply);
        }
    }
}

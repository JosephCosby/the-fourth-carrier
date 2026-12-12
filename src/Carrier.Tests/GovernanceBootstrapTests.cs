using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public class GovernanceBootstrapTests
    {
        [Fact]
        public void CreateFromSeed_200Seeds_RingiWithEightDepartmentsAndRoundTrips()
        {
            var analysisValues = new HashSet<int>();
            for (int seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                GovernanceState g = s.Governance;
                Assert.Equal(GovernanceMode.Ringi, s.GovernanceMode);
                Assert.Equal(GovernanceBootstrap.DepartmentCount, g.Departments.Count);
                Assert.Equal(GovernanceBootstrap.OfficerCount, g.Officers.Count);
                Assert.True(g.RuleVersion >= 1);
                Assert.Equal(GovernanceBootstrap.OfficerCount + 1, g.NextOfficerId);
                Assert.Equal(GovernanceBootstrap.DepartmentCount + 1, g.NextDepartmentId);
                g.ValidateFormat();
                g.ValidateRingiConfiguration();
                for (int i = 0; i < g.Departments.Count; i++)
                {
                    DepartmentKind kind = g.Departments[i].Kind;
                    int leader = kind == DepartmentKind.Sales ? GovernanceBootstrap.SalesDirectorOfficerId : kind == DepartmentKind.SalesPlanning ? 1 : kind == DepartmentKind.Secretariat ? GovernanceBootstrap.ExecutiveOfficerId : i + 1;
                    Assert.Equal(leader, g.Departments[i].LeaderOfficerId);
                    Assert.Equal(GovernanceBootstrap.TargetHeadcount(s, kind), g.Departments[i].EmployeeCount);
                    Assert.Equal(ProposalGenerator.DraftPermille(kind) > 0, g.Departments[i].BudgetGuide.Raw > 0);
                }
                foreach (OfficerState o in g.Officers) analysisValues.Add(o.Analysis);

                byte[] bytes = Serializer.ToCanonicalBytes(s);
                WorldState back = Serializer.FromCanonicalBytes(bytes);
                Assert.Equal(bytes, Serializer.ToCanonicalBytes(back));
                Assert.Equal(GovernanceMode.Ringi, back.GovernanceMode);
                Assert.Equal(GovernanceBootstrap.OfficerCount, back.Governance.Officers.Count);
            }
            Assert.True(analysisValues.Count > 10);
        }

        [Fact]
        public void SameSeed_SameOfficers_DifferentSeed_DifferentAbilities()
        {
            WorldState a = EstablishedStart.CreateFromSeed(11);
            WorldState b = EstablishedStart.CreateFromSeed(11);
            WorldState c = EstablishedStart.CreateFromSeed(12);
            Assert.Equal(Carrier.Persistence.Serializer.ToCanonicalBytes(a), Carrier.Persistence.Serializer.ToCanonicalBytes(b));
            Assert.Equal(a.Governance.Officers, b.Governance.Officers);
            Assert.NotEqual(a.Governance.Officers, c.Governance.Officers);
            foreach (OfficerState o in a.Governance.Officers)
            {
                Assert.InRange(o.Analysis, 40, 90);
                Assert.InRange(o.Boldness, 0, 100);
            }
        }

        [Fact]
        public void FoundingWorld_StaysLegacy()
        {
            WorldState s = NewGameWorld.Create(5, Difficulty.Standard);
            Assert.Equal(GovernanceMode.Legacy, s.GovernanceMode);
            Assert.Empty(s.Governance.Departments);
        }
    }
}

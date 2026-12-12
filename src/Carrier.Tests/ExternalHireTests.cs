using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.People;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 中途の課長採用（ExternalHire・ringi-spec §12.1 外部管理職採用・20261125-d456931b k1）
    public class ExternalHireTests
    {
        // 最初の年度（慣らしの年）が済んで、年度の第 1 四半期の起案の直前にした世界。HR の起案の作業点は 1 件分に足りるようにする
        private static WorldState YearStart(int seed, int planYear = 1, int planQuarter = 0)
        {
            WorldState s = GovernanceScenario.Start(seed, false);
            AnnualReview.EnsureInitialized(s);
            s.FiscalPlan.PlanYearIndex = planYear;
            s.FiscalPlan.PlanQuarter = planQuarter;
            int hr = s.Governance.Departments.FindIndex(d => d.Kind == DepartmentKind.HumanResources);
            DepartmentState dept = s.Governance.Departments[hr];
            dept.ProposalWorkPoints = 3600;
            s.Governance.Departments[hr] = dept;
            return s;
        }

        // 配属先は課長を置く 6 部署だけ（営業企画部・秘書室がいちばん詰まっていても入れない・確認 20261125-45f93eca）
        [Fact]
        public void Target_IsAlwaysADepartmentWithSectionChiefs_EvenWhenASmallDepartmentIsTheMostLoaded()
        {
            var allowed = new HashSet<DepartmentKind> { DepartmentKind.Sales, DepartmentKind.Network, DepartmentKind.CustomerCare, DepartmentKind.HumanResources, DepartmentKind.Finance, DepartmentKind.StrategyLegal };
            for (int seed = 1; seed <= 8; seed++)
            {
                WorldState s = YearStart(seed);
                foreach (DepartmentKind small in new[] { DepartmentKind.Secretariat, DepartmentKind.SalesPlanning })
                {
                    int at = s.Governance.Departments.FindIndex(d => d.Kind == small);
                    DepartmentState d = s.Governance.Departments[at];
                    d.EmployeeCount = 1;
                    s.Governance.Departments[at] = d;
                }
                int target = ExternalHire.DueDepartment(s);
                Assert.True(target > 0, "seed " + seed + " で配属先が決まらない");
                Assert.Contains(s.Governance.Departments.Find(x => x.Id == target).Kind, allowed);
            }
        }

        private static ProposalState Draft(WorldState s)
        {
            GovernanceFlow.OpenPeriod(s);
            return s.Governance.Proposals.Find(p => p.Kind == ProposalKind.ExternalHire)!;
        }

        private static long TotalCapacity(GovernanceState g)
        {
            long sum = 0;
            foreach (OfficerState o in g.Officers) sum += OfficerPromotion.ReviewCapacity(g, o.Id);
            return sum;
        }

        [Fact]
        public void OnlyDrafted_AtTheFirstQuarterOfAYear_NotInTheFirstYear()
        {
            Assert.Equal(-1, ExternalHire.DueDepartment(YearStart(1, 0, 0))); // 最初の年度の 1 期目
            Assert.Equal(-1, ExternalHire.DueDepartment(YearStart(1, 1, 1)));
            Assert.Equal(-1, ExternalHire.DueDepartment(YearStart(1, 1, 3)));
            Assert.True(ExternalHire.DueDepartment(YearStart(1, 1, 0)) > 0);
            Assert.True(ExternalHire.DueDepartment(YearStart(1, 2, 0)) > 0);
            WorldState s = YearStart(1, 1, 1);
            GovernanceFlow.OpenPeriod(s);
            Assert.Null(s.Governance.Proposals.Find(p => p.Kind == ProposalKind.ExternalHire));
        }

        [Fact]
        public void Drafted_OneProposal_WithThreeFixedCandidates_ForTheMostLoadedDepartment()
        {
            WorldState s = YearStart(2);
            int expected = -1, expectedLoad = -1;
            foreach (DepartmentState d in s.Governance.Departments)
            {
                if (d.Kind == DepartmentKind.Secretariat || d.Kind == DepartmentKind.SalesPlanning) continue;
                int load = OrganizationStep.LoadPercent(s, d);
                if (load > expectedLoad) { expected = d.Id; expectedLoad = load; }
            }
            ProposalState p = Draft(s);
            Assert.NotNull(p);
            Assert.Equal(1, s.Governance.Proposals.FindAll(x => x.Kind == ProposalKind.ExternalHire).Count);
            List<ExternalHireCandidateView> view = ExternalHire.View(s, p);
            Assert.Equal(3, view.Count);
            Assert.Equal(1, view.FindAll(v => v.Selected).Count);
            Assert.True(view[0].Selected);
            Assert.True(view[0].Score10 >= view[1].Score10 && view[1].Score10 >= view[2].Score10);
            var keys = new List<int>();
            foreach (ExternalHireCandidateView v in view)
            {
                Assert.Equal(expected, v.DepartmentId);
                keys.Add(v.PersonKey);
            }
            keys.Sort();
            Assert.Equal(new List<int> { SeatTable.MarketKeyOf(1, 0), SeatTable.MarketKeyOf(1, 1), SeatTable.MarketKeyOf(1, 2) }, keys);
            // 候補は起案の確定で表に固定される
            Assert.Equal(3, s.Governance.HireCandidates.Count);
            foreach (ExternalHireCandidate c in s.Governance.HireCandidates) Assert.Equal(1, c.YearIndex);
            // 年度に 1 回・同時 1 件
            Assert.Equal(-1, ExternalHire.DueDepartment(s));
            s.Governance.ValidateFormat();
        }

        [Fact]
        public void SameSeed_SameCandidates_AndTheNextYearUsesTheNextThreeSeats()
        {
            ProposalState a = Draft(YearStart(3)), b = Draft(YearStart(3));
            Assert.Equal(a.Actions, b.Actions);
            WorldState s = YearStart(3, 2, 0);
            ProposalState next = Draft(s);
            foreach (ExternalHireCandidateView v in ExternalHire.View(s, next)) Assert.InRange(v.PersonKey, SeatTable.MarketKeyOf(2, 0), SeatTable.MarketKeyOf(2, 2));
        }

        [Fact]
        public void Choose_SwitchesTheSelectedCandidate_AndTheSpendFollowsTheSelectedRow_OnlyWhileUndecided()
        {
            WorldState s = YearStart(2);
            ProposalState p = Draft(s);
            List<ExternalHireCandidateView> view = ExternalHire.View(s, p);
            long chiefPay = OfficerPromotion.StaffPayPerQuarter(s) * 15 / 10;
            for (int i = 0; i < view.Count; i++)
            {
                Assert.True(ExternalHire.Choose(s.Governance, p.Id, view[i].PersonKey));
                Assert.Equal(view[i].PersonKey, ExternalHire.SelectedPersonKey(p));
                Assert.Equal(view[i].SalaryPerQuarter, p.Forecast.CurrentQuarterSpend);
                Assert.Equal(view[i].SalaryPerQuarter * 4, p.Forecast.FourQuarterSpend);
                Assert.Equal(chiefPay, view[i].SalaryPerQuarter.Raw); // 採用費＝課長の給与 1 期分
            }
            Assert.False(ExternalHire.Choose(s.Governance, p.Id, 9999));
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved));
            Assert.False(ExternalHire.Choose(s.Governance, p.Id, view[0].PersonKey)); // 決裁後は選び直せない
        }

        [Fact]
        public void Approved_AddsASectionChief_PaysTheFeeOnce_AndTheSalaryEveryQuarterFromTheNext()
        {
            WorldState s = YearStart(2);
            ProposalState p = Draft(s);
            List<ExternalHireCandidateView> view = ExternalHire.View(s, p);
            int chosen = view[1].PersonKey;
            Assert.True(ExternalHire.Choose(s.Governance, p.Id, chosen));
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved));
            int count = s.Governance.Officers.Count, nextId = s.Governance.NextOfficerId;
            long capacity = TotalCapacity(s.Governance);
            Assert.Equal(0, ExternalHire.Payroll(s.Governance));

            var r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            GovernanceState g = r.Next.Governance;
            Assert.Empty(r.Rejected);
            Assert.Equal(ProposalStatus.Executed, g.Proposals.Find(x => x.Id == p.Id)!.Status);
            Assert.Equal(count + 1, g.Officers.Count);
            OfficerState hired = g.Officers.Find(o => o.Id == nextId);
            Assert.Equal(OfficerRank.SectionChief, hired.Rank);
            Assert.False(hired.Specialist);
            Assert.Equal(view[1].DepartmentId, hired.DepartmentId);
            Assert.True(hired.TenureQuarters <= 1);
            Assert.Equal(nextId + 1, g.NextOfficerId);
            Assert.True(TotalCapacity(g) > capacity);
            Assert.Equal(8 * (50 + hired.Management) / 100, OfficerPromotion.ReviewCapacity(g, nextId));
            Assert.Equal(view[1].SalaryPerQuarter.Raw, ExternalHire.Payroll(g));
            // 選んだ人の能力は起案のときに見えた値（PeopleGen の席と種だけで決まる）
            OfficerState expected = PeopleGen.Officer(r.Next.MasterSeed, chosen, g.Departments.Find(d => d.Id == hired.DepartmentId).Kind, OfficerRank.SectionChief);
            Assert.Equal(expected.Management, hired.Management);
            Assert.Equal(OfficerPromotion.Score10(expected), (int)p.Actions.Find(a => a.OrganizationTargetId == chosen).Quantity);
            // 人の引き方: 役員 Id → 人物キー → 席・氏名
            Assert.Equal(chosen, GovernanceBootstrap.PersonKeyOfOfficer(g, nextId));
            Assert.Equal(SeatTable.Of(chosen).Key, GovernanceBootstrap.SectionChiefSeatOf(g, nextId));
            Assert.Equal(PeopleGen.Person(r.Next.MasterSeed, chosen).Surname, PeopleGen.PersonOfOfficer(r.Next.MasterSeed, g, nextId).Surname);
            Assert.Single(g.OfficerPeople);
            Assert.Equal(r.Next.Tick, g.OfficerPeople[0].ArrivalTick);
            g.ValidateFormat();

            // 給与は次の期から毎期の固定費: 採用の記録だけ外した対照より現金が減る
            WorldState control = r.Next.Clone();
            control.Governance.Proposals.Find(x => x.Id == p.Id)!.Status = ProposalStatus.Rejected;
            var paid = GovernanceFlow.RunQuarter(r.Next, GovernanceScenario.NoCommands, false);
            var free = GovernanceFlow.RunQuarter(control, GovernanceScenario.NoCommands, false);
            Assert.Empty(paid.Rejected);
            Assert.True(paid.Next.Cash[0].Raw < free.Next.Cash[0].Raw);
        }

        [Fact]
        public void ARejectedOrReturnedYear_DoesNotBlockTheNextYearsDraft_WithTheNextThreeSeats()
        {
            foreach (ProposalDecisionKind kind in new[] { ProposalDecisionKind.Rejected, ProposalDecisionKind.Returned })
            {
                WorldState s = YearStart(2);
                ProposalState first = Draft(s);
                Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, first, kind));
                s = Carrier.Core.TickPipeline.Tick.Run(s, GovernanceScenario.NoCommands).Next; // 同じ部署が最も忙しいまま次の期へ
                s.FiscalPlan.PlanYearIndex = 2;
                s.FiscalPlan.PlanQuarter = 0;
                int hr = s.Governance.Departments.FindIndex(d => d.Kind == DepartmentKind.HumanResources);
                DepartmentState dept = s.Governance.Departments[hr];
                dept.ProposalWorkPoints = 3600;
                s.Governance.Departments[hr] = dept;
                GovernanceFlow.OpenPeriod(s);
                ProposalState second = s.Governance.Proposals.FindLast(x => x.Kind == ProposalKind.ExternalHire && x.Actions.Count > 0)!;
                Assert.True(second != null && second.Id != first.Id, kind.ToString());
                foreach (ExternalHireCandidateView v in ExternalHire.View(s, second)) Assert.InRange(v.PersonKey, SeatTable.MarketKeyOf(2, 0), SeatTable.MarketKeyOf(2, 2));
            }
        }

        [Fact]
        public void TheFeeIsPaidOnceInTheExecutedQuarter()
        {
            WorldState s = YearStart(2);
            ProposalState p = Draft(s);
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved));
            WorldState control = s.Clone();
            control.Governance.Proposals.Find(x => x.Id == p.Id)!.Status = ProposalStatus.Rejected;
            var withHire = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands, false);
            var without = GovernanceFlow.RunQuarter(control, GovernanceScenario.NoCommands, false);
            Assert.Empty(withHire.Rejected);
            // 費用は営業費用なので、税が減る分だけ現金の差は費用より小さい
            long diff = without.Next.Cash[0].Raw - withHire.Next.Cash[0].Raw;
            Assert.True(diff > 0 && diff <= p.Forecast.CurrentQuarterSpend.Raw);
        }

        [Fact]
        public void FourQuartersAfterTheArrival_TheHireCanBeACandidateForADirectorPromotion()
        {
            WorldState s = YearStart(2);
            ProposalState p = Draft(s);
            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            WorldState w = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            int id = w.Governance.OfficerPeople[0].OfficerId;
            for (int i = 0; i < 6 && w.Governance.Officers.Find(o => o.Id == id).TenureQuarters < OfficerPromotion.MinTenureQuarters; i++)
                w = GovernanceFlow.RunQuarter(w, GovernanceScenario.NoCommands).Next;
            GovernanceState g = w.Governance;
            int at = g.Officers.FindIndex(o => o.Id == id);
            Assert.True(g.Officers[at].TenureQuarters >= OfficerPromotion.MinTenureQuarters);
            // 管理 40 以上なら資格を満たす。推薦点が最上位なら候補 3 人に入る
            OfficerState hired = g.Officers[at];
            hired.Management = 100; hired.Analysis = 100; hired.Execution = 100; hired.Coordination = 100; hired.Loyalty = 100;
            g.Officers[at] = hired;
            Assert.True(OfficerPromotion.IsEligible(hired));
            Assert.Contains(OfficerPromotion.Candidates(g), o => o.Id == id);
        }

        [Fact]
        public void State_RoundTripsThroughSave_BeforeAndAfterTheArrival()
        {
            WorldState s = YearStart(2);
            ProposalState p = Draft(s);
            byte[] drafted = Serializer.ToCanonicalBytes(s);
            WorldState back = Serializer.FromCanonicalBytes(drafted);
            Assert.Equal(drafted, Serializer.ToCanonicalBytes(back));
            Assert.Equal(s.Governance.HireCandidates, back.Governance.HireCandidates);
            Assert.Equal(3, back.Governance.HireCandidates.Count);

            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            byte[] bytes = Serializer.ToCanonicalBytes(s);
            back = Serializer.FromCanonicalBytes(bytes);
            Assert.Equal(bytes, Serializer.ToCanonicalBytes(back));
            Assert.Equal(s.Governance.Officers, back.Governance.Officers);
            Assert.Equal(s.Governance.OfficerPeople, back.Governance.OfficerPeople);
            Assert.Equal(ExternalHire.Payroll(s.Governance), ExternalHire.Payroll(back.Governance));
            Assert.Equal(PeopleGen.PersonOfOfficer(s.MasterSeed, s.Governance, s.Governance.OfficerPeople[0].OfficerId).Surname,
                PeopleGen.PersonOfOfficer(back.MasterSeed, back.Governance, back.Governance.OfficerPeople[0].OfficerId).Surname);
        }

        [Fact]
        public void OldSaveWithoutTheRule_GetsTheInitialAuthorityRule_OnLoad()
        {
            GovernanceState g = GovernanceScenario.Start(1, false).Governance;
            g.AuthorityRules.RemoveAll(r => r.Kind == ProposalKind.ExternalHire);
            Assert.DoesNotContain(g.AuthorityRules, r => r.Kind == ProposalKind.ExternalHire);
            GovernanceBootstrap.EnsureAuthorityRules(g);
            Assert.Single(g.AuthorityRules.FindAll(r => r.Kind == ProposalKind.ExternalHire));
            int before = g.AuthorityRules.Count;
            GovernanceBootstrap.EnsureAuthorityRules(g);
            Assert.Equal(before, g.AuthorityRules.Count);
        }

        [Fact]
        public void MarketSeats_AreAppendedAtTheEnd_AndTheRosterNeverRunsOutForTwentySeeds()
        {
            int first = SeatTable.All.Length - 30 - SeatTable.OutsideKeys.Length;   // 市場の席の後ろに来客の席が続く
            Assert.Equal("market-1", SeatTable.All[first].Key);
            Assert.Equal("market-30", SeatTable.All[first + 29].Key);
            Assert.Equal(172, SeatTable.PersonKeyOf("market-1"));
            Assert.Equal(SeatTable.PersonKeyOf("market-1"), SeatTable.MarketKeyOf(0, 0));
            Assert.Equal(SeatTable.PersonKeyOf("market-30"), SeatTable.MarketKeyOf(SeatTable.MarketYears - 1, 2));
            for (int seed = 1; seed <= 20; seed++)
            {
                PersonSpec[] roster = PeopleGen.Roster(seed);
                Assert.Equal(SeatTable.All.Length, roster.Length);
                var surnames = new HashSet<string>();
                for (int i = first; i < first + 30; i++)
                {
                    Assert.Equal(OrgPost.SectionChief, roster[i].Post);
                    Assert.True(surnames.Add(roster[i].Surname));
                    Assert.True(roster[i].Look.Hair >= 0 && roster[i].Look.Face >= 0);
                }
            }
        }

        // 市場の席の課長は創業の会社なら 1年度入社の経歴で引き直す（Make に founding を渡す・k47）。創業の会社でも候補の能力は PeopleGen の同じ席と同じ
        [Fact]
        public void Candidates_FollowTheFoundingCareer_InAFoundingCompany()
        {
            foreach (bool founding in new[] { true, false })
            {
                WorldState s = YearStart(3);
                if (founding) s.FoundedTick = 0;
                ProposalState p = Draft(s);
                List<ExternalHireCandidateView> view = ExternalHire.View(s, p);
                Assert.NotEmpty(view);
                foreach (ExternalHireCandidateView v in view)
                {
                    OfficerState expect = PeopleGen.Officer(s.MasterSeed, v.PersonKey, s.Governance.Departments.Find(d => d.Id == v.DepartmentId).Kind, OfficerRank.SectionChief, founding);
                    Assert.Equal(100 - expect.Coordination / 2, v.CrossReviewPercent);
                    Assert.Equal(8 * (50 + expect.Management) / 100, v.CapacityAfter);
                }
            }
        }
    }
}

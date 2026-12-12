using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // R-041 部長の増員（昇進）の稟議（OfficerPromotion）
    public class OfficerPromotionTests
    {
        private static void Overdraw(WorldState s, params int[] quarters)
        {
            foreach (int q in quarters) s.Governance.ReviewCapacities.Add(new OfficerReviewCapacity { OfficerId = 5, Quarter = new TickIndex(q), UsedPoints = 30, MandatoryDebt = 11 });
            s.Governance.Normalize();
        }

        // 課長・主任専門員の勤続を満たして、起案の候補を決定的にした世界（借越の 2 期は呼び出し側）
        private static WorldState Ready(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed, false);
            for (int i = 0; i < s.Governance.Officers.Count; i++)
            {
                OfficerState o = s.Governance.Officers[i];
                o.TenureQuarters = 8;
                s.Governance.Officers[i] = o;
            }
            int hr = s.Governance.Departments.FindIndex(d => d.Kind == DepartmentKind.HumanResources);
            DepartmentState dept = s.Governance.Departments[hr];
            dept.ProposalWorkPoints = 3600; // 始まりの期は起案の作業点が 1 件分に足りない
            s.Governance.Departments[hr] = dept;
            return s;
        }

        private static ProposalState Draft(WorldState s)
        {
            Overdraw(s, s.Tick.Value - 2, s.Tick.Value - 1);
            GovernanceFlow.OpenPeriod(s);
            return s.Governance.Proposals.Find(p => p.Kind == ProposalKind.Promotion)!;
        }

        [Fact]
        public void Bootstrap_HasOneSpecialist_WithNoReviewCapacity()
        {
            GovernanceState g = EstablishedStart.CreateFromSeed(3).Governance;
            OfficerState sp = g.Officers.Find(o => o.Specialist);
            Assert.Equal(1, g.Officers.FindAll(o => o.Specialist).Count);
            Assert.Equal("manabe", GovernanceBootstrap.SectionChiefSeatOf(sp.Id));
            Assert.Equal(OfficerRank.SectionChief, sp.Rank);
            Assert.Equal(0, OfficerPromotion.ReviewCapacity(g, sp.Id));
            Assert.True(GovernanceBootstrap.IsSpecialist(sp));
            Assert.Equal(GovernanceBootstrap.OfficerCount, sp.Id);
        }

        [Fact]
        public void NotDue_UntilTwoConsecutiveQuarters_AreOverdrawn()
        {
            WorldState s = Ready(1);
            int t = s.Tick.Value;
            Assert.False(OfficerPromotion.IsDue(s.Governance, s.Tick));
            Overdraw(s, t - 1);
            Assert.False(OfficerPromotion.IsDue(s.Governance, s.Tick));
            Overdraw(s, t - 3);
            Assert.False(OfficerPromotion.IsDue(s.Governance, s.Tick)); // 2 期続きでない
            Overdraw(s, t - 2);
            Assert.True(OfficerPromotion.IsDue(s.Governance, s.Tick));
        }

        [Fact]
        public void Drafted_WithThreeFrozenCandidates_RankedByRecommendationScore()
        {
            WorldState s = Ready(2);
            ProposalState p = Draft(s);
            Assert.NotNull(p);
            Assert.Equal(GovernanceBootstrap.DepartmentCount, 8);
            Assert.Equal(4, p.LeadDepartmentId); // 人事総務部
            Assert.Equal(3, p.Actions.Count);
            List<PromotionCandidateView> view = OfficerPromotion.View(s.Governance, p);
            Assert.Equal(3, view.Count);
            Assert.True(view[0].Selected);
            Assert.Equal(1, view.FindAll(v => v.Selected).Count);
            for (int i = 0; i + 1 < view.Count; i++) Assert.True(view[i].Score10 >= view[i + 1].Score10);
            foreach (PromotionCandidateView v in view)
            {
                OfficerState o = s.Governance.Officers.Find(x => x.Id == v.OfficerId);
                Assert.Equal(OfficerRank.SectionChief, o.Rank);
                Assert.Equal(4 * o.Management + 3 * ((o.Analysis + o.Execution) / 2) + 2 * o.Coordination + o.Loyalty, v.Score10);
                Assert.Equal(o.Specialist ? 0 : 8 * (50 + o.Management) / 100, v.CapacityBefore);
                Assert.Equal(16 * (50 + o.Management) / 100, v.CapacityAfter);
                Assert.Equal(100 - o.Coordination / 2, v.CrossReviewPercent);
                Assert.True(v.SalaryDeltaPerQuarter.Raw > 0);
            }
            // 上位 3 人以外は、点が同じか低い
            foreach (OfficerState o in s.Governance.Officers)
                if (o.Rank == OfficerRank.SectionChief && !view.Exists(v => v.OfficerId == o.Id)) Assert.True(OfficerPromotion.Score10(o) <= view[2].Score10);
            // 社長の机に来る（専決にしない）
            Assert.Equal(ProposalStatus.Consulted, p.Status);
            Assert.True(ProposalDelegation.PresidentReserved(s, p));
            Assert.Equal(view[0].SalaryDeltaPerQuarter, p.Forecast.AuthorityAmount);
            s.Governance.ValidateFormat();
            s.Governance.ValidateRingiConfiguration();
        }

        [Fact]
        public void SpecialistSalaryDelta_IsOnePointOneWages_ChiefOne()
        {
            var chief = new OfficerState();
            var specialist = new OfficerState { Specialist = true };
            Assert.Equal(1000, OfficerPromotion.SalaryDelta(1000, chief));
            Assert.Equal(1100, OfficerPromotion.SalaryDelta(1000, specialist));
        }

        [Fact]
        public void Approved_PromotesChosenOfficer_FromNextQuarter_AndPaysTheSalaryGapAsFixedCost()
        {
            WorldState s = Ready(2);
            ProposalState p = Draft(s);
            List<PromotionCandidateView> view = OfficerPromotion.View(s.Governance, p);
            int chosen = view[1].OfficerId;
            Assert.True(OfficerPromotion.Choose(s.Governance, p.Id, chosen));
            Assert.Equal(chosen, OfficerPromotion.SelectedOfficerId(p));
            Assert.Equal(view[1].SalaryDeltaPerQuarter, p.Forecast.CurrentQuarterSpend);
            Assert.False(OfficerPromotion.Choose(s.Governance, p.Id, 9999));
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved));
            Assert.False(OfficerPromotion.Choose(s.Governance, p.Id, view[0].OfficerId)); // 決裁後は選び直せない
            int before = OfficerPromotion.ReviewCapacity(s.Governance, chosen);
            Assert.Equal(0, OfficerPromotion.Payroll(s.Governance));

            var r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            GovernanceState g = r.Next.Governance;
            Assert.Empty(r.Rejected);
            Assert.Equal(ProposalStatus.Executed, g.Proposals.Find(x => x.Id == p.Id)!.Status);
            OfficerState promoted = g.Officers.Find(o => o.Id == chosen);
            Assert.Equal(OfficerRank.Director, promoted.Rank);
            Assert.False(promoted.Specialist);
            Assert.Equal(16 * (50 + promoted.Management) / 100, OfficerPromotion.ReviewCapacity(g, chosen));
            Assert.True(OfficerPromotion.ReviewCapacity(g, chosen) > before);
            foreach (PromotionCandidateView v in view) if (v.OfficerId != chosen) Assert.Equal(OfficerRank.SectionChief, g.Officers.Find(o => o.Id == v.OfficerId).Rank);
            Assert.Equal(view[1].SalaryDeltaPerQuarter.Raw, OfficerPromotion.Payroll(g));
            g.ValidateFormat();

            // 給与の差は次の期から毎期の固定費: 同じ世界で増員の記録だけ外した対照より現金が減る
            WorldState control = r.Next.Clone();
            control.Governance.Proposals.Find(x => x.Id == p.Id)!.Status = ProposalStatus.Rejected;
            Assert.Equal(0, OfficerPromotion.Payroll(control.Governance));
            var paid = GovernanceFlow.RunQuarter(r.Next, GovernanceScenario.NoCommands, false);
            var free = GovernanceFlow.RunQuarter(control, GovernanceScenario.NoCommands, false);
            Assert.Empty(paid.Rejected);
            Assert.True(paid.Next.Cash[0].Raw < free.Next.Cash[0].Raw);
        }

        [Fact]
        public void Returned_EndsWithoutRewrite_AndCooldownBlocksFourQuarters()
        {
            WorldState s = Ready(2);
            ProposalState p = Draft(s);
            int decidedAt = s.Tick.Value;
            Assert.Equal(DecisionOutcome.Ok, GovernanceScenario.Decide(s, p, ProposalDecisionKind.Returned));
            Assert.Equal(ProposalStatus.Returned, p.Status);
            Assert.Equal(1, s.Governance.Proposals.FindAll(x => x.Kind == ProposalKind.Promotion).Count); // 束を作り直せないので新版は無い
            for (int t = decidedAt + 1; t <= decidedAt + 4; t++)
            {
                Overdraw(s, t - 2, t - 1);
                Assert.False(OfficerPromotion.IsDue(s.Governance, new TickIndex(t)));
            }
            Overdraw(s, decidedAt + 3, decidedAt + 4);
            Assert.True(OfficerPromotion.IsDue(s.Governance, new TickIndex(decidedAt + 5)));
        }

        [Fact]
        public void OnlyOneAtATime_WhileThePromotionIsOpen()
        {
            WorldState s = Ready(2);
            ProposalState first = Draft(s);
            Overdraw(s, s.Tick.Value);
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next; // 決めないまま次の期へ
            Assert.True(OfficerPromotion.IsDue(s.Governance, s.Tick));
            List<ProposalState> all = s.Governance.Proposals.FindAll(x => x.Kind == ProposalKind.Promotion);
            Assert.Single(all);
            Assert.Equal(first.Id, all[0].Id);
        }

        [Fact]
        public void NoEligibleOfficer_NoPromotion()
        {
            WorldState s = GovernanceScenario.Start(2, false);
            for (int i = 0; i < s.Governance.Officers.Count; i++)
            {
                OfficerState o = s.Governance.Officers[i];
                o.TenureQuarters = 3;
                s.Governance.Officers[i] = o;
            }
            Overdraw(s, s.Tick.Value - 2, s.Tick.Value - 1);
            Assert.False(OfficerPromotion.IsDue(s.Governance, s.Tick));
        }

        [Fact]
        public void ReviewPoints_OfADirectorOnOtherDepartmentsProposals_AreScaledByCoordination()
        {
            // 実際の合議の台帳: 使用点×200＋端数 ＝ Σ 受領の点×(他部署の部長は 200−調整・それ以外は 200)
            int checkedDirectors = 0;
            for (int seed = 1; seed <= 6; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                GovernanceState g = s.Governance;
                foreach (OfficerReviewCapacity c in g.ReviewCapacities)
                {
                    OfficerState o = g.Officers.Find(x => x.Id == c.OfficerId);
                    long expected = 0;
                    foreach (ProposalReviewReceipt r in g.ReviewReceipts)
                    {
                        if (r.OfficerId != o.Id) continue;
                        ProposalState p = g.Proposals.Find(x => x.Id == r.ProposalId && x.Version == r.Version)!;
                        bool cross = o.Rank == OfficerRank.Director && o.DepartmentId != p.LeadDepartmentId;
                        expected += r.Points * (cross ? 200 - o.Coordination : 200);
                        if (cross) checkedDirectors++;
                    }
                    Assert.Equal(expected, c.UsedPoints * 200L + c.UsedFraction);
                }
            }
            Assert.True(checkedDirectors > 0);
        }

        [Fact]
        public void PromotionState_RoundTripsThroughSave()
        {
            WorldState s = Ready(2);
            ProposalState p = Draft(s);
            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            byte[] bytes = Serializer.ToCanonicalBytes(s);
            WorldState back = Serializer.FromCanonicalBytes(bytes);
            Assert.Equal(bytes, Serializer.ToCanonicalBytes(back));
            Assert.Equal(s.Governance.Officers, back.Governance.Officers);
            Assert.Equal(s.Governance.ReviewCapacities, back.Governance.ReviewCapacities);
            Assert.Equal(OfficerPromotion.Payroll(s.Governance), OfficerPromotion.Payroll(back.Governance));
            Assert.Contains(back.Governance.Officers, o => o.TenureQuarters > 8);
        }

        [Fact]
        public void Validate_RejectsBrokenSelection()
        {
            WorldState s = Ready(2);
            ProposalState p = Draft(s);
            ProposalAction a = p.Actions[1];
            a.RateBp = 1;
            p.Actions[1] = a; // 選択中が 2 件
            Assert.Throws<System.InvalidOperationException>(() => s.Governance.ValidateFormat());
        }
    }
}

using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Xunit;

namespace Carrier.Tests
{
    // 役員の性格が稟議の得点に仕様どおり効く（G-03 忖度の方針の重み・G-04 合議の忠誠加点と資金リスク・G-05 野心×規模点と専決の性格項。20261209-8a5e11ed）
    public class PersonalityEffectG03Tests
    {
        private static void AddCard(WorldState s, int strength)
        {
            s.Governance.Meeting.ConfirmedPolicies.Add(new PolicyCard { Id = 1, PolicyKind = (int)ProposalKind.CoreRegionAcquisition, RegionId = -1, Strength = strength, EffectiveTick = new TickIndex(1), ExpiresTick = new TickIndex(99) });
        }

        private static void SetOfficer(WorldState s, int id, int loyalty, int ambition, int caution)
        {
            int i = s.Governance.Officers.FindIndex(x => x.Id == id);
            OfficerState o = s.Governance.Officers[i];
            o.Loyalty = loyalty; o.Ambition = ambition; o.Caution = caution;
            s.Governance.Officers[i] = o;
        }

        // 営業の責任者（役員 1・分析 100 で誤差 0・楽観＝慎重 50）の合議の評点。見込みは全部 0 なので V は 0
        private static int ConsultScore(WorldState s)
        {
            Assert.Equal(ConsultationOutcome.Completed, ProposalDecisionService.CompleteConsultations(s, 1, new Money(0), false));
            return Assert.Single(s.Governance.Proposals[0].ConsultationSnapshots).Score;
        }

        [Fact]
        public void Consultation_LoyalOfficerIsPushedUpByPolicyAlignment()
        {
            // F＝5×印 3×一致度 2＝30。加点＝10×忠誠 100/100×30/60＝5
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
            SetOfficer(s, 1, 100, 50, 50);
            AddCard(s, 3);
            Assert.Equal(5, ConsultScore(s));
        }

        [Fact]
        public void Consultation_DisloyalOfficerIsNotPushedByPolicyAlignment()
        {
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
            SetOfficer(s, 1, 0, 50, 50);
            AddCard(s, 3);
            Assert.Equal(0, ConsultScore(s));
        }

        [Fact]
        public void Consultation_FundShortageRiskLowersTheScore_MoreForTheTimid()
        {
            // 資金 0 で 1000 使う案は資金リスク点が 100（上限）。評点−リスク点×(100−攻め 50)/200＝−25
            WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
            s.Governance.Proposals[0].Forecast.CurrentQuarterSpend = new Money(1000);
            Assert.Equal(-25, ConsultScore(s));
        }

        // 専決得点: 野心×規模点/500。X＝今期の支出・B＝起案部署（部署 2）の予算の目安。支出が予算と同じなら規模点 100 で、野心 100 は +20
        [Fact]
        public void DelegatedScore_AmbitiousDeciderLikesBigProposals()
        {
            int Score(int ambition, long spend)
            {
                WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
                DepartmentState d = s.Governance.Departments[1];
                d.BudgetGuide = new Money(1000);
                s.Governance.Departments[1] = d;
                s.Governance.Proposals[0].Forecast.CurrentQuarterSpend = new Money(spend);
                SetOfficer(s, 3, 50, ambition, 0);
                return ProposalDelegation.Score(s, s.Governance.Proposals[0], 3);
            }

            Assert.Equal(Score(0, 1000) + 20, Score(100, 1000));
            Assert.Equal(Score(0, 0), Score(100, 0));          // 支出 0 の案に規模点は無い
            Assert.Equal(Score(0, 1000) + 20, Score(100, 5000)); // 規模点は 100 で止まる
        }

        // 専決得点: −慎重×リスク点/200。予測幅 40 の案で慎重 100 は −20
        [Fact]
        public void DelegatedScore_CautiousDeciderDislikesWideForecasts()
        {
            int Score(int caution, int width)
            {
                WorldState s = DecisionFixture.Create(DecisionFixture.Bit(DepartmentKind.Sales), 2, 1);
                s.Governance.Proposals[0].Forecast.Width = width;
                SetOfficer(s, 3, 50, 0, caution);
                return ProposalDelegation.Score(s, s.Governance.Proposals[0], 3);
            }

            Assert.Equal(Score(0, 40) - 20, Score(100, 40));
            Assert.Equal(Score(0, 0), Score(100, 0));
        }

        // 起案得点: 野心×規模点/500。同じ世界・同じ抽選で野心だけ違う起案者は、規模点の分だけ得点が違う
        [Fact]
        public void DraftScore_AmbitiousDrafterScoresBigProposalsHigher()
        {
            ScoredDraft calm = Draft(1, 0, 0, 0);
            ScoredDraft bold = Draft(1, 0, 100, 0);
            long spend = calm.Proposal.Forecast.CurrentQuarterSpend.Raw;
            Assert.True(spend > 0);
            int scale = (int)System.Math.Min(100L, 100 * spend / SmallBudget);
            Assert.Equal(calm.Score + 100 * scale / 500, bold.Score);
            Assert.True(bold.Score > calm.Score);
        }

        // 起案得点: 忖度の歪みが出た起案は方針の正の成分の重みが 2。F＝5×3×2×w、加点＝0.6F＝18（通常）・36（忖度）
        [Fact]
        public void DraftScore_DeferenceDoublesThePositivePolicyComponent()
        {
            int deferenceSeed = FindSeed(wantDeference: true), plainSeed = FindSeed(wantDeference: false);
            ScoredDraft withoutCard = Draft(deferenceSeed, 0, 0, 0);
            ScoredDraft withCard = Draft(deferenceSeed, 3, 0, 0);
            Assert.Equal(4, withCard.DistortionKind);
            Assert.Equal(withoutCard.Score + 36, withCard.Score);

            ScoredDraft plainWithout = Draft(plainSeed, 0, 0, 0);
            ScoredDraft plainWith = Draft(plainSeed, 3, 0, 0);
            Assert.NotEqual(4, plainWith.DistortionKind);
            Assert.Equal(plainWithout.Score + 18, plainWith.Score);
        }

        private const long SmallBudget = 1000000;

        private static int FindSeed(bool wantDeference)
        {
            for (int seed = 0; ; seed++)
            {
                ulong draw = Rng.Draw((ulong)seed, StreamId.Governance, 1, 1, (int)ProposalKind.CoreRegionAcquisition, 1, 0);
                bool distorted = draw / 100UL % 10000UL < 5000UL; // 分析 0・楽観 100 の起案者の抽選率は 5000bp
                bool deference = distorted && draw % 100UL >= 80;
                if (deference == wantDeference && (wantDeference || !distorted)) return seed;
            }
        }

        private static ScoredDraft Draft(int seed, int cardStrength, int ambition, int caution)
        {
            WorldState s = WorldState.CreateMinimal(seed);
            s.GovernanceMode = GovernanceMode.Ringi;
            s.Tick = new TickIndex(1);
            s.Governance = new GovernanceState { GeneratedThroughTick = new TickIndex(0), NextProposalId = 1, NextProposalSeriesId = 1, RuleVersion = 1 };
            s.N[0] = 1000;
            s.P[0] = new Money(1000);
            s.AdBudget[0] = new Money(300);
            s.Governance.Departments.Add(new DepartmentState { Id = 1, Kind = DepartmentKind.SalesPlanning, LeaderOfficerId = 1, EmployeeCount = 20 * 1000 / ProposalGenerator.DraftPermille(DepartmentKind.SalesPlanning), Morale = 50, BudgetGuide = new Money(SmallBudget) });
            s.Governance.Officers.Add(new OfficerState { Id = 1, DepartmentId = 1, Analysis = 0, Execution = 50, Optimism = 100, Ambition = ambition, Caution = caution, Loyalty = 0 });
            if (cardStrength > 0) AddCard(s, cardStrength);
            List<ScoredDraft> drafts = ProposalGenerator.Drafts(s, null);
            return Assert.Single(drafts, d => d.Proposal.Kind == ProposalKind.CoreRegionAcquisition);
        }
    }
}

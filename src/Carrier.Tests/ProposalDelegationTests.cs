using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 専決（ringi-spec §5・§7.1・§7.2）: 限度額＝表×U×割合、社長留保、改定は次の期から、専決の承認は回覧に載る
    public class ProposalDelegationTests
    {
        private static WorldState AfterQuarters(int seed, int quarters, int executivePct)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            s.Governance.DelegationExecutivePct = executivePct;
            GovernanceFlow.OpenPeriod(s);
            for (int q = 0; q < quarters; q++) s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            return s;
        }

        [Fact]
        public void Initial_PercentsAreTheDefaults_AndExecutiveHasACapexLimit()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            Assert.Equal(ProposalDelegation.InitialChiefPct, s.Governance.DelegationChiefPct);
            Assert.Equal(ProposalDelegation.InitialDirectorPct, s.Governance.DelegationDirectorPct);
            Assert.Equal(ProposalDelegation.InitialExecutivePct, s.Governance.DelegationExecutivePct);
            var p = new ProposalState { Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex } } };
            // 執行役員も始めから専決する（社長に稟議が上がらず回覧も無かった・タスク 20261119-9fdc170f）
            Assert.Equal(ProposalDelegation.CapexLimit(s, OfficerRank.ExecutiveOfficer, ProposalDelegation.InitialExecutivePct), ProposalDelegation.Limit(s, p, OfficerRank.ExecutiveOfficer));
        }

        [Fact]
        public void Limit_IsTheSmallestOverTheBundle_AndPriceIsNotForSectionChiefs()
        {
            WorldState s = AfterQuarters(1, 2, 0);
            // 割合 100%（§7.1 の表どおり）で表の倍数と束の最小を確かめる
            s.Governance.DelegationChiefPct = 100;
            s.Governance.DelegationDirectorPct = 100;
            long u = ProposalDelegation.Unit(s).Raw;
            Assert.True(u > 1);
            var capex = new ProposalState { Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex } } };
            var mixed = new ProposalState { Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex }, new ProposalAction { CommandId = GovernanceConstants.CommandIdSetAdBudget } } };
            var price = new ProposalState { Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdSetPlanPrice } } };
            Assert.Equal(u, ProposalDelegation.Limit(s, capex, OfficerRank.SectionChief).Raw);
            Assert.Equal(u * 5, ProposalDelegation.Limit(s, capex, OfficerRank.Director).Raw);
            Assert.Equal(u * 5 / 10, ProposalDelegation.Limit(s, mixed, OfficerRank.SectionChief).Raw);
            Assert.Equal(0, ProposalDelegation.Limit(s, price, OfficerRank.SectionChief).Raw);
        }

        [Fact]
        public void PendingRevision_TakesEffectNextPeriod_AndRaisesTheRuleVersion()
        {
            WorldState s = AfterQuarters(1, 1, 0);
            int version = s.Governance.RuleVersion;
            ProposalDelegation.SetPending(s.Governance, 100, 100, 100);
            Assert.Equal(0, s.Governance.DelegationExecutivePct);
            s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            Assert.Equal(100, s.Governance.DelegationExecutivePct);
            Assert.Equal(-1, s.Governance.PendingExecutivePct);
            Assert.Equal(version + 1, s.Governance.RuleVersion);
        }

        // 執行役員の枠を広げると、起案した期のうちに専決で決まる稟議が出る（財務の合議が支出にほぼ懸念を付けるので、多くは却下か社長へ上げる）。専決で承認した稟議は専決者の名で回覧に載る
        [Fact]
        public void WideExecutiveLimit_DecidesSomeProposalsAtDrafting_AndApprovedOnesAreCirculated()
        {
            int decided = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                WorldState s = AfterQuarters(seed, 6, 300);
                GovernanceState g = s.Governance;
                foreach (ProposalState p in g.Proposals.Where(x => x.DeciderOfficerId != 0 && x.DecidedTick.Value == x.DraftedTick.Value && x.Version == 1))
                {
                    decided++;
                    Assert.NotEqual(ProposalKind.CapitalRaise, p.Kind);
                    if (p.Status == ProposalStatus.Approved || p.Status == ProposalStatus.Executed)
                        Assert.Contains(g.Circulations, c => c.ProposalId == p.Id && c.OfficerId == p.DeciderOfficerId);
                }
            }
            Assert.True(decided > 0, "執行役員の枠を広げても専決が 1 件も無い");
        }

        [Fact]
        public void Reserved_CapitalRaise_IsNeverDelegated()
        {
            WorldState s = AfterQuarters(1, 1, 1000);
            var p = new ProposalState { Kind = ProposalKind.CapitalRaise, Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdExecuteIpo } } };
            Assert.True(ProposalDelegation.PresidentReserved(s, p));
        }
            // 取締役会の可決は次の期の起案（前の期の経営会議）より後なので、次の期に入ったとき（StartPeriod）に効かせ、社長の机に残る稟議を新しい割合で専決にかけ直す。
        // 結果は、起案の前から同じ割合だった場合に起案の直後の専決で決まる稟議と同じ（同じ期の起案に同じ判断）
        [Fact]
        public void StartPeriod_AppliesThePendingRevision_AndRedecidesLikeTheNewRulesHadBeenInForce()
        {
            // 種 5 の 2 期目は、執行役員を 100% にすると社長の机に残った稟議のうち 1 件以上が専決になる（0＝0 で通らないよう 1 件以上決まる期を含める。件数は専決の線が人で動くので固定しない）
            foreach ((int seed, int quarters) in new[] { (5, 2), (1, 6), (2, 6), (3, 6) })
            {
                WorldState s = AfterQuarters(seed, quarters, 0);
                int version = s.Governance.RuleVersion;
                Assert.Equal(0, ProposalDelegation.StartPeriod(s));
                WorldState expected = s.Clone();
                expected.Governance.DelegationChiefPct = 100;
                expected.Governance.DelegationDirectorPct = 100;
                expected.Governance.DelegationExecutivePct = 100;
                int expectedDecided = ProposalDelegation.Process(expected);
                if (seed == 5) Assert.True(expectedDecided >= 1);
                ProposalDelegation.SetPending(s.Governance, 100, 100, 100);
                Assert.Equal(expectedDecided, ProposalDelegation.StartPeriod(s));
                Assert.Equal(expected.Governance.Proposals.Select(p => (p.Id, p.Status, p.DeciderOfficerId)), s.Governance.Proposals.Select(p => (p.Id, p.Status, p.DeciderOfficerId)));
                Assert.Equal(100, s.Governance.DelegationExecutivePct);
                Assert.Equal(-1, s.Governance.PendingExecutivePct);
                Assert.Equal(version + 1, s.Governance.RuleVersion);
                Assert.Equal(0, ProposalDelegation.StartPeriod(s));
            }
        }

        [Fact]
        public void CapexLimit_MatchesTheLimitOfACapexOnlyProposal()
        {
            WorldState s = AfterQuarters(1, 2, 0);
            var capex = new ProposalState { Actions = { new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex } } };
            Assert.Equal(ProposalDelegation.Limit(s, capex, OfficerRank.Director).Raw, ProposalDelegation.CapexLimit(s, OfficerRank.Director, s.Governance.DelegationDirectorPct).Raw);
            Assert.Equal(ProposalDelegation.Unit(s).Raw * 20 * 30 / 100, ProposalDelegation.CapexLimit(s, OfficerRank.ExecutiveOfficer, 30).Raw);
            Assert.Equal(0, ProposalDelegation.CapexLimit(s, OfficerRank.SectionChief, 0).Raw);
        }

        // 規程の改定の採決は信任だけで決まる（社長は賛成）。信任が反対の線以下の取締役は反対
        [Fact]
        public void RuleRevisionVote_FollowsTrustOnly()
        {
            WorldState s = AfterQuarters(1, 1, 0);
            BoardVoteResult r = BoardVote.TallyRuleRevision(s);
            Assert.True(r.Votes[0]);
            Assert.Equal(BoardVote.Attendees, r.Yes + r.No);
            s.FiscalPlan.PlanInitialized = true;
            for (int d = 0; d < FiscalPlanState.Directors; d++) s.FiscalPlan.DirectorTrust[d] = Fx.FromInt(FiscalPlanParams.TrustAgainst);
            r = BoardVote.TallyRuleRevision(s);
            Assert.Equal(1, r.Yes);
            Assert.False(r.Passed);
            for (int d = 0; d < FiscalPlanState.Directors; d++) s.FiscalPlan.DirectorTrust[d] = Fx.FromInt(FiscalPlanParams.TrustAgainst + 1);
            Assert.True(BoardVote.TallyRuleRevision(s).Passed);
        }

        // PL 裁定: 限度内は得点が却下の線未満で却下・承認の線以上で承認・ほかは差し戻し（線は専決者の慎重さ・分析・傾聴で動く・全員 50 で 0 と −10）。割合 100% の 6 種 × 6 期で差し戻しは限度内の 50% 以下
        [Fact]
        public void Judge_FollowsTheScoreLines_AndReturnsAtMostHalfWithinTheLimit()
        {
            int judged = 0, returned = 0, moved = 0;
            foreach (int seed in new[] { 1, 2, 3, 4, 5, 6 })
            {
                // 初期の割合で 6 期回して机に残った稟議を、割合 100% の限度で判定する（PL の受け入れ条件と同じ標本）
                WorldState s = AfterQuarters(seed, 6, 0);
                s.Governance.DelegationChiefPct = 100;
                s.Governance.DelegationDirectorPct = 100;
                s.Governance.DelegationExecutivePct = 100;
                foreach (ProposalState p in s.Governance.Proposals.Where(x => x.Status == ProposalStatus.Consulted).ToList())
                {
                    if (ProposalDelegation.PresidentReserved(s, p)) continue;
                    int decider = ProposalDelegation.Decider(s, p);
                    if (decider == 0) continue;
                    int score = ProposalDelegation.Score(s, p, decider);
                    OfficerState o = s.Governance.Officers.First(x => x.Id == decider);
                    ProposalDecisionKind expected = score * 50 < ProposalDelegation.RejectLineFiftieths(o) ? ProposalDecisionKind.Rejected : score * 50 >= ProposalDelegation.ApproveLineFiftieths(o) ? ProposalDecisionKind.Approved : ProposalDecisionKind.Returned;
                    ProposalDecisionKind kind = ProposalDelegation.Judge(s, p, decider);
                    Assert.Equal(expected, kind);
                    judged++;
                    if (kind == ProposalDecisionKind.Returned) returned++;
                    if (ProposalDelegation.ApproveLineFiftieths(o) != 0) moved++;
                }
            }
            Assert.True(judged >= 40, "限度内が " + judged + " 件");
            Assert.True(returned * 2 <= judged, "差し戻し " + returned + " / " + judged);
            // 線が 0 から動いた専決者の判定が標本に入っている（境界の包含は DelegationLineTests）
            Assert.True(moved > 0, "線の動いた判定が " + moved + " 件");
        }

        // 専決の承認は専決者の名で社長へ回覧される（回覧の役員＝専決者・§5.2）
        [Fact]
        public void DelegatedApproval_ReachesThePresidentAsACirculation()
        {
            // 束（32 点の 8）で 1 件の額が大きくなり、種によっては専決の線の内に入る案が無いので、専決が出る種を探す
            WorldState s = null;
            for (int seed = 1; seed <= 8 && s == null; seed++)
            {
                WorldState w = AfterQuarters(seed, 6, 0);
                w.Governance.DelegationChiefPct = 100;
                w.Governance.DelegationDirectorPct = 100;
                w.Governance.DelegationExecutivePct = 100;
                int before = w.Governance.Circulations.Count;
                ProposalDelegation.Process(w);
                if (w.Governance.Circulations.Count > before) s = w;
            }

            Assert.NotNull(s);
            foreach (CirculationState c in s.Governance.Circulations)
                Assert.Contains(s.Governance.Proposals, p => p.Id == c.ProposalId && p.DeciderOfficerId == c.OfficerId);
        }
    }
}

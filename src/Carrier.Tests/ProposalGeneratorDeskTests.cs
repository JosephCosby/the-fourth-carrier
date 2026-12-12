using System.Linq;
using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Rng;
using Xunit;

namespace Carrier.Tests
{
    // 起案の机の規則（ringi-spec §2.2 の手順 6 と、追加 6 種の「地域ごとに 1 件・似た案は 1 件」）。
    public class ProposalGeneratorDeskTests
    {
        // 起案得点は §2.4 の式で負にもなり、符号で候補を除かない（PL 裁定 pl-k29 の 1）。各部署は候補を得点の順に作業点の範囲で採るので、
        // 採った稟議は部署ごとに得点の上から連続する（負の候補が上にあれば負でも採る）
        [Fact]
        public void DraftsAreAdoptedInScoreOrderPerDepartment_WithNegativeScoresNotFilteredOut()
        {
            int negative = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                WorldState s = GovernanceAlphaKindsTests.Opened(seed, false);
                List<ScoredDraft> drafts = ProposalGenerator.Drafts(s, ProposalEstimator.Default);
                ProposalGenerator.Generate(s, ProposalEstimator.Default);
                foreach (ScoredDraft d in drafts) if (d.Score < 0) negative++;
                var adoptedPerDept = new Dictionary<int, int>();
                foreach (ProposalState p in s.Governance.Proposals) adoptedPerDept[p.LeadDepartmentId] = adoptedPerDept.TryGetValue(p.LeadDepartmentId, out int n) ? n + 1 : 1;
                foreach (KeyValuePair<int, int> kv in adoptedPerDept)
                {
                    List<ScoredDraft> mine = drafts.FindAll(d => d.Proposal.LeadDepartmentId == kv.Key);
                    for (int i = 0; i < kv.Value; i++)
                    {
                        ScoredDraft d = mine[i];
                        Assert.True(s.Governance.Proposals.Exists(p => p.Kind == d.Proposal.Kind && p.RegionId == d.Proposal.RegionId && p.LeadDepartmentId == kv.Key && p.Forecast.ShareDeltaBp == d.Proposal.Forecast.ShareDeltaBp), "seed " + seed + " dept " + kv.Key + " #" + i);
                    }
                }
            }
            Assert.True(negative > 0);
        }

        // 設備＋広告の型（エリア獲得・圏外の拡大）は、標準も組合せ不良の逆転後も広告の増分が 1 件の幅に収まり、始まりの世界で圏外の拡大も作れる（PL 裁定 answer-v3 の C'・answer-v4）
        // 広告の増分は 1 件の幅 50bp（規模過大の歪みは 1.5 倍で 75bp まで）。組合せ不良の歪みは広告の設定を標準＋100bp にする（タスク 20261116-55a8f399・answer-combo の Y1-2）
        private static bool AdStepOk(ProposalAction a)
            => (a.RateBp - a.Quantity >= 0 && a.RateBp - a.Quantity <= 75)
               || (a.RateBp - a.Quantity >= 100 && a.RateBp - a.Quantity <= 175);

        [Fact]
        public void SplitKinds_KeepTheAdStepWithinTheLimit_AndOutOfCoverageIsDrafted()
        {
            int split = 0;
            bool outOfCoverage = false;
            for (int seed = 1; seed <= 4; seed++)
            {
                WorldState s = GovernanceAlphaKindsTests.Opened(seed, false);
                foreach (ScoredDraft d in ProposalGenerator.Drafts(s, ProposalEstimator.Default))
                {
                    if (d.Proposal.Kind != ProposalKind.CoreRegionAcquisition && d.Proposal.Kind != ProposalKind.OutOfCoverageExpansion) continue;
                    split++;
                    if (d.Proposal.Kind == ProposalKind.OutOfCoverageExpansion) outOfCoverage = true;
                    foreach (ProposalAction a in d.Proposal.Actions)
                        if (a.CommandId == GovernanceConstants.CommandIdSetAdBudget) Assert.True(AdStepOk(a), $"広告 {a.Quantity}→{a.RateBp}"); // StarterTemplates.MaxAdStepBp
                }
            }
            Assert.True(split > 0);
            Assert.True(outOfCoverage);
        }

        // 地域シェアの二段の目標（PL 裁定 answer-v6 の H1）: 15% までは今の傾き、15〜25% はその 1/5、25% 以上は 0
        [Theory]
        [InlineData(0, 85)]
        [InlineData(1499, 11)]
        [InlineData(1500, 10)]
        [InlineData(2000, 5)]
        [InlineData(2499, 1)]
        [InlineData(2500, 0)]
        [InlineData(4000, 0)]
        public void ShareNeed_IsTwoTiered(long shareBp, int need) => Assert.Equal(need, ProposalGenerator.ShareNeed(shareBp));

        // 人事の稟議（採用・研修・職場の更新）の真の見込みに、対象部署の 4 期の士気の差が入る（54 点の 102）。人事以外の型の真の士気は 0 のまま
        [Fact]
        public void OrganizationDrafts_ForecastMoraleGain()
        {
            int organization = 0, raised = 0;
            // 声は部署の期ごとの変化（OrganizationStep）で育つので、期の確定を何期か回した世界で読む
            for (int seed = 1; seed <= 3 && raised == 0; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                for (int q = 0; q < 8 && raised == 0; q++)
                {
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                foreach (ScoredDraft d in ProposalGenerator.Drafts(s, ProposalEstimator.Default))
                {
                    if (d.Truth == null) continue;
                    if (!OrganizationStep.IsOrganizationKind(d.Proposal.Kind)) { Assert.Equal(0, d.Truth.Value.MoraleDelta); continue; }
                    organization++;
                    Assert.True(d.Truth.Value.MoraleDelta >= 0, d.Proposal.Kind + " " + d.Truth.Value.MoraleDelta);
                    if (d.Truth.Value.MoraleDelta > 0) raised++;
                }
                }
            }
            Assert.True(organization > 0);
            Assert.True(raised > 0);
        }

        // 追加 6 種は原則地域ごと。地域だけ違う似た案（型・部署・客層が同じで必要度の差が 1.2 倍以内）は 1 件の稟議に束ねる（32 点の 8・PL 案 4fa283bc の 3）。
        // 束の中で同じ料金の枠を 2 度変えず、束の広告は 1 本で 1 件の幅に収まり、料金の向きは型どおり（対象誤認の歪みは別の稟議と地域が重なってよい）
        [Fact]
        public void AlphaKinds_AreRegional_SimilarOnesAreBundled_AndSameKindNeverMixesDirections()
        {
            var kinds = new HashSet<ProposalKind>
            {
                ProposalKind.LowPriceService, ProposalKind.ValueUpgrade, ProposalKind.CompetitorCounter,
                ProposalKind.OutOfCoverageExpansion, ProposalKind.ChurnPrevention, ProposalKind.CapitalRaise,
            };
            bool sawBundle = false;
            for (int seed = 1; seed <= 12; seed++)
            {
                WorldState s = GovernanceAlphaKindsTests.Opened(seed, true);
                ProposalGenerator.Generate(s);
                foreach (ProposalState p in s.Governance.Proposals)
                {
                    if (!kinds.Contains(p.Kind)) continue;
                    List<int> regions = ProposalGenerator.BundleRegions(p);
                    if (regions.Count > 1) sawBundle = true;
                    var cells = new HashSet<long>();
                    foreach (ProposalAction a in p.Actions) if (a.CommandId == 3) Assert.True(cells.Add(a.Target0 * 16L + a.Target1), "seed " + seed + " " + p.Kind + " cell twice");
                    Assert.True(p.Actions.FindAll(a => a.CommandId == GovernanceConstants.CommandIdSetAdBudget).Count <= 1, "seed " + seed + " " + p.Kind);
                    foreach (ProposalAction a in p.Actions)
                    {
                        if (a.CommandId == GovernanceConstants.CommandIdSetAdBudget) Assert.True(AdStepOk(a), $"seed {seed} {p.Kind} 広告 {a.Quantity}→{a.RateBp}");
                        if (a.CommandId != 3) continue;
                        long current = s.P[WorldState.IdxCMS(0, a.Target0, a.Target1)].Raw;
                        if (p.Kind == ProposalKind.ValueUpgrade) Assert.True(a.Amount.Raw > current, "seed " + seed + " " + p.Kind);
                        else Assert.True(a.Amount.Raw < current, "seed " + seed + " " + p.Kind);
                    }
                }
            }

            Assert.True(sawBundle);
        }

        // 期末の実行は束ごと全部か無し（54 点の 116）: 束の命令の 1 本が拒否されたら、束の他の命令（広告）も世界に効かない
        [Fact]
        public void RejectedCommandInABundle_RollsBackTheWholeBundle()
        {
            WorldState s = GovernanceScenario.Start(1);
            // 取締役会に回らない（承認がその期に実行される）大きさの束を選ぶ。最初の 1 件は、地方の指定の地域の案を作らなくなった後は取締役会待ちの混雑の解消になった
            ProposalState p = GovernanceScenario.Open(s).FindAll(x => x.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex) && x.Actions.Exists(a => a.CommandId == GovernanceConstants.CommandIdSetAdBudget))
                .OrderBy(x => x.Actions.Where(a => a.CommandId == GovernanceConstants.CommandIdPlaceCapex).Sum(a => a.Amount.Raw)).FirstOrDefault();
            Assert.NotNull(p);
            GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
            s.Licenses.Clear(); // 免許を外すと設備の発注は Tick.Run が拒否する（実行前の検証は免許の無い世界に当てない・StarterTemplates.IsFullWorld）。広告の設定は通る
            WorldState idle = Carrier.Core.TickPipeline.Tick.Run(s, GovernanceScenario.NoCommands).Next;
            var r = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands);
            ProposalState done = r.Next.Governance.Proposals.Find(x => x.Id == p.Id);
            Assert.Equal(ProposalStatus.Returned, done.Status);
            Assert.Equal(GovernanceFlow.ReasonRejectedByTick, done.ReturnReasonCardId);
            Assert.Equal(idle.AdBudget[0].Raw, r.Next.AdBudget[0].Raw);
            Assert.Equal(idle.CapexOrders.Count, r.Next.CapexOrders.Count);
        }    }
}

using System;
using System.Linq;
using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    // 固定の操作シナリオ（各期、出た提案を承認・却下を交互に終結）で 50 シード × 8 期を回す。
    public class GovernanceAlphaScenarioTests
    {
        private static long[] Vector(ProposalForecast f)
        {
            return new[] { (long)f.ShareDeltaBp, f.QualityDelta, f.CashFlowDelta.Raw, f.FixedCostDelta.Raw, (long)f.ProfitMarginDeltaBp };
        }

        // 許容幅 ε は 1 点相当（ringi-spec §2.4 の 10 点相当の 1/10）: シェア 5bp・品質 1・営業 CF と現金余力は前期売上の 0.1%・利益率 10bp。
        private static bool Dominates(long[] a, long[] b, long[] eps)
        {
            bool strict = false;
            for (int k = 0; k < a.Length; k++)
            {
                if (a[k] < b[k] - eps[k]) return false;
                if (a[k] > b[k] + eps[k]) strict = true;
            }
            return strict;
        }

        [Fact]
        public void EightPeriods_50Seeds_NewCountKindsTradeoffsAndDominance()
        {
            var kinds = new HashSet<ProposalKind>();
            long pairs = 0, dominated = 0, proposals = 0, withoutBenefit = 0;
            int minNew = int.MaxValue, maxNew = 0;
            var noBenefitKinds = new List<string>();
            for (int seed = 1; seed <= 50; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed);
                for (int period = 1; period <= 8; period++)
                {
                    List<ProposalState> fresh = GovernanceScenario.NewThisPeriod(s);
                    minNew = Math.Min(minNew, fresh.Count);
                    maxNew = Math.Max(maxNew, fresh.Count);
                    // 画面に残る未終結件数は、その期に出た件数と同じ（前の期の案は全部終結している）。
                    // 訂正稟議（§6.2・空束）は別の起案原因、決裁の確認で見つかった誤りの新版（§6.4）は前の期から持ち越す。どちらもこの期の起案の数に入れない
                    // 専決で決まった案は机に残らず、専決者の確認で見つかった誤りは同じ期に新版になる（§6.4）ので、件数でなく系列で比べる
                    var freshSeries = new HashSet<int>(fresh.Select(p => p.SeriesId));
                    Assert.All(GovernanceScenario.Open(s).Where(p => p.Purpose == ProposalPurpose.New && p.DraftedTick.Value == s.Tick.Value), p => Assert.Contains(p.SeriesId, freshSeries));
                    ProposalForecast[] truth = ProposalEstimator.Default.Estimate(s, fresh);
                    long revenue = Math.Max(1, Carrier.Core.Economy.Sr.Read(s, Carrier.Core.Economy.Sr.C7_Revenue, 1));
                    long[] eps = { 5, 1, revenue / 1000, revenue / 1000, 10 };
                    for (int i = 0; i < fresh.Count; i++)
                    {
                        kinds.Add(fresh[i].Kind);
                        // 人事の稟議（採用・研修・職場の更新）の得る物は部署の人数・研修・老朽、任命（部長の増員・課長の中途採用）は審査の処理能力で、この見込みの 5 軸（シェア・品質・営業 CF・現金余力・利益率）の外（core-proposal-generator.md 検査①）
                        if (OrganizationStep.IsOrganizationKind(fresh[i].Kind) || AppointBundle.IsAppointKind(fresh[i].Kind)) continue;
                        proposals++;
                        bool benefit = Array.Exists(Vector(truth[i]), v => v > 0);
                        if (!benefit) { withoutBenefit++; noBenefitKinds.Add(fresh[i].Kind + ":" + string.Join(",", Vector(truth[i]))); }
                        for (int j = i + 1; j < fresh.Count; j++)
                        {
                            if (OrganizationStep.IsOrganizationKind(fresh[j].Kind) || AppointBundle.IsAppointKind(fresh[j].Kind)) continue;
                            pairs++;
                            if (Dominates(Vector(truth[i]), Vector(truth[j]), eps) || Dominates(Vector(truth[j]), Vector(truth[i]), eps)) dominated++;
                        }
                    }
                    GovernanceScenario.DecideAlternately(s);
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                }
            }
            // 下限 1: 隠れた誤りの差し戻し（§6.4）が起案点を使い、足りなければ借越で返すまで部署の新規を止め（54 点の 105）、地域だけ違う似た案は 1 件の束にまとまる（32 点の 8）。上限は変わらない
            Assert.InRange(minNew, 1, 8);
            // 上限: 営業企画の起案を 300‰ に増やした（稟議が少ない・タスク 20261119-9fdc170f）ので 50 シードの最大は 10 件
            Assert.InRange(maxNew, 3, 12);
            Assert.True(kinds.Count >= 3, "kinds " + kinds.Count);
            // 上限は 1% → 2%。1 ティックの流入に区分の人口の 2.0pt の上限を付けた（SubscriberChoice.MaxGainBp・タスク 20261126-2bfa2d83）ので、
            // 1 期の見込みでシェアの伸びが上限に当たって 0 に丸まる地域の獲得の案が少し増えた（実測 32/2339＝1.4%）
            Assert.True(withoutBenefit * 100 <= proposals * 2, "no benefit " + withoutBenefit + "/" + proposals + " " + string.Join(" ", noBenefitKinds.GetRange(0, Math.Min(12, noBenefitKinds.Count))));
            // 支配される組は 20% まで。追加 6 種は地域ごとに出し、1.2 倍の外の同じ型の別地域の案は同じ期に並ぶ（32 点の 8）ので、束を入れた後の実測 529/2996＝17.7%（PL 裁定）
            // 上限は 20% → 30%。1 ティックの流入の上限（SubscriberChoice.MaxGainBp・2bfa2d83）で 1 期の見込みのシェアの伸びが上限にそろい、シェアで差が付かない組が増えた（実測 1627/6135＝26.5%）
            Assert.True(dominated * 100 <= pairs * 30, "dominated " + dominated + "/" + pairs);
        }

        [Fact]
        public void SameSeedAndSameOperations_GiveTheSameProposals()
        {
            byte[] first = Run(9);
            Assert.Equal(first, Run(9));
            Assert.NotEqual(first, Run(10));
        }

        private static byte[] Run(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed);
            for (int period = 1; period <= 3; period++)
            {
                GovernanceScenario.DecideAlternately(s);
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
            }
            return Serializer.ToCanonicalBytes(s);
        }

        [Fact]
        public void UndecidedProposals_StopNewOnesOfTheSameKind()
        {
            WorldState s = GovernanceScenario.Start(11);
            // 何も決裁せず（保留と同じく未終結のまま）期を重ねる: 未終結案と同じ部署・種類・区分・地域の組は再起案されない（ProposalGenerator.AddCandidate）。
            // 件数の減りでは見ない（型 7 が顧客の信号で起案されるようになり、期ごとの件数は市場の状態で増減する）
            int first = GovernanceScenario.NewThisPeriod(s).Count;
            Assert.True(first >= 3);
            var open = new System.Collections.Generic.HashSet<(int, ProposalKind, int, int)>();
            foreach (var p in GovernanceScenario.Open(s)) open.Add((p.LeadDepartmentId, p.Kind, p.SegmentId, p.RegionId));
            for (int period = 1; period <= 4; period++)
            {
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                foreach (var p in GovernanceScenario.NewThisPeriod(s))
                    if (p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted) Assert.True(open.Add((p.LeadDepartmentId, p.Kind, p.SegmentId, p.RegionId)), "未終結の組 " + p.Kind + "@" + p.RegionId + " が期 " + period + " に再起案された");
            }
        }
    }
}

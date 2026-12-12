using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 組合せ不良（DistortionKind 3）の損の回帰（PL 裁定 answer-combo の Y2 の単体・タスク 20261116-06849b1e）。
    // 標準束の広告の設定に 100bp を足すと会社得点が 5 以上下がる（損）ことと、歪み 3 の広告の設定の決めを固定する。
    public class ComboDistortionTests
    {
        // 標準束（歪める前）: Standard があればそれ。Standard が無いときは歪みが 0 の束だけ束そのものを使い、歪んだ束は読まない
        private static ProposalState? BaseOf(ScoredDraft d)
        {
            if (d.Standard != null) return d.Standard;
            return d.DistortionKind == 0 ? d.Proposal : null;
        }

        // Estimator に渡す束の写し（ProposalEstimator.Reforecast と同じ形）。広告の行の設定だけを delta 足す
        private static ProposalState WithAdRateDelta(ProposalState b, int delta) => new ProposalState
        {
            Kind = b.Kind,
            RegionId = b.RegionId,
            SegmentId = b.SegmentId,
            LeadDepartmentId = b.LeadDepartmentId,
            DrafterOfficerId = b.DrafterOfficerId,
            Actions = b.Actions.Select(a =>
            {
                if (a.CommandId == GovernanceConstants.CommandIdSetAdBudget) a.RateBp += delta;
                return a;
            }).ToList(),
        };

        [Fact]
        public void StandardBundle_BeatsStandardPlus100BpAdRate_ByFivePointsInEachKind()
        {
            var rows = new List<(int Seed, ProposalKind Kind, int GStandard, int GPlus)>();
            for (int seed = 1; seed <= 4; seed++)
            {
                WorldState s = GovernanceAlphaKindsTests.Opened(seed, false);
                Money revenue = new Money(Sr.Read(s, Sr.C7_Revenue, 1));
                var taken = new HashSet<ProposalKind>();
                foreach (ScoredDraft d in ProposalGenerator.Drafts(s, ProposalEstimator.Default))
                {
                    ProposalState? b = BaseOf(d);
                    if (b == null) continue;
                    if (b.Actions.All(a => a.CommandId != GovernanceConstants.CommandIdSetAdBudget)) continue;
                    // 同じ世界では型ごとに 1 束（型ごとの 1 つ）
                    if (!taken.Add(b.Kind)) continue;

                    ProposalState standard = WithAdRateDelta(b, 0);
                    ProposalState plus = WithAdRateDelta(b, 100);
                    ProposalForecast[] t = ProposalEstimator.Default.Estimate(s, new[] { standard, plus });
                    rows.Add((seed, b.Kind, ProposalGenerator.CompanyScoreOf(t[0], revenue), ProposalGenerator.CompanyScoreOf(t[1], revenue)));
                }
            }

            foreach (var r in rows) Console.WriteLine($"seed {r.Seed} {r.Kind} 標準 {r.GStandard} − 標準+100bp {r.GPlus} = {r.GStandard - r.GPlus}");
            Assert.NotEmpty(rows);
            var shortRows = rows.Where(r => r.GStandard - r.GPlus < 5).Select(r => $"seed {r.Seed} {r.Kind} 差 {r.GStandard - r.GPlus}").ToList();
            Assert.True(shortRows.Count == 0, "標準と標準+100bp の差が 5 未満: " + string.Join("; ", shortRows));
        }

        [Fact]
        public void DistortionKind3_SetsAdRateToStandardPlus100Bp_ForEveryKind()
        {
            int acquisitionRows = 0, otherRows = 0;
            for (int seed = 1; seed <= 4; seed++)
            {
                WorldState s = GovernanceAlphaKindsTests.Opened(seed, false);
                foreach (ScoredDraft d in ProposalGenerator.Drafts(s, ProposalEstimator.Default))
                {
                    if (d.DistortionKind != 3 || d.Standard == null) continue;
                    // 借入だけ（LiquidityDefense）は広告の行を変えない枝（ProposalGenerator.Distort）
                    if (d.Proposal.Kind == ProposalKind.LiquidityDefense) continue;

                    // Distort は標準の束の行を順に書き換えるので、行は番号で対応する
                    Assert.Equal(d.Standard.Actions.Count, d.Proposal.Actions.Count);
                    for (int i = 0; i < d.Proposal.Actions.Count; i++)
                    {
                        ProposalAction std = d.Standard.Actions[i];
                        if (std.CommandId != GovernanceConstants.CommandIdSetAdBudget) continue;
                        ProposalAction got = d.Proposal.Actions[i];
                        bool acquisition = d.Proposal.Kind == ProposalKind.CoreRegionAcquisition;
                        int expected = std.RateBp + 100;
                        Assert.True(got.RateBp == expected, $"seed {seed} {d.Proposal.Kind} 行 {i}: 広告 {got.RateBp}bp・期待 {expected}bp（標準 {std.RateBp}bp）");
                        if (acquisition) acquisitionRows++; else otherRows++;
                    }
                }
            }

            Console.WriteLine($"歪み 3 の広告の行: 獲得強化 {acquisitionRows}・ほかの型 {otherRows}");
            Assert.True(acquisitionRows + otherRows > 0, "歪み 3 の広告の行が 1 件も無い（試験が空で通ってしまう）");
        }
    }
}

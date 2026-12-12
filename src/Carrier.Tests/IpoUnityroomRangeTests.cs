using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// unityroom 版（16 期）の上場の範囲（PL 裁定 answer-ipo の I1・タスク 20261116-18fae4d2）。
    /// 本番の始まりではプールが上場に要る額の 5〜11 分の 1 なので、16 期の間は上場の稟議が起案されず上場もしない（成立させる設計は台帳 0161b452 の k35）
    /// </summary>
    public sealed class IpoUnityroomRangeTests
    {
        [Theory]
        [InlineData(1)]
        [InlineData(2)]
        [InlineData(6)]
        public void SixteenPeriods_AllApproved_NoIpoProposal_AndNotListed(int seed)
        {
            WorldState s = GovernanceScenario.Start(seed, open: false);
            ShortTerm.PrepareShowcase(s);   // unityroom 版の始まり（GameRun が呼ぶ）
            GovernanceFlow.OpenPeriod(s);
            for (int period = 1; period <= 16; period++)
            {
                Assert.DoesNotContain(s.Governance.Proposals, p => p.Kind == ProposalKind.CapitalRaise);
                foreach (ProposalState p in GovernanceScenario.Open(s)) GovernanceScenario.Decide(s, p, ProposalDecisionKind.Approved);
                s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                // 取締役会に付議された稟議（総資産の 1% 超）は、遊びでは次の取締役会で採決される。可決で解いて実行させる（解かないと設備投資が実行されず現金が積み上がる）
                foreach (ProposalDecisionState d in s.Governance.DecisionStates.FindAll(x => x.Kind == ProposalDecisionKind.WaitingBoard)) GovernanceFlow.ResolveBoard(s, d.ProposalId, true);
            }
            // 16 期を閉じた後（期 17 の頭）の上場の稟議は確かめない。EA では期 17 から上場の稟議が出るのが狙い（IPO の φ_min 25%・20261209-dcd364c5）で、16 期の版は 16 期で終わる
            Assert.Null(s.ListedSince);
        }

        // 営業外の出入りが無い年度は、NetIncome4（EBIT の 4 期 − 利息の 4 期 を税引後）が当期純利益の 4 期の和と一致する（seed 1 は t＝18 から課徴金が入る）。
        // 法人税は年度の最後の期にまとめて払うので、年度末の期に終わる 4 期の窓で、黒字で繰越欠損金を使っていない年度だけ比べる
        [Fact]
        public void NetIncome4_MatchesFourTickNetIncome_WhenNoNonOperatingItems()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            var ni = new List<long>();
            int compared = 0;
            for (int t = 0; t < 17; t++)   // 期 17 まで（期 18 から課徴金が入る）
            {
                long carryBefore = s.TaxLossCarry[0].Raw;
                var ctx = new TickCtx { S = s.Clone(), Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = Array.Empty<ICommand>() };
                Tick.RunOn(ctx);
                s = ctx.S;
                ni.Add(ctx.NetIncomeByCompany[0].Raw);
                if (ni.Count < 8) continue;   // 始まりの 4 期の助走を過ぎてから比べる
                bool yearEnd = (t + 1) % 4 == 0;
                if (!yearEnd || s.PlAcc[ChartOfAccounts.PlIndex(Account.P19_IncomeTax)].Raw <= 0 || carryBefore != 0 || s.TaxLossCarry[0].Raw != 0) continue;
                compared++;
                long sum4 = ni[^1] + ni[^2] + ni[^3] + ni[^4];
                long diff = Math.Abs(IpoWiring.NetIncome4Of(s, 0).Raw - sum4);   // 税の切り捨ての差だけ（数 CU まで）
                Assert.True(diff <= 4, $"t={s.Tick.Value}: NetIncome4={IpoWiring.NetIncome4Of(s, 0).Raw} 4 期の純利益={sum4}");
            }
            Assert.True(compared >= 1, "比べた窓が " + compared);
        }
    }
}

using System.Linq;
using System;
using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>ゲーム全体のリアリティの直し（unityroom 版の 10 件・判断 20261126-3806f99f）の試験。根拠は research/realism-*.md。</summary>
    public sealed class RealismFix2Tests
    {
        // ── 3: 法人税は年度で計算し、赤字を繰り越して引く ─────────────────────
        private static Money[] Pl(long pretax)
        {
            var pl = new Money[Dim.Companies * Dim.PlItems];
            pl[ChartOfAccounts.PlIndex(Account.P01_Revenue)] = new Money(-pretax);   // 借方正なので利益は負
            return pl;
        }

        // 4 期ぶんを順に流して、各期に払った法人税（正）を返す。pretaxByTick は期ごとの税引前
        private static long[] RunTax(WorldState s, int firstTick, params long[] pretaxByTick)
        {
            var paid = new long[pretaxByTick.Length];
            for (int i = 0; i < pretaxByTick.Length; i++)
            {
                s.Tick = new TickIndex(firstTick + i);
                var buf = new LedgerBuffer();
                BusinessEconomy.CorporateTax(s, buf, Pl(pretaxByTick[i]));
                paid[i] = -M3Fixture.CashSum(buf, FsCode.S8).Raw;
            }
            return paid;
        }

        private static WorldState OneCompany(bool listed)
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.CompaniesArr[0].Active = true;
            s.CompaniesArr[0].Listed = listed;
            return s;
        }

        [Fact]
        public void Tax_IsComputedOnTheYear_AQuarterOfLossOffsetsTheOthers()
        {
            WorldState s = OneCompany(false);
            long[] paid = RunTax(s, 0, 100_000, 100_000, 100_000, -300_000);   // 年では 0
            long tau = EconParams.CorporateTaxNum(s.Regime);
            // 期ごとに年初からの所得の税の増分を計上し、赤字の期は同じ年の中で戻す。年の合計は 0
            Assert.Equal(new long[] { 100_000 * tau / 100, 100_000 * tau / 100, 100_000 * tau / 100, -300_000 * tau / 100 }, paid);
            Assert.Equal(0, paid.Sum());
            Assert.Equal(0, s.TaxLossCarry[0].Raw);
            Assert.Equal(0, s.TaxYtd[0].Raw);
        }

        [Fact]
        public void Tax_IsSpreadOverTheQuarters_AndSumsToTheYearsTaxableIncome()
        {
            WorldState s = OneCompany(false);
            long[] paid = RunTax(s, 0, 100_000, 100_000, 100_000, 100_000);
            long tau = EconParams.CorporateTaxNum(s.Regime);
            Assert.Equal(new long[] { 100_000 * tau / 100, 100_000 * tau / 100, 100_000 * tau / 100, 100_000 * tau / 100 }, paid);
            Assert.Equal(400_000 * tau / 100, paid.Sum());
        }

        [Fact]
        public void Tax_LossYearIsCarriedForward_UnlistedDeductsAll_ListedDeductsHalf()
        {
            long tau = EconParams.CorporateTaxNum(Regime.IND);
            foreach (bool listed in new[] { false, true })
            {
                WorldState s = OneCompany(listed);
                s.Regime = Regime.IND;
                RunTax(s, 0, -100_000, -100_000, -100_000, -100_000);   // 欠損 400,000 を繰り越す
                Assert.Equal(400_000, s.TaxLossCarry[0].Raw);
                long[] paid = RunTax(s, 4, 100_000, 100_000, 100_000, 100_000);   // 所得 400,000
                // 上場前は所得の 100%（400,000）まで控除して 0・上場後は 50%（200,000）まで控除して残り 200,000 に課税
                long expectedTax = listed ? 200_000 * tau / 100 : 0;
                Assert.Equal(expectedTax, paid.Sum());
                Assert.Equal(listed ? 200_000 : 0, s.TaxLossCarry[0].Raw);
            }
        }

        // ── 5: 格付ごとの上乗せ金利 ───────────────────────────────────────────
        [Fact]
        public void Spread_FollowsDamodaranSyntheticRatings_AndStaysBelowTheDefaultLateRate()
        {
            Assert.Equal(111, EconParams.SpreadByRatingBps(Rating.BBB));
            Assert.Equal(321, EconParams.SpreadByRatingBps(Rating.B));
            Assert.Equal(885, EconParams.SpreadByRatingBps(Rating.CCC));
            long prev = -1;
            foreach (Rating r in new[] { Rating.AAA, Rating.AA, Rating.A, Rating.BBB, Rating.BB, Rating.B, Rating.CCC })
            {
                long sb = EconParams.SpreadByRatingBps(r);
                Assert.True(sb > prev, $"{r} の上乗せが単調でない");
                prev = sb;
            }
            Assert.True(EconParams.SpreadMaxBps <= EconParams.DefaultLateRateBps);
            Assert.True(EconParams.SpreadByRatingBps(Rating.CCC) < EconParams.SpreadMaxBps);
        }

        // ── 10: 取締役会に付議する基準 ─────────────────────────────────────────
        private static ProposalState Proposal(ProposalKind kind, params ProposalAction[] actions)
            => new ProposalState { Kind = kind, Actions = new List<ProposalAction>(actions) };

        private static ProposalAction Act(int commandId, long amount)
            => new ProposalAction { CommandId = commandId, Amount = new Money(amount) };

        [Fact]
        public void BoardMatter_InvestmentBorrowingAndDisposalOverOnePercentOfAssets()
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(1_000_000);
            Assert.Equal(1_000_000, PoolPositionLimits.TotalAssets(s, 0).Raw);

            int capex = GovernanceConstants.CommandIdPlaceCapex, loan = GovernanceConstants.CommandIdDrawOrRepayLoan, bond = GovernanceConstants.CommandIdTradeGovBond;
            Assert.False(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.CoreRegionAcquisition, Act(capex, 10_000))), "ちょうど 1% は超えない");
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.CoreRegionAcquisition, Act(capex, 10_001))));
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.ValueUpgrade, Act(loan, 50_000))));
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.ValueUpgrade, Act(bond, 50_000))));
            // 複数の行は合計で見る
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.CoreRegionAcquisition, Act(capex, 6_000), Act(capex, 6_000))));
            // 料金や広告だけの稟議は金額によらず取締役会に回さない
            Assert.False(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.LowPriceService, Act(GovernanceConstants.CommandIdSetPlanPrice, 900_000))));
            // 資金繰りの防衛の借入・国債は従来どおり全件
            Assert.True(ProposalPresidentDecision.IsBoardMatter(s, Proposal(ProposalKind.LiquidityDefense, Act(loan, 1))));
        }

        // ── 1: 課徴金は売上の 0.1〜1% の帯 ────────────────────────────────────
        [Fact]
        public void Fine_BaseRateAndTheHeaviestCase_StayInsideOnePercentOfRevenue()
        {
            // 基準 0.35% × ψ_fine（最大 1.4）× 加重 2 ＝ 0.98%
            long worst = Carrier.Core.Law.LawParams.FineBaseBp * 14_000 * Carrier.Core.Law.LawParams.FineAggravatedMultiple;
            Assert.True(worst < 1_000_000, "加重の最大が売上の 1%（bp×bp で 1,000,000）を超えた");
            Assert.True(Carrier.Core.Law.LawParams.FineBaseBp * 8_000 >= 10L * 10_000, "軽い側が売上の 0.1% を下回った");
        }
    }
}

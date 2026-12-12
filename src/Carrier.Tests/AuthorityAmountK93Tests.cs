using System.Collections.Generic;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    // 専決の判定額と社長留保（ringi-spec §7.1・core-decision-service.md の境界と共通規則）。k93・20261209-8a5e11ed
    // 判定額＝4 期の追加支出（広告の増額を含む）＋値下げの 4 期の減収＋新規借入・国債の元本。売却・借入収入や値上げ・増収で相殺しない
    public class AuthorityAmountK93Tests
    {
        // G-02: 増資（型 24・命令 IssueEquity／ProposeAuthorizedCapital）は社長留保。直す前は課長・部長の専決に落ちる
        [Theory]
        [InlineData(GovernanceConstants.CommandIdIssueEquity)]
        [InlineData(GovernanceConstants.CommandIdProposeAuthorizedCapital)]
        public void CapitalIncrease_IsPresidentReserved(int commandId)
        {
            WorldState s = GovernanceScenario.Start(1);
            var p = new ProposalState { Kind = ProposalKind.CapitalIncrease, Actions = { new ProposalAction { CommandId = commandId, Quantity = 1000 } } };
            Assert.True(ProposalDelegation.PresidentReserved(s, p), "増資は社長留保（ringi-spec §7.1）");
        }

        // 起案された稟議を 6 種 × 10 期集める（起案の直後・専決の前の判定額）
        private static List<(int Seed, int Quarter, WorldState World, ProposalState Proposal)> Drafted()
        {
            var all = new List<(int, int, WorldState, ProposalState)>();
            for (int seed = 1; seed <= 6; seed++)
            {
                WorldState s = GovernanceScenario.Start(seed, false);
                for (int q = 0; q < 10; q++)
                {
                    GovernanceFlow.OpenPeriod(s);
                    foreach (ProposalState p in s.Governance.Proposals)
                        if (p.DraftedTick.Value == s.Tick.Value && p.Version == 1 && p.Purpose == ProposalPurpose.New) all.Add((seed, q, s.Clone(), p));
                    s = GovernanceFlow.RunQuarter(s, GovernanceScenario.NoCommands).Next;
                }
            }

            return all;
        }

        // G-01: 判定額は 4 期の支出（広告の増額＝前期売上×引き上げ幅×4 期を含む）と借入・国債の元本を下回らない。直す前は当期の Amount の和で、広告の増額が 0 だった
        [Fact]
        public void AuthorityAmount_CoversFourQuartersOfSpend_AndLoanPrincipal()
        {
            int adRaises = 0;
            foreach ((int seed, int q, WorldState _, ProposalState p) in Drafted())
            {
                if (AppointBundle.IsAppointKind(p.Kind)) continue;
                long loan = 0;
                foreach (ProposalAction a in p.Actions)
                    if ((a.CommandId == GovernanceConstants.CommandIdDrawOrRepayLoan || a.CommandId == GovernanceConstants.CommandIdTradeGovBond) && a.Amount.Raw > 0) loan += a.Amount.Raw;
                ProposalForecast f = p.Forecast;
                string where = $"種 {seed} 期 {q} 型 {(int)p.Kind}";
                Assert.True(f.AuthorityAmount.Raw >= f.FourQuarterSpend.Raw + loan, $"{where}: 判定額 {f.AuthorityAmount.Raw} < 4 期の支出 {f.FourQuarterSpend.Raw} + 借入 {loan}");
                if (f.FourQuarterSpend.Raw > f.CurrentQuarterSpend.Raw) adRaises++;
            }

            Assert.True(adRaises > 0, "前提: 広告の増額（4 期の支出が当期より大きい稟議）が 1 件も起案されなかった");
        }

        // G-01: 値下げの稟議（型 2・4）は見込みの 4 期の減収を判定額に含む。直す前は料金の Amount が 0 で判定額 0＝課長の専決
        [Fact]
        public void PriceCutProposals_CarryTheRevenueLossInAuthorityAmount()
        {
            int checkedCount = 0;
            foreach ((int seed, int q, WorldState _, ProposalState p) in Drafted())
            {
                if ((p.Kind != ProposalKind.LowPriceService && p.Kind != ProposalKind.CompetitorCounter) || p.Forecast.RevenueLoss.Raw <= 0) continue;
                checkedCount++;
                Assert.True(p.Forecast.AuthorityAmount.Raw >= p.Forecast.RevenueLoss.Raw, $"種 {seed} 期 {q} 型 {(int)p.Kind}: 判定額 {p.Forecast.AuthorityAmount.Raw} < 減収 {p.Forecast.RevenueLoss.Raw}");
            }

            Assert.True(checkedCount > 0, "前提: 減収が正の値下げの稟議が 1 件も起案されなかった");
        }
    }
}

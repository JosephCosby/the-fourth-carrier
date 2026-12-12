using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    // 稟議の本番の流れ（始まり → 4 期の助走 → 期首の起案 → 決裁 → 四半期の確定）を試験から回す道具。
    internal static class GovernanceScenario
    {
        public static readonly IReadOnlyList<ICommand> NoCommands = Array.Empty<ICommand>();

        public static WorldState Start(int seed, bool open = true)
        {
            WorldState s = EstablishedStart.CreateFromSeed(seed);
            for (int t = 0; t < 4; t++) s = Tick.Run(s, NoCommands).Next;
            if (open) GovernanceFlow.OpenPeriod(s);
            return s;
        }

        public static DecisionOutcome Decide(WorldState s, ProposalState p, ProposalDecisionKind kind)
        {
            ProposalDecisionService.CompleteConsultations(s, p.Id, Money.Zero, false);
            return ProposalDecisionService.DecideByPresident(s, new ProposalDecisionRequest
            {
                ProposalId = p.Id, ExpectedVersion = p.Version,
                ActorEmployeeId = GovernanceBootstrap.ExecutiveOfficerId, ExpectedOfficerId = GovernanceBootstrap.ExecutiveOfficerId,
                ExpectedRole = OfficerRank.ExecutiveOfficer, ExpectedRuleVersion = s.Governance.RuleVersion, Requested = kind,
            });
        }

        public static List<ProposalState> Open(WorldState s)
        {
            return s.Governance.Proposals.FindAll(p => p.Status == ProposalStatus.Drafted || p.Status == ProposalStatus.Consulted);
        }

        public static List<ProposalState> NewThisPeriod(WorldState s)
        {
            return s.Governance.Proposals.FindAll(p => p.DraftedTick.Value == s.Tick.Value && p.Version == 1 && p.Purpose == ProposalPurpose.New);
        }

        // 出た提案を承認・却下を交互に終結させる固定の操作。
        public static void DecideAlternately(WorldState s)
        {
            int i = 0;
            foreach (ProposalState p in Open(s))
            {
                Decide(s, p, i++ % 2 == 1 ? ProposalDecisionKind.Approved : ProposalDecisionKind.Rejected);
            }
        }

        // 資金繰り防衛(Kind 15)が出る状態: 現金を減らす（貸借が合うよう払込資本も同額減らす）。
        public static void SetCash(WorldState s, long cashRaw)
        {
            long delta = s.Cash[0].Raw - cashRaw;
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            s.Cash[0] = new Money(cashRaw);
            s.Accounts[WorldState.IdxCA(0, iCash)] = new Money(s.Accounts[WorldState.IdxCA(0, iCash)].Raw - delta);
            s.Accounts[WorldState.IdxCA(0, iPaid)] = new Money(s.Accounts[WorldState.IdxCA(0, iPaid)].Raw + delta);
            s.EquityPaid[0] = new Money(s.EquityPaid[0].Raw - delta);
        }

        // 現金を借入の返済で減らす（自己資本は変えない）。SetCash は資本を減らすので、払込の薄い始まりでは自己資本 × 3 の枠が借入を割る
        public static void SetCashByRepaying(WorldState s, long cashRaw)
        {
            long delta = s.Cash[0].Raw - cashRaw;
            Assert.True(delta >= 0 && delta <= s.Debt[0].Raw);
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            s.Cash[0] = new Money(cashRaw);
            s.Debt[0] = new Money(s.Debt[0].Raw - delta);
            s.Accounts[WorldState.IdxCA(0, iCash)] = new Money(s.Accounts[WorldState.IdxCA(0, iCash)].Raw - delta);
            s.Accounts[WorldState.IdxCA(0, iDebt)] = new Money(s.Accounts[WorldState.IdxCA(0, iDebt)].Raw + delta);
        }
    }
}

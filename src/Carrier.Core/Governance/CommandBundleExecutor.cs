using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Governance
{
    /// <summary>
    /// 承認された稟議の <see cref="ProposalAction"/> を既存の具象 ICommand に写す束実行器（IProposalBundleExecutor の実装）。
    /// 束全体を先に復元し、全部できたときだけ待ち行列に積む。<c>TryExecute</c> が true でも Status は変えない
    /// （積んだだけで Tick.Run が受理するかは別。Executed にするのは GovernanceFlow.RunQuarter だけ）。
    /// CommandId は GovernanceConstants.CommandId* が唯一の対応表。
    /// </summary>
    public sealed class CommandBundleExecutor : IProposalBundleExecutor
    {
        private const int Player = 0;
        private readonly List<ICommand> _queue = new List<ICommand>();

        public IReadOnlyList<ICommand> Queue { get { return _queue; } }

        public bool TryExecute(WorldState state, ProposalState proposal)
        {
            List<ICommand>? commands;
            if (!TryBuild(proposal, out commands)) return false;
            _queue.AddRange(commands!);
            return true;
        }

        public static bool TryBuild(ProposalState proposal, out List<ICommand>? commands)
        {
            commands = null;
            if (proposal.Actions.Count == 0) return false;
            var result = new List<ICommand>();
            EntityId me = new EntityId(Player + 1);
            for (int i = 0; i < proposal.Actions.Count; i++)
            {
                ProposalAction a = proposal.Actions[i];
                switch (a.CommandId)
                {
                    case GovernanceConstants.CommandIdPlaceCapex:
                        if (a.Target0 < 0 || a.Target0 >= Dim.Markets || a.Target1 < 0 || a.Target1 >= Dim.Gens || a.Amount.Raw <= 0) return false;
                        result.Add(new PlaceCapex(me, a.Target0, a.Target1, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdSetPlanPrice:
                        if (a.Target0 < 0 || a.Target0 >= Dim.Markets || a.Target1 < 0 || a.Target1 >= Dim.Segments || a.Amount.Raw <= 0) return false;
                        result.Add(new SetPlanPrice(me, a.Target0, a.Target1, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdSetAdBudget:
                        if (a.RateBp < 0) return false;
                        result.Add(new SetAdBudget(me, a.RateBp));
                        break;
                    case GovernanceConstants.CommandIdDrawOrRepayLoan:
                        if (a.Amount.Raw <= 0) return false;
                        result.Add(new DrawOrRepayLoan(me, a.Amount, proposal.Kind == ProposalKind.LoanRepayment));
                        break;
                    case GovernanceConstants.CommandIdTradeGovBond:
                        if (a.Amount.Raw <= 0) return false;
                        result.Add(new TradeGovBond(me, false, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdDeclareDividend:
                        if (a.Amount.Raw <= 0) return false;
                        result.Add(new DeclareDividend(me, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdPayOrganizationCost:
                        if (a.Amount.Raw <= 0) return false;
                        result.Add(new PayOrganizationCost(me, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdSetBidCap:
                        if (a.Amount.Raw < 0) return false;
                        result.Add(new SetBidCap(me, a.Amount));
                        break;
                    case GovernanceConstants.CommandIdSubmitBid:
                        if (a.Amount.Raw <= 0) return false;
                        result.Add(new SubmitBid(me, new EntityId(a.Target0), a.Amount));
                        break;
                    case GovernanceConstants.CommandIdProposeAuthorizedCapital:
                        if (a.Quantity <= 0) return false;
                        result.Add(new ProposeAuthorizedCapital(me, a.Quantity));
                        break;
                    case GovernanceConstants.CommandIdIssueEquity:
                        if (a.Quantity <= 0) return false;
                        result.Add(new IssueEquity(me, a.Quantity));
                        break;
                    case GovernanceConstants.CommandIdExecuteIpo:
                        if (a.Quantity <= 0) return false;
                        result.Add(new ExecuteIpo(me, a.Quantity));
                        break;
                    default:
                        return false;
                }
            }

            commands = result;
            return true;
        }
    }
}

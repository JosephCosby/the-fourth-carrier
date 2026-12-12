using System.Collections.Generic;
using Carrier.Core.Governance;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>同時承認の規則 (e)（設備の稟議の現金の上限・docs/governance/core-proposal-generator.md）を GovernanceFlow.PreviewQuarter で確かめる</summary>
    public class CapexCashGuardTests
    {
        private const int Player = AuctionValuation.PlayerSlot;
        private const long X = 4_000_000_000L;
        private static readonly EntityId Me = new EntityId(Player + 1);

        // 自社の発注・返済・入札を空にした、立ち上げ期の外の世界
        private static WorldState World()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(8);
            s.CapexOrders.RemoveAll(o => o.Company == Me);
            for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[Player * Dim.DebtScheduleLen + k] = Money.Zero;
            s.Debt[Player] = Money.Zero;
            s.Bids[Player] = Money.Zero;
            return s;
        }

        // 規則 (e) の残り: 現金 − これから払う物（3 期・同じ期の設備 x・営業赤字）− 安全の線
        private static long Room(WorldState s, long x) =>
            s.Cash[Player].Raw - ProposalGenerator.DueWithin(s, 3, x, true) - ProposalGenerator.SafetyLine(s);

        // 設備 X を足すと残りが負になる現金に置く（X は設備の上限以内）
        private static void CashJustShortOf(WorldState s, long x)
        {
            s.Cash[Player] = new Money(0);
            s.Cash[Player] = new Money(-Room(s, x) - 1);
            Assert.True(Room(s, x) < 0 && Room(s, x / 2) >= 0, "前提: X は割り・X/2 は収まる");
            Assert.True(Tick.CapexCap(s, Me).Raw >= x, $"前提: X は設備の上限以内（{Tick.CapexCap(s, Me).Raw}）");
        }

        private static ProposalState Capex(WorldState s, ProposalKind kind, long amount, int market = 0)
        {
            GovernanceState g = s.Governance;
            int id = g.Proposals.Count + 1;
            var p = new ProposalState
            {
                Id = id, SeriesId = id, Version = 1, Kind = kind, Status = ProposalStatus.Approved, DecidedTick = new TickIndex(s.Tick.Value - 1),
                Actions = new List<ProposalAction> { new ProposalAction { CommandId = GovernanceConstants.CommandIdPlaceCapex, Target0 = market, Target1 = 0, Amount = new Money(amount) } },
            };
            g.Proposals.Add(p);
            g.DecisionStates.Add(new ProposalDecisionState { ProposalId = id, Version = 1, Kind = ProposalDecisionKind.Approved, DecidedTick = p.DecidedTick });
            g.Reservations.Add(new BudgetReservation { ProposalId = id, Cash = new Money(amount) });
            Assert.Null(ProposalDecisionService.NotExecutableReason(s, p));
            return p;
        }

        private static QuarterPreviewItem Of(WorldState s, ProposalState p) => GovernanceFlow.PreviewQuarter(s).Find(x => x.ProposalId == p.Id);

        // 借入枠が尽きた期に、上限以内の設備が現金を負にした（k101・seed 5・23・25 m）。収まる設備は実行する
        [Fact]
        public void Plan_ReturnsDiscretionaryCapex_ThatWouldTakeCashBelowTheSafetyLine()
        {
            WorldState s = World();
            CashJustShortOf(s, X);
            ProposalState big = Capex(s, ProposalKind.CoreRegionAcquisition, X);
            QuarterPreviewItem item = Of(s, big);
            Assert.False(item.Executes);
            Assert.Equal(GovernanceFlow.ReasonBudgetExceeded, item.Reason);

            WorldState s2 = World();
            CashJustShortOf(s2, X);
            Assert.True(Of(s2, Capex(s2, ProposalKind.CoreRegionAcquisition, X / 2)).Executes);
        }

        // 承認の順に足す: 先の設備が残りを使うと後の設備は戻る。22 型は外れるが、使った分は後の設備に数える
        [Fact]
        public void Plan_CountsEarlierCapexAndDuty_AgainstLaterCapex()
        {
            WorldState s = World();
            CashJustShortOf(s, X);
            ProposalState duty = Capex(s, ProposalKind.RegulatoryCompliance, X, 1);
            ProposalState half = Capex(s, ProposalKind.CoreRegionAcquisition, X / 2);
            List<QuarterPreviewItem> preview = GovernanceFlow.PreviewQuarter(s);
            Assert.True(preview.Find(x => x.ProposalId == duty.Id).Executes, "22 型は規則 (e) で止めない");
            Assert.Equal(GovernanceFlow.ReasonBudgetExceeded, preview.Find(x => x.ProposalId == half.Id).Reason);
        }

        // 満了の近い免許の更新料は安全の線に入る: 設備で現金を更新料の分まで食わない（k2・CannotPayFee）。更新の無い世界では同じ現金で実行する
        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        public void Plan_KeepsTheRenewalFee_WhenALicenseExpiresSoon(bool expiresSoon)
        {
            WorldState s = World();
            long line = ProposalGenerator.SafetyLine(s);
            int i = s.Licenses.FindIndex(l => l.Holder == Me);
            License lic = s.Licenses[i];
            lic.Expiry = new TickIndex(s.Tick.Value + 2);
            s.Licenses[i] = lic;
            long fee = ProposalGenerator.SafetyLine(s) - line;
            Assert.True(fee > 0, "前提: 更新料が安全の線に入る");
            if (!expiresSoon) { lic.Expiry = new TickIndex(400); s.Licenses[i] = lic; }
            s.Cash[Player] = new Money(ProposalGenerator.DueWithin(s, 3, X, true) + line + fee - 1);   // 更新料を取り置くと 1 足りない
            Assert.True(Tick.CapexCap(s, Me).Raw >= X, "前提: X は設備の上限以内");
            QuarterPreviewItem item = Of(s, Capex(s, ProposalKind.CoreRegionAcquisition, X));
            Assert.Equal(!expiresSoon, item.Executes);
            Assert.Equal(expiresSoon ? GovernanceFlow.ReasonBudgetExceeded : GovernanceFlow.ReasonNone, item.Reason);
        }
    }
}

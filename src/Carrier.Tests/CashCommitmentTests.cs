using Carrier.Core.Governance;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>これから払う物（DueWithin）と安全の線、22・23 型の資金の上限（docs/governance/core-proposal-generator.md の 22・23 と同時承認の規則）</summary>
    public class CashCommitmentTests
    {
        private const int Player = AuctionValuation.PlayerSlot;

        // 自社の発注・返済・入札を空にした世界
        private static WorldState Empty()
        {
            WorldState s = M3AuctionFixture.Create();
            var co = new EntityId(Player + 1);
            s.CapexOrders.RemoveAll(o => o.Company == co);
            for (int k = 0; k < Dim.DebtScheduleLen; k++) s.DebtSchedule[Player * Dim.DebtScheduleLen + k] = Money.Zero;
            s.Debt[Player] = Money.Zero;
            s.Bids[Player] = Money.Zero;
            s.BidBondLocked[Player] = Money.Zero;
            return s;
        }

        [Fact]
        public void DueWithin_CountsTheSameTickOrderAsHalfThenEightyThenAll()
        {
            WorldState s = Empty();
            Assert.Equal(500_001L, ProposalGenerator.DueWithin(s, 1, 1_000_003, false));
            Assert.Equal(800_001L, ProposalGenerator.DueWithin(s, 2, 1_000_003, false));
            Assert.Equal(1_000_003L, ProposalGenerator.DueWithin(s, 3, 1_000_003, false));
        }

        [Fact]
        public void DueWithin_CountsTheEarlierOrdersRemainingInstalments_AndRepaymentsUpToTheDebt()
        {
            WorldState s = Empty();
            int t = s.Tick.Value;
            s.CapexOrders.Add(new CapexOrder { Company = new EntityId(Player + 1), Amount = new Money(1000), OrderTick = new TickIndex(t - 1) });
            Assert.Equal(300L, ProposalGenerator.DueWithin(s, 1, 0, false));
            Assert.Equal(500L, ProposalGenerator.DueWithin(s, 3, 0, false));   // 前の期の発注は 3 割と 2 割が残る

            s.DebtSchedule[Player * Dim.DebtScheduleLen + (t % Dim.DebtScheduleLen)] = new Money(30);
            s.DebtSchedule[Player * Dim.DebtScheduleLen + ((t + 1) % Dim.DebtScheduleLen)] = new Money(40);
            s.Debt[Player] = new Money(50);
            Assert.Equal(300L + 30L, ProposalGenerator.DueWithin(s, 1, 0, false));
            Assert.Equal(500L + 50L, ProposalGenerator.DueWithin(s, 2, 0, false));   // 返済は借入残高で頭打ち
        }

        [Fact]
        public void DueWithin_CountsTheUnpaidPriceOfAPlacedBid()
        {
            WorldState s = Empty();
            s.Bids[Player] = new Money(900);
            s.BidBondLocked[Player] = new Money(100);
            Assert.Equal(800L, ProposalGenerator.DueWithin(s, 1, 0, false));   // 保証金は既に現金の外
        }

        [Fact]
        public void DueWithin_CountsTheLastTicksOperatingDeficitPerTick_OnlyWhenAsked()
        {
            WorldState s = Empty();
            s.Tick = new TickIndex(5);
            s.Hist[Carrier.Core.Economy.Sr.C9_OperatingCf * Dim.RingLen + 4] = -1000;   // 1 期前（tick 4）の営業 CF
            Assert.Equal(2000L, ProposalGenerator.DueWithin(s, 2, 0, true) - ProposalGenerator.DueWithin(s, 2, 0, false));
            s.Hist[Carrier.Core.Economy.Sr.C9_OperatingCf * Dim.RingLen + 4] = 1000;    // 黒字なら数えない
            Assert.Equal(0L, ProposalGenerator.DueWithin(s, 2, 0, true) - ProposalGenerator.DueWithin(s, 2, 0, false));
        }

        [Fact]
        public void PayableCash_IsUsableCashLessTwoTicksOfDuesIncludingTheSameTickDutyAndTheSafetyLine()
        {
            WorldState s = Empty();
            s.CapexOrders.Add(new CapexOrder { Company = new EntityId(Player + 1), Amount = new Money(2_000_000_000), OrderTick = new TickIndex(s.Tick.Value - 1) });
            long duty = ProposalGenerator.ComplianceState(s).Amount;
            long expected = ProposalGenerator.UsableCashOf(s) - ProposalGenerator.DueWithin(s, 2, duty, true) - ProposalGenerator.SafetyLine(s);
            Assert.Equal(expected, ProposalGenerator.PayableCash(s).Raw);
            Assert.True(ProposalGenerator.PayableCash(s).Raw < s.Cash[Player].Raw - AuctionBidding.CommitBeforePayment(s, Player, s.Tick).Raw,
                "安全の線（0.75 期分の費用）と前の発注の残りを引くので、旧い式（現金 − 未払い）より小さい");
        }

        [Fact]
        public void ComplianceAmount_NeverSpendsTheEarlierOrdersUnpaidPartOrTheSafetyLine()
        {
            WorldState s = Empty();
            s.CapexOrders.Add(new CapexOrder { Company = new EntityId(Player + 1), Amount = new Money(3_000_000_000), OrderTick = new TickIndex(s.Tick.Value - 1) });
            long room = ProposalGenerator.UsableCashOf(s) - ProposalGenerator.DueWithin(s, 3, 0, false) - ProposalGenerator.SafetyLine(s);
            Assert.True(ProposalGenerator.ComplianceState(s).Amount <= System.Math.Max(0L, room));
        }
    }
}

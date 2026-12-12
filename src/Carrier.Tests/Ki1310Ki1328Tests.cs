using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1310／KI-1328: `T12_AiBankruptcy` は L-01・A-07 を勘定側でゼロ化する（KI-045）が、
    /// その鏡像状態（`s.Debt`／`s.DebtSchedule`／`s.Bonds`／`s.InitialCreditRemaining`）は
    /// T15 の同期対象（現金 2 勘定のみ）に含まれないため、倒産後も非ゼロのまま残っていた。
    /// 是正は同じ T12 の段でこれらを直接ゼロ化する（`Ki045BankruptcyBookkeepingTests` と同型のビルダー）。
    /// `s.Undrawn` は T10 が倒産処理より前に再計算するため、本テストでは事前値を与えず
    /// 「倒産後は 0」であることだけを確かめる（T10 の再計算値ではなく T12 のゼロ化を通ったこと）。</summary>
    public class Ki1310Ki1328Tests
    {
        private const int AiSlot = 1;

        private static WorldState BuildBankruptWorldWithStaleMirrors()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);

            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            int iRetained = AccountInfo.Index(Account.E02_RetainedEarnings);

            // Ki045BankruptcyBookkeepingTests と同じ、t=0 から釣り合う B/S。
            s.Cash[AiSlot] = new Money(-1000);
            s.Debt[AiSlot] = new Money(500);
            s.EquityPaid[AiSlot] = new Money(100);
            s.Retained[AiSlot] = new Money(-1300);
            s.Accounts[WorldState.IdxCA(AiSlot, iCash)] = new Money(-1000);
            s.Accounts[WorldState.IdxCA(AiSlot, iEquip)] = new Money(300);
            s.Accounts[WorldState.IdxCA(AiSlot, iDebt)] = new Money(-500);
            s.Accounts[WorldState.IdxCA(AiSlot, iPaid)] = new Money(-100);
            s.Accounts[WorldState.IdxCA(AiSlot, iRetained)] = new Money(1300);

            // 貸借（`s.Accounts`）には参加しない鏡像側の残置状態（KI-1310／KI-1328 の再現点）。
            s.DebtSchedule[AiSlot * Dim.DebtScheduleLen + 3] = new Money(50);
            s.Bonds[AiSlot].Add(new BondLot { Face = new Money(200), IssueTick = new TickIndex(0), Accrued = Money.Zero });
            s.InitialCreditRemaining[AiSlot] = new Money(9_000);

            s.NegStreak[AiSlot] = 1;
            s.Undrawn[AiSlot] = Money.Zero;

            return s;
        }

        [Fact]
        public void Bankruptcy_ClearsDebtScheduleBondsInitialCreditRemainingAndUndrawn_ForTheExitedSlot()
        {
            WorldState s = BuildBankruptWorldWithStaleMirrors();

            WorldState next = Tick.Run(s, Array.Empty<ICommand>()).Next;

            Assert.False(next.CompaniesArr[AiSlot].Active, "2 ティック連続の資金枯渇なのに倒産していない（前提の確認）");

            Assert.Equal(0L, next.Debt[AiSlot].Raw);
            for (int k = 0; k < Dim.DebtScheduleLen; k++)
                Assert.Equal(0L, next.DebtSchedule[AiSlot * Dim.DebtScheduleLen + k].Raw);
            Assert.Empty(next.Bonds[AiSlot]);
            Assert.Equal(0L, next.InitialCreditRemaining[AiSlot].Raw);
            Assert.Equal(0L, next.Undrawn[AiSlot].Raw);
        }
    }
}

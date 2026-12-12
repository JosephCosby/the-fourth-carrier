using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-045: `T12_AiBankruptcy` が倒産処理で記帳を一切行わなかった（設備・負債・
    /// 払込資本が非ゼロのまま残る）。是正後は現金以外の資産・負債・E-01 をゼロ化し、
    /// E-02 が現金残高を吸収する最小の清算記帳を行うことを固定する（`WorldState.CreateMinimal` を
    /// `Tick.Run` で直接回す型。`CapexOutstandingTests` と同型）。</summary>
    public class Ki045BankruptcyBookkeepingTests
    {
        private const int AiSlot = 1;

        private static WorldState BuildBankruptWorld()
        {
            WorldState s = WorldState.CreateMinimal(masterSeed: 1);

            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            int iRetained = AccountInfo.Index(Account.E02_RetainedEarnings);

            // 貸借が t=0 から釣り合う小さな B/S（-1000 現金 + 300 設備 - 500 負債 - 100 払込資本 ⇒
            // E-02 は 1300（借方正で貸方残なので実額は -1300。深い債務超過）。
            s.Cash[AiSlot] = new Money(-1000);
            s.Debt[AiSlot] = new Money(500);
            s.EquityPaid[AiSlot] = new Money(100);
            s.Retained[AiSlot] = new Money(-1300);
            s.Accounts[WorldState.IdxCA(AiSlot, iCash)] = new Money(-1000);
            s.Accounts[WorldState.IdxCA(AiSlot, iEquip)] = new Money(300);
            s.Accounts[WorldState.IdxCA(AiSlot, iDebt)] = new Money(-500);
            s.Accounts[WorldState.IdxCA(AiSlot, iPaid)] = new Money(-100);
            s.Accounts[WorldState.IdxCA(AiSlot, iRetained)] = new Money(1300);

            // 2 ティック連続の資金枯渇の 1 本目まで既に消化済み。この 1 本で NegStreak が 2 になり倒産する。
            s.NegStreak[AiSlot] = 1;
            s.Undrawn[AiSlot] = Money.Zero;

            return s;
        }

        [Fact]
        public void Bankruptcy_ZeroesNonCashAssetsLiabilitiesAndPaidInCapital_AndKeepsTrialBalanceZero()
        {
            WorldState s = BuildBankruptWorld();

            // Tick.Run 自体が既定の検証フック（I-1〜I-7・FS-1〜FS-6）を通す。
            // 是正前は記帳が無いため設備・負債・払込資本が非ゼロのまま残り、以下の Assert が赤になる。
            WorldState next = Tick.Run(s, Array.Empty<ICommand>()).Next;

            Assert.False(next.CompaniesArr[AiSlot].Active, "2 ティック連続の資金枯渇なのに倒産していない");
            Assert.False(next.CompaniesArr[AiSlot].Listed);

            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            int iDebt = AccountInfo.Index(Account.L01_InterestBearingDebt);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            int iCash = AccountInfo.Index(Account.A01_Cash);
            int iCashRestricted = AccountInfo.Index(Account.A02_RestrictedCashBidBond);
            int iRetained = AccountInfo.Index(Account.E02_RetainedEarnings);

            Assert.Equal(0L, next.Accounts[WorldState.IdxCA(AiSlot, iEquip)].Raw);
            Assert.Equal(0L, next.Accounts[WorldState.IdxCA(AiSlot, iDebt)].Raw);
            Assert.Equal(0L, next.Accounts[WorldState.IdxCA(AiSlot, iPaid)].Raw);

            // E-02 は現金残高（A-01 + A-02）の符号反転を引き受ける（現金自体は据え置く。KI-1320）。
            Money cashBal = next.Accounts[WorldState.IdxCA(AiSlot, iCash)]
                          + next.Accounts[WorldState.IdxCA(AiSlot, iCashRestricted)];
            Assert.Equal(-cashBal.Raw, next.Accounts[WorldState.IdxCA(AiSlot, iRetained)].Raw);

            Money trial = Money.Zero;
            for (int a = 0; a < Dim.Accounts; a++) trial += next.Accounts[WorldState.IdxCA(AiSlot, a)];
            Assert.Equal(0L, trial.Raw);
        }
    }
}

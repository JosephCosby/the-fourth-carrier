using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1381: 合併吸収は L-01・A-07 の勘定を移すが、s.Debt・s.Bonds の鏡像は書かない。</summary>
    public sealed class Ki1381Tests
    {
        private static readonly TradingParams TP = TradingParams.Default;

        [Fact]
        public void MergerSettle_AcquirerDebtMirrorMatchesL01_TargetMirrorZeroed()
        {
            WorldState s = M4PoolFixture.Create();
            const int acquirerSlot = 0, targetSlot = 1;

            Money acquirerDebtBefore = s.Debt[acquirerSlot];
            Money targetDebtBefore = s.Debt[targetSlot];
            Assert.True(targetDebtBefore.Raw > 0, "前提: 被取得社は決済前に有利子負債を持つ");

            TickCtx x = M4PoolFixture.BareCtx(s);
            MergerSnapshot snap = MergerSettlement.Capture(x.S, acquirerSlot, targetSlot, selfSharesHeldByTarget: 0, in TP);
            MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);
            Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");

            Tick.T15_CloseStatements(x);

            int iL01 = AccountInfo.Index(Account.L01_InterestBearingDebt);
            Money acquirerL01 = new Money(-x.S.Accounts[WorldState.IdxCA(acquirerSlot, iL01)].Raw);   // 貸方残 → 正の負債額
            Money targetL01 = new Money(-x.S.Accounts[WorldState.IdxCA(targetSlot, iL01)].Raw);

            Assert.Equal(acquirerL01.Raw, x.S.Debt[acquirerSlot].Raw);
            Assert.Equal(acquirerDebtBefore.Raw + targetDebtBefore.Raw, x.S.Debt[acquirerSlot].Raw);
            Assert.Equal(0, targetL01.Raw);
            Assert.Equal(0, x.S.Debt[targetSlot].Raw);
        }

        [Fact]
        public void MergerSettle_AcquirerBondsBookValueMatchesA07_TargetMirrorZeroed()
        {
            WorldState s = M4PoolFixture.Create();
            const int acquirerSlot = 0, targetSlot = 1;

            var lot = new BondLot { Face = new Money(5_000_000_000L), IssueTick = new TickIndex(0), Accrued = Money.Zero };
            s.Bonds[targetSlot].Add(lot);
            int iA07 = AccountInfo.Index(Account.A07_GovBond);
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            s.Accounts[WorldState.IdxCA(targetSlot, iA07)] += lot.Face;
            s.Accounts[WorldState.IdxCA(targetSlot, iPaid)] -= lot.Face;   // 貸借を釣り合わせる

            Money acquirerBondsBefore = BusinessEconomy.GovBondBookValue(s, acquirerSlot);

            TickCtx x = M4PoolFixture.BareCtx(s);
            MergerSnapshot snap = MergerSettlement.Capture(x.S, acquirerSlot, targetSlot, selfSharesHeldByTarget: 0, in TP);
            MergerSettleResult res = MergerSettlement.Settle(x.S, snap, x.Buf);
            Assert.True(res.Accepted, $"決済が拒否された: {res.Rejection}");

            Tick.T15_CloseStatements(x);

            Money acquirerA07 = x.S.Accounts[WorldState.IdxCA(acquirerSlot, iA07)];
            Money acquirerBondsAfter = BusinessEconomy.GovBondBookValue(x.S, acquirerSlot);

            Assert.Equal(acquirerA07.Raw, acquirerBondsAfter.Raw);
            Assert.Equal(acquirerBondsBefore.Raw + lot.Face.Raw, acquirerBondsAfter.Raw);
            Assert.Empty(x.S.Bonds[targetSlot]);
            Assert.Equal(0, BusinessEconomy.GovBondBookValue(x.S, targetSlot).Raw);
        }
    }
}

using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public sealed class SrSemanticsTests
    {
        /// <summary>`Equity(s,c) = -(E01+E02+E03)`（`BusinessEconomy.cs`のdoc参照）を使い、
        /// 3口座を明示的に上書きして自己資本をちょうど`raw`に固定する
        /// （`BusinessEconomyEquityRatioIcrTests.EquityRatio_RatioOverflowsFxRange_IsNull`と同じ手法）。</summary>
        private static void SetEquityExact(WorldState s, int c, long raw)
        {
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E01_PaidInCapital))] = new Money(-raw);
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E02_RetainedEarnings))] = Money.Zero;
            s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))] = Money.Zero;
        }

        [Fact]
        public void T17_WritesEquityRatio_NotEquityAmount_ForSrC4()
        {
            WorldState s = M2Fixture.Create(20260905);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);

            SetEquityExact(x.S, 0, 300);
            x.S.Debt[0] = new Money(700);

            // 前提: BusinessEconomy側の純関数が想定どおりの値を返すこと（実装のコピーではなく前提確認）。
            Fx? expectedRatio = BusinessEconomy.EquityRatio(x.S, 0);
            Assert.True(expectedRatio.HasValue);
            Assert.Equal(1_288_490_188L, expectedRatio!.Value.Raw);

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);   // Sr.Read はback>=1（前ティックの意味）

            long written = Sr.Read(x.S, Sr.C4_EquityRatio, 1);
            Assert.Equal(1_288_490_188L, written);
            Assert.NotEqual(300L, written);   // 自己資本の金額そのものが書かれていないことを対で示す
        }

        [Fact]
        public void T17_WritesIcr_NotEbitSum_ForSrC5()
        {
            WorldState s = M2Fixture.Create(20260905);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);

            for (int k = 0; k < Dim.InterestMa4Len; k++) x.S.InterestMa4[0 * Dim.InterestMa4Len + k] = Money.Zero;
            for (int k = 0; k < Dim.EbitMa4Len; k++) x.S.EbitMa4[0 * Dim.EbitMa4Len + k] = Money.Zero;
            x.S.InterestMa4[0 * Dim.InterestMa4Len + 0] = new Money(200);
            x.S.EbitMa4[0 * Dim.EbitMa4Len + 0] = new Money(600);

            Fx? expectedIcr = BusinessEconomy.Icr(x.S, 0);
            Assert.True(expectedIcr.HasValue);
            Assert.Equal(3L * Fx.OneRaw, expectedIcr!.Value.Raw);

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            long written = Sr.Read(x.S, Sr.C5_Icr, 1);
            Assert.Equal(3L * Fx.OneRaw, written);
            Assert.NotEqual(600L, written);   // EBIT合計そのものが書かれていないことを対で示す
        }

        [Fact]
        public void T17_NoDebt_WritesZeroForSrC5_KnownResidualLimitation()
        {
            WorldState s = M2Fixture.Create(20260905);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);

            for (int k = 0; k < Dim.InterestMa4Len; k++) x.S.InterestMa4[0 * Dim.InterestMa4Len + k] = Money.Zero;

            Assert.Null(BusinessEconomy.Icr(x.S, 0));   // 前提: 無借金でnull

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            Assert.Equal(0L, Sr.Read(x.S, Sr.C5_Icr, 1));
        }

        [Fact]
        public void T17_EquityRatioOverflows_WritesZeroForSrC4_KnownResidualLimitation()
        {
            WorldState s = M2Fixture.Create(20260905);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);

            // `SetEquityExact`は`E01`を負に振って**正の**自己資本を作る補助（`T17_WritesEquityRatio_
            // NotEquityAmount_ForSrC4`の300のような通常ケース向け）——ここは逆に**極端な負の自己資本**
            // が要るため使わない。`BusinessEconomyEquityRatioIcrTests.EquityRatio_RatioOverflowsFxRange_
            // IsNull`と同じ手法（`E03`を正に振ると`Equity=-(E01+E02+E03)`が負になる）で組む。
            x.S.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital))] = Money.Zero;
            x.S.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E02_RetainedEarnings))] = Money.Zero;
            x.S.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))] =
                new Money(5_000_000_000_000_000_000L);
            Money equity = BusinessEconomy.Equity(x.S, 0);
            Assert.Equal(-5_000_000_000_000_000_000L, equity.Raw);   // 前提: 極端な負の自己資本
            x.S.Debt[0] = new Money(5_000_000_000_000_000_001L);     // D+E = 1（極小の正）

            Assert.Null(BusinessEconomy.EquityRatio(x.S, 0));   // 前提: オーバーフローでnull

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            Assert.Equal(0L, Sr.Read(x.S, Sr.C4_EquityRatio, 1));
        }
    }
}

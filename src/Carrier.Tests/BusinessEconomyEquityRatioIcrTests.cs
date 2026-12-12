using System;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class BusinessEconomyEquityRatioIcrTests
    {
        private const long Seed = 20260904;

        /// <summary>`E_t/(D_t+E_t)`（Floor）。独立に再計算して照合する。</summary>
        [Fact]
        public void EquityRatio_EqualsEOverDPlusE_FloorRounding()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money e = BusinessEconomy.Equity(s, 0);
            Assert.True(e.Raw > 0, "前提: fixture の自己資本は正");
            s.Debt[0] = new Money(3_000_000_000);

            Fx? ratio = BusinessEconomy.EquityRatio(s, 0);
            Assert.True(ratio.HasValue);

            Int128 denom = (Int128)s.Debt[0].Raw + e.Raw;
            long expected = (long)((Int128)e.Raw * Fx.OneRaw / denom);   // floor（非負同士の切り捨て＝truncation）
            Assert.Equal(expected, ratio!.Value.Raw);
        }

        /// <summary>`D_t=0` なら `E/(0+E) = 1.0`。</summary>
        [Fact]
        public void EquityRatio_NoDebt_EqualsOne()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            Money e = BusinessEconomy.Equity(s, 0);
            Assert.True(e.Raw > 0, "前提: fixture の自己資本は正");

            Fx? ratio = BusinessEconomy.EquityRatio(s, 0);
            Assert.Equal(Fx.One, ratio);
        }

        /// <summary>
        /// `D_t+E_t ≤ 0`（過剰債務で純資産を食い潰した防御的縮退。正本に無い入力域）は `null`。
        /// `CreditRating.FLev` の `denomDe≤0` 分岐と同型の入力域を作る——`E02`（内部留保。借方が
        /// 正で立つ勘定）に巨大な正の生値を入れて `Equity` を大きく負にする。
        /// </summary>
        [Fact]
        public void EquityRatio_DebtPlusEquityNonPositive_IsNull()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E02_RetainedEarnings))] = new Money(999_999_999_999_999L);
            Money e = BusinessEconomy.Equity(s, 0);
            Assert.True(e.Raw <= 0, "前提: 自己資本が非正");

            Assert.Null(BusinessEconomy.EquityRatio(s, 0));
        }

        [Fact]
        public void EquityRatio_RatioOverflowsFxRange_IsNull()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E01_PaidInCapital))] = Money.Zero;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E02_RetainedEarnings))] = Money.Zero;
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.E03_TreasuryStockPendingDisposal))] =
                new Money(5_000_000_000_000_000_000L);
            Money e = BusinessEconomy.Equity(s, 0);
            Assert.Equal(-5_000_000_000_000_000_000L, e.Raw);
            s.Debt[0] = new Money(5_000_000_000_000_000_001L);   // D+E = 1（極小の正）

            Assert.Null(BusinessEconomy.EquityRatio(s, 0));
        }

        [Fact]
        public void Icr_EqualsEbitOverInterest_FloorRounding()
        {
            WorldState s = M2Fixture.Create(Seed);
            for (int k = 0; k < Dim.InterestMa4Len; k++) s.InterestMa4[0 * Dim.InterestMa4Len + k] = Money.Zero;
            for (int k = 0; k < Dim.EbitMa4Len; k++) s.EbitMa4[0 * Dim.EbitMa4Len + k] = Money.Zero;
            s.InterestMa4[0 * Dim.InterestMa4Len + 0] = new Money(3);
            s.EbitMa4[0 * Dim.EbitMa4Len + 0] = new Money(2);

            Fx? icr = BusinessEconomy.Icr(s, 0);
            Assert.True(icr.HasValue);

            Money interest = BusinessEconomy.InterestMa4Sum(s, 0);
            Money ebit = BusinessEconomy.EbitMa4Sum(s, 0);
            Assert.True(interest.Raw == 3 && ebit.Raw == 2, "前提: 剰余の出る値（Floor/Nearestで結果が割れる）");
            long expected = (long)((Int128)ebit.Raw * Fx.OneRaw / interest.Raw);   // 正/正の切り捨て＝Floor
            Assert.Equal(expected, icr!.Value.Raw);
        }

        [Fact]
        public void Icr_RatioOverflowsFxRange_IsNull()
        {
            WorldState s = M2Fixture.Create(Seed);
            for (int k = 0; k < Dim.InterestMa4Len; k++) s.InterestMa4[0 * Dim.InterestMa4Len + k] = Money.Zero;
            for (int k = 0; k < Dim.EbitMa4Len; k++) s.EbitMa4[0 * Dim.EbitMa4Len + k] = Money.Zero;
            s.InterestMa4[0 * Dim.InterestMa4Len + 0] = new Money(1);
            s.EbitMa4[0 * Dim.EbitMa4Len + 0] = new Money(5_000_000_000_000_000_000L);

            Assert.Null(BusinessEconomy.Icr(s, 0));
        }

        /// <summary>利払合計 ≤ 0（無借金局面）は `null`（「ICR 無限大」ではなく「定義不能」）。</summary>
        [Fact]
        public void Icr_NoInterest_IsNull()
        {
            WorldState s = M2Fixture.Create(Seed);
            for (int k = 0; k < Dim.InterestMa4Len; k++)
                s.InterestMa4[0 * Dim.InterestMa4Len + k] = Money.Zero;

            Assert.Null(BusinessEconomy.Icr(s, 0));
        }

        /// <summary>EBIT が赤字（負）でもクランプせず負の ICR をそのまま返す。</summary>
        [Fact]
        public void Icr_NegativeEbit_ReturnsNegativeRatio()
        {
            WorldState s = M2Fixture.Create(Seed);
            for (int k = 0; k < Dim.InterestMa4Len; k++)
                s.InterestMa4[0 * Dim.InterestMa4Len + k] = new Money(500_000);
            for (int k = 0; k < Dim.EbitMa4Len; k++)
                s.EbitMa4[0 * Dim.EbitMa4Len + k] = new Money(-200_000);

            Fx? icr = BusinessEconomy.Icr(s, 0);
            Assert.True(icr.HasValue);
            Assert.True(icr!.Value.Raw < 0);
        }
    }
}

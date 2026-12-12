using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **`#124 equity_issue_count`（Challenge C-3）—— 書き手（`CapitalActions.ApplyIssue`）の検査。**
    /// </summary>
    public sealed class EquityIssueCountTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        // ───────────────────── 書き手: CapitalActions.ApplyIssue ─────────────────────

        /// <summary>成功した増資は1件につき1だけ加算する。</summary>
        [Fact]
        public void ApplyIssue_Success_IncrementsCountByOne()
        {
            WorldState s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            long qTick = ImpactFunction.QTick(s.S[0]);
            M4TradingFixture.GrantAuth(s, qTick, new TickIndex(0), in CP);
            Assert.Equal(0, s.EquityIssueCount);

            IssueQuote q = CapitalActions.QuoteIssue(s, 0, qTick, new TickIndex(CP.DAuth), new Money(1_000),
                                                     in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            CapitalActions.ApplyIssue(s, buf, 0, in q, new TickIndex(CP.DAuth));

            Assert.Equal(1, s.EquityIssueCount);
        }

        /// <summary>拒否された見積り（`Reason != None`）は加算しない——`ApplyIssue`冒頭の早期returnを通る。</summary>
        [Fact]
        public void ApplyIssue_RejectedQuote_DoesNotIncrement()
        {
            WorldState s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            // 発行承認枠を与えないため NoAuthorizedCapital で拒否される。
            IssueQuote q = CapitalActions.QuoteIssue(s, 0, 1_000, new TickIndex(0), new Money(1_000),
                                                     in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.NoAuthorizedCapital, q.Reason);

            CapitalActions.ApplyIssue(s, buf, 0, in q, new TickIndex(0));

            Assert.Equal(0, s.EquityIssueCount);
        }

        /// <summary>複数回成功すれば累積する（上限1回に丸めない——C-3表示側の閾値判定はUI側の仕事）。</summary>
        [Fact]
        public void ApplyIssue_TwoSuccesses_CountReachesTwo()
        {
            WorldState s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();

            for (int i = 0; i < 2; i++)
            {
                long qTick = ImpactFunction.QTick(s.S[0]);
                M4TradingFixture.GrantAuth(s, qTick, new TickIndex(0), in CP);
                IssueQuote q = CapitalActions.QuoteIssue(s, 0, qTick, new TickIndex(CP.DAuth), new Money(1_000),
                                                         in TP, in CP, CapitalActions.NoImpact);
                Assert.Equal(CapitalRejectReason.None, q.Reason);
                CapitalActions.ApplyIssue(s, buf, 0, in q, new TickIndex(CP.DAuth));
            }

            Assert.Equal(2, s.EquityIssueCount);
        }
    }
}

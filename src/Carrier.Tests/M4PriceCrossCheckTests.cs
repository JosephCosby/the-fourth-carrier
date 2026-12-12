using System;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M4PriceCrossCheckTests
    {
        private readonly ITestOutputHelper _o;
        public M4PriceCrossCheckTests(ITestOutputHelper o) { _o = o; }

        /// <summary>`num/den` を bps（100 bps ＝ 1.00%）へ。</summary>
        private static long Bps(long num, long den) => num * 10_000 / den;

        /// <summary>
        /// **①値の一致**: `32` §17.1 の同一パラメータが 2 つの表で同じ値を持つこと。
        /// **片方だけが改訂されたら落ちる**（v1.1.4 が §6.5 の表で実際に起こした事故と同型）。
        /// </summary>
        [Fact]
        public void SharedParameters_AgreeAcrossParallelTables()
        {
            var tp = TradingParams.Default;
            var cp = CapitalParams.Default;

            Assert.Equal(Bps(PriceParams.HalfSpreadNum, PriceParams.HalfSpreadDen), tp.HSpreadBps);   // 80
            Assert.Equal(Bps(PriceParams.FeeRateNum, PriceParams.FeeRateDen), tp.FRateBps);           // 40
            Assert.Equal(PriceParams.W, tp.W);                                                        // 3
            Assert.Equal(PriceParams.K, tp.K);                                                        // 4
            Assert.Equal(Bps(PriceParams.GMaxNum, PriceParams.GMaxDen), cp.GMaxBps);                  // 700
            Assert.Equal(Bps(PriceParams.BuybackCapNum, PriceParams.BuybackCapDen), cp.BuybackCapBps);// 200
            Assert.Equal(PriceParams.BuybackCapTicks, cp.BuybackWindow);                              // 4
            Assert.Equal(Bps(PriceParams.DIssNum, PriceParams.DIssDen), cp.DIssBps);                  // 300

            // `c_rt = 2(f_rate + h_spread)` が両表から再構成できること（§4.6 の導出そのもの）
            Assert.Equal(Bps(PriceParams.CrtNum, PriceParams.CrtDen), 2 * (tp.FRateBps + tp.HSpreadBps));
            _o.WriteLine($"[突合] h_spread={tp.HSpreadBps}bps f_rate={tp.FRateBps}bps " +
                         $"→ c_rt={2 * (tp.FRateBps + tp.HSpreadBps)}bps（§4.6 の 2.40% と一致）");
        }

        /// <summary>
        /// **②射程の一致**: 同じ入力集合に同じ半スプレッドを与えるか。
        /// 本担当の `ImpactFunction.AskFrom/BidFrom`（`32` §4.6）と、
        /// (A)(D) 担当が `TradingParams.HSpreadBps` から作る値が**全入力で一致**すること。
        /// **値が同じでも丸め方向が違えば 1 CU ずつずれ、往復コストが c_rt から外れる。**
        /// </summary>
        [Fact]
        public void HalfSpread_SameVerdict_OnSameInputSet()
        {
            var tp = TradingParams.Default;
            int mismatches = 0;
            for (long b = 1; b <= 200_000; b += 7)
            {
                Money bb = new Money(b);
                // 相手側の規約: `⌈b·h⌉` を加減する（32 §4.7 R-1「プレイヤーに不利な側へ」）
                long band = Round.Ceil(bb, tp.HSpreadBps, 10_000).Raw;
                if (ImpactFunction.AskFrom(bb).Raw != b + band) mismatches++;
                if (ImpactFunction.BidFrom(bb).Raw != b - band) mismatches++;
            }
            Assert.Equal(0, mismatches);
        }

        /// <summary>
        /// **`q_tick` の射程**（`32` §4.2 の適用範囲表）。
        /// 切り捨て（プレイヤーに不利側）であり、`S` が 40 の倍数でないときに切り上げへ退行しないこと。
        /// </summary>
        [Fact]
        public void QTick_IsFloor_AcrossAllRemainders()
        {
            for (long s = 1; s <= 4_000; s++)
                Assert.Equal(s * 25 / 1000, ImpactFunction.QTick(s));
            Assert.Equal(500_000, ImpactFunction.QTick(M4PriceFixture.S0));
            Assert.Equal(775_000, ImpactFunction.QTick(M4PriceFixture.SListed));
        }
    }
}

using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class BL9517BL9519MarketTradingTests
    {
        private const long Seed = 20260828;
        private static readonly EntityId Player = new EntityId(1);
        private static readonly EntityId Rival = new EntityId(2);   // s.CompaniesArr[1]（Listed・S=1,000,000）

        private static TickCtx BareCtx(WorldState s)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), OpeningPool = s.Pool };

        private static WorldState World()
        {
            WorldState s = M2Fixture.Create(Seed);
            s.Debt[0] = Money.Zero;
            return s;
        }

        [Fact]
        public void MarketRoundTrip_IsRecordedInTradeLog_AndShortSwingForfeitsTheRealizedGain()
        {
            WorldState s = World();
            TickCtx ctx = BareCtx(s);
            long qty = ImpactFunction.QTick(s.S[1]);   // S[1] = 1,000,000 の 2.5%（q_tick ちょうど）

            // 脚 1: 安値で買い（A2）
            s.PHat[1] = new Money(1_000);
            s.Tick = new TickIndex(10);
            var vBuy = AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: true, Shares: qty));
            Assert.Equal(AiShareTrading.Verdict.Executed, vBuy);
            Assert.Contains(s.TradeLog, r => r.Kind == TradeKind.A2 && r.Issuer == Rival && r.Qty == qty);

            // 脚 2: 高値で売り（A1）。`dt = 1 ≤ W = 3`。
            s.PHat[1] = new Money(2_000);
            s.Tick = new TickIndex(11);
            var vSell = AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: false, Shares: qty));
            Assert.Equal(AiShareTrading.Verdict.Executed, vSell);
            Assert.Contains(s.TradeLog, r => r.Kind == TradeKind.A1 && r.Issuer == Rival && r.Qty == qty);

            Money forfeit = TradingShortSwing.SettleTick(s, ctx.Buf, Player, s.Tick, in TradingParams.Default);
            Assert.True(forfeit.Raw > 0,
                "短期往復（買 100,000@1,000 → 売 100,000@2,000、dt=1 ≤ W=3）の実現差益が没収されていない");
        }

        /// <summary>
        /// 陽性対照 —— `W` を超えた往復は記録こそ残るが (A) の対象外である
        /// （`M4TradingExploitTests.ShortSwing_DoesNotReachBeyondW` と同型。§7.3「窓の定義」）。
        /// 「記録される」ことと「窓判定で突合されるか」が別であることを固定する。
        /// </summary>
        [Fact]
        public void MarketRoundTrip_BeyondW_IsRecorded_ButNotForfeited()
        {
            WorldState s = World();
            TickCtx ctx = BareCtx(s);
            const long qty = 100_000;

            s.PHat[1] = new Money(1_000);
            s.Tick = new TickIndex(0);
            Assert.Equal(AiShareTrading.Verdict.Executed,
                AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: true, Shares: qty)));

            s.PHat[1] = new Money(2_000);
            s.Tick = new TickIndex(TradingParams.Default.W + 1);   // dt = W+1 > W ⇒ 窓外
            Assert.Equal(AiShareTrading.Verdict.Executed,
                AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: false, Shares: qty)));

            Assert.Equal(2, s.TradeLog.Count);
            Money forfeit = TradingShortSwing.SettleTick(s, ctx.Buf, Player, s.Tick, in TradingParams.Default);
            Assert.Equal(0, forfeit.Raw);
        }

        [Fact]
        public void MarketRoundTrip_Costs_AtLeast_TheDocumentedMinimum()
        {
            WorldState s = World();
            TickCtx ctx = BareCtx(s);
            const long qty = 100_000;   // S[1] = 1,000,000 の 10%（issuer 上限 25% の内側）

            s.PHat[1] = new Money(10_000);
            s.Tick = new TickIndex(0);

            Money paid = LegCashDelta(ctx.Buf,
                () => AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: true, Shares: qty)));
            Assert.True(paid.Raw < 0, "買いの `A-01` 現金脚が流出になっていない");

            Money received = LegCashDelta(ctx.Buf,
                () => AiShareTrading.ApplyT1(ctx, new TradeAiShares(Player, Rival, IsBuy: false, Shares: qty)));
            Assert.True(received.Raw > 0, "売りの `A-01` 現金脚が流入になっていない");

            long paidAbs = -paid.Raw;
            // 往復コスト率 = 1 − 受取/支払（同一 P̂・微小数量のため `Φ` のドリフトは無視できる）。
            long costPpm = (paidAbs - received.Raw) * 1_000_000L / paidAbs;
            Assert.True(costPpm >= 21_111,
                $"往復コストが `docs/core/stock-market.md` §6.4 の下限 2.1111% を下回る（実測 {costPpm / 10_000.0}%、"
                + $"paid={paidAbs} received={received.Raw}）");
        }

        /// <summary>
        /// `exec` が積んだ `Player` の `A-01`（現金）脚だけを切り出す（区間は呼び出し前後の
        /// `buf.Count` で括る。`M4TradingFixture.CompanyCashDelta` の区間限定版）。
        /// </summary>
        private static Money LegCashDelta(LedgerBuffer buf, Func<AiShareTrading.Verdict> exec)
        {
            int from = buf.Count;
            AiShareTrading.Verdict v = exec();
            Assert.Equal(AiShareTrading.Verdict.Executed, v);
            Money t = Money.Zero;
            for (int i = from; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Company == Player && e.Account == Account.A01_Cash) t += e.Amount;
            }
            return t;
        }
    }
}

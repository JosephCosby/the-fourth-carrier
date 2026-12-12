using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    public class BL9528BuybackCashTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;
        private const long Seed = 20260828;

        // ══════════════ done_when 3（前半）: 単発注文は従来どおり通る ══════════════

        /// <summary>
        /// 単発注文（`cashUsedThisTick`省略＝既定 `Money.Zero`）は従来どおり執行される
        /// （既存 `M4CapitalIpoTests.Buyback_Journals_S5_WithPoolLeg` と同型の確認。後方互換の固定）。
        /// </summary>
        [Fact]
        public void SingleOrder_CashUsedThisTickOmitted_ExecutesExactlyAsBefore()
        {
            var s = M4TradingFixture.Listed();
            var q = CapitalActions.QuoteBuyback(s, 0, 10_000, new TickIndex(0), new Money(1_000),
                                                in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.Equal(10_000, q.Shares);
            Assert.False(q.Truncated);
        }

        // ══════════════ done_when 3（後半）: 複数注文が現金制約を超えて執行されない ══════════════

        [Fact]
        public void MultipleBuybacksInSameTick_WithTracking_CumulativePayNeverExceedsOpeningCash()
        {
            var s = M4TradingFixture.Listed();
            s.Cash[0] = new Money(10_000_000);
            var cpNoQtyCap = CP.WithBuybackCap(10_000);   // 量制約を非拘束化
            var buf = new LedgerBuffer();
            EntityId co = M4TradingFixture.Id(s, 0);
            long openingCash = s.Cash[0].Raw;

            long totalPay = 0;
            int executed = 0;
            for (int i = 0; i < 10; i++)
            {
                Money used = CapitalActions.BuybackCashUsedThisTick(buf, co);
                var q = CapitalActions.QuoteBuyback(s, 0, 1_500, new TickIndex(0), new Money(1_000),
                                                    in TP, in cpNoQtyCap, CapitalActions.NoImpact,
                                                    cashUsedThisTick: used);
                if (q.Reason == CapitalRejectReason.None)
                {
                    CapitalActions.ApplyBuyback(s, buf, 0, in q, new TickIndex(0), in cpNoQtyCap);
                    totalPay += q.Pay.Raw;
                    executed++;
                }
            }

            Assert.True(totalPay <= openingCash,
                $"累積支払 {totalPay} が期首現金 {openingCash} を超えた（BL-95-28 の退行）");
            Assert.True(executed >= 1, "現金に余裕があるはずの1本目すら執行されなかった");
            Assert.True(executed < 10,
                "現金制約が一切効かず10本とも全量執行された（陽性対照になっていない構成）");
        }

        [Fact]
        public void PositiveControl_WithoutTracking_CumulativePayExceedsOpeningCash()
        {
            var s = M4TradingFixture.Listed();
            s.Cash[0] = new Money(10_000_000);
            var cpNoQtyCap = CP.WithBuybackCap(10_000);
            var buf = new LedgerBuffer();
            long openingCash = s.Cash[0].Raw;

            long totalPay = 0;
            for (int i = 0; i < 10; i++)
            {
                // `cashUsedThisTick` を渡さない ＝ 常に既定 `Money.Zero`（旧挙動の再現）。
                var q = CapitalActions.QuoteBuyback(s, 0, 1_500, new TickIndex(0), new Money(1_000),
                                                    in TP, in cpNoQtyCap, CapitalActions.NoImpact);
                if (q.Reason == CapitalRejectReason.None)
                {
                    CapitalActions.ApplyBuyback(s, buf, 0, in q, new TickIndex(0), in cpNoQtyCap);
                    totalPay += q.Pay.Raw;
                }
            }

            Assert.True(totalPay > openingCash,
                $"陽性対照が成立していない（累積支払 {totalPay} が期首現金 {openingCash} を超えていない）");
        }

        // ══════════════ 本番配線（`Tick.cs`の`case BuybackShares`）══════════════

        /// <summary>
        /// **本番配線の確認**: `M4PoolFixture.Step`（フルパイプライン。`T1`の`case BuybackShares`
        /// を経由）で同一ティックに複数の `BuybackShares` コマンドを流しても、`A-01` 現金脚の
        /// 流出合計が期首現金を超えない。`Verify` も通ることを確認する。
        /// </summary>
        [Fact]
        public void ProductionWiring_MultipleBuybackOrdersInOneTick_CashOutflowNeverExceedsOpening()
        {
            WorldState s = M4PoolFixture.Create(Seed);
            s.Cash[0] = new Money(50_000_000);
            long opening = s.Cash[0].Raw;
            EntityId player = new EntityId(1);

            var cmds = new ICommand[10];
            for (int i = 0; i < cmds.Length; i++) cmds[i] = new BuybackShares(player, 1_000);

            var r = M4PoolFixture.Step(s, cmds);
            Assert.True(r.Verify.Ok, r.Verify.ToString());

            Money outflow = Money.Zero;
            for (int i = 0; i < r.Ctx.Buf.Count; i++)
            {
                JournalEntry e = r.Ctx.Buf.At(i);
                if (e.Fs == FsCode.S5 && e.Company == player && e.Account == Account.A01_Cash)
                    outflow -= e.Amount;
            }
            Assert.True(outflow.Raw > 0, "自社株買いが1本も執行されていない（対照として無意味）");
            Assert.True(outflow.Raw <= opening,
                $"本番配線経由でも累積流出 {outflow.Raw} が期首現金 {opening} を超えた");
        }

        // ══════════════ done_when 4: Verify の I-2/I-3 がこの局面を捕まえるか ══════════════

        [Fact]
        public void PreFixScenario_DrivesCompanyCashNegative_ButNoVerifyIdentityCatchesIt()
        {
            WorldState s = M4PoolFixture.Create(Seed);
            s.Cash[0] = new Money(10_000_000);
            var cpNoQtyCap = CP.WithBuybackCap(10_000);
            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            M4PoolFixture.CaptureOpening(ctx);

            for (int i = 0; i < 10; i++)
            {
                // 旧挙動の再現: `cashUsedThisTick` を渡さない。
                var q = CapitalActions.QuoteBuyback(s, 0, 1_500, new TickIndex(0), new Money(1_000),
                                                    in TP, in cpNoQtyCap, CapitalActions.NoImpact);
                if (q.Reason == CapitalRejectReason.None)
                    CapitalActions.ApplyBuyback(s, ctx.Buf, 0, in q, new TickIndex(0), in cpNoQtyCap);
            }

            VerifyResult result = M4PoolFixture.CloseAndVerify(ctx);

            Assert.True(s.Cash[0].Raw < 0,
                $"陽性対照が成立していない（期末現金 {s.Cash[0].Raw} が負に沈んでいない）");
            Assert.True(result.Ok,
                "Verify が旧挙動由来の負の現金を検出した（本テストの前提が変わっている）: "
                + result.ToString());
            Assert.False(M4PoolFixture.Has(result, "I-2"), "I-2 は負の現金局面でも成立するはずである");
        }
    }
}

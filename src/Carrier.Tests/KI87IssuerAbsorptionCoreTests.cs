using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    public class KI87IssuerAbsorptionCoreTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        // ══ 新規テスト(ii): QuoteBuyback.BasePriceがR<PでΦを反映し、R>Pでは不変 ══════════════

        [Fact]
        public void QuoteBuyback_BasePrice_ReflectsSelfImpact_OnlyWhenAdverseSelectsP()
        {
            // ── Case A: R_t(=900) < P̂(=1,000) ⇒ adverse = max(R,P) は P 側を選ぶ ──
            var sA0 = M4TradingFixture.Listed();
            M4TradingFixture.FillPriceHist(sA0, M4TradingFixture.Player, price: 900, vol: 0, count: 4);
            var qA0 = CapitalActions.QuoteBuyback(sA0, M4TradingFixture.Player, 1, new TickIndex(0),
                sA0.PHat[M4TradingFixture.Player], in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(CapitalRejectReason.None, qA0.Reason);

            var sA1 = M4TradingFixture.Listed();
            M4TradingFixture.FillPriceHist(sA1, M4TradingFixture.Player, price: 900, vol: 0, count: 4);
            sA1.CumAbsorb[M4TradingFixture.Player] = 50_000;   // 自社株買いが積んだ状態を模す
            var qA1 = CapitalActions.QuoteBuyback(sA1, M4TradingFixture.Player, 1, new TickIndex(0),
                sA1.PHat[M4TradingFixture.Player], in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(CapitalRejectReason.None, qA1.Reason);

            Assert.True(qA1.BasePrice.Raw > qA0.BasePrice.Raw,
                $"R<Pの局面でCumAbsorbを増やしてもBasePriceが上昇しない（{qA0.BasePrice.Raw} → {qA1.BasePrice.Raw}）");

            // ── Case B: R_t(=1,100) > P̂(=1,000) を、CumAbsorb=50,000後のPでも上回る量で維持
            //    ⇒ adverse = max(R,P) は常に R 側を選ぶ ⇒ CumAbsorb を変えても BasePrice は不変 ──
            var sB0 = M4TradingFixture.Listed();
            M4TradingFixture.FillPriceHist(sB0, M4TradingFixture.Player, price: 1_100, vol: 0, count: 4);
            var qB0 = CapitalActions.QuoteBuyback(sB0, M4TradingFixture.Player, 1, new TickIndex(0),
                sB0.PHat[M4TradingFixture.Player], in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(CapitalRejectReason.None, qB0.Reason);

            var sB1 = M4TradingFixture.Listed();
            M4TradingFixture.FillPriceHist(sB1, M4TradingFixture.Player, price: 1_100, vol: 0, count: 4);
            sB1.CumAbsorb[M4TradingFixture.Player] = 50_000;
            var qB1 = CapitalActions.QuoteBuyback(sB1, M4TradingFixture.Player, 1, new TickIndex(0),
                sB1.PHat[M4TradingFixture.Player], in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(CapitalRejectReason.None, qB1.Reason);

            Assert.Equal(qB0.BasePrice.Raw, qB1.BasePrice.Raw);
        }

        // ══ 新規テスト(iv): VerifyMarketPrice の INV-M-DOM が自社のCumAbsorb注入を検出する ══════

        [Fact]
        public void VerifyMarketPrice_INV_M_DOM_PositiveControl_CatchesSelfCumAbsorbViolation()
        {
            var s = WorldState.CreateMinimal(masterSeed: 44);
            for (int c = 0; c < Dim.Companies; c++)
            {
                s.S[c] = M4PriceFixture.S0;
                s.PHat[c] = new Money(M4PriceFixture.P0);
            }
            var ctx = new TickCtx
            {
                S = s,
                Buf = new LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = Array.Empty<ICommand>(),
            };
            Tick.T0_ValidateCommands(ctx);
            // |λ·CumAbsorb/S| = 0.35 × 23 = 8.05 > 8（company=0＝PlayerSlot。M4PriceInvariantRideTests
            // の陽性対照と同じ境界値を自社の CumAbsorb 側へ注入する）。
            s.CumAbsorb[CapitalActions.PlayerSlot] = 23 * M4PriceFixture.S0;

            var r = new VerifyResult();
            VerifyMarketPrice.Run(ctx, r);
            Assert.Contains(r.Violations, v => v.Id == "INV-M-DOM");
        }

        // ══ 新規テスト(v): 定義域境界付近での数量切り下げ（クランプではなく拒否でもない）══════

        [Fact]
        public void QuoteBuyback_TruncatesQuantity_NearImpactDomainBoundary_KeepsPostStateInDomain()
        {
            var s = M4TradingFixture.Listed();   // S=1,000,000・PHat=1,000・Cash=100,000,000,000
            const int player = M4TradingFixture.Player;
            // 定義域境界 |A/S| ≤ 8/0.35 ≈ 22.857 の直前（S=1,000,000 なら A ≈ 22,857,142 が上限）。
            s.CumAbsorb[player] = 22_850_000;
            Fx lambda = PriceParams.Lambda;
            Assert.True(ImpactFunction.InDomain(lambda, s.CumAbsorb[player], s.S[player]),
                "テスト前提が崩れている: 初期状態が既に定義域外");

            var q = CapitalActions.QuoteBuyback(s, player, 20_000, new TickIndex(0),
                s.PHat[player], in TP, in CP, CapitalActions.ConvexWalk);

            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.True(q.Shares > 0, "境界付近でも全量拒否されている（切り下げではなく拒否になっている）");
            Assert.True(q.Shares < 20_000, "要求量がそのまま通っている（定義域切り下げが効いていない）");

            long postA = s.CumAbsorb[player] + q.Shares;
            long postS = s.S[player] - q.Shares;
            Assert.True(ImpactFunction.InDomain(lambda, postA, postS),
                $"切り下げ後もA={postA}・S={postS}が定義域外のまま約定した（保険が機能していない）");
        }
    }
}

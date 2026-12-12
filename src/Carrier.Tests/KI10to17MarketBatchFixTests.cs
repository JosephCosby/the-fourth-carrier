using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public class KI10to17MarketBatchFixTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        /// <summary>
        /// `M4TradingFixture.Listed()` は `#56 listed_since`（資本政策の可否）を立てるだけで、
        /// `Company.Listed`（`T16_PriceFormation` の DCF・出来高ループの入場条件）はプレイヤーに
        /// ついて立てない（`Unlisted()` が `c ∈ {1,2,3}` のみへ `Listed=true` を置くため）。
        /// `T16` を直接呼ぶ検査ではこちらを別途立てる必要がある。
        /// </summary>
        private static void MarkPlayerListed(WorldState s)
        {
            Company c0 = s.CompaniesArr[0];
            c0.Listed = true;
            s.CompaniesArr[0] = c0;
        }

        private static int CountTradeLogByIssuer(WorldState s, EntityId issuer)
        {
            int n = 0;
            for (int i = 0; i < s.TradeLog.Count; i++) if (s.TradeLog[i].Issuer == issuer) n++;
            return n;
        }

        [Fact]
        public void PayFor_TinyBuyback_FeeIsBoundByFMin_NotJustFRate()
        {
            WorldState s = M4TradingFixture.Listed();
            // `PoolPositionLimits.TotalAssets` は `s.Accounts[]`（生の勘定残高）を見る —— `s.Cash[]`
            // とは独立な配列であるため、総資産を持たせるにはこちらへ明示的に積む必要がある。
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(M4TradingFixture.CashCu);
            Money basePrice = new Money(1_000);
            const long n = 1;   // 極小口 —— gross ≈ 1,000 CU

            Money gross = Money.Abs(ImpactFunction.CashDelta(
                basePrice, s.S[0], s.CumAbsorb[0], s.CumAbsorb[0] + n, PriceParams.Lambda));
            Money expectedFee = ImpactFunction.Fee(gross, PoolPositionLimits.TotalAssets(s, 0));
            Money rateOnlyFee = ImpactFunction.FeeRateOnly(gross);

            // 陽性対照が空振りしていないこと（f_min が f_rate を上回る極小口になっている）
            Assert.True(expectedFee.Raw > rateOnlyFee.Raw,
                $"f_min({expectedFee.Raw}) が f_rate 単独({rateOnlyFee.Raw})を上回らない —— 検査点が空振り");

            Money pay = CapitalActions.PayFor(s, 0, n, basePrice, in TP, CapitalActions.ConvexWalk);
            Assert.Equal((gross + expectedFee).Raw, pay.Raw);
        }

        /// <summary>対照（増資側 `RcvFor`）: 極小口の受取からも `f_min` が正しく控除される。</summary>
        [Fact]
        public void RcvFor_TinyIssue_FeeIsBoundByFMin_NotJustFRate()
        {
            WorldState s = M4TradingFixture.Listed();
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(M4TradingFixture.CashCu);
            Money basePrice = new Money(1_000);
            const long m = 1;

            Money gross = Money.Abs(ImpactFunction.CashDelta(
                basePrice, s.S[0], s.CumAbsorb[0], s.CumAbsorb[0] - m, PriceParams.Lambda));
            Money expectedFee = ImpactFunction.Fee(gross, PoolPositionLimits.TotalAssets(s, 0));
            Money rateOnlyFee = ImpactFunction.FeeRateOnly(gross);
            Assert.True(expectedFee.Raw > rateOnlyFee.Raw);

            Money expectedRcv = gross.Raw - expectedFee.Raw < 0 ? Money.Zero : new Money(gross.Raw - expectedFee.Raw);
            Money rcv = CapitalActions.RcvFor(s, 0, m, basePrice, in TP, CapitalActions.ConvexWalk);
            Assert.Equal(expectedRcv.Raw, rcv.Raw);
        }

        [Fact]
        public void CapitalAuthorization_ExhaustedWindow_CannotBeReProposedBeforeExpiry()
        {
            WorldState s = M4TradingFixture.Listed();
            var proposeAt = new TickIndex(0);
            Assert.True(CapitalAuthorization.Propose(s, 0, 1_000, proposeAt, in CP));

            var effective = new TickIndex(proposeAt.Value + CP.DAuth);
            Assert.Equal(AuthState.Effective, CapitalAuthorization.StateAt(s, effective, in CP));

            CapitalAuthorization.Consume(s, 1_000);
            Assert.Equal(0, s.AuthRemaining);

            // 陽性対照が空振りしていないこと: 使い切った直後でもまだ失効はしていない
            Assert.True(effective.Value < s.AuthExpiry.Value);

            Assert.Equal(AuthState.Effective, CapitalAuthorization.StateAt(s, effective, in CP));
            Assert.Equal(AuthRejectReason.AlreadyOutstanding,
                CapitalAuthorization.CanPropose(s, 0, 500, effective, in CP));
        }

        /// <summary>対照（回帰防止）: 失効後は引き続き再付議できる。</summary>
        [Fact]
        public void CapitalAuthorization_AfterExpiry_CanBeReProposed()
        {
            WorldState s = M4TradingFixture.Listed();
            var proposeAt = new TickIndex(0);
            Assert.True(CapitalAuthorization.Propose(s, 0, 1_000, proposeAt, in CP));
            CapitalAuthorization.Consume(s, 1_000);

            TickIndex afterExpiry = s.AuthExpiry;
            Assert.Equal(AuthState.Expired, CapitalAuthorization.StateAt(s, afterExpiry, in CP));
            Assert.Equal(AuthRejectReason.None,
                CapitalAuthorization.CanPropose(s, 0, 500, afterExpiry, in CP));
        }

        /// <summary>
        /// **`Pay(n)` は既存の累積純吸収 `#45 CumAbsorb`（＝ `fromA`）に依存しないはず**
        /// （`32` §9.1 の式は `n` のみの関数。`β_t·P_t(A_from) ≡ B_t` の恒等式による）。
        /// </summary>
        [Fact]
        public void PayFor_IsInvariantToExistingCumAbsorb()
        {
            WorldState s1 = M4TradingFixture.Listed();
            WorldState s2 = M4TradingFixture.Listed();
            s2.CumAbsorb[0] = 50_000;   // 既に自社株買いを重ねてきたことを模す
            Money basePrice = new Money(1_000);
            const long n = 10_000;

            Money pay1 = CapitalActions.PayFor(s1, 0, n, basePrice, in TP, CapitalActions.ConvexWalk);
            Money pay2 = CapitalActions.PayFor(s2, 0, n, basePrice, in TP, CapitalActions.ConvexWalk);

            Assert.Equal(pay1.Raw, pay2.Raw);
        }

        /// <summary>対照（増資側 `Rcv(m)`。`CumAbsorb` が負に振れた状態でも不変）。</summary>
        [Fact]
        public void RcvFor_IsInvariantToExistingCumAbsorb()
        {
            WorldState s1 = M4TradingFixture.Listed();
            WorldState s2 = M4TradingFixture.Listed();
            s2.CumAbsorb[0] = -30_000;   // 既に増資を重ねてきたことを模す
            Money basePrice = new Money(1_000);
            const long m = 10_000;

            Money rcv1 = CapitalActions.RcvFor(s1, 0, m, basePrice, in TP, CapitalActions.ConvexWalk);
            Money rcv2 = CapitalActions.RcvFor(s2, 0, m, basePrice, in TP, CapitalActions.ConvexWalk);

            Assert.Equal(rcv1.Raw, rcv2.Raw);
        }

        [Fact]
        public void PayFor_PositiveControl_BuggyFromAWalk_IsNotInvariant()
        {
            WorldState s = M4TradingFixture.Listed();
            s.CumAbsorb[0] = 50_000;
            Money basePrice = new Money(1_000);
            const long n = 10_000;

            ImpactAmount buggyWalk = (bp, sOut, fromA, toA) =>
                Money.Abs(ImpactFunction.CashDelta(bp, sOut, fromA, toA, PriceParams.Lambda));

            Money payFixed = CapitalActions.PayFor(s, 0, n, basePrice, in TP, CapitalActions.ConvexWalk);
            Money payBuggy = CapitalActions.PayFor(s, 0, n, basePrice, in TP, buggyWalk);

            Assert.NotEqual(payFixed.Raw, payBuggy.Raw);
        }

        /// <summary>
        /// **AI 競合株の買い注文は `q_tick = ⌊0.025·S⌋` を超えると切り下げられる**
        /// （`32` §4.2 適用範囲表。全量拒否ではなく部分約定）。
        /// </summary>
        [Fact]
        public void TradeAiShares_Buy_TruncatesAtQTick_InsteadOfExecutingFull()
        {
            WorldState s = M4TradingFixture.Listed();
            const int issuer = 1;   // Unlisted() が Listed=true に置く AI スロット
            s.S[issuer] = 1_000_000;
            s.PHat[issuer] = new Money(1_000);
            // 建玉上限（§5.1 X·総資産）を検査の主役にしないため、自社の総資産を厚く積む
            // （`PoolPositionLimits.TotalAssets` は `s.Cash[]` とは独立の `s.Accounts[]` を見る）。
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(M4TradingFixture.CashCu);
            long qTick = ImpactFunction.QTick(s.S[issuer]);
            long requested = qTick * 3;
            Assert.True(requested > qTick);   // 陽性対照が空振りしていないこと

            var cmd = new TradeAiShares(M4TradingFixture.Id(s, 0), M4TradingFixture.Id(s, issuer),
                                        IsBuy: true, Shares: requested);
            TickCtx ctx = M4PoolFixture.BareCtx(s);
            AiShareTrading.Verdict v = AiShareTrading.ApplyT1(ctx, cmd);

            Assert.Equal(AiShareTrading.Verdict.Executed, v);
            Assert.Equal(qTick, ctx.S.Hold[issuer]);
        }

        /// <summary>
        /// **自社株買いは `q_tick` を超えると切り下げられる**（期間あたり取得量上限を陽性対照的に
        /// 緩めた世界でのみ観測可能 —— 既定パラメータでは §9.4 の上限が常に先に拘束するため）。
        /// </summary>
        [Fact]
        public void QuoteBuyback_TruncatesAtQTick_WhenRateCapIsLoosened()
        {
            WorldState s = M4TradingFixture.Listed();
            CapitalParams cpLooseRate = CP.WithBuybackCap(10_000);   // 100%/4ティック（陽性対照専用）
            long qTick = ImpactFunction.QTick(s.S[0]);
            long requested = qTick * 4;

            var q = CapitalActions.QuoteBuyback(s, 0, requested, new TickIndex(0), s.PHat[0],
                                                in TP, in cpLooseRate, CapitalActions.ConvexWalk);

            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.True(q.Truncated);
            Assert.Equal(qTick, q.Shares);
        }

        /// <summary>
        /// **増資は `q_tick` を超えると切り下げられる**（発行承認枠・`ω_liq` プール枠のいずれも
        /// 緩い世界でのみ観測可能。§4.2「併存し、最小のものが拘束する」）。
        /// </summary>
        [Fact]
        public void QuoteIssue_TruncatesAtQTick_WhenAuthAndPoolAreLoose()
        {
            WorldState s = M4TradingFixture.Listed();
            long gMax = CapitalAuthorization.MaxResolutionShares(s.S[0], in CP);   // 7%
            M4TradingFixture.GrantAuth(s, gMax, new TickIndex(0), in CP);
            long qTick = ImpactFunction.QTick(s.S[0]);
            Assert.True(qTick < gMax, "q_tick(2.5%) が g_max(7%) 以上 —— 陽性対照が成立しない前提崩れ");

            var q = CapitalActions.QuoteIssue(s, 0, gMax, new TickIndex(CP.DAuth), s.PHat[0],
                                              in TP, in CP, CapitalActions.ConvexWalk);

            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.True(q.Truncated);
            Assert.Equal(qTick, q.Shares);
        }

        [Fact]
        public void T16_PriceFormation_WritesActualTradedVolume_NotZero()
        {
            WorldState s = M4TradingFixture.Listed();
            MarkPlayerListed(s);
            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            ctx.TradeVolumeThisTick[0] = 12_345;

            Tick.T16_PriceFormation(ctx);

            int head = (s.PriceHistHead[0] - 1 + Dim.RingLen) % Dim.RingLen;
            Assert.Equal(12_345, s.PriceHistVol[0 * Dim.RingLen + head]);
        }

        /// <summary>`T1` の自社株買い成立は `TradeVolumeThisTick` へ積まれ、`T16` まで届くはず。</summary>
        [Fact]
        public void FullPipeline_Buyback_VolumeFlowsFromT1ToPriceHist()
        {
            WorldState s = M4TradingFixture.Listed();
            MarkPlayerListed(s);
            const long requested = 10_000;
            TickCtx ctx = BareCtx(s, new BuybackShares(M4TradingFixture.Id(s, 0), requested));
            ctx.OpeningPool = s.Pool;

            Tick.T1_ApplyCommands(ctx);
            long executed = ctx.TradeVolumeThisTick[0];
            Assert.True(executed > 0, "自社株買いが 1 株も執行されていない（検査の前提が崩れている）");
            Assert.Equal(requested, executed);   // 既定パラメータでは q_tick・取得量上限とも十分な余地がある

            Tick.T16_PriceFormation(ctx);
            int head = (s.PriceHistHead[0] - 1 + Dim.RingLen) % Dim.RingLen;
            Assert.Equal(executed, s.PriceHistVol[0 * Dim.RingLen + head]);
        }

        /// <summary>上場 AI 競合株の売買も出来高へ積まれる（銘柄＝発行体。自社株とは独立に集計）。</summary>
        [Fact]
        public void TradeAiShares_Buy_AccumulatesIntoTradeVolumeThisTick()
        {
            WorldState s = M4TradingFixture.Listed();
            const int issuer = 1;
            s.S[issuer] = 1_000_000;
            s.PHat[issuer] = new Money(1_000);
            s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(Account.A01_Cash))] = new Money(M4TradingFixture.CashCu);
            const long qty = 1_000;

            var cmd = new TradeAiShares(M4TradingFixture.Id(s, 0), M4TradingFixture.Id(s, issuer),
                                        IsBuy: true, Shares: qty);
            TickCtx ctx = M4PoolFixture.BareCtx(s);
            AiShareTrading.Verdict v = AiShareTrading.ApplyT1(ctx, cmd);

            Assert.Equal(AiShareTrading.Verdict.Executed, v);
            Assert.Equal(qty, ctx.TradeVolumeThisTick[issuer]);
            Assert.Equal(0, ctx.TradeVolumeThisTick[0]);   // 自社（プレイヤー）側は動かない
        }

        /// <summary>
        /// **AI 競合の倒産は §5.6.1①②⑤を執行するはず**: 上場廃止・株式の無価値化・
        /// 未確定レッグの破棄。加えて、上場廃止（①）により `AiShareTrading.ApplyT1` の
        /// 既存の `Listed` 検査が発火し、ゾンビ銘柄の約定が閉じることを回帰確認する
        /// （`docs/62` 攻撃#11・類型⑦の実証箇所）。
        ///
        /// **③（投資有価証券評価損の計上）はスキップする**（`A-09` が発行体別の簿価内訳を
        /// 持たない集計勘定であり、正本にも実装にも簿価の帰属方法が無いため。`Tick.cs` の
        /// `T12_AiBankruptcy` のコメントに理由を明記——本ファイルはその不在を検査しない）。
        /// </summary>
        [Fact]
        public void T12_AiBankruptcy_DelistsZeroesPrice_DiscardsLegs_ClosesZombieTradingGap()
        {
            WorldState s = M4TradingFixture.Listed();
            const int issuer = 1;   // 上場済み AI 競合
            EntityId issuerId = M4TradingFixture.Id(s, issuer);
            s.PHat[issuer] = new Money(2_000);
            s.NegStreak[issuer] = 1;             // 次の 1 回で閾値 2 に到達させる
            s.Cash[issuer] = new Money(-1);
            s.Undrawn[issuer] = Money.Zero;

            M4TradingFixture.Rec(s, 0, TradeKind.A1, issuerId, 100, 1_000);
            Assert.Equal(1, CountTradeLogByIssuer(s, issuerId));   // 陽性対照の前提確認

            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T12_AiBankruptcy(ctx);

            Assert.False(s.CompaniesArr[issuer].Active);
            Assert.False(s.CompaniesArr[issuer].Listed, "§5.6.1① 上場廃止が未実行");
            Assert.True(s.PHat[issuer].Raw == 0, "§5.6.1② 株式の無価値化（P_j←0）が未実行");
            Assert.Equal(0, CountTradeLogByIssuer(s, issuerId));   // §5.6.1⑤

            // 回帰確認: 倒産後は買い注文が IssuerNotTradable で拒否される（ゾンビ銘柄の約定が閉じる）
            var buyCmd = new TradeAiShares(M4TradingFixture.Id(s, 0), issuerId, IsBuy: true, Shares: 1_000);
            TickCtx tctx = M4PoolFixture.BareCtx(s);
            AiShareTrading.Verdict v = AiShareTrading.ApplyT1(tctx, buyCmd);
            Assert.Equal(AiShareTrading.Verdict.IssuerNotTradable, v);
        }

        /// <summary>対照（回帰防止）: 健全な AI 競合は倒産処理の対象にならない。</summary>
        [Fact]
        public void T12_AiBankruptcy_HealthyCompany_IsUntouched()
        {
            WorldState s = M4TradingFixture.Listed();
            const int issuer = 1;
            s.PHat[issuer] = new Money(2_000);
            s.Cash[issuer] = new Money(1_000_000);

            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
            Tick.T12_AiBankruptcy(ctx);

            Assert.True(s.CompaniesArr[issuer].Active);
            Assert.True(s.CompaniesArr[issuer].Listed);
            Assert.Equal(2_000, s.PHat[issuer].Raw);
        }
    }
}

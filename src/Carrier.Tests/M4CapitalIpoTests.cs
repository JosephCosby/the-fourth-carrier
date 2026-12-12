using System;
using System.Reflection;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>M4 機構検査 —— 資本政策取引（`32` §9・§14.1）。</summary>
    public class M4CapitalTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        private static Money CompanyTrial(LedgerBuffer buf, EntityId co)
        {
            Money t = Money.Zero;
            for (int i = 0; i < buf.Count; i++) if (buf.At(i).Company == co) t += buf.At(i).Amount;
            return t;
        }

        // ── §9.3 発行承認枠 ──────────────────────────────────────────────
        /// <summary>
        /// **効力発生は付議 + `D_auth`、失効は効力発生 + 8。両境界を `t` を掃引して固定する。**
        /// 段の配置に依存しないこと（判定は `StateAt` に集約）も同時に見る。
        /// </summary>
        [Fact]
        public void Auth_Boundaries_ArePinned_SweptOverT()
        {
            for (int t0 = 0; t0 <= 30; t0++)
            {
                var s = M4TradingFixture.Listed(tick: t0);
                Assert.Equal(AuthRejectReason.None, CapitalAuthorization.CanPropose(s, 0, 50_000, new TickIndex(t0), in CP));
                Assert.True(CapitalAuthorization.Propose(s, 0, 50_000, new TickIndex(t0), in CP));

                for (int d = 0; d < CP.DAuth; d++)
                {
                    Assert.Equal(AuthState.Pending, CapitalAuthorization.StateAt(s, new TickIndex(t0 + d), in CP));
                    Assert.Equal(0, CapitalAuthorization.AvailableAt(s, new TickIndex(t0 + d), in CP));
                }
                for (int d = CP.DAuth; d < CP.DAuth + CP.AuthValidity; d++)
                {
                    Assert.Equal(AuthState.Effective, CapitalAuthorization.StateAt(s, new TickIndex(t0 + d), in CP));
                    Assert.Equal(50_000, CapitalAuthorization.AvailableAt(s, new TickIndex(t0 + d), in CP));
                }
                var expiry = new TickIndex(t0 + CP.DAuth + CP.AuthValidity);
                Assert.Equal(AuthState.Expired, CapitalAuthorization.StateAt(s, expiry, in CP));
                Assert.Equal(0, CapitalAuthorization.AvailableAt(s, expiry, in CP));
            }
        }

        /// <summary>FR-849①: 未使用分は**消滅する**（繰り越さない。検査点 V-C1）。</summary>
        [Fact]
        public void VC1_Auth_UnusedFrame_IsExtinguishedAtExpiry()
        {
            var s = M4TradingFixture.Listed();
            CapitalAuthorization.Propose(s, 0, 50_000, new TickIndex(0), in CP);
            var expiry = new TickIndex(CP.DAuth + CP.AuthValidity);
            CapitalAuthorization.Step(s, expiry, in CP);
            Assert.Equal(0, s.AuthRemaining);
            Assert.False(s.AuthPendingTick.HasValue);
        }

        /// <summary>`g ≤ g_max = 0.07·S`（切り捨て）。超過は**拒否**（切り下げない）。</summary>
        [Fact]
        public void Auth_GMax_IsSevenPercentOfS()
        {
            var s = M4TradingFixture.Listed();
            long gMax = CapitalAuthorization.MaxResolutionShares(s.S[0], in CP);
            Assert.Equal(70_000, gMax);                                  // 0.07 × 1,000,000
            Assert.Equal(AuthRejectReason.None, CapitalAuthorization.CanPropose(s, 0, gMax, new TickIndex(0), in CP));
            Assert.Equal(AuthRejectReason.ExceedsGMax,
                CapitalAuthorization.CanPropose(s, 0, gMax + 1, new TickIndex(0), in CP));
        }

        /// <summary>FR-849②: **ブラックアウト中は付議できない**（吸収層の空文化を防ぐ）。`t` を掃引する。</summary>
        [Fact]
        public void FR849_2_Auth_CannotBeProposedDuringBlackout_SweptOverT()
        {
            for (int te = 0; te < 20; te++)
            {
                var s = M4TradingFixture.Listed();
                M4TradingFixture.PlaceBlackout(s, te);
                for (int t = 0; t < 40; t++)
                {
                    bool inBo = TradingBlackout.IsBlackout(s, new TickIndex(t));
                    AuthRejectReason r = CapitalAuthorization.CanPropose(s, 0, 10_000, new TickIndex(t), in CP);
                    if (inBo) Assert.Equal(AuthRejectReason.Blackout, r);
                    else Assert.NotEqual(AuthRejectReason.Blackout, r);
                }
            }
        }

        /// <summary>都度の発行承認（FR-849①）: 有効な枠がある間は重ねて付議できない。</summary>
        [Fact]
        public void Auth_IsPerResolution_NotStanding()
        {
            var s = M4TradingFixture.Listed();
            CapitalAuthorization.Propose(s, 0, 50_000, new TickIndex(0), in CP);
            Assert.Equal(AuthRejectReason.AlreadyOutstanding,
                CapitalAuthorization.CanPropose(s, 0, 10_000, new TickIndex(3), in CP));
        }

        // ── §9.4 期間あたりの取得量上限 ─────────────────────────────────────
        /// <summary>取得量上限 ＝ `0.02·S`／4 ティック。超過分は**切り下げて執行**する。</summary>
        [Fact]
        public void FR850_BuybackRateCap_TruncatesQuantity()
        {
            var s = M4TradingFixture.Listed();
            var q = CapitalActions.QuoteBuyback(s, 0, 30_000, new TickIndex(0), new Money(1_000),
                                                in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.Equal(20_000, q.Shares);          // 0.02 × 1,000,000
            Assert.True(q.Truncated);
        }

        /// <summary>
        /// **窓は `t` を掃引しないと壊れ方が見えない。**
        /// 12 ティック連続で上限いっぱいの買戻を試み、**毎ティックで窓合計が上限以下**であることを見る。
        /// `RollBuybackWindow` を呼ばないと `t+4` で古い数量が残る（陽性対照は `M4TradingExploitTests`）。
        /// </summary>
        [Fact]
        public void FR850_BuybackWindow_NeverExceedsCap_Over12Ticks()
        {
            var s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            for (int t = 0; t < 12; t++)
            {
                var q = CapitalActions.QuoteBuyback(s, 0, 1_000_000, new TickIndex(t), new Money(1_000),
                                                    in TP, in CP, CapitalActions.NoImpact);
                if (q.Reason == CapitalRejectReason.None)
                    CapitalActions.ApplyBuyback(s, buf, 0, in q, new TickIndex(t), in CP);

                long used = CapitalActions.BuybackRecentSum(s, in CP);
                // **`S_t` は執行時点の発行済株式数**（`32` §9.4 は「執行後」と書いていない）。
                // 自社株買いは `S` を減らすため、窓内に消却された分を戻して測る（→ 欠陥 DF-11）。
                long cap = CapitalActions.BuybackCapShares(s.S[0] + used, in CP);
                Assert.True(used <= cap, $"t={t}: 窓合計 {used} > 上限 {cap}");
                CapitalActions.RollBuybackWindow(s, new TickIndex(t), in CP);
            }
        }

        /// <summary>FR-869: 買い戻した自社株は**即時消却**する。金庫株の状態を持たない。</summary>
        [Fact]
        public void FR869_Buyback_CancelsImmediately_NoTreasuryStock()
        {
            var s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            long s0 = s.S[0], f0 = s.FriendlyShares[0];
            var q = CapitalActions.QuoteBuyback(s, 0, 10_000, new TickIndex(0), new Money(1_000),
                                                in TP, in CP, CapitalActions.NoImpact);
            CapitalActions.ApplyBuyback(s, buf, 0, in q, new TickIndex(0), in CP);

            Assert.Equal(s0 - 10_000, s.S[0]);
            Assert.Equal(f0, s.FriendlyShares[0]);            // F^s は不変
            Assert.Equal(0, M4TradingFixture.Sum(buf, Account.E03_TreasuryStockPendingDisposal).Raw);
            // 友好保有比率は上昇する（FR-717）
            CapitalActions.TryFloatRatioBps(s.S[0], s.FriendlyShares[0], out long phi);
            Assert.True(phi < 6_000);
        }

        /// <summary>
        /// 自社株買いの仕訳（`40-02` §3.2）: `E-01 −Pay / A-01 −Pay`（fs = S5）＋ **`A-11 +Pay`**。
        /// **`A-11` の脚を落とすと I-5 が破れる**（が、恒等式では落ちない誤りもあるため常設検査 TR-2 が本命）。
        /// </summary>
        [Fact]
        public void Buyback_Journals_S5_WithPoolLeg()
        {
            var s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            EntityId co = M4TradingFixture.Id(s, 0);
            var q = CapitalActions.QuoteBuyback(s, 0, 10_000, new TickIndex(0), new Money(1_000),
                                                in TP, in CP, CapitalActions.NoImpact);
            CapitalActions.ApplyBuyback(s, buf, 0, in q, new TickIndex(0), in CP);

            Assert.Equal(-q.Pay.Raw, M4TradingFixture.CompanyCashDelta(buf, co).Raw);
            Assert.Equal(q.Pay.Raw, M4TradingFixture.PoolDelta(buf).Raw);
            Assert.Equal(q.Pay.Raw, M4TradingFixture.Sum(buf, Account.E01_PaidInCapital).Raw);
            Assert.Equal(0, CompanyTrial(buf, co).Raw);                    // 会社側は貸借一致
            Assert.Equal(0, M4TradingFixture.CashSum(buf, FsCode.S5).Raw); // 現金の移転（合計に中立）
            // 基準価格は不利側 max(R,P)·(1+h_spread)
            Assert.Equal(1_008, q.BasePrice.Raw);
        }

        // ── §14.1 最低流通株式比率 ────────────────────────────────────────
        /// <summary>
        /// FR-873: **`φ` が φ_min を割る数量は執行されない**（切り下げ。`32` §9.1・§14.1）。
        /// `φ` を φ_min の 1pt 上に置くと、取得量上限より**流通比率ガードが先に効く。**
        /// </summary>
        [Fact]
        public void FR873_FloatRatioGuard_TruncatesBuyback()
        {
            var s = M4TradingFixture.Listed();
            s.FriendlyShares[0] = s.S[0] - s.S[0] * PoolParams.PhiMinBp / PoolParams.Bp - 10_000;   // φ = φ_min + 1pt
            var q = CapitalActions.QuoteBuyback(s, 0, 20_000, new TickIndex(0), new Money(1_000),
                                                in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.True(q.Shares < 20_000, "流通比率ガードが取得量上限より先に効く");
            // 執行後に φ ≥ φ_min を**厳密に**満たす最大数量である
            Assert.True(CapitalActions.FloatRatioOk(s.S[0] - q.Shares, s.FriendlyShares[0], in CP));
            Assert.False(CapitalActions.FloatRatioOk(s.S[0] - q.Shares - 1, s.FriendlyShares[0], in CP));
        }

        /// <summary>`32` §9.6 ③: 消却可能数量 `n_cancel` はガードを満たす最大値。残りは処分待ちへ。</summary>
        [Fact]
        public void FR865_CancellableShares_RespectsGuard()
        {
            long s0 = 1_000_000, na = 100_000;
            long fs = s0 - s0 * PoolParams.PhiMinBp / PoolParams.Bp - 50_000;   // φ = φ_min + 5pt（全量消却すると割る位置）
            long cancel = CapitalActions.CancellableShares(s0, fs, na, in CP);
            Assert.True(CapitalActions.FloatRatioOk(s0 - cancel, fs, in CP));
            Assert.True(cancel < na, "ガードにより全量は消却できない");
            Assert.False(CapitalActions.FloatRatioOk(s0 - cancel - 1, fs, in CP));
        }

        /// <summary>FR-866: プール枯渇時も**上場廃止にしない**。期限は延長する。</summary>
        [Fact]
        public void FR866_DisposalDeadline_IsExtended_NotDelisting()
        {
            var s = M4TradingFixture.Listed();
            s.PendingDisposal = 10_000;
            CapitalActions.ExtendDisposalDeadlineIfNeeded(s, new TickIndex(0), in CP);
            Assert.Equal(CP.DisposalDeadline, s.DisposalDeadline!.Value.Value);
            CapitalActions.ExtendDisposalDeadlineIfNeeded(s, new TickIndex(CP.DisposalDeadline), in CP);
            Assert.Equal(CP.DisposalDeadline * 2, s.DisposalDeadline!.Value.Value);
        }

        [Fact]
        public void FR870_Issue_Dilutes_AndConsumesAuthorizedFrame()
        {
            var s = M4TradingFixture.Listed();
            var buf = new LedgerBuffer();
            long qTick = ImpactFunction.QTick(s.S[0]);
            M4TradingFixture.GrantAuth(s, qTick, new TickIndex(0), in CP);
            CapitalActions.TryFloatRatioBps(s.S[0], s.FriendlyShares[0], out long before);

            var q = CapitalActions.QuoteIssue(s, 0, qTick, new TickIndex(CP.DAuth), new Money(1_000),
                                              in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            CapitalActions.ApplyIssue(s, buf, 0, in q, new TickIndex(CP.DAuth));

            Assert.Equal(1_000_000 + qTick, s.S[0]);
            Assert.Equal(M4TradingFixture.Friendly, s.FriendlyShares[0]);
            Assert.Equal(0, s.AuthRemaining);
            CapitalActions.TryFloatRatioBps(s.S[0], s.FriendlyShares[0], out long after);
            Assert.True(after > before, "増資は φ を上げる（希薄化）");
            // 基準価格は不利側 min(R,P)·(1−h_spread)·(1−d_iss)
            Assert.Equal(962, q.BasePrice.Raw);
            // プール側の脚（払込元はプール）
            Assert.Equal(-q.Rcv.Raw, M4TradingFixture.PoolDelta(buf).Raw);
            Assert.Equal(0, M4TradingFixture.CashSum(buf, FsCode.F3).Raw);
        }

        /// <summary>枠を超える発行は**拒否**（切り下げない —— 決議は離散的な事項である）。</summary>
        [Fact]
        public void VC2_Issue_CannotExceedAuthorizedFrame()
        {
            var s = M4TradingFixture.Listed();
            M4TradingFixture.GrantAuth(s, 10_000, new TickIndex(0), in CP);
            var q = CapitalActions.QuoteIssue(s, 0, 10_001, new TickIndex(CP.DAuth), new Money(1_000),
                                              in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.AuthorizedCapitalExceeded, q.Reason);
            Assert.Equal(0, q.Shares);
        }

        /// <summary>
        /// FR-816・§5.5: **価格面の不利側基準は数量制約を免除しない。**
        /// `Rcv(m) ≤ ω_liq · Pool_t` を超える部分は約定しない（**部分約定**）。
        /// </summary>
        [Fact]
        public void FR816_Issue_IsBoundedByPoolAcceptance()
        {
            var s = M4TradingFixture.Listed();
            s.Pool = new Money(10_000_000);                        // ω_liq·Pool = 3,000,000
            M4TradingFixture.GrantAuth(s, 70_000, new TickIndex(0), in CP);
            var q = CapitalActions.QuoteIssue(s, 0, 70_000, new TickIndex(CP.DAuth), new Money(1_000),
                                              in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.None, q.Reason);
            Assert.True(q.Truncated);
            Assert.True(q.Rcv.Raw <= CapitalActions.PoolAcceptanceCap(s.Pool, in CP).Raw);
            // 1 株増やすと超える（＝ 全判定を満たす最大数量）
            Money over = CapitalActions.RcvFor(s, 0, q.Shares + 1, q.BasePrice, in TP, CapitalActions.NoImpact);
            Assert.True(over.Raw > CapitalActions.PoolAcceptanceCap(s.Pool, in CP).Raw);
        }

        /// <summary>FR-704: 上場前は増資できない（`R_t`・`P_t` が未定義）。</summary>
        [Fact]
        public void FR704_Issue_RequiresListing()
        {
            var s = M4TradingFixture.Unlisted();
            var q = CapitalActions.QuoteIssue(s, 0, 1_000, new TickIndex(0), new Money(1_000),
                                              in TP, in CP, CapitalActions.NoImpact);
            Assert.Equal(CapitalRejectReason.NotListed, q.Reason);
        }

        /// <summary>ブラックアウト中は増資・自社株買いともに拒否される。`t` を掃引する。</summary>
        [Fact]
        public void Blackout_RejectsCapitalActions_SweptOverT()
        {
            for (int te = 0; te < 20; te++)
            {
                var s = M4TradingFixture.Listed();
                M4TradingFixture.PlaceBlackout(s, te);
                M4TradingFixture.GrantAuth(s, 70_000, new TickIndex(0), in CP);
                for (int t = 0; t < 40; t++)
                {
                    bool inBo = TradingBlackout.IsBlackout(s, new TickIndex(t));
                    var bq = CapitalActions.QuoteBuyback(s, 0, 1_000, new TickIndex(t), new Money(1_000),
                                                         in TP, in CP, CapitalActions.NoImpact);
                    var iq = CapitalActions.QuoteIssue(s, 0, 1_000, new TickIndex(t), new Money(1_000),
                                                       in TP, in CP, CapitalActions.NoImpact);
                    Assert.Equal(inBo, bq.Reason == CapitalRejectReason.Blackout);
                    Assert.Equal(inBo, iq.Reason == CapitalRejectReason.Blackout);
                }
            }
        }
    }

    /// <summary>M4 機構検査 —— IPO 公開算定式（`32` §11）。</summary>
    public class M4IpoTests
    {
        private static readonly CapitalParams CP = CapitalParams.Default;
        private static readonly IpoParams IP = IpoParams.Default;

        /// <summary>
        /// **`p*` は厳密な床関数値である**（`32` §11.3 の精度基準「許容誤差 0」）。
        /// `p^{a+b}·n^a ≤ W^a·p_ref^b` かつ `(p+1)` では破れることを、格子上で総当りする。
        /// </summary>
        [Fact]
        public void PStar_IsExactFloorRoot_OverGrid()
        {
            long[] pools = { 1_000_000, 1_000_000_000, 100_000_000_000 };
            long[] prefs = { 1, 97, 751, 100_000 };
            long[] ns = { 1, 1_000, 600_000, 10_000_000 };
            foreach (long pool in pools)
                foreach (long pref in prefs)
                    foreach (long n in ns)
                    {
                        long w = IpoPricing.OmegaPoolK(new Money(pool), in IP).Raw;
                        long p = IpoNumerics.ClearingPrice(w, pref, n, IP.EpsNum, IP.EpsDen);
                        Assert.True(IpoNumerics.IsExactFloorRoot(p, w, pref, n, IP.EpsNum, IP.EpsDen),
                            $"pool={pool} pref={pref} n={n} → p*={p} が床関数値でない");
                    }
        }

        /// <summary>`32` §11.3 性質表「整合性」: `n_IPO·p_ref = ω_IPO·Pool^K` のとき `p* = p_ref`。</summary>
        [Fact]
        public void PStar_BalancedCase_EqualsPRef()
        {
            long[] prefs = { 10, 751, 5_000 };
            long[] ns = { 100, 600_000 };
            foreach (long pref in prefs)
                foreach (long n in ns)
                    Assert.True(IpoPricing.BalancedCaseHolds(pref, n, in IP), $"pref={pref} n={n}");
        }

        /// <summary>
        /// `32` §11.3 性質表: **売れば下がる**（`∂p*/∂n_IPO &lt; 0`）・
        /// **プール残高に応じて上がる**（`∂p*/∂Pool &gt; 0`）。
        /// </summary>
        [Fact]
        public void PStar_Monotonicity_HoldsInBothArguments()
        {
            long w = IpoPricing.OmegaPoolK(new Money(100_000_000_000), in IP).Raw;
            long prev = long.MaxValue;
            for (long n = 100_000; n <= 1_000_000; n += 100_000)
            {
                long p = IpoNumerics.ClearingPrice(w, 751, n, IP.EpsNum, IP.EpsDen);
                Assert.True(p < prev, "募集規模が大きいほど公開価格は下がる");
                prev = p;
            }
            long last = 0;
            for (long pool = 10_000_000_000; pool <= 100_000_000_000; pool += 10_000_000_000)
            {
                long ww = IpoPricing.OmegaPoolK(new Money(pool), in IP).Raw;
                long p = IpoNumerics.ClearingPrice(ww, 751, 600_000, IP.EpsNum, IP.EpsDen);
                Assert.True(p > last, "プールが厚いほど高く売れる");
                last = p;
            }
        }

        /// <summary>
        /// **IPO-1 は §14.3 の定理 2 の基底ケースである**（Blocker B-4）。
        /// `n_IPO ≥ (φ_min/(1−φ_min))·S`（φ_min = 25% で `0.333334·S`）。
        /// </summary>
        [Fact]
        public void IPO1_MinPublicShares_IsPhiMinOverOneMinusPhiMinOfS()
        {
            long min = (PoolParams.PhiMinBp * 1_000_000 + (PoolParams.Bp - PoolParams.PhiMinBp) - 1) / (PoolParams.Bp - PoolParams.PhiMinBp);
            Assert.Equal(min, IpoExecution.MinPublicShares(1_000_000, in CP));
            var x = M4TradingFixture.IpoInputs(s: 1_000_000, nIpo: min);
            var d = IpoExecution.Decide(M4TradingFixture.Unlisted(), 0, in x, new TickIndex(0),
                                        new Money(2_000), new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.True(d.Ipo1FloatBase);

            var x2 = M4TradingFixture.IpoInputs(s: 1_000_000, nIpo: min - 1);
            var d2 = IpoExecution.Decide(M4TradingFixture.Unlisted(), 0, in x2, new TickIndex(0),
                                         new Money(2_000), new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.False(d2.Ipo1FloatBase);
        }

        /// <summary>IPO-2（数量制約）と IPO-3（定義域の保護・上下の係留）。</summary>
        [Fact]
        public void IPO2_And_IPO3_AreEnforced()
        {
            // プールを薄くすると IPO-2 が縛る（p* も下がる）
            var thin = M4TradingFixture.IpoInputs(poolK: 1_000_000);
            var dThin = IpoExecution.Decide(M4TradingFixture.Unlisted(), 0, in thin, new TickIndex(0),
                                            new Money(2_000), new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.False(dThin.Ipo3LowerAnchor, "プールが薄いと p* が 0.5·V̂ を割る（投げ売りの防止）");
            Assert.False(dThin.Ok);

            // Pool^K = 0 は実行不能（調達額 0 の無意味な取引）
            var zero = M4TradingFixture.IpoInputs(poolK: 0);
            var dZero = IpoExecution.Decide(M4TradingFixture.Unlisted(), 0, in zero, new TickIndex(0),
                                            new Money(2_000), new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.False(dZero.Ipo3PoolPositive);
            Assert.False(dZero.Ok);

            // V̂^pub_0 を小さくすると上側係留が効く（オーバープライシングの有界化。R-2）
            var fat = M4TradingFixture.IpoInputs();
            var dFat = IpoExecution.Decide(M4TradingFixture.Unlisted(), 0, in fat, new TickIndex(0),
                                           new Money(100), new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.False(dFat.Ipo3UpperAnchor);
            Assert.False(dFat.Ok);
        }

        /// <summary>FR-890 ④: IPO はブラックアウト中に実行できない。`t` を掃引する。</summary>
        [Fact]
        public void FR890_4_Ipo_IsBlockedDuringBlackout_SweptOverT()
        {
            var x = M4TradingFixture.IpoInputs();
            for (int te = 0; te < 20; te++)
            {
                var s = M4TradingFixture.Unlisted();
                M4TradingFixture.PlaceBlackout(s, te);
                for (int t = 0; t < 40; t++)
                {
                    var d = IpoExecution.Decide(s, 0, in x, new TickIndex(t), new Money(2_000),
                                                new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
                    Assert.Equal(!TradingBlackout.IsBlackout(s, new TickIndex(t)), d.NotBlackout);
                }
            }
        }

        /// <summary>
        /// 検査点 V-I3／V-I4: **`A-01` に入るのは `Rcv` のみ**（`Gross` を計上してから `Fee` を
        /// 流出させる実装は新しい S 経路を作り NFR-013 に違反する）。I-1 が閉じること。
        /// </summary>
        [Fact]
        public void VI3_VI4_IpoJournals_PostRcvOnly_AndBalance()
        {
            var s = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs();
            EntityId co = M4TradingFixture.Id(s, 0);
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(0), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.True(d.Ok);
            Assert.True(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(0), new Money(2_000), new EventBuffer()));

            Assert.Equal(d.Rcv.Raw, M4TradingFixture.CompanyCashDelta(buf, co).Raw);
            Assert.NotEqual(d.Gross.Raw, M4TradingFixture.CompanyCashDelta(buf, co).Raw);
            Assert.Equal(-d.Gross.Raw, M4TradingFixture.Sum(buf, Account.E01_PaidInCapital).Raw);
            Assert.Equal(d.Fee.Raw, M4TradingFixture.Sum(buf, Account.P21_ShareIssuanceCost).Raw);
            Assert.Equal(-d.Rcv.Raw, M4TradingFixture.PoolDelta(buf).Raw);   // プールから出るのは Rcv のみ
            // I-1: 会社側の貸借一致（Δ資産 = Rcv、Δ純資産 = Gross − Fee = Rcv）
            Money trial = Money.Zero;
            for (int i = 0; i < buf.Count; i++) if (buf.At(i).Company == co) trial += buf.At(i).Amount;
            Assert.Equal(0, trial.Raw);
            // P-21 は非現金脚であり fs を持たない（F3 の脚は E-01・A-11 のみ）
            for (int i = 0; i < buf.Count; i++)
                if (buf.At(i).Account == Account.P21_ShareIssuanceCost) Assert.Null(buf.At(i).Fs);
        }

        /// <summary>上場時の状態遷移（`40-02` §4.2 ＋ `32` §11.3）。</summary>
        [Fact]
        public void Ipo_StateTransition_SetsFloatBase_AndOriginOfA()
        {
            var s = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs();
            s.S[0] = x.S;
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(5), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(5), new Money(2_000), new EventBuffer());

            Assert.Equal(x.S + x.NIpo, s.S[0]);
            Assert.Equal(x.S, s.FriendlyShares[0]);          // IPO 前は全株式が友好保有
            Assert.Equal(0, s.CumAbsorb[0]);                 // #45 A = 0（上場時点が原点）
            Assert.Equal(5, s.ListedSince!.Value.Value);
            Assert.True(s.CompaniesArr[0].Listed);
            Assert.Equal(2_000, s.PHat[0].Raw);              // P̂_0 = V̂^pub_0（32 §11.3）
            Assert.True(CapitalActions.FloatRatioOk(s.S[0], s.FriendlyShares[0], in CP));
            // (A) の対象取引 A5 が記録される
            Assert.Single(s.TradeLog);
            Assert.Equal(TradeKind.A5, s.TradeLog[0].Kind);
        }

        /// <summary>
        /// `docs/89`§5.1・§7.1: **上場成立時に`IpoListed`が発行される**（`Halted`とは独立に動作する
        /// 演出トリガの前提）。拒否（成立しない）ときは発行されない。
        /// </summary>
        [Fact]
        public void Docs89_IpoListed_FiresOnSuccess_NotOnRejection()
        {
            var s = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs();
            EntityId co = M4TradingFixture.Id(s, 0);
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(3), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.True(d.Ok);

            var ev = new EventBuffer();
            Assert.True(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(3), new Money(2_000), ev));
            Assert.Contains(ev.Items, e => e is IpoListed listed && listed.Company == co && listed.Tick.Value == 3);
            Assert.Equal(1, M3Fixture.CountEvents<IpoListed>(ev));

            // 拒否（IPO はキャンペーンに 1 回。二度目は s.ListedSince.HasValue で弾かれる）では発行されない
            var ev2 = new EventBuffer();
            Assert.False(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(4), new Money(2_000), ev2));
            Assert.DoesNotContain(ev2.Items, e => e is IpoListed);
        }

        /// <summary>`40-02` §4.4: **拒否は状態を一切変更しない**（再試行の副作用なし）。</summary>
        [Fact]
        public void Ipo_Rejection_DoesNotMutateState()
        {
            var s = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs(nIpo: 100);      // IPO-1 を満たさない
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(0), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.False(d.Ok);
            Assert.False(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(0), new Money(2_000), new EventBuffer()));
            Assert.False(s.ListedSince.HasValue);
            Assert.Equal(0, buf.Count);
            Assert.Equal(0, s.S[0]);
        }

        /// <summary>IPO はキャンペーンに 1 回（FR-718）。</summary>
        [Fact]
        public void FR718_Ipo_HappensOnlyOnce()
        {
            var s = M4TradingFixture.Unlisted();
            var buf = new LedgerBuffer();
            var x = M4TradingFixture.IpoInputs();
            var d = IpoExecution.Decide(s, 0, in x, new TickIndex(0), new Money(2_000),
                                        new Money(1_000_000_000), true, Money.Zero, in CP, in IP);
            Assert.True(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(0), new Money(2_000), new EventBuffer()));
            Assert.False(IpoExecution.Apply(s, buf, 0, in x, in d, new TickIndex(1), new Money(2_000), new EventBuffer()));
        }

        /// <summary>
        /// FR-890 ②: **算定式の入力は公開指標だけである。**
        /// 理論値 `V̂`・調整項 `Ψ`・将来の価格経路・AI 競合の内部状態を持ち込んでいないことを、
        /// **入力構造体のフィールド集合を固定する**ことで機械的に守る。
        /// </summary>
        [Fact]
        public void FR890_2_Inputs_AreExactlyThePublicIndicators()
        {
            var expected = new[]
            {
                "Revenue4", "Ebitda4", "NetIncome4", "Equity", "Debt", "CashAndEquivalents",
                "Subscribers", "Arpu", "ChurnBps", "QualityIndexBps",
                "RfBps", "ErpBps", "ReBps", "PiBps", "GdpIndexBps",
                "PoolK", "S", "NIpo", "GValBps",
            };
            var actual = new System.Collections.Generic.List<string>();
            foreach (FieldInfo f in typeof(IpoPublicInputs).GetFields(BindingFlags.Public | BindingFlags.Instance))
                actual.Add(f.Name);
            actual.Sort(StringComparer.Ordinal);
            Array.Sort(expected, StringComparer.Ordinal);
            Assert.Equal(expected, actual.ToArray());
            // 算定式は WorldState を受け取らない（非公開状態へ到達する経路を型で断つ）
            MethodInfo refPrice = typeof(IpoPricing).GetMethod(nameof(IpoPricing.ReferencePrice))!;
            foreach (ParameterInfo pi in refPrice.GetParameters())
                Assert.NotEqual(typeof(WorldState), pi.ParameterType);
        }

        /// <summary>`EPS ≤ 0`（創業期直後）でも算定式が定義される（`w_E` を落として正規化）。</summary>
        [Fact]
        public void PRef_IsDefined_WhenEpsIsNonPositive()
        {
            var x = M4TradingFixture.IpoInputs(ni4: -50_000_000);
            Money pref = IpoPricing.ReferencePrice(in x, in IP, out _, out bool dropped);
            Assert.True(dropped);
            Assert.True(pref.Raw > 0);
        }

        /// <summary>収益の項は成長を織り込む（§11.3・0b41ff6f k1）: ĝ^val が高いほど p_ref が高く、低い（負）ほど低い。ĝ^val = 0 は従来の式の値。</summary>
        [Fact]
        public void PRef_RisesWithGrowth_AndGrowthZeroKeepsTheOldValue()
        {
            var x = M4TradingFixture.IpoInputs();
            Assert.True(x.NetIncome4.Raw > 0 && x.Equity.Raw > 0);
            x.GValBps = 0;
            Money flat = IpoPricing.ReferencePrice(in x, in IP, out long vRaw, out _);
            Int128 one = Fx.OneRaw;
            Int128 cap = DivRound.Div((Int128)x.NetIncome4.Raw * 10_000, (Int128)x.ReBps, Rounding.Floor);
            Int128 num = (Int128)IP.WeBps * 10_000 * (cap * (one - vRaw) + (Int128)x.Equity.Raw * vRaw)
                       + (Int128)IP.WbBps * 10_000 * (Int128)x.Equity.Raw * one
                       + (Int128)IP.WsBps * IP.MuSBps * (Int128)x.Revenue4.Raw * one;
            Assert.Equal((long)DivRound.Div(num, (Int128)100_000_000 * x.S * one, Rounding.Floor), flat.Raw);
            x.GValBps = PriceFormation.GValMaxBps;
            Money up = IpoPricing.ReferencePrice(in x, in IP, out _, out _);
            x.GValBps = PriceFormation.GValMinBps;
            Money down = IpoPricing.ReferencePrice(in x, in IP, out _, out _);
            Assert.True(up.Raw > flat.Raw && flat.Raw > down.Raw, $"up={up.Raw} flat={flat.Raw} down={down.Raw}");
        }
    }
}

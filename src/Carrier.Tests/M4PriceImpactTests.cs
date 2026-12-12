using System;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// ★陽性対照の隔離置場★ —— **意図的な誤実装**。製品コードから参照されない。
    /// 「違反 0 件」が「検査が壊れている」と区別できるようにするためだけに存在する
    /// （`ForbiddenApiTests.ViolationFixture` と同じ規律）。
    /// </summary>
    internal static class M4ImpactMutants
    {
        /// <summary>
        /// **変異 1**: `40-02` §2.2 の擬似コードを<u>字義どおり</u>実装した数量因子。
        /// `(S/λ)` と `exp(x) − 1` を別々に評価する形。**小さな `q` で係数が下振れする。**
        /// </summary>
        public static Fx QuantityFactorLiteral(long s, long q, Fx lambda)
        {
            if (q == 0) return Fx.Zero;
            Fx xq = Fx.Div(Fx.Mul(lambda, Fx.FromInt(q), Rounding.Nearest), Fx.FromInt(s), Rounding.Nearest);
            return Fx.Mul(Fx.Div(Fx.FromInt(s), lambda, Rounding.Nearest),
                          PriceMath.Exp(xq) - Fx.One, Rounding.Nearest);
        }

        /// <summary>`40-02` §2.2 の擬似コード**そのまま**（数量因子・開始価格の両方が字義どおり）。</summary>
        public static Money CashDeltaLiteral(Money pHat, long s, long aFrom, long aTo, Fx lambda, Fx beta)
        {
            long q = aTo - aFrom;
            if (q == 0) return Money.Zero;
            Money pFrom = ImpactFunction.MarketPrice(pHat, s, aFrom, lambda);
            Fx facB = Fx.Mul(beta, QuantityFactorLiteral(s, q, lambda), Rounding.Nearest);
            return -Fx.MulToMoney(pFrom, facB, Rounding.Ceiling);
        }

        /// <summary>
        /// **変異 2**: 数量因子は本実装（正）のまま、**開始価格だけ**を整数 CU へ丸める形
        /// （`40-02` §2.2 の `Money pFrom = MarketPrice(...)` の字義）。**欠陥 P-5b を単独で切り出す。**
        /// </summary>
        public static Money CashDeltaRoundedPFrom(Money pHat, long s, long aFrom, long aTo, Fx lambda, Fx beta)
        {
            long q = aTo - aFrom;
            if (q == 0) return Money.Zero;
            Money pFrom = ImpactFunction.MarketPrice(pHat, s, aFrom, lambda);
            Fx facB = Fx.Mul(beta, ImpactFunction.QuantityFactor(s, q, lambda), Rounding.Nearest);
            return -Fx.MulToMoney(pFrom, facB, Rounding.Ceiling);
        }

        /// <summary>
        /// **変異 3**: 丸めモードだけを差し替えられる形。`Rounding.Ceiling` を渡すと
        /// **本実装と厳密に一致しなければならない**（`Mutant_MirrorsProduction_UnderCeiling` が検査する）。
        /// これにより「対照が本番と乖離しても誰も落ちない」事故を防ぐ。
        /// </summary>
        public static Money CashDeltaWithRounding(Money pHat, long s, long aFrom, long aTo,
                                                  Fx lambda, Fx beta, Rounding r)
        {
            long q = aTo - aFrom;
            if (q == 0) return Money.Zero;
            Int128 u48 = ImpactFunction.ExponentArg48(lambda, aFrom, s);
            Int128 f48 = PriceMath.MulQ48(PriceMath.ExpInner48(u48),
                                          ImpactFunction.QuantityFactor48(s, q, lambda));
            f48 = PriceMath.MulQ48(f48, PriceMath.ToQ48(beta));
            Int128 psi = DivRound.Div((Int128)pHat.Raw * f48, PriceMath.One48, r);
            return new Money(-DivRound.NarrowToInt64(psi, "mutant"));
        }

    }

    /// <summary>
    /// **`32` §4 マーケットインパクト関数の裏技耐性。**
    /// 「動くこと」ではなく「**攻撃の報酬が構造的に消えていること**」を機械で示すのが目的
    /// （`32` §0「攻撃を難しくするのではなく攻撃の報酬を構造的に消す」）。
    /// </summary>
    public class M4PriceImpactTests
    {
        private readonly ITestOutputHelper _o;
        public M4PriceImpactTests(ITestOutputHelper o) { _o = o; }

        private const long S = M4PriceFixture.S0;
        private static Money P0 => new Money(M4PriceFixture.P0);
        private static Fx L => PriceParams.Lambda;

        // ══ FR-813 前段 —— 凸性 ═══════════════════════════════════════════════

        [Fact]
        public void FR813_Convexity_MarginalPrice_NonDecreasing_Over10000Divisions_FullDomain()
        {
            const int N = 10_000;

            // (a) Φ の定義域全体（自社株の A_self が到達しうる範囲。§4.2.1 (1)(2)）
            long hiFull = (long)(22.8 * S);                       // |λA/S| = 7.98 < 8
            long prev = long.MinValue; int strictFull = 0;
            for (int k = 0; k <= N; k++)
            {
                long a = -hiFull + (2 * hiFull) * k / N;
                Assert.True(ImpactFunction.InDomain(L, a, S), $"走査点が定義域外 A={a}");
                long p = ImpactFunction.MarketPrice(P0, S, a, L).Raw;
                Assert.True(p >= prev, $"[全定義域] 限界価格が減少した: k={k} A={a} P={p} < {prev}");
                if (prev != long.MinValue && p > prev) strictFull++;
                prev = p;
            }

            // (b) 建玉帯 ±θ_max·S（AI 発行体が到達しうる範囲。§4.2.1 (1) の構造的上限）
            long hiPos = (long)(0.25 * S);
            prev = long.MinValue; int strictPos = 0;
            for (int k = 0; k <= N; k++)
            {
                long a = -hiPos + (2 * hiPos) * k / N;
                long p = ImpactFunction.MarketPrice(P0, S, a, L).Raw;
                Assert.True(p >= prev, $"[建玉帯] 限界価格が減少した: k={k} A={a} P={p} < {prev}");
                if (prev != long.MinValue && p > prev) strictPos++;
                prev = p;
            }

            // 非減少だけでは「定数関数」（＝ インパクト無効化）を見逃す。狭義増加の段数を要求する。
            Assert.True(strictFull > 5_000, $"[全定義域] 狭義増加 {strictFull} 段は少なすぎる");
            Assert.True(strictPos > 1_500, $"[建玉帯] 狭義増加 {strictPos} 段は少なすぎる");
            _o.WriteLine($"[FR-813 凸性] 全定義域 ±22.8·S を 10,000 分割: 狭義増加 {strictFull} 段" +
                         $"（P は {ImpactFunction.MarketPrice(P0, S, -hiFull, L).Raw} → " +
                         $"{ImpactFunction.MarketPrice(P0, S, hiFull, L).Raw} CU）");
            _o.WriteLine($"[FR-813 凸性] 建玉帯 ±0.25·S を 10,000 分割: 狭義増加 {strictPos} 段");
        }

        /// <summary>
        /// **FR-813 前段（第 2 の形）: 2 階差分 ≥ 0。**
        /// 増分を「2 階差分が 1 CU の丸めを超える」大きさに採り、**10,000 個の (A₀, Δ) 組**を走査する。
        /// 刻みが細かすぎると 2 階差分（O(λΔ²/S)）が丸めに沈むため、**分解能を満たす刻み**を選ぶ。
        /// </summary>
        [Fact]
        public void FR813_Convexity_SecondDifference_NonNegative_10000Cases()
        {
            var rnd = new M4PriceFixture.Det(0xC0FFEE01);
            long qt = ImpactFunction.QTick(S);           // 500,000 株
            int violations = 0; long worst = 0;
            for (int i = 0; i < 10_000; i++)
            {
                long span = (i % 2 == 0) ? (long)(0.2 * S) : (long)(22.0 * S);
                long a0 = rnd.NextRange(-span, span - 2 * qt);
                long d = rnd.NextRange(qt / 4, qt);      // 2 階差分 ≈ Ψ·λΔ/S ≫ 1 CU
                Money c1 = -ImpactFunction.CashDelta(P0, S, a0, a0 + d, L);
                Money c2 = -ImpactFunction.CashDelta(P0, S, a0 + d, a0 + 2 * d, L);
                long second = c2.Raw - c1.Raw;           // C(a+2d) − 2C(a+d) + C(a) の離散版
                if (second < 0) { violations++; if (second < worst) worst = second; }
            }
            Assert.True(violations == 0, $"2 階差分が負になった組 {violations} 件（最悪 {worst} CU）");
        }

        // ══ FR-813 後段 —— 分割中立性（受入基準の本体）═════════════════════════

        /// <summary>
        /// ### **FR-813 後段の受入基準そのもの ——「無作為 10,000 分割パターンのプロパティテスト」**
        /// （`32` §4.4 が「**同一ティック内・同一状態**からの分割」と定義した。疑義 S-5）
        ///
        /// 判定は `40-02` 検査点 V-M6a: **`Σ_k CashDelta(A_{k−1}, A_k) ≤ CashDelta(A₀, A_N)`**
        /// ——「分割してプレイヤーの現金が改善することは決してない」。
        /// **買い・売り混在**（符号規約 `現金増減 = −⌈Ψ⌉` が両方向を 1 本で覆うことの検査）。
        /// </summary>
        [Fact]
        public void FR813_RandomSplitPatterns_10000_NeverImproveCash()
        {
            var rnd = new M4PriceFixture.Det(0x5911D0A7C31E45B9UL);
            long qt = ImpactFunction.QTick(S);
            long worstImprovement = 0; int improved = 0;
            var pieces = new long[80];

            for (int c = 0; c < 10_000; c++)
            {
                long span = (c % 2 == 0) ? (long)(0.20 * S) : (long)(22.0 * S);
                long a0 = rnd.NextRange(-span, span);
                long total = rnd.NextRange(-qt, qt);
                if (total == 0) total = 1;
                int n = (int)rnd.NextRange(2, 64);

                // total を n 個へ無作為に分ける（符号は total と同じ側へ寄せず、**行きすぎ・戻り**も許す）
                long acc = 0;
                for (int k = 0; k < n - 1; k++)
                {
                    long rest = total - acc;
                    long lo = rest > 0 ? -rest / 4 : rest + rest / 4;
                    long hi = rest > 0 ? rest + rest / 4 : -rest / 4;
                    if (lo > hi) { long t = lo; lo = hi; hi = t; }
                    pieces[k] = rnd.NextRange(lo, hi);
                    acc += pieces[k];
                }
                pieces[n - 1] = total - acc;

                long a = a0; long split = 0; bool inDomain = true;
                for (int k = 0; k < n; k++)
                {
                    long next = a + pieces[k];
                    if (!ImpactFunction.InDomain(L, next, S)) { inDomain = false; break; }
                    split += ImpactFunction.CashDelta(P0, S, a, next, L).Raw;
                    a = next;
                }
                if (!inDomain) continue;
                long bulk = ImpactFunction.CashDelta(P0, S, a0, a0 + total, L).Raw;

                long improvement = split - bulk;          // > 0 なら分割で現金が改善＝裏技
                if (improvement > 0)
                {
                    improved++;
                    if (improvement > worstImprovement) worstImprovement = improvement;
                }
            }
            _o.WriteLine($"[FR-813 後段] 10,000 分割パターン: 改善した件数 = {improved}、最大改善 = {worstImprovement} CU");
            Assert.True(worstImprovement <= 1,
                $"分割でプレイヤーの現金が {worstImprovement} CU 改善した（V-M6a の許容 1 CU を超過）");
        }

        /// <summary>
        /// ### ★陽性対照★ **`40-02` §2.2 の擬似コードを字義どおり実装すると、上の検査が落ちる。**
        ///
        /// これが無ければ「10,000 パターンで違反 0 件」は「検査が何も見ていない」と区別できない。
        /// **同一のテスト内で、同一の乱数列・同一の状態に対して、変異版が生む利得を CU で計測する。**
        /// </summary>
        [Fact]
        public void FR813_PositiveControl_LiteralPseudocode_IsSplitExploitable()
        {
            // 最小構成の反例: 1 株ずつ 100 回に分けて買う vs 100 株を一括で買う
            const int n = 100;
            long bulkFixed = ImpactFunction.CashDelta(P0, S, 0, n, L).Raw;
            long splitFixed = 0;
            for (int k = 0; k < n; k++) splitFixed += ImpactFunction.CashDelta(P0, S, k, k + 1, L).Raw;

            long bulkNaive = M4ImpactMutants.CashDeltaLiteral(P0, S, 0, n, L, Fx.One).Raw;
            long splitNaive = 0;
            for (int k = 0; k < n; k++) splitNaive += M4ImpactMutants.CashDeltaLiteral(P0, S, k, k + 1, L, Fx.One).Raw;

            long gainFixed = splitFixed - bulkFixed;
            long gainNaive = splitNaive - bulkNaive;
            _o.WriteLine($"[陽性対照] 1 株×100 分割 vs 100 株一括の現金差:");
            _o.WriteLine($"   本実装 (q·g(x))      : {gainFixed} CU（≤ 0 でなければならない）");
            _o.WriteLine($"   字義どおり (S/λ)(e-1): {gainNaive} CU（正 ＝ 分割が有利 ＝ FR-813 違反）");
            _o.WriteLine($"   一括の支払: 本実装 {-bulkFixed} CU / 字義どおり {-bulkNaive} CU");

            Assert.True(gainNaive > 1,
                "陽性対照が検出されなかった —— 分割中立性の検査が機能していない");
            Assert.True(gainFixed <= 1, $"本実装で分割利得 {gainFixed} CU");
            // 利得の規模を記録する（0.2% 規模であること ＝ 1 CU の丸め誤差ではないことの証明）
            long bulkPay = -bulkNaive;
            Assert.True(gainNaive * 1000 > bulkPay,
                $"変異の利得 {gainNaive} CU は一括支払 {bulkPay} CU の 0.1% 超（丸め誤差ではない）");
        }

        // ══ 往復 ══════════════════════════════════════════════════════════════

        /// <summary>
        /// **`40-02` 検査点 V-M6b: 往復 `A₀ → A₁ → A₀` の現金純増減 ≤ 0。**
        /// `⌊Ψ⌋ − ⌈Ψ⌉ ≤ 0`（端数の分だけ必ず損）。買い先行・売り先行の両方を走査する。
        /// </summary>
        [Fact]
        public void RoundTrip_SameTick_NeverPositive_BothDirections()
        {
            var rnd = new M4PriceFixture.Det(0xDEADBEEF11);
            long qt = ImpactFunction.QTick(S);
            long worst = long.MinValue; int positives = 0;
            for (int i = 0; i < 20_000; i++)
            {
                long a0 = rnd.NextRange(-(long)(0.20 * S), (long)(0.20 * S));
                long q = rnd.NextRange(-qt, qt);
                if (q == 0) continue;
                if (!ImpactFunction.InDomain(L, a0 + q, S)) continue;
                long net = ImpactFunction.CashDelta(P0, S, a0, a0 + q, L).Raw
                         + ImpactFunction.CashDelta(P0, S, a0 + q, a0, L).Raw;
                if (net > 0) positives++;
                if (net > worst) worst = net;
            }
            _o.WriteLine($"[V-M6b] 往復 20,000 件: 正になった件数 = {positives}、最大 = {worst} CU");
            Assert.Equal(0, positives);
        }

        /// <summary>
        /// **V-M6b 後段: `N` 回の往復で残差が単調に積み上がらないこと（系統バイアスの検出）。**
        /// 端数が毎回同じ向きに 1 CU ずつ<u>プレイヤー有利側</u>へ落ちる実装なら、
        /// 単発の往復検査は通っても長期では収穫できてしまう。**時間軸の掃引が要る所以である。**
        /// </summary>
        [Fact]
        public void RoundTrip_Repeated_ResidualNeverAccumulatesPositive()
        {
            long qt = ImpactFunction.QTick(S);
            foreach (long q in new[] { 1L, 7L, 999L, qt / 3, qt })
            {
                long cum = 0;
                for (int r = 0; r < 2_000; r++)
                {
                    cum += ImpactFunction.CashDelta(P0, S, 0, q, L).Raw
                         + ImpactFunction.CashDelta(P0, S, q, 0, L).Raw;
                    Assert.True(cum <= 0, $"q={q} で {r + 1} 回目の往復後に累積 {cum} CU > 0");
                }
                _o.WriteLine($"[往復 2,000 回] q={q}: 累積現金 {cum} CU（1 往復あたり {cum / 2000} CU）");
            }
        }

        [Fact]
        public void RoundTrip_PositiveControl_ToZeroRounding_RemovesTheFriction()
        {
            long cumBad = 0, cumOk = 0; int badNonNegative = 0; int okNegative = 0;
            for (long q = 1; q <= 2_000; q++)
            {
                long bad = M4ImpactMutants.CashDeltaWithRounding(P0, S, 0, q, L, Fx.One, Rounding.ToZero).Raw
                         + M4ImpactMutants.CashDeltaWithRounding(P0, S, q, 0, L, Fx.One, Rounding.ToZero).Raw;
                long ok = ImpactFunction.CashDelta(P0, S, 0, q, L).Raw
                        + ImpactFunction.CashDelta(P0, S, q, 0, L).Raw;
                cumBad += bad; cumOk += ok;
                if (bad >= 0) badNonNegative++;
                if (ok < 0) okNegative++;
            }
            _o.WriteLine($"[陽性対照] `ToZero` 変異: 2,000 往復の累積 {cumBad} CU（非負の往復 {badNonNegative}/2000 件）");
            _o.WriteLine($"   本実装（`Ceiling`）: 2,000 往復の累積 {cumOk} CU（厳密に負 {okNegative}/2000 件）");
            // `ToZero` は買い側（Ψ > 0）でのみ `Ceiling` と異なり、支払を切り捨てる。
            // 結果として往復は**厳密に 0**（摩擦が消える）——「必ず損になる」が成立しなくなる。
            // **無制限に繰り返せる 0 コストの往復は、それ自体が裏技の足場である。**
            Assert.Equal(2_000, badNonNegative);
            Assert.True(cumBad >= 0, $"変異の累積が負（{cumBad} CU）—— 対照が機能していない");
            Assert.Equal(2_000, okNegative);
            Assert.True(cumOk < 0, "本実装の往復が損失になっていない");
        }

        [Fact]
        public void Mutant_MirrorsProduction_UnderCeiling()
        {
            var rnd = new M4PriceFixture.Det(0x1234ABCD);
            for (int i = 0; i < 5_000; i++)
            {
                long a0 = rnd.NextRange(-(long)(0.2 * S), (long)(0.2 * S));
                long q = rnd.NextRange(-ImpactFunction.QTick(S), ImpactFunction.QTick(S));
                Fx beta = (i % 3 == 0) ? Fx.One : ImpactFunction.MarketBeta(i % 2 == 0);
                Assert.Equal(ImpactFunction.CashDelta(P0, S, a0, a0 + q, L, beta).Raw,
                             M4ImpactMutants.CashDeltaWithRounding(P0, S, a0, a0 + q, L, beta, Rounding.Ceiling).Raw);
            }
        }

        /// <summary>
        /// ### ★陽性対照★ **開始価格を整数 CU へ丸めるだけで、同一ティックの往復が確実な裁定になる（P-5b）。**
        /// `40-02` §2.2 の擬似コード `Money pFrom = MarketPrice(...)` の字義そのもの。
        /// **数量因子は本実装（正）を使う** —— ∴ 検出される利得は<u>開始価格の丸めのみ</u>に由来する。
        /// </summary>
        [Fact]
        public void RoundTrip_PositiveControl_RoundedStartPrice_IsRiskFreeArbitrage()
        {
            long qt = ImpactFunction.QTick(S);
            int badPositive = 0; long bestBad = long.MinValue; long bestQ = 0;
            int okPositive = 0;
            for (long q = 1; q <= qt; q += 37)
            {
                long bad = M4ImpactMutants.CashDeltaRoundedPFrom(P0, S, 0, q, L, Fx.One).Raw
                         + M4ImpactMutants.CashDeltaRoundedPFrom(P0, S, q, 0, L, Fx.One).Raw;
                long ok = ImpactFunction.CashDelta(P0, S, 0, q, L).Raw
                        + ImpactFunction.CashDelta(P0, S, q, 0, L).Raw;
                if (bad > 0) { badPositive++; if (bad > bestBad) { bestBad = bad; bestQ = q; } }
                if (ok > 0) okPositive++;
            }
            _o.WriteLine($"[陽性対照 P-5b] 開始価格を丸めた変異: 正の往復 {badPositive} 件／" +
                         $"{(qt + 36) / 37} 走査点、最大 +{bestBad} CU（q={bestQ}）");
            _o.WriteLine($"   本実装: 正の往復 {okPositive} 件");
            Assert.True(badPositive > 100, "陽性対照が検出されなかった —— P-5b の検査が機能していない");
            Assert.True(bestBad > 10_000, $"変異の最大利得 {bestBad} CU（丸め誤差の規模を超えること）");
            Assert.Equal(0, okPositive);
        }

        // ══ §4.6 取引コストと X-12 の決着 ═════════════════════════════════════

        [Fact]
        public void MarketRoundTrip_Costs_Crt_OnlyUnder_BetaWithSpread()
        {
            const long q = 100_000;                       // q_tick の 1/5
            Money assets = new Money(1_000_000_000);      // f_min が拘束しない規模

            // (a) β = 1 ± h_spread（本実装の読み）
            long buy = -ImpactFunction.CashDelta(P0, S, 0, q, L, ImpactFunction.MarketBeta(true)).Raw;
            long sell = ImpactFunction.CashDelta(P0, S, q, 0, L, ImpactFunction.MarketBeta(false)).Raw;
            long feeBuy = ImpactFunction.Fee(new Money(buy), assets).Raw;
            long feeSell = ImpactFunction.Fee(new Money(sell), assets).Raw;
            long notional = (long)((Int128)P0.Raw * q);   // 参照建て（インパクト前）
            long costWith = (buy - sell) + feeBuy + feeSell;
            long bpWith = costWith * 1_000_000L / notional;    // 1e-6 単位

            // (b) β = 1（§4.2 の字義）
            long buy1 = -ImpactFunction.CashDelta(P0, S, 0, q, L).Raw;
            long sell1 = ImpactFunction.CashDelta(P0, S, q, 0, L).Raw;
            long cost1 = (buy1 - sell1)
                       + ImpactFunction.Fee(new Money(buy1), assets).Raw
                       + ImpactFunction.Fee(new Money(sell1), assets).Raw;
            long bp1 = cost1 * 1_000_000L / notional;

            _o.WriteLine($"[X-12] 往復コスト（インパクトを含む・参照建て比・1e-6 単位）");
            _o.WriteLine($"   β = 1 ± h_spread : {bpWith}e-6  （c_rt = 24000e-6 ＝ 2.40%）");
            _o.WriteLine($"   β = 1（§4.2 字義）: {bp1}e-6  （＝ 2×f_rate ＝ 8000e-6 ＝ 0.80%）");

            // c_rt = 2.40%。インパクト成分（往復で q²λ/S のオーダー）が上乗せされるため下限側で判定する。
            Assert.True(bpWith >= 24_000, $"β に半スプレッドを乗せた往復コスト {bpWith}e-6 < c_rt");
            Assert.True(bpWith < 24_500, $"往復コスト {bpWith}e-6 が c_rt から乖離しすぎ");
            Assert.True(bp1 < 9_000, $"β=1 の往復コスト {bp1}e-6 —— c_rt = 2.40% を実現しない");
        }

        /// <summary>
        /// **`f_min`（`32` §4.4 L573-574）が分割中立性を<u>厳密な不等号</u>にする。**
        /// `40-02` X-13 は「未実装」として登録した成分であり、本実装がそれを与える。
        /// **`n` 分割すると固定成分が `n` 回課される ⇒ 総コストは分割回数に対して狭義単調増加。**
        /// </summary>
        [Fact]
        public void FeeMin_MakesSplitStrictlyWorse_OnlyBelowTheBindingThreshold()
        {
            Money assets = new Money(1_000_000_000);      // f_min = ⌈0.0005% × 1e9⌉ = 5,000 CU
            Assert.Equal(5_000, ImpactFunction.Fee(Money.Zero, assets).Raw);
            long qt = ImpactFunction.QTick(S);            // 500,000 株

            // `f_min` が拘束する閾値: f_rate × gross < f_min ⟺ gross < f_min/f_rate = 1,250,000 CU
            //                        ⟺ 1 注文あたり約 111 株（P̂ = 11,209 CU）
            long thresholdGross = 5_000 * PriceParams.FeeRateDen / PriceParams.FeeRateNum;
            long thresholdShares = thresholdGross / M4PriceFixture.P0;
            _o.WriteLine($"[f_min] 拘束閾値: 1 注文 {thresholdGross} CU（≒ {thresholdShares} 株）未満で f_min が効く");

            long prev = -1; long prevLarge = -1;
            foreach (int n in new[] { 1, 2, 4, 8, 16, 1_000, 5_000, 10_000, 20_000 })
            {
                long total = 0; long a = 0;
                for (int k = 0; k < n; k++)
                {
                    long next = qt * (k + 1) / n;
                    if (next == a) continue;
                    long gross = -ImpactFunction.CashDelta(P0, S, a, next, L, ImpactFunction.MarketBeta(true)).Raw;
                    total += gross + ImpactFunction.Fee(new Money(gross), assets).Raw;
                    a = next;
                }
                // **FR-813 後段の本体**: 分割は決して安くならない（どの n でも）
                if (prev >= 0) Assert.True(total >= prev, $"n={n} の総コスト {total} < より粗い分割の {prev}");
                // **狭義の増加は f_min が拘束する領域でのみ生じる**（欠陥 P-8）
                if (n >= 5_000)
                {
                    Assert.True(total > prevLarge, $"n={n} で狭義単調増加しない（{total} ≤ {prevLarge}）");
                }
                if (n >= 1_000) prevLarge = total;
                prev = total;
                _o.WriteLine($"   n={n,6}: 総コスト {total} CU（1 注文 {qt / n} 株）");
            }
        }

        [Fact]
        public void FeeMin_IsNeutralToSplitting_AboveTheThreshold_P8()
        {
            Money assets = new Money(1_000_000_000);
            long qt = ImpactFunction.QTick(S);
            long feeOne = ImpactFunction.Fee(new Money(-ImpactFunction.CashDelta(P0, S, 0, qt, L).Raw), assets).Raw;
            long feeSplit = 0; long a = 0;
            for (int k = 0; k < 4; k++)
            {
                long next = qt * (k + 1) / 4;
                feeSplit += ImpactFunction.Fee(new Money(-ImpactFunction.CashDelta(P0, S, a, next, L).Raw), assets).Raw;
                a = next;
            }
            _o.WriteLine($"[P-8] 一括の手数料 {feeOne} CU vs 4 分割の合計 {feeSplit} CU（差 {feeSplit - feeOne} CU）");
            // 差は丸めの ⌈·⌉ 由来の数 CU にとどまり、`f_min`（5,000 CU）× 3 = 15,000 CU は課されていない
            Assert.True(feeSplit - feeOne < 5_000,
                "f_min が大口分割にも課されている（設計書どおりなら本検査が落ちる ＝ 実装が違う）");
            Assert.True(feeSplit >= feeOne, "分割で手数料が減った");
        }

        // ══ 定義域と数量切り下げ ══════════════════════════════════════════════

        /// <summary>
        /// **`32` §4.2.1 (2): 定義域を出る注文は<u>価格を飽和させず数量を切り下げる</u>。**
        /// 本ドメインは「定義域外を例外にする」ことで、上位（数量切り下げ）の欠落を検出可能にする
        /// —— 黙って飽和させると「注文したのに価格が動かない」隠れた歪みになる（完全透明化原則違反）。
        /// </summary>
        [Fact]
        public void Domain_OutOfRange_Throws_RatherThanSaturate()
        {
            long aOk = (long)(22.0 * S);                 // |λA/S| = 7.70 < 8
            long aBad = (long)(23.0 * S);                // |λA/S| = 8.05 > 8
            Assert.True(ImpactFunction.InDomain(L, aOk, S));
            Assert.False(ImpactFunction.InDomain(L, aBad, S));
            Assert.Throws<ArgumentOutOfRangeException>(() => ImpactFunction.MarketPrice(P0, S, aBad, L));
            // AI 発行体の構造的上限（§4.2.1 (1)）: |λA/S| ≤ 0.35×0.25 = 0.0875 —— 定義域の 1/91
            long aTheta = (long)(0.25 * S);
            Fx x = ImpactFunction.ExponentArg(L, aTheta, S);
            Assert.True(M4PriceFixture.NearRatio(x, 875, 10_000, M4PriceFixture.Tol1e9 * 20));
        }

        /// <summary>
        /// **`40-02` V-M6m: 時価総額の 0.62% を超える単一注文が安全停止に至らないこと**（3 ケース必須）。
        /// v1.1.1 の `Fx.MulMoney` 実装は `q_tick` 満額で必ず例外になっていた（`docs/46` B-1）。
        /// </summary>
        [Theory]
        [InlineData(25, 1000)]   // q_tick 満額 2.5%
        [InlineData(70, 1000)]   // g_max 満額 7%
        [InlineData(20, 1000)]   // 取得量上限満額 2%／4 ティック
        public void VM6m_LargeSingleOrder_DoesNotTrapOrOverflow(long num, long den)
        {
            long sListed = M4PriceFixture.SListed;
            long q = sListed * num / den;
            Money cash = ImpactFunction.CashDelta(P0, sListed, 0, q, L, ImpactFunction.MarketBeta(true));
            Assert.True(cash.Raw < 0, "買いで現金が減ること");
            long notional = (long)((Int128)P0.Raw * q);
            Assert.True(-cash.Raw > notional, "買いの支払は参照建てを上回る（買えば上がる）");
            _o.WriteLine($"[V-M6m] q = {num}/{den}·S = {q} 株 → 支払 {-cash.Raw} CU（参照建て {notional} CU）");
        }

        /// <summary>
        /// **`32` §4.2「買えば上がる／売れば下がる」（FR-868・FR-870）の対称性。**
        /// 平均単価は買いで `> B_t`、売りで `< B_t`（`Φ` の凸性より）。
        /// </summary>
        [Fact]
        public void BuyRaises_SellLowers_And_AveragePriceStraddlesBase()
        {
            long q = 300_000;
            long payPerShare = -ImpactFunction.CashDelta(P0, S, 0, q, L).Raw / q;
            long recvPerShare = ImpactFunction.CashDelta(P0, S, 0, -q, L).Raw / q;
            Assert.True(payPerShare > P0.Raw, $"買いの平均単価 {payPerShare} ≤ 基準 {P0.Raw}");
            Assert.True(recvPerShare < P0.Raw, $"売りの平均単価 {recvPerShare} ≥ 基準 {P0.Raw}");
            Assert.True(ImpactFunction.MarketPrice(P0, S, q, L) > P0, "買った後の市場価格は上がる");
            Assert.True(ImpactFunction.MarketPrice(P0, S, -q, L) < P0, "売った後の市場価格は下がる");
            // 下落幅は数量について単調増加（FR-870 の受入基準）
            long prevDrop = 0;
            for (long m = 50_000; m <= 500_000; m += 50_000)
            {
                long drop = P0.Raw - ImpactFunction.MarketPrice(P0, S, -m, L).Raw;
                Assert.True(drop > prevDrop, $"m={m} で下落幅が単調増加しない");
                prevDrop = drop;
            }
        }

        /// <summary>
        /// **FR-822（隠れ変数なし）／`40-02` V-M6c: 入力は `(P̂, S, A, λ)` のみ。**
        /// 同一入力に対し何度呼んでも同一の結果（可変静的状態を持たない）。
        /// **`40-02` §2.2 末尾の「`A` は状態であり `Φ` はその決定的関数である」の実行時検査**でもある。
        /// </summary>
        [Fact]
        public void Deterministic_NoHiddenState_AcrossRepeatedAndInterleavedCalls()
        {
            long q = 123_456;
            long first = ImpactFunction.CashDelta(P0, S, 1_000, 1_000 + q, L).Raw;
            for (int i = 0; i < 500; i++)
            {
                // 別の呼び出しを大量に挟んでも結果が変わらない（内部累積を持たないこと）
                ImpactFunction.CashDelta(P0, S, i * 7, i * 7 + 99, L);
                ImpactFunction.MarketPrice(P0, S, -i * 13, L);
                Assert.Equal(first, ImpactFunction.CashDelta(P0, S, 1_000, 1_000 + q, L).Raw);
            }
        }
    }
}

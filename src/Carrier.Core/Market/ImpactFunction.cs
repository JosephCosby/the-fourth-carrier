using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public static class ImpactFunction
    {
        /// <summary>`x = λ·A/S`。`Φ` の指数部。`|x| ≤ 8` が定義域（`32` §4.2.1 (2)）。</summary>
        public static Fx ExponentArg(Fx lambda, long a, long s)
        {
            if (s <= 0) throw new ArgumentOutOfRangeException(nameof(s), s, "ImpactFunction: S ≤ 0");
            // λ·a は Int128 で持ち、S で割るのは 1 回だけ（A-2）。
            Int128 num = (Int128)lambda.Raw * a;
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div(num, (Int128)s, Rounding.Nearest), "ImpactFunction.ExponentArg"));
        }

        /// <summary>`|λ·A/S| ≤ 8.0` が成立するか（V2 の全ティック検査・`40-02` V-M6j）。</summary>
        public static bool InDomain(Fx lambda, long a, long s)
            => s > 0 && Fx.Abs(ExponentArg(lambda, a, s)) <= PriceMath.ExpDomain;

        /// <summary>
        /// **市場価格 `P_t(A) = P̂·exp(λA/S)`**（`Money` 尺度）。
        /// 定義域外は例外（`Verify.Domain` 相当。**`Debug.Assert` を使わない** —— リリースで消えるため）。
        /// </summary>
        public static Money MarketPrice(Money pHat, long s, long a, Fx lambda)
        {
            Fx x = ExponentArg(lambda, a, s);
            if (Fx.Abs(x) > PriceMath.ExpDomain)
                throw new ArgumentOutOfRangeException(nameof(a), a,
                    $"|λA/S| = {x.Raw}/2^32 > 8（32 §4.2.1 (2) の定義域外。数量の切り下げが先行すべき）");
            return Fx.MulToMoney(pHat, PriceMath.Exp(x), Rounding.Nearest);
        }

        /// <summary>
        /// **数量因子 `(S/λ)·[exp(λq/S) − 1]`**（`q` のみに依存する `Fx` 尺度の量）。
        ///
        /// ### 評価は `q·g(λq/S)`（`g(x) ≜ (e^x−1)/x`）で行う［本実装の拘束］
        /// `(S/λ)(e^x − 1) = q·g(x)` は**恒等式**であり（`S/λ = q/x`）、
        /// `40-02` §2.2 の擬似コードと**代数的に同一**である。
        /// **しかし数値的には同一ではない** —— 擬似コードどおり `Fx.Div(S, λ)` と `Exp(x) − 1` を
        /// 別々に評価すると、小さな `q` で `x` が Q32.32 の分解能に沈み、係数が系統的に下振れする。
        /// `S = 20,000,000`・`λ = 0.35`・`q = 1` で **0.22% の下振れ**（＝ 1 株ずつの分割が 0.21% 安い）。
        /// **これは FR-813 後段への直接の反例**であり `40-02` V-M6a の許容 1 CU を桁で超える。
        /// 詳細は `PriceMath.ExpM1OverX` の注記を見よ。
        /// </summary>
        public static Fx QuantityFactor(long s, long q, Fx lambda)
            => new Fx(DivRound.NarrowToInt64(
                DivRound.Div(QuantityFactor48(s, q, lambda), (Int128)1 << PriceMath.Inner,
                             Rounding.Nearest), "ImpactFunction.QuantityFactor"));

        public static Int128 ExponentArg48(Fx lambda, long a, long s)
        {
            if (s <= 0) throw new ArgumentOutOfRangeException(nameof(s), s, "ImpactFunction: S ≤ 0");
            return DivRound.Div(((Int128)lambda.Raw * a) << PriceMath.Inner, (Int128)s, Rounding.Nearest);
        }

        /// <summary>`q·g(λq/S)` を Q32.48 のまま返す（`Ψ` の評価はこちらを使う）。`q` は整数ゆえ厳密。</summary>
        public static Int128 QuantityFactor48(long s, long q, Fx lambda)
        {
            if (s <= 0) throw new ArgumentOutOfRangeException(nameof(s), s, "ImpactFunction: S ≤ 0");
            if (q == 0) return Int128.Zero;
            return (Int128)q * PriceMath.ExpM1OverX48(ExponentArg48(lambda, q, s));  // g ≈ 1（良性）
        }

        /// <summary>
        /// **プレイヤーの現金の符号つき増減（負 ＝ 流出）**。
        /// `Ψ = β·P_t(A_from)·(S/λ)[exp(λq/S) − 1]`、**現金増減 = −⌈Ψ⌉**（`40-02` §2.2 符号規約）。
        /// **`side` 引数を持たない** —— 数量の符号が売買を決める。分岐を置くと符号を取り違える余地を作る。
        /// </summary>
        public static Money CashDelta(Money pHatBase, long s, long aFrom, long aTo, Fx lambda, Fx beta)
        {
            long q = checked(aTo - aFrom);
            if (q == 0) return Money.Zero;
            Int128 u48 = ExponentArg48(lambda, aFrom, s);      // Q32.48（P-5c）

            // Ψ = β · P̂ · e^{λA_from/S} · q·g(λq/S)
            // ★★ `P_t(A_from)` を **Money（整数 CU）へ丸めてから**掛けてはならない（下の注記）。
            Int128 f48 = PriceMath.MulQ48(PriceMath.ExpInner48(u48), QuantityFactor48(s, q, lambda));
            f48 = PriceMath.MulQ48(f48, PriceMath.ToQ48(beta));
            // ★ Ceiling は +∞ 方向。正負いずれの Ψ に対しても ⌈Ψ⌉ を与える（ToZero と取り違えないこと）。
            Int128 psi = DivRound.Div((Int128)pHatBase.Raw * f48, PriceMath.One48, Rounding.Ceiling);
            return new Money(-DivRound.NarrowToInt64(psi, "ImpactFunction.CashDelta"));
        }

        /// <summary>`β_t = 1`（市場売買。`32` §4.2）での現金増減。</summary>
        public static Money CashDelta(Money pHatBase, long s, long aFrom, long aTo, Fx lambda)
            => CashDelta(pHatBase, s, aFrom, aTo, lambda, Fx.One);

        public static Fx MarketBeta(bool isBuy)
        {
            Fx h = PriceMath.Ratio(PriceParams.HalfSpreadNum, PriceParams.HalfSpreadDen);
            return isBuy ? Fx.One + h : Fx.One - h;
        }

        /// <summary>アンカー倍率 `β_t ≜ B_t / P_t`（ティック内で一定。`32` §4.2）。</summary>
        public static Fx Beta(Money referencePrice, Money marketPrice)
        {
            if (marketPrice.Raw <= 0)
                throw new ArgumentOutOfRangeException(nameof(marketPrice), marketPrice.Raw, "β: P_t ≤ 0");
            return new Fx(DivRound.NarrowToInt64(
                DivRound.Div((Int128)referencePrice.Raw << Fx.FracBits, (Int128)marketPrice.Raw,
                             Rounding.Nearest), "ImpactFunction.Beta"));
        }

        // ── §4.6 取引コスト ───────────────────────────────────────────────────

        /// <summary>
        /// **手数料 `max( f_min , f_rate × 約定総額 )`**（`32` §4.4 L573-574・§4.6）。
        /// `f_min` は総資産の 0.0005%。**固定成分が分割中立性（FR-813 後段）を<u>厳密な不等号</u>にする**
        /// —— `n` 分割すると固定成分が `n` 回課されるため総コストが分割回数に対して狭義単調増加になる。
        /// `40-02` X-13 が「未実装」として登録した成分であり、本実装はそれを閉じる。
        /// 丸めは §4.7 #2「切り上げ」。
        /// </summary>
        public static Money Fee(Money grossAmount, Money totalAssets)
        {
            Money g = Money.Abs(grossAmount);
            Money ta = totalAssets.Raw < 0 ? Money.Zero : totalAssets;
            Money variable = Round.Ceil(g, PriceParams.FeeRateNum, PriceParams.FeeRateDen);
            Money floor = Round.Ceil(ta, PriceParams.FeeMinNum, PriceParams.FeeMinDen);
            return Money.Max(variable, floor);
        }

        /// <summary>`f_rate` 成分のみ（`f_min` の係留を持たない検査用）。</summary>
        public static Money FeeRateOnly(Money grossAmount)
            => Round.Ceil(Money.Abs(grossAmount), PriceParams.FeeRateNum, PriceParams.FeeRateDen);

        /// <summary>買い側の起点 `B·(1 + h_spread)`（`32` §4.6）。切り上げ（支払は多く。§4.7 R-1）。</summary>
        public static Money AskFrom(Money b)
            => b + Round.Ceil(b, PriceParams.HalfSpreadNum, PriceParams.HalfSpreadDen);

        /// <summary>売り側の起点 `B·(1 − h_spread)`（`32` §4.6）。受取は少なく（§4.7 R-1）。</summary>
        public static Money BidFrom(Money b)
            => b - Round.Ceil(b, PriceParams.HalfSpreadNum, PriceParams.HalfSpreadDen);

        /// <summary>`q_tick` ＝ `⌊0.025·S⌋`（`32` §4.2。切り捨て＝プレイヤーに不利側）。</summary>
        public static long QTick(long s)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)s * PriceParams.QTickNum, (Int128)PriceParams.QTickDen,
                             Rounding.Floor), "ImpactFunction.QTick");

        // ── §4.5 補題 1 の上界（V7 の判定に用いる）──────────────────────────

        /// <summary>
        /// `n_eff = (S/λ)(e^{λ·n_max/S} − 1)` ＝ `n_max · g(λ n_max/S)`。
        /// 補題 1 の `|Cash_H| ≤ n_eff·TV_H(P̂)` の係数。
        /// </summary>
        public static Fx NEff(long s, long nMax, Fx lambda) => QuantityFactor(s, nMax, lambda);
    }
}

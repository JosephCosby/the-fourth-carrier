using System;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>建玉上限の判定結果。**部分約定は返さない**（`docs/core/stock-market.md` §5.1「全量拒否」）。</summary>
    public enum PositionLimitVerdict
    {
        /// <summary>両層とも充足。</summary>
        Ok = 0,
        /// <summary>(ii) 発行体別 `保有株数 ≤ θ_max · S_j` に抵触。</summary>
        ExceedsIssuerCap = 1,
        /// <summary>(i) `株式保有総額 ≤ X · 総資産` に抵触。</summary>
        ExceedsPortfolioCap = 2,
        /// <summary>`docs/core/economy.md` §6.1 のコベナンツ上限（`θ_cov · E`）に抵触。**厳しい方が拘束する**（§5.1）。</summary>
        ExceedsCovenantCap = 3,
    }

    /// <summary>
    /// **建玉上限（`docs/core/stock-market.md` §5.1・FR-832）—— 2 層・常時適用。**
    ///
    /// ```
    /// (i)  株式保有総額（自社株を除く。時価評価）  ≤  X · 総資産 ,   X = 3%
    /// (ii) 発行体別:  保有株数 ≤ θ_max · S_j ,                     θ_max = 25% ［確定］
    /// ```
    ///
    /// ── 執行の形が要件である［重要］────────────────────────────────────
    /// **上限を超える取得注文は「部分約定（上限ちょうどまで）」ではなく<u>全量拒否</u>とする**（§5.1）。
    /// 部分約定を認めると**「上限に張り付くまでの残余数量」を二分探索する動機**が生じるためである。
    /// ∴ 本クラスは `PositionLimitVerdict` を返すだけで、切り下げ数量を返さない。
    /// 代わりに **発注前に最大可能数量を表示する**（FR-823）ための
    /// <see cref="MaxSharesByIssuerCap"/>／<see cref="MaxSharesByPortfolioCap"/> を提供する。
    ///
    /// **プール（§5.3）とは執行の意味が真逆である** ——
    /// プールは**部分約定**（相手方の資金が足りないだけなので、足りる分は約定してよい）、
    /// 建玉上限は**全量拒否**（規制であり、上限ちょうどを探らせない）。
    /// 隣接する 2 機構が逆の semantics を持つため、実装で取り違えやすい。
    /// 検査 `PL-6`／`PL-7` はこの取り違えを狙って置いてある。
    ///
    /// ── (ii) が構造的に効くこと ──────────────────────────────────────
    /// `docs/core/stock-market.md` §4.2.1 は `|A_j| ≤ θ_max · S_j` から `|λA/S| ≤ 0.0875` を導き、
    /// **`Φ` の指数部の有界性（クランプ不要）を (ii) だけに依拠して証明している。**
    /// ∴ (ii) が破れると価格インパクト関数の定義域の保証まで同時に失われる。
    /// </summary>
    public static class PoolPositionLimits
    {
        // ══ (ii) 発行体別上限 ════════════════════════════════════════════════

        /// <summary>
        /// `⌊ θ_max · S_j ⌋`。**切り捨て**（上限は保守側 ＝ 小さい側へ倒す。`docs/core/stock-market.md` §4.7 の向き）。
        /// **価格を入力に持たない** —— この層は市況に依存せず常時同じ値である。
        /// </summary>
        public static long IssuerCapShares(long sharesOutstanding)
        {
            if (sharesOutstanding <= 0) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)sharesOutstanding * PoolParams.ThetaMaxBp, (Int128)PoolParams.Bp,
                             Rounding.Floor),
                "PoolPositionLimits.IssuerCapShares");
        }

        /// <summary>発行体 `j` について、あと何株買えるか（FR-823 の発注前表示。負にならない）。</summary>
        public static long MaxSharesByIssuerCap(long sharesOutstanding, long currentHolding)
        {
            long cap = IssuerCapShares(sharesOutstanding);
            long room = cap - currentHolding;
            return room > 0 ? room : 0;
        }

        // ══ (i) 保有総額上限 ═════════════════════════════════════════════════

        /// <summary>
        /// **総資産**（借方正の資産勘定 `A-01`〜`A-13` の合計）。
        /// 控除科目（`A-04` 償却累計・`A-06` 免許償却累計・`A-13` のれん償却累計）は
        /// 借方正では負残高であるため、単純合計が**純額の総資産**になる。
        /// </summary>
        public static Money TotalAssets(WorldState s, int company)
        {
            if (company < 0 || company >= Dim.Companies) return Money.Zero;
            Money t = Money.Zero;
            for (int a = 0; a < Dim.Accounts; a++)
            {
                Account acct = AccountInfo.All[a];
                if (!IsAssetAccount(acct)) continue;
                t += s.Accounts[WorldState.IdxCA(company, a)];
            }
            return t;
        }

        /// <summary>資産勘定（`A-01`〜`A-13`。列挙値 1〜13）。</summary>
        public static bool IsAssetAccount(Account a) => (int)a >= 1 && (int)a <= 13;

        /// <summary>
        /// **株式保有総額（時価評価）** ＝ `Σ_{j ≠ self} hold_j · price_j`。
        ///
        /// ### 除外されるもの（`docs/core/stock-market.md` §5.1 が名指しする 2 件）
        /// - **自社株**（`selfSlot`）。`FR-869` が金庫株を禁じるため通常は 0 だが、構成上も除外する。
        /// - **国債**。`docs/core/economy.md` §16 疑義 E-3 の決着により **(i) の対象に含めない** ——
        ///   `FR-886` が国債から価格変動を取り除いており、(i) の目的は
        ///   「**価格が変動する資産**からの取得可能価値の有界化」だからである。
        ///   国債は `FR-713`（`θ_gb·E`）と `FR-706`（`θ_cov·E`）で別途 2 層に拘束される。
        ///   本関数は `hold`（株数）だけを見るため、**国債は構成上入らない。**
        /// </summary>
        /// <param name="price">発行体別の**市場価格** `P_j`。長さ <see cref="Dim.Companies"/>。</param>
        public static Money HoldingsMarketValue(WorldState s, ReadOnlySpan<Money> price, int selfSlot)
        {
            Money v = Money.Zero;
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (j == selfSlot) continue;
                long n = s.Hold[j];
                if (n <= 0) continue;
                v += price[j] * n;
            }
            return v;
        }

        /// <summary>`⌊ X · 総資産 ⌋`。**切り捨て**（上限は保守側）。</summary>
        public static Money PortfolioCap(Money totalAssets)
            => totalAssets.Raw <= 0 ? Money.Zero
             : Round.Floor(totalAssets, PoolParams.PositionXBp, PoolParams.Bp);

        /// <summary>
        /// (i) の残余枠から**あと何株買えるか**（FR-823 の発注前表示）。
        ///
        /// ### `unitPriceUpperBound` に何を渡すか［拘束的］
        /// **約定平均単価の<u>上界</u>を渡すこと。** §4.2 の walk により買いの平均単価は
        /// 発注前価格 `P_t` を**上回る**（`Φ` の凸性）。`P_t` をそのまま渡すと取得価値を**過小評価**し、
        /// 上限が**緩む側**に倒れる。∴ 呼び出し側は `Ψ(q)/q` の上界を渡す責務を負う。
        /// **この seam は `docs/core/stock-market.md` §4.2 の実装担当（M4 価格班）との接触面である**（本書 §5 に登録）。
        /// </summary>
        public static long MaxSharesByPortfolioCap(Money totalAssets, Money holdingsValue,
                                                   Money unitPriceUpperBound)
        {
            if (unitPriceUpperBound.Raw <= 0) return 0;
            Money cap = PortfolioCap(totalAssets);
            if (cap.Raw <= holdingsValue.Raw) return 0;
            Money room = cap - holdingsValue;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)room.Raw, (Int128)unitPriceUpperBound.Raw, Rounding.Floor),
                "PoolPositionLimits.MaxSharesByPortfolioCap");
        }

        // ══ 判定（全量拒否）══════════════════════════════════════════════════

        /// <summary>
        /// **執行後の状態**に対する 2 層判定。**超えていれば全量拒否**（切り下げ数量は返さない）。
        ///
        /// `docs/core/stock-market.md` §5.1 は「有利子負債の有無にかかわらず常時適用」であり、
        /// `docs/core/economy.md` §6.1 のコベナンツ上限（`θ_cov · E`）と**併存し、厳しい方が拘束する。**
        /// `covenantCap` に負値を渡すとコベナンツ層を評価しない（無借金局面・呼び出し側が未接続の局面）。
        /// </summary>
        /// <param name="postIssuerHolding">執行**後**の当該発行体の保有株数。</param>
        /// <param name="postHoldingsValue">執行**後**の株式保有総額（時価）。</param>
        public static PositionLimitVerdict Check(long sharesOutstanding, long postIssuerHolding,
                                                 Money totalAssets, Money postHoldingsValue,
                                                 Money covenantCap)
        {
            if (postIssuerHolding > IssuerCapShares(sharesOutstanding))
                return PositionLimitVerdict.ExceedsIssuerCap;
            if (postHoldingsValue.Raw > PortfolioCap(totalAssets).Raw)
                return PositionLimitVerdict.ExceedsPortfolioCap;
            if (covenantCap.Raw >= 0 && postHoldingsValue.Raw > covenantCap.Raw)
                return PositionLimitVerdict.ExceedsCovenantCap;
            return PositionLimitVerdict.Ok;
        }

        /// <summary>コベナンツ層を評価しない版。</summary>
        public static PositionLimitVerdict Check(long sharesOutstanding, long postIssuerHolding,
                                                 Money totalAssets, Money postHoldingsValue)
            => Check(sharesOutstanding, postIssuerHolding, totalAssets, postHoldingsValue, new Money(-1));

        /// <summary>
        /// **注文の受理判定**（発行体 `issuerSlot` を `qty` 株買う）。
        /// 受理なら <see cref="PositionLimitVerdict.Ok"/>、そうでなければ**全量拒否**の理由を返す。
        /// `qty ≤ 0`（売り・無取引）は本上限の対象外（保有を減らす向きは常に可）。
        /// </summary>
        public static PositionLimitVerdict CheckBuyOrder(WorldState s, int selfSlot, int issuerSlot,
                                                         long qty, ReadOnlySpan<Money> price,
                                                         Money covenantCap)
        {
            if (qty <= 0) return PositionLimitVerdict.Ok;
            if (issuerSlot < 0 || issuerSlot >= Dim.Companies) return PositionLimitVerdict.ExceedsIssuerCap;

            long postHold = s.Hold[issuerSlot] + qty;
            Money postValue = HoldingsMarketValue(s, price, selfSlot) + price[issuerSlot] * qty;
            return Check(s.S[issuerSlot], postHold, TotalAssets(s, selfSlot), postValue, covenantCap);
        }

        // ══ 常時成立すべき不変条件（T18 の測点）════════════════════════════════

        /// <summary>
        /// (ii) が全発行体で成立しているか。**価格を要さないため常時検査できる。**
        /// 自社スロットは対象外（自社株の保有 ＝ 金庫株は FR-869 が禁じる。別途 `V-C3` が検査する）。
        /// </summary>
        public static bool CheckIssuerCapsAllIssuers(WorldState s, int selfSlot, out int violatingIssuer)
        {
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (j == selfSlot) continue;
                if (s.Hold[j] > IssuerCapShares(s.S[j])) { violatingIssuer = j; return false; }
            }
            violatingIssuer = -1;
            return true;
        }
    }
}

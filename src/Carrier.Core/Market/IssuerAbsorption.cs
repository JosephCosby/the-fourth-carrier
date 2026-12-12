using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public static class IssuerAbsorption
    {
        /// <summary>
        /// 発行体`c`の`A`（恒久インパクト状態）。自社（`CapitalActions.IsPlayer`）は`#45 CumAbsorb`、
        /// AIは`#44 hold`。判定は`Kind`で行う（`CapitalActions.IsPlayer`と同じ規律。スロット番号ではない）。
        /// </summary>
        public static long AbsorbOf(WorldState s, int c)
            => CapitalActions.IsPlayer(s, c) ? s.CumAbsorb[c] : s.Hold[c];

        /// <summary>
        /// 発行体`c`の市場価格`P_t = P̂·exp(λA/S)`（`docs/core/stock-market.md`§4.2・FR-881「決済・時価評価の
        /// すべてが用いる唯一の価格」）。`AbsorbOf`が返す`A`を使う以外は`ImpactFunction.MarketPrice`
        /// そのもの——状態を読む窓口をここに閉じ、`ImpactFunction`自体は状態を読まない純関数の規律
        /// （`docs/core/detailed-design/40-02-market.md`検査点V-M6c）を保つ。`λ`は`PriceParams.Lambda`固定
        /// （既存の全呼び出し箇所が同じ値を使う慣行に倣う）。
        /// **`S[c]≤0`または定義域外（`|λA/S|&gt;8`）は`ImpactFunction.MarketPrice`と同じく例外**——
        /// 呼び手が`S&gt;0`・`ImpactFunction.InDomain`で先に門番すること
        /// （`SnapshotBuilder.IssuerPriceRaw`と同じ規律）。
        /// </summary>
        public static Money MarketPriceOf(WorldState s, int c)
            => ImpactFunction.MarketPrice(s.PHat[c], s.S[c], AbsorbOf(s, c), PriceParams.Lambda);

        public static Money MarketPriceOfOrPHat(WorldState s, int c)
        {
            if (s.S[c] > 0 && !ImpactFunction.InDomain(PriceParams.Lambda, AbsorbOf(s, c), s.S[c]))
                return s.PHat[c];
            return MarketPriceOf(s, c);
        }
    }
}

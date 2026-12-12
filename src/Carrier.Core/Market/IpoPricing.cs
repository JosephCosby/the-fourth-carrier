using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public struct IpoPublicInputs
    {
        /// <summary>#1 直近 4 ティックの売上高合計（→ 1 株あたり `SPS`。`4·SPS = Revenue4/S`）。</summary>
        public Money Revenue4;
        /// <summary>#2 直近 4 ティックの EBITDA 合計。**§11.2 の列挙に含まれるが §11.3 の式は用いない。**</summary>
        public Money Ebitda4;
        /// <summary>#3 直近 4 ティックの当期純利益合計（→ `4·EPS = NetIncome4/S`）。</summary>
        public Money NetIncome4;
        /// <summary>#4 直近期末の自己資本（→ 1 株あたり `BPS`）。</summary>
        public Money Equity;
        /// <summary>#5 直近期末の有利子負債。</summary>
        public Money Debt;
        /// <summary>#5 直近期末の現金及び現金同等物。</summary>
        public Money CashAndEquivalents;
        /// <summary>#6 加入者数（公表 KPI。FR-302）。</summary>
        public long Subscribers;
        /// <summary>#6 ARPU（CU）。</summary>
        public Money Arpu;
        /// <summary>#6 解約率（bps）。</summary>
        public long ChurnBps;
        /// <summary>#6 ネットワーク品質指数（bps）。</summary>
        public long QualityIndexBps;
        /// <summary>#7 `r_f`（bps）。</summary>
        public long RfBps;
        /// <summary>#7 `ERP`（bps）。</summary>
        public long ErpBps;
        /// <summary>#7 `r_e = r_f + ERP`（bps）。**公開マクロ。非公開の割引率を持ち込まない。**</summary>
        public long ReBps;
        /// <summary>#7 `π`（bps）。</summary>
        public long PiBps;
        /// <summary>#7 GDP 指数（bps）。</summary>
        public long GdpIndexBps;
        /// <summary>#8 `Pool^K_t`（直近 `K = 4` ティックのプール残高の単純平均）。**公開**（FR-814）。</summary>
        public Money PoolK;
        /// <summary>#9 発行済株式数 `S`（上場前）。</summary>
        public long S;
        /// <summary>#9 公開株数 `n_IPO`（プレイヤーの入力）。</summary>
        public long NIpo;
        /// <summary>#10 評価に使う成長率 `ĝ^val`（年率 bps。公開の加入者の伸びと π から §3.2 と同じ式で作る）。</summary>
        public long GValBps;
    }

    /// <summary>IPO の価格算定の結果（FR-890 ③: 発注前に正確な公開価格を表示でき、実際と一致する）。</summary>
    public struct IpoPriceQuote
    {
        /// <summary>参照価格 `p_ref`（公開マルチプル法）。</summary>
        public Money PRef;
        /// <summary>清算価格 `p*`（閉形式・厳密な切り捨て）。</summary>
        public Money PStar;
        /// <summary>公開価格 `P_IPO = p* · (1 − d_UW)`。</summary>
        public Money PIpo;
        /// <summary>需要側の上限 `W = ⌊ω_IPO · Pool^K⌋`（IPO-2 の右辺でもある）。</summary>
        public Money OmegaPoolK;
        /// <summary>割引係数 `v = (1 + r_e/4)^{−H_fc}` の Q32.32 raw。</summary>
        public long DiscountVRaw;
        /// <summary>`EPS ≤ 0` により `w_E` 項を落として正規化したか（32 §11.3）。</summary>
        public bool WeDropped;
    }

    public static class IpoPricing
    {
        /// <summary>
        /// 割引係数 `v = (1 + r_e/4)^{−H_fc}` の Q32.32 raw。
        /// **`r_e` は年率 bps**（1 ティック ＝ 1 四半期なので `r_e/4` がティック率）。
        /// 反復は `H_fc` 回の厳密な有理数除算であり、丸めは内側の中間演算として `Nearest`
        /// （40-01 §7.2.1 SC-7 の half-to-even）。
        /// </summary>
        public static long DiscountFactorRaw(long reBps, int hFc)
        {
            if (reBps <= 0) throw new ArgumentOutOfRangeException(nameof(reBps), reBps, "r_e > 0（FR-709）");
            if (hFc < 0) throw new ArgumentOutOfRangeException(nameof(hFc), hFc, "H_fc ≥ 0");
            Int128 num = 40_000;                       // 4 × 10000（＝ 1 の 4 分の 1 期分の基数）
            Int128 den = 40_000 + reBps;               // 1 + r_e/4
            Int128 v = Fx.OneRaw;
            for (int i = 0; i < hFc; i++)
                v = DivRound.Div(v * num, den, Rounding.Nearest);
            return DivRound.NarrowToInt64(v, "IpoPricing.DiscountFactorRaw");
        }

        /// <summary>
        /// 参照価格 `p_ref`（32 §11.3）。**丸めは切り捨て**（`p_ref` が低い ＝ `p*` が低い ＝
        /// 調達額が少ない ＝ プレイヤー不利側。32 §4.7 #10 と同方向）。
        ///
        /// **`EPS ≤ 0` のとき**（創業期直後の IPO。`31` §7.2 のとおり創業期は ROIC &lt; 8%）:
        /// `w_E` の項を 0 とし、`w_B`・`w_S` を `1/(w_B + w_S)` 倍して正規化する。
        /// </summary>
        public static Money ReferencePrice(in IpoPublicInputs x, in IpoParams p, out long vRaw, out bool weDropped)
        {
            if (x.S <= 0) throw new ArgumentOutOfRangeException(nameof(x), x.S, "S > 0");
            vRaw = DiscountFactorRaw(x.ReBps, p.HFc);

            long we = p.WeBps, wb = p.WbBps, ws = p.WsBps;
            weDropped = x.NetIncome4.Raw <= 0;                 // EPS ≤ 0（4·EPS = NetIncome4/S と同符号）
            if (weDropped)
            {
                long rest = wb + ws;
                if (rest <= 0) throw new InvalidOperationException("w_B + w_S = 0 では正規化できない");
                // w_B・w_S を 1/(w_B + w_S) 倍して正規化（Σw = 1 を回復する）
                wb = (long)DivRound.Div((Int128)wb * 10_000, (Int128)rest, Rounding.Nearest);
                ws = (long)DivRound.Div((Int128)ws * 10_000, (Int128)rest, Rounding.Nearest);
                we = 0;
            }

            // 全体に S を掛けた形で評価し、最後に 1 回だけ S で割る（1 株あたり量の丸め損を避ける）。
            //   S·p_ref = w_E·[ (NetIncome4·10000/r_e)·(1−v) + Equity·v ] + w_B·Equity + w_S·μ_S·Revenue4
            Int128 one = Fx.OneRaw;
            Int128 v = vRaw;
            Int128 capitalized = we == 0
                ? Int128.Zero
                : DivRound.Div((Int128)x.NetIncome4.Raw * 10_000, (Int128)x.ReBps, Rounding.Floor);

            // 分子（スケール: bps² × 2^32）。収益の項は成長を織り込む（来期の利益 ÷ (r_e − ĝ) を H_fc 期で切り、その先は簿価）＝ E·κ(ROE, r_e, ĝ^val)。
            // ĝ^val = 0 は従来の式と同じ値なので従来の式のまま（丸めを変えない）。自己資本が非正なら ROE が無いので従来の式（タスク 20261121-0b41ff6f の k1）
            Int128 earn = capitalized * (one - v) + (Int128)x.Equity.Raw * v;
            if (we != 0 && x.GValBps != 0 && x.Equity.Raw > 0)
            {
                long roeBps = DivRound.NarrowToInt64(
                    DivRound.Div((Int128)x.NetIncome4.Raw * 10_000, (Int128)x.Equity.Raw, Rounding.Floor), "IpoPricing.Roe");
                earn = (Int128)x.Equity.Raw * PriceFormation.Kappa(roeBps, x.ReBps, x.GValBps, p.HFc).Raw;
            }
            Int128 term1 = (Int128)we * 10_000 * earn;
            Int128 term2 = (Int128)wb * 10_000 * (Int128)x.Equity.Raw * one;
            Int128 term3 = (Int128)ws * p.MuSBps * (Int128)x.Revenue4.Raw * one;
            Int128 numerator = term1 + term2 + term3;
            Int128 denominator = (Int128)100_000_000 * x.S * one;   // 10^8（bps²）× S × 2^32

            Int128 q = DivRound.Div(numerator, denominator, Rounding.Floor);
            if (q < Int128.Zero) q = Int128.Zero;                   // 参照価格は非負
            return new Money(DivRound.NarrowToInt64(q, "IpoPricing.ReferencePrice"));
        }

        /// <summary>`W = ⌊ω_IPO · Pool^K_t⌋`（**切り捨て**。数量制約の右辺でもある）。</summary>
        public static Money OmegaPoolK(Money poolK, in IpoParams p)
        {
            if (poolK.Raw <= 0) return Money.Zero;
            return new Money((long)DivRound.Div((Int128)poolK.Raw * p.OmegaIpoBps, (Int128)10_000, Rounding.Floor));
        }

        /// <summary>
        /// 公開算定式の全体（`p_ref` → `p*` → `P_IPO`）。**すべて閉形式・決定的・切り捨て。**
        ///
        /// > **`Pool^K_t` は呼び出し側が渡す。**`WorldState` から導出しない ——
        /// > **プール残高の履歴を保持するフィールドが `[GameState]` に存在しない**ためである
        /// > （判定記録 67 §4 の欠陥 **DF-5**）。**`Pool_t` の瞬間値で代用すると攻撃 A-3 が再び開く。**
        /// </summary>
        public static IpoPriceQuote Quote(in IpoPublicInputs x, in IpoParams p)
        {
            var q = new IpoPriceQuote();
            q.PRef = ReferencePrice(in x, in p, out long vRaw, out bool dropped);
            q.DiscountVRaw = vRaw;
            q.WeDropped = dropped;
            q.OmegaPoolK = OmegaPoolK(x.PoolK, in p);
            q.PStar = new Money(IpoNumerics.ClearingPrice(
                q.OmegaPoolK.Raw, q.PRef.Raw, x.NIpo, p.EpsNum, p.EpsDen));
            // P_IPO = p* · (1 − d_UW)。**切り捨て**（32 §4.7 #10: 公開価格を低く ＝ プレイヤー不利側）
            q.PIpo = new Money((long)DivRound.Div(
                (Int128)q.PStar.Raw * (10_000 - p.DUwBps), (Int128)10_000, Rounding.Floor));
            return q;
        }

        /// <summary>
        /// 32 §11.3 の性質表「整合性」: `n_IPO · p_ref = ω_IPO · Pool^K` のとき `p* = p_ref`。
        /// **常設検査と単体テストが参照する述語**（機構が式どおりであることの表明）。
        /// </summary>
        public static bool BalancedCaseHolds(long pRef, long nIpo, in IpoParams p)
        {
            if (pRef <= 0 || nIpo <= 0) return true;
            Int128 w = (Int128)pRef * nIpo;
            if (w > (Int128)long.MaxValue) return true;   // 表現域外は判定しない
            long pStar = IpoNumerics.ClearingPrice((long)w, pRef, nIpo, p.EpsNum, p.EpsDen);
            return pStar == pRef;
        }
    }
}

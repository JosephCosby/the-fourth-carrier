using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// `32` §17.1 ［確定］のうち **価格形成（§3）とマーケットインパクト（§4）** に属するもの。
    /// **本クラスは値を発明しない。** 各定数に正本節を付す。
    /// 分数のまま持ち、Fx への変換は 1 箇所（プロパティ）に閉じる —— 十進小数の literal を置くと
    /// 「設計書の値」と「実装の値」が別物になりうるため（`contracts/rounding-determinism` §1.2）。
    /// </summary>
    public static class PriceParams
    {
        // ── §4.2 マーケットインパクト ──────────────────────────────────────────
        /// <summary>`λ = 0.35`（`32` §4.2 ［確定］。§10.3 が `λ ≥ 0.2667` を要求・余裕 31.2%）。</summary>
        public const long LambdaNum = 35, LambdaDen = 100;
        public static Fx Lambda => PriceMath.Ratio(LambdaNum, LambdaDen);

        /// <summary>`q_tick` ＝ 発行済株式数の 2.5%／ティック（`32` §4.2 ［確定］）。</summary>
        public const long QTickNum = 25, QTickDen = 1000;

        /// <summary>`|λ·A/S| ≤ 8.0`（`32` §4.2.1 (2) ［確定］）。</summary>
        public static Fx ExpDomain => PriceMath.ExpDomain;

        // ── §3.3 参照価格 ─────────────────────────────────────────────────────
        /// <summary>恒久の乱数の 1 期の幅 `σ_ε = 9.7%`［可変 7〜12%］（`32` §3.3。利益と金利の分 約 2.4% と合わせ 1 期 10%・年 20%＝実在の大型株の水準 E1）。</summary>
        public const long SigmaEpsNum = 970, SigmaEpsDen = 10_000;
        public static Fx SigmaEps => PriceMath.Ratio(SigmaEpsNum, SigmaEpsDen);

        /// <summary>恒久の乱数の帯 `|m| ≤ ln 4`（Exp の定義域の守り。16 期で 1 社が届く見込みはほぼ 0・帯の幅は DEFER(D-84)）。</summary>
        public const long MMaxNum = 13_863, MMaxDen = 10_000;
        public static Fx MMax => PriceMath.Ratio(MMaxNum, MMaxDen);

        /// <summary>`ε`・`ξ` の切断幅 ＝ `±3σ`（`32` §3.3。`40-02` 検査点 V-M5d）。</summary>
        public const int XiTruncSigma = 3;

        // ── §4.6 取引コスト ───────────────────────────────────────────────────
        /// <summary>`f_rate = 0.40%`（`32` §4.4・§4.6 ［確定］）。</summary>
        public const long FeeRateNum = 40, FeeRateDen = 10_000;
        /// <summary>`f_min` ＝ 総資産の 0.0005%（`32` §4.4 ［確定］。`40-02` X-13 が未実装と検出した成分）。</summary>
        public const long FeeMinNum = 5, FeeMinDen = 1_000_000;
        /// <summary>ハーフスプレッド `h_spread = 0.80%`（`32` §4.6 ［確定］）。</summary>
        public const long HalfSpreadNum = 80, HalfSpreadDen = 10_000;
        /// <summary>往復コスト率 `c_rt = 2.40%`（`32` §4.6 ［確定］。`= 2(f_rate + h_spread)`）。</summary>
        public const long CrtNum = 240, CrtDen = 10_000;
        public static Fx Crt => PriceMath.Ratio(CrtNum, CrtDen);

        /// <summary>ディスカウント発行 `d_iss = 3.00%`（`32` §9.2 ［確定］。往復の第 1 層で効く）。</summary>
        public const long DIssNum = 300, DIssDen = 10_000;

        // ── §4.5 膨張係数 ─────────────────────────────────────────────────────
        /// <summary>
        /// `n_eff/n_max = (e^x − 1)/x`（`x = λ·θ_max = 0.0875`）＝ **1.045054**（`32` §4.5。m-1 で 1.0446 から訂正）。
        /// **literal を置かず `PriceMath.ExpM1OverX` から導く** —— 設計書の数値は検算で照合する。
        /// </summary>
        public static Fx InflationFactor => PriceMath.ExpM1OverX(
            Fx.Mul(Lambda, ThetaMax, Rounding.Nearest));

        /// <summary>`θ_max = 0.25`（`32` §5.1 の発行体別保有上限。§4.2.1 (1) の有界性証明が用いる）。</summary>
        public const long ThetaMaxNum = 25, ThetaMaxDen = 100;
        public static Fx ThetaMax => PriceMath.Ratio(ThetaMaxNum, ThetaMaxDen);

        // ── §6 同時決定パラメータ（本担当の証明が引くもののみ）──────────────
        /// <summary>`W = 3` ティック（`32` §6.2 ［確定］）。</summary>
        public const int W = 3;
        /// <summary>`K = 4` ティック（`32` §6.2.1 ［確定］。(D) 基準価格の平均期間）。</summary>
        public const int K = 4;
        /// <summary>キャンペーン長上限（NFR-004）。FR-833 の `H` 掃引の右端。</summary>
        public const int HMaxCampaign = 200;

        // ── §3.2 評価系 ───────────────────────────────────────────────────────
        /// <summary>`H_fc = 20` ティック（＝ 競争優位期間 CAP。`32` §3.2 ［確定］）。</summary>
        public const int HFc = 20;
        /// <summary>`ĝ^val` の上限 `+3%`／年（`32` §3.2 ［確定］。`PBR_max` の前提）。</summary>
        public const long GValMaxNum = 3, GValMaxDen = 100;
        /// <summary>`ĝ^val` の下限 `−5%`／年（`32` §3.2 の `clamp(ĝ, −5%, +8%)` の下端）。</summary>
        public const long GValMinNum = -5, GValMinDen = 100;
        /// <summary>`ĝ` の生の上限 `+8%`／年（UI・KPI 予測用。**評価式には入らない**）。</summary>
        public const long GRawMaxNum = 8, GRawMaxDen = 100;
        /// <summary>宣言上界 `PBR_max = 3.60`（隅の厳密値 2.9023。`32` §3.2・§13.3 ［確定］）。</summary>
        public const long PbrMaxNum = 360, PbrMaxDen = 100;
        public static Fx PbrMax => PriceMath.Ratio(PbrMaxNum, PbrMaxDen);
        /// <summary>`IC/E ≤ 1 + (D/E)_max = 4.00`（`32` §13.3。`e_min = 0.25` によるハード上限）。</summary>
        public const long IcOverEMaxNum = 4, IcOverEMaxDen = 1;

        // ── §13 RA-1 ─────────────────────────────────────────────────────────
        /// <summary>`g_max` ＝ 発行済株式数の 7%／決議（`32` §9.3 ［確定］。v1.1 で 15% から引き下げ）。</summary>
        public const long GMaxNum = 7, GMaxDen = 100;
        /// <summary>期間あたり自己株式取得量上限 ＝ 4 ティックあたり発行済の 2%（`32` §9.4 ［確定］）。</summary>
        public const long BuybackCapNum = 2, BuybackCapDen = 100;
        public const int BuybackCapTicks = 4;
        /// <summary>`E_max = ±15%`（`32` §13.1 ［確定］。1 事象の `V̂^pub` への累積影響上限）。</summary>
        public const long EMaxNum = 15, EMaxDen = 100;
        /// <summary>RA-1 変種① の年率上限 0.1764%（時価総額比。`32` §13.1）。単位は 1e-6（ppm）。</summary>
        public const long Ra1Variant1Ppm = 1764;
        /// <summary>1 年 ＝ 4 ティック。</summary>
        public const int TicksPerYear = 4;

        /// <summary>FR-833 右辺の年率 6.00%（株式期待リターン帯の上限。単利・始点評価）。</summary>
        public const long EquityReturnCapNum = 6, EquityReturnCapDen = 100;
    }
}

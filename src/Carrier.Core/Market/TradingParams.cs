using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// (A) ショートスイング・(D) 基準価格・(D-2) ブラックアウトのパラメータ。
    /// **値の正本は 32 §17.1 のパラメータ表**（本ファイルは値を再定義せず写す）。
    ///
    /// ### なぜ const ではなく構造体で注入するのか［拘束的］
    /// **陽性対照（機構を外すと何ができてしまうかを示すテスト）を書けるようにするため**である。
    /// 閾値を `const` で埋め込むと「機構を外した世界」をテストから構成できず、
    /// 「この検査は本当に何かを捕まえているのか」を示せない。
    /// 32 §12.3 のレッドチーム探索は**機構を外した対照**を要求しており、
    /// 注入可能性はその要求の実装形である。
    /// **既定値 <see cref="Default"/> のみが 32 §17.1 の確定値である**。
    /// </summary>
    public readonly struct TradingParams
    {
        /// <summary>`W` ＝ 3 ティック（32 §17.1）。(A) の規制期間。</summary>
        public readonly int W;
        /// <summary>`K` ＝ 4 ティック（32 §17.1）。`R_t` の VWAP 窓。</summary>
        public readonly int K;
        /// <summary>`L_bo` ＝ 3 ティック（奇数・`t_e` 中心対称。32 §8.4）。</summary>
        public readonly int LBo;
        /// <summary>`v_min` ＝ 発行済株式数の 0.10%（32 §8.1）。VWAP の最小重み。</summary>
        public readonly long VMinBpsOfS;
        /// <summary>`h_spread` ＝ 0.80%（32 §4.6・§17.1。値は 4 章が正本・本担当は基準価格へ適用するのみ）。</summary>
        public readonly long HSpreadBps;
        /// <summary>`f_rate` ＝ 0.40%（32 §4.6・§17.1）。</summary>
        public readonly long FRateBps;

        public TradingParams(int w, int k, int lBo, long vMinBpsOfS, long hSpreadBps, long fRateBps)
        {
            if (k < 1) throw new ArgumentOutOfRangeException(nameof(k), k, "K ≥ 1");
            if (w < 0) throw new ArgumentOutOfRangeException(nameof(w), w, "W ≥ 0");
            W = w; K = k; LBo = lBo;
            VMinBpsOfS = vMinBpsOfS; HSpreadBps = hSpreadBps; FRateBps = fRateBps;
        }

        /// <summary>32 §17.1 の確定値。</summary>
        public static readonly TradingParams Default = new TradingParams(
            w: 3, k: 4, lBo: 3, vMinBpsOfS: 10, hSpreadBps: 80, fRateBps: 40);

        // ── 陽性対照のための機構除去（既定値からの単一の差し替え）────────────────
        /// <summary>(A) を無効化した世界（`W = 0`）。**陽性対照でのみ用いる。**</summary>
        public TradingParams WithW(int w) => new TradingParams(w, K, LBo, VMinBpsOfS, HSpreadBps, FRateBps);
        /// <summary>`v_min` を外した世界（単一ティックが VWAP を支配できる）。**陽性対照専用。**</summary>
        public TradingParams WithVMin(long bps) => new TradingParams(W, K, LBo, bps, HSpreadBps, FRateBps);
        public TradingParams WithK(int k) => new TradingParams(W, k, LBo, VMinBpsOfS, HSpreadBps, FRateBps);
    }

    /// <summary>
    /// 資本政策取引（32 §9）のパラメータ。値の正本は 32 §17.1。
    /// </summary>
    public readonly struct CapitalParams
    {
        /// <summary>`g_max` ＝ 発行済の 7%／決議（32 §9.3。v1.1 で 15% から引き下げ）。</summary>
        public readonly long GMaxBps;
        /// <summary>`D_auth` ＝ 2 ティック（付議 → 効力発生）。</summary>
        public readonly int DAuth;
        /// <summary>発行承認枠の有効期間 ＝ 4 ティック（効力発生から。会社法 200 条の委任は 1 年以内・判断 20261121-5b02d066 L2）。</summary>
        public readonly int AuthValidity;
        /// <summary>自己株式取得量上限の窓 ＝ 4 ティック（32 §9.4）。</summary>
        public readonly int BuybackWindow;
        /// <summary>窓あたりの取得量上限 ＝ 発行済の 2%（32 §9.4。v1.1 で 4% から引き下げ）。</summary>
        public readonly long BuybackCapBps;
        /// <summary>`φ_min` ＝ 25%（32 §14.1）。最低流通株式比率。</summary>
        public readonly long PhiMinBps;
        /// <summary>`ω_liq` ＝ 30%（32 §5.3）。1 ティックにプールが純購入できる比率。</summary>
        public readonly long OmegaLiqBps;
        /// <summary>`d_iss` ＝ 3.00%（32 §9.2）。増資ディスカウント。</summary>
        public readonly long DIssBps;
        public readonly long DisposalPerTickBps;
        public readonly int DisposalDeadline;

        public CapitalParams(long gMaxBps, int dAuth, int authValidity, int buybackWindow,
                             long buybackCapBps, long phiMinBps, long omegaLiqBps, long dIssBps,
                             long disposalPerTickBps, int disposalDeadline)
        {
            GMaxBps = gMaxBps; DAuth = dAuth; AuthValidity = authValidity;
            BuybackWindow = buybackWindow; BuybackCapBps = buybackCapBps;
            PhiMinBps = phiMinBps; OmegaLiqBps = omegaLiqBps; DIssBps = dIssBps;
            DisposalPerTickBps = disposalPerTickBps; DisposalDeadline = disposalDeadline;
        }

        /// <summary>32 §17.1 の確定値。`φ_min = 25%` は上場の申請・実行と上場後のガードで同じ値（版を問わない・k28）。</summary>
        public static readonly CapitalParams Default = new CapitalParams(
            gMaxBps: 700, dAuth: 2, authValidity: 4,
            buybackWindow: 4, buybackCapBps: 200,
            phiMinBps: 2500, omegaLiqBps: 3000, dIssBps: 300,
            disposalPerTickBps: DelistingGuard.StagedDisposalPerTickBp,
            disposalDeadline: DelistingGuard.StagedDisposalDeadlineTicks);

        // ── 陽性対照（各機構を 1 つだけ外す）────────────────────────────────
        /// <summary>発行承認枠を外した世界（枠 ＝ 発行済の 100 倍）。**陽性対照専用。**</summary>
        public CapitalParams WithGMax(long bps) => new CapitalParams(
            bps, DAuth, AuthValidity, BuybackWindow, BuybackCapBps, PhiMinBps, OmegaLiqBps, DIssBps,
            DisposalPerTickBps, DisposalDeadline);
        /// <summary>取得量上限を外した世界。**陽性対照専用。**</summary>
        public CapitalParams WithBuybackCap(long bps) => new CapitalParams(
            GMaxBps, DAuth, AuthValidity, BuybackWindow, bps, PhiMinBps, OmegaLiqBps, DIssBps,
            DisposalPerTickBps, DisposalDeadline);
        /// <summary>最低流通比率を替えた写し（陽性対照の `φ_min = 0` で使う）。</summary>
        public CapitalParams WithPhiMin(long bps) => new CapitalParams(
            GMaxBps, DAuth, AuthValidity, BuybackWindow, BuybackCapBps, bps, OmegaLiqBps, DIssBps,
            DisposalPerTickBps, DisposalDeadline);
        /// <summary>プールの受容規則を外した世界（`ω_liq` ＝ 無限）。**陽性対照専用。**</summary>
        public CapitalParams WithOmegaLiq(long bps) => new CapitalParams(
            GMaxBps, DAuth, AuthValidity, BuybackWindow, BuybackCapBps, PhiMinBps, bps, DIssBps,
            DisposalPerTickBps, DisposalDeadline);
        public CapitalParams WithDAuth(int d) => new CapitalParams(
            GMaxBps, d, AuthValidity, BuybackWindow, BuybackCapBps, PhiMinBps, OmegaLiqBps, DIssBps,
            DisposalPerTickBps, DisposalDeadline);
    }

    /// <summary>
    /// IPO 公開算定式（32 §11.3）のパラメータ。値の正本は 32 §17.1。
    /// **`ε = 5/2` は有理数のまま持つ** —— 固定小数点に落とすと `p*` の「許容誤差 0」
    /// （32 §11.3 の精度基準）が実装依存になるため（<see cref="IpoNumerics"/> を見よ）。
    /// </summary>
    public readonly struct IpoParams
    {
        public readonly long OmegaIpoBps;
        /// <summary>`docs/core/stock-market.md` §17.1 の条文値そのもの（＝ 0.35）。**記録用。上界を掛ける前の値。**</summary>
        public readonly long OmegaIpoSpecBps;
        /// <summary>構造的上界が実際に拘束しているか（`実効 &lt; 条文値`）。**検査の測点。**</summary>
        public readonly bool OmegaIpoIsStructurallyCapped;
        /// <summary>`ε` の分子（＝ 5）。`ε = 2.50`。</summary>
        public readonly int EpsNum;
        /// <summary>`ε` の分母（＝ 2）。</summary>
        public readonly int EpsDen;
        /// <summary>`w_E` ＝ 0.50。</summary>
        public readonly long WeBps;
        /// <summary>`w_B` ＝ 0.30。</summary>
        public readonly long WbBps;
        /// <summary>`w_S` ＝ 0.20。</summary>
        public readonly long WsBps;
        /// <summary>`μ_S` ＝ 1.20。</summary>
        public readonly long MuSBps;
        /// <summary>`d_UW` ＝ 15.00%（引受ディスカウント。プレイヤーの実コスト。FR-888。初日の平均上昇 米 18.8%・日 48.7%〔Ritter〕・判断 20261121-5b02d066 E4）。</summary>
        public readonly long DUwBps;
        /// <summary>`H_fc` ＝ 20（割引係数 `v = (1 + r_e/4)^{−H_fc}`）。</summary>
        public readonly int HFc;
        /// <summary>IPO 実費 ＝ 調達額の 7.0%（32 §11.4。米の引受手数料は 7% に集中〔Chen–Ritter 2000〕）。</summary>
        public readonly long FeeRateBps;
        /// <summary>IPO 固定費 ＝ 総資産の 0.05%（32 §11.4）。</summary>
        public readonly long FixedFeeBpsOfAssets;
        /// <summary>IPO-3 下側係留 ＝ `0.5 · V̂^pub_0`。</summary>
        public readonly long LowerAnchorBps;
        /// <summary>IPO-3 上側係留 ＝ `1.5 · V̂^pub_0`（R-2）。</summary>
        public readonly long UpperAnchorBps;
        /// <summary>所要ティック ＝ 3（申請 → 審査 → 上場。32 §11.4）。</summary>
        public readonly int LeadTicks;
        /// <summary>
        /// `N` ＝ 12（IPO 申請の失効。32 §11.4.1・FR-893）。
        /// `apply + ExpiryTicks ≤ t` かつ上場未成立で申請が失効する（ハード期限。
        /// ブラックアウトによる上場ティック繰延には優先する）。
        /// 下界根拠: `N > LeadTicks(3) + L_bo(3) = 6`。`N = 12` は下界の 2 倍の余裕。
        /// </summary>
        public readonly int ExpiryTicks;

        public IpoParams(long omegaIpoBps, int epsNum, int epsDen, long weBps, long wbBps, long wsBps,
                         long muSBps, long dUwBps, int hFc, long feeRateBps, long fixedFeeBpsOfAssets,
                         long lowerAnchorBps, long upperAnchorBps, int leadTicks, int expiryTicks)
        {
            if (epsDen <= 0 || epsNum <= 0)
                throw new ArgumentOutOfRangeException(nameof(epsNum), "ε > 0");
            EpsNum = epsNum; EpsDen = epsDen;
            OmegaIpoSpecBps = omegaIpoBps;
            long cap = StructuralOmegaIpoCapBps(epsNum, epsDen);
            OmegaIpoBps = omegaIpoBps < cap ? omegaIpoBps : cap;
            OmegaIpoIsStructurallyCapped = OmegaIpoBps < OmegaIpoSpecBps;
            WeBps = weBps; WbBps = wbBps; WsBps = wsBps; MuSBps = muSBps;
            DUwBps = dUwBps; HFc = hFc; FeeRateBps = feeRateBps; FixedFeeBpsOfAssets = fixedFeeBpsOfAssets;
            LowerAnchorBps = lowerAnchorBps; UpperAnchorBps = upperAnchorBps; LeadTicks = leadTicks;
            ExpiryTicks = expiryTicks;
        }

        public static readonly IpoParams Default = new IpoParams(
            omegaIpoBps: 3500, epsNum: 5, epsDen: 2,
            weBps: 5000, wbBps: 3000, wsBps: 2000, muSBps: 12000,
            dUwBps: 1500, hFc: 20, feeRateBps: 700, fixedFeeBpsOfAssets: 5,
            lowerAnchorBps: 5000, upperAnchorBps: 15000, leadTicks: 3, expiryTicks: 12);

        public static long StructuralOmegaIpoCapBps(int epsNum, int epsDen)
        {
            if (epsDen <= 0 || epsNum <= 0)
                throw new ArgumentOutOfRangeException(nameof(epsNum), "ε > 0");
            // (1+ε)·c_rt を bps で: ((epsNum+epsDen)/epsDen) × (CrtNum/CrtDen) × 10000
            return (long)DivRound.Div(
                (Int128)(epsNum + epsDen) * PriceParams.CrtNum * 10_000,
                (Int128)epsDen * PriceParams.CrtDen, Rounding.Floor);
        }

        public IpoParams WithOmegaIpo(long bps) => new IpoParams(
            bps, EpsNum, EpsDen, WeBps, WbBps, WsBps, MuSBps, DUwBps, HFc, FeeRateBps,
            FixedFeeBpsOfAssets, LowerAnchorBps, UpperAnchorBps, LeadTicks, ExpiryTicks);
        /// <summary>係留を外した世界（IPO-3 の 0.5〜1.5 倍レンジを撤去）。**陽性対照専用。**</summary>
        public IpoParams WithAnchors(long lowerBps, long upperBps) => new IpoParams(
            OmegaIpoBps, EpsNum, EpsDen, WeBps, WbBps, WsBps, MuSBps, DUwBps, HFc, FeeRateBps,
            FixedFeeBpsOfAssets, lowerBps, upperBps, LeadTicks, ExpiryTicks);
        /// <summary>失効期限 `N` を差し替えた世界（既定 12）。**検出力テスト専用**（32 §11.4.1）。</summary>
        public IpoParams WithExpiryTicks(int expiryTicks) => new IpoParams(
            OmegaIpoSpecBps, EpsNum, EpsDen, WeBps, WbBps, WsBps, MuSBps, DUwBps, HFc, FeeRateBps,
            FixedFeeBpsOfAssets, LowerAnchorBps, UpperAnchorBps, LeadTicks, expiryTicks);
    }
}

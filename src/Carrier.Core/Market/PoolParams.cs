using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public sealed class PoolParams
    {
        // ── 尺度 ─────────────────────────────────────────────────────────
        public const long Bp = 10_000;
        public const long Ppm = 1_000_000;

        // ── §5.3 受容規則 ───────────────────────────────────────────────
        /// <summary>
        /// `ω_liq = 30%`［確定］。**1 ティックにプールが<u>純購入</u>できる総額の上限**（`docs/core/stock-market.md` §5.3）。
        /// 枯渇までに最低 4 ティックを要する（`0.7^4 = 0.24`）ことの根拠であり、
        /// **「枯渇は 1 手ではなく複数ティックの計画である」という §5.6 の主張の唯一の支柱**である。
        /// </summary>
        public const long OmegaLiqBp = 3_000;

        // ── §5.1 建玉上限 ───────────────────────────────────────────────
        /// <summary>`X = 3%`。株式保有総額（自社株・国債を除く。時価評価）／総資産の上限（stock-market.md §6.3 の K6・判断 20261121-ae5180e8 の問 1。確定は DEFER(D-85)）。</summary>
        public const long PositionXBp = 300;
        /// <summary>`θ_max = 25%`［確定］。発行体別の保有株数上限（`docs/core/stock-market.md` §10.3 が `λ ≥ 0.2667` を要求する側）。</summary>
        public const long ThetaMaxBp = 2_500;

        // ── §10.2 支配権プレミアム ───────────────────────────────────────
        /// <summary>`π = 25%`［確定］。**取得済み持分に応じて縮小しない定数**（FR-882）。</summary>
        public const long PiPremiumBp = 2_500;
        /// <summary>`λ = 0.35`［確定］。§10.3 の経路単調性の下限 `π/((1+π)(1−θ_max)) = 0.26667` に対し余裕 31.2%。</summary>
        public const long LambdaBp = 3_500;
        /// <summary>§10.3 が要求する `λ` の下限（`0.25 / (1.25 × 0.75)`）を bp で表した値 ＝ 2,666.67 → 切り上げ 2,667。</summary>
        public const long LambdaMinRequiredBp = 2_667;

        // ── §14.1 流通株式比率ガード ─────────────────────────────────────
        /// <summary>`φ_min = 25%`［確定］（FR-873）。**執行後に厳密充足**（`docs/core/stock-market.md` §14.1 の切り下げ規約）。値の持ち主は <see cref="CapitalParams.Default"/>（1 か所）。</summary>
        public static long PhiMinBp => CapitalParams.Default.PhiMinBps;

        // ── §5.6.1 上場 AI 競合の倒産 ────────────────────────────────────
        /// <summary>`V_floor = 1 CU/株`［確定］。`ln V̂^pub` の未定義回避のため、下回る前に倒産判定を先行させる。</summary>
        public const long VFloorRaw = 1;

        // ── `docs/core/economy.md` §3.6 補充式 ────────────────────────────────────────
        /// <summary>`α_pool = 0.90%／ティック × 初期プール残高`［可変 0.6〜1.4%］。</summary>
        public const long AlphaPoolBp = 90;
        /// <summary>`Cap_pool = 初期プール残高の 1.5%／ティック`［確定］（FR-610 の「上限」）。</summary>
        public const long CapPoolBp = 150;
        /// <summary>`β_pool = 0.20`［可変 0.10〜0.35］。</summary>
        public const long BetaPoolBp = 2_000;
        /// <summary>`g* = 2.00%／年`［確定］（潜在成長率。`GDPI` の趨勢）。</summary>
        public const long GStarPctPerYearX100 = 200;
        /// <summary>`GDPI` の初期値（＝ 1.0）を ppm で表したもの。`docs/core/economy.md` §3.6 は `GDPI_0` を明示しないが指数である。</summary>
        public const long Gdpi0Ppm = Ppm;

        /// <summary>
        /// `Pool_0 = 3.60 × 10^11 CU`［`docs/core/balance-sheet.md` §2.4・§1 パラメータ表］。
        ///
        /// **これは状態ではなく較正定数である** —— `docs/core/economy.md` §3.6 は `α_pool`・`Cap_pool` を
        /// 「**初期**プール残高の n%」と定義しており、補充量は `Pool_t` ではなく `Pool_0` に比例する。
        /// **この区別が FR-815（補充速度の独立性）の成否を分ける**（§5.4 の検査 PL-2 を参照）。
        /// </summary>
        public Money Pool0 = new Money(360_000_000_000L);

        public const long PoolMarketScaleBp = 10_000;

        /// <summary>既定インスタンス（`docs/core/balance-sheet.md` §2.4 の較正値）。</summary>
        public static readonly PoolParams Default = new PoolParams();

        /// <summary>`Pool_0` を差し替えた複製（fixture の規模に合わせるため。値の意味は変えない）。</summary>
        public static PoolParams WithPool0(Money pool0) => new PoolParams { Pool0 = pool0 };

        /// <summary>clamp（`System.Math` を用いない。C9）。</summary>
        public static long Clamp(long v, long lo, long hi) => v < lo ? lo : (v > hi ? hi : v);
    }
}

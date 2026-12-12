using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// `docs/core/stock-market.md` §14.2 が網羅列挙する「流通株式数を変化させうる事象」13 件。
    /// **列挙は証明の一部である** —— 定理 2 は「`φ` を減少させうるのは E3・E4・E12 のみ」に依拠する。
    /// ∴ **列挙外の経路で `S`／`F^s` が動いていないこと**が検査対象になる（`M4DelistingTests` の `DL-9`）。
    /// </summary>
    public enum FloatEvent
    {
        /// <summary>E1 増資（公募・第三者割当）。`S +m`・`φ ↑`（希薄化）。ガード不要。</summary>
        E1_Issue = 1,
        /// <summary>E2 IPO。`S +n_IPO`・`φ ↑`。ガード不要（ただし基底ケースは IPO-1 が強制する）。</summary>
        E2_Ipo = 2,
        /// <summary>E3 自社株買い＋即時消却。`S −n`・**`φ ↓`**。ガード: FR-873。</summary>
        E3_BuybackCancel = 3,
        /// <summary>E4 M&amp;A 加入時の自社株の取り込み（消却＋処分待ち）。**`φ ↓`**。ガード: M&amp;A の受理判定（<see cref="DelistingGuard.MergerKeepsGuard"/>）。</summary>
        E4_MergerSelfShareCancel = 4,
        /// <summary>E5 段階的売出し（処分待ち → 市場）。`φ ↑`（処分待ちは自己株式で `F` に数えない。L5）。</summary>
        E5_StagedDisposal = 5,
        /// <summary>E6 配当・格付変動・株価変動。`φ` 不変（FR-715）。</summary>
        E6_DividendRatingPrice = 6,
        /// <summary>E7 減資・株式併合。**未実装**（機構が存在しない）。</summary>
        E7_CapitalReduction = 7,
        /// <summary>E8 金庫株の保有。**未実装**（FR-869 が禁じる）。</summary>
        E8_TreasuryHold = 8,
        /// <summary>E9 自発的上場廃止（非公開化）。**未実装**（FR-874）。</summary>
        E9_VoluntaryDelisting = 9,
        /// <summary>E10 AI 競合／プールによる自社株の市場売買。`φ` 不変（FR-116）。</summary>
        E10_MarketTradeOfOwnShares = 10,
        /// <summary>E11 買収防衛の成否判定。`φ` 不変（`f` を参照するのみ。FR-717）。</summary>
        E11_DefenseOutcome = 11,
        /// <summary>E12 整数丸め。潜在的に **`φ ↓`**。ガード: §14.1 の切り下げ規約。</summary>
        E12_IntegerRounding = 12,
        /// <summary>E13 上場 AI 競合の倒産・退出時の自社株の帰趨。`φ` 不変（AI 競合は自社株を保有しない）。</summary>
        E13_AiPeerBankruptcy = 13,
    }

    /// <summary>`φ` への効果。</summary>
    public enum FloatEffect { Increases = 1, Unchanged = 0, Decreases = -1, NotImplemented = -2 }

    /// <summary>
    /// **上場廃止の到達不能性（`docs/core/stock-market.md` §14・FR-874・FR-864・FR-872・FR-873）。**
    ///
    /// ```
    /// 流通株式      F_t = S_t − F^s_t − P_t              （§14.1。処分待ち P は自己株式で F に数えない）
    /// 流通株式比率  φ_t = F_t / S_t
    /// ガード        φ_t ≥ φ_min = 25%   ［確定］          （FR-873）
    /// ```
    ///
    /// ── 本クラスが「証明した」と主張してよい範囲［重要］────────────────────
    /// §14.3 の定理 2 は**紙の上の証明**であり、実装が確かめられるのは次の 2 点に限る。
    /// 1. **各ガードが掃引の全域で成立すること**（境界 1 株を含む）。
    /// 2. **列挙 E1〜E13 が実装に対して網羅であること**（`S`／`F^s` を書く経路が列挙外に無いこと）。
    /// **「定理が真であること」を実装で示したとは書かない。**（判定記録 §4 の書き方の規律）
    ///
    /// ── E4 は現状「到達不能」である ─────────────────────────────────
    /// §14.2 の E13 の決着により **AI 競合は自社株を保有しない**（`n_a ≡ 0`）。
    /// ∴ E4 は正常な進行では発火しない。**§14.2 の表が「単体テストで人為的に状態を構成して検証する」ことを
    /// 明示的に許可している**（FR-863 の受入基準）ため、そちらで確かめる。
    /// **前方互換の保険として実装は維持する。**
    /// </summary>
    public static class DelistingGuard
    {
        // ══ 定義 ═════════════════════════════════════════════════════════════

        /// <summary>`F_t = S_t − F^s_t − P_t`（§14.1）。負にならない。</summary>
        public static long Float(long sharesOutstanding, long friendlyShares, long pendingDisposal = 0)
        {
            long f = sharesOutstanding - friendlyShares - pendingDisposal;
            return f > 0 ? f : 0;
        }

        /// <summary>`F_t = S_t − F^s_t − P_t`。</summary>
        public static long Float(WorldState s, int company)
            => company < 0 || company >= Dim.Companies ? 0
             : Float(s.S[company], s.FriendlyShares[company], PendingOf(s, company));

        /// <summary>当該社の処分待ち株式 `P`。`#54` はプレイヤー会社の 1 本だけ（資本政策はプレイヤーだけ）。</summary>
        public static long PendingOf(WorldState s, int company)
            => CapitalActions.IsPlayer(s, company) ? s.PendingDisposal : 0;

        /// <summary>
        /// `φ_t = F_t / S_t` を **bp（1.0 ＝ 10,000）で切り捨て**。
        /// **比率は切り捨て**（`docs/core/detailed-design/40-02-market.md` §3.3 検査点 V-C5・`docs/core/stock-market.md` §4.7 #12）。
        /// `S = 0`（上場前）は定義域外であり `-1` を返す。
        /// </summary>
        public static long PhiBp(long sharesOutstanding, long friendlyShares, long pendingDisposal = 0)
        {
            if (sharesOutstanding <= 0) return -1;
            long f = Float(sharesOutstanding, friendlyShares, pendingDisposal);
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)f * PoolParams.Bp, (Int128)sharesOutstanding, Rounding.Floor),
                "DelistingGuard.PhiBp");
        }

        /// <summary>`φ_t`（bp）。上場していない会社は `-1`。</summary>
        public static long PhiBp(WorldState s, int company)
        {
            if (company < 0 || company >= Dim.Companies) return -1;
            if (!s.CompaniesArr[company].Listed) return -1;
            return PhiBp(s.S[company], s.FriendlyShares[company], PendingOf(s, company));
        }

        /// <summary>ガード充足（`φ ≥ φ_min`）。定義域外（上場前）は「充足」として扱う。</summary>
        public static bool MeetsGuard(WorldState s, int company)
        {
            long phi = PhiBp(s, company);
            return phi < 0 || phi >= PoolParams.PhiMinBp;
        }

        // ══ §14.1 の切り下げ規約 ═════════════════════════════════════════════

        public static long MaxCancellableShares(long sharesOutstanding, long friendlyShares)
        {
            if (sharesOutstanding <= 0) return 0;
            long minRemaining = friendlyShares <= 0
                ? 1
                : DivRound.NarrowToInt64(
                      DivRound.Div((Int128)friendlyShares * PoolParams.Bp,
                                   (Int128)(PoolParams.Bp - PoolParams.PhiMinBp), Rounding.Ceiling),
                      "DelistingGuard.MaxCancellableShares");
            if (minRemaining < 1) minRemaining = 1;
            long n = sharesOutstanding - minRemaining;
            return n > 0 ? n : 0;
        }

        /// <summary>
        /// **E4 の分割**（`docs/core/stock-market.md` §9.6 ③〜⑤）。買収先が保有していた自社株 `n_a` のうち
        /// `n_cancel` を消却し、残り `n_sell` を**処分待ち株式**（段階的売出し）へ回す。
        /// 処分待ちは流通株に数えないので、分け方によらず `φ` は下がる。φ を守るのは分割ではなく
        /// M&amp;A の受理判定 <see cref="MergerKeepsGuard"/> である（消却が多いほど φ は高い）。
        /// </summary>
        public static (long Cancel, long Sell) SplitAcquiredSelfShares(
            long sharesOutstanding, long friendlyShares, long nAcquiredSelfShares)
        {
            if (nAcquiredSelfShares <= 0) return (0, 0);
            long room = MaxCancellableShares(sharesOutstanding, friendlyShares);
            long cancel = room < nAcquiredSelfShares ? room : nAcquiredSelfShares;
            if (cancel < 0) cancel = 0;
            return (cancel, nAcquiredSelfShares - cancel);
        }

        /// <summary>
        /// **E4 のガード**（§14.2・L5）: 買収先が持つ自社株 `n_a` をすべて処分待ちにした最悪の場合でも
        /// `(S − F^s − P − n_a) / S ≥ φ_min`。これを満たせば、どの分け方（消却 c・処分待ち n_a − c）でも
        /// `(S − F^s − P − n_a)/(S − c) ≥ φ_min` が成り立つ。満たさない M&amp;A は対価を払う前に断る。
        /// </summary>
        public static bool MergerKeepsGuard(long sharesOutstanding, long friendlyShares, long pendingDisposal,
                                            long nAcquiredSelfShares)
        {
            if (nAcquiredSelfShares <= 0) return true;
            if (sharesOutstanding <= 0) return false;
            Int128 lhs = (Int128)(sharesOutstanding - friendlyShares - pendingDisposal - nAcquiredSelfShares) * PoolParams.Bp;
            return lhs >= (Int128)PoolParams.PhiMinBp * sharesOutstanding;
        }

        public static bool CanCancel(long sharesOutstanding, long friendlyShares, long n)
        {
            if (n <= 0) return true;
            if (n >= sharesOutstanding) return false;
            return PhiBp(sharesOutstanding - n, friendlyShares) >= PoolParams.PhiMinBp;
        }

        // ══ §14.3 基底ケース（§11.3.1 IPO-1）══════════════════════════════════

        /// <summary>
        /// **基底ケースの強制**（`docs/core/stock-market.md` §11.3.1 IPO-1・§14.3）:
        /// `φ_0 = n_IPO / (S + n_IPO) ≥ φ_min` を満たす最小の `n_IPO`。
        /// ```
        /// n·10000 ≥ φ_min_bp·(S + n)  ⟺  n·(10000 − φ_min_bp) ≥ φ_min_bp·S
        /// ⟺ n ≥ ⌈ φ_min_bp · S / (10000 − φ_min_bp) ⌉ = ⌈ 2500·S / 7500 ⌉
        /// ```
        /// **条件を満たさない募集は実行できず、規模を縮小して実行することも認めない**（§14.3）。
        /// **基底が未証明の帰納法は証明ではない**（v1.0 が Blocker B-4 を受けた箇所）。
        /// </summary>
        public static long MinIpoSharesForBaseCase(long preIpoShares)
        {
            if (preIpoShares <= 0) return 0;
            return DivRound.NarrowToInt64(
                DivRound.Div((Int128)PoolParams.PhiMinBp * preIpoShares,
                             (Int128)(PoolParams.Bp - PoolParams.PhiMinBp), Rounding.Ceiling),
                "DelistingGuard.MinIpoSharesForBaseCase");
        }

        /// <summary>IPO-1 の充足判定（`φ_0 ≥ φ_min`）。</summary>
        public static bool MeetsIpoBaseCase(long preIpoShares, long ipoShares)
            => ipoShares >= MinIpoSharesForBaseCase(preIpoShares);

        // ══ §14.2 の網羅列挙表 ═══════════════════════════════════════════════

        /// <summary>宣言順の列挙（`Enum` の反復を避けるため配列で持つ。C9）。</summary>
        public static readonly FloatEvent[] AllEvents =
        {
            FloatEvent.E1_Issue, FloatEvent.E2_Ipo, FloatEvent.E3_BuybackCancel,
            FloatEvent.E4_MergerSelfShareCancel, FloatEvent.E5_StagedDisposal,
            FloatEvent.E6_DividendRatingPrice, FloatEvent.E7_CapitalReduction,
            FloatEvent.E8_TreasuryHold, FloatEvent.E9_VoluntaryDelisting,
            FloatEvent.E10_MarketTradeOfOwnShares, FloatEvent.E11_DefenseOutcome,
            FloatEvent.E12_IntegerRounding, FloatEvent.E13_AiPeerBankruptcy,
        };

        /// <summary>§14.2 の表の「`φ` への効果」列。</summary>
        public static FloatEffect EffectOf(FloatEvent e) => e switch
        {
            FloatEvent.E1_Issue => FloatEffect.Increases,
            FloatEvent.E2_Ipo => FloatEffect.Increases,
            FloatEvent.E3_BuybackCancel => FloatEffect.Decreases,
            FloatEvent.E4_MergerSelfShareCancel => FloatEffect.Decreases,
            FloatEvent.E5_StagedDisposal => FloatEffect.Increases,
            FloatEvent.E6_DividendRatingPrice => FloatEffect.Unchanged,
            FloatEvent.E7_CapitalReduction => FloatEffect.NotImplemented,
            FloatEvent.E8_TreasuryHold => FloatEffect.NotImplemented,
            FloatEvent.E9_VoluntaryDelisting => FloatEffect.NotImplemented,
            FloatEvent.E10_MarketTradeOfOwnShares => FloatEffect.Unchanged,
            FloatEvent.E11_DefenseOutcome => FloatEffect.Unchanged,
            FloatEvent.E12_IntegerRounding => FloatEffect.Decreases,
            FloatEvent.E13_AiPeerBankruptcy => FloatEffect.Unchanged,
            _ => throw new ArgumentOutOfRangeException(nameof(e), e, "§14.2 の列挙に無い事象"),
        };

        /// <summary>ガードを要する事象か（§14.3 帰納段の対象 ＝ E3・E4・E12）。</summary>
        public static bool RequiresGuard(FloatEvent e) => EffectOf(e) == FloatEffect.Decreases;

        /// <summary>
        /// **上場廃止の発動条件**（`φ < φ_min`）。§14.3 の主張は「これが到達不能である」こと。
        /// **実装は判定関数を持つが、真を返す状態は正常系に存在しない**（解除不要）。
        /// </summary>
        public static bool DelistingTriggered(WorldState s, int company)
        {
            long phi = PhiBp(s, company);
            return phi >= 0 && phi < PoolParams.PhiMinBp;
        }

        // ══ §9.6 段階的売出し ════════════════════════════════════════════════

        /// <summary>1 ティックあたりの売出し上限数量 `0.02 · S`［確定］（`docs/core/stock-market.md` §9.6）。切り捨て。</summary>
        public const long StagedDisposalPerTickBp = 200;
        /// <summary>処分の完了期限 20 ティック［確定］。**期限超過を上場廃止のトリガにしない**（FR-866）。</summary>
        public const int StagedDisposalDeadlineTicks = 20;

        /// <summary>`⌊0.02 · S⌋`。</summary>
        public static long StagedDisposalPerTick(long sharesOutstanding)
            => sharesOutstanding <= 0 ? 0
             : DivRound.NarrowToInt64(
                   DivRound.Div((Int128)sharesOutstanding * StagedDisposalPerTickBp, (Int128)PoolParams.Bp,
                                Rounding.Floor),
                   "DelistingGuard.StagedDisposalPerTick");

        /// <summary>
        /// **プール枯渇時の帰結**（`docs/core/stock-market.md` §9.6・FR-866）:
        /// 売出しが約定しない場合、**消却も上場廃止も発生させず、処分待ち状態を維持する。**
        /// 完了期限を過ぎても未処分が残る場合は**期限を延長する**（期限超過はトリガではない）。
        /// ∴ 本関数は「今ティックに何株処分できるか」だけを返し、失敗を状態遷移に変換しない。
        /// </summary>
        public static long DisposalThisTick(long pendingDisposal, long sharesOutstanding,
                                            Money poolAcceptedValue, Money unitPrice)
        {
            if (pendingDisposal <= 0) return 0;
            long byQuota = StagedDisposalPerTick(sharesOutstanding);
            long byPool = unitPrice.Raw <= 0 ? 0
                : DivRound.NarrowToInt64(
                      DivRound.Div((Int128)poolAcceptedValue.Raw, (Int128)unitPrice.Raw, Rounding.Floor),
                      "DelistingGuard.DisposalThisTick");
            long n = pendingDisposal;
            if (byQuota < n) n = byQuota;
            if (byPool < n) n = byPool;
            return n > 0 ? n : 0;
        }
    }
}

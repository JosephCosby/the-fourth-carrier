using System;
using System.Collections.Generic;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    /// <summary>
    /// **AI 投資家プール**（`docs/core/stock-market.md` §5.2〜§5.4・`docs/core/detailed-design/40-02-market.md` §2.4・FR-608／FR-812／FR-814／FR-815）。
    ///
    /// ── 本モジュールが裏技耐性の土台である理由 ────────────────────────────
    /// **プールが無限なら、いくらでも売れて・いくらでも買える。** そのとき
    /// 建玉上限も (A) も (D) もブラックアウトも「約定できること」を前提に組まれているため、
    /// **他のすべての制限が意味を失う。** ∴ 本モジュールの有限性（`Pool ≥ 0`・`ω_liq · Pool_t`）は
    /// 単独の機能ではなく、**株式市場の全制限が乗る床**である。
    ///
    /// ── 本モジュールの 3 つの拘束 ────────────────────────────────────────
    /// 1. **`ω_liq · Pool_t` は<u>1 ティックあたりの総枠</u>であって経路ごとの枠ではない**（`docs/core/stock-market.md` §5.3）。
    ///    F3（増資・IPO 払込）・F4-a（資産売却）・F5（AI 競合株の売却）は**同一の枠を食い合う。**
    ///    経路ごとに枠を配ると 1 ティックで `n · ω_liq` 抜け、§5.3 の「枯渇までに最低 4 ティック」
    ///    （`0.7^4 = 0.24`）が成立しない。**枯渇が「1 手」になった時点で類型⑦ の閉じ方が崩れる。**
    /// 2. **入力は `Pool_{t−1}`**（`docs/core/stock-market.md` §5.4・`docs/core/detailed-design/40-02-market.md` §2.4）。
    ///    当ティック内の順序に依存させない。`#48 pool` は `T15` まで動かないため
    ///    `s.Pool` を読んでも<u>今は</u>同値だが、それは偶然であって根拠ではない。
    ///    ∴ 本 API は `Pool_{t−1}`（`TickCtx.OpeningPool`）を**引数で**受け取る。
    /// 3. **残高反映は `T15` の集計 1 箇所**（`docs/core/detailed-design/40-01-simcore-accounting.md` §2.1.1［拘束的］）。
    ///    本モジュールは `LedgerBuffer` にしか書かない。`#48 pool` へ直接代入しない。
    ///
    /// ── 記帳しない ─────────────────────────────────────────────────────
    /// 本クラスは**約定可能数量の決定**と**補充額の算定**のみを行う。
    /// 実際の仕訳は経路の所有者（F3／F4-a／F5・S5・S10）が積む。
    /// </summary>
    public static class PoolEngine
    {
        // ══ §5.3 受容規則 ════════════════════════════════════════════════════

        /// <summary>
        /// **1 ティックにプールが純購入できる総額** ＝ `⌊ ω_liq · Pool_{t−1} ⌋`（`docs/core/stock-market.md` §5.3）。
        ///
        /// 切り捨てである理由: 上限は**プール側に有利な向き**（＝ 小さい側）へ倒す。
        /// `docs/core/stock-market.md` §4.7 の丸め規約が「上限は保守側」と定める向きと同方向。
        /// </summary>
        /// <param name="openingPool">`Pool_{t−1}`（`TickCtx.OpeningPool`）。負値は 0 とみなす。</param>
        public static Money MaxNetPurchase(Money openingPool, PoolParams p)
        {
            if (p is null) throw new ArgumentNullException(nameof(p));
            return OmegaCap(openingPool, PoolParams.OmegaLiqBp);
        }

        public static Money OmegaCap(Money pool, long omegaLiqBp)
        {
            if (pool.Raw <= 0) return Money.Zero;
            return Round.Floor(pool, omegaLiqBp, PoolParams.Bp);
        }

        /// <summary>
        /// **`ω_liq` の枠が「1 ティックにつき 1 つ」であることの構造的保証。**
        ///
        /// 経路ごとに `MaxNetPurchase` を呼び直す実装は、同じ枠を経路の数だけ配る。
        /// **本型は消費量を保持し、`Take` が枠を食い減らす。** 呼び出し側が枠を作り直せないよう、
        /// 生成は `TickCtx` の期首残高からのみ行う（`ForTick`）。
        ///
        /// **残余は失効する**（`docs/core/stock-market.md` §5.3「残余は失効し、翌ティックへ持ち越さない」）——
        /// 本型はティックごとに作り直されるため、持ち越しは構成上不可能である。
        /// </summary>
        public sealed class PoolBudget
        {
            /// <summary>`Pool_{t−1}`。</summary>
            public readonly Money OpeningPool;
            /// <summary>当ティックの純購入上限 `⌊ω_liq · Pool_{t−1}⌋`。</summary>
            public readonly Money Cap;
            /// <summary>当ティックに既に消費した純購入額（F3 ＋ F4-a ＋ F5 の合計）。</summary>
            public Money Used { get; private set; }

            private PoolBudget(Money openingPool, Money cap) { OpeningPool = openingPool; Cap = cap; }

            /// <summary>期首残高から当ティックの枠を作る。**ティックにつき 1 個**。</summary>
            public static PoolBudget ForTick(Money openingPool, PoolParams p)
                => new PoolBudget(openingPool, MaxNetPurchase(openingPool, p));

            /// <summary>残枠 ＝ `Cap − Used`（非負）。</summary>
            public Money Remaining => Cap.Raw > Used.Raw ? Cap - Used : Money.Zero;

            /// <summary>
            /// **部分約定**（`docs/core/stock-market.md` §5.3）。希望額のうち残枠までを約定させ、消費を記録して返す。
            /// **超過分は約定せず、当ティックで失効する**（翌ティックへ持ち越さない）。
            /// </summary>
            public Money Take(Money desired)
            {
                if (desired.Raw <= 0) return Money.Zero;
                Money got = Money.Min(desired, Remaining);
                if (got.Raw <= 0) return Money.Zero;
                Used += got;
                return got;
            }

            /// <summary>約定させずに「いくらまで通るか」を返す（FR-823 の発注前表示）。</summary>
            public Money Quote(Money desired) => desired.Raw <= 0 ? Money.Zero : Money.Min(desired, Remaining);

            /// <summary>枠を使い切ったか（枯渇局面の判定）。</summary>
            public bool Exhausted => Remaining.Raw <= 0;
        }

        /// <summary>
        /// **INV-E3 の構造的保証**（`docs/core/detailed-design/40-02-market.md` §2.4）。
        /// 当ティックの純購入が枠を超えていなければ `Pool_t ≥ Pool_{t−1} − ω_liq·Pool_{t−1} ≥ 0`。
        /// </summary>
        public static bool WithinCapacity(PoolBudget b) => b.Used.Raw <= b.Cap.Raw;

        /// <summary>
        /// **枯渇に要するティック数の下界**（`docs/core/stock-market.md` §5.3 の `0.7^4 = 0.24` の実装形）。
        /// 補充を 0 と置き、毎ティック枠いっぱいを抜いたときに残高が `Pool_0` の `targetBp`
        /// を下回るまでのティック数。**§5.6 の「枯渇は 1 手ではなく複数ティックの計画」の測点。**
        /// </summary>
        public static int TicksToDeplete(Money pool0, long targetBp, PoolParams p)
        {
            if (pool0.Raw <= 0) return 0;
            Money pool = pool0;
            Money threshold = Round.Floor(pool0, targetBp, PoolParams.Bp);
            int t = 0;
            while (pool.Raw > threshold.Raw && t < 1_000)
            {
                Money take = MaxNetPurchase(pool, p);
                if (take.Raw <= 0) break;
                pool -= take;
                t++;
            }
            return t;
        }

        // ══ §5.4 補充速度の独立性（FR-815・FR-898・FR-610）════════════════════

        public static Money TotalListedMarketCap(WorldState s, IReadOnlyList<Money> pHat)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (pHat is null) throw new ArgumentNullException(nameof(pHat));
            Int128 acc = Int128.Zero;
            for (int j = 0; j < Dim.Companies; j++)
            {
                if (!s.CompaniesArr[j].Listed || s.S[j] <= 0 || pHat[j].Raw <= 0) continue;
                acc += (Int128)pHat[j].Raw * s.S[j];
            }
            if (acc <= Int128.Zero) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(acc, "PoolEngine.TotalListedMarketCap"));
        }

        public static Money TotalIndustryAssets(WorldState s)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            Money acc = Money.Zero;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                Money a = PoolPositionLimits.TotalAssets(s, c);
                if (a.Raw > 0) acc += a;
            }
            return acc;
        }

        public static Money ScaleBase(Money marketSize, PoolParams p)
        {
            if (p is null) throw new ArgumentNullException(nameof(p));
            long scaled = marketSize.Raw <= 0 ? 0
                : DivRound.NarrowToInt64(
                      DivRound.Div((Int128)marketSize.Raw * PoolParams.PoolMarketScaleBp,
                                   (Int128)PoolParams.Bp, Rounding.Floor),
                      "PoolEngine.ScaleBase");
            return scaled > p.Pool0.Raw ? new Money(scaled) : p.Pool0;
        }

        /// <summary>`Pool_0` を基準に用いる旧形（**条文どおり**）。検査・対照専用。</summary>
        public static Money RefillAmount(PoolParams p, long gdpiPpm, long cBps)
            => RefillAmount(p, gdpiPpm, cBps, p is null ? Money.Zero : p.Pool0);

        public static Money RefillAmount(PoolParams p, long gdpiPpm, long cBps, Money scaleBase)
        {
            if (p is null) throw new ArgumentNullException(nameof(p));
            if (gdpiPpm < 0) throw new ArgumentOutOfRangeException(nameof(gdpiPpm), "GDPI は非負");
            if (p.Pool0.Raw <= 0 || scaleBase.Raw <= 0) return Money.Zero;

            // (1 + β_pool · c_t) を bp で。β=0.20・c=+4.00%pt → 10000 + 8000 = 18000（1.8 倍）
            long multBp = PoolParams.Bp
                        + DivRound.NarrowToInt64(
                              DivRound.Div((Int128)PoolParams.BetaPoolBp * cBps, (Int128)100, Rounding.Floor),
                              "PoolEngine.RefillAmount.mult");
            if (multBp < 0) multBp = 0;   // 深い不況でも補充を負にしない（プールは「引揚げ」を持たない。40-02 §2.4）

            Int128 num = (Int128)scaleBase.Raw * PoolParams.AlphaPoolBp;
            num *= gdpiPpm;
            num *= multBp;
            Int128 den = (Int128)PoolParams.Bp * PoolParams.Ppm * PoolParams.Bp;
            long refill = DivRound.NarrowToInt64(DivRound.Div(num, den, Rounding.Floor), "PoolEngine.RefillAmount");

            long cap = Round.Floor(scaleBase, PoolParams.CapPoolBp, PoolParams.Bp).Raw;
            return new Money(refill < cap ? refill : cap);
        }

        /// <summary>
        /// `GDPI_t = GDPI_{t−1} · (1 + (g* + c_t)/400)`（`docs/core/economy.md` §3.6）。
        /// `g*` は %／年、`c_t` は %pt。分母 400 ＝ 100（%）× 4（ティック／年）。切り捨て。
        /// **本メソッドも `WorldState` を取らない**（同上の理由）。
        /// </summary>
        public static long GdpiNextPpm(long gdpiPpm, long cBps)
        {
            // (g* + c_t)/400 を ppm で。g* は %×100 で保持しているため 100 で割って %pt に戻す。
            //   growthPpm = (GStar/100 + cBps/100) / 400 × 1e6 = (GStar + cBps) × 1e6 / 40000
            long growthPpm = DivRound.NarrowToInt64(
                DivRound.Div((Int128)(PoolParams.GStarPctPerYearX100 + cBps) * PoolParams.Ppm,
                             (Int128)40_000, Rounding.Floor),
                "PoolEngine.GdpiNextPpm.growth");
            Int128 next = (Int128)gdpiPpm * (PoolParams.Ppm + growthPpm);
            long v = DivRound.NarrowToInt64(DivRound.Div(next, (Int128)PoolParams.Ppm, Rounding.Floor),
                                            "PoolEngine.GdpiNextPpm");
            return v < 0 ? 0 : v;
        }

        // ══ 記帳（X-1 例外の形をそのまま踏襲する）══════════════════════════════

        public static void PostRefill(LedgerBuffer buf, Money amount)
        {
            if (buf is null) throw new ArgumentNullException(nameof(buf));
            if (amount.Raw <= 0) return;
            Ledger.Ledger.PostPair(buf, EntityId.None,
                Account.A11_AiInvestorPoolCash, Account.E01_PaidInCapital, amount, FsCode.F5);
        }

        public static Money StepRefill(TickPipeline.TickCtx x, PoolParams p, long gdpiPpm)
        {
            if (x is null) throw new ArgumentNullException(nameof(x));
            long cBps = PoolParams.Clamp(Economy.EconParams.FxToBps(x.S.C), -400, 400);
            Money amount = RefillAmount(p, gdpiPpm, cBps, ScaleBase(x.OpeningIndustryAssets, p));
            PostRefill(x.Buf, amount);
            x.PoolRefillPostedThisTick += amount;
            return amount;
        }

        /// <summary>
        /// 当ティックの仕訳列から**プールの現金純増減**を測る（`A-11` の脚の総和）。
        /// `I-2p` と同じ量だが、**`ctx` を持たない検査（セーブ後の再検査など）でも使える形**にしてある。
        /// </summary>
        public static Money NetPoolCashDelta(System.Collections.Generic.IReadOnlyList<JournalEntry> entries)
        {
            Money net = Money.Zero;
            for (int i = 0; i < entries.Count; i++)
                if (entries[i].Account == Account.A11_AiInvestorPoolCash) net += entries[i].Amount;
            return net;
        }

        /// <summary>
        /// 当ティックの仕訳列から**プールの純購入額**（プールから出た現金の総額）を測る。
        /// **`ω_liq` の枠と突き合わせる測点**（`VerifyMarketPool` の `PL-1`）。
        ///
        /// ### 補充と実約定の切り分けは<u>符号</u>で行う［重要］
        /// `IsRefillShaped`（＝ `Verify.IsUnattributedPoolRefill` と同じ述語）は
        /// **実 `F5`（AI 競合株の売却）のプール脚と補充を区別できない** —— どちらも
        /// 「`fs = F5`・会社 ID なし・`A-11`」だからである。
        /// **しかし符号は区別する**: 補充は `A-11` を**増やし**（借方 ＋）、
        /// プールの購入は `A-11` を**減らす**（貸方 −）。
        /// ∴ 本メソッドは述語ではなく符号で判定する。**述語に依存しないことが本メソッドの要点である。**
        /// </summary>
        public static Money NetPoolPurchase(System.Collections.Generic.IReadOnlyList<JournalEntry> entries)
        {
            Money outflow = Money.Zero;
            for (int i = 0; i < entries.Count; i++)
            {
                JournalEntry e = entries[i];
                if (e.Account != Account.A11_AiInvestorPoolCash) continue;
                if (e.Amount.Raw < 0) outflow += -e.Amount;   // A-11 の減少 ＝ プールが払った
            }
            return outflow;
        }

        public static bool IsRefillShaped(in JournalEntry e)
            => e.Fs == FsCode.F5 && !e.Company.IsValid
            && (e.Account == Account.A11_AiInvestorPoolCash || e.Account == Account.E01_PaidInCapital);
    }
}

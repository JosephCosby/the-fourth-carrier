using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public static class FlowHistory
    {
        /// <summary>`K = 4`（`#103 pool_hist` と同じ長さをミラーする。`docs/core/stock-market.md` §11.3）。</summary>
        public const int K = Dim.PoolHistLen;

        /// <summary>書込位置 ＝ `tick mod K`（導出。head フィールドを持たない。`PoolHistory` と同型）。</summary>
        public static int SlotForTick(TickIndex t) => ((t.Value % K) + K) % K;

        /// <summary>
        /// **当該ティックに発生した、会社 `company` 起点の `S10`／`S11` 経由の正味 `Pool` フローを加算する。**
        /// `delta` の符号は「この取引が `Pool`（`A-11`）をどちらへ動かしたか」と同じ向き
        /// （流入＝正・流出＝負）。**加算する**（1 ティックに複数回呼ばれうる。`WorldState.ApplicantFlowHist`
        /// の doc を見よ）。`delta.Raw == 0` は no-op（不要な書込を避ける）。
        /// </summary>
        public static void AccumulateFlow(WorldState s, int company, Money delta)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (company < 0 || company >= Dim.Companies) return;
            if (delta.Raw == 0) return;
            int idx = WorldState.IdxCompanyFlow(company, SlotForTick(s.Tick));
            s.ApplicantFlowHist[idx] += delta;
        }

        /// <summary>
        /// **次ティックのスロットを空ける**（`CapitalActions.RollBuybackWindow` と同一の規律。
        /// `#53 buyback_recent` で実際に起きた事故——スロットを空ける位置を誤ると集計が壊れる——
        /// と同じ形を避けるため、head を持たず「次ティックの分だけを毎ティック末尾で空ける」形を
        /// そのまま踏襲する）。**全社分**を空ける（`S10`／`S11` を起こせるのは現状プレイヤーのみだが、
        /// 状態自体は会社次元を持つため全社を空にする）。
        ///
        /// **`Tick.cs` から `RollBuybackWindow` と並べて毎ティック 1 回呼ぶこと**
        /// （`T1` より後・`T15` より前。呼び忘れると次に同じスロットが使われる `K` ティック後まで
        /// 古い値が残り続け、`t` に依存した壊れ方をする——単一ティック検査では落ちない）。
        /// </summary>
        public static void RollWindow(WorldState s, TickIndex t)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            int next = ((t.Value + 1) % K + K) % K;
            for (int c = 0; c < Dim.Companies; c++)
                s.ApplicantFlowHist[WorldState.IdxCompanyFlow(c, next)] = Money.Zero;
        }

        public static Money Reading(WorldState s, int company, Money poolK)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            if (company < 0 || company >= Dim.Companies) return poolK;

            // Σ_{k=0}^{K-1} (k+1)・flow_i(t-1-k) —— k=0 が窓内でいちばん新しいティック t-1
            // （Pool_{t-1}。重み1）、k=K-1 が窓の先頭 t-K（Pool_{t-K}。重みK）。
            // **`Pool^K_t` 自身が `Pool_t` を含まない**ことに整列させる（クラス doc の「罠」注記）。
            Int128 weightedSum = Int128.Zero;
            for (int k = 0; k < K; k++)
            {
                int slot = SlotForTick(new TickIndex(s.Tick.Value - 1 - k));
                long flow = s.ApplicantFlowHist[WorldState.IdxCompanyFlow(company, slot)].Raw;
                weightedSum += (Int128)flow * (k + 1);
            }

            long excluded = DivRound.NarrowToInt64(
                DivRound.Div(weightedSum, (Int128)K, Rounding.Ceiling), "FlowHistory.Reading.excluded");

            // `PoolHistory.Avg` が「負の平均は定義域外（INV-E3が別途保証する）」として 0 に
            // 落とすのと同じ規律——`reading_i` を負値のまま `IpoPricing` へ渡さない
            // （`Pool^K` は非負を前提に設計された量であり、下流の数値計算が非負を仮定している
            // 可能性を発明せずに潰す。0 未満は「IPO-2 を満たさない」方向であり安全側）。
            Int128 result = (Int128)poolK.Raw - excluded;
            if (result < Int128.Zero) return Money.Zero;
            return new Money(DivRound.NarrowToInt64(result, "FlowHistory.Reading.result"));
        }
    }
}

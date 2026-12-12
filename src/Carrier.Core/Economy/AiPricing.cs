using System;
using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;

namespace Carrier.Core.Economy
{
    public sealed record AiPriceAdjusted(
        EntityId Company, int Market, int Segment, Money OldPrice, Money NewPrice, bool Clamped) : GameEvent;

    public static class AiPricing
    {
        /// <summary>1 期の動きの幅 `3%`（`31` §8.1 L1415）。難易度の `κ_ai` を掛ける。</summary>
        private const long ClampNum = 3, ClampDen = 100;

        /// <summary>
        /// `31` §4.3／§8.1.3 の presence 述語（`cov ≥ 0.05`。免許は問わない）。
        /// `SubscriberChoice.CoverageOnly` と同一の組み立て（クラス doc 参照）。
        /// </summary>
        private static readonly PresenceRule CoverageOnly =
            new PresenceRule(PresenceRule.PresenceCovThresholdBp, true, false);

        /// <summary>
        /// `T1_ApplyCommands` の末尾（`AiDividendReaction.Apply` の直後）から呼ぶ。
        /// 差別化ベルトランの最適反応（r2・タスク 20261116-c116bda7）: 外部選択肢つきロジット需要
        /// `s_j = e^{U_j}/(e^{u0}+Σe^{U})`・`∂U_j/∂p_j = −α_g/p_ref` の下で粗利 `(p(1−τ−a) − mc)·N·s_j` を最大にする値は
        /// `p* = mc/(1−τ−a) + p_ref / (α_g·(1 − s_j))`（s_j は市場の人口に対する自社の加入者の比）。
        /// 実証の目安: 仏の携帯のブランド単位の自己価格弾力性 −1.5〜−5.3・含意のマークアップ 33〜40%（Free Mobile 参入の推定）。
        /// 毎期 p* へ寄せる。1 期の動きは `±3%·κ_ai`（難易度で速さが違う）。値下げは費用の床で止まる（§8.1.1a）。
        /// </summary>
        public static void Apply(TickCtx x)
        {
            WorldState s = x.S;
            (long kNum, long kDen) = DifficultyParams.KappaAi(s.Difficulty);
            Money pRef = SubscriberChoice.ReferencePrice(s);
            if (pRef.Raw <= 0) return;

            for (int c = 1; c < Dim.Companies; c++)                  // AI のみ（j≠0。FR-201）
            {
                if (!s.CompaniesArr[c].Active) continue;
                if (!BusinessEconomy.TryVariableCostFloor(s, c, out Money mcGross)) continue;   // mc/(1−τ−a)
                bool hasFloor = BusinessEconomy.TryAiPriceFloor(s, c, out Money floor);
                var co = new EntityId(c + 1);

                for (int m = 0; m < Dim.Markets; m++)
                {
                    if (!Concentration.CoverageMeetsThreshold(s, c, m, in CoverageOnly)) continue;
                    for (int seg = 0; seg < Dim.Segments; seg++)
                    {
                        long nCap = s.N[WorldState.IdxMS(m, seg)];
                        if (nCap <= 0) continue;
                        int idx = WorldState.IdxCMS(c, m, seg);
                        long own = s.SubN[idx];
                        if (own >= nCap) own = nCap - 1;              // 1 − s を 0 にしない
                        // markup = p_ref·N / (α·(N − n))
                        Int128 den = (Int128)SubscriberChoice.AlphaOf(seg).Raw * (nCap - own);
                        if (den <= 0) continue;
                        long markup = DivRound.NarrowToInt64(DivRound.Div(
                            (Int128)pRef.Raw * nCap * Fx.OneRaw, den, Rounding.Nearest), "AiPricing.Markup");
                        Money target = mcGross + new Money(markup);

                        Money oldPrice = s.P[idx];
                        Money delta = target - oldPrice;
                        // |Δp| ≤ 3%·κ_ai·p（上限枠は切り捨て。`31` §2.1 規約 E-R1 #10 と同じ向き）
                        Money cap = Round.Floor(oldPrice, ClampNum * kNum, ClampDen * kDen);
                        bool clamped = false;
                        if (delta > cap) { delta = cap; clamped = true; }
                        else if (delta < -cap) { delta = -cap; clamped = true; }
                        if (delta.Raw == 0) continue;

                        Money newPrice = oldPrice + delta;
                        if (delta.Raw < 0)
                        {
                            // 可変費用と当期の固定の出費の床（硬い床・economy.md §8.1.1a）。すでに床より下の価格は据え置く。
                            newPrice = hasFloor ? Money.Max(newPrice, Money.Min(oldPrice, floor)) : oldPrice;
                            if (newPrice == oldPrice) continue;
                        }
                        s.P[idx] = newPrice;
                        x.Ev.Add(new AiPriceAdjusted(co, m, seg, oldPrice, newPrice, clamped));
                    }
                }
            }
        }
    }
}

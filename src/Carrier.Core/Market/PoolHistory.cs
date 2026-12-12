using System;
using Carrier.Core.Model;

namespace Carrier.Core.Market
{
    public static class PoolHistory
    {
        /// <summary>`K = 4`（`docs/core/stock-market.md` §11.3）。リング長と平均の期数は同一である。</summary>
        public const int K = Dim.PoolHistLen;

        /// <summary>書込位置 ＝ `tick mod K`（**導出**。head フィールドを持たない）。</summary>
        public static int SlotForTick(TickIndex t) => ((t.Value % K) + K) % K;

        /// <summary>
        /// **`T13` が 1 ティックに 1 回だけ呼ぶ追記**（本リングへの書き込みはここだけである）。
        ///
        /// **記録する値は `s.Pool`** —— `T13` の時点で `#48 pool` は `Pool_{t−1}`（前ティック末の残高）である。
        /// `T15` の集計より前だからであり、`docs/core/detailed-design/40-01-simcore-accounting.md` §2.1.1［拘束的］がそれを保証する。
        /// ∴ ティック `t` の追記後、リングは `{ Pool_{t−1}, Pool_{t−2}, Pool_{t−3}, Pool_{t−4} }` を保持する。
        ///
        /// **冪等ではない**（同一ティックに 2 回呼んでも同じスロットを上書きするだけで値は壊れないが、
        /// 「1 ティックに 1 回」は `PL-9` が検査する）。
        /// </summary>
        public static void Append(WorldState s)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            s.PoolHist[SlotForTick(s.Tick)] = s.Pool;
        }

        /// <summary>
        /// **`T13` の追記より<u>前</u>の読み口**（`T1` のコマンド処理・`T13` 前半）。
        /// `Pool^K_t = ⌊( Pool_{t−1} + Pool_{t−2} + Pool_{t−3} + Pool_{t−4} ) / K⌋`。
        /// 丸めは**切り捨て** —— `p*` は `Pool^K` の増加関数であり、
        /// 切り捨ては公開価格を低く ＝ **プレイヤー不利側**（`docs/core/stock-market.md` §4.7 #10 と同方向）。
        /// </summary>
        public static Money PoolK(WorldState s)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            Int128 acc = s.Pool.Raw;                       // Pool_{t−1}（#48 は T15 まで動かない）
            for (int back = 1; back < K; back++)
                acc += s.PoolHist[SlotForTick(new TickIndex(s.Tick.Value - back))].Raw;
            return Avg(acc);
        }

        /// <summary>
        /// **`T13` の追記より<u>後</u>の読み口**（`T18` の常設検査・セーブ後の再検査）。
        /// リングの 4 スロットの単純平均。<see cref="PoolK"/> と**同一の 4 値**を平均する。
        /// </summary>
        public static Money PoolKFromRing(WorldState s)
        {
            if (s is null) throw new ArgumentNullException(nameof(s));
            Int128 acc = Int128.Zero;
            for (int i = 0; i < K; i++) acc += s.PoolHist[i].Raw;
            return Avg(acc);
        }

        private static Money Avg(Int128 acc)
        {
            if (acc < Int128.Zero) return Money.Zero;       // 負の平均は定義域外（INV-E3 が別途保証する）
            return new Money(DivRound.NarrowToInt64(
                DivRound.Div(acc, (Int128)K, Rounding.Floor), "PoolHistory.Avg"));
        }

        /// <summary>
        /// **暖機期間**（`t < K`）の記録。
        /// キャンペーン開始直後はリングの一部が 0 であり、`Pool^K` は真の平均を**下回る**
        /// （`t = 0` では `Pool_{−1}` 相当の 1 スロットのみが埋まり `Pool^K ≈ Pool_0/4`）。
        /// **向きは保守側**である —— `p*` が小さくなり、IPO-2（`n_IPO·P_IPO ≤ ω_IPO·Pool^K`）と
        /// IPO-3a（`Pool^K > 0`）が**より厳しくなる**ため、`docs/core/stock-market.md` §11.3.1 が要求する
        /// `Pool^K ≥ 1.538·S·P_IPO` を満たすまで IPO が実行できない。
        /// **0 を `Pool_0` で埋める「暖機の下駄」は履かせない** —— それは設計書に無い数値の発明である。
        /// 事実として記録し、回付先は `docs/core/stock-market.md` §11.3.1（`Pool^K` の暖機規定の要否）。
        /// </summary>
        public static bool IsWarmingUp(WorldState s) => s.Tick.Value < K;
    }
}

using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class ElectionBlackout
    {
        /// <summary>ブラックアウト期間 B ＝ 3（C-CAL により強制。contracts/blackout-window §1.3）。</summary>
        public const int B = 3;

        /// <summary>h ＝ (B − 1) / 2 ＝ 1。</summary>
        public const int H = (B - 1) / 2;

        /// <summary>
        /// 事象④（選挙結果）の寄与を `set` に **OR 合成**する。
        /// **添字は phase（＝ 絶対ティック mod 20）である**（40-03 §8.4 `set[(e.tick + d) mod 20] |= true`）。
        /// **`set` を false 初期化しない**（初期化は器の責務。二重適用しない）。
        ///
        /// `now` から 20 ティックの地平にある選挙ティックだけを対象とする。
        /// **cycle 0 の phase 9（t = 9）は `IsElectionTick` が false を返すため自動的に除かれる。**
        /// </summary>
        public static void Contribute(bool[] set, TickIndex now, PoliticsParams p)
        {
            if (set is null) throw new ArgumentNullException(nameof(set));
            if (set.Length != Dim.BlackoutLen)
                throw new ArgumentException("Contribute: set の長さは 20（#74 blackout_set）");

            for (int d = 0; d < Dim.BlackoutLen; d++)
            {
                var t = new TickIndex(now.Value + d);
                if (!ElectionEngine.IsElectionTick(t, p)) continue;
                for (int k = -H; k <= H; k++)
                {
                    int phase = ((t.Value + k) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen;
                    set[phase] = true;
                }
            }
        }

        /// <summary>
        /// 検証用: 定常状態（t ≥ 20）における事象④の寄与位相。**{8, 9, 10} ∪ {18, 19, 0}**。
        /// FR-847（準備ウィンドウ [11, 18] と恒常的に重ならないこと）の検査に用いる
        /// —— 本集合は **phase 11〜17 と交わらない。**
        /// </summary>
        public static void SteadyStatePhases(bool[] set)
        {
            if (set is null) throw new ArgumentNullException(nameof(set));
            if (set.Length != Dim.BlackoutLen)
                throw new ArgumentException("SteadyStatePhases: set の長さは 20");
            int[] centers = { 9, 19 };
            for (int i = 0; i < centers.Length; i++)
                for (int k = -H; k <= H; k++)
                {
                    int phase = ((centers[i] + k) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen;
                    set[phase] = true;
                }
        }
    }
}

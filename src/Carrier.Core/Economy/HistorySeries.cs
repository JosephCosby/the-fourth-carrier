using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// 履歴系列 `SR-` の添字（#85 `hist`。`N_series = 123`）。
    /// **ID の一覧と順序の正本は `contracts/ui-readable-state` §1.10（旧 40-04 §6.2）である。**
    /// 数値添字そのものは正本に無く、**本実装が表の宣言順に 0 起点で割り当てた**ものである
    /// （→ 欠陥 D-7 として起票。添字の確定は正本側の責務）。
    ///
    /// 群 A 72＋4 ／ B 6＋1 ／ C 10 ／ E 6 ／ F 4 ／ G 17 ／ H 3 ＝ **123**。
    /// </summary>
    public static class Sr
    {
        public const int A1 = 0;      // ARPU[m,g]        18
        public const int A2 = 18;     // 解約率[m,g]      18
        public const int A3 = 36;     // 純増数[m,g]      18
        public const int A4 = 54;     // シェア[m,g]      18
        public const int A1n = 72, A2n = 73, A3n = 74, A4n = 75;   // 全国集計 4
        public const int B1 = 76;     // 品質指数 Q[m]     6
        public const int B1n = 82;    // 同・全国          1

        // 群 C（10 本）—— **M2 が書き込む主対象**
        public const int C1_Cash = 83;
        public const int C2_Rating = 84;
        public const int C3_Spread = 85;
        public const int C4_EquityRatio = 86;
        public const int C5_Icr = 87;
        /// <summary>営業費用（`WC_min` の基数）。科目集合の正本は 42 §7.7（P-02＋P-03＋P-04＋P-05＋P-18＋P-23）。</summary>
        public const int C6_OperatingExpense = 88;
        public const int C7_Revenue = 89;          // 営業収益（P-01）
        public const int C8_OperatingIncome = 90;  // 営業利益（P-08）
        public const int C9_OperatingCf = 91;      // 営業 CF
        public const int C10_InvestingCf = 92;     // 投資 CF

        public const int E1_Rf = 93, E2_Erp = 94, E3_Re = 95, E4_Rb = 96;
        public const int E5_C = 97, E6_Pi = 98;
        public const int F1 = 99;     // 世論 4
        public const int G1 = 103;    // 規制 4 手段の損益寄与
        public const int G2 = 107;    // レジーム 13 パラメータの損益寄与
        public const int H1 = 120;    // セグメント別 価格弾力性 3

        public const int Count = 123;

        /// <summary>
        /// `hist_head` の方式［**M2 の選択。41 §10 #6**］: **導出方式**（`hist_head = tick mod 20`）。
        /// #86 はフィールドとして保持するが、値は本式から書き込む（二重管理を作らない）。
        /// </summary>
        public static int HeadForTick(TickIndex t) => ((t.Value % Dim.RingLen) + Dim.RingLen) % Dim.RingLen;

        /// <summary>当ティック（t）の系列値を書く。T17 から呼ぶ。</summary>
        public static void Write(WorldState s, int series, long value)
            => s.Hist[series * Dim.RingLen + HeadForTick(s.Tick)] = value;

        /// <summary>
        /// `back` ティック前の値を読む（`back = 1` が前ティック）。
        /// **hist は会社次元を持たない**（`Ring&lt;Int64&gt;[N_series]`）ため、
        /// 読めるのはプレイヤー（#0）の系列だけである（→ 欠陥 D-8）。
        /// </summary>
        public static long Read(WorldState s, int series, int back)
        {
            if (back < 1 || back > Dim.RingLen)
                throw new ArgumentOutOfRangeException(nameof(back), back, "back は 1..20");
            int slot = (((s.Tick.Value - back) % Dim.RingLen) + Dim.RingLen) % Dim.RingLen;
            return s.Hist[series * Dim.RingLen + slot];
        }
    }
}

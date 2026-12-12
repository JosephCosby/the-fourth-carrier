using System;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    public static class EndingSeries
    {
        public const int A2n = 0;
        public const int A3n = 1;
        public const int A4n = 2;
        public const int B1n = 3;
        public const int C1_Cash = 4;
        public const int C2_Rating = 5;
        public const int C7_Revenue = 6;
        public const int C8_OperatingIncome = 7;

        /// <summary>世論（`Sr.F1`。`Dim.Opinion`＝4成分）の先頭スロット。占有範囲は `F1..F1+3`。</summary>
        public const int F1 = 8;

        /// <summary>系列数（raw scalar）＝ 12。`Dim.EndingSeriesCount` と数値を重複して持つ
        /// （物理層／意味層の分離。一致は `F2EndingSeriesTests` が凍結する）。</summary>
        public const int Count = 12;

        /// <summary>
        /// スロット `j`（0..11）が `#85 hist`（`Sr`）のどの添字を写すか。**凍結表そのもの**——
        /// 順序を変えたり要素を挿し替えたりすると、既存セーブの年次標本が別の意味になって
        /// 読まれる（値そのものは動かないが、UI が違うラベルの下に表示してしまう）。
        /// `Sr.F1` は `Dim.Opinion`（4）本の連番であるため `F1+0..F1+3` を明示的に4本並べる
        /// （`F1` を1本だけ書いて残りを暗黙のループで補うと、`Count` との対応が目視で追えない）。
        /// </summary>
        private static readonly int[] SourceSr =
        {
            Sr.A2n, Sr.A3n, Sr.A4n, Sr.B1n,
            Sr.C1_Cash, Sr.C2_Rating, Sr.C7_Revenue, Sr.C8_OperatingIncome,
            Sr.F1 + 0, Sr.F1 + 1, Sr.F1 + 2, Sr.F1 + 3,
        };

        /// <summary>
        /// **当年の標本を書く（`Tick.T17_HistoryRing` 末尾から呼ぶ。呼出側が `s.Tick.Value % 4 == 0`
        /// のゲートを掛ける**——`T7b_Strike`／`Delegation.cs` の年度境界規約と同じ位置づけであり、
        /// 「いつ呼ぶか」は `Tick.cs` 側の関心、「書いたら何が起きるか」が本メソッドの関心という
        /// 既存の分担に倣う）。
        ///
        /// ### 飽和（巻回しない）
        /// `s.EndingSamplesCount &gt;= Dim.EndingSampleLen` なら**何もせず戻る**——上限到達後は
        /// 書込停止であり、既存スロットを上書きしない（最古＝創業期を守る。裁定・確定）。
        ///
        /// ### 値の出所（`#85 hist` の当ティック分をそのまま写す）
        /// `T17` はこのメソッドの呼出前に `SourceSr` の全系列を `Sr.Write` 済みである
        /// （`Tick.cs` の該当行を参照）。同じ値を二重計算せず、`s.Hist` の当ティックスロット
        /// （`Sr.HeadForTick(s.Tick)`）から直接写す——`Sr.Read` は `back &gt;= 1`（前ティック以前）
        /// しか許さないため、当ティック分は `s.Hist` を直接参照する。
        /// </summary>
        public static void WriteAnnualSample(WorldState s)
        {
            if (s.EndingSamplesCount >= Dim.EndingSampleLen) return;   // 飽和: 書込停止（巻回しない）

            if (s.EndingSamplesCount == 0)
                s.EndingSamplesFirstTick = s.Tick.Value;

            int slot = s.EndingSamplesCount;
            int head = Sr.HeadForTick(s.Tick);
            for (int j = 0; j < Count; j++)
                s.EndingSamples[j * Dim.EndingSampleLen + slot] = s.Hist[SourceSr[j] * Dim.RingLen + head];
            s.EndingSamplesCount++;
        }

        private static int RecordedCount(WorldState s)
        {
            int count = s.EndingSamplesCount;
            int cap = Dim.EndingSampleLen;
            return count < cap ? count : cap;
        }

        public static bool HasSample(WorldState s, int slot)
            => slot >= 0 && slot < RecordedCount(s);

        public static int? YearOf(WorldState s, int slot)
        {
            if (!HasSample(s, slot)) return null;
            return s.EndingSamplesFirstTick / 4 + slot;
        }

        public static long? Read(WorldState s, int series, int slot)
        {
            if (series < 0 || series >= Count)
                throw new ArgumentOutOfRangeException(nameof(series), series, "series は 0.." + (Count - 1));
            if (!HasSample(s, slot)) return null;
            return s.EndingSamples[series * Dim.EndingSampleLen + slot];
        }
    }
}

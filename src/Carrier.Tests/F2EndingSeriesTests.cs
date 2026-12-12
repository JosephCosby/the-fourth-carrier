using System;
using System.IO;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    public sealed class F2EndingSeriesTests
    {
        // ═══════════════ 意味論の凍結（写像・Count・Dimとの一致）═══════════════

        /// <summary>系列→スロット写像そのものの凍結表。生の `Sr` 添字をキーにしない
        /// （`Sr` 自身の doc「添字は実装が勝手に割り当てたもの」）——`EndingSeries` の定数値
        /// （0..11）が本テストの主張であり、`Sr.*` の数値が何であるかは問わない。</summary>
        [Fact]
        public void FrozenMapping_SlotNumbers_AreExactly0To11()
        {
            Assert.Equal(0, EndingSeries.A2n);
            Assert.Equal(1, EndingSeries.A3n);
            Assert.Equal(2, EndingSeries.A4n);
            Assert.Equal(3, EndingSeries.B1n);
            Assert.Equal(4, EndingSeries.C1_Cash);
            Assert.Equal(5, EndingSeries.C2_Rating);
            Assert.Equal(6, EndingSeries.C7_Revenue);
            Assert.Equal(7, EndingSeries.C8_OperatingIncome);
            Assert.Equal(8, EndingSeries.F1);        // 世論4成分の先頭。占有範囲は F1..F1+3
            Assert.Equal(12, EndingSeries.Count);
        }

        /// <summary>物理層（`Dim.EndingSeriesCount`）と意味層（`EndingSeries.Count`）の一致を
        /// 凍結する（`Dim.Series`/`Sr.Count`と同じ既存規律のドリフト検査）。</summary>
        [Fact]
        public void Dim_EndingSeriesCount_AgreesWith_EndingSeriesCount()
        {
            Assert.Equal(Dim.EndingSeriesCount, EndingSeries.Count);
        }

        // ═══════════════ 書込の挙動（Hist からの写し・スロット位置）═══════════════

        /// <summary>`WriteAnnualSample`が`#85 hist`の当ティック分（12系列）をそのまま
        /// 次スロットへ写すこと。</summary>
        [Fact]
        public void WriteAnnualSample_CapturesCurrentTickHistValues_IntoNextSlot()
        {
            WorldState s = WorldState.CreateMinimal(1);
            s.Tick = new TickIndex(0);
            int head = Sr.HeadForTick(s.Tick);

            int[] sourceSr =
            {
                Sr.A2n, Sr.A3n, Sr.A4n, Sr.B1n,
                Sr.C1_Cash, Sr.C2_Rating, Sr.C7_Revenue, Sr.C8_OperatingIncome,
                Sr.F1 + 0, Sr.F1 + 1, Sr.F1 + 2, Sr.F1 + 3,
            };
            Assert.Equal(EndingSeries.Count, sourceSr.Length);   // 前提: 12系列を網羅している

            var known = new long[EndingSeries.Count];
            for (int j = 0; j < known.Length; j++)
            {
                known[j] = 1000 + j;
                s.Hist[sourceSr[j] * Dim.RingLen + head] = known[j];
            }

            EndingSeries.WriteAnnualSample(s);

            Assert.Equal(1, s.EndingSamplesCount);
            for (int j = 0; j < known.Length; j++)
                Assert.Equal(known[j], EndingSeries.Read(s, j, 0));
        }

        // ═══════════════ 位相（年度境界＝tick%4==0でだけ書く。T17経由）═══════════════

        [Fact]
        public void T17_SamplesOnlyOnYearBoundary_5TicksYield2Samples()
        {
            WorldState s = M2Fixture.Create(20260906);
            TickCtx x = M4PoolFixture.BareCtx(s);
            for (int t = 0; t <= 4; t++)
            {
                x.S.Tick = new TickIndex(t);
                Tick.T17_HistoryRing(x);
            }
            Assert.Equal(2, x.S.EndingSamplesCount);   // t=0, t=4 の2回のみ
        }

        /// <summary>t=0（創業直後）で創業年標本が自然に取れる（`NewGameWorld`側の追加書込は
        /// 不要という裁定の主張そのもの）。</summary>
        [Fact]
        public void T17_AtTickZero_WritesFoundingYearSample()
        {
            WorldState s = M2Fixture.Create(20260906);
            s.Tick = new TickIndex(0);
            TickCtx x = M4PoolFixture.BareCtx(s);

            Tick.T17_HistoryRing(x);

            Assert.True(EndingSeries.HasSample(x.S, 0));
            Assert.NotNull(EndingSeries.Read(x.S, EndingSeries.A4n, 0));
        }

        // ═══════════════ 飽和（巻回しない）═══════════════

        [Fact]
        public void WriteAnnualSample_SaturatesAtCap_DoesNotExceed()
        {
            WorldState s = WorldState.CreateMinimal(2);
            for (int i = 0; i < Dim.EndingSampleLen + 5; i++)
            {
                s.Tick = new TickIndex(i * 4);
                EndingSeries.WriteAnnualSample(s);
            }
            Assert.Equal(Dim.EndingSampleLen, s.EndingSamplesCount);   // 上限で頭打ち
        }

        /// <summary>飽和後も最古（創業年＝slot0）の標本は書き換わらない——巻回していれば
        /// ここが上書きされるはずである。</summary>
        [Fact]
        public void WriteAnnualSample_OnceSaturated_FoundingYearSlotIsUnchanged()
        {
            WorldState s = WorldState.CreateMinimal(3);
            s.Tick = new TickIndex(0);
            s.Hist[Sr.A4n * Dim.RingLen + Sr.HeadForTick(s.Tick)] = 999;
            EndingSeries.WriteAnnualSample(s);   // slot0 = 999（創業年）

            for (int i = 1; i < Dim.EndingSampleLen + 3; i++)
            {
                s.Tick = new TickIndex(i * 4);
                s.Hist[Sr.A4n * Dim.RingLen + Sr.HeadForTick(s.Tick)] = 111;
                EndingSeries.WriteAnnualSample(s);
            }

            Assert.Equal(999L, EndingSeries.Read(s, EndingSeries.A4n, 0));
        }

        // ═══════════════ ゼロ嘘（HasSample/Readが「未記録」を0と混同しない）═══════════════

        /// <summary>新規状態（記録0件）で`yearIndex=0`を読むと`null`（`0`ではない）。</summary>
        [Fact]
        public void Read_BeforeAnyWrite_ReturnsNull_NotZero()
        {
            WorldState s = WorldState.CreateMinimal(4);
            Assert.Equal(0, s.EndingSamplesCount);
            Assert.False(EndingSeries.HasSample(s, 0));
            Assert.Null(EndingSeries.Read(s, EndingSeries.C1_Cash, 0));
        }

        /// <summary>
        /// **陽**: `CreateMinimal`から`Tick=0`でT17を1回回すと、`Read`は`null`ではなく
        /// 実際の値を返す——「常にnullを返す実装」でも陰側だけなら緑になってしまうための対
        /// （`AssistFlagsTests`と同型の陰陽規律）。
        /// </summary>
        [Fact]
        public void FreshGame_AfterTickZero_ReadReturnsNonNull()
        {
            WorldState s = M2Fixture.Create(20260906);
            s.Tick = new TickIndex(0);
            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T17_HistoryRing(x);

            Assert.True(EndingSeries.HasSample(x.S, 0));
            for (int j = 0; j < EndingSeries.Count; j++)
                Assert.NotNull(EndingSeries.Read(x.S, j, 0));
        }

        // ═══════════════ Clone（配列の深い複製）═══════════════

        /// <summary>`Clone()`後、`EndingSamples`配列が元と参照共有していない
        /// （網羅的な反射検査は`CorePurityTests.CP1`が持つ。本テストは`#125`名指しの直接検査）。</summary>
        [Fact]
        public void Clone_EndingSamplesArray_IsIndependentCopy()
        {
            WorldState s = WorldState.CreateMinimal(5);
            s.Tick = new TickIndex(0);
            s.Hist[Sr.A4n * Dim.RingLen + Sr.HeadForTick(s.Tick)] = 42;
            EndingSeries.WriteAnnualSample(s);

            WorldState clone = s.Clone();
            Assert.NotSame(s.EndingSamples, clone.EndingSamples);

            clone.EndingSamples[EndingSeries.A4n * Dim.EndingSampleLen + 0] = 777;
            Assert.Equal(42L, s.EndingSamples[EndingSeries.A4n * Dim.EndingSampleLen + 0]);
        }

        // ═══════════════ 往復（SaveFile経由・許容型codecの陽性対照）═══════════════

        [Fact]
        public void RoundTrip_ViaSaveFile_PreservesSamplesAndCount()
        {
            WorldState s = M2Fixture.Create(20260906);
            s.Tick = new TickIndex(40);
            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T17_HistoryRing(x);

            byte[] file = SaveFile.Encode(x.S);
            SaveFile.DecodeResult r = SaveFile.Decode(file);
            Assert.True(r.ChecksumOk);
            Assert.NotNull(r.State);

            Assert.Equal(x.S.EndingSamplesCount, r.State!.EndingSamplesCount);
            Assert.Equal(40, x.S.EndingSamplesFirstTick);                             // 非自明の前提
            Assert.Equal(x.S.EndingSamplesFirstTick, r.State.EndingSamplesFirstTick);
            for (int j = 0; j < EndingSeries.Count; j++)
                Assert.Equal(EndingSeries.Read(x.S, j, 0), EndingSeries.Read(r.State, j, 0));
        }

        [Fact]
        public void ResumedSave_AtLateTick_FirstSampleTick_RecordsActualResumeYear_NotFoundingYear()
        {
            WorldState s = WorldState.CreateMinimal(8);
            Assert.Equal(0, s.EndingSamplesCount);   // 再開直後は無記録

            s.Tick = new TickIndex(9440);
            EndingSeries.WriteAnnualSample(s);

            Assert.Equal(1, s.EndingSamplesCount);
            Assert.Equal(9440, s.EndingSamplesFirstTick);
            Assert.Equal(9440 / 4, EndingSeries.YearOf(s, 0));   // 創業年(0)ではなく再開年(2360)
        }

        [Fact]
        public void ResumedSave_AtTick40_YearOfSlotZero_Is10()
        {
            WorldState s = WorldState.CreateMinimal(8);
            s.Tick = new TickIndex(40);   // 発注書の例示どおり: tick=40＝10年目からの再開

            EndingSeries.WriteAnnualSample(s);

            Assert.Equal(10, EndingSeries.YearOf(s, 0));
        }

        /// <summary>`YearOf`は新規ゲーム（`t=0`から記録開始）では`slot`とそのまま一致する
        /// （`FirstSampleTick == 0`のため）。</summary>
        [Fact]
        public void YearOf_FreshGame_MatchesSlotNumber()
        {
            WorldState s = WorldState.CreateMinimal(6);
            s.Tick = new TickIndex(0);
            EndingSeries.WriteAnnualSample(s);
            s.Tick = new TickIndex(4);
            EndingSeries.WriteAnnualSample(s);

            Assert.Equal(0, EndingSeries.YearOf(s, 0));
            Assert.Equal(1, EndingSeries.YearOf(s, 1));
        }

        /// <summary>未記録の`slot`は`YearOf`も`null`を返す（ゼロ嘘を作らない——空白期間を
        /// `0`年目のような架空の値にしない）。</summary>
        [Fact]
        public void YearOf_UnrecordedSlot_ReturnsNull()
        {
            WorldState s = WorldState.CreateMinimal(7);
            Assert.Null(EndingSeries.YearOf(s, 0));
        }

        // ═══════════════ 許容型 codec の陽性対照（`Serializer.ReadAnnualSamples`）═══════════════

        private static byte[] BuildRawAnnual(long[] values, int seriesCount, int firstTick, int count)
        {
            using var ms = new MemoryStream();
            using (var w = new BinaryWriter(ms))
            {
                w.Write(values.Length);
                w.Write(seriesCount);
                w.Write(firstTick);
                for (int i = 0; i < values.Length; i++) w.Write(values[i]);
                w.Write(count);
            }
            return ms.ToArray();
        }

        [Fact]
        public void ReadAnnualSamples_SameLength_IsVerbatimCopy()
        {
            var src = new long[] { 1, 2, 3, 4, 5, 6 };   // seriesCount=2, cap=3
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 40, count: 3);

            var target = new long[6];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out int count, out int firstTick);

            Assert.Equal(3, count);
            Assert.Equal(40, firstTick);
            Assert.Equal(src, target);
        }

        /// <summary>陽性対照②（グロー）: 上限を3→5へ拡張。系列ごとに先頭から線形コピーされ、
        /// 残りはゼロクリアされる（飽和方式は巻回しないため、`#121`のような並べ替えは起きない
        /// ——これが`#121`の`ReadLogRing`と再配置則が異なる理由そのもの）。</summary>
        [Fact]
        public void ReadAnnualSamples_Grow_3To5_KeepsPerSeriesLinearOrder_ZeroFillsRest()
        {
            // seriesCount=2, oldCap=3: series0=[10,20,30], series1=[40,50,60]。count=2（先頭2件のみ記録済み）。
            var src = new long[] { 10, 20, 30, 40, 50, 60 };
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 0, count: 2);

            var target = new long[2 * 5];   // newCap=5
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out int count, out _);

            Assert.Equal(2, count);
            Assert.Equal(new long[] { 10, 20, 0, 0, 0, 40, 50, 0, 0, 0 }, target);
        }

        /// <summary>陽性対照③（シュリンク）: 上限を4→2へ縮小。先頭から`min(count,newCap)`件だけ残る。</summary>
        [Fact]
        public void ReadAnnualSamples_Shrink_4To2_KeepsOldestPerSeries_ClampsCount()
        {
            // seriesCount=2, oldCap=4: series0=[10,20,30,40], series1=[50,60,70,80]。count=3。
            var src = new long[] { 10, 20, 30, 40, 50, 60, 70, 80 };
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 0, count: 3);

            var target = new long[2 * 2];   // newCap=2
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out int count, out _);

            Assert.Equal(2, count);   // min(count=3, oldCap=4, newCap=2) = 2
            Assert.Equal(new long[] { 10, 20, 50, 60 }, target);
        }

        [Fact]
        public void ReadAnnualSamples_SeriesCountMismatch_Throws()
        {
            var src = new long[12];   // fileSeriesCount=13で書くが、呼出側はDim.EndingSeriesCount=12を期待
            byte[] raw = BuildRawAnnual(src, seriesCount: 13, firstTick: 0, count: 0);

            var target = new long[12];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Serializer.ReadAnnualSamples(r, target, seriesCount: 12, out _, out _));
        }

        [Fact]
        public void ReadAnnualSamples_LenNotDivisibleBySeriesCount_Throws()
        {
            var src = new long[7];   // 7 % 2 != 0
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 0, count: 0);

            var target = new long[8];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out _, out _));
        }

        [Fact]
        public void ReadAnnualSamples_LenExceedsRemainingStreamLength_ThrowsBeforeAllocating()
        {
            using var header = new MemoryStream();
            using (var w = new BinaryWriter(header))
            {
                w.Write(200_000_000);   // len（seriesCount=2で割り切れ、非負）
                w.Write(2);             // fileSeriesCount
                w.Write(0);             // firstTick
                // 要素・末尾countは書かない——ストリームはここで尽きる。
            }
            byte[] raw = header.ToArray();

            var target = new long[8];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out _, out _));
        }

        [Fact]
        public void ReadAnnualSamples_VerbatimBranch_NegativeCount_ClampsToZero()
        {
            var src = new long[] { 1, 2, 3, 4, 5, 6 };   // seriesCount=2, cap=3（targetと同長 ＝ 逐語コピー経路）
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 0, count: -5);

            var target = new long[6];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out int count, out _);

            Assert.Equal(0, count);
        }

        [Fact]
        public void ReadAnnualSamples_ReshapeBranch_NegativeCount_ClampsToZero()
        {
            var src = new long[] { 10, 20, 30, 40, 50, 60 };   // seriesCount=2, oldCap=3
            byte[] raw = BuildRawAnnual(src, seriesCount: 2, firstTick: 0, count: -5);

            var target = new long[2 * 5];   // newCap=5 ≠ oldCap=3 ＝ 再配置経路
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out int count, out _);

            Assert.Equal(0, count);
        }
    }
}

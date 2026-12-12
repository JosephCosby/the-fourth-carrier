using System.IO;
using Carrier.Core.Model;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// KI-295: `ReadLogRing`／`ReadAnnualSamples` の上限検査が `remaining` が末尾固定長に
    /// 満たないとき（切詰ファイル）に素通りする穴の赤緑対。C# の整数除算はゼロ方向切り捨てのため
    /// `(remaining − 末尾長) / entryBytes` が負の分子でも 0 になり得る——是正前は
    /// `len == 0` の切詰ファイルがこの検査を通過し、後続の `ReadInt64`／`ReadInt32` が
    /// 素の `EndOfStreamException` を投げていた（意図した `InvalidDataException` ではない）。
    /// </summary>
    public class Ki295SerializerBoundTests
    {
        [Fact]
        public void ReadLogRing_TruncatedBeforeTrailingSeq_ThrowsInvalidData_NotEndOfStream()
        {
            using var header = new MemoryStream();
            using (var w = new BinaryWriter(header)) { w.Write(0); }   // len=0。末尾 seq（8B）を書かず切詰め。
            byte[] raw = header.ToArray();

            var target = new LogEntry[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(() => Serializer.ReadLogRing(r, target, out _));
        }

        [Fact]
        public void ReadAnnualSamples_TruncatedBeforeTrailingCount_ThrowsInvalidData_NotEndOfStream()
        {
            using var header = new MemoryStream();
            using (var w = new BinaryWriter(header))
            {
                w.Write(0);   // len=0
                w.Write(2);   // seriesCount（期待値と一致させ、系列数不一致では落とさない）
                w.Write(0);   // firstTick
                // 末尾 count（4B）を書かず切詰め。
            }
            byte[] raw = header.ToArray();

            var target = new long[4];
            using var ms = new MemoryStream(raw);
            using var r = new BinaryReader(ms);
            Assert.Throws<InvalidDataException>(
                () => Serializer.ReadAnnualSamples(r, target, seriesCount: 2, out _, out _));
        }
    }
}

using System;

namespace Carrier.Core.Rng
{
    /// <summary>
    /// 乱数ストリーム。14 本。contracts/rng-keys §1.4・34 §5.4。
    /// 列挙型として固定し、追加は設計変更として扱う。値は明示的に固定（並べ替え禁止）。
    /// AuctionAi は削除済み（AUC-33／AUC-35 が確率成分を持たないため。rng-keys §1.4）。
    /// </summary>
    public enum StreamId
    {
        WorldGen = 0,
        Generation = 1,
        Macro = 2,
        Demand = 3,
        Event = 4,
        Microstructure = 5,
        Election = 6,
        Regulator = 7,
        MergerReview = 8,
        Labor = 9,
        Lobby = 10,
        Expose = 11,
        AiBehavior = 12,
        Governance = 13,
    }

    /// <summary>
    /// カウンタ方式（stateless）RNG。contracts/rng-keys §1.1。
    /// u64 = H(masterSeed, streamId, key0, key1, key2, purposeId, drawIndex)。
    /// H は整数ハッシュ（SplitMix64 系のファイナライザ連鎖）。
    ///
    /// 可変の内部カウンタを持たない。永続化すべき乱数状態は master_seed と tick のみ。
    /// drawIndex は位置由来（ベクトル添字・棄却サンプリングの試行回数）であり、
    /// 大域カウンタ・可変フィールドから供給してはならない（§1.5。C9 が IL で検査する）。
    /// </summary>
    public static class Rng
    {
        private const ulong Golden = 0x9E3779B97F4A7C15UL;

        /// <summary>SplitMix64 のファイナライザ。</summary>
        private static ulong Finalize(ulong z)
        {
            z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
            z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
            return z ^ (z >> 31);
        }

        /// <summary>
        /// 唯一の乱数導出点。同じ鍵からは常に同じ値が出る（検査 1「同一鍵 → 同一列」）。
        /// </summary>
        public static ulong Draw(ulong masterSeed, StreamId stream,
                                 long key0, long key1, long key2, int purposeId, int drawIndex)
        {
            unchecked
            {
                ulong h = Finalize(masterSeed + Golden);
                h = Finalize(h ^ ((ulong)(long)stream + Golden));
                h = Finalize(h ^ ((ulong)key0 + Golden));
                h = Finalize(h ^ ((ulong)key1 + Golden));
                h = Finalize(h ^ ((ulong)key2 + Golden));
                h = Finalize(h ^ ((ulong)(long)purposeId + Golden));
                h = Finalize(h ^ ((ulong)(long)drawIndex + Golden));
                return h;
            }
        }

        /// <summary>
        /// [0, bound) の一様整数。bound > 0。剰余バイアスを避けるため棄却法を用い、
        /// 試行回数を drawIndex に載せる（位置由来。§1.5 の用途 2）。
        /// </summary>
        public static long DrawBelow(ulong masterSeed, StreamId stream,
                                     long key0, long key1, long key2, int purposeId, long bound)
        {
            if (bound <= 0) throw new ArgumentOutOfRangeException(nameof(bound));
            ulong ub = (ulong)bound;
            ulong limit = ulong.MaxValue - (ulong.MaxValue % ub) - 1;
            for (int attempt = 0; attempt < 64; attempt++)
            {
                ulong u = Draw(masterSeed, stream, key0, key1, key2, purposeId, attempt);
                if (u <= limit) return (long)(u % ub);
            }
            // 64 回連続で棄却される確率は無視できる。到達は実装欠陥の合図。
            throw new InvalidOperationException("Rng.DrawBelow: 棄却が 64 回連続した");
        }

        /// <summary>u64 を Q32.32 の [0,1) へ写す（上位 32 ビットを小数部に置く）。</summary>
        public static Model.Fx ToUnitFx(ulong u) => new Model.Fx((long)(u >> 32));
    }
}

using System;
using Carrier.Core.Market;
using Carrier.Core.Model;

namespace Carrier.Tests
{
    /// <summary>
    /// M4（価格形成・マーケットインパクト）の検査用の共通部品。
    /// **他担当のフィクスチャ（`M2Fixture`・`M3Fixture`・`M3AuctionFixture`）には触れない。**
    /// </summary>
    internal static class M4PriceFixture
    {
        /// <summary>`docs/core/balance-sheet.md` §2 の初期値。1 株 11,209 CU。</summary>
        public const long P0 = 11_209;
        /// <summary>`docs/core/balance-sheet.md` §2 の初期発行済株式数。</summary>
        public const long S0 = 20_000_000;
        /// <summary>上場直後の発行済株式数（`docs/46` B-1 の例）。</summary>
        public const long SListed = 31_000_000;

        public static Fx Lambda => PriceParams.Lambda;

        /// <summary>`num/den` を Q32.32 の raw で返す（十進 literal を置かないため）。</summary>
        public static long RatioRaw(long num, long den) => PriceMath.Ratio(num, den).Raw;

        /// <summary>`|a − b| ≤ tolRaw` を Fx の raw 単位で判定する。</summary>
        public static bool Near(Fx a, Fx b, long tolRaw)
        {
            long d = a.Raw - b.Raw;
            if (d < 0) d = -d;
            return d <= tolRaw;
        }

        /// <summary>`|a − num/den| ≤ tolRaw`。設計書の十進値との照合に用いる。</summary>
        public static bool NearRatio(Fx a, long num, long den, long tolRaw)
            => Near(a, PriceMath.Ratio(num, den), tolRaw);

        /// <summary>Q32.32 の 1e-6 に相当する raw（≒ 4295）。設計書の 6 桁表記との照合の既定許容。</summary>
        public const long Tol1e6 = 4_295;
        /// <summary>Q32.32 の 1e-9 に相当する raw（≒ 4.3）。実装内部の整合検査の許容。</summary>
        public const long Tol1e9 = 5;

        /// <summary>決定的な擬似乱数（テスト内の走査用。SplitMix64。`System.Random` を使わない）。</summary>
        public struct Det
        {
            private ulong _s;
            public Det(ulong seed) { _s = seed; }
            public ulong Next()
            {
                unchecked
                {
                    _s += 0x9E3779B97F4A7C15UL;
                    ulong z = _s;
                    z = (z ^ (z >> 30)) * 0xBF58476D1CE4E5B9UL;
                    z = (z ^ (z >> 27)) * 0x94D049BB133111EBUL;
                    return z ^ (z >> 31);
                }
            }
            /// <summary>`[0, n)` の一様整数（n &gt; 0）。</summary>
            public long NextBelow(long n) => n <= 1 ? 0 : (long)(Next() % (ulong)n);
            /// <summary>`[lo, hi]` の一様整数。</summary>
            public long NextRange(long lo, long hi) => lo + NextBelow(hi - lo + 1);
        }
    }
}

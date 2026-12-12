using System;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// C8 ゴールデンベクタ —— 規則 A-8:
    /// 「5 件すべてにゴールデンベクタを置く。境界値（表現域の直前・直後）・tie・負値・ゼロを含む
    ///  固定表で単体テストする。**A-3 の例外送出そのものも期待値として固定する**」。
    /// data/types-ids §2.5・40-01 §7.2.1。
    /// </summary>
    public class FxGoldenVectorTests
    {
        private const long One = Fx.OneRaw;   // 2^32

        // ── A-10: 演算子には丸めが発生しない ────────────────────────────
        [Fact]
        public void A10_Operators_NoRounding()
        {
            Assert.Equal(new Fx(3), new Fx(1) + new Fx(2));
            Assert.Equal(new Fx(-1), new Fx(1) - new Fx(2));
            Assert.Equal(new Fx(-5), -new Fx(5));
            Assert.True(new Fx(1) < new Fx(2));
            Assert.True(new Fx(-2) < new Fx(-1));
            Assert.True(Fx.One == new Fx(One));
            Assert.Equal(0, Fx.Zero.CompareTo(new Fx(0)));
        }

        // ── A-11: 加減算・単項マイナスの桁溢れは例外（飽和させない）────────
        [Fact]
        public void A11_Overflow_Throws_NotSaturate()
        {
            Assert.Throws<OverflowException>(() => Fx.MaxValue + new Fx(1));
            Assert.Throws<OverflowException>(() => Fx.MinValue - new Fx(1));
            Assert.Throws<OverflowException>(() => -Fx.MinValue);
        }

        // ── A-12: == を等値判定に用いてよい（正規形を持つ）──────────────
        [Fact]
        public void A12_EqualityIsExact()
        {
            Assert.True(new Fx(0) == new Fx(0));            // -0.0 は存在しない
            Assert.Equal(new Fx(42).GetHashCode(), ((long)42).GetHashCode());
            Assert.False(new Fx(1) == new Fx(2));
        }

        // ── A-6／A-7: 定義域外は例外 ───────────────────────────────────
        [Fact]
        public void A6_A7_DomainErrors_Throw()
        {
            Assert.Throws<OverflowException>(() => Fx.Abs(Fx.MinValue));        // A-6
            Assert.Throws<OverflowException>(() => Fx.FromInt(int.MaxValue + 1L)); // A-7
            Assert.Throws<OverflowException>(() => Fx.FromInt(-(long)int.MaxValue - 1));
            Assert.Equal(new Fx(8L * One), Fx.FromInt(8));                       // 定義域定数の主用途
            Assert.Equal(new Fx(int.MaxValue * One), Fx.FromInt(int.MaxValue));   // 境界の直前
        }

        // ── A-3: narrowing の表現域超過は例外。飽和させない ────────────────
        [Fact]
        public void A3_Narrowing_Overflow_Throws()
        {
            // Fx.Mul: 2^31 × 2^31 = 2^62 → Q32.32 では Raw = 2^62·2^32/2^32 …桁溢れ
            Assert.Throws<OverflowException>(() => Fx.Mul(Fx.MaxValue, Fx.MaxValue, Rounding.Nearest));
            Assert.Throws<OverflowException>(() => Fx.MulToMoney(new Money(long.MaxValue), Fx.MaxValue, Rounding.Floor));
            Assert.Throws<DivideByZeroException>(() => Fx.Div(Fx.One, Fx.Zero, Rounding.Nearest));
        }

        // ── 乗除のゴールデンベクタ（ゼロ・負値・境界）──────────────────
        [Theory]
        // a.Raw, b.Raw, Rounding, 期待 Raw
        [InlineData(One, One, Rounding.Nearest, One)]              // 1 × 1 = 1
        [InlineData(One, 0L, Rounding.Nearest, 0L)]                // 1 × 0 = 0
        [InlineData(-One, One, Rounding.Nearest, -One)]            // 負値
        [InlineData(One / 2, One / 2, Rounding.Nearest, One / 4)]  // 0.5 × 0.5 = 0.25
        [InlineData(-One / 2, One / 2, Rounding.Nearest, -One / 4)]
        [InlineData(3L, One, Rounding.Nearest, 3L)]                // 最小刻みの保存
        public void Mul_GoldenVectors(long a, long b, Rounding r, long expected)
            => Assert.Equal(expected, Fx.Mul(new Fx(a), new Fx(b), r).Raw);

        [Theory]
        [InlineData(One, One, Rounding.Nearest, One)]
        [InlineData(One, 2L * One, Rounding.Nearest, One / 2)]
        [InlineData(-One, 2L * One, Rounding.Nearest, -One / 2)]
        [InlineData(0L, One, Rounding.Nearest, 0L)]
        public void Div_GoldenVectors(long a, long b, Rounding r, long expected)
            => Assert.Equal(expected, Fx.Div(new Fx(a), new Fx(b), r).Raw);

        // ── tie（同値点）の固定表 —— half-to-even ────────────────────────
        // Money × Fx で小数部がちょうど 0.5 になる組合せを作り、全 Rounding 値の挙動を固定する。
        [Theory]
        // m,      f.Raw(=0.5),  Rounding,               期待値
        [InlineData(1L, One / 2, Rounding.Nearest, 0L)]        // 0.5 → 0（偶数側）
        [InlineData(3L, One / 2, Rounding.Nearest, 2L)]        // 1.5 → 2（偶数側）
        [InlineData(5L, One / 2, Rounding.Nearest, 2L)]        // 2.5 → 2（偶数側）
        [InlineData(7L, One / 2, Rounding.Nearest, 4L)]        // 3.5 → 4（偶数側）
        [InlineData(-1L, One / 2, Rounding.Nearest, 0L)]       // −0.5 → 0
        [InlineData(-3L, One / 2, Rounding.Nearest, -2L)]      // −1.5 → −2
        [InlineData(-5L, One / 2, Rounding.Nearest, -2L)]      // −2.5 → −2
        [InlineData(1L, One / 2, Rounding.Floor, 0L)]
        [InlineData(1L, One / 2, Rounding.Ceiling, 1L)]
        [InlineData(1L, One / 2, Rounding.ToZero, 0L)]
        [InlineData(1L, One / 2, Rounding.AwayFromZero, 1L)]
        [InlineData(-1L, One / 2, Rounding.Floor, -1L)]
        [InlineData(-1L, One / 2, Rounding.Ceiling, 0L)]
        [InlineData(-1L, One / 2, Rounding.ToZero, 0L)]
        [InlineData(-1L, One / 2, Rounding.AwayFromZero, -1L)]
        public void Tie_HalfToEven_GoldenVectors(long m, long fRaw, Rounding r, long expected)
            => Assert.Equal(expected, Fx.MulToMoney(new Money(m), new Fx(fRaw), r).Raw);

        /// <summary>
        /// half-to-even が累積バイアスを持たないこと（採用理由 2 の実証）。
        /// half-away-from-zero との対比で、tie の集合に対する合計が偏らない。
        /// </summary>
        [Fact]
        public void HalfToEven_HasNoCumulativeBias()
        {
            long even = 0, away = 0, exact2 = 0;
            for (long m = 1; m <= 99; m += 2)   // 奇数 ⇒ m/2 は必ず tie
            {
                even += Fx.MulToMoney(new Money(m), new Fx(One / 2), Rounding.Nearest).Raw;
                away += Fx.MulToMoney(new Money(m), new Fx(One / 2), Rounding.AwayFromZero).Raw;
                exact2 += m;                    // 真値の 2 倍
            }
            // 真値の合計 = exact2 / 2
            Assert.Equal(exact2 / 2, even);                  // half-to-even は偏らない
            Assert.True(away > exact2 / 2);                  // half-away は絶対値を系統的に増やす
        }

        // ── RatioGe: 閾値の可否判定は有理数の厳密比較 ──────────────────
        [Fact]
        public void RatioGe_ExactRationalComparison()
        {
            Assert.True(Fx.RatioGe(1, 3, 1, 3));                 // 等号
            Assert.True(Fx.RatioGe(2, 3, 1, 2));                 // 2/3 >= 1/2
            Assert.False(Fx.RatioGe(1, 3, 1, 2));                // 1/3 >= 1/2 は偽
            // 固定小数点なら丸め誤差で誤判定しうる境界
            Assert.True(Fx.RatioGe(25, 100, 1, 4));              // 25% >= 25%
            Assert.False(Fx.RatioGe(24_999_999, 100_000_000, 1, 4));
            Assert.Throws<DivideByZeroException>(() => Fx.RatioGe(1, 0, 1, 2));
        }

        // ── MulToMoney／MulMoney の使い分け（A-9）──────────────────────
        [Fact]
        public void A9_MulToMoney_And_MulMoney()
        {
            Money m = new Money(1_000_000);
            Fx half = new Fx(One / 2);
            Assert.Equal(500_000L, Fx.MulToMoney(m, half, Rounding.Floor).Raw);
            // MulMoney は表現域が著しく狭い（Q32.32 の整数部 ±2^31）
            Assert.Equal(new Fx(1_000_000L * (One / 2)).Raw, Fx.MulMoney(m, half, Rounding.Floor).Raw);
            Assert.Throws<OverflowException>(() => Fx.MulMoney(new Money(long.MaxValue / 2), Fx.One, Rounding.Floor));
        }
    }

    /// <summary>丸め 3 プリミティブと総和保存（E-R3）。contracts/rounding-determinism §1.7。</summary>
    public class RoundPrimitiveTests
    {
        [Fact]
        public void FloorAndCeil_Directions()
        {
            Assert.Equal(50L, Round.Floor(new Money(101), 50, 100).Raw);   // ⌊50.5⌋
            Assert.Equal(51L, Round.Ceil(new Money(101), 50, 100).Raw);    // ⌈50.5⌉
            Assert.Equal(-51L, Round.Floor(new Money(-101), 50, 100).Raw); // 負側で下へ
            Assert.Equal(-50L, Round.Ceil(new Money(-101), 50, 100).Raw);
        }

        /// <summary>E-R2: 最大剰余法 ＋ 配分先 ID 昇順。E-R3: 総和保存。</summary>
        [Fact]
        public void LargestRemainder_PreservesSum_AndBreaksTiesByIndex()
        {
            Span<Money> outAlloc = new Money[3];
            Round.LargestRemainder(new Money(10), new long[] { 1, 1, 1 }, outAlloc);
            Assert.Equal(10L, outAlloc[0].Raw + outAlloc[1].Raw + outAlloc[2].Raw);
            // 10 / 3 = 3 余り 1 → 剰余同着なので ID 昇順で先頭へ
            Assert.Equal(4L, outAlloc[0].Raw);
            Assert.Equal(3L, outAlloc[1].Raw);
            Assert.Equal(3L, outAlloc[2].Raw);
        }

        /// <summary>31 §2.1 #19: capex の 50/30/20% 分割。残余は最終期（t+2）。</summary>
        [Fact]
        public void TailResidue_Capex_503020()
        {
            Span<Money> outAlloc = new Money[3];
            Round.TailResidue(new Money(101), new long[] { 50, 30, 20 }, 100, outAlloc);
            Assert.Equal(50L, outAlloc[0].Raw);     // ⌊0.5 × 101⌋ = 50
            Assert.Equal(30L, outAlloc[1].Raw);     // ⌊0.3 × 101⌋ = 30
            Assert.Equal(21L, outAlloc[2].Raw);     // 残余 = 101 − 50 − 30
            Assert.Equal(101L, outAlloc[0].Raw + outAlloc[1].Raw + outAlloc[2].Raw);
        }

        /// <summary>E-R3 の事後表明が実際に働くこと（総和保存の破れを検出する）。</summary>
        [Fact]
        public void SumPreservation_HoldsAcrossManyInputs()
        {
            for (long total = -50; total <= 50; total++)
            {
                Span<Money> a = new Money[4];
                Round.LargestRemainder(new Money(total < 0 ? -total : total), new long[] { 3, 1, 4, 1 }, a);
                long sum = 0; for (int i = 0; i < 4; i++) sum += a[i].Raw;
                Assert.Equal(total < 0 ? -total : total, sum);
            }
        }
    }
}

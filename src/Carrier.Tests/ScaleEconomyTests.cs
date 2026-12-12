using System;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>31 §4.6: 単位運用コスト ＝ c_base·(n/n_ref)^{−η}、η=0.1143、下限 0.55·c_base。</summary>
    public class ScaleEconomyTests
    {
        private static readonly double Two48 = Math.Pow(2, 48);

        [Fact]
        public void Factor_AtNRef_IsExactlyOne()
            => Assert.Equal((Int128)1 << 48, BusinessEconomy.ScaleFactor48(BusinessEconomy.NRef));

        [Theory]
        [InlineData(500_000L)]
        [InlineData(1_000_000L)]
        [InlineData(4_000_000L)]
        [InlineData(4_920_000L)]
        [InlineData(20_000_000L)]
        public void Factor_MatchesPowerLaw(long n)
        {
            double expected = Math.Pow((double)n / BusinessEconomy.NRef, -0.1143);
            double actual = (double)BusinessEconomy.ScaleFactor48(n) / Two48;
            Assert.InRange(Math.Abs(actual - expected), 0, 1e-9);
        }

        [Fact]
        public void Factor_DoublingSubscribers_CutsAbout7p6Percent()
        {
            double r = (double)BusinessEconomy.ScaleFactor48(4_000_000) / (double)BusinessEconomy.ScaleFactor48(2_000_000);
            Assert.InRange(r, 0.9238 - 1e-4, 0.9238 + 1e-4);
        }

        [Fact]
        public void Factor_IsMonotonicallyDecreasing_AndNeverBelowFloor()
        {
            Int128 prev = Int128.MaxValue;
            Int128 floor = ((Int128)1 << 48) * 55 / 100;
            foreach (long n in new long[] { 1, 10, 1_000, 100_000, 2_000_000, 8_000_000, 20_000_000, 100_000_000 })
            {
                Int128 f = BusinessEconomy.ScaleFactor48(n);
                Assert.True(f < prev, $"n={n}");
                Assert.True(f >= floor, $"n={n}");
                prev = f;
            }
        }

        [Fact]
        public void UnitOperatingCostTotal_IsCeilOfCBaseTimesFactorTimesN()
        {
            WorldState s = M2Fixture.Create(20260904);
            long n = BusinessEconomy.SubscriberTotal(s, 0);
            Assert.True(n > 0, "前提: fixture に加入者がいる");
            double exact = (double)BusinessEconomy.CBase * n * ((double)BusinessEconomy.ScaleFactor48(n) / Two48);
            long got = BusinessEconomy.UnitOperatingCostTotal(s, 0).Raw;
            Assert.InRange(got - exact, 0, 1.5);
        }

        [Fact]
        public void UnitOperatingCostTotal_NoSubscribers_IsZero()
        {
            WorldState s = M2Fixture.Create(20260904);
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = 0;
            Assert.Equal(Money.Zero, BusinessEconomy.UnitOperatingCostTotal(s, 0));
        }
    }
}

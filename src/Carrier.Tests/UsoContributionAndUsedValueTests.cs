using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// REG-9 の USO 拠出率（政権×難易度。balance-sheet 行 84・game-design §9.1）と、
    /// 中古設備価格 `V_used = C_new·φ_gen·φ_age·φ_util`（economy §5.3）の検査。
    /// </summary>
    public class UsoContributionAndUsedValueTests
    {
        [Theory]
        [InlineData(Regime.LIB, Difficulty.Standard, 0)]
        [InlineData(Regime.SOC, Difficulty.Standard, 12_000)]
        [InlineData(Regime.IND, Difficulty.Standard, 6_000)]
        [InlineData(Regime.SOC, Difficulty.Challenge, 15_000)]
        [InlineData(Regime.IND, Difficulty.Challenge, 7_500)]
        [InlineData(Regime.SOC, Difficulty.Harsh, 18_600)]
        [InlineData(Regime.IND, Difficulty.Harsh, 9_300)]
        [InlineData(Regime.LIB, Difficulty.Harsh, 0)]
        public void UsoContribution_FollowsRegimeAndDifficulty(Regime regime, Difficulty d, long expected)
        {
            WorldState s = M3Fixture.New();
            s.Regime = regime;
            s.Difficulty = d;
            Assert.Equal(expected, BusinessEconomy.UsoContribution(s, new Money(1_000_000)).Raw);
        }

        [Fact]
        public void BidCapacityOpex_And_PriceFloor_UseTheSameRegimeRate()
        {
            WorldState s = M3Fixture.New();
            M3Fixture.SetSubs(s, 0, 0, 1_000);
            M3Fixture.SetPrice(s, 0, 0, 1_000);

            s.Regime = Regime.LIB; Money lib = AuctionBidding.CashOpexPerTick(s, 0);
            s.Regime = Regime.IND; Money ind = AuctionBidding.CashOpexPerTick(s, 0);
            s.Regime = Regime.SOC; Money soc = AuctionBidding.CashOpexPerTick(s, 0);
            Assert.Equal(6_000, (ind - lib).Raw);       // 売上高 1,000,000 × 0.6%
            Assert.Equal(12_000, (soc - lib).Raw);      // 売上高 1,000,000 × 1.2%

            s.Regime = Regime.LIB; Assert.True(BusinessEconomy.TryVariableCostFloor(s, 0, out Money fLib));
            s.Regime = Regime.SOC; Assert.True(BusinessEconomy.TryVariableCostFloor(s, 0, out Money fSoc));
            Assert.True(fSoc > fLib);
        }

        private static WorldState WithCell(out int c, out int m, out int gen, long book = 1_000_000)
        {
            WorldState s = M3Fixture.New();
            for (int g = 0; g < Dim.Gens; g++) s.GenPerf[g] = Fx.One;
            s.CurrentGen = 0;
            c = 0; m = 0; gen = 0;
            M3Fixture.SetEquip(s, c, m, gen, book, book);
            return s;
        }

        [Fact]
        public void PhiAge_HalvesEveryAHalf_AndFloorsAtTenPercent()
        {
            Assert.Equal(Fx.One.Raw, BusinessEconomy.PhiAge(Fx.Zero).Raw);
            Assert.InRange(System.Math.Abs(BusinessEconomy.PhiAge(Fx.FromInt(24)).Raw - Fx.OneRaw / 2), 0, 4);
            Assert.InRange(System.Math.Abs(BusinessEconomy.PhiAge(Fx.FromInt(48)).Raw - Fx.OneRaw / 4), 0, 4);
            long tenth = Carrier.Core.Market.PriceMath.Ratio(10, 100).Raw;
            Assert.Equal(tenth, BusinessEconomy.PhiAge(Fx.FromInt(80)).Raw);     // 2^-3.33 < 0.10
            Assert.Equal(tenth, BusinessEconomy.PhiAge(Fx.FromInt(10_000)).Raw);
        }

        [Fact]
        public void UsedValue_FallsWithAge_AndWithLowUtilization()
        {
            WorldState s = WithCell(out int c, out int m, out int gen);
            Money book = new Money(1_000_000);
            long cap = QualityIndex.Capacity(s, c, m);
            Assert.True(cap > 1);

            // 稼働率 1・新品 ＝ φ_gen だけ（旧式と一致）
            M3Fixture.SetSubs(s, c, m, cap);
            Money fresh = BusinessEconomy.UsedEquipmentValue(s, c, m, gen, book);
            Assert.Equal(book.Raw, fresh.Raw);
            Assert.Equal(BusinessEconomy.UsedEquipmentValue(s, book, gen).Raw, fresh.Raw);

            // 古さ: 24 ティックで約半分
            s.EquipAge[WorldState.IdxCMG(c, m, gen)] = Fx.FromInt(24);
            Money aged = BusinessEconomy.UsedEquipmentValue(s, c, m, gen, book);
            Assert.InRange(aged.Raw, 499_990, 500_000);
            s.EquipAge[WorldState.IdxCMG(c, m, gen)] = Fx.FromInt(200);
            Assert.Equal(100_000, BusinessEconomy.UsedEquipmentValue(s, c, m, gen, book).Raw);   // 下限 0.10

            // 稼働率: 0 で 0.85、0.5 で 0.925
            s.EquipAge[WorldState.IdxCMG(c, m, gen)] = Fx.Zero;
            M3Fixture.SetSubs(s, c, m, 0);
            Assert.Equal(850_000, BusinessEconomy.UsedEquipmentValue(s, c, m, gen, book).Raw);
            M3Fixture.SetSubs(s, c, m, cap / 2);
            Money half = BusinessEconomy.UsedEquipmentValue(s, c, m, gen, book);
            Assert.InRange(half.Raw, 924_990, 925_000);
            Assert.True(half < fresh);
        }

        [Fact]
        public void UsedValue_CombinesGenAgeAndUtilization_WithSingleFloor()
        {
            WorldState s = WithCell(out int c, out int m, out int gen);
            s.CurrentGen = 1;                                     // k = 1 → φ_gen = 0.55
            s.EquipAge[WorldState.IdxCMG(c, m, gen)] = Fx.FromInt(24);
            M3Fixture.SetSubs(s, c, m, 0);                        // φ_util = 0.85
            // 1,000,000 × 0.55 × 0.5 × 0.85 = 233,750
            Assert.InRange(BusinessEconomy.UsedEquipmentValue(s, c, m, gen, new Money(1_000_000)).Raw, 233_740, 233_750);
        }
    }
}

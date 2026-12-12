using System;
using Carrier.Core.Ai;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// AI の私的価値 V_i ＝ G_i × A_i − K_buildout（auction.md §2.7.3・PL 裁定 answer-k2 の P1）。
    /// A_i ＝ Σ_{k=1..T_lic} (1 + WACC_i/4)^{−k}。公的な δ（0.08）・T_eff を掛けていた頃は V_i が K の 3〜5 割で、AI が一度も入札しなかった
    /// </summary>
    public sealed class AiBidPrivateValueTests
    {
        private static double Fx(long raw) => raw / (double)Carrier.Core.Model.Fx.OneRaw;

        [Fact]
        public void AnnuityFactor_ZeroRate_IsTheTickCount()
            => Assert.Equal(40.0, Fx(AiBidPolicy.AnnuityFactorRaw(0, 40)), 6);

        [Theory]
        [InlineData(400L)]
        [InlineData(800L)]
        public void AnnuityFactor_MatchesClosedForm(long waccBps)
        {
            double q = waccBps / 40_000.0;
            double closed = (1 - Math.Pow(1 + q, -40)) / q;
            Assert.Equal(closed, Fx(AiBidPolicy.AnnuityFactorRaw(waccBps, 40)), 4);
        }

        [Fact]
        public void Wacc_LiesBetweenAfterTaxDebtCostAndCostOfEquity()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            MacroRates m = MacroRates.Compute(s);
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long w = AiBidPolicy.WaccBps(s, c);
                long rbAfterTax = m.BorrowRateBps(s, c) * (EconParams.TCorpDen - EconParams.CorporateTaxNum(s.Regime)) / EconParams.TCorpDen;
                Assert.InRange(w, Math.Min(rbAfterTax, m.ReBps), Math.Max(rbAfterTax, m.ReBps));
            }
        }

        // 既知の資本構成で期待値どおり（自己資本 E・負債 D・税引後の負債コスト）。無借金は r_e、自己資本 ≤ 0 は負債だけ、両方 0 は r_e
        [Theory]
        [InlineData(300_000_000_000L, 100_000_000_000L)]
        [InlineData(100_000_000_000L, 300_000_000_000L)]
        [InlineData(200_000_000_000L, 0L)]
        [InlineData(-50_000_000_000L, 200_000_000_000L)]
        [InlineData(0L, 0L)]
        public void Wacc_MatchesTheBookWeightedFormula(long equity, long debt)
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            const int c = 1;
            s.Accounts[WorldState.IdxCA(c, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.E01_PaidInCapital))] = new Money(-equity);
            s.Accounts[WorldState.IdxCA(c, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.E02_RetainedEarnings))] = Money.Zero;
            s.Accounts[WorldState.IdxCA(c, Carrier.Core.Ledger.AccountInfo.Index(Carrier.Core.Ledger.Account.E03_TreasuryStockPendingDisposal))] = Money.Zero;
            s.Debt[c] = new Money(debt);
            MacroRates m = MacroRates.Compute(s);
            long rb = m.BorrowRateBps(s, c) * (EconParams.TCorpDen - EconParams.CorporateTaxNum(s.Regime)) / EconParams.TCorpDen;
            long e = Math.Max(0, equity), d = Math.Max(0, debt);
            long expected = e + d == 0 ? m.ReBps : (long)Math.Round((e * (double)m.ReBps + d * (double)rb) / (e + d), MidpointRounding.ToEven);
            Assert.Equal(expected, AiBidPolicy.WaccBps(s, c));
        }

        // 新しい世代のロットでは、採算のある AI の私的価値が建設費を引いても正（入札の候補になる）
        [Fact]
        public void PrivateValue_IsPositive_ForAGenerationTheAiDoesNotHold()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            int positive = 0;
            for (int c = 1; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                // 世代 0 は NewGameWorld.AddLicense の始まりの免許で AI が保有済み。同世代の私的価値は DEC-076 で 0 のため gen = 1 から始める
                for (int gen = 1; gen < Dim.Gens; gen++)
                {
                    if (AuctionBidding.HoldsGeneration(s, c, gen)) continue;
                    var lot = new Lot { Band = 2, Gen = gen, PoolKind = PoolKind.Normal, Tier = 1, KBuildout = new Money(65_762_831_556L) };
                    if (AiBidPolicy.PrivateValue(s, AuctionParams.Default, c, in lot).Raw > 0) positive++;
                }
            }
            Assert.True(positive > 0, "新しい世代のロットで私的価値が正の AI が 1 社も無い");
        }

        // 会社の加入者の合計を全セルに等分し、料金を全セルで同じにする
        private static void SetSubsAndPrice(WorldState s, int c, long total, Money price)
        {
            long cells = Dim.Markets * Dim.Segments;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int i = WorldState.IdxCMS(c, m, g);
                    s.SubN[i] = total / cells;
                    s.P[i] = price;
                }
        }

        // §2.7.3 の MC_i,m は会社別（k13）。規模の小さい社（n < n_ref）は係数を 1 で頭打ちにして今の値から下げず、大きい社は会社別の原価で粗利が増える
        [Fact]
        public void UnitGrossMarginForValuation_NeverBelowTheOldValue_AndRisesWithScale()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            int c = 1;
            Money price = BusinessEconomy.IndexedCBase(s) + new Money(BusinessEconomy.IndexedCBase(s).Raw / 4);
            foreach (long total in new long[] { 0, 20_000, 1_000_000, BusinessEconomy.NRef })
            {
                SetSubsAndPrice(s, c, total, price);
                Assert.Equal(AiBidPolicy.UnitGrossMargin(s, c, 0), AiBidPolicy.UnitGrossMarginForValuation(s, c, 0));   // n ≤ n_ref は係数なし（今と同じ）
            }
            SetSubsAndPrice(s, c, 40_000_000, price);
            Money old = AiBidPolicy.UnitGrossMargin(s, c, 0), now = AiBidPolicy.UnitGrossMarginForValuation(s, c, 0);
            Assert.True(now > old, "4,000 万人の社は規模の係数で原価が下がり、粗利が増える");
            Assert.Equal(BusinessEconomy.IndexedCBase(s) - AiBidPolicy.UnitOperatingCost(s, c), now - old);
            Assert.True(AiBidPolicy.UnitOperatingCost(s, c).Raw >= BusinessEconomy.IndexedCBase(s).Raw * 55 / 100, "下限 c_floor");
        }

        // 料金 ＝ c_base×物価で高いシェアの自社でも、会社別の原価では粗利が正で V̂ が 0 にならない（今は粗利 0 で机に出なかった）
        [Fact]
        public void PrivateValue_IsLargerForALargerCompanyAtTheSamePriceAndCoverage()
        {
            WorldState s = EstablishedStart.CreateFromSeed(1);
            int c = 1;
            int gen = -1;
            for (int g = 1; g < Dim.Gens; g++) if (!AuctionBidding.HoldsGeneration(s, c, g)) { gen = g; break; }
            Assert.True(gen >= 0, "前提: 持たない世代がある");
            var lot = new Lot { Band = 2, Gen = gen, PoolKind = PoolKind.Normal, Tier = 1, KBuildout = Money.Zero };
            Money price = BusinessEconomy.IndexedCBase(s);
            SetSubsAndPrice(s, c, 20_000, price);
            Money small = AiBidPolicy.PrivateValue(s, AuctionParams.Default, c, in lot);
            SetSubsAndPrice(s, c, 40_000_000, price);
            Money large = AiBidPolicy.PrivateValue(s, AuctionParams.Default, c, in lot);
            Assert.Equal(0, AiBidPolicy.UnitGrossMargin(s, c, 0).Raw);
            Assert.True(large.Raw > 0, "大きい社は粗利が正なので V̂ > 0");
            Assert.True(large > small);
        }
    }
}

using System;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>
    /// **`docs/core/stock-market.md` が本文に印刷した数値を、実装が独立に再現するかの照合。**
    ///
    /// これは単なる単体テストではない —— **設計書の数値は「証明の余裕（margin）」そのもの**であり
    /// （`32` §0「各機構には ①式 ②不等式 ③パラメータ ④余裕 を必ず付す」）、
    /// 実装がそれを再現できないなら、**余裕の計算が間違っているか実装が間違っているかのどちらか**である。
    /// どちらであっても裏技耐性の根拠が崩れるため、全部を照合する。
    /// </summary>
    public class M4PriceMathTests
    {
        // ── 初等関数の健全性 ───────────────────────────────────────────────────

        [Fact]
        public void Exp_Zero_IsExactlyOne()
            => Assert.Equal(Fx.One.Raw, PriceMath.Exp(Fx.Zero).Raw);

        [Fact]
        public void Exp_One_MatchesE()
        {
            // e = 2.718281828459045…。1e-9 まで一致すること。
            Assert.True(M4PriceFixture.NearRatio(PriceMath.Exp(Fx.One), 2_718_281_828, 1_000_000_000, 20),
                $"exp(1) = {PriceMath.Exp(Fx.One).Raw}");
        }

        [Fact]
        public void Exp_And_Ln_RoundTrip_OverFullDomain()
        {
            // |x| ≤ 8 を 4001 点で走査し ln(exp(x)) = x を確認する。
            // **許容が 2 段になる理由**: `exp(−8) = 3.35e-4` は Fx の分解能 2^-32 に対し相対 7e-7 しかなく、
            // 往復誤差の下限は**表現の分解能そのもの**である（実装の誤差ではない）。
            // 本ドメインの実用域 |x| ≤ 1（`λA/S ≤ 0.0875`・`δ_max·H ≤ 1`）では厳しく検査する。
            long worstNarrow = 0, worstFull = 0;
            for (int i = -2000; i <= 2000; i++)
            {
                Fx x = PriceMath.Ratio(i, 250);            // −8.000 … +8.000
                Fx back = PriceMath.Ln(PriceMath.Exp(x));
                long d = back.Raw - x.Raw; if (d < 0) d = -d;
                if (d > worstFull) worstFull = d;
                if (i >= -250 && i <= 250 && d > worstNarrow) worstNarrow = d;
            }
            Assert.True(worstNarrow <= 40, $"|x| ≤ 1 での ln(exp(x)) 最大誤差 {worstNarrow} raw");
            Assert.True(worstFull <= 3_000, $"|x| ≤ 8 での ln(exp(x)) 最大誤差 {worstFull} raw");
        }

        [Fact]
        public void ExpM1OverX_At_Zero_IsOne()
            => Assert.Equal(Fx.One.Raw, PriceMath.ExpM1OverX(Fx.Zero).Raw);

        [Fact]
        public void ExpM1OverX_Agrees_With_Exp_Definition()
        {
            // g(x)·x + 1 = e^x を |x| ∈ [0.001, 8] で確認（定義との整合）。
            long worst = 0;
            for (int i = -800; i <= 800; i++)
            {
                if (i == 0) continue;
                Fx x = PriceMath.Ratio(i, 100);
                Fx lhs = Fx.Mul(PriceMath.ExpM1OverX(x), x, Rounding.Nearest) + Fx.One;
                Fx rhs = PriceMath.Exp(x);
                long d = lhs.Raw - rhs.Raw; if (d < 0) d = -d;
                if (d > worst) worst = d;
            }
            Assert.True(worst <= 2_000, $"g(x)·x + 1 と e^x の最大乖離 {worst} raw");
        }

        [Fact]
        public void Ln2_IsDerived_NotHardcoded_AndMatchesPolitics()
        {
            // 政治ドメインが持つ Ln2Raw（literal）と、本ドメインが級数から導いた値が一致すること。
            // **同じ定数を 2 通りに得て突き合わせる** —— 片方が壊れたら検出できる。
            Assert.Equal(Carrier.Core.Politics.PoliticsNumerics.Ln2Raw, PriceMath.Ln2Raw);
        }

        // ── `32` §4.5 膨張係数 ────────────────────────────────────────────────

        [Fact]
        public void InflationFactor_Reproduces_1_045054()
        {
            // §4.5: x = λθ_max = 0.0875 で (e^x − 1)/x = 1.045054（m-1 で 1.0446 から訂正）
            Fx f = PriceParams.InflationFactor;
            Assert.True(M4PriceFixture.NearRatio(f, 1_045_054, 1_000_000, M4PriceFixture.Tol1e6),
                $"膨張係数 = {f.Raw} raw（期待 1.045054）");
        }

        // ── `32` §6.3 定理 1 と K6 の表 ───────────────────────────────────────

        // ── `32` §3.2 / §13.3 κ・PBR の表 ────────────────────────────────────

        [Theory]
        // (r_e bps, ROIC bps, ĝ^val bps, κ×1e4)
        [InlineData(900, 800, 300, 9_590)]
        [InlineData(900, 1500, 300, 12_597)]
        [InlineData(500, 800, 300, 11_432)]
        [InlineData(500, 1500, 300, 14_756)]
        public void Kappa_Table_Reproduced(long reBps, long roicBps, long gBps, long kappaE4)
        {
            Fx k = PriceFormation.Kappa(roicBps, reBps, gBps);
            Assert.True(M4PriceFixture.NearRatio(k, kappaE4, 10_000, 500_000),
                $"κ(r_e={reBps},ROIC={roicBps},ĝ={gBps}) = {k.Raw} raw、期待 {kappaE4}e-4");
        }

        [Fact]
        public void Pbr_WorstCorner_Is_2_9023_And_Under_Declared_Cap()
        {
            Fx k = PriceFormation.Kappa(1500, 500, 300);
            Fx pbr = PriceFormation.Pbr(k, Fx.FromInt(PriceParams.IcOverEMaxNum));
            Assert.True(M4PriceFixture.NearRatio(pbr, 29_023, 10_000, 2_000_000),
                $"最悪 corner の PBR = {pbr.Raw} raw（期待 2.9023）");
            Assert.True(pbr < PriceParams.PbrMax, "宣言上界 3.60 の内側であること（V-V1 の前提）");
        }

        [Fact]
        public void Kappa_Is_Monotone_In_Growth_And_Cap_Binds()
        {
            Fx k3 = PriceFormation.Kappa(1500, 500, 300);      // ĝ^val = +3%（上限）
            Fx k8 = PriceFormation.Kappa(1500, 500, 800);      // ĝ = +8%（生の上限）
            Assert.True(k8 > k3, "成長が高いほど κ は大きい");
            Assert.True(M4PriceFixture.NearRatio(k8, 15_376, 10_000, 500_000), $"κ(ĝ=8%) = {k8.Raw} raw");
            Fx pbr3 = PriceFormation.Pbr(k3, Fx.FromInt(PriceParams.IcOverEMaxNum));
            Fx pbr8 = PriceFormation.Pbr(k8, Fx.FromInt(PriceParams.IcOverEMaxNum));
            Assert.True(M4PriceFixture.NearRatio(pbr8, 31_504, 10_000, 2_000_000),
                $"IC/E = 4.00 での PBR(ĝ=8%) = {pbr8.Raw} raw（厳密 3.1504）");
            Assert.True(pbr8 > pbr3, $"ĝ^val の上限が隅の PBR を下げること（PBR(8%)={pbr8.Raw} raw）");
            // ∴ GValBps が +3% で確実に切ること
            Assert.Equal(300, PriceFormation.GValBps(800));
            Assert.Equal(-500, PriceFormation.GValBps(-900));
        }

        // ── `32` §13 RA-1 の閉形式（設計書の数値の再現）─────────────────────

        [Fact]
        public void Ra1_Variant1_ClosedForm_Is_0_1764_Percent_Per_Year()
        {
            // §13.1: g_max×(E_max − c_rt) = 0.07×(0.150 − 0.024) = 0.882%（時価総額比）
            //         年率 = 0.882% × 4/20 = 0.1764%
            Fx gMax = PriceMath.Ratio(PriceParams.GMaxNum, PriceParams.GMaxDen);
            Fx eMax = PriceMath.Ratio(PriceParams.EMaxNum, PriceParams.EMaxDen);
            Fx perCycle = Fx.Mul(gMax, eMax - PriceParams.Crt, Rounding.Nearest);
            Assert.True(M4PriceFixture.NearRatio(perCycle, 8_820, 1_000_000, M4PriceFixture.Tol1e6),
                $"1 サイクル利得 = {perCycle.Raw} raw（期待 0.00882）");
            Fx perYear = Fx.Mul(perCycle, PriceMath.Ratio(4, 20), Rounding.Nearest);
            Assert.True(M4PriceFixture.NearRatio(perYear, PriceParams.Ra1Variant1Ppm, 1_000_000, M4PriceFixture.Tol1e6),
                $"変種① 年率 = {perYear.Raw} raw（期待 {PriceParams.Ra1Variant1Ppm}e-6）");
            // サイクル長 = g_max / 買戻レート = 0.07 / 0.005 = 14 ティック
            Assert.Equal(14, PriceParams.GMaxNum * PriceParams.BuybackCapTicks * PriceParams.BuybackCapDen
                             / (PriceParams.GMaxDen * PriceParams.BuybackCapNum));
        }

    }
}

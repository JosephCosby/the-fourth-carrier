using System;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M4PriceReportTests
    {
        private readonly ITestOutputHelper _o;
        public M4PriceReportTests(ITestOutputHelper o) { _o = o; }

        /// <summary>Fx を 1e-9 単位の整数として印字（十進 literal も浮動小数点も使わない）。</summary>
        private static long E9(Fx v)
            => DivRound.NarrowToInt64(
                DivRound.Div((Int128)v.Raw * 1_000_000_000, (Int128)Fx.OneRaw, Rounding.Nearest), "E9");

        [Fact]
        public void Report_DesignBook_Numbers()
        {
            _o.WriteLine("== 単位はすべて 1e-9（Fx を 10^9 倍した整数）==");
            _o.WriteLine($"膨張係数 (e^0.0875-1)/0.0875 = {E9(PriceParams.InflationFactor)}  設計書 1045054000");
            _o.WriteLine($"λ = {E9(PriceParams.Lambda)}  σ_ε = {E9(PriceParams.SigmaEps)}  帯 m_max = {E9(PriceParams.MMax)}  c_rt = {E9(PriceParams.Crt)}");
            _o.WriteLine("-- §3.2/§13.3 κ の表 --");
            (long re, long roic, long g, long book4)[] ks = {
                (900, 800, 300, 9_590), (900, 1500, 300, 12_597),
                (500, 800, 300, 11_432), (500, 1500, 300, 14_756) };
            foreach (var k in ks)
            {
                Fx v = PriceFormation.Kappa(k.roic, k.re, k.g);
                _o.WriteLine($"κ(r_e={k.re,4}bps, ROIC={k.roic,4}bps, ĝ={k.g}bps) = {E9(v),12}  設計書 {k.book4 * 100_000L}");
            }
            Fx kappaMax = PriceFormation.Kappa(1500, 500, 300);
            Fx pbr = PriceFormation.Pbr(kappaMax, Fx.FromInt(PriceParams.IcOverEMaxNum));
            _o.WriteLine($"PBR(最悪 corner) = {E9(pbr)}  設計書 2902300000（宣言上界 {E9(PriceParams.PbrMax)}）");
            Fx kappa8 = PriceFormation.Kappa(1500, 500, 800);
            _o.WriteLine($"κ(ĝ=8%) = {E9(kappa8)}  設計書 1537600000  PBR = {E9(PriceFormation.Pbr(kappa8, Fx.FromInt(4)))}  設計書 3150400000");

            _o.WriteLine("-- §13 RA-1 変種①（事象の先回り）--");
            Fx gMax = PriceMath.Ratio(PriceParams.GMaxNum, PriceParams.GMaxDen);
            Fx eMax = PriceMath.Ratio(PriceParams.EMaxNum, PriceParams.EMaxDen);
            Fx v1 = Fx.Mul(Fx.Mul(gMax, eMax - PriceParams.Crt, Rounding.Nearest),
                           PriceMath.Ratio(4, 20), Rounding.Nearest);
            _o.WriteLine($"変種① = {E9(v1)}  設計書 1764000（0.1764%）");
        }
    }
}

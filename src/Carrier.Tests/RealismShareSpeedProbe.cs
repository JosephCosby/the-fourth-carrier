using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    /// <summary>
    /// 項目 2（realism-market 3-2・8-3）の測り。始まりの世界を命令なしで 16 期進め、全国シェアの 1 期の変化（pt）を seed 30 本で集める。
    /// 実在: 首位の低下は平均 −0.24pt／期（直近 −0.8pt）・Free の最良例で +1.6pt／期。上限の帯は「通常 ±0.3pt・攻勢で最大 +1.5pt 程度」。
    /// </summary>
    public sealed class RealismShareSpeedProbe
    {
        private readonly ITestOutputHelper _o;
        public RealismShareSpeedProbe(ITestOutputHelper o) { _o = o; }

        private static double[] Shares(WorldState s)
        {
            var t = new double[Dim.Companies];
            double all = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!s.CompaniesArr[c].Active) continue;
                long n = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++) n += s.SubN[WorldState.IdxCMS(c, m, g)];
                t[c] = n; all += n;
            }
            for (int c = 0; c < Dim.Companies; c++) t[c] = all > 0 ? 100.0 * t[c] / all : 0;
            return t;
        }

        // 強い攻勢: 自社（c=0）の被覆を全域 100% に跳ね上げる（A）／料金を全域 30% 下げる（B）。自社のシェアの 1 期の変化（pt）。
        [Theory]
        [InlineData("cov")]
        [InlineData("price")]
        public void Probe_PlayerOffensive_8Ticks_30Seeds(string kind)
        {
            const int Seeds = 30, Ticks = 8;
            double sum = 0, max = 0, sumFirst2 = 0; int n = 0;
            for (int k = 0; k < Seeds; k++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(950301L + k);
                double start = Shares(s)[0];
                double prev = start;
                for (int t = 0; t < Ticks; t++)
                {
                    if (kind == "cov") { for (int m = 0; m < Dim.Markets; m++) s.Cov[WorldState.IdxCM(0, m)] = Fx.One; }
                    else if (t == 0)
                        for (int m = 0; m < Dim.Markets; m++)
                        for (int g = 0; g < Dim.Segments; g++)
                        { int i = WorldState.IdxCMS(0, m, g); s.P[i] = new Money(s.P[i].Raw * 7 / 10); }
                    s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                    double cur = Shares(s)[0];
                    double d = cur - prev; sum += d; n++; if (d > max) max = d;
                    if (t < 2) sumFirst2 += d;
                    prev = cur;
                }
            }
            _o.WriteLine($"PROBE offensive {kind}: mean d/period={sum / n:F3}pt max={max:F3}pt first2 mean sum={sumFirst2 / Seeds:F3}pt");
            // 変更前（λ_in 0.35）は cov が最大 +6.4pt／期・平均 +0.62・price が最大 +5.5pt。実在の強い新規参入（Free）は平均 +1.6pt／期
            Assert.True(max <= 2.5, $"{kind}: 1 期の最大が {max:F2}pt（実在の強い参入の平均 +1.6pt／期の 1.5 倍を超えた）");
        }

        [Fact]
        public void Probe_ShareChangePerPeriod_16Ticks_30Seeds()
        {
            const int Seeds = 30, Ticks = 16;
            double sumTopAbs = 0, maxTopAbs = 0, maxUp = 0, maxDown = 0, sumAbsAll = 0; int nTop = 0, nAll = 0;
            for (int k = 0; k < Seeds; k++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(950301L + k);
                double[] prev = Shares(s);
                for (int t = 0; t < Ticks; t++)
                {
                    s = Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;
                    double[] cur = Shares(s);
                    int top = Enumerable.Range(0, Dim.Companies).OrderByDescending(c => prev[c]).First();
                    double dTop = cur[top] - prev[top];
                    sumTopAbs += Math.Abs(dTop); nTop++;
                    if (Math.Abs(dTop) > maxTopAbs) maxTopAbs = Math.Abs(dTop);
                    for (int c = 0; c < Dim.Companies; c++)
                    {
                        if (prev[c] <= 0 && cur[c] <= 0) continue;
                        double d = cur[c] - prev[c];
                        sumAbsAll += Math.Abs(d); nAll++;
                        if (d > maxUp) maxUp = d;
                        if (d < maxDown) maxDown = d;
                    }
                    prev = cur;
                }
            }
            _o.WriteLine($"PROBE share: top mean|d|={sumTopAbs / nTop:F3}pt max|d|={maxTopAbs:F3}pt  all mean|d|={sumAbsAll / nAll:F3}pt maxUp={maxUp:F3} maxDown={maxDown:F3}");
            // 実在: 首位の低下は平均 −0.24pt／期（直近 −0.8pt）。変更前は首位の平均 0.33・最大 1.46pt
            Assert.True(maxTopAbs <= 1.0, $"首位の 1 期の変化が最大 {maxTopAbs:F2}pt");
        }
    }
}

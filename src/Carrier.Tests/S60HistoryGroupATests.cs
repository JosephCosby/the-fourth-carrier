using Carrier.Core.Economy;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    public sealed class S60HistoryGroupATests
    {
        /// <summary>
        /// **直接検査**: セグメント0（マーケット0・セグメント0）で自社SubNを+1000し、
        /// 解約率（`ChurnAcc`）に非ゼロ値を置いた状態で`T17_HistoryRing`を呼ぶ。
        /// 書込値を、実装から独立した期待値（引き算・別集計）と突き合わせる。
        /// </summary>
        [Fact]
        public void T17_WritesChurnNetAddShare_ForTouchedSegment()
        {
            WorldState s = M2Fixture.Create(1234);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);

            // T0相当: 期首SubNを採取（本番は`Tick.cs`のT0内で行う。ここではテストが模す）。
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = x.S.SubN[WorldState.IdxCMS(0, m, g)];

            int k0 = WorldState.IdxCMS(0, 0, 0);
            long openingSelf = x.S.SubN[k0];
            x.S.SubN[k0] = openingSelf + 1000;                                       // 純増+1000
            x.S.ChurnAcc[k0] = Fx.Div(Fx.FromInt(5), Fx.FromInt(100), Rounding.Floor); // 5%

            // 期待値をテスト側で独立に再計算する（実装のコピーにしない——引き算・別集計のみ使う）。
            long expectedNetAdd = x.S.SubN[k0] - openingSelf;
            long segTotal = 0;
            for (int c = 0; c < Dim.Companies; c++) segTotal += x.S.SubN[WorldState.IdxCMS(c, 0, 0)];

            Tick.T17_HistoryRing(x);

            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);   // Sr.Readはback>=1基準（前ティックの意味）

            Assert.Equal(1000, expectedNetAdd);
            Assert.Equal(expectedNetAdd, Sr.Read(x.S, Sr.A3 + 0, 1));
            Assert.Equal(x.S.ChurnAcc[k0].Raw, Sr.Read(x.S, Sr.A2 + 0, 1));

            double expectedShareRatio = (double)x.S.SubN[k0] / segTotal;
            double actualShareRatio = (double)Sr.Read(x.S, Sr.A4 + 0, 1) / Fx.OneRaw;
            Assert.True(System.Math.Abs(expectedShareRatio - actualShareRatio) < 0.0001,
                        $"expected~{expectedShareRatio} actual~{actualShareRatio}");
        }

        /// <summary>
        /// **触れていないセグメントは0でなくFixtureの自然値が書かれること**——M2Fixtureは
        /// 全18セルへ均等に加入者を配るため、セグメント0以外もSubN&gt;0（`churn`は初期値`Fx.Zero`
        /// のため`A2`は0のままで正しい。「未書込だから0」ではなく「解約率0だから0」を区別する）。
        /// </summary>
        [Fact]
        public void T17_WritesNonZeroShare_ForUntouchedSegment()
        {
            WorldState s = M2Fixture.Create(1234);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = x.S.SubN[WorldState.IdxCMS(0, m, g)];

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            // マーケット1・セグメント1（sid = 1*3+1 = 4）: プレイヤー500万人・AI各100万人が
            // 均等配分されるfixtureのため、自社シェアは非ゼロのはず。
            int sid = 1 * Dim.Segments + 1;
            long share = Sr.Read(x.S, Sr.A4 + sid, 1);
            Assert.True(share > 0, "触れていないセグメントでも自社シェアは非ゼロで書かれること");
            // 純増は動かしていないので0のはず。
            Assert.Equal(0, Sr.Read(x.S, Sr.A3 + sid, 1));
        }

        /// <summary>
        /// **全国集計**: `A3n`は全マーケット×セグメントの純増合計、`A4n`は全国の自社SubN比。
        /// セグメント0だけを動かした状態で、全国合計が単一セグメントの変化分と一致することを見る。
        /// </summary>
        [Fact]
        public void T17_NationalAggregates_MatchIndependentSum()
        {
            WorldState s = M2Fixture.Create(1234);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = x.S.SubN[WorldState.IdxCMS(0, m, g)];

            int k0 = WorldState.IdxCMS(0, 0, 0);
            x.S.SubN[k0] += 2500;

            long natSelfBefore = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    natSelfBefore += x.S.SubN[WorldState.IdxCMS(0, m, g)];
            long natAllBefore = 0;
            for (int c = 0; c < Dim.Companies; c++)
                for (int m = 0; m < Dim.Markets; m++)
                    for (int g = 0; g < Dim.Segments; g++)
                        natAllBefore += x.S.SubN[WorldState.IdxCMS(c, m, g)];

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            Assert.Equal(2500, Sr.Read(x.S, Sr.A3n, 1));   // 動かしたのはセグメント0だけ

            double expectedNatShare = (double)natSelfBefore / natAllBefore;
            double actualNatShare = (double)Sr.Read(x.S, Sr.A4n, 1) / Fx.OneRaw;
            Assert.True(System.Math.Abs(expectedNatShare - actualNatShare) < 0.0001,
                        $"expected~{expectedNatShare} actual~{actualNatShare}");
        }

        [Fact]
        public void T17_A2n_IsSubscriberWeightedAverage_NotSimpleAverage()
        {
            WorldState s = M2Fixture.Create(1234);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = x.S.SubN[WorldState.IdxCMS(0, m, g)];

            int k0 = WorldState.IdxCMS(0, 0, 0);
            int k1 = WorldState.IdxCMS(0, 0, 1);
            x.S.SubN[k0] = 1_000_000;
            x.S.SubN[k1] = 10_000;
            x.S.ChurnAcc[k0] = Fx.Div(Fx.FromInt(2), Fx.FromInt(100), Rounding.Floor);    // 2%
            x.S.ChurnAcc[k1] = Fx.Div(Fx.FromInt(10), Fx.FromInt(100), Rounding.Floor);   // 10%

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            double actualA2n = (double)Sr.Read(x.S, Sr.A2n, 1) / Fx.OneRaw;

            double sumChurn = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    sumChurn += (double)x.S.ChurnAcc[WorldState.IdxCMS(0, m, g)].Raw / Fx.OneRaw;
            double simpleAvg = sumChurn / (Dim.Markets * Dim.Segments);
            Assert.NotEqual(simpleAvg, actualA2n, 3);

            double weightedSum = 0; long weightTotal = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    long subN = x.S.SubN[WorldState.IdxCMS(0, m, g)];
                    double churn = (double)x.S.ChurnAcc[WorldState.IdxCMS(0, m, g)].Raw / Fx.OneRaw;
                    weightedSum += churn * subN;
                    weightTotal += subN;
                }
            double expectedWeightedAvg = weightedSum / weightTotal;
            Assert.True(System.Math.Abs(expectedWeightedAvg - actualA2n) < 0.0001,
                        $"expected~{expectedWeightedAvg} actual~{actualA2n}");
        }

        [Fact]
        public void T17_A4_ExcludesInactiveCompanies_FromShareDenominator()
        {
            WorldState s = M2Fixture.Create(1234);
            s.Tick = new TickIndex(5);
            TickCtx x = M4PoolFixture.BareCtx(s);
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                    x.OpeningSubN[m * Dim.Segments + g] = x.S.SubN[WorldState.IdxCMS(0, m, g)];

            Company co1 = x.S.CompaniesArr[1];
            co1.Active = false;
            x.S.CompaniesArr[1] = co1;

            int k0 = WorldState.IdxCMS(0, 0, 0);
            long activeTotal = 0, allTotalIncludingInactive = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                long v = x.S.SubN[WorldState.IdxCMS(c, 0, 0)];
                allTotalIncludingInactive += v;
                if (x.S.CompaniesArr[c].Active) activeTotal += v;
            }

            Tick.T17_HistoryRing(x);
            x.S.Tick = new TickIndex(x.S.Tick.Value + 1);

            double actualShare = (double)Sr.Read(x.S, Sr.A4 + 0, 1) / Fx.OneRaw;
            double expectedShareExcludingInactive = (double)x.S.SubN[k0] / activeTotal;
            double shareIfIncludingInactive = (double)x.S.SubN[k0] / allTotalIncludingInactive;

            Assert.True(System.Math.Abs(expectedShareExcludingInactive - actualShare) < 0.0001,
                        $"expected(excl inactive)~{expectedShareExcludingInactive} actual~{actualShare}");
            Assert.NotEqual(shareIfIncludingInactive, actualShare, 4);
        }
    }
}

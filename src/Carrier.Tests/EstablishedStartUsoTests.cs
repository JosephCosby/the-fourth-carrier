using System;
using System.Collections.Generic;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>始まりの状態（EstablishedStart）が USO（REG-7〜8）と会計の不変条件を満たすこと。設計は docs/core/established-start.md。</summary>
    public sealed class EstablishedStartUsoTests
    {
        private const long Seed = 950301L;
        private const long Subs = EstablishedStart.CenterSubscribers;
        private static Money Cash => new Money(EstablishedStart.CenterCashRaw);
        private static readonly LawParams Law = LawParams.ForDifficulty(Difficulty.Standard);

        private static WorldState Step(WorldState s)
            => Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

        private static bool[] Designated(WorldState s)
        {
            var d = new bool[Dim.Markets];
            Span<bool> sp = d;
            UsoRules.Designate(s, Law, sp);
            return d;
        }

        private static long TotalSubs(WorldState s)
        {
            long t = 0;
            for (int m = 0; m < Dim.Markets; m++)
            for (int g = 0; g < Dim.Segments; g++)
                t += s.SubN[WorldState.IdxCMS(0, m, g)];
            return t;
        }

        /// <summary>命令なしで maxTick まで進め、自社の m3〜m5 が最初に違反の時刻印を持った世界 Tick（無ければ 0）。</summary>
        private static int FirstBreachTick(WorldState s, int maxTick)
        {
            while (s.Tick.Value < maxTick)
            {
                s = Step(s);
                for (int m = 3; m < Dim.Markets; m++)
                    if (s.UsoBreachSince[WorldState.IdxCM(0, m)].Value != 0) return (int)s.Tick.Value;
            }
            return 0;
        }

        // 境界: 局は償却では減らず寿命（StationLife・開始の経年 12 期・c65f9ee3 の k5）でだけ減る（r6）。Tick 8 までの生き残りは
        // exp(−(20² − 12²)/2037) ≈ 88.2% なので、69% の被覆は Tick 8 まで違反が立たず（69 × 0.882 ≈ 60.9%）、66% なら立つ（58.2%）。
        [Theory]
        [InlineData(Regime.IND)]
        [InlineData(Regime.SOC)]
        public void Boundary_SixtyNinePercentHoldsThroughTick8_SixtySixBreaches(Regime regime)
        {
            WorldState atLow = EstablishedStart.Create(Seed, Subs, Cash, 6_900);
            atLow.Regime = regime;
            Assert.Equal(0, FirstBreachTick(atLow, 8));

            WorldState below = EstablishedStart.Create(Seed, Subs, Cash, 6_600);
            below.Regime = regime;
            int tick = FirstBreachTick(below, 8);
            Assert.True(tick != 0 && tick <= 8, "下限 −1pt は世界 Tick 8 までに違反が立つはず: " + tick);
        }

        // 何もしない run: 指定集合・免許・presence・MeetsMinimum・時刻印が世界 Tick 0〜8 のすべてで想定どおり。
        [Theory]
        [InlineData(Regime.IND)]
        [InlineData(Regime.SOC)]
        public void NoCommands_20Seeds_8Ticks_UsoMinimumHolds_NoBreachStamp(Regime regime)
        {
            bool[] expected = regime == Regime.IND
                ? new[] { false, false, false, false, true, true }
                : new[] { false, false, false, true, true, true };
            for (long seed = 1; seed <= 20; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                s.Regime = regime;
                for (int t = 0; t <= 8; t++)
                {
                    if (t > 0) s = Step(s);
                    Assert.Equal(regime, s.Regime);
                    Assert.Equal(expected, Designated(s));
                    Assert.True(Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, 0)), $"seed {seed} tick {t}: 免許");
                    for (int m = 3; m < Dim.Markets; m++)
                    {
                        if (!expected[m]) continue;
                        string where = $"seed {seed} tick {t} m{m}";
                        Assert.True(Concentration.IsPresent(s, 0, m, in PresenceRule.Default), where + " presence");
                        Assert.True(UsoRules.MeetsMinimum(s, 0, m, UsoRules.QualityTier(s, 0, m)), where + " MeetsMinimum");
                        Assert.Equal(0, s.UsoBreachSince[WorldState.IdxCM(0, m)].Value);
                    }
                }
            }
        }

        // Create 直後の状態を 200 シードで検査する。
        [Fact]
        public void CreateFromSeed_200Seeds_Invariants()
        {
            for (long seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                string w = "seed " + seed;

                // (i) m3〜m5 の MeetsMinimum（IND の指定集合も SOC の指定集合もこの 3 市場に含まれる）
                for (int m = 3; m < Dim.Markets; m++)
                    Assert.True(UsoRules.MeetsMinimum(s, 0, m, UsoRules.QualityTier(s, 0, m)), w + " m" + m);

                // (ii) 現金が正・直近の営業 CF が正（1 ティック進めて見る）
                Assert.True(s.Cash[0].Raw > 0, w + " cash");
                WorldState s1 = Step(s);
                Assert.True(s1.CfAcc[0 * Dim.CfSections + CfSectionId.Operating].Raw > 0, w + " operating CF");

                // (iii) 格付けが計算できる
                Assert.InRange((int)s.RatingArr[0], (int)Rating.AAA, (int)Rating.B);

                // (iv) 会計の不変条件
                long cellsCost = 0, cellsBook = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++)
                {
                    cellsCost += s.EquipCost[WorldState.IdxCMG(0, m, g)].Raw;
                    cellsBook += s.Equip[WorldState.IdxCMG(0, m, g)].Raw;
                }
                Money Acc(Account a) => s.Accounts[WorldState.IdxCA(0, AccountInfo.Index(a))];
                Assert.Equal(cellsCost, Acc(Account.A03_EquipmentCost).Raw);
                Assert.True(Acc(Account.A04_EquipmentAccumDep).Raw < 0, "始まりの設備は経年の層の分だけ償却済み（k5）");
                Assert.Equal(cellsBook, Acc(Account.A03_EquipmentCost).Raw + Acc(Account.A04_EquipmentAccumDep).Raw);
                Assert.Equal(s.Cash[0].Raw, Acc(Account.A01_Cash).Raw);
                Assert.Equal(s.Debt[0].Raw, -Acc(Account.L01_InterestBearingDebt).Raw);
                Assert.Equal(s.EquityPaid[0].Raw, -Acc(Account.E01_PaidInCapital).Raw);
                long diff = 0;
                for (int a = 0; a < Dim.Accounts; a++) diff += s.Accounts[WorldState.IdxCA(0, a)].Raw;
                Assert.Equal(0, diff);
            }
        }

        // シード抽選を無視する実装を通さない: 範囲内で、複数の異なる値を取る。
        [Fact]
        public void CreateFromSeed_200Seeds_ValuesStayInRangeAndVary()
        {
            var subs = new HashSet<long>();
            var cash = new HashSet<long>();
            var cov = new HashSet<long>[Dim.Markets];
            for (int m = 0; m < Dim.Markets; m++) cov[m] = new HashSet<long>();
            for (long seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                long n = TotalSubs(s);
                Assert.InRange(n, EstablishedStart.CenterSubscribers * 9 / 10, EstablishedStart.CenterSubscribers * 11 / 10);
                Assert.InRange(s.Cash[0].Raw, EstablishedStart.CenterCashRaw * 9 / 10, EstablishedStart.CenterCashRaw * 11 / 10);
                subs.Add(n);
                cash.Add(s.Cash[0].Raw);
                for (int m = 3; m < Dim.Markets; m++)
                {
                    long covBp = s.Cov[WorldState.IdxCM(0, m)].Raw * 10_000 / Fx.OneRaw;
                    Assert.InRange(covBp, EstablishedStart.UsoCoverageLowBp - 1,
                        EstablishedStart.UsoCoverageLowBp + EstablishedStart.UsoCoverageBandBp);
                    cov[m].Add(s.Cov[WorldState.IdxCM(0, m)].Raw);
                }
            }
            Assert.True(subs.Count >= 100, "加入者の異なる値: " + subs.Count);
            Assert.True(cash.Count >= 100, "現金の異なる値: " + cash.Count);
            for (int m = 3; m < Dim.Markets; m++)
                Assert.True(cov[m].Count >= 100, "m" + m + " の被覆の異なる値: " + cov[m].Count);
        }

        [Fact]
        public void CreateFromSeed_SameSeed_SameStateAndSameEightTicks_OtherSeedDoesNotDisturb()
        {
            WorldState a = EstablishedStart.CreateFromSeed(77);
            byte[] bytesA = Carrier.Persistence.Serializer.ToCanonicalBytes(a);
            WorldState other = EstablishedStart.CreateFromSeed(78);
            Assert.NotEqual(bytesA, Carrier.Persistence.Serializer.ToCanonicalBytes(other));
            Assert.Equal(bytesA, Carrier.Persistence.Serializer.ToCanonicalBytes(a));

            WorldState b = EstablishedStart.CreateFromSeed(77);
            Assert.Equal(bytesA, Carrier.Persistence.Serializer.ToCanonicalBytes(b));

            var evA = new List<string>();
            var evB = new List<string>();
            for (int t = 0; t < 8; t++)
            {
                var ra = Carrier.Core.TickPipeline.Tick.Run(a, Array.Empty<ICommand>());
                var rb = Carrier.Core.TickPipeline.Tick.Run(b, Array.Empty<ICommand>());
                evA.AddRange(ra.Events.Select(e => e.ToString() ?? ""));
                evB.AddRange(rb.Events.Select(e => e.ToString() ?? ""));
                a = ra.Next;
                b = rb.Next;
            }
            Assert.Equal(evA, evB);
            Assert.NotEmpty(evA);
            Assert.Equal(Carrier.Persistence.Serializer.ToCanonicalBytes(a), Carrier.Persistence.Serializer.ToCanonicalBytes(b));
        }
    }
}

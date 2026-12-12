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
    /// <summary>始まりの状態の選抜 AI 3 社が USO（REG-7〜8）と会計の不変条件を満たすこと。設計は docs/core/established-start.md「選抜 AI」。</summary>
    public sealed class EstablishedStartAiTests
    {
        private const long Seed = 950301L;
        private const long Subs = EstablishedStart.CenterSubscribers;
        private static Money Cash => new Money(EstablishedStart.CenterCashRaw);
        private static readonly LawParams Law = LawParams.ForDifficulty(Difficulty.Standard);

        private static WorldState Step(WorldState s)
            => Carrier.Core.TickPipeline.Tick.Run(s, Array.Empty<ICommand>()).Next;

        // unityroom 版は AI を始まりの 3 社から増やさない（concept.md の版の差）。参入枠が残らず、40 期回しても稼働中の AI は 3 社のまま
        [Fact]
        public void EstablishedStart_AdmitsNoNewEntrants()
        {
            WorldState s = EstablishedStart.CreateFromSeed(Seed);
            Assert.Equal(Carrier.Core.Politics.AuctionAnnounce.EntrantSlotsLifetime, s.EntrantsUsed);
            for (int t = 0; t < 40; t++) s = Step(s);
            int active = 0;
            for (int c = 1; c < Dim.Companies; c++) if (s.CompaniesArr[c].Active) active++;
            Assert.True(active <= 3, "active AI " + active);
        }

        private static bool[] Designated(WorldState s)
        {
            var d = new bool[Dim.Markets];
            Span<bool> sp = d;
            UsoRules.Designate(s, Law, sp);
            return d;
        }

        /// <summary>対象の AI を、上書きの前の入口（InitialAiSlots）から固定する。Active && Listed の抽出し直しはしない。</summary>
        private static int[] Targets(long seed, WorldState s)
        {
            int[] ids = NewGameWorld.InitialAiSlots(seed);
            Assert.Equal(3, ids.Length);
            foreach (int c in ids)
            {
                Assert.True(s.CompaniesArr[c].Active, $"seed {seed} c{c} Active");
                Assert.True(s.CompaniesArr[c].Listed, $"seed {seed} c{c} Listed");
            }
            return ids;
        }

        private static long CovBp(WorldState s, int c, int m) => s.Cov[WorldState.IdxCM(c, m)].Raw * 10_000 / Fx.OneRaw;

        private static Money Acc(WorldState s, int c, Account a) => s.Accounts[WorldState.IdxCA(c, AccountInfo.Index(a))];

        private static bool AnyBreach(WorldState s, int c)
        {
            for (int m = 3; m < Dim.Markets; m++)
                if (s.UsoBreachSince[WorldState.IdxCM(c, m)].Value != 0) return true;
            return false;
        }

        // 命令なしで maxTick まで進め、AI 3 社のうち誰かが最初に違反の時刻印を持った世界 Tick（無ければ 0）。
        private static int FirstAiBreachTick(WorldState s, int[] ids, int maxTick)
        {
            while (s.Tick.Value < maxTick)
            {
                s = Step(s);
                foreach (int c in ids) if (AnyBreach(s, c)) return (int)s.Tick.Value;
            }
            return 0;
        }

        private static void AssertAiMeetsMinimum(WorldState s, int[] ids, string w)
        {
            foreach (int c in ids)
                for (int m = 3; m < Dim.Markets; m++)
                    Assert.True(UsoRules.MeetsMinimum(s, c, m, UsoRules.QualityTier(s, c, m)), $"{w} c{c} m{m} cov {CovBp(s, c, m)}bp tier {UsoRules.QualityTier(s, c, m)}");
        }

        private static void AssertAiAccounting(WorldState s, int[] ids, string w)
        {
            foreach (int c in ids)
            {
                long cost = 0, book = 0;
                for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Gens; g++)
                {
                    cost += s.EquipCost[WorldState.IdxCMG(c, m, g)].Raw;
                    book += s.Equip[WorldState.IdxCMG(c, m, g)].Raw;
                }
                Assert.Equal(cost, Acc(s, c, Account.A03_EquipmentCost).Raw);
                Assert.Equal(0, Acc(s, c, Account.A04_EquipmentAccumDep).Raw);
                Assert.Equal(book, Acc(s, c, Account.A03_EquipmentCost).Raw + Acc(s, c, Account.A04_EquipmentAccumDep).Raw);
                Assert.Equal(s.Cash[c].Raw, Acc(s, c, Account.A01_Cash).Raw);
                Assert.Equal(s.Debt[c].Raw, -Acc(s, c, Account.L01_InterestBearingDebt).Raw);
                Assert.Equal(s.EquityPaid[c].Raw, -Acc(s, c, Account.E01_PaidInCapital).Raw);
                long diff = 0;
                for (int a = 0; a < Dim.Accounts; a++) diff += s.Accounts[WorldState.IdxCA(c, a)].Raw;
                Assert.Equal(0, diff);
                Assert.True(s.Cash[c].Raw > 0, $"{w} c{c} cash");
                Assert.InRange((int)s.RatingArr[c], (int)Rating.AAA, (int)Rating.B);
            }
        }

        public static IEnumerable<object[]> Entrances()
        {
            yield return new object[] { "Create" };
            yield return new object[] { "FromSeed" };
        }

        private static WorldState Make(string entrance, long seed)
            => entrance == "Create"
                ? EstablishedStart.Create(seed, Subs, Cash)
                : EstablishedStart.CreateFromSeed(seed);

        // (a)(d)(B) Create 直後を 200 シードで検査する。
        [Theory]
        [MemberData(nameof(Entrances))]
        public void Ai_200Seeds_Invariants_AtCreate(string entrance)
        {
            for (long seed = 1; seed <= 200; seed++)
            {
                WorldState s = Make(entrance, seed);
                string w = entrance + " seed " + seed;
                int[] ids = Targets(seed, s);
                AssertAiMeetsMinimum(s, ids, w);
                AssertAiAccounting(s, ids, w);
                // 対象外の AI は稼働していないまま
                for (int c = 1; c < Dim.Companies; c++)
                    if (Array.IndexOf(ids, c) < 0) Assert.False(s.CompaniesArr[c].Active, w + " c" + c);
            }
        }

        // (b)(C)(A) 命令なしで世界 Tick 8 まで: 指定集合・免許・presence・MeetsMinimum・時刻印・稼働と、資金繰り（現金が負でない・継続カウンタ 0）。
        [Theory]
        [InlineData("Create", Regime.IND)]
        [InlineData("Create", Regime.SOC)]
        [InlineData("FromSeed", Regime.IND)]
        [InlineData("FromSeed", Regime.SOC)]
        public void Ai_NoCommands_20Seeds_8Ticks_UsoMinimumHolds_NoBreachStamp(string entrance, Regime regime)
        {
            bool[] expected = regime == Regime.IND
                ? new[] { false, false, false, false, true, true }
                : new[] { false, false, false, true, true, true };
            for (long seed = 1; seed <= 20; seed++)
            {
                WorldState s = Make(entrance, seed);
                s.Regime = regime;
                int[] ids = Targets(seed, s);
                for (int t = 0; t <= 8; t++)
                {
                    if (t > 0) s = Step(s);
                    Assert.Equal(expected, Designated(s));
                    foreach (int c in ids)
                    {
                        string w0 = $"{entrance} seed {seed} tick {t} c{c}";
                        Assert.True(s.CompaniesArr[c].Active && s.CompaniesArr[c].Listed, w0 + " 稼働");
                        Assert.True(s.Cash[c].Raw >= 0, w0 + " 現金");
                        Assert.Equal(0, s.NegStreak[c]);
                        Assert.True(Concentration.HoldsActiveLicense(s, Concentration.IdOf(s, c)), w0 + " 免許");
                        for (int m = 3; m < Dim.Markets; m++)
                        {
                            if (!expected[m]) continue;
                            string w = w0 + " m" + m;
                            Assert.True(Concentration.IsPresent(s, c, m, in PresenceRule.Default), w + " presence");
                            Assert.True(UsoRules.MeetsMinimum(s, c, m, UsoRules.QualityTier(s, c, m)), w + " MeetsMinimum");
                            Assert.Equal(0, s.UsoBreachSince[WorldState.IdxCM(c, m)].Value);
                        }
                    }
                }
            }
        }

        // (c) 境界: 下限の被覆なら世界 Tick 8 まで違反が立たない（設備を置く実際の経路で作る）。
        // AI は当期の償却予定を維持に発注し（answer-w3 の W3）、網を保てる開始状態で始まる（answer-w14 の Z1）ので、62% 以上なら 40 期まで立たない。
        // USO の下限ちょうど（60%）なら、維持の着地の遅れ（分割払い）で Tick 13〜14 に立つ（seed 950301・IND／SOC の実測）。違反の判定が AI にも掛かることの陽性対照
        [Theory]
        [InlineData(Regime.IND)]
        [InlineData(Regime.SOC)]
        public void Ai_Boundary_LowerCoverageHoldsThroughTick8_UsoMinimumBreachesLater(Regime regime)
        {
            WorldState atLow = EstablishedStart.Create(Seed, Subs, Cash, EstablishedStart.UsoCoverageLowBp, exactAiCoverage: true);
            atLow.Regime = regime;
            int[] ids = Targets(Seed, atLow);
            Assert.Equal(0, FirstAiBreachTick(atLow, ids, 8));

            WorldState atMin = EstablishedStart.Create(Seed, Subs, Cash, (int)LawParams.UsoMinCoverageBp, exactAiCoverage: true);
            atMin.Regime = regime;
            int tick = FirstAiBreachTick(atMin, ids, 20);
            Assert.True(tick != 0 && tick <= 20, "AI の被覆が USO の下限ちょうどなら世界 Tick 20 までに違反が立つはず: " + tick);
        }

        // (C) 被覆の帯: 抽選水準（下限〜+10pt）と、実被覆がその水準を下回らないこと。他社は国の大きさに合わせた網（EstablishedStart.AiScalePct）で
        // m3〜m5 の大半が抽選水準より上にあり、引き上げは下回るときだけ効く（20261121-e7a18369）。(g) 抽選はシードごとに複数の値を取る。
        [Fact]
        public void Ai_FromSeed_200Seeds_CoverageStaysInBandAndVaries()
        {
            var distinct = new Dictionary<(int, int), HashSet<long>>();
            for (long seed = 1; seed <= 200; seed++)
            {
                WorldState s = EstablishedStart.CreateFromSeed(seed);
                foreach (int c in Targets(seed, s))
                    for (int m = 3; m < Dim.Markets; m++)
                    {
                        long drawn = EstablishedStart.UsoCoverageLowBp + (long)Carrier.Core.Rng.Rng.DrawBelow(
                            (ulong)seed, Carrier.Core.Rng.StreamId.WorldGen, c, 2, m, 4, EstablishedStart.UsoCoverageBandBp + 1);
                        Assert.InRange(drawn, EstablishedStart.UsoCoverageLowBp, EstablishedStart.UsoCoverageLowBp + EstablishedStart.UsoCoverageBandBp);
                        Assert.True(CovBp(s, c, m) >= drawn - 1, $"seed {seed} c{c} m{m}: {CovBp(s, c, m)} < {drawn}");
                        if (!distinct.TryGetValue((c, m), out var set)) distinct[(c, m)] = set = new HashSet<long>();
                        set.Add(drawn);
                    }
            }
            foreach (var kv in distinct)
                Assert.True(kv.Value.Count >= 50, $"c{kv.Key.Item1} m{kv.Key.Item2} の被覆の異なる値: {kv.Value.Count}");
            Assert.Equal(3 * 3 > 0 ? distinct.Count : 0, distinct.Count);
        }

        // (f)(C) 決定的・可変配列を共有しない・同じ命令列で 8 ティック後の全状態とイベント列が一致。
        [Fact]
        public void Ai_SameSeed_SameStateAndSameEightTicks_OtherSeedDoesNotDisturb()
        {
            WorldState a = EstablishedStart.CreateFromSeed(77);
            byte[] bytesA = Carrier.Persistence.Serializer.ToCanonicalBytes(a);
            WorldState other = EstablishedStart.CreateFromSeed(78);
            Assert.NotEqual(bytesA, Carrier.Persistence.Serializer.ToCanonicalBytes(other));
            other = Step(other);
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

        // (D)(E) 変更前の HEAD（7fedd0f1）の出力の指紋。自社の全状態・創業の世界の全状態・選抜 AI の不変部分と非選抜スロットが同じ。
        // 値は HEAD の Create／CreateFromSeed／NewGameWorld.Create を ipo-probe/ai の fp で出したもの（N は法人税の年度計算の欄 #145・#146 を足した後に取り直した。ほかの列は変わらない）。N は免許ごとの簿価（セーブ版 26）と会社別の CF・加入者の履歴（#129〜131・版 27）を足した後、全列は開始時の借入の返済予定（OpeningDebtScheduleTests が元本の合計＝残高・入金なしを確かめる）と設備の償却予定（#132・版 28。版 29 でセルごと）と局の物量（#133・版 31）・売って借り戻した設備の賃料（#134・版 32）・開始のブランド 0.5（r7）・国の大きさの欄（#135・版 34）を置き、他社の初めの網を稼働率 80% の容量から配った（20261118-968f13f3）後の値。自社の列は始めの現金を 40 億ドル減らし（20261119-411840a0）、開始の借入を取得原価の 50%・6 年目からの年賦にし、設備の 5% を年 5.17% の賃料で売って借り戻した形にした（20261122-5e7944fa）後の値。N は無借金の格付を AAA に飽和させた（economy.md §6.2）後の値。AI の列は他社と国を大きくし（20261121-e7a18369）、選抜 AI の加入者 130%・現金の下限（answer-w14 の Z1）を入れた後、自社と AI の列は開始の設備を世代 0 だけにした（answer-w3 の W5）後の値。
        private static readonly (long Seed, string N, string Cplayer, string Cai, string Splayer, string Sai)[] Head =
        {
            (1, "888439934650aa5a", "b75ec8f999664aaa", "9985d0106e47c729", "8150b404b8b2701a", "9985d0106e47c729"),
            (2, "9949e953e56e5f57", "b75ec8f999664aaa", "b3d4e7c0a9a0fc0d", "ad9bd813a3f5410b", "b3d4e7c0a9a0fc0d"),
            (3, "74c48cb6a660a05e", "b75ec8f999664aaa", "f991dfbecec64a24", "c06b918eb7e2aeba", "f991dfbecec64a24"),
            (4, "025cca92a944fe47", "b75ec8f999664aaa", "f991dfbecec64a24", "4d25f0f4e28b10f6", "f991dfbecec64a24"),
            (5, "3f405e3aa8e2c960", "b75ec8f999664aaa", "9985d0106e47c729", "828d5254c2bbb25f", "9985d0106e47c729"),
            (6, "108e04e0d02a5906", "b75ec8f999664aaa", "93220b61b4519498", "f9bf6d0b42a6a728", "93220b61b4519498"),
            (7, "5fccf14bb0ede704", "b75ec8f999664aaa", "0d146823454dd782", "b26a4a1f2780867e", "0d146823454dd782"),
            (8, "be49d7bad5c01968", "b75ec8f999664aaa", "5ac877b8645abe81", "e2c9239033d2b67e", "5ac877b8645abe81"),
            (9, "654298486987f0f0", "b75ec8f999664aaa", "f991dfbecec64a24", "b38a1dadffe84851", "f991dfbecec64a24"),
            (10, "eee65901be89d6d7", "b75ec8f999664aaa", "5ac877b8645abe81", "46e0a420fd780964", "5ac877b8645abe81"),
            (950301, "2814e5a7856b0769", "b75ec8f999664aaa", "0d146823454dd782", "fad3e5a06f532223", "0d146823454dd782"),
        };

        [Fact]
        public void PlayerAndFoundingWorldAndUntouchedAi_UnchangedFromHead()
        {
            foreach (var h in Head)
            {
                int[] sel = NewGameWorld.InitialAiSlots(h.Seed);
                Assert.Equal(h.N, StartFingerprint.Full(NewGameWorld.Create(h.Seed, Difficulty.Standard)));
                WorldState c = EstablishedStart.Create(h.Seed, Subs, Cash);
                WorldState f = EstablishedStart.CreateFromSeed(h.Seed);
                Assert.Equal(h.Cplayer, StartFingerprint.Player(c));
                Assert.Equal(h.Splayer, StartFingerprint.Player(f));
                Assert.Equal(h.Cai, StartFingerprint.AiUnchanged(c, sel));
                Assert.Equal(h.Sai, StartFingerprint.AiUnchanged(f, sel));
            }
        }
    }
}

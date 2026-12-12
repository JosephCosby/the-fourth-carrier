using System;
using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Law;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Core.Politics;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class AiPricingTests
    {
        private readonly ITestOutputHelper _out;
        public AiPricingTests(ITestOutputHelper output) { _out = output; }

        private const long Seed = 20260827L;
        private const int Player = 0;
        private const int Ai1 = 1, Ai2 = 2, Ai3 = 3;
        private const int Market0 = 0;
        private static readonly Money StartPrice = new Money(10_000);

        /// <summary>4 社（会社 0..3）が市場 0 に `cov=0.10` で在圏する最小世界。加入者は呼び出し側が置く。</summary>
        private static WorldState MinimalWorld()
        {
            var s = new WorldState
            {
                MasterSeed = Seed,
                Tick = new TickIndex(1),
                Phase = new Phase(0),
                Difficulty = Difficulty.Standard,
                Regime = Regime.IND,
                Stage = Stage.Growth,
                NextEntityId = Dim.Companies + 1,
                CurrentGen = 0,
            };
            NewGameWorld.InitGenerations(s, Seed);

            Fx cov10 = PriceMath.Ratio(10, 100);   // 0.10（閾値 0.05 = 500bp 超）
            for (int c = 0; c < Dim.Companies; c++)
            {
                s.CompaniesArr[c] = new Company
                {
                    Id = new EntityId(c + 1),
                    Kind = c == 0 ? CompanyKind.Player : CompanyKind.Ai,
                    Active = c <= Ai3,                      // 会社 0..3 のみ在籍
                    EntryTick = new TickIndex(0),
                };
                s.AdBudget[c] = new Money(BusinessEconomy.AdBudgetDefaultBps);
                if (c <= Ai3) s.Cov[WorldState.IdxCM(c, Market0)] = cov10;
                for (int seg = 0; seg < Dim.Segments; seg++)
                    s.P[WorldState.IdxCMS(c, Market0, seg)] = StartPrice;
            }
            return s;
        }

        private static void SetSubs(WorldState s, int c, int m, int seg, long n) => s.SubN[WorldState.IdxCMS(c, m, seg)] = n;

        private static TickCtx NewCtx(WorldState s) => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };

        private static readonly PresenceRule CoverageOnly = new PresenceRule(PresenceRule.PresenceCovThresholdBp, true, false);

        private static readonly long[] AlphaTenths = { 22, 40, 65 };   // α_g（economy.md §4.3 の表）

        /// <summary>
        /// 正本の式を独立に再実装した期待値オラクル（`AiPricing.Apply` を 1 度も呼ばない。r2 の差別化ベルトランの最適反応）:
        /// `p* = mc/(1−τ−a) + p_ref·N/(α_g·(N − n))`、`p_ref = 9000 × GDPI`、1 期の動きは `±3%·κ_ai·p`、値下げは `min(旧, 床)` で止まる。
        /// 床は可変費用の床に、試験が置いた当期の約定返済 ÷ 加入者を足したもの（設備・利息なし）。
        /// </summary>
        private static (Money newPrice, bool clamped, bool skipped) Expected(WorldState s, int c, int m, int seg)
        {
            int idx = WorldState.IdxCMS(c, m, seg);
            Money oldP = s.P[idx];
            long nCap = s.N[WorldState.IdxMS(m, seg)];
            if (nCap <= 0) return (oldP, false, true);
            long own = Math.Min(s.SubN[idx], nCap - 1);

            long den = 10_000 - 60 - s.AdBudget[c].Raw;   // τ_USO = 60bp
            if (den <= 0) return (oldP, false, true);
            long nTot = BusinessEconomy.SubscriberTotal(s, c);
            Int128 f = nTot > 0 ? BusinessEconomy.ScaleFactor48(nTot) : (Int128)1 << 48;
            Int128 fNum = 5_346 * f * 10_000, fDen = ((Int128)1 << 48) * den;
            long mcGross = (long)((fNum + fDen - 1) / fDen);

            long pRef = 9_000L * s.GdpiPpm / 1_000_000;
            Int128 mNum = (Int128)pRef * nCap * 10, mDen = (Int128)AlphaTenths[seg] * (nCap - own);
            long markup = (long)((2 * mNum + mDen) / (2 * mDen));   // 四捨五入
            Money target = new Money(mcGross + markup);

            Money delta = target - oldP;
            Money cap = Round.Floor(oldP, 3, 100);            // 標準の κ_ai = 1.00
            bool clamped = false;
            if (delta > cap) { delta = cap; clamped = true; }
            else if (delta < -cap) { delta = -cap; clamped = true; }
            if (delta.Raw == 0) return (oldP, false, true);
            Money newP = oldP + delta;
            if (delta.Raw < 0)
            {
                long fixedRaw = s.DebtSchedule[c * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)].Raw;
                long floor = mcGross + (nTot > 0 ? (fixedRaw + nTot - 1) / nTot : 0);
                newP = Money.Max(newP, Money.Min(oldP, new Money(floor)));
                if (newP == oldP) return (oldP, clamped, true);
            }
            return (newP, clamped, false);
        }

        /// <summary>市場 0 の人口を加入者の合計の 1.25 倍に置く（外部選択肢 20%）。</summary>
        private static void SetPopulation(WorldState s)
        {
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                long t = 0;
                for (int c = 0; c < Dim.Companies; c++) t += s.SubN[WorldState.IdxCMS(c, Market0, seg)];
                s.N[WorldState.IdxMS(Market0, seg)] = t * 5 / 4;
            }
        }

        private static WorldState FourCompanyWorld()
        {
            WorldState s = MinimalWorld();
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                SetSubs(s, Player, Market0, seg, 520_000);
                SetSubs(s, Ai1, Market0, seg, 240_000);
                SetSubs(s, Ai2, Market0, seg, 120_000);
                SetSubs(s, Ai3, Market0, seg, 120_000);
            }
            SetPopulation(s);
            return s;
        }

        /// <summary>オラクルが「動かない」と返す価格（＝目標）を探す。</summary>
        private static Money Target(WorldState s, int seg)
        {
            int idx = WorldState.IdxCMS(Ai1, Market0, seg);
            Money keep = s.P[idx];
            long debtKeep = s.DebtSchedule[Ai1 * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)].Raw;
            s.DebtSchedule[Ai1 * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)] = Money.Zero;   // 床を外して目標だけを見る
            try
            {
                for (long probe = 3_000; probe <= 30_000; probe++)
                {
                    s.P[idx] = new Money(probe);
                    if (Expected(s, Ai1, Market0, seg).skipped) return new Money(probe);
                }
                throw new InvalidOperationException("目標が範囲外");
            }
            finally
            {
                s.P[idx] = keep;
                s.DebtSchedule[Ai1 * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)] = new Money(debtKeep);
            }
        }

        [Fact]
        public void Apply_LowersPrice_TowardProfitMaximizingPrice_Unclamped()
        {
            WorldState s = FourCompanyWorld();
            Money target = Target(s, 0);
            s.P[WorldState.IdxCMS(Ai1, Market0, 0)] = target + new Money(100);

            (Money expPrice, bool expClamped, bool expSkipped) = Expected(s, Ai1, Market0, 0);
            Assert.False(expSkipped);
            Assert.False(expClamped);
            Assert.Equal(target, expPrice);

            TickCtx ctx = NewCtx(s);
            AiPricing.Apply(ctx);
            Assert.Equal(expPrice, s.P[WorldState.IdxCMS(Ai1, Market0, 0)]);
            var adjusted = Assert.IsType<AiPriceAdjusted>(
                Assert.Single(ctx.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Ai1 + 1 && a.Segment == 0));
            Assert.Equal(target + new Money(100), adjusted.OldPrice);
            Assert.False(adjusted.Clamped);
        }

        [Fact]
        public void Apply_RaisesPrice_TowardProfitMaximizingPrice_Unclamped()
        {
            WorldState s = FourCompanyWorld();
            Money target = Target(s, 0);
            s.P[WorldState.IdxCMS(Ai1, Market0, 0)] = target - new Money(100);
            AiPricing.Apply(NewCtx(s));
            Assert.Equal(target, s.P[WorldState.IdxCMS(Ai1, Market0, 0)]);
        }

        /// <summary>価格感応度の高い客層（V・α=6.5）ほど目標が低い（マークアップ ∝ 1/α）。</summary>
        [Fact]
        public void Target_IsLowerForMorePriceSensitiveSegments()
        {
            WorldState s = FourCompanyWorld();
            Assert.True(Target(s, 0) > Target(s, 1));
            Assert.True(Target(s, 1) > Target(s, 2));
        }

        /// <summary>自社のシェアが小さいほど目標が低い（プレイヤーが客を奪うと他社は追って下げる）。</summary>
        [Fact]
        public void Target_FallsWhenOwnShareFalls()
        {
            WorldState s = FourCompanyWorld();
            Money high = Target(s, 1);
            SetSubs(s, Ai1, Market0, 1, 60_000);
            Assert.True(Target(s, 1) < high);
        }

        [Fact]
        public void Apply_ClampsDelta_ToThreePercentOfOwnPrice()
        {
            WorldState s = FourCompanyWorld();
            (Money expPrice, bool expClamped, bool expSkipped) = Expected(s, Ai1, Market0, 2);   // V の目標は 1 万より大きく下
            Assert.False(expSkipped);
            Assert.True(expClamped, "クランプが作用する設計値であること（前提の再確認）");
            Assert.Equal(new Money(9_700), expPrice);

            TickCtx ctx = NewCtx(s);
            AiPricing.Apply(ctx);
            Assert.Equal(expPrice, s.P[WorldState.IdxCMS(Ai1, Market0, 2)]);
            var adjusted = Assert.IsType<AiPriceAdjusted>(
                Assert.Single(ctx.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Ai1 + 1 && a.Segment == 2));
            Assert.True(adjusted.Clamped);
        }

        /// <summary>**対象は AI のみ（`j≠0`）**: プレイヤー（会社 0）はどんなにシェアが偏っても価格を触られない。</summary>
        [Fact]
        public void Apply_NeverAdjustsPlayerPrice_RegardlessOfShareDeficit()
        {
            WorldState s = MinimalWorld();
            SetSubs(s, Player, Market0, 0, 100_000);    // プレイヤーも大きく目標(0.25)を下回る状況を作る
            SetSubs(s, Ai1, Market0, 0, 300_000);
            SetSubs(s, Ai2, Market0, 0, 300_000);
            SetSubs(s, Ai3, Market0, 0, 300_000);

            TickCtx ctx = NewCtx(s);
            AiPricing.Apply(ctx);

            Assert.Equal(StartPrice, s.P[WorldState.IdxCMS(Player, Market0, 0)]);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Player + 1);
        }

        [Fact]
        public void Apply_DoesNothing_WhenMarketHasNoSubscribersAtAll()
        {
            WorldState s = MinimalWorld();
            const int emptyMarket = 1;                  // 加入者・cov とも未設定＝ 0
            for (int c = 0; c <= Ai3; c++) s.Cov[WorldState.IdxCM(c, emptyMarket)] = PriceMath.Ratio(10, 100);
            for (int seg = 0; seg < Dim.Segments; seg++)
                for (int c = 0; c <= Ai3; c++)
                    s.P[WorldState.IdxCMS(c, emptyMarket, seg)] = StartPrice;
            // 加入者は 1 人も置かない（totalSubs = 0）。

            TickCtx ctx = NewCtx(s);
            var exception = Record.Exception(() => AiPricing.Apply(ctx));

            Assert.Null(exception);
            for (int seg = 0; seg < Dim.Segments; seg++)
                Assert.Equal(StartPrice, s.P[WorldState.IdxCMS(Ai1, emptyMarket, seg)]);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is AiPriceAdjusted a && a.Market == emptyMarket);
        }

        [Fact]
        public void TickRun_AdjustsSomeAiPrice_ButNeverThePlayers_WithinFortyTicks()
        {
            WorldState s = NewGameWorld.Create(20260827L, Difficulty.Standard);
            Money playerPriceInitial = s.P[WorldState.IdxCMS(Player, Market0, 0)];
            bool anyAiAdjusted = false;

            for (int t = 0; t < 40; t++)
            {
                TickResult r = Tick.Run(s, Array.Empty<ICommand>());
                s = r.Next;
                if (r.Events.Any(e => e is AiPriceAdjusted a && a.Company.Value != Player + 1))
                    anyAiAdjusted = true;
                Assert.DoesNotContain(r.Events, e => e is AiPriceAdjusted a && a.Company.Value == Player + 1);
            }

            Assert.Equal(playerPriceInitial, s.P[WorldState.IdxCMS(Player, Market0, 0)]);
            Assert.True(anyAiAdjusted, "40 ティック以内に AI の料金調整が 1 度も発火しなかった（既定シード）");
        }

        // ── 可変費用の床 ────────────────────────────────────────────────

        [Theory]
        [InlineData(400, 5_604L)]    // 5,346 ÷ (1 − 0.006 − 0.04) = 5,603.77
        [InlineData(0, 5_379L)]      // 5,346 ÷ 0.994 = 5,378.27
        [InlineData(1_000, 5_980L)]  // 5,346 ÷ 0.894 = 5,979.87
        [InlineData(9_939, 53_460_000L)] // 分母 1bp
        public void Floor_FollowsFormula(long adBps, long expected)
        {
            WorldState s = MinimalWorld();
            s.AdBudget[Ai1] = new Money(adBps);
            Assert.True(BusinessEconomy.TryVariableCostFloor(s, Ai1, out Money floor));
            Assert.Equal(new Money(expected), floor);
        }

        [Theory]
        [InlineData(9_940)]
        [InlineData(10_000)]
        public void Floor_Undefined_WhenDenominatorIsNotPositive(long adBps)
        {
            WorldState s = MinimalWorld();
            s.AdBudget[Ai1] = new Money(adBps);
            Assert.False(BusinessEconomy.TryVariableCostFloor(s, Ai1, out _));
        }

        [Fact]
        public void Apply_DoesNotCut_WhenFloorIsUndefined()
        {
            WorldState s = FourCompanyWorld();
            s.AdBudget[Ai1] = new Money(9_940);
            AiPricing.Apply(NewCtx(s));
            for (int seg = 0; seg < Dim.Segments; seg++)
                Assert.Equal(StartPrice, s.P[WorldState.IdxCMS(Ai1, Market0, seg)]);
        }

        /// <summary>実際の加入者数（6 万人）の会社で、床の価格の売上が記帳される可変費用を丸めの範囲で下回らない。</summary>
        [Fact]
        public void Floor_CoversRecordedVariableCost_AtRealisticSubscriberCount()
        {
            WorldState s = MinimalWorld();
            for (int seg = 0; seg < Dim.Segments; seg++) SetSubs(s, Ai1, Market0, seg, 20_000);
            Assert.True(BusinessEconomy.TryVariableCostFloor(s, Ai1, out Money floor));   // 規模の経済の係数は n=6 万で決まる
            Money revenue = Money.Zero;
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                s.P[WorldState.IdxCMS(Ai1, Market0, seg)] = floor;
                revenue += floor * 20_000;
            }
            Money cost = AuctionBidding.CashOpexPerTick(s, Ai1);   // P02+P05+P04+P23（設備・免許なし）
            long margin = revenue.Raw - cost.Raw;
            Assert.True(margin >= -3, $"floor 売上 − 可変費用 = {margin}");
            Money revBelow = Money.Zero;
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                s.P[WorldState.IdxCMS(Ai1, Market0, seg)] = floor - new Money(1);
                revBelow += (floor - new Money(1)) * 20_000;
            }
            Assert.True(revBelow.Raw - AuctionBidding.CashOpexPerTick(s, Ai1).Raw < 0);
        }

        /// <summary>
        /// 床が目標より上にある世界: Ai1 のシェア 8%・当期の約定返済を加入者 1 人 6,000 ほどに置き、
        /// 床（可変費用＋固定の出費）が利益最大の値より高い。値下げは床で止まる。
        /// </summary>
        private static WorldState FloorAboveTargetWorld(out Money floor)
        {
            WorldState s = MinimalWorld();
            for (int seg = 0; seg < Dim.Segments; seg++)
            {
                SetSubs(s, Player, Market0, seg, 700_000);
                SetSubs(s, Ai1, Market0, seg, 100_000);
                SetSubs(s, Ai2, Market0, seg, 100_000);
                SetSubs(s, Ai3, Market0, seg, 100_000);
            }
            SetPopulation(s);
            s.DebtSchedule[Ai1 * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)] = new Money(1_800_000_000L);
            Assert.True(BusinessEconomy.TryAiPriceFloor(s, Ai1, out floor));
            for (int seg = 0; seg < Dim.Segments; seg++)
                Assert.True(Target(s, seg) < floor, "前提: 目標が床より下");
            return s;
        }

        [Fact]
        public void Apply_StopsExactlyAtFloor_AndStaysThere()
        {
            WorldState s = FloorAboveTargetWorld(out Money floor);
            int idx = WorldState.IdxCMS(Ai1, Market0, 0);
            s.P[idx] = floor + new Money(1);
            TickCtx c1 = NewCtx(s);
            AiPricing.Apply(c1);
            Assert.Equal(floor, s.P[idx]);
            Assert.Single(c1.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Ai1 + 1 && a.Segment == 0);

            TickCtx c2 = NewCtx(s);
            AiPricing.Apply(c2);
            Assert.Equal(floor, s.P[idx]);
            Assert.DoesNotContain(c2.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Ai1 + 1 && a.Segment == 0);
        }

        [Fact]
        public void Apply_StopsAtFloor_WhenClampWouldCrossIt()
        {
            WorldState s = FloorAboveTargetWorld(out Money floor);
            int idx = WorldState.IdxCMS(Ai1, Market0, 0);
            s.P[idx] = floor + new Money(96);                  // 3% 下げなら床を割る
            AiPricing.Apply(NewCtx(s));
            Assert.Equal(floor, s.P[idx]);
        }

        [Fact]
        public void Apply_KeepsPriceAlreadyBelowFloor_WhenCutting()
        {
            WorldState s = FloorAboveTargetWorld(out Money floor);
            int idx = WorldState.IdxCMS(Ai1, Market0, 2);
            Assert.True(Target(s, 2) < floor - new Money(10));
            s.P[idx] = floor - new Money(10);                  // 目標 < 今 < 床
            TickCtx ctx = NewCtx(s);
            AiPricing.Apply(ctx);
            Assert.Equal(floor - new Money(10), s.P[idx]);     // 下げない・引き上げもしない
            Assert.DoesNotContain(ctx.Ev.Items, e => e is AiPriceAdjusted a && a.Company.Value == Ai1 + 1 && a.Segment == 2);
        }

        [Fact]
        public void Apply_RaisesPriceBelowTarget_EvenBelowFloor()
        {
            WorldState s = FourCompanyWorld();
            int idx = WorldState.IdxCMS(Ai1, Market0, 0);
            s.P[idx] = new Money(5_000);                       // 目標より下なら床と関係なく上げる
            (Money exp, _, bool skipped) = Expected(s, Ai1, Market0, 0);
            Assert.False(skipped);
            Assert.Equal(new Money(5_150), exp);              // +3%
            AiPricing.Apply(NewCtx(s));
            Assert.Equal(exp, s.P[idx]);
        }

        [Fact]
        public void Apply_MatchesExpected_ForCellsNearFloor()
        {
            WorldState s = FloorAboveTargetWorld(out Money floor0);
            long[] starts = { floor0.Raw + 1, floor0.Raw + 300, floor0.Raw + 900 };
            for (int seg = 0; seg < Dim.Segments; seg++)
                s.P[WorldState.IdxCMS(Ai1, Market0, seg)] = new Money(starts[seg]);
            var exp = new Money[Dim.Segments];
            for (int seg = 0; seg < Dim.Segments; seg++)
                exp[seg] = Expected(s, Ai1, Market0, seg).newPrice;
            AiPricing.Apply(NewCtx(s));
            for (int seg = 0; seg < Dim.Segments; seg++)
                Assert.Equal(exp[seg], s.P[WorldState.IdxCMS(Ai1, Market0, seg)]);
        }

        private static (long hash, long[] prices, int cuts, int belowFloorByAi, int belowFloorAfterCap) RunFortyTicks()
        {
            WorldState s = NewGameWorld.Create(20260827L, Difficulty.Standard);
            int cuts = 0, belowAi = 0, belowCap = 0;
            long h = 17;
            for (int t = 0; t < 40; t++)
            {
                TickResult r = Tick.Run(s, Array.Empty<ICommand>());
                foreach (var e in r.Events)
                {
                    if (e is not AiPriceAdjusted a || a.NewPrice >= a.OldPrice) continue;
                    cuts++;
                    int c = a.Company.Value - 1;
                    Assert.True(BusinessEconomy.TryVariableCostFloor(r.Next, c, out Money floor));
                    if (a.NewPrice < Money.Min(a.OldPrice, floor)) belowAi++;
                    // PriceCapRules が後から下げて床を割ったセルは AI 由来と分けて数える。
                    if (r.Next.P[WorldState.IdxCMS(c, a.Market, a.Segment)] < Money.Min(a.OldPrice, floor)) belowCap++;
                }
                s = r.Next;
                foreach (Money p in s.P) h = unchecked(h * 1_000_003 + p.Raw);
            }
            return (h, s.P.Select(p => p.Raw).ToArray(), cuts, belowAi, belowCap);
        }

        [Fact]
        public void TickRun_NoAiCutBreaksFloor_AndIsDeterministic()
        {
            var r1 = RunFortyTicks();
            var r2 = RunFortyTicks();
            _out.WriteLine($"cuts={r1.cuts} belowFloorByAi={r1.belowFloorByAi} belowFloorAfterCap={r1.belowFloorAfterCap}");
            Assert.Equal(0, r1.belowFloorByAi);
            Assert.Equal(r1.hash, r2.hash);
            Assert.Equal(r1.prices, r2.prices);
        }
    }
}

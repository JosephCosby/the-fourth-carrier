using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class BL9521PriceCapTests
    {
        private readonly ITestOutputHelper _o;
        public BL9521PriceCapTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260828;
        private const int Market0 = 0;
        private static readonly int RegSeg = PriceCapRules.RegulatedSegment;

        private static WorldState World(long seed, Regime regime)
        {
            WorldState s = M3Fixture.New(seed);
            s.Regime = regime;
            return s;
        }

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds };

        private static bool RejectedWith(TickCtx ctx, ReasonCode rc)
        {
            foreach (Rejection r in ctx.Rejected) if (r.Reason == rc) return true;
            return false;
        }

        // ══════════════════════ 述語の単体検査（`PriceCapRules.IsPriceAllowed`） ══════════════════════

        /// <summary>上限ちょうどは許可・1 CU 超過は拒否（境界の両側）。</summary>
        [Fact]
        public void IsPriceAllowed_AtCap_Allowed_OneOver_Rejected()
        {
            WorldState s = World(Seed, Regime.SOC);   // φ_price = 1.10
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();

            Money cap = PriceCapRules.Cap(s, p, Market0);
            Assert.True(cap.Raw > 0);

            Assert.True(PriceCapRules.IsPriceAllowed(s, p, Market0, RegSeg, cap));
            Assert.False(PriceCapRules.IsPriceAllowed(s, p, Market0, RegSeg, new Money(cap.Raw + 1)));
        }

        /// <summary>LIB レジームは上限そのものが無い（`φ_price = NoPriceCap`）——常に許可。</summary>
        [Fact]
        public void IsPriceAllowed_LibRegime_NoCap_AlwaysAllowed()
        {
            WorldState s = World(Seed, Regime.LIB);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();

            Assert.True(PriceCapRules.IsPriceAllowed(s, p, Market0, RegSeg, new Money(long.MaxValue / 2)));
        }

        /// <summary>規制対象セグメント（`Dim.Segments − 1`）以外は上限の対象外。</summary>
        [Fact]
        public void IsPriceAllowed_NonRegulatedSegment_AlwaysAllowed()
        {
            WorldState s = World(Seed, Regime.IND);
            const int otherSeg = 0;
            Assert.NotEqual(PriceCapRules.RegulatedSegment, otherSeg);
            LawParams p = M3Fixture.P();

            Assert.True(PriceCapRules.IsPriceAllowed(s, p, Market0, otherSeg, new Money(long.MaxValue / 2)));
        }

        /// <summary>REG-1 の ARPU_ref は auction.md §2.5.1b の規制ベンチマーク（X-2）: 自社の料金と加入者を動かしても
        /// 上限は動かず、規制セグメントの加入者が 0 の市場にも同じ上限が掛かる（f68e #8）。</summary>
        [Fact]
        public void Cap_IsTheAuctionBenchmark_IgnoresPlayerPriceAndSubscribers()
        {
            WorldState s = World(Seed, Regime.SOC);
            LawParams p = M3Fixture.P();
            Money before = PriceCapRules.Cap(s, p, Market0);
            Assert.Equal(Round.Floor(Carrier.Core.Politics.AuctionValuation.ArpuRef(s), p.PhiPrice(Regime.SOC), Scale.Bp).Raw, before.Raw);

            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int k = WorldState.IdxCMS(0, m, g);
                    s.P[k] = new Money(999_999_999L);
                    s.SubN[k] = 0;
                }
            Assert.Equal(before.Raw, PriceCapRules.Cap(s, p, Market0).Raw);
            Assert.True(PriceCapRules.IsPriceAllowed(s, p, Market0, RegSeg, before));
            Assert.False(PriceCapRules.IsPriceAllowed(s, p, Market0, RegSeg, new Money(before.Raw + 1)));
        }

        // ══════════════════════ `SetPlanPrice`（C-03）T1 拒否（REG-1） ══════════════════════

        /// <summary>上限超過の `SetPlanPrice` は観測可能に拒否され、価格（状態）が動かないこと。</summary>
        [Fact]
        public void SetPlanPrice_AboveCap_IsObservablyRejected_StateUnchanged()
        {
            WorldState s = World(Seed, Regime.IND);   // φ_price = 1.35
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();
            Money cap = PriceCapRules.Cap(s, p, Market0);
            Money before = s.P[k];

            TickCtx ctx = BareCtx(s, new SetPlanPrice(M3Fixture.Id(s, 0), Market0, RegSeg, new Money(cap.Raw + 1)));
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.PriceAboveRegulatedCap));
            Assert.Equal(before.Raw, s.P[k].Raw);
        }

        /// <summary>上限以下の `SetPlanPrice` は受理され、実際に反映されること。</summary>
        [Fact]
        public void SetPlanPrice_AtOrBelowCap_IsAccepted()
        {
            WorldState s = World(Seed, Regime.IND);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();
            Money cap = PriceCapRules.Cap(s, p, Market0);

            TickCtx ctx = BareCtx(s, new SetPlanPrice(M3Fixture.Id(s, 0), Market0, RegSeg, cap));
            Tick.T1_ApplyCommands(ctx);

            Assert.False(RejectedWith(ctx, ReasonCode.NotEligible));
            Assert.Equal(cap.Raw, s.P[k].Raw);
        }

        /// <summary>レジーム SOC。
        /// 規制セグメントの契約者が 0 の市場でも上限は同じ（基準は全国の他社から作る）。</summary>
        [Fact]
        public void SetPlanPrice_NoSubscribersInRegulatedSegment_StillGatedByTheSameCap()
        {
            WorldState s = World(Seed, Regime.SOC);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 0;
            Money cap = PriceCapRules.Cap(s, M3Fixture.P(), Market0);

            TickCtx ok = BareCtx(s, new SetPlanPrice(M3Fixture.Id(s, 0), Market0, RegSeg, cap));
            Tick.T1_ApplyCommands(ok);
            Assert.False(RejectedWith(ok, ReasonCode.PriceAboveRegulatedCap));
            Assert.Equal(cap.Raw, s.P[k].Raw);

            TickCtx ng = BareCtx(s, new SetPlanPrice(M3Fixture.Id(s, 0), Market0, RegSeg, new Money(cap.Raw + 1)));
            Tick.T1_ApplyCommands(ng);
            Assert.True(RejectedWith(ng, ReasonCode.PriceAboveRegulatedCap));
        }

        /// <summary>規制対象外セグメントへの `SetPlanPrice` は上限に一切拘束されない。</summary>
        [Fact]
        public void SetPlanPrice_NonRegulatedSegment_NeverGatedByCap()
        {
            WorldState s = World(Seed, Regime.IND);
            const int otherSeg = 0;
            var huge = new Money(1_000_000_000_000L);

            TickCtx ctx = BareCtx(s, new SetPlanPrice(M3Fixture.Id(s, 0), Market0, otherSeg, huge));
            Tick.T1_ApplyCommands(ctx);

            Assert.False(RejectedWith(ctx, ReasonCode.NotEligible));
            Assert.Equal(huge.Raw, s.P[WorldState.IdxCMS(0, Market0, otherSeg)].Raw);
        }

        // ══════════════════════ `PriceCapRules.Step`（REG-2 自動引き下げ） ══════════════════════

        /// <summary>
        /// 既存プラン（コマンドを経由しない直接書込み——AI 事業者の経路 `Economy.AiPricing` を模す）が
        /// 上限を超えている場合、`Step` を 1 回呼ぶだけで当該ティックのうちに上限まで引き下げられる。
        /// </summary>
        [Fact]
        public void Step_ExistingPriceAboveCap_IsClampedImmediately()
        {
            WorldState s = World(Seed, Regime.SOC);
            // 会社 1（他社）: 支配的な加入者数・低価格。会社 0（自社）: 上限を大きく超える価格。
            // 基準は他社だけの平均なので、自社の 50,000 は上限を押し上げない（X-2）。
            int k1 = WorldState.IdxCMS(1, Market0, RegSeg);
            s.SubN[k1] = 10_000;
            s.P[k1] = new Money(1_000);
            int k0 = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k0] = 10;
            s.P[k0] = new Money(50_000);

            LawParams p = M3Fixture.P();
            Money capBefore = PriceCapRules.Cap(s, p, Market0);
            _o.WriteLine($"capBefore={capBefore.Raw}");
            Assert.True(capBefore.Raw > 0 && capBefore.Raw < 50_000, "前提: 会社0の価格が上限を上回っている");

            var ev = new EventBuffer();
            PriceCapRules.Step(s, p, ev);

            Assert.Equal(capBefore.Raw, s.P[k0].Raw);
            Assert.Equal(1_000, s.P[k1].Raw);   // 上限内の会社1は据え置き
        }

        /// <summary>
        /// ★**契約面の主張**★ 猶予 4 ティックの枠内で確実に上限へ収束する（即時クランプは
        /// 猶予 4 ティックより早く収束する方向の逸脱であり、この主張と矛盾しない）。
        /// </summary>
        [Fact]
        public void Step_ConvergesWithinTheFourTickGracePeriod()
        {
            WorldState s = World(Seed, Regime.SOC);
            int k1 = WorldState.IdxCMS(1, Market0, RegSeg);
            s.SubN[k1] = 10_000;
            s.P[k1] = new Money(1_000);
            int k0 = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k0] = 10;
            s.P[k0] = new Money(50_000);
            LawParams p = M3Fixture.P();
            var ev = new EventBuffer();

            for (int t = 0; t < 4; t++) PriceCapRules.Step(s, p, ev);   // 正本の猶予枠 = 4 ティック

            Money capNow = PriceCapRules.Cap(s, p, Market0);
            Assert.True(s.P[k0].Raw <= capNow.Raw, "4 ティック以内（実装は 1 ティック目）に上限以下へ収束するはず");
        }

        /// <summary>LIB レジーム（上限が存在しない）では `Step` は何も動かさない。</summary>
        [Fact]
        public void Step_LibRegime_NoCapExists_NeverClamps()
        {
            WorldState s = World(Seed, Regime.LIB);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000_000_000L);
            LawParams p = M3Fixture.P();

            var ev = new EventBuffer();
            PriceCapRules.Step(s, p, ev);

            Assert.Equal(1_000_000_000L, s.P[k].Raw);
        }

        /// <summary>加入者 0 の市場の上限超えの料金も `Step` が上限まで下げる。</summary>
        [Fact]
        public void Step_NoSubscribersInRegulatedSegment_StillClampsToCap()
        {
            WorldState s = World(Seed, Regime.IND);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 0;
            s.P[k] = new Money(999_999_999L);
            LawParams p = M3Fixture.P();

            PriceCapRules.Step(s, p, new EventBuffer());

            Assert.Equal(PriceCapRules.Cap(s, p, Market0).Raw, s.P[k].Raw);
        }

        // ══════════════════════ 結線の陽性対照（出荷パイプライン） ══════════════════════

        /// <summary>
        /// ★**陽性対照**★ `Tick.T1_ApplyCommands` の結線行（REG-1 の判定）が
        /// **出荷経路（`Tick.Run`。T0〜T18 フル実走）**でも実際に発火すること。
        /// </summary>
        [Fact]
        public void Wiring_SetPlanPrice_RejectionFiresOnTheShippedPipeline()
        {
            WorldState s = World(Seed, Regime.IND);
            int k = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k] = 1_000;
            s.P[k] = new Money(1_000);
            LawParams p = M3Fixture.P();
            Money cap = PriceCapRules.Cap(s, p, Market0);

            TickResult res = Tick.Run(s,
                new ICommand[] { new SetPlanPrice(M3Fixture.Id(s, 0), Market0, RegSeg, new Money(cap.Raw + 1)) },
                verificationHook: null);

            Assert.Contains(res.Rejected, r => r.Reason == ReasonCode.PriceAboveRegulatedCap && r.Detail.Contains("REG-1"));
        }

        [Fact]
        public void Wiring_PriceCapRulesStep_RejectsBypassingCommands_OnTheShippedPipeline()
        {
            WorldState s = World(Seed, Regime.SOC);
            int k1 = WorldState.IdxCMS(1, Market0, RegSeg);
            s.SubN[k1] = 10_000;
            s.P[k1] = new Money(1_000);
            int k0 = WorldState.IdxCMS(0, Market0, RegSeg);
            s.SubN[k0] = 10;
            s.P[k0] = new Money(50_000);   // コマンドを経由しない直書き

            TickResult res = Tick.Run(s, System.Array.Empty<ICommand>(), verificationHook: null);

            Assert.True(res.Next.P[k0].Raw < 50_000,
                "Tick.Run 経由で LawModule.StepT6 → PriceCapRules.Step が発火し、上限超過が是正されるはず");
        }
    }
}

using System;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class BL9522UsoWithdrawalTests
    {
        private readonly ITestOutputHelper _o;
        public BL9522UsoWithdrawalTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260828;

        private static TickCtx BareCtx(WorldState s, params ICommand[] cmds)
            => new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer(), Commands = cmds, OpeningPool = s.Pool };

        private static bool RejectedWith(TickCtx ctx, ReasonCode rc)
        {
            foreach (Rejection r in ctx.Rejected) if (r.Reason == rc) return true;
            return false;
        }

        private static bool HasUsoBreach(EventBuffer ev)
        {
            for (int i = 0; i < ev.Items.Count; i++) if (ev.Items[i] is LawEvent.UsoBreach) return true;
            return false;
        }

        /// <summary>
        /// USO 指定・免許保有・ちょうど 60%（`NetworkPhysics.RequiredEquipRawFor` の D2_44 性質
        /// `Coverage(RequiredEquipRawFor(C)) ≥ C` により `covBefore ≥ 60%` を保証）の局面を
        /// 会社 0（プレイヤー）・gen 0 に組み立てる。
        /// </summary>
        private static (WorldState s, LawParams p, int market, long bookAt60) DesignatedWorldAt60Pct(long seed)
        {
            WorldState s = M3Fixture.New(seed);
            s.Regime = Regime.SOC;             // n_USO > 0
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);              // 全社に免許（REG-8 は免許保有を要求）
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 100 * (m + 1));
                M3Fixture.SetPrice(s, 0, m, 10);
            }
            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int market = -1;
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) { market = m; break; }
            if (market < 0) throw new InvalidOperationException("前提: 少なくとも1市場がUSO指定される");

            Fx sixtyPct = LicenseRules.BpToFx(LawParams.UsoMinCoverageBp);
            long book = NetworkPhysics.RequiredEquipRawFor(sixtyPct.Raw, market);
            M3Fixture.SetEquip(s, 0, market, 0, book, book);
            s.Pool = new Money(1_000_000_000_000_000L);   // 十分なプール（枠で失敗させない）
            return (s, p, market, book);
        }

        // ══════════════════════ 述語の単体検査（`UsoRules.IsWithdrawalBlocked`） ══════════════════════

        /// <summary>境界を跨ぐ注文（60% ちょうど → 全量売却で 0%）は拒否される。</summary>
        [Fact]
        public void IsWithdrawalBlocked_CrossingTheThreshold_IsBlocked()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            Assert.True(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(book)));
        }

        [Fact]
        public void IsWithdrawalBlocked_StayingAtOrAboveMinimum_IsNotBlocked()
        {
            (WorldState s, LawParams p, int m, long _) = DesignatedWorldAt60Pct(Seed);
            long fullBook = NetworkPhysics.RequiredEquipRawFor(Fx.One.Raw, m);   // 100% 分
            M3Fixture.SetEquip(s, 0, m, 0, fullBook, fullBook);
            long tenPct = fullBook / 10;                                        // 売却後も 90%

            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(tenPct)));
        }

        /// <summary>
        /// ★**crossing-only の正当化根拠**★ 既に 60% を割り込んでいる状態からの追加売却は、
        /// 受理段階のゲート（`IsWithdrawalBlocked`）では拒否されない——その代わり、
        /// 割り込み状態が 2 ティック継続すると `UsoRules.Step` が `LawEvent.UsoBreach`
        /// （§4.4 制裁ラダーへの入口）を発火させる。REG-8 の条文自身が「既に割り込んでいる状態」を
        /// 制裁ラダーという別の執行系統に委ねていることの直接証拠。
        /// </summary>
        [Fact]
        public void IsWithdrawalBlocked_AlreadyBelowMinimum_GateDoesNotBlock_ButStepEventuallyFlagsBreach()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            long halfBook = book / 2;
            M3Fixture.SetEquip(s, 0, m, 0, halfBook, halfBook);   // 既に 60% 未満（30% 相当）
            M3Fixture.SetCovBp(s, 0, m, 3000);

            // ゲート自体は拒否しない（crossing-only。既に割込み済みであり「跨いで」いない）。
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(1)));

            // **`#96 uso_breach_since` は 0 を「違反なし」の標識に使う（F-27・`Regulation.cs` doc）。**
            // t=0 に始まった違反は「未設定」と区別できず 1 ティック遅れて計時される——
            // 正本どおりの標識のため、本検査は t ≥ 1 から開始する（F-27 の「検査は t≥1 で行う」規約）。
            s.Tick = new TickIndex(1);

            // 制裁ラダー側の入口（2 ティック継続で UsoBreach）が働くことを確認する。
            var ev = new EventBuffer();
            UsoRules.Step(s, p, ev);                                    // 違反開始ティック（#96 セット）
            s.Tick = new TickIndex(s.Tick.Value + 1);
            UsoRules.Step(s, p, ev);                                    // 継続 1 ティック目（まだ未達）
            bool breachAtOneTick = HasUsoBreach(ev);
            s.Tick = new TickIndex(s.Tick.Value + 1);
            UsoRules.Step(s, p, ev);                                    // 継続 2 ティック目（REG-8 の閾値）
            bool breachAtTwoTicks = HasUsoBreach(ev);

            _o.WriteLine($"1 ティック目 breach={breachAtOneTick} ／ 2 ティック目 breach={breachAtTwoTicks}");
            Assert.False(breachAtOneTick, "2 ティック継続の閾値に達する前に発火してはならない");
            Assert.True(breachAtTwoTicks, "2 ティック継続後は UsoBreach が発火するはず（制裁ラダーの入口）");
        }

        /// <summary>非指定マーケットは免許保有・売却量に関わらず一切ブロックしない。</summary>
        [Fact]
        public void IsWithdrawalBlocked_NotDesignatedMarket_NeverBlocks()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int other = -1;
            for (int mm = 0; mm < Dim.Markets; mm++) if (!designated[mm]) { other = mm; break; }
            Assert.True(other >= 0, "前提: 非指定市場が少なくとも1つ存在する");

            M3Fixture.SetEquip(s, 0, other, 0, book, book);
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, other, 0, new Money(book)));
        }

        /// <summary>免許を保有しない会社は USO 指定マーケットでもブロックされない（REG-7/REG-8 は免許保有者のみに課される義務）。</summary>
        [Fact]
        public void IsWithdrawalBlocked_NoActiveLicense_NeverBlocks()
        {
            WorldState s = M3Fixture.New(Seed);
            s.Regime = Regime.SOC;
            LawParams p = M3Fixture.P();
            // `M3Fixture.GrantAll` を呼ばない ＝ 免許無し。
            for (int m = 0; m < Dim.Markets; m++)
            {
                M3Fixture.SetSubs(s, 0, m, 100 * (m + 1));
                M3Fixture.SetPrice(s, 0, m, 10);
            }
            Span<bool> designated = stackalloc bool[Dim.Markets];
            UsoRules.Designate(s, p, designated);
            int market = -1;
            for (int m = 0; m < Dim.Markets; m++) if (designated[m]) { market = m; break; }
            Assert.True(market >= 0);

            long book = NetworkPhysics.RequiredEquipRawFor(LicenseRules.BpToFx(LawParams.UsoMinCoverageBp).Raw, market);
            M3Fixture.SetEquip(s, 0, market, 0, book, book);

            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, market, 0, new Money(book)));
        }

        /// <summary>範囲外の `market`／`gen` は新しい例外源にしない（「ブロックしない」に倒す）。</summary>
        [Fact]
        public void IsWithdrawalBlocked_OutOfRangeMarketOrGen_ReturnsFalse_DoesNotThrow()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, -1, 0, new Money(book)));
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, Dim.Markets, 0, new Money(book)));
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, -1, new Money(book)));
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, Dim.Gens, new Money(book)));
        }

        // ══════════════════════ `SellEquipment`（C-02）T1 拒否 ══════════════════════

        /// <summary>境界を跨ぐ売却注文は観測可能に拒否され、状態（`s.Equip`）が動かないこと。</summary>
        [Fact]
        public void SellEquipment_CrossingBelow60Percent_IsObservablyRejected_StateUnchanged()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            Money before = s.Equip[WorldState.IdxCMG(0, m, 0)];

            TickCtx ctx = BareCtx(s, new SellEquipment(M3Fixture.Id(s, 0), m, 0, new Money(book)));
            Tick.T1_ApplyCommands(ctx);

            Assert.True(RejectedWith(ctx, ReasonCode.UsoWithdrawalBlocked));
            Assert.Equal(before.Raw, s.Equip[WorldState.IdxCMG(0, m, 0)].Raw);
        }

        /// <summary>60% を維持する売却注文は受理され、実際に約定すること（プールが十分なとき）。</summary>
        [Fact]
        public void SellEquipment_StayingAtOrAbove60Percent_IsAccepted()
        {
            (WorldState s, LawParams p, int m, long _) = DesignatedWorldAt60Pct(Seed);
            long fullBook = NetworkPhysics.RequiredEquipRawFor(Fx.One.Raw, m);
            M3Fixture.SetEquip(s, 0, m, 0, fullBook, fullBook);
            long tenPct = fullBook / 10;

            TickCtx ctx = BareCtx(s, new SellEquipment(M3Fixture.Id(s, 0), m, 0, new Money(tenPct)));
            Tick.T1_ApplyCommands(ctx);

            Assert.False(RejectedWith(ctx, ReasonCode.NotEligible));
            Assert.True(s.Equip[WorldState.IdxCMG(0, m, 0)].Raw < fullBook, "売却が実際に約定しているはず");
        }

        // ══════════════════════ `ApplySellEquipmentToPool` 多重防御 ══════════════════════

        /// <summary>受理段階を経由せず直接呼んでも、境界を跨ぐ売却は状態を動かさない（多重防御）。</summary>
        [Fact]
        public void ApplySellEquipmentToPool_CrossingBelow60Percent_ReturnsZero_DirectCall()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);
            Money before = s.Equip[WorldState.IdxCMG(0, m, 0)];

            Money proceeds = BusinessEconomy.ApplySellEquipmentToPool(s, new LedgerBuffer(), 0, m, 0, new Money(book));

            Assert.Equal(0, proceeds.Raw);
            Assert.Equal(before.Raw, s.Equip[WorldState.IdxCMG(0, m, 0)].Raw);
        }

        // ══════════════════════ 結線の陽性対照（出荷パイプライン） ══════════════════════

        /// <summary>
        /// ★**陽性対照**★ `Tick.T1_ApplyCommands` の結線行（REG-8 の判定）が
        /// **出荷経路（`Tick.Run`。T0〜T18 フル実走）**でも実際に発火すること。
        /// </summary>
        [Fact]
        public void Wiring_SellEquipment_RejectionFiresOnTheShippedPipeline()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt60Pct(Seed);

            TickResult res = Tick.Run(s, new ICommand[] { new SellEquipment(M3Fixture.Id(s, 0), m, 0, new Money(book)) },
                                      verificationHook: null);

            Assert.Contains(res.Rejected, r => r.Reason == ReasonCode.UsoWithdrawalBlocked && r.Detail.Contains("REG-8"));
            Assert.Equal(book, res.Next.Equip[WorldState.IdxCMG(0, m, 0)].Raw);   // 状態不変
        }
    }
}

using System;
using Carrier.Core.Economy;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class Ki353WithdrawalPresenceLayerTests
    {
        private readonly ITestOutputHelper _o;
        public Ki353WithdrawalPresenceLayerTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260907;

        /// <summary>
        /// USO 指定・免許保有・ちょうど presence 閾値（5%）の局面を会社 0・gen 0 に組み立てる
        /// （60% 未満なので 60% 層はここではもう発火しない——第 2 層だけを単独に測る）。
        /// </summary>
        private static (WorldState s, LawParams p, int market, long bookAt5Pct) DesignatedWorldAt5Pct(long seed)
        {
            WorldState s = M3Fixture.New(seed);
            s.Regime = Regime.SOC;
            LawParams p = M3Fixture.P();
            M3Fixture.GrantAll(s);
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

            Fx fivePct = LicenseRules.BpToFx(PresenceRule.PresenceCovThresholdBp);
            long book = NetworkPhysics.RequiredEquipRawFor(fivePct.Raw, market);
            M3Fixture.SetEquip(s, 0, market, 0, book, book);
            s.Pool = new Money(1_000_000_000_000_000L);
            return (s, p, market, book);
        }

        /// <summary>★spawn 条件 (b) 前段★ 5% を跨いで割り込む売却（全量売却）は第 2 層で拒否される。</summary>
        [Fact]
        public void CrossingBelow5Percent_IsBlockedByTheSecondLayer()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt5Pct(Seed);
            Assert.True(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(book)));
        }

        /// <summary>
        /// ★spawn 条件 (b) 後段★ 5% 以上に留まる売却（60% 未満のままだが 5% は割らない）は
        /// 拒否されない——第 1 層（60%）はここでは最初から不成立（`wasOk` 偽）のため、
        /// 第 2 層だけを単独に測る。
        /// </summary>
        [Fact]
        public void StayingAtOrAbove5Percent_WhileAlreadyBelow60Percent_IsNotBlocked()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt5Pct(Seed);
            // 5% ちょうどの簿価を 2 倍にしておき（10% 相当）、5% 分だけ売っても 5% ちょうどに留まる注文を作る。
            long doubled = book * 2;
            M3Fixture.SetEquip(s, 0, m, 0, doubled, doubled);

            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(book)),
                "5%ちょうどに留まる売却まで拒否している——crossing-onlyの規律が壊れている");
        }

        /// <summary>
        /// **crossing-only の規律**: 既に 5% 未満の状態からの追加売却は第 2 層でも拒否しない
        /// （60% 層と同じ「跨ぐ注文のみ」——既に割り込んでいる状態は制裁ラダー側の執行に委ねる）。
        /// </summary>
        [Fact]
        public void AlreadyBelow5Percent_AdditionalSale_IsNotBlockedByTheSecondLayer()
        {
            (WorldState s, LawParams p, int m, long book) = DesignatedWorldAt5Pct(Seed);
            long halfBook = book / 2;                                   // 既に 5% 未満（2.5% 相当）
            M3Fixture.SetEquip(s, 0, m, 0, halfBook, halfBook);

            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(1)));
        }

        /// <summary>
        /// **本欠陥の再現そのもの**: 既に 60% を割り込んだ状態（第 1 層は不成立）から、
        /// 5% を跨ぐ大口売却で一気に抜けようとする注文——第 2 層が無ければ受理段階を素通りしていた。
        /// </summary>
        [Fact]
        public void ExploitScenario_AlreadyBelow60Percent_SellingThroughThe5PercentBoundary_IsNowBlocked()
        {
            (WorldState s, LawParams p, int m, long book5) = DesignatedWorldAt5Pct(Seed);
            // 60% 相当の簿価から出発する（第 1 層はここではもう成立しない前提を明示するため、
            // 一旦 5% の 3 倍＝15% 相当に置き、60% を割り込んだ「既に違反中」を模す）。
            long triple = book5 * 3;
            M3Fixture.SetEquip(s, 0, m, 0, triple, triple);
            Assert.False(UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(1)),
                "前提: 15%相当はまだ5%を割っていないので単独では拒否されない");

            // 一気に 5% を割る大口売却（15% → 2% 相当）。
            long sellDown = triple - (book5 * 40 / 100);   // 残りを5%の40%（=2%相当）まで落とす
            bool blocked = UsoRules.IsWithdrawalBlocked(s, p, 0, m, 0, new Money(sellDown));

            _o.WriteLine($"[KI-353 §1 第2層 実測] 15%相当→2%相当の売却 拒否={blocked}");
            Assert.True(blocked, "60%を跨がない大口売却が5%を跨いでも第2層が拒否しない——抜け穴が残っている");
        }
    }
}

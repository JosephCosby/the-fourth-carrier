using System;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M4StagedDisposalTests
    {
        private static readonly TradingParams TP = TradingParams.Default;
        private static readonly CapitalParams CP = CapitalParams.Default;

        // ════════════════════════════════════════════════════════════════════
        //  本番配線 —— `Tick.T13_StockAutoExec` を通した多ティック検査
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **本番経路で `PendingDisposal` が `0.02·S` ずつ（プール制約が無い場合）減っていくこと。**
        /// `M4SelfDealExploitTests` が削除前に報告していた「25 ティック経過しても 1 株も減らない」
        /// ギャップの解消を、同じ形（`M4PoolFixture.Step` を繰り返す）で実証する。
        /// 端数が出るよう `quota` の非整数倍を積み、最終ティックの部分約定と完了時のリセットも見る。
        /// </summary>
        [Fact]
        public void ProductionWiring_PendingDisposal_DecreasesByQuota_ThenCompletes()
        {
            WorldState s = M4PoolFixture.Create();
            long quota = DelistingGuard.StagedDisposalPerTick(s.S[0]);   // 0.02·1,000,000 = 20,000
            Assert.True(quota > 0);
            long pending = quota * 2 + quota / 2;                       // 端数付き（3 ティック目が部分約定）
            s.PendingDisposal = pending;
            s.DisposalDeadline = new TickIndex(s.Tick.Value + DelistingGuard.StagedDisposalDeadlineTicks);
            s.Pool = new Money(long.MaxValue / 8);                      // プールは潤沢（数量制約を主役にしない）

            long remaining = pending;
            for (int i = 0; i < 5 && remaining > 0; i++)
            {
                var (next, verify, _) = M4PoolFixture.Step(s);
                Assert.Empty(M4PoolFixture.FailedIdentities(verify));
                long expectedDelta = Math.Min(quota, remaining);
                long actualDelta = remaining - next.PendingDisposal;
                Assert.Equal(expectedDelta, actualDelta);
                remaining = next.PendingDisposal;
                s = next;
            }

            Assert.Equal(0, remaining);
            Assert.Equal(0, s.PendingDisposal);
            Assert.Null(s.DisposalDeadline);                            // 完了 → リセット（FR-866）
            Assert.True(s.CompaniesArr[0].Listed);                      // 上場は維持される
        }

        // ════════════════════════════════════════════════════════════════════
        //  プール枯渇 —— 消却も上場廃止も発生させない（FR-866）
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **プールが枯渇していても `PendingDisposal` は消滅せず、消却・上場廃止も発生しない。**
        /// `PoolBudget.ForTick(Money.Zero, …)` で枠 0 を直接構成する（本番の補充とは独立に、
        /// 「枯渇」という条件そのものを決定的に固定するため。§5.6.1 類型⑦の閉じ方の実証）。
        /// </summary>
        [Fact]
        public void PoolExhaustion_PendingDisposal_Persists_NoCancelNoDelisting_DeadlineExtends()
        {
            WorldState s = M4TradingFixture.Listed();
            long before = DelistingGuard.StagedDisposalPerTick(s.S[0]) * 5;
            s.PendingDisposal = before;
            s.DisposalDeadline = new TickIndex(CP.DisposalDeadline);
            long phiBefore = DelistingGuard.PhiBp(s, 0);
            var buf = new LedgerBuffer();

            for (int t = 0; t <= CP.DisposalDeadline + 5; t++)
            {
                var tick = new TickIndex(t);
                var budget = PoolEngine.PoolBudget.ForTick(Money.Zero, PoolParams.Default);   // 枯渇
                long n = CapitalActions.ApplyStagedDisposal(
                    s, buf, tick, in TP, in CP, CapitalActions.ConvexWalk, budget);
                Assert.Equal(0, n);                                     // 1 株も処分されない
                CapitalActions.ExtendDisposalDeadlineIfNeeded(s, tick, in CP);
            }

            Assert.Equal(before, s.PendingDisposal);                    // 処分待ちは維持される
            Assert.True(s.DisposalDeadline!.Value.Value > CP.DisposalDeadline,
                "期限が延長されていない —— 期限超過が上場廃止のトリガになってはならない（FR-866）");
            Assert.True(s.ListedSince.HasValue, "上場が維持されていない（ListedSince が失われた）");
            Assert.True(DelistingGuard.MeetsGuard(s, 0), "φ ≥ φ_min ガードが破れた（＝上場廃止条件に抵触）");
            Assert.Equal(phiBefore, DelistingGuard.PhiBp(s, 0));        // S・F^s に触れていない → φ 不変
        }

        // ════════════════════════════════════════════════════════════════════
        //  適用される機構 —— FR-813（インパクト）・FR-828(A)・FR-840/841(D)
        // ════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **FR-840/841(D)**: 基準価格は `min(R_t, P_t)` の不利側に `h_spread` のみを適用する
        /// （`d_iss` は §9.2 増資専用であり §9.6 には課さない。§8.2 の不利側適用表が §9.6 を
        /// 「株式を出す側」に含めていることの実装側の確認）。
        /// 本 fixture は `R_t = P_t`（履歴が単一値）になるよう構成してあるため、期待値は
        /// 手計算ではなく `CapitalActions.ApplySpread` を同じ引数で呼んで得る
        /// （実装の変数を二重化しない。テストが固定するのは「`d_iss` を含めない」という事実）。
        /// </summary>
        [Fact]
        public void BasePrice_IsAdverseSide_WithSpreadOnly_NoIssuanceDiscount()
        {
            WorldState s = M4TradingFixture.Listed();                  // S=1,000,000, P̂=1,000, R_t=1,000
            s.PendingDisposal = 10_000;                                 // < quota → 1 ティックで全量処分
            s.DisposalDeadline = new TickIndex(20);
            var buf = new LedgerBuffer();

            Money expectedBase = CapitalActions.ApplySpread(new Money(M4TradingFixture.PriceCu), TP.HSpreadBps, up: false);
            long n = CapitalActions.ApplyStagedDisposal(
                s, buf, new TickIndex(0), in TP, in CP, CapitalActions.ConvexWalk);   // budget なし（後方互換経路）
            Assert.Equal(10_000, n);

            Money expectedRcv = CapitalActions.RcvFor(
                M4TradingFixture.Listed(), 0, n, expectedBase, in TP, CapitalActions.ConvexWalk);
            // 実際に記帳された A-01 現金の増額脚と一致すること（`fs = F3`）
            Money postedCash = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Account == Account.A01_Cash && e.Fs == FsCode.F3) postedCash += e.Amount;
            }
            Assert.Equal(expectedRcv, postedCash);
            Assert.True(expectedRcv.Raw > 0);
        }

        /// <summary>
        /// **FR-813**: マーケットインパクトが効いている ＝ 受取総額が「基準価格 × 数量」の線形値を
        /// 下回る（§4.2 の凸性。売り方向は基準価格未満で約定する）。線形値と一致してしまうなら
        /// `impact` 引数が使われていない（インパクト無しの `NoImpact` と区別できない）。
        /// </summary>
        [Fact]
        public void Proceeds_AreBelowLinearValue_ImpactIsApplied()
        {
            WorldState s = M4TradingFixture.Listed();
            long big = DelistingGuard.StagedDisposalPerTick(s.S[0]);    // quota 一杯（インパクトが見える規模）
            s.PendingDisposal = big;
            s.DisposalDeadline = new TickIndex(20);
            var buf = new LedgerBuffer();

            long n = CapitalActions.ApplyStagedDisposal(
                s, buf, new TickIndex(0), in TP, in CP, CapitalActions.ConvexWalk);
            Assert.True(n > 0);

            Money postedCash = Money.Zero;
            for (int i = 0; i < buf.Count; i++)
            {
                JournalEntry e = buf.At(i);
                if (e.Account == Account.A01_Cash && e.Fs == FsCode.F3) postedCash += e.Amount;
            }
            Money basePrice = CapitalActions.ApplySpread(new Money(M4TradingFixture.PriceCu), TP.HSpreadBps, up: false);
            Money linear = new Money(checked(basePrice.Raw * n));
            Assert.True(postedCash.Raw < linear.Raw,
                $"インパクトが効いていない: 受取={postedCash.Raw} 線形値={linear.Raw}");
        }

        /// <summary>
        /// **FR-828(A)**: `TradeKind.A6` として記録され、`W` 以内の反対売買（自社株買い相当）と
        /// 突き合わされて実現差益が全額没収される。§7.4 の決定（強制売出しを没収対象に含める）の実装確認。
        /// </summary>
        [Fact]
        public void ShortSwing_A6_IsRecorded_AndForfeitedAgainstNearbyBuy()
        {
            WorldState s = M4TradingFixture.Listed();
            s.PendingDisposal = 10_000;
            s.DisposalDeadline = new TickIndex(20);
            var buf = new LedgerBuffer();

            long n = CapitalActions.ApplyStagedDisposal(
                s, buf, new TickIndex(0), in TP, in CP, CapitalActions.ConvexWalk);
            Assert.True(n > 0);

            // A6（売り）が記録されていること
            bool hasA6 = false;
            Money sellUnit = Money.Zero;
            for (int i = 0; i < s.TradeLog.Count; i++)
                if (s.TradeLog[i].Kind == TradeKind.A6) { hasA6 = true; sellUnit = s.TradeLog[i].UnitPrice; }
            Assert.True(hasA6, "段階的売出しが A6 として trade_log に記録されていない（FR-828 の対象取引表）");

            // `W` 以内・より安い自社株買い（A7）を人為的に構成し、突合で没収されることを見る
            TradingShortSwing.Record(s, new TickIndex(1), TradeKind.A7, M4TradingFixture.Id(s, 0),
                n, new Money(sellUnit.Raw - 1));

            Money forfeit = TradingShortSwing.SettleTick(s, buf, M4TradingFixture.Id(s, 0), new TickIndex(1), in TP);
            Assert.True(forfeit.Raw > 0, "A6 と A7 の往復が没収されない —— §7.4 の対象化が効いていない");
        }

        // ════════════════════════════════════════════════════════════════════
        //  防御的境界
        // ════════════════════════════════════════════════════════════════════

        [Fact]
        public void NoPendingDisposal_IsNoOp()
        {
            WorldState s = M4TradingFixture.Listed();
            s.PendingDisposal = 0;
            var buf = new LedgerBuffer();
            long n = CapitalActions.ApplyStagedDisposal(
                s, buf, new TickIndex(0), in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(0, n);
            Assert.Equal(0, buf.Count);
        }

        /// <summary>上場前は執行しない（`R_t`／`P_t` が未定義。FR-704 と同じ理由）。</summary>
        [Fact]
        public void NotListed_IsNoOp()
        {
            WorldState s = M4TradingFixture.Unlisted();
            s.PendingDisposal = 10_000;
            var buf = new LedgerBuffer();
            long n = CapitalActions.ApplyStagedDisposal(
                s, buf, new TickIndex(0), in TP, in CP, CapitalActions.ConvexWalk);
            Assert.Equal(0, n);
            Assert.Equal(0, buf.Count);
        }
    }
}

using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class IpoApplicationExpiryTests
    {
        private static readonly CapitalParams CP = CapitalParams.Default;
        private static readonly IpoParams IP = IpoParams.Default;
        private static EntityId Player => new EntityId(1);

        /// <summary>
        /// **`IpoWiring.StepT13` だけを直接叩く最小ハーネス。**
        ///
        /// `StepT13` は `Pool^K` を引数で受ける（`WorldState` から導出しない）ため、
        /// **`Money.Zero` を渡すことで `IPO-2`（`n·P_IPO ≤ ω_IPO·Pool^K`）を恒久的に不成立にできる。**
        /// これにより「上場条件が整うより先に失効するかどうか」という失効タイミングだけを、
        /// 執行成立という別要因を排して単独で測れる（`M4PoolFixture.WhyNotListed` と同じ
        /// 直接呼び出しの規律）。
        /// </summary>
        private static TickCtx RunStepT13Only(WorldState s, int tick, TickIndex applyTick, long nIpo)
        {
            s.Tick = new TickIndex(tick);
            s.IpoApplyTick = applyTick;
            s.IpoShares = nIpo;
            TickCtx ctx = M4PoolFixture.BareCtx(s);
            IpoWiring.StepT13(ctx, Money.Zero, in CP, in IP);
            return ctx;
        }

        private static WorldState Base(long seed) => M4PoolFixture.UnlistedWorld(seed);

        private static long NIpo(WorldState s) => IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;

        /// <summary>
        /// プール履歴を暖機させる（`t &lt; K` のあいだリングに 0 が残ると `Pool^K` が過小になり、
        /// `Propose` が `PoolTooThinAtApplication` で拒否する）。`M4StateCloseTests.WarmUp` と同じ規律。
        /// </summary>
        private static WorldState WarmUp(WorldState s, int ticks = 5)
        {
            for (int i = 0; i < ticks; i++)
            {
                var r = M4PoolFixture.Step(s);
                Assert.True(r.Verify.Ok, r.Verify.ToString());
                s = r.Next;
            }
            return s;
        }

        // ══════════════════════════════════════════════════════════════════════
        // 赤緑対 —— 経過 `N` 未満では失効しない／`N` 以上で失効する
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **赤: 経過 `N−1` ティックでは失効しない。** `apply = 0`・`t = N−1`。
        /// `IsListingDue` は真だが（`t ≥ apply + LeadTicks − 1`）、`Pool^K = 0` により
        /// 執行条件（`IPO-2`）は恒久的に不成立——それでも申請は生き続ける（繰延）。
        /// </summary>
        [Fact]
        public void Expiry_DoesNotFire_WhenElapsedIsBelowN()
        {
            WorldState s = Base(11001);
            long nIpo = NIpo(s);
            var applyTick = new TickIndex(0);

            TickCtx ctx = RunStepT13Only(s, IP.ExpiryTicks - 1, applyTick, nIpo);

            Assert.True(ctx.S.IpoApplyTick.HasValue,
                $"経過 {IP.ExpiryTicks - 1} ティック（N={IP.ExpiryTicks} 未満）なのに失効した");
            Assert.Equal(applyTick.Value, ctx.S.IpoApplyTick!.Value.Value);
            Assert.Equal(nIpo, ctx.S.IpoShares);
            Assert.False(ctx.S.ListedSince.HasValue);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is IpoApplicationExpired);
        }

        /// <summary>
        /// **緑: 経過 `N` ティック（`apply + N ≤ t`）で失効し、状態がクリアされる。**
        /// `s.IpoApplyTick`・`s.IpoShares` が `Propose` 以前の状態（未申請）へ戻ることを確認する。
        /// </summary>
        [Fact]
        public void Expiry_Fires_WhenElapsedReachesN_AndClearsPendingState()
        {
            WorldState s = Base(11002);
            long nIpo = NIpo(s);
            var applyTick = new TickIndex(0);

            TickCtx ctx = RunStepT13Only(s, IP.ExpiryTicks, applyTick, nIpo);

            Assert.False(ctx.S.IpoApplyTick.HasValue,
                $"経過 {IP.ExpiryTicks} ティック（N={IP.ExpiryTicks} 以上）なのに失効しなかった");
            Assert.Equal(0, ctx.S.IpoShares);
            Assert.False(ctx.S.ListedSince.HasValue, "失効したはずが上場した扱いになっている");
            Assert.False(ctx.LastIpoDecision.HasValue,
                "失効パスが執行判定（IpoExecution.Decide）まで進んでいる —— ハード期限が優先していない");
        }

        // ══════════════════════════════════════════════════════════════════════
        // ブラックアウト優先度 —— ハード期限は繰延に優先する
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **ブラックアウト中でも失効は成立する**（`docs/core/stock-market.md` §11.4.1・§16 S-39）。
        /// 失効ティックの位相を強制的にブラックアウトへ設定し、それでも失効することを直接検証する
        /// ——「ブラックアウトによる繰延に優先するハード期限である」ことの直接検証。
        /// </summary>
        [Fact]
        public void Expiry_FiresDuringBlackout_HardDeadlineTakesPriorityOverDeferral()
        {
            WorldState s = Base(11003);
            long nIpo = NIpo(s);
            var applyTick = new TickIndex(0);
            int t = IP.ExpiryTicks;

            // ── 前提: 失効ティックの位相を強制的にブラックアウトにする ─────────────
            int phase = TradingBlackout.PhaseOf(new TickIndex(t));
            s.BlackoutSet[phase] = true;
            Assert.True(TradingBlackout.IsBlackout(s, new TickIndex(t)),
                "テストの前提が成立していない（ブラックアウトを強制できていない）");

            TickCtx ctx = RunStepT13Only(s, t, applyTick, nIpo);

            Assert.False(ctx.S.IpoApplyTick.HasValue,
                "ブラックアウト中に失効しなかった —— ハード期限がブラックアウト繰延より優先するはずである"
                + "（docs/core/stock-market.md §11.4.1）");
            Assert.Equal(0, ctx.S.IpoShares);
            Assert.Contains(ctx.Ev.Items, e => e is IpoApplicationExpired);
        }

        // ══════════════════════════════════════════════════════════════════════
        // 即時再申請 —— 失効は無償・即時（忍耐プレミアムは本機構が禁止する対象ではない）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **失効後、即座に再申請できる**（無償・即時。`docs/core/stock-market.md` §11.4.1）。
        /// 実費（§11.4）は執行成立時にのみ発生するため、失効した申請への二重課金が無いことも
        /// 記帳が皆無であることで確認する。**再申請自体は通常どおり IPO-1〜3 を満たす必要がある**
        /// ため、`StepT13` の直接呼び出しではなく本番パイプライン（`M4PoolFixture.Step`）で
        /// `IpoWiring.Propose` を実コマンド経由に通す。
        /// </summary>
        [Fact]
        public void Expiry_AllowsImmediateFreeReapplication()
        {
            WorldState s = WarmUp(Base(11004));
            long nIpo = NIpo(s);

            // ── 申請 ────────────────────────────────────────────────────
            var r0 = M4PoolFixture.Step(s, new ExecuteIpo(Player, nIpo));
            Assert.True(r0.Verify.Ok, r0.Verify.ToString());
            Assert.True(r0.Next.IpoApplyTick.HasValue,
                "申請自体が受理されていない —— テストの前提が崩れている（暖機不足の可能性）");
            WorldState afterApply = r0.Next;

            // ── 失効ティックまで直接ワープする（`StepT13` 単体で人為的に失効させる。
            //    上の 2 テストと同じ手法——執行条件を Pool^K=0 で恒久的に不成立にして
            //    「実際に上場せずに N ティック経過して失効した」状態を作る）───────────
            int expireAtTick = afterApply.IpoApplyTick!.Value.Value + IP.ExpiryTicks;
            TickCtx expiredCtx = RunStepT13Only(afterApply, expireAtTick, afterApply.IpoApplyTick!.Value, nIpo);
            Assert.False(expiredCtx.S.IpoApplyTick.HasValue, "前提が崩れている（失効していない）");
            Assert.Contains(expiredCtx.Ev.Items, e => e is IpoApplicationExpired);
            WorldState afterExpiry = expiredCtx.S;

            // ブラックアウトが明けていることを保証する（FR-890④は不変。再申請可否の検証対象外）。
            for (int i = 0; i < afterExpiry.BlackoutSet.Length; i++) afterExpiry.BlackoutSet[i] = false;

            // ── 即座に再申請する（無償・即時。追加の待機ティックを挟まない）──────────
            IpoWiring.ProposeResult result = IpoWiring.Propose(afterExpiry, 0, nIpo, afterExpiry.Tick, in IP);

            Assert.Equal(IpoWiring.ProposeResult.Accepted, result);
            Assert.True(afterExpiry.IpoApplyTick.HasValue);
            Assert.Equal(afterExpiry.Tick.Value, afterExpiry.IpoApplyTick!.Value.Value);
            Assert.Equal(nIpo, afterExpiry.IpoShares);
        }

        // ══════════════════════════════════════════════════════════════════════
        // 観測可能性 —— `IpoApplicationExpired` イベント
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>`IpoApplicationExpired` が正しい `Company`・`ExpiredAtTick` で発行されること。</summary>
        [Fact]
        public void Expiry_EmitsIpoApplicationExpiredEvent_WithCorrectPayload()
        {
            WorldState s = Base(11005);
            long nIpo = NIpo(s);
            var applyTick = new TickIndex(3);
            int t = applyTick.Value + IP.ExpiryTicks;

            TickCtx ctx = RunStepT13Only(s, t, applyTick, nIpo);

            var ev = Assert.Single(ctx.Ev.Items);
            var expired = Assert.IsType<IpoApplicationExpired>(ev);
            Assert.Equal(0 + 1, expired.Company.Value);           // company slot 0 → EntityId(1)（既存規律）
            Assert.Equal(t, expired.ExpiredAtTick.Value);
        }

        /// <summary>経過 `N` 未満のティックではイベントが 1 件も発行されないこと。</summary>
        [Fact]
        public void Expiry_EmitsNoEvent_WhenNotYetExpired()
        {
            WorldState s = Base(11006);
            long nIpo = NIpo(s);
            var applyTick = new TickIndex(0);

            TickCtx ctx = RunStepT13Only(s, IP.ExpiryTicks - 1, applyTick, nIpo);

            Assert.Empty(ctx.Ev.Items);
        }

        // ══════════════════════════════════════════════════════════════════════
        // V2 不変条件 —— 「経過 > N の保留申請が存在しない」
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **不変条件（V2）**: 本番パイプラインを連続して回しても、
        /// 「経過 `&gt; N` ティックの保留 IPO 申請」が一度も存在しないこと。
        ///
        /// 申請が拒否・繰延されるたびに（ブラックアウト明け・失効後を含め）即座に再申請を試み、
        /// 上場するか失効するまで粘る攻撃的なエージェントを走らせ、毎ティック
        /// `s.IpoApplyTick` が存在する場合の経過ティック数を検査する。
        ///
        /// **`Tick` フィールドの意味に注意**: `T13` は増分前の `s.Tick`（＝ 当ティック）を読むが、
        /// `M4PoolFixture.Step` が返す `Next.Tick` は**増分後**（次に処理するティック）である
        /// （`Tick.cs` の `x.S.Tick = new TickIndex(x.S.Tick.Value + 1)` が `T13` より後段にある）。
        /// ∴ post-step の `Next.Tick − IpoApplyTick` は「`T13` 評価時点の経過」より 1 大きい——
        /// 判定は `≤ N`（`&lt; N` ではない）が正しい非除法境界になる。
        /// </summary>
        [Fact]
        public void V2_Invariant_NoPendingApplicationEverExceedsExpiryWindow()
        {
            WorldState s = Base(11007);
            long nIpo = NIpo(s);

            for (int i = 0; i < 80; i++)
            {
                bool shouldPropose = !s.IpoApplyTick.HasValue && !s.ListedSince.HasValue;
                var r = shouldPropose
                    ? M4PoolFixture.Step(s, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(s);
                Assert.True(r.Verify.Ok, $"t={s.Tick.Value}: " + r.Verify);
                s = r.Next;

                if (s.IpoApplyTick.HasValue)
                {
                    int elapsedPostStep = s.Tick.Value - s.IpoApplyTick!.Value.Value;
                    Assert.True(elapsedPostStep <= IP.ExpiryTicks,
                        $"t={s.Tick.Value}: 経過 {elapsedPostStep - 1} ティック（apply={s.IpoApplyTick.Value.Value}）"
                        + $"の保留申請が存在する —— N={IP.ExpiryTicks} を超過し不変条件に違反している");
                }

                if (s.ListedSince.HasValue) break;   // 上場したら以降は申請自体が発生しない
            }
        }
    }
}

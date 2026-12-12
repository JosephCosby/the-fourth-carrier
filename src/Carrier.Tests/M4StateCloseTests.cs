using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public class M4StateCloseTests
    {
        private static readonly CapitalParams CP = CapitalParams.Default;
        private static readonly IpoParams IP = IpoParams.Default;
        private static EntityId Player => new EntityId(1);

        private static void EnsureCellBookAtLeast(WorldState s, int c, int m, int gen, Money minBook)
        {
            int k = WorldState.IdxCMG(c, m, gen);
            Money oldBook = s.EquipCost[k];
            if (oldBook.Raw >= minBook.Raw) return;
            Money delta = minBook - oldBook;
            s.EquipCost[k] = minBook;
            s.Equip[k] = minBook;
            s.Stations[k] = minBook;   // 局の物量（r6）
            int iEquip = AccountInfo.Index(Account.A03_EquipmentCost);
            s.Accounts[WorldState.IdxCA(c, iEquip)] += delta;
            int iPaid = AccountInfo.Index(Account.E01_PaidInCapital);
            s.Accounts[WorldState.IdxCA(c, iPaid)] -= delta;
            s.EquityPaid[c] += delta;
        }

        [Fact]
        public void R1_Gdpi_AtTheCallSite_IsNotAConstant_AndRefillStaysPlayerIndependent()
        {
            WorldState s = M4PoolFixture.Create();
            var gdpi = new List<long>();
            var refill = new List<long>();
            var cBps = new List<long>();
            var scaleBase = new List<Money>();

            // (a) 何もしない世界
            WorldState a = s.Clone();
            for (int t = 0; t < 8; t++)
            {
                var r = M4PoolFixture.Step(a);
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);
                gdpi.Add(r.Next.GdpiPpm);
                refill.Add(r.Ctx.PoolRefillPostedThisTick.Raw);
                cBps.Add(PoolParams.Clamp(EconParams.FxToBps(r.Next.C), -400, 400));
                scaleBase.Add(r.Ctx.OpeningIndustryAssets);
                a = r.Next;
            }

            // ① **定数ではない**: 8 ティックの GDPI がすべて異なり、単調増加する
            Assert.Equal(gdpi.Count, new HashSet<long>(gdpi).Count);
            for (int i = 1; i < gdpi.Count; i++)
                Assert.True(gdpi[i] > gdpi[i - 1], $"t={i}: GDPI が増えていない（成長項 g* が落ちている）");
            Assert.NotEqual(PoolParams.Gdpi0Ppm, gdpi[0]);
            // 1 ティックの成長率は `(g* + c_t)/400`。`c_t` は `T3` が当ティック値へ更新済み。
            Assert.Equal(PoolEngine.GdpiNextPpm(PoolParams.Gdpi0Ppm, cBps[0]), gdpi[0]);
            for (int i = 1; i < gdpi.Count; i++)
                Assert.Equal(PoolEngine.GdpiNextPpm(gdpi[i - 1], cBps[i]), gdpi[i]);
            // ③ 補充額も GDPI に連れて動く（＝ 定数化していたら気づけなかった差）
            for (int i = 0; i < refill.Count; i++)
                Assert.Equal(PoolEngine.RefillAmount(PoolParams.Default, gdpi[i], cBps[i],
                                                     PoolEngine.ScaleBase(scaleBase[i], PoolParams.Default)).Raw,
                             refill[i]);
            // 2 年（8 ティック）で GDPI は少なくとも +1% 進む（g* = 2.00%／年 が効いている）
            Assert.True(gdpi[gdpi.Count - 1] >= PoolParams.Gdpi0Ppm * 101 / 100,
                $"8 ティックで GDPI が {gdpi[gdpi.Count - 1]} にしかならない（g* が効いていない）");

            // (b) ★FR-815★ **プールを枯渇させた世界**でも、同じティックの補充額は同一である
            WorldState b = s.Clone();
            var refillDrained = new List<long>();
            for (int t = 0; t < 8; t++)
            {
                b.Pool = new Money(b.Pool.Raw / 4);          // 外生的に枯渇させる
                var r = M4PoolFixture.Step(b);
                refillDrained.Add(r.Ctx.PoolRefillPostedThisTick.Raw);
                b = r.Next;
            }
            Assert.Equal(refill, refillDrained);             // **プレイヤーの行動に一切依存しない**
        }

        /// <summary>
        /// ★**陽性対照**★ **`GDPI` を定数にすると補充が条文より小さくなる**（成長項の消失を数量化する）。
        /// 8 ティック後の差を測る —— **「小さくなるだけ」でも条文と別物である。**
        /// </summary>
        [Fact]
        public void PositiveControl_ConstantGdpi_SilentlyDropsTheGrowthTerm()
        {
            long gdpi = PoolParams.Gdpi0Ppm;
            long specTotal = 0, constTotal = 0;
            for (int t = 0; t < 8; t++)
            {
                gdpi = PoolEngine.GdpiNextPpm(gdpi, 0);
                specTotal += PoolEngine.RefillAmount(PoolParams.Default, gdpi, 0).Raw;
                constTotal += PoolEngine.RefillAmount(PoolParams.Default, PoolParams.Gdpi0Ppm, 0).Raw;
            }
            Assert.True(specTotal > constTotal,
                "定数 GDPI と条文 GDPI で補充総額が変わらない —— 陽性対照が機能していない");
            // 2 年（8 ティック）で 2% ／年 の複利ぶんの差が出る
            Assert.True((specTotal - constTotal) * 10_000 / constTotal >= 200,
                $"差が {(specTotal - constTotal) * 10_000 / constTotal} bp しかない（g* = 2%/年 が効いていない）");
        }

        // ══════════════════════════════════════════════════════════════════════
        // DF-5 —— `Pool^K` の履歴リング（#103）
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **リングが「直近 4 ティックの期末プール残高」を保持していること**を、
        /// **プール残高が毎ティック実際に動く世界**で測る（動かない世界では何も検査できない）。
        /// </summary>
        [Fact]
        public void PoolHist_HoldsTheLastFourClosingBalances_OverASweep()
        {
            WorldState s = M4PoolFixture.Create();
            var closing = new List<long>();          // closing[t] = Pool_t
            closing.Add(s.Pool.Raw);                 // Pool_{−1}（t = 0 の期首）

            for (int t = 0; t < 12; t++)
            {
                // 毎ティック違う額をプールから抜く（残高を動かす）
                var cmd = new SellEquipment(Player, t % Dim.Markets, 2, new Money(1_000_000_000L * (t + 1)));
                var r = M4PoolFixture.Step(s, cmd);
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);

                // ① `T13` は `Pool_{t−1}` を書く（`#48` が動くのは `T15` の 1 箇所だけであるため）
                Assert.Equal(closing[closing.Count - 1],
                             r.Next.PoolHist[PoolHistory.SlotForTick(new TickIndex(t))].Raw);

                // ② 追記後のリング 4 本 ＝ `{Pool_{t−1}..Pool_{t−4}}`（無い分は 0）
                long expect = 0;
                for (int back = 0; back < PoolHistory.K; back++)
                {
                    int idx = closing.Count - 1 - back;
                    expect += idx >= 0 ? closing[idx] : 0;
                }
                Assert.Equal(expect / PoolHistory.K, PoolHistory.PoolKFromRing(r.Next).Raw);

                closing.Add(r.Next.Pool.Raw);
                s = r.Next;
            }

            // ③ **空回りの防止**: プール残高が実際に複数の値を取ったこと
            Assert.True(new HashSet<long>(closing).Count >= 10,
                "プール残高が動いていない —— リングの検査が何も見ていない");
        }

        /// <summary>
        /// **`Pool^K` の 2 つの読み口が `T13` の追記境界を跨いで一致すること。**
        ///
        /// 同じ量に計算経路が 2 本あるとき、一致を測らないのはこの計画が繰り返し記録してきた事故の型である
        /// （`n_cancel` の閉形式 ⇄ 探索形の突合と同じ規律）。
        /// **追記<u>前</u>の `PoolK`（`s.Pool` ＋ リング 3 本）と
        /// 追記<u>後</u>の `PoolKFromRing`（リング 4 本）は同一でなければならない。**
        /// </summary>
        [Fact]
        public void PoolK_TwoReaders_AgreeAcrossTheT13Boundary()
        {
            WorldState s = M4PoolFixture.Create();
            int compared = 0;
            for (int t = 0; t < 12; t++)
            {
                // 追記前（＝ ティック開始時点）の読み口
                Money before = PoolHistory.PoolK(s);

                var cmd = new SellEquipment(Player, t % Dim.Markets, 2, new Money(2_000_000_000L * (t + 1)));
                var r = M4PoolFixture.Step(s, cmd);
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);

                // 追記後（＝ `T13` を通った後）の読み口
                Money after = PoolHistory.PoolKFromRing(r.Next);
                Assert.Equal(before.Raw, after.Raw);
                compared++;
                s = r.Next;
            }
            Assert.Equal(12, compared);
        }

        /// <summary>
        /// **`PL-9`／`PL-10` が発報することの実証**（設置しただけでは検査したことにならない）。
        /// </summary>
        [Fact]
        public void PL9_And_PL10_Fire_WhenTheRingIsWrittenWrongly()
        {
            // PL-9: 1 ティックに 2 回追記する
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                PoolHistory.Append(x.S); x.PoolHistAppendCount++;
                PoolHistory.Append(x.S); x.PoolHistAppendCount++;
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.True(M4PoolFixture.Has(r, "PL-9"), "PL-9 が発報しない");
                Assert.Empty(M4PoolFixture.FailedIdentities(r));     // 恒等式は閉じたまま
            }
            // PL-10: 追記した値が `Pool_{t−1}` でない（＝ 標本が 1 ティックずれている）
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                x.S.PoolHist[PoolHistory.SlotForTick(x.S.Tick)] = new Money(x.OpeningPool.Raw + 1);
                x.PoolHistAppendCount = 1;
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.True(M4PoolFixture.Has(r, "PL-10"), "PL-10 が発報しない");
                Assert.Empty(M4PoolFixture.FailedIdentities(r));
            }
            // 陰性対照: 正しく 1 回だけ追記すれば沈黙する
            {
                TickCtx x = M4PoolFixture.BareCtx(M4PoolFixture.Create());
                M4PoolFixture.CaptureOpening(x);
                PoolHistory.Append(x.S); x.PoolHistAppendCount++;
                VerifyResult r = M4PoolFixture.CloseAndVerify(x);
                Assert.False(M4PoolFixture.Has(r, "PL-9"));
                Assert.False(M4PoolFixture.Has(r, "PL-10"));
            }
        }

        // ══════════════════════════════════════════════════════════════════════
        // DF-8 —— IPO の 3 ティック進行と `C-25` の接続
        // ══════════════════════════════════════════════════════════════════════

        private static WorldState UnlistedWorld(
            long seed = 4242, int poolPctOfPool0 = M4PoolFixture.DefaultUnlistedPoolPct)
            => M4PoolFixture.UnlistedWorld(seed, poolPctOfPool0);

        [Fact]
        public void Ipo_IsUnreachable_AtTheCalibratedPool0_NowBecauseIpo2BindsUnderTheStructuralCap()
        {
            Assert.Equal(3_500, IP.OmegaIpoSpecBps);                       // 条文値は据え置き
            Assert.True(IP.OmegaIpoBps < PoolParams.OmegaLiqBp,
                $"実効 ω_IPO {IP.OmegaIpoBps} bp ≥ ω_liq {PoolParams.OmegaLiqBp} bp"
                + " —— D2-43 の上界が効いていない。判定記録 79 §12 を更新すること");

            int? firstFeasible = null;
            long ratioAtCalibrated = -1;
            for (int pct = 100; pct <= 200; pct += 10)
            {
                WorldState s = WarmUp(UnlistedWorld(4242, pct));
                long nIpo = IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;
                IpoPublicInputs inputs = IpoWiring.BuildInputs(s, 0, nIpo, PoolHistory.PoolK(s));
                IpoDecision d = IpoExecution.Decide(
                    s, 0, in inputs, s.Tick, IpoWiring.VHatPub0(s, 0),
                    PoolPositionLimits.TotalAssets(s, 0),
                    BusinessEconomy.Ocf4TickSum(s, 0).Raw > 0, IpoWiring.EMin(s), in CP, in IP);
                Money omegaLiqCap = PoolEngine.MaxNetPurchase(s.Pool, PoolParams.Default);

                Assert.False(d.Ipo2PoolCapacity,
                    $"pool={pct}%: IPO-2 が拘束していない —— D2-43 の上界が効いていない");
                if (pct == 100)
                {
                    ratioAtCalibrated = d.Rcv.Raw * 10_000 / omegaLiqCap.Raw;
                    // 較正値（`Pool_0 = 3.60e11`）では依然として実行できない（N-1 の結論は不変）
                    Assert.False(d.Ok, "較正値で IPO が実行できてしまった —— N-1 が解消されたか fixture が変わった");
                }
                if (firstFeasible is null && d.Ok && d.Rcv.Raw <= omegaLiqCap.Raw) firstFeasible = pct;
            }

            // 手取り÷ω_liq の上限。φ_min を 25% にそろえた（n_IPO 35%→25% の最小・44583f32）のと、上場の参照価格に成長を入れ T0 の期首の公表情報で決めた（a9d68563・6860840c）後の値。
            // 内訳: n_IPO=334,334・P_IPO=0.85·p*（p*=0.60·V̂^pub_0）・手取り raw 55,363,262,173・ω_liq 上限 raw 118,865,357,363。旧 9,112 は φ_min 35%・旧参照価格の値
            Assert.Equal(4_657, ratioAtCalibrated);
            Assert.Null(firstFeasible);
        }

        /// <summary>プール履歴を暖機させる（`t < K` のあいだリングに 0 が残ると `Pool^K` が過小になる）。</summary>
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

        /// <summary>
        /// **IPO が本番パイプラインで end-to-end に実行される**（`C-25` の接続。DF-8 の決着）。
        ///
        /// | 段 | 事象 |
        /// |---|---|
        /// | `T1`（`t`） | 申請。`#104 ipo_apply_tick = t`・`#105 ipo_shares = n_IPO` |
        /// | —— (`t+1`) | 審査。**状態を持たない**（`docs/core/stock-market.md` §11.4 は決定的な充足判定と定める） |
        /// | `T13`（`t+2`） | 上場。価格算定・記帳・`#56 listed_since` |
        /// </summary>
        [Fact]
        public void Ipo_ExecutesEndToEnd_TwoTicksAfterTheApplication()
        {
            WorldState s = WarmUp(UnlistedWorld());
            long sharesBefore = s.S[0];
            long nIpo = IpoExecution.MinPublicShares(sharesBefore, in CP) + 1_000;
            int applyTick = s.Tick.Value;

            // ── t: 申請 ──────────────────────────────────────────────────
            var r0 = M4PoolFixture.Step(s, new ExecuteIpo(Player, nIpo));
            Assert.True(r0.Verify.Ok, r0.Verify.ToString());
            Assert.Empty(r0.Ctx.Rejected);
            Assert.True(r0.Next.IpoApplyTick.HasValue);
            Assert.Equal(applyTick, r0.Next.IpoApplyTick!.Value.Value);
            Assert.Equal(nIpo, r0.Next.IpoShares);
            Assert.False(r0.Next.ListedSince.HasValue);          // まだ上場していない
            Assert.Equal(sharesBefore, r0.Next.S[0]);

            // ── t+1: 審査（何も起きない）──────────────────────────────────
            var r1 = M4PoolFixture.Step(r0.Next);
            Assert.True(r1.Verify.Ok, r1.Verify.ToString());
            Assert.False(r1.Next.ListedSince.HasValue);
            Assert.Equal(sharesBefore, r1.Next.S[0]);

            // ── t+2: 上場 ────────────────────────────────────────────────
            var r2 = M4PoolFixture.Step(r1.Next);
            Assert.True(r2.Verify.Ok, r2.Verify.ToString());
            Assert.True(r2.Ctx.IpoListedThisTick,
                "上場していない —— IPO の接続が働いていないか、fixture が実行可能な窓の外にある。\n"
                + M4PoolFixture.WhyNotListed(r1.Next, nIpo));
            Assert.True(r2.Next.ListedSince.HasValue);
            Assert.Equal(applyTick + IP.LeadTicks - 1, r2.Next.ListedSince!.Value.Value);
            Assert.True(r2.Next.CompaniesArr[0].Listed);
            Assert.Equal(sharesBefore + nIpo, r2.Next.S[0]);     // #42 S += n_IPO
            Assert.False(r2.Next.IpoApplyTick.HasValue);          // 申請は消費された
            Assert.Equal(0, r2.Next.IpoShares);

            // 現金は `Rcv` だけが入る（V-I3）。プールからは `Rcv` だけが出る。
            Money poolDelta = Money.Zero, cashDelta = Money.Zero;
            for (int i = 0; i < r2.Next.FsLedgerTick.Count; i++)
            {
                JournalEntry e = r2.Next.FsLedgerTick[i];
                if (e.Fs != FsCode.F3) continue;
                if (e.Account == Account.A11_AiInvestorPoolCash) poolDelta += e.Amount;
                if (e.Account == Account.A01_Cash && e.Company == Player) cashDelta += e.Amount;
            }
            Assert.True(cashDelta.Raw > 0, "IPO で現金が入っていない");
            Assert.Equal(cashDelta.Raw, -poolDelta.Raw);          // プールが払った額 ＝ 会社が受けた額

            // IPO-1（`φ_0 ≥ φ_min`）が上場直後に成立している ＝ §14.3 定理 2 の基底
            Assert.True(CapitalActions.FloatRatioOk(r2.Next.S[0], r2.Next.FriendlyShares[0], in CP));
            // 上場後の初期参照価格は `V̂^pub_0`（32 §11.3。T16 の 2 つの書き手から保護されている）
            Assert.True(r2.Next.PHat[0].Raw > 0);
        }

        /// <summary>
        /// **`ω_liq` の共有枠は IPO の払込にも掛かる**（FR-816・`docs/core/stock-market.md` §5.5 の逐語:
        /// 「増資・公募・第三者割当・**IPO**・段階的売出しは、いずれも §5.3 の受容規則を通る」）。
        ///
        /// **同一の上場ティックを A／B で比べる**［重要］——
        /// 片方だけを走らせて「上場しなかった」と言っても、
        /// **「枠が塞いだ」のか「そもそも条件を満たしていなかった」のか区別できない。**
        /// ∴ **同じ状態から、枠を食う `SellEquipment` の有無だけを変えて 2 本走らせる。**
        ///
        /// **部分約定させない理由**: 募集規模を縮めると `n_IPO` が動き、
        /// IPO-1（`n_IPO/(S+n_IPO) ≥ 35%`）＝ §14.3 定理 2 の**基底**が崩れる。
        /// ∴ 枠が足りなければ実行せず**繰り延べる**（申請は生かす）。
        /// </summary>
        [Fact]
        public void Ipo_IsDeferred_WhenTheSharedOmegaBudgetIsExhausted()
        {
            WorldState s = WarmUp(UnlistedWorld(77));
            long nIpo = IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;

            var r0 = M4PoolFixture.Step(s, new ExecuteIpo(Player, nIpo));
            Assert.True(r0.Next.IpoApplyTick.HasValue);
            var r1 = M4PoolFixture.Step(r0.Next);
            WorldState atListing = r1.Next;

            // (A) 枠を食う経路を同一ティックに流す（`T1` の F4-a → `T13` の IPO の順）
            Money cap = PoolEngine.MaxNetPurchase(atListing.Pool, PoolParams.Default);
            WorldState blockedWorld = atListing.Clone();
            EnsureCellBookAtLeast(blockedWorld, 0, 0, 2, new Money(cap.Raw * 3));
            var blocked = M4PoolFixture.Step(blockedWorld,
                new SellEquipment(Player, 0, 2, new Money(cap.Raw)));
            Assert.True(blocked.Verify.Ok, blocked.Verify.ToString());
            Assert.False(blocked.Ctx.IpoListedThisTick, "枠が空なのに IPO が実行された");
            Assert.False(blocked.Next.ListedSince.HasValue);
            Assert.True(blocked.Next.IpoApplyTick.HasValue, "繰延のはずが申請が消えた");
            Assert.Equal(nIpo, blocked.Next.IpoShares);          // `n_IPO` は動かない
            // 枠を超えて抜けてはいない（R-2 の枠は IPO を止めた側でも守られている）
            Assert.False(M4PoolFixture.Has(blocked.Verify, "PL-1"));
            Assert.False(M4PoolFixture.Has(blocked.Verify, "PL-3"));

            // (B) **同じ状態・同じティック**で枠を食わなければ上場する（＝ 塞いだのは枠である）
            var free = M4PoolFixture.Step(atListing.Clone());
            Assert.True(free.Verify.Ok, free.Verify.ToString());
            Assert.True(free.Ctx.IpoListedThisTick, "枠が空いていても上場しない —— 対照が成立していない");
            Assert.True(free.Next.ListedSince.HasValue);
        }

        /// <summary>
        /// **二重申請を受け付けない**（`n_IPO` の後出しを許さない）。
        /// **これがリードタイムの意味そのものである** —— 規模を上場ティックまで選べるなら
        /// プール残高を 2 ティック観測してから最も有利な規模を選べ、
        /// `docs/core/stock-market.md` §16 S-25 が閉じた「タイミング」の軸が戻る。
        /// </summary>
        [Fact]
        public void Ipo_SecondApplication_IsRejected_AndNIpoStaysFixed()
        {
            WorldState s = WarmUp(UnlistedWorld(99));
            long first = IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;

            var r0 = M4PoolFixture.Step(s, new ExecuteIpo(Player, first));
            Assert.Equal(first, r0.Next.IpoShares);

            var r1 = M4PoolFixture.Step(r0.Next, new ExecuteIpo(Player, first * 2));
            Assert.NotEmpty(r1.Ctx.Rejected);
            Assert.Equal(first, r1.Next.IpoShares);      // 申請時の値のまま

            // AI 競合は IPO を申請できない（32 §5.7・FR-606）
            WorldState u = UnlistedWorld(101);
            var ra = M4PoolFixture.Step(u, new ExecuteIpo(new EntityId(2), first));
            Assert.NotEmpty(ra.Ctx.Rejected);
            Assert.False(ra.Next.IpoApplyTick.HasValue);
        }

        // ══════════════════════════════════════════════════════════════════════
        // 攻撃 A-3 —— IPO 直前にプールへ流し込んで公開価格を吊り上げる
        // ══════════════════════════════════════════════════════════════════════

        [Fact]
        public void A3_PoolSpikeBeforeIpo_IsDilutedByPoolK_AndTheControlArmShowsTheGain()
        {
            const long spike = 200_000_000_000L;      // プールへの外生的な流し込み

            // 対照側（`Pool^K` を瞬間値へ戻した世界）
            long baseInst = RunIpo(0, 1, revertPoolKToInstantaneous: true, out Money baseInstPoolK);
            long spikeInst = RunIpo(spike, 1, revertPoolKToInstantaneous: true, out Money spikeInstPoolK);
            long gainInst = spikeInst - baseInst;

            // ① **対照側で利得が出る**（＝ 攻撃 A-3 が実在する。陽性対照が機能している）
            Assert.True(gainInst > 0,
                $"対照側（瞬間値）で利得が出ない: base={baseInst} spike={spikeInst}"
                + " —— 陽性対照が機能していない（攻撃が成立しない世界で測っている）");
            Assert.Equal(spike, spikeInstPoolK.Raw - baseInstPoolK.Raw);   // 瞬間値なら丸ごと乗る

            long baseRing = RunIpo(0, 1, revertPoolKToInstantaneous: false, out Money baseRingPoolK);
            for (int d = 1; d <= 3; d++)
            {
                long ring = RunIpo(spike, d, revertPoolKToInstantaneous: false, out Money ringPoolK);
                long gainRing = ring - baseRing;

                // 押し上げ幅は `d/K`（機構の直接測定。**1/4 固定ではないことを表明する**）
                Assert.Equal(spike * d / PoolHistory.K, ringPoolK.Raw - baseRingPoolK.Raw);

                Assert.True(gainRing < gainInst,
                    $"d={d}: K 平均が効いていない（是正側利得={gainRing} 対照側利得={gainInst}）");
                Assert.True(gainRing >= 0, $"d={d}: 是正側の利得が負（測定の前提が崩れた）");
            }

            // ③ **上場直前（`d = 1`）の押し上げは 1/K に留まる**（§16 S-25 が主張する性質そのもの）
            RunIpo(spike, 1, revertPoolKToInstantaneous: false, out Money d1PoolK);
            Assert.Equal(spike / PoolHistory.K, d1PoolK.Raw - baseRingPoolK.Raw);
        }

        [Fact]
        public void D_S25_3_OwningStages_AreMeasuredStageByStage_NotDeclared()
        {
            WorldState s = WarmUp(UnlistedWorld(555));
            long nIpo = IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;

            // ── 申請ティック ────────────────────────────────────────────
            var applyStages = StagesThatWrite(s, new ExecuteIpo(Player, nIpo));
            Assert.Equal(new[] { "T13" }, applyStages["#102 gdpi"]);
            Assert.Equal(new[] { "T13" }, applyStages["#103 pool_hist"]);
            Assert.Equal(new[] { "T1" }, applyStages["#104 ipo_apply_tick"]);
            Assert.Equal(new[] { "T1" }, applyStages["#105 ipo_shares"]);

            // ── 上場ティック ────────────────────────────────────────────
            var r0 = M4PoolFixture.Step(s, new ExecuteIpo(Player, nIpo));
            var r1 = M4PoolFixture.Step(r0.Next);
            var listStages = StagesThatWrite(r1.Next);
            Assert.Equal(new[] { "T13" }, listStages["#102 gdpi"]);
            Assert.Equal(new[] { "T13" }, listStages["#103 pool_hist"]);
            // **上場ティックでは `#104`・`#105` も `T13` が書く**（申請を消費して初期値へ戻す）
            Assert.Equal(new[] { "T13" }, listStages["#104 ipo_apply_tick"]);
            Assert.Equal(new[] { "T13" }, listStages["#105 ipo_shares"]);
        }

        /// <summary>段を 1 つずつ適用し、対象フィールドの値が変わった段の ID を集める。</summary>
        private static Dictionary<string, string[]> StagesThatWrite(WorldState s, params ICommand[] cmds)
        {
            var ctx = new TickCtx
            {
                S = s.Clone(),
                Buf = new LedgerBuffer(),
                Ev = new EventBuffer(),
                Commands = cmds ?? Array.Empty<ICommand>(),
                // 段別実行では検査を走らせない。**ctx 側で止める**ため、
                // 復元も不要であり他のテストに一切影響しない（判定記録 74）。
                VerificationHook = null,
            };
            var hits = new Dictionary<string, List<string>>
            {
                ["#102 gdpi"] = new List<string>(),
                ["#103 pool_hist"] = new List<string>(),
                ["#104 ipo_apply_tick"] = new List<string>(),
                ["#105 ipo_shares"] = new List<string>(),
            };
            for (int i = 0; i < Tick.Pipeline.Length; i++)
            {
                (long g, string ph, string ap, long sh) before = Snap(ctx.S);
                Tick.Pipeline[i].Fn(ctx);
                (long g, string ph, string ap, long sh) after = Snap(ctx.S);
                string id = Tick.Pipeline[i].Id;
                if (before.g != after.g) hits["#102 gdpi"].Add(id);
                if (before.ph != after.ph) hits["#103 pool_hist"].Add(id);
                if (before.ap != after.ap) hits["#104 ipo_apply_tick"].Add(id);
                if (before.sh != after.sh) hits["#105 ipo_shares"].Add(id);
            }

            var outp = new Dictionary<string, string[]>();
            foreach (var kv in hits) outp[kv.Key] = kv.Value.ToArray();
            return outp;
        }

        private static (long, string, string, long) Snap(WorldState s)
        {
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < Dim.PoolHistLen; i++) sb.Append(s.PoolHist[i].Raw).Append(',');
            return (s.GdpiPpm, sb.ToString(),
                    s.IpoApplyTick.HasValue ? s.IpoApplyTick.Value.Value.ToString() : "null",
                    s.IpoShares);
        }

        /// <param name="spikeTicksBeforeListing">
        /// 流し込みを**上場ティックの何ティック前の状態**へ入れるか（`1` ＝ 上場ティックの直前）。
        /// 入れた時点以降の期末残高がすべて押し上がるため、**汚染される標本数は `d` に等しい。**
        /// </param>
        private static long RunIpo(long spike, int spikeTicksBeforeListing,
                                   bool revertPoolKToInstantaneous, out Money poolKAtListing)
        {
            WorldState s = WarmUp(UnlistedWorld(2026), 8);
            long nIpo = IpoExecution.MinPublicShares(s.S[0], in CP) + 1_000;
            int applyTick = s.Tick.Value;
            int listingTick = applyTick + IP.LeadTicks - 1;
            // 流し込みを入れる「ティック実行前の状態」= listingTick − d + 1
            int injectBeforeTick = listingTick - spikeTicksBeforeListing + 1;
            poolKAtListing = Money.Zero;

            WorldState w = s;
            for (int t = applyTick; t <= listingTick; t++)
            {
                if (spike > 0 && t == injectBeforeTick)
                {
                    w = w.Clone();
                    w.Pool = new Money(w.Pool.Raw + spike);   // 外生の流入（S10／S11 は未接続）
                }
                if (t == listingTick && revertPoolKToInstantaneous)
                {
                    // **`Pool^K` を瞬間値へ戻す**: リング全スロットを現残高で埋める
                    // （平均 ＝ `Pool_t`。`K = 1` と厳密に同値であり、機構の反転はこの 1 点だけ）
                    w = w.Clone();
                    for (int i = 0; i < Dim.PoolHistLen; i++) w.PoolHist[i] = w.Pool;
                }
                if (t == listingTick) poolKAtListing = PoolHistory.PoolK(w);

                var r = t == applyTick
                    ? M4PoolFixture.Step(w, new ExecuteIpo(Player, nIpo))
                    : M4PoolFixture.Step(w);
                Assert.True(r.Verify.Ok, $"t={t}: " + r.Verify);
                if (t == listingTick)
                {
                    Assert.True(r.Ctx.IpoListedThisTick, "上場していない —— 測定の前提が崩れた");
                    Money rcv = Money.Zero;
                    for (int i = 0; i < r.Next.FsLedgerTick.Count; i++)
                    {
                        JournalEntry e = r.Next.FsLedgerTick[i];
                        if (e.Fs == FsCode.F3 && e.Account == Account.A01_Cash && e.Company == Player)
                            rcv += e.Amount;
                    }
                    return rcv.Raw;
                }
                w = r.Next;
            }
            throw new InvalidOperationException("上場ティックへ到達しなかった");
        }
    }
}

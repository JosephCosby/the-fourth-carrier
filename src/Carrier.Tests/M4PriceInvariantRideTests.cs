using System;
using Carrier.Core.Commands;
using Carrier.Core.Market;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Carrier.Verification;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class M4PriceInvariantRideTests
    {
        private readonly ITestOutputHelper _o;
        public M4PriceInvariantRideTests(ITestOutputHelper o) { _o = o; }

        private static WorldState NewWorld(long seed)
        {
            var s = WorldState.CreateMinimal(seed);
            for (int c = 0; c < Dim.Companies; c++)
            {
                s.S[c] = M4PriceFixture.S0;
                s.PHat[c] = new Money(M4PriceFixture.P0);
                s.FriendlyShares[c] = M4PriceFixture.S0 * 3 / 10;
                s.Cash[c] = new Money(50_000_000_000L);
            }
            return s;
        }

        /// <summary>
        /// **本番ループを複数シード × 200 ティック回して `T18` の違反 0 件を示す。**
        /// 200 は NFR-004 のキャンペーン長上限。
        /// </summary>
        [Fact]
        public void T18_Invariants_HoldOver_MultiSeed_200Tick_Runs()
        {
            int ticks = 0;
            foreach (long seed in new long[] { 1, 7, 20260819, 999_331, long.MaxValue / 3 })
            {
                var s = NewWorld(seed);
                for (int t = 0; t < 200; t++)
                {
                    var ctx = new TickCtx
                    {
                        S = s,
                        Buf = new Carrier.Core.Ledger.LedgerBuffer(),
                        Ev = new Carrier.Core.Commands.EventBuffer(),
                        Commands = Array.Empty<ICommand>(),
                    };
                    Tick.T0_ValidateCommands(ctx);
                    Tick.T16_PriceFormation(ctx);
                    var r = new VerifyResult();
                    VerifyMarketPrice.Run(ctx, r);
                    Assert.True(r.Ok, $"seed={seed} t={t}: {r}");
                    s.Tick = new TickIndex(s.Tick.Value + 1);
                    ticks++;
                }
            }
            _o.WriteLine($"[T18 相乗り] 5 シード × 200 ティック = {ticks} ティックで INV-M-* の違反 0 件");
        }

        /// <summary>
        /// ### ★陽性対照★ **`V̂^pub·e^m` から外れた `P̂` を注入すると `INV-M-PHAT` が落ちる。**
        /// 落ちなければ「200 ティックで違反 0」は何も意味しない。
        /// </summary>
        [Fact]
        public void T18_PositiveControl_PHatOffFormula_IsCaught()
        {
            var s = NewWorld(42);
            var ctx = NewCtx(s);
            Tick.T0_ValidateCommands(ctx);
            Tick.T16_PriceFormation(ctx);
            // T16 が置いた P̂ = V̂^pub·e^m に +1% を注入（T16 の後に P̂ を書く経路の代わり）
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Listed) s.PHat[c] = new Money(s.PHat[c].Raw * 101 / 100);

            var r = new VerifyResult();
            VerifyMarketPrice.Run(ctx, r);
            Assert.Contains(r.Violations, v => v.Id == "INV-M-PHAT");
            _o.WriteLine($"[陽性対照] INV-M-PHAT が検出: {r.Violations.Count} 件");
        }

        [Fact]
        public void T18_PositiveControl_DomainViolation_IsCaught()
        {
            var s = NewWorld(43);
            var ctx = NewCtx(s);
            Tick.T0_ValidateCommands(ctx);
            s.Hold[1] = 23 * M4PriceFixture.S0;      // |λA/S| = 8.05 > 8

            var r = new VerifyResult();
            VerifyMarketPrice.Run(ctx, r);
            Assert.Contains(r.Violations, v => v.Id == "INV-M-DOM");
            _o.WriteLine($"[陽性対照] INV-M-DOM が検出: {r.Violations.Count} 件");
        }

        /// <summary>
        /// ### **検査が空振りしていないことの確認（もっとも大事な対照）**
        /// 健全な状態で `INV-M-RT`／`INV-M-SPLIT` の**前提が満たされている**こと ——
        /// すなわち往復・分割の探査が実際に実行されていることを示す。
        /// 前提が常に偽なら、上の「違反 0 件」は空振りの結果でしかない。
        /// </summary>
        [Fact]
        public void T18_Probes_AreActuallyExercised_NotVacuous()
        {
            var s = NewWorld(44);
            int probed = 0;
            for (int c = 0; c < Dim.Companies; c++)
            {
                if (!(s.CompaniesArr[c].Listed && s.CompaniesArr[c].Active)) continue;
                if (s.S[c] <= 0 || s.PHat[c].Raw <= 0) continue;
                long q = ImpactFunction.QTick(s.S[c]);
                long a0 = IssuerAbsorption.AbsorbOf(s, c);
                if (q > 0 && ImpactFunction.InDomain(PriceParams.Lambda, a0, s.S[c])
                          && ImpactFunction.InDomain(PriceParams.Lambda, a0 + q, s.S[c])) probed++;
            }
            Assert.True(probed >= 4, $"往復・分割の探査が実行される会社が {probed} 社しかない（空振り）");
            _o.WriteLine($"[空振り検査] 往復・分割の探査が実行される上場社 = {probed} 社");
        }

        /// <summary>
        /// ### ★陽性対照（配線の end-to-end）★
        /// **上の 2 本の対照は `VerifyMarketPrice.Run` を<u>直接</u>叩いており、
        /// `T18 → VerificationHook → Verify.Run → 本モジュール` の配線を検査していない。**
        /// 配線こそが「テスト内 assert ではなく `T18` に常設する」ことの理由そのものである。
        /// ∴ **`Verify.Run`（最上位）から呼んで `INV-M-PHAT` が現れることを確かめる。**
        /// （`Fee` に対して適用した proven-in-test / proven-in-pipeline の区別を、自分の不変条件にも適用する。）
        /// </summary>
        [Fact]
        public void T18_PositiveControl_ReachesModule_Through_TopLevelVerifyRun()
        {
            var s = NewWorld(45);
            var ctx = NewCtx(s);
            Tick.T0_ValidateCommands(ctx);
            Tick.T16_PriceFormation(ctx);
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Listed) s.PHat[c] = new Money(s.PHat[c].Raw * 101 / 100);

            // **最上位の Verify.Run を通す**（I-1〜I-7 も一緒に走るため r.Ok は見ない）。
            VerifyResult r = Verify.Run(ctx);
            Assert.Contains(r.Violations, v => v.Id == "INV-M-PHAT");
            _o.WriteLine($"[配線検査] Verify.Run 経由で INV-M-PHAT に到達（総違反 {r.Violations.Count} 件）");
        }

        /// <summary>
        /// **`TickCtx.VerificationHook`（＝ `T18` が実際に呼ぶ口）から到達することの検査。**
        ///
        /// **叩くのは「合成ルートが実際に据えたフック」そのもの**（`Tick.DefaultVerificationHook`）である。
        /// テスト内で作った別のラムダを載せると、**本番が使うフックとは別物を検査してしまう。**
        /// 既定は `TestBootstrap`（`[ModuleInitializer]`）が全数実行の前に一度だけ据えている
        /// ∴ **どの順序で走っても同じものを見る**（判定記録 74）。
        /// </summary>
        [Fact]
        public void T18_PositiveControl_ReachesModule_Through_T18VerifyHook()
        {
            Action<TickCtx>? installed = Tick.DefaultVerificationHook;
            Assert.NotNull(installed);          // 既定が据わっていること自体が前提

            var s = NewWorld(46);
            var ctx = NewCtx(s);
            ctx.VerificationHook = installed;   // **グローバルには触れない**
            Tick.T0_ValidateCommands(ctx);
            Tick.T16_PriceFormation(ctx);
            for (int c = 0; c < Dim.Companies; c++)
                if (s.CompaniesArr[c].Listed) s.PHat[c] = new Money(s.PHat[c].Raw * 101 / 100);

            var ex = Assert.Throws<InvariantViolationException>(() => Tick.T18_Verify(ctx));
            Assert.Contains(ex.Result.Violations, v => v.Id == "INV-M-PHAT");
            _o.WriteLine($"[配線検査] T18_Verify → TickCtx.VerificationHook 経由で INV-M-PHAT に到達");
        }

        private static TickCtx NewCtx(WorldState s) => new TickCtx
        {
            S = s,
            Buf = new Carrier.Core.Ledger.LedgerBuffer(),
            Ev = new Carrier.Core.Commands.EventBuffer(),
            Commands = Array.Empty<ICommand>(),
        };
    }
}

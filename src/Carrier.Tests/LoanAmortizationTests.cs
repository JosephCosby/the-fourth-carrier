using System;
using System.Collections.Generic;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public sealed class LoanAmortizationTests
    {
        private const long Seed = 20260903;
        private const int PlayerSlot = 0;
        private static readonly EntityId Player = new EntityId(PlayerSlot + 1);
        private const int PassiveTicks = EconParams.LLoanTicks;   // 実装の既定（固定40）

        private readonly ITestOutputHelper _o;
        public LoanAmortizationTests(ITestOutputHelper o) => _o = o;

        // ── 補助 ────────────────────────────────────────────────────────────────

        /// <summary>当ティックの元帳（`#29 fs_ledger_tick`）から会社別の `P-11` 記帳額（借方正）を合計する。</summary>
        private static long InterestPostedThisTick(WorldState s, EntityId co)
        {
            long sum = 0;
            for (int i = 0; i < s.FsLedgerTick.Count; i++)
            {
                JournalEntry e = s.FsLedgerTick[i];
                if (e.Company == co && e.Account == Account.P11_InterestExpense) sum += e.Amount.Raw;
            }
            return sum;
        }

        private static int NonZeroScheduleEntries(WorldState s, int c)
        {
            int n = 0;
            for (int k = 0; k < Dim.DebtScheduleLen; k++)
                if (s.DebtSchedule[c * Dim.DebtScheduleLen + k].Raw != 0) n++;
            return n;
        }

        /// <summary>会社 `c` の `#35 debt_schedule` 全 60 スロットの合計（元本の未消化残高）。</summary>
        private static long ScheduleSum(WorldState s, int c)
        {
            long sum = 0;
            for (int k = 0; k < Dim.DebtScheduleLen; k++)
                sum += s.DebtSchedule[c * Dim.DebtScheduleLen + k].Raw;
            return sum;
        }

        /// <summary>借入を実行し、実行後の世界を返す（前提の再確認込み）。</summary>
        private WorldState DrawLoan(WorldState s, Money draw, out Money debtBefore, out Money debtAfter)
        {
            debtBefore = s.Debt[PlayerSlot];
            var (next, verify, ctx) = M2Fixture.Step(s, new DrawOrRepayLoan(Player, draw, IsRepay: false));
            debtAfter = next.Debt[PlayerSlot];
            _o.WriteLine($"借入: 申込={draw.Raw} Debt {debtBefore.Raw} → {debtAfter.Raw} " +
                         $"(棄却 {ctx.Rejected.Count} 件 / 検証違反 {verify.Violations.Count} 件)");
            Assert.Empty(ctx.Rejected);
            Assert.True(debtAfter.Raw == debtBefore.Raw + draw.Raw,
                $"前提: 借入が全額実行されること（実測 増分={debtAfter.Raw - debtBefore.Raw} 申込={draw.Raw}）");
            return next;
        }

        /// <summary>コマンド無しで `ticks` ティック進め、各ティックの元本・利払いを記録する。</summary>
        private WorldState RunPassive(WorldState s, int ticks, List<long> debtTrace, List<long> interestTrace)
        {
            for (int k = 1; k <= ticks; k++)
            {
                var (next, verify, _) = M2Fixture.Step(s);
                s = next;
                long debt = s.Debt[PlayerSlot].Raw;
                long interest = InterestPostedThisTick(s, Player);
                int slot = PlayerSlot * Dim.InterestMa4Len + ((s.Tick.Value - 1) % Dim.InterestMa4Len);
                debtTrace.Add(debt);
                interestTrace.Add(interest);
                if (k <= 8 || k % 8 == 0 || k == ticks)
                    _o.WriteLine($"  tick={s.Tick.Value - 1}: Debt={debt} P11(当ティック)={interest} " +
                                 $"interest_ma4[slot]={s.InterestMa4[slot].Raw} 検証違反={verify.Violations.Count}");
            }
            return s;
        }

        [Fact]
        public void Debt_DeclinesAutomatically_AfterDraw_WithoutManualRepayment()
        {
            WorldState s = M2Fixture.Create(Seed);
            s = DrawLoan(s, new Money(1_000_000_000L), out Money debt0, out Money debtAfterDraw);

            var debtTrace = new List<long>();
            var interestTrace = new List<long>();
            s = RunPassive(s, PassiveTicks, debtTrace, interestTrace);

            long debtEnd = debtTrace[debtTrace.Count - 1];
            long interestTotal = 0;
            foreach (long v in interestTrace) interestTotal += v;
            _o.WriteLine($"要約: Debt 借入前={debt0.Raw} 借入直後={debtAfterDraw.Raw} {PassiveTicks}ティック後={debtEnd} " +
                         $"/ 利払い合計={interestTotal} / 元本減少={debtAfterDraw.Raw - debtEnd}");

            Assert.True(debtEnd < debtAfterDraw.Raw,
                $"自動償還が観測されない: Debt 借入直後={debtAfterDraw.Raw} → {PassiveTicks}ティック後={debtEnd}" +
                $"（差={debtAfterDraw.Raw - debtEnd}。利払い合計={interestTotal}）");

            Assert.Equal(debt0.Raw, debtEnd);
            Assert.Equal(0, NonZeroScheduleEntries(s, PlayerSlot));
        }

        [Fact]
        public void DebtSchedule_IsWritten_AfterDraw()
        {
            WorldState s = M2Fixture.Create(Seed);
            Assert.Equal(0, NonZeroScheduleEntries(s, PlayerSlot));   // 前提: 初期は全零

            s = DrawLoan(s, new Money(1_000_000_000L), out _, out _);
            int afterDraw = NonZeroScheduleEntries(s, PlayerSlot);

            var dt = new List<long>(); var it = new List<long>();
            s = RunPassive(s, 4, dt, it);
            int afterTicks = NonZeroScheduleEntries(s, PlayerSlot);
            _o.WriteLine($"debt_schedule 非零要素数: 借入直後={afterDraw} 4ティック後={afterTicks}（全 {Dim.DebtScheduleLen} 要素）");

            Assert.Equal(EconParams.LLoanTicks, afterDraw);
            Assert.Equal(EconParams.LLoanTicks - 4, afterTicks);
        }

        [Fact]
        public void LLoanTicks_MustStayBelowDebtScheduleLen_ToAvoidSameTickAliasing()
        {
            Assert.True(EconParams.LLoanTicks < Dim.DebtScheduleLen,
                $"L_loan（{EconParams.LLoanTicks}）は Dim.DebtScheduleLen（{Dim.DebtScheduleLen}）未満でなければ" +
                "ならない——等しいと k=LLoanTicks の dueTick が同ティックへ折り返り、" +
                "引出しと同じ T10 が最終回を即座に消化してしまう（本来の期日には何も起きない）。");
        }

        [Fact]
        public void DebtSchedule_OverlappingDraws_BothFullyAmortize_WithoutLeakingOrDoubling()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money bulletBefore = s.Debt[PlayerSlot];

            s = DrawLoan(s, new Money(1_000_000_000L), out _, out _);

            var dt1 = new List<long>(); var it1 = new List<long>();
            s = RunPassive(s, 20, dt1, it1);   // 20 ティック経過（1 本目の前半 20 期はもう消化済み）

            Money dueBeforeDraw2 = s.DebtSchedule[PlayerSlot * Dim.DebtScheduleLen + (s.Tick.Value % Dim.DebtScheduleLen)];
            Money debtBeforeDraw2 = s.Debt[PlayerSlot];

            var (afterDraw2, verify2, ctx2) =
                M2Fixture.Step(s, new DrawOrRepayLoan(Player, new Money(1_000_000_000L), IsRepay: false));
            Assert.Empty(ctx2.Rejected);
            long actualCredited2 = afterDraw2.Debt[PlayerSlot].Raw - debtBeforeDraw2.Raw + dueBeforeDraw2.Raw;
            _o.WriteLine($"2本目引出し: Debt {debtBeforeDraw2.Raw} → {afterDraw2.Debt[PlayerSlot].Raw}" +
                         $"（同ティックで発火した1本目の当該期元本={dueBeforeDraw2.Raw}。実質増分={actualCredited2}）" +
                         $"（棄却 {ctx2.Rejected.Count} 件 / 検証違反 {verify2.Violations.Count} 件。" +
                         "1本目の当該期の元本も同ティックで一緒に減るため見かけの増分は申込額と一致しない）");
            Assert.Equal(1_000_000_000L, actualCredited2);
            s = afterDraw2;

            // 2本目の起点（t+20。ここでは Step 実行時点の s.Tick）から L_loan(=40) 期進めれば、
            // 1本目の残存分・2本目の全期とも期日を過ぎる
            // （1本目は t+1..t+40、2本目は t+21..t+60。重なりは t+21..t+40 の 20 期）。
            var dt2 = new List<long>(); var it2 = new List<long>();
            s = RunPassive(s, EconParams.LLoanTicks, dt2, it2);

            long debtFinal = s.Debt[PlayerSlot].Raw;
            long scheduleSumFinal = ScheduleSum(s, PlayerSlot);
            _o.WriteLine($"重ね合わせ完済後: Debt={debtFinal}（バレット前提={bulletBefore.Raw}）" +
                         $" schedule残高合計={scheduleSumFinal} 非零件数={NonZeroScheduleEntries(s, PlayerSlot)}");

            Assert.Equal(bulletBefore.Raw, debtFinal);
            Assert.Equal(0, scheduleSumFinal);
            Assert.Equal(0, NonZeroScheduleEntries(s, PlayerSlot));
        }

        [Fact]
        public void ManualRepay_CancelsScheduledInstallments_SoExistingBulletBalanceIsNotDrainedToo()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money bulletBefore = s.Debt[PlayerSlot];

            s = DrawLoan(s, new Money(1_000_000_000L), out _, out Money debtAfterDraw);

            // 翌ティックに、引出した額をそのまま手動返済する。
            var (afterRepay, _, ctxRepay) =
                M2Fixture.Step(s, new DrawOrRepayLoan(Player, new Money(1_000_000_000L), IsRepay: true));
            Assert.Empty(ctxRepay.Rejected);
            s = afterRepay;
            long debtRightAfterRepay = s.Debt[PlayerSlot].Raw;
            _o.WriteLine($"手動返済直後: Debt={debtRightAfterRepay}（バレット前提={bulletBefore.Raw}） " +
                         $"schedule残高合計={ScheduleSum(s, PlayerSlot)}");
            Assert.Equal(bulletBefore.Raw, debtRightAfterRepay);   // 前提: 返済直後はバレット残高ちょうど

            var dt = new List<long>(); var it = new List<long>();
            s = RunPassive(s, EconParams.LLoanTicks, dt, it);   // スケジュールが最後まで発火しきるまで進める

            long debtFinal = s.Debt[PlayerSlot].Raw;
            _o.WriteLine($"{EconParams.LLoanTicks}ティック後: Debt={debtFinal}（バレット前提={bulletBefore.Raw}） " +
                         $"schedule残高合計={ScheduleSum(s, PlayerSlot)}");

            Assert.True(debtFinal == bulletBefore.Raw,
                $"手動返済で完済したはずの引出し分がスケジュールから追加で償還され、既存バレット残高が" +
                $"漏れて減っている: バレット前提={bulletBefore.Raw} 実測={debtFinal}（差={bulletBefore.Raw - debtFinal}）");
        }

        [Fact]
        public void ManualRepay_PartialRepayment_PreservesNearestDueInstallment_CancelsFarthestFirst()
        {
            WorldState s = M2Fixture.Create(Seed);
            s = DrawLoan(s, new Money(1_000_000_000L), out _, out Money debtAfterDraw);

            const long RepayAmount = 100_000_000L;
            const long FirstPeriodPrincipal = 20_688_521L;   // 10 億を今の r_b で元利均等にしたときの 1 回目の元本（金利が変わると変わる）

            var (afterRepay, _, ctxRepay) =
                M2Fixture.Step(s, new DrawOrRepayLoan(Player, new Money(RepayAmount), IsRepay: true));
            Assert.Empty(ctxRepay.Rejected);
            s = afterRepay;

            long debtAfter = s.Debt[PlayerSlot].Raw;
            long scheduleSumAfter = ScheduleSum(s, PlayerSlot);
            long expectedDebt = debtAfterDraw.Raw - RepayAmount - FirstPeriodPrincipal;
            long expectedScheduleSum = 1_000_000_000L - RepayAmount - FirstPeriodPrincipal;
            _o.WriteLine($"部分返済({RepayAmount})直後: Debt={debtAfter}（期待={expectedDebt}） " +
                         $"schedule残高合計={scheduleSumAfter}（期待={expectedScheduleSum}）");

            Assert.Equal(expectedDebt, debtAfter);
            Assert.Equal(expectedScheduleSum, scheduleSumAfter);
        }

        // ══════════════════════════════════════════════════════════════════════
        //  B. 対照（今緑）——観測手段そのものが効いていることの固定
        // ══════════════════════════════════════════════════════════════════════

        /// <summary>
        /// **陰性対照**: 手動返済（`IsRepay=true`）は `Debt` をちょうど返済額だけ減らす。
        /// ∴ 本ファイルの観測点（`s.Debt`）は元本の変化を確かに捉える。
        /// </summary>
        [Fact]
        public void Control_ManualRepay_ReducesDebtByExactlyTheAmount()
        {
            WorldState s = M2Fixture.Create(Seed);
            Money before = s.Debt[PlayerSlot];
            Assert.True(before.Raw > 0, "前提: fixture は有利子負債を持つ");

            var repay = new Money(250_000_000L);
            var (next, _, ctx) = M2Fixture.Step(s, new DrawOrRepayLoan(Player, repay, IsRepay: true));
            _o.WriteLine($"手動返済 {repay.Raw}: Debt {before.Raw} → {next.Debt[PlayerSlot].Raw}（棄却 {ctx.Rejected.Count} 件）");

            Assert.Empty(ctx.Rejected);
            Assert.Equal(before.Raw - repay.Raw, next.Debt[PlayerSlot].Raw);
        }

        /// <summary>
        /// **陰性対照**: 有利子負債がある間、利払い（`P-11`・S3）は毎ティック正の額で記帳される。
        /// ∴ 「利息だけが計上され元本が不変」の前半（利息の計上）は実機で成立している。
        /// </summary>
        [Fact]
        public void Control_InterestIsPostedEveryTick_WhileDebtOutstanding()
        {
            WorldState s = M2Fixture.Create(Seed);
            s = DrawLoan(s, new Money(1_000_000_000L), out _, out _);

            var debtTrace = new List<long>(); var interestTrace = new List<long>();
            RunPassive(s, 8, debtTrace, interestTrace);

            for (int k = 0; k < interestTrace.Count; k++)
                Assert.True(interestTrace[k] > 0, $"tick 目 {k + 1} の P-11 記帳が正でない（実測 {interestTrace[k]}）");
        }
    }
}

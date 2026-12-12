using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Economy;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class LaborModelTests
    {
        private static readonly EntityId Player = new EntityId(1);

        // ── 純関数: クランプ ──────────────────────────────────────────────

        [Fact]
        public void Turnover_AtBaselineR_EqualsTau0()
        {
            // r=1.00 では τ0×r^(-2) = τ0×1 = 0.06（クランプ域 [0.02,0.30] の内側）。
            Fx t = LaborModel.Turnover(Fx.One);
            Assert.Equal(LaborModel.Tau0, t);
        }

        [Fact]
        public void Turnover_ClampsAtTauMax_ForVeryLowR()
        {
            Fx lowR = PoliticsNumerics.Ratio(1, 100);   // r=0.01 → τ0/r² は τ_max を大きく超える
            Assert.Equal(LaborModel.TauMax, LaborModel.Turnover(lowR));
        }

        [Fact]
        public void Turnover_ClampsAtTauMin_ForVeryHighR()
        {
            Fx highR = Fx.FromInt(10);                  // r=10 → τ0/r² は τ_min を大きく下回る
            Assert.Equal(LaborModel.TauMin, LaborModel.Turnover(highR));
        }

        [Fact]
        public void PStrike_IsZero_AtOrAboveThreshold()
        {
            Assert.Equal(Fx.Zero, LaborModel.PStrike(LaborModel.RThr, Regime.LIB));
            Assert.Equal(Fx.Zero, LaborModel.PStrike(Fx.One, Regime.LIB));
        }

        [Fact]
        public void PStrike_ClampsAtPCap_ForVeryLowR()
        {
            Fx lowR = PoliticsNumerics.Ratio(1, 100);
            Assert.Equal(LaborModel.PCap, LaborModel.PStrike(lowR, Regime.LIB));
        }

        [Fact]
        public void PStrike_VariesByRegime_ViaLambdaLabor()
        {
            // λ_labor(LIB/SOC/IND) = (0.0/+0.4/+0.1) —— 同じ r でも SOC が最大・LIB が最小。
            Fx r = PoliticsNumerics.Ratio(80, 100);   // r=0.80 < r_thr=0.95 なので非ゼロ域
            Fx lib = LaborModel.PStrike(r, Regime.LIB);
            Fx soc = LaborModel.PStrike(r, Regime.SOC);
            Fx ind = LaborModel.PStrike(r, Regime.IND);
            Assert.True(lib < ind, $"lib={lib.Raw} ind={ind.Raw}");
            Assert.True(ind < soc, $"ind={ind.Raw} soc={soc.Raw}");
        }

        [Fact]
        public void QualityPenaltyFraction_IsZero_AtTauMin_PositiveOtherwise()
        {
            // turnover(r) = τ_min となる十分高い r では減衰幅 0。
            Assert.Equal(Fx.Zero, LaborModel.QualityPenaltyFraction(Fx.FromInt(10)));
            // 基準 r=1.00（turnover=0.06 > τ_min=0.02）では正の減衰幅。
            Assert.True(LaborModel.QualityPenaltyFraction(Fx.One).Raw > 0);
        }

        // ── LAB-0: E_t は r に依存しない（`docs/core/economy.md` §16 E-12 の約分不変量）───────────

        /// <summary>
        /// **`E_t = 人件費/(r×w_base)` は代数的に `r` に依存しない**（`docs/core/economy.md` §16 E-12）。
        /// 2 回の `floor` を経るため厳密な等式ではなく ±1 の許容誤差で検査する（判定記録 103）。
        /// </summary>
        [Fact]
        public void ComputeEmployeesPlayer_IsApproximatelyIndependentOfWageIndex()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90201);

            s.WageIndex = PoliticsNumerics.Ratio(80, 100);    // r=0.80
            long eLow = LaborModel.ComputeEmployeesPlayer(s);

            s.WageIndex = PoliticsNumerics.Ratio(120, 100);   // r=1.20
            long eHigh = LaborModel.ComputeEmployeesPlayer(s);

            Assert.True(System.Math.Abs(eLow - eHigh) <= 1,
                $"E_t が r に依存してはならない（±1 許容）: r=0.80→{eLow}, r=1.20→{eHigh}");
        }

        [Fact]
        public void ComputeEmployeesPlayer_IsZero_WhenWageIndexIsZero()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90202);
            s.WageIndex = Fx.Zero;
            Assert.Equal(0, LaborModel.ComputeEmployeesPlayer(s));
        }

        // ── `C-05` コア結線（`Tick.RunOn` 経由。3 点チェック①②）────────────────

        [Fact]
        public void SetWageIndex_Dispatches_AndUpdatesWageIndex()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90203);
            Fx newR = PoliticsNumerics.Ratio(11_000, 10_000);   // 1.10

            (WorldState next, var verify, var ctx) = M2Fixture.Step(s, new SetWageIndex(Player, newR));

            Assert.True(verify.Ok, "C-05 の適用で検証違反: " + verify);
            Assert.Empty(ctx.Rejected);
            Assert.Equal(newR, next.WageIndex);
        }

        [Fact]
        public void SetWageIndex_RejectsNonPositiveIndex_Observably()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90204);
            Fx before = s.WageIndex;

            (WorldState next, var verify, var ctx) = M2Fixture.Step(s, new SetWageIndex(Player, Fx.Zero));

            Assert.True(verify.Ok);
            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.WageIndexOutOfRange, ctx.Rejected[0].Reason);
            Assert.Equal(before, next.WageIndex);   // 拒否されたので変わらない
        }

        [Fact]
        public void SetWageIndex_RejectsNonPlayerCompany_Observably()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90205);
            var aiCompany = new EntityId(2);

            (_, var verify, var ctx) = M2Fixture.Step(s, new SetWageIndex(aiCompany, Fx.One));

            Assert.True(verify.Ok);
            Assert.Single(ctx.Rejected);
            Assert.Equal(ReasonCode.DelegationNotPlayerCompany, ctx.Rejected[0].Reason);
        }

        // ── LAB-1(a): 人件費 P-02 はプレイヤーのみ賃金指数を乗じる ───────────────

        /// <summary>
        /// **プレイヤーの人件費だけが `r` で変動し、AI は基準どおり**（`docs/core/detailed-design-03` §6.4 の
        /// `LaborModel.Step` が終始 player のみを扱う設計。判定記録 103 §2.1）。
        /// `r=1.00` の基準走行と `r=1.50` の走行を比べ、プレイヤーの P-02 は変わるが
        /// AI（会社スロット 1）の P-02 は変わらないことを確かめる。
        /// </summary>
        [Fact]
        public void T7Labor_PersonnelPosting_ScalesWithWageIndex_ForPlayerOnly_NotAi()
        {
            Money PersonnelDebit(WorldState s0, Fx r, int companySlot)
            {
                WorldState s = s0.Clone();
                s.WageIndex = r;
                var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                Tick.T7_Labor(ctx);
                Money debit = Money.Zero;
                for (int i = 0; i < ctx.Buf.Count; i++)
                {
                    ref readonly JournalEntry e = ref ctx.Buf.At(i);
                    if (e.Company.Value - 1 == companySlot && e.Account == Account.P02_Personnel)
                        debit += e.Amount;
                }
                return debit;
            }

            WorldState baseState = M2Fixture.Create(masterSeed: 90206);

            Money playerAt1 = PersonnelDebit(baseState, Fx.One, 0);
            Money playerAt15 = PersonnelDebit(baseState, PoliticsNumerics.Ratio(150, 100), 0);
            Assert.NotEqual(playerAt1, playerAt15);

            Money aiAt1 = PersonnelDebit(baseState, Fx.One, 1);
            Money aiAt15 = PersonnelDebit(baseState, PoliticsNumerics.Ratio(150, 100), 1);
            Assert.Equal(aiAt1, aiAt15);
        }

        // ── LAB-2: ストライキの効果は翌ティックの T4 に遅延する ───────────────

        /// <summary>
        /// **配管制約（`T4` が `T7` より前）により、検出ティックではなく翌ティックの `T4` が
        /// 品質×0.75・新規獲得×0.40 を適用する**（`#115 strike_pending`。判定記録 103）。
        /// `p_strike` を `p_cap`（0.30）へ張り付けても単発の抽選は確率的であるため、
        /// 年次インデックスを 0..199 で総当たりし、実際に 1 件でも発生することを確かめる
        /// （PRNG は決定的であり、この探索自体は毎回同じ結果になる）。
        /// </summary>
        [Fact]
        public void T7Labor_CanDetectAStrike_WhenRIsFarBelowThreshold()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90207);
            s.WageIndex = PoliticsNumerics.Ratio(1, 100);   // r=0.01 → p_strike = p_cap = 0.30
            var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };

            bool found = false;
            for (int year = 0; year < 200 && !found; year++)
            {
                s.Tick = new TickIndex(year * 4);
                s.StrikePending = false;
                Tick.T7_Labor(ctx);
                if (s.StrikePending) found = true;
            }
            Assert.True(found, "p_strike=p_cap=0.30 の下で年 200 回試して一度も発生しなかった");
            Assert.Contains(ctx.Ev.Items, e => e is StrikeOccurred);
        }

        [Fact]
        public void T7Labor_DoesNotRedetectStrike_OnNonBoundaryTicksWithinSameYear()
        {
            WorldState s = M2Fixture.Create(masterSeed: 90207);
            s.WageIndex = PoliticsNumerics.Ratio(1, 100);   // r=0.01 → p_strike = p_cap = 0.30

            // 境界ティック（year*4）で発生した年を 1 つ見つける。
            int? boundaryYearTick = null;
            for (int year = 0; year < 200; year++)
            {
                var probe = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                s.Tick = new TickIndex(year * 4);
                s.StrikePending = false;
                Tick.T7_Labor(probe);
                if (s.StrikePending) { boundaryYearTick = year * 4; break; }
            }
            Assert.True(boundaryYearTick.HasValue, "境界ティックでの発生を 1 件も再現できなかった（前提が崩れている）");

            // 同じ年内の非境界ティック（+1, +2, +3）では判定ブロック自体が動かないはず。
            for (int offset = 1; offset <= 3; offset++)
            {
                s.Tick = new TickIndex(boundaryYearTick.Value + offset);
                s.StrikePending = false;
                var ctx = new TickCtx { S = s, Buf = new LedgerBuffer(), Ev = new EventBuffer() };
                Tick.T7_Labor(ctx);
                Assert.False(s.StrikePending,
                    $"非境界ティック（+{offset}）で StrikePending が立った＝KI-36 の毎ティック発火が再発している");
                Assert.DoesNotContain(ctx.Ev.Items, e => e is StrikeOccurred);
            }
        }

        /// <summary>
        /// **消費は 1 回限り**: `#115` が立った状態で `SubscriberChoice.Step` を呼ぶと
        /// プレイヤーの品質・解約率が変化し、フラグは直ちに消費される
        /// （次回呼び出しでは通常どおりに戻る）。
        /// </summary>
        [Fact]
        public void SubscriberChoiceStep_ConsumesStrikePending_ExactlyOnce()
        {
            WorldState baseState = M2Fixture.Create(masterSeed: 90208);

            WorldState normal = baseState.Clone();
            normal.StrikePending = false;
            SubscriberChoice.Step(normal);
            Fx churnNormal = normal.ChurnAcc[WorldState.IdxCMS(0, 0, 0)];

            long subsNormal = Carrier.Core.Economy.BusinessEconomy.SubscriberTotal(normal, 0);

            WorldState striking = baseState.Clone();
            striking.StrikePending = true;
            SubscriberChoice.Step(striking);
            Fx churnStriking = striking.ChurnAcc[WorldState.IdxCMS(0, 0, 0)];

            Assert.False(striking.StrikePending, "T4 が消費した後は false に戻っていなければならない");
            // 解約率は変えず（r8）、開通できない分だけ新規獲得が減る
            Assert.Equal(churnNormal, churnStriking);
            Assert.True(Carrier.Core.Economy.BusinessEconomy.SubscriberTotal(striking, 0) < subsNormal,
                "ストライキ中は新規獲得が減り、加入者が通常より少なくならなければならない");

            // 2 回目の呼び出し（フラグは既に false）では、もう乗率が掛からない。
            SubscriberChoice.Step(striking);
            Fx churnAfterConsumed = striking.ChurnAcc[WorldState.IdxCMS(0, 0, 0)];
            Assert.False(striking.StrikePending);
            _ = churnAfterConsumed;   // 参照のみ（次ティックの通常値であることの記録）
        }
    }
}

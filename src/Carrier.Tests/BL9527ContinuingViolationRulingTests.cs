using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;
using Xunit.Abstractions;

namespace Carrier.Tests
{
    public class BL9527ContinuingViolationRulingTests
    {
        private readonly ITestOutputHelper _o;
        public BL9527ContinuingViolationRulingTests(ITestOutputHelper o) => _o = o;

        private const long Seed = 20260828;

        private static void MakeUsoCompliant(WorldState s, int slot)
        {
            M3Fixture.SetCovAll(s, slot, 6_500);
            for (int m = 0; m < Dim.Markets; m++)
                M3Fixture.SetEquip(s, slot, m, 2, 1, 1);   // gen 2 -> QualityTier = 2 >= UsoMinQualityTier
        }

        // ══════════════════════ 条件 1（免許マイルストーン未達） ══════════════════════

        /// <summary>
        /// 期限超過から旧 lookback（8 ティック）を大きく超えても、マイルストーンが未達のまま
        /// （＝継続中）なら条件 1 は成立し続ける。
        /// </summary>
        [Fact]
        public void Condition1_ContinuingMilestoneMiss_StaysTrueBeyondTheOldLookbackWindow()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            s.Licenses[li] = lic;

            Assert.True(LawParams.RulingLookbackTicks < 50, "前提: 旧 lookback は 50 ティックより短い");
            s.Tick = new TickIndex(50);   // 期限超過から旧 lookback（8）の 6 倍超

            Assert.True(RulingEngine.OpenConditionMet(s, p),
                "継続中のマイルストーン未達は、期限超過から8ティックを過ぎても条件を満たし続けるはず（BL-95-27）");
        }

        [Fact]
        public void Condition1_ResolvedMilestone_NoLongerTriggers()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = true } };
            s.Licenses[li] = lic;
            s.Tick = new TickIndex(50);

            Assert.False(RulingEngine.OpenConditionMet(s, p));
        }

        /// <summary>免許が `Active` でなくなれば（失効・剥奪・返上）条件 1 は不成立へ戻る（自然な終端）。</summary>
        [Fact]
        public void Condition1_LicenseNoLongerActive_NoLongerTriggers()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            lic.Status = LicenseStatus.Revoked;
            s.Licenses[li] = lic;
            s.Tick = new TickIndex(50);

            Assert.False(RulingEngine.OpenConditionMet(s, p));
        }

        // ══════════════════════ 条件 2（USO 最低水準の割り込み） ══════════════════════

        /// <summary>
        /// 割り込み開始から旧 lookback（8 ティック）を大きく超えても、`#96 uso_breach_since` が
        /// 非 0（＝継続中）なら条件 2 は成立し続ける。
        /// **`since = TickIndex(1)`（0 ではない）を使う**——0 は「違反なし」の標識（F-27）と衝突するため。
        /// </summary>
        [Fact]
        public void Condition2_ContinuingUsoBreach_StaysTrueBeyondTheOldLookbackWindow()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);
            s.Tick = new TickIndex(50);

            Assert.True(RulingEngine.OpenConditionMet(s, p),
                "継続中のUSO割り込みは、開始から8ティックを過ぎても条件を満たし続けるはず（BL-95-27）");
        }

        /// <summary>水準回復（`uso_breach_since` が 0 リセット）すれば条件 2 は不成立へ戻る（自然な終端）。</summary>
        [Fact]
        public void Condition2_ResolvedBreach_NoLongerTriggers()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(0);   // 0 ＝ 未割込み（標識）
            s.Tick = new TickIndex(50);

            Assert.False(RulingEngine.OpenConditionMet(s, p));
        }

        // ══════════════════════ 200 ティック駆動（恒久沈黙の解消を実証） ══════════════════════

        [Fact]
        public void Drive200Ticks_SingleContinuingMilestoneMiss_RulingOpensRepeatedly_NotPermanentlySilenced()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            var setupEv = new EventBuffer();
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, setupEv);
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            // 期限を極めて早く設定する（第 2 ティックには確実に超過している）。目標 100% は
            // 設備 0（未投資）の会社には到達不能——ずっと未達のまま「継続中」になる。
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(2), TargetCov = Fx.One, Met = false } };
            s.Licenses[li] = lic;
            MakeUsoCompliant(s, 0);   // 条件2（USO）の混入を断つ

            var (buf, ev) = M3Fixture.Buffers();
            M3Fixture.Advance(s, p, buf, ev, 200);

            int opened = M3Fixture.CountEvents<LawEvent.RulingOpened>(ev);
            _o.WriteLine($"200 ティックでの裁定開催件数: {opened}");
            Assert.True(opened > 0,
                "200ティック駆動しても裁定が1度も開かれない ＝ 恒久沈黙（BL-95-27 是正前の欠陥）が再現している");

            Assert.True(opened >= 2,
                "1回のみの開催では『継続する状態を毎回拾う』ことの証明として弱い（周期的な再開催を期待する）");
        }

        /// <summary>
        /// 対照（緑）: マイルストーンを早期に達成させると、以後の 200 ティックで裁定開催が
        /// （条件 1 経由では）起こらないこと——「継続中でなくなれば自然に止まる」ことの確認。
        /// `Drive200Ticks_SingleContinuingMilestoneMiss_...` と同じく `MakeUsoCompliant` で
        /// 条件 2（USO）の混入を断つ。
        /// </summary>
        [Fact]
        public void Drive200Ticks_MilestoneCuredEarly_StopsTriggeringCondition1()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);
            var setupEv = new EventBuffer();
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, setupEv);
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            // 目標をすでに満たしている状態にする（Met=true）——「継続中の違反」が最初から存在しない。
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(2), TargetCov = Fx.One, Met = true } };
            s.Licenses[li] = lic;
            MakeUsoCompliant(s, 0);   // 条件2（USO）の混入を断つ

            var (buf, ev) = M3Fixture.Buffers();
            M3Fixture.Advance(s, p, buf, ev, 200);

            // 条件1経由の開催が無いことの直接確認（他条件はこの最小世界では成立しないため
            // RulingOpened 総数が 0 であることでそのまま確認できる）。
            Assert.Equal(0, M3Fixture.CountEvents<LawEvent.RulingOpened>(ev));
        }
    }
}

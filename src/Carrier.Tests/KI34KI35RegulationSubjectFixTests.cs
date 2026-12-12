using Carrier.Core.Commands;
using Carrier.Core.Law;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    public class KI34KI35RegulationSubjectFixTests
    {
        private const long Seed = 20260830;

        /// <summary>AI（自社でない）の免許のマイルストーン未達だけでは条件 1 は成立しないはず。</summary>
        [Fact]
        public void Condition1_AiOnlyMilestoneMiss_DoesNotTrigger()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId aiHolder = M3Fixture.Id(s, 1);        // AI（slot 1）
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), aiHolder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            s.Licenses[li] = lic;
            s.Tick = new TickIndex(50);

            Assert.False(RulingEngine.OpenConditionMet(s, p),
                "AI（自社でない）のマイルストーン未達だけで裁定チャネルが開くのは主語の取り違え（KI-35）");
        }

        /// <summary>対照（回帰防止）: 自社（プレイヤー）のマイルストーン未達は引き続き条件 1 を成立させる。</summary>
        [Fact]
        public void Condition1_PlayerMilestoneMiss_StillTriggers()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            EntityId holder = M3Fixture.Id(s, 0);          // プレイヤー
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.Milestones = new[] { new Milestone { Deadline = new TickIndex(0), TargetCov = Fx.One, Met = false } };
            s.Licenses[li] = lic;
            s.Tick = new TickIndex(50);

            Assert.True(RulingEngine.OpenConditionMet(s, p));
        }

        /// <summary>AI（slot 1）の USO 割り込みだけでは条件 2 は成立しないはず。</summary>
        [Fact]
        public void Condition2_AiOnlyUsoBreach_DoesNotTrigger()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            s.UsoBreachSince[WorldState.IdxCM(1, 0)] = new TickIndex(1);   // AI slot
            s.Tick = new TickIndex(50);

            Assert.False(RulingEngine.OpenConditionMet(s, p),
                "AI（自社でない）の USO 割り込みだけで裁定チャネルが開くのは主語の取り違え（KI-35）");
        }

        /// <summary>対照（回帰防止）: 自社（プレイヤー＝ slot 0）の USO 割り込みは引き続き条件 2 を成立させる。</summary>
        [Fact]
        public void Condition2_PlayerUsoBreach_StillTriggers()
        {
            WorldState s = M3Fixture.New(Seed);
            LawParams p = M3Fixture.P();
            s.UsoBreachSince[WorldState.IdxCM(0, 0)] = new TickIndex(1);   // player slot
            s.Tick = new TickIndex(50);

            Assert.True(RulingEngine.OpenConditionMet(s, p));
        }

        /// <summary>AI 免許の直近の制裁は `n_violation`（プレイヤーの不利度指数 a）に算入されないはず。</summary>
        [Fact]
        public void RecentViolationCount_AiSanctionOnly_NotCounted()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId aiHolder = M3Fixture.Id(s, 1);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), aiHolder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.SanctionStep = 1;
            lic.CurrentSanctionStep = 1;
            s.Tick = new TickIndex(10);
            lic.SanctionEnteredTick = s.Tick;   // 直近（lookback 内）
            s.Licenses[li] = lic;

            Assert.Equal(0, RulingEngine.RecentViolationCount(s));
        }

        /// <summary>対照（回帰防止）: 自社（プレイヤー）の直近の制裁は引き続き算入される。</summary>
        [Fact]
        public void RecentViolationCount_PlayerSanction_IsCounted()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId holder = M3Fixture.Id(s, 0);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.SanctionStep = 1;
            lic.CurrentSanctionStep = 1;
            s.Tick = new TickIndex(10);
            lic.SanctionEnteredTick = s.Tick;
            s.Licenses[li] = lic;

            Assert.Equal(1, RulingEngine.RecentViolationCount(s));
        }

        [Fact]
        public void RecentViolationCount_RecidivistGrant_DoesNotCountTheReGrantItself()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId holder = M3Fixture.Id(s, 0);
            var ev = new EventBuffer();
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, ev);
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.SanctionStep = 3;                       // 生涯値：過去に制裁段 3 まで達したことがある
            lic.Status = LicenseStatus.Revoked;          // 剥奪 → 同一 (band,gen) は再利用対象になる
            s.Licenses[li] = lic;

            s.Tick = new TickIndex(100);
            EntityId lid2 = LicenseGrant.Grant(s, 4, 3, 2, new Money(2_000_000), holder, ev);
            Assert.Equal(lid, lid2);                     // 前提: 同一免許レコードの再利用（新規発行ではない）

            License reGranted = s.Licenses[LicenseRules.IndexOf(s, lid2)];
            Assert.Equal(0, reGranted.CurrentSanctionStep);           // 再基準化の前提確認（RecidivistEntryStep=0）
            Assert.Equal(s.Tick.Value, reGranted.SanctionEnteredTick.Value); // 時計も再基準化されている

            Assert.Equal(0, RulingEngine.RecentViolationCount(s));
        }

        /// <summary>対照（回帰防止）: 再取得ではない、実際に直近で制裁ラダーが進行したケースは引き続き算入される。</summary>
        [Fact]
        public void RecentViolationCount_RealRecentAdvance_IsCounted()
        {
            WorldState s = M3Fixture.New(Seed);
            EntityId holder = M3Fixture.Id(s, 0);
            EntityId lid = LicenseGrant.Grant(s, 4, 3, 2, new Money(1_000_000), holder, new EventBuffer());
            int li = LicenseRules.IndexOf(s, lid);
            License lic = s.Licenses[li];
            lic.SanctionStep = 1;
            lic.CurrentSanctionStep = 1;                 // 実際に段 1 まで進行中
            s.Tick = new TickIndex(5);
            lic.SanctionEnteredTick = s.Tick;
            s.Licenses[li] = lic;

            Assert.Equal(1, RulingEngine.RecentViolationCount(s));
        }
    }
}

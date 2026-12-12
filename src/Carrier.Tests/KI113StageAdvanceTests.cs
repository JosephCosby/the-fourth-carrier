using System.Linq;
using Carrier.Core.Campaign;
using Carrier.Core.Commands;
using Carrier.Core.Model;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class KI113StageAdvanceTests
    {
        private const int PlayerSlot = 0;
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>
        /// `CampaignJudgment.EvaluateAndRecord`の検査に必要な最小限の`WorldState`。
        /// `M2Fixture.Create`は`Stage = Growth`・全社に設備を配置済みで段階遷移の検査には
        /// 前提が多すぎる（`PlayerSubscribers`が既に5,000,000で`Founding`始点を作れない等）ため、
        /// `new WorldState()`（フィールド初期化子が全配列を`Dim`サイズで0初期化する）から
        /// 直接組む——`CampaignTests.Campaign2_...`の「`SubN`を直接操作する」手口と同じ理由付け。
        /// </summary>
        private static WorldState MakeWorld(Stage stage, long playerSubs)
        {
            var s = new WorldState { Tick = new TickIndex(0), Stage = stage };
            Company co = s.CompaniesArr[PlayerSlot];
            co.Id = Player;
            co.Kind = CompanyKind.Player;
            co.Active = true;
            s.CompaniesArr[PlayerSlot] = co;

            // 全国加入者の合計だけが判定に効く（`AuctionValuation.Subscribers`は全マーケット・
            // 全セグメントの合算）ため、1セルへ集約してよい。
            s.SubN[WorldState.IdxCMS(PlayerSlot, 0, 0)] = playerSubs;
            return s;
        }

        private static TickCtx Ctx(WorldState s) => new TickCtx { S = s, Ev = new EventBuffer() };

        private static void SetListed(WorldState s, bool listed)
        {
            Company co = s.CompaniesArr[PlayerSlot];
            co.Listed = listed;
            s.CompaniesArr[PlayerSlot] = co;
        }

        /// <summary>`Concentration.IsPresent`の`RequireActiveLicense`を満たす
        /// （帯域単位・マーケット一致要件は無いため、どれか1枚で全マーケット判定に効く）。</summary>
        private static void GrantPlayerLicense(WorldState s)
        {
            s.Licenses.Add(new License
            {
                Id = new EntityId(100),
                Holder = Player,
                Status = LicenseStatus.Active,
                Band = 0,
                Milestones = new Milestone[3],
            });
        }

        /// <summary>先頭`count`マーケットのカバレッジを100%にし、`Concentration.IsPresent`の
        /// 閾値（5%）を明らかに超えさせる——`Dim.Markets == 6`なので`count`は0〜6。</summary>
        private static void SetMarketsPresent(WorldState s, int count)
        {
            for (int m = 0; m < count; m++)
                s.Cov[WorldState.IdxCM(PlayerSlot, m)] = Fx.One;
        }

        [Fact]
        public void KI113_1_Founding_StaysFounding_WhenBelowThreshold_NoFalsePositive()
        {
            WorldState s = MakeWorld(Stage.Founding, playerSubs: 4_999_999);
            TickCtx ctx = Ctx(s);
            for (int i = 0; i < 5; i++)
            {
                s.Tick = new TickIndex(s.Tick.Value + 1);
                CampaignJudgment.EvaluateAndRecord(ctx);
                Assert.Equal(Stage.Founding, s.Stage);
            }
            Assert.DoesNotContain(ctx.Ev.Items, e => e is StageAdvancedToGrowth || e is StageAdvancedToNational);
        }

        [Fact]
        public void KI113_2_Founding_AdvancesToGrowth_WhenThresholdMet_AndFiresEvent()
        {
            WorldState s = MakeWorld(Stage.Founding, playerSubs: 5_000_000);
            TickCtx ctx = Ctx(s);
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);

            Assert.Equal(Stage.Growth, s.Stage);
            StageAdvancedToGrowth ev = Assert.Single(ctx.Ev.Items.OfType<StageAdvancedToGrowth>());
            Assert.Equal(s.Tick, ev.Tick);
            // 1ティック1段——同ティックでNationalまでは進まない（`if`/`else if`の排他分岐）。
            Assert.DoesNotContain(ctx.Ev.Items, e => e is StageAdvancedToNational);
        }

        [Fact]
        public void KI113_3_Growth_StaysGrowth_WhenNotListed_EvenIfMarketsMeetThreshold()
        {
            WorldState s = MakeWorld(Stage.Growth, playerSubs: 5_000_000);
            GrantPlayerLicense(s);
            SetMarketsPresent(s, 6);
            SetListed(s, false);
            TickCtx ctx = Ctx(s);
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.Growth, s.Stage);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is StageAdvancedToNational);
        }

        [Fact]
        public void KI113_4_Growth_StaysGrowth_WhenListed_ButFewerThanFourMarketsServed()
        {
            WorldState s = MakeWorld(Stage.Growth, playerSubs: 5_000_000);
            GrantPlayerLicense(s);
            SetListed(s, true);
            SetMarketsPresent(s, 3);   // < 4
            TickCtx ctx = Ctx(s);
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.Growth, s.Stage);
            Assert.DoesNotContain(ctx.Ev.Items, e => e is StageAdvancedToNational);
        }

        [Fact]
        public void KI113_5_Growth_AdvancesToNational_WhenListedAndFourMarketsServed()
        {
            WorldState s = MakeWorld(Stage.Growth, playerSubs: 5_000_000);
            GrantPlayerLicense(s);
            SetListed(s, true);
            SetMarketsPresent(s, 4);
            TickCtx ctx = Ctx(s);
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);

            Assert.Equal(Stage.National, s.Stage);
            StageAdvancedToNational ev = Assert.Single(ctx.Ev.Items.OfType<StageAdvancedToNational>());
            Assert.Equal(s.Tick, ev.Tick);
        }

        [Fact]
        public void KI113_6_Monotonic_DoesNotRegress_WhenConditionLaterFails()
        {
            WorldState s = MakeWorld(Stage.Founding, playerSubs: 5_000_000);
            TickCtx ctx = Ctx(s);
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.Growth, s.Stage);

            // 加入者を閾値未満へ落としても Growth から Founding へ戻らない（単調性）。
            s.SubN[WorldState.IdxCMS(PlayerSlot, 0, 0)] = 0;
            s.Tick = new TickIndex(2);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.Growth, s.Stage);
        }

        [Fact]
        public void KI113_8_OneStagePerTick_EvenWhenBothConditionsAlreadyHold()
        {
            WorldState s = MakeWorld(Stage.Founding, playerSubs: 5_000_000);
            GrantPlayerLicense(s);
            SetListed(s, true);
            SetMarketsPresent(s, 6);   // M-Cの条件もFounding時点から既に真
            TickCtx ctx = Ctx(s);

            // 1ティック目: Growthへは進むが、同ティックでNationalへは進まない
            // （`else if`の排他分岐——`if`に壊すと同ティックでNationalまで進んでしまう）。
            s.Tick = new TickIndex(1);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.Growth, s.Stage);
            Assert.Single(ctx.Ev.Items.OfType<StageAdvancedToGrowth>());
            Assert.Empty(ctx.Ev.Items.OfType<StageAdvancedToNational>());

            // 2ティック目: Growthに達した後、初めてNationalの判定に入り進む。
            s.Tick = new TickIndex(2);
            CampaignJudgment.EvaluateAndRecord(ctx);
            Assert.Equal(Stage.National, s.Stage);
            Assert.Single(ctx.Ev.Items.OfType<StageAdvancedToNational>());
        }

        [Fact]
        public void KI113_7_National_IsTerminal_FurtherTicksDoNotChangeOrReAnnounce()
        {
            WorldState s = MakeWorld(Stage.National, playerSubs: 5_000_000);
            GrantPlayerLicense(s);
            SetListed(s, true);
            SetMarketsPresent(s, 6);
            TickCtx ctx = Ctx(s);
            for (int i = 0; i < 3; i++)
            {
                s.Tick = new TickIndex(s.Tick.Value + 1);
                CampaignJudgment.EvaluateAndRecord(ctx);
                Assert.Equal(Stage.National, s.Stage);
            }
            Assert.DoesNotContain(ctx.Ev.Items, e => e is StageAdvancedToGrowth || e is StageAdvancedToNational);
        }
    }
}

using Carrier.Core.Achievements;
using Carrier.Core.Campaign;
using Carrier.Core.Law;
using Carrier.Core.Model;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class Ki211A08Tests
    {
        private const int PlayerSlot = 0;
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>`Ki137Fr113Tests.MakeWorld`と同じ理由付け——`new WorldState()`から
        /// 直接組む（フィールド初期化子が全配列を`Dim`サイズで0初期化する）。</summary>
        private static WorldState MakeWorld()
        {
            var s = new WorldState { Tick = new TickIndex(1) };
            Company co = s.CompaniesArr[PlayerSlot];
            co.Id = Player;
            co.Kind = CompanyKind.Player;
            co.Active = true;
            s.CompaniesArr[PlayerSlot] = co;
            return s;
        }

        private static void GrantPlayerLicense(WorldState s, int band = 0)
        {
            s.Licenses.Add(new License
            {
                Id = new EntityId(100 + band),
                Holder = Player,
                Status = LicenseStatus.Active,
                Band = band,
                Milestones = new Milestone[3],
            });
        }

        /// <summary>マーケット`m`のカバレッジを直接設定する。`ShouldUnlock`/`Fr113Condition1Progress`
        /// はいずれもティックを進めない純関数呼び出しなので、`Tick.T5_EquipmentGenerations`による
        /// 上書き（`#20 cov`を`#17 equip`から再計算する）は起きない——直接代入で確定する。</summary>
        private static void SetCoverage(WorldState s, int m, Fx cov)
        {
            s.Cov[WorldState.IdxCM(PlayerSlot, m)] = cov;
        }

        private static void SetSubscribersOnly(WorldState s, int m, long n)
        {
            s.SubN[WorldState.IdxCMS(PlayerSlot, m, 0)] = n;
        }

        [Fact]
        public void Ki211_A_BothPredicatesSatisfied_A08AndFr113ProgressAgree_Achieved()
        {
            WorldState s = MakeWorld();
            GrantPlayerLicense(s);
            for (int m = 0; m < 4; m++)
            {
                SetCoverage(s, m, Fx.One);
                SetSubscribersOnly(s, m, 500_000);
            }

            bool a08 = Achievements.ShouldUnlock(s, Achievements.A08);
            int fr113MarketsServed = CampaignJudgment.Fr113Condition1Progress(s).MarketsServed;

            Assert.True(a08);
            Assert.Equal(4, fr113MarketsServed);
            Assert.True(fr113MarketsServed >= 4);   // A-08としきい値の意味で揃って「達成」。
        }

        [Fact]
        public void Ki211_B_SubscriberOnlyMarkets_A08AndFr113ProgressAgree_NotAchieved()
        {
            WorldState s = MakeWorld();
            GrantPlayerLicense(s);
            for (int m = 0; m < 4; m++)
            {
                // cov は既定値0のまま（未設定）——閾値0.05を満たさない。
                SetSubscribersOnly(s, m, 500_000);
            }

            bool a08 = Achievements.ShouldUnlock(s, Achievements.A08);
            int fr113MarketsServed = CampaignJudgment.Fr113Condition1Progress(s).MarketsServed;

            Assert.False(a08);
            Assert.Equal(0, fr113MarketsServed);

            // 両者が同一の Concentration.IsPresent 集計と一致することも直接確認する
            // （Ki137Fr113Tests.Ki137_3 と同じ「独立に数え直した値との一致」形式）。
            int expected = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (Concentration.IsPresent(s, PlayerSlot, m, in PresenceRule.Default)) expected++;
            Assert.Equal(0, expected);
            Assert.Equal(expected, fr113MarketsServed);
        }

        /// <summary>A08の判定がFr113Condition1Progressと**同じ関数呼び出し経路**を
        /// 共有していることを、複数の中間マーケット数（0/3/4/6マーケットpresence）で
        /// 機械的に確認する——A08のしきい値(4)をまたぐ境界も含める。</summary>
        [Theory]
        [InlineData(0, false)]
        [InlineData(3, false)]
        [InlineData(4, true)]
        [InlineData(6, true)]
        public void Ki211_C_A08Threshold_TracksFr113PresenceCount(int presenceMarkets, bool expectedAchieved)
        {
            WorldState s = MakeWorld();
            GrantPlayerLicense(s);
            for (int m = 0; m < presenceMarkets; m++) SetCoverage(s, m, Fx.One);
            for (int m = 0; m < Dim.Markets; m++) SetSubscribersOnly(s, m, 1);

            bool a08 = Achievements.ShouldUnlock(s, Achievements.A08);
            int fr113MarketsServed = CampaignJudgment.Fr113Condition1Progress(s).MarketsServed;

            Assert.Equal(presenceMarkets, fr113MarketsServed);
            Assert.Equal(expectedAchieved, a08);
            Assert.Equal(fr113MarketsServed >= 4, a08);   // 両者が同一しきい値判定で揃うことの主張。
        }

        [Fact]
        public void Ki211_D_NoLicense_CoverageAloneDoesNotGrantPresence_A08NotAchieved()
        {
            WorldState s = MakeWorld();
            // **免許を付与しない**（`GrantPlayerLicense`を呼ばない）——本テストの主眼。
            for (int m = 0; m < 4; m++)
            {
                SetCoverage(s, m, Fx.One);
                SetSubscribersOnly(s, m, 500_000);
            }

            bool a08 = Achievements.ShouldUnlock(s, Achievements.A08);
            int fr113MarketsServed = CampaignJudgment.Fr113Condition1Progress(s).MarketsServed;

            Assert.False(a08);
            Assert.Equal(0, fr113MarketsServed);

            int expected = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (Concentration.IsPresent(s, PlayerSlot, m, in PresenceRule.Default)) expected++;
            Assert.Equal(0, expected);
            Assert.Equal(expected, fr113MarketsServed);
        }
    }
}

using Carrier.Core.Campaign;
using Carrier.Core.Model;
using Carrier.Core.Law;
using Xunit;

namespace Carrier.Tests
{
    [Collection("M2")]
    public sealed class Ki137Fr113Tests
    {
        private const int PlayerSlot = 0;
        private static readonly EntityId Player = new EntityId(1);

        /// <summary>`KI113StageAdvanceTests.MakeWorld`と同じ理由付け——`new WorldState()`から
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

        /// <summary>`Concentration.IsPresent`の`RequireActiveLicense`を満たす
        /// （帯域単位・マーケット一致要件は無いため、どれか1枚で全マーケット判定に効く）。</summary>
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

        /// <summary>マーケット`m`のカバレッジを100%にし、`Concentration.IsPresent`の閾値（5%）を
        /// 明らかに超えさせる。</summary>
        private static void SetCoverage(WorldState s, int m, Fx cov)
        {
            s.Cov[WorldState.IdxCM(PlayerSlot, m)] = cov;
        }

        private static void SetSubscribersOnly(WorldState s, int m, long n)
        {
            s.SubN[WorldState.IdxCMS(PlayerSlot, m, 0)] = n;
        }

        [Fact]
        public void Ki137_1_MarketsServed_ExcludesSubscriberOnlyMarket_NoLicenseNoCoverage()
        {
            WorldState s = MakeWorld();
            SetSubscribersOnly(s, m: 0, n: 1_000_000);
            // 免許なし・カバレッジ0（既定値のまま）。

            (int bands, int marketsServed) = CampaignJudgment.Fr113Condition1Progress(s);

            Assert.Equal(0, bands);
            Assert.Equal(0, marketsServed);
        }

        [Fact]
        public void Ki137_2_MarketsServed_CountsPresenceMarket_EvenWithZeroSubscribers()
        {
            // presence述語は cov ≥ 0.05 ∧ 免許保有であり、加入者数そのものは問わない
            // （設備投資・免許取得を行った実体ある参入は、加入者0でも「提供している」に数える）。
            WorldState s = MakeWorld();
            GrantPlayerLicense(s);
            SetCoverage(s, m: 0, cov: Fx.One);
            // SubN は0のまま（未設定）。

            (int _, int marketsServed) = CampaignJudgment.Fr113Condition1Progress(s);

            Assert.Equal(1, marketsServed);
        }

        [Fact]
        public void Ki137_3_MarketsServed_MatchesConcentrationIsPresent_AcrossMixedMarkets()
        {
            // 6マーケット中、presenceを満たすのは4つ（免許＋カバレッジ）。
            // 残り2つのうち1つは「加入者だけ」（M&A由来の無償加入者）、もう1つは何も無い。
            WorldState s = MakeWorld();
            GrantPlayerLicense(s);
            for (int m = 0; m < 4; m++) SetCoverage(s, m, Fx.One);
            SetSubscribersOnly(s, m: 4, n: 500_000);   // presence無し・加入者のみ
            // m == 5 は何も設定しない（完全に未参入）。

            (int _, int marketsServed) = CampaignJudgment.Fr113Condition1Progress(s);

            // 期待値は `AdvanceStage.CommercialMarketsServed` と同じ述語（`Concentration.IsPresent`）
            // を本テストが独立に数え直した値と一致する——同一述語を共有していることの直接証拠。
            int expected = 0;
            for (int m = 0; m < Dim.Markets; m++)
                if (Concentration.IsPresent(s, PlayerSlot, m, in PresenceRule.Default)) expected++;

            Assert.Equal(4, expected);
            Assert.Equal(expected, marketsServed);
        }
    }
}

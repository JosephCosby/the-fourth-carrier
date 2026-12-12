using Carrier.Core.Achievements;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    public sealed class AchievementsS5Tests
    {

        /// <summary>
        /// `Tick.T15_CloseStatements` の実際の書込み手順を模す:
        /// `s.EbitMa4[c * Dim.EbitMa4Len + (s.Tick.Value % Dim.EbitMa4Len)] = ebit;`（増分前）→
        /// `s.Tick` を 1 増やす（`T18_Verify`）。これにより `Achievements.CheckAll` が呼ばれる
        /// タイミング（ティック完了後）の `s.Tick` の値と、当該ティックの EBIT が入ったスロットの
        /// 対応関係を、本番のティックパイプラインを走らせずに正確に再現する。
        /// </summary>
        private static void CompleteTickWithEbit(WorldState s, int preIncrementTick, Money ebit, int company = 0)
        {
            s.Tick = new TickIndex(preIncrementTick);
            s.EbitMa4[company * Dim.EbitMa4Len + (preIncrementTick % Dim.EbitMa4Len)] = ebit;
            s.Tick = new TickIndex(preIncrementTick + 1);   // T18_Verify 相当の増分
        }

        [Fact]
        public void A03_UnlocksOnTheSingleTick_DeficitToSurplusTransition()
        {
            WorldState s = WorldState.CreateMinimal(1);

            CompleteTickWithEbit(s, 5, new Money(-100));
            Assert.False(Achievements.ShouldUnlock(s, Achievements.A03), "単期赤字の直後は unlock しないこと");

            CompleteTickWithEbit(s, 6, new Money(100));
            Assert.True(Achievements.ShouldUnlock(s, Achievements.A03),
                "単期赤字→単期黒字の 1 ティック遷移で A-03 が unlock すること");
        }

        [Fact]
        public void A03_DoesNotUnlock_WhenCumulativeIsPositive_ButCurrentTickIsInDeficit()
        {
            WorldState s = WorldState.CreateMinimal(2);
            s.CumEbit[0] = new Money(10_000);   // 累積 EBIT は実際に正（前提の実体化）
            s.EverPositiveEbit[0] = true;

            CompleteTickWithEbit(s, 10, new Money(-50));   // 当期は赤字

            Assert.False(Achievements.ShouldUnlock(s, Achievements.A03),
                "累積が黒字でも当期（直近ティック）が赤字なら unlock しないこと");
        }

        private static readonly AuctionParams P = AuctionParams.Default;

        private static readonly int N = Achievements.A22MinCoexistTicks;

        private static WorldState BuildFixtureWithTwoOpenEntrantSlots(long seed)
        {
            WorldState s = M3AuctionFixture.Create(seed);
            for (int c = 0; c <= 4; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = true;
                co.Active = true;
                s.CompaniesArr[c] = co;
            }
            for (int c = 5; c <= 6; c++)
            {
                Company co = s.CompaniesArr[c];
                co.EverHeldLicense = false;
                co.Active = false;
                s.CompaniesArr[c] = co;
            }
            M3AuctionFixture.MakeLot(s, PoolKind.SetAside, new Money(1_000_000), new Money(100), band: 0);
            return s;
        }

        /// <summary>
        /// 2 体目の参入を可能にする——1 体目（スロット 5）は set-aside 適格
        /// （`EverHeldLicense == false`）のままだと `AuctionBidding.IsEligible` に引っかかり
        /// `MaybeSpawnEntrant` の「適格入札者が既に 1 者でも存在するなら参入は起きない」
        /// （AUC-27／AUC-28）ガードで 2 体目が止まる。免許落札〔`Law.LicenseGrant.Grant`〕を
        /// 経た後の状態（`EverHeldLicense = true`）を直接模して、2 体目の参入経路を開ける
        /// （`Company` の生成そのもの・`EntryTick` の書込みは両体とも `MaybeSpawnEntrant` 経由）。
        /// </summary>
        private static void MarkEntrantAsLicensed(WorldState s, int slot)
        {
            Company co = s.CompaniesArr[slot];
            co.EverHeldLicense = true;
            s.CompaniesArr[slot] = co;
        }

        /// <summary>1 体目・2 体目を実際に `MaybeSpawnEntrant` 経由で参入させる共通手順。</summary>
        private static void SpawnBothEntrants(WorldState s, int entryTickA, int entryTickB)
        {
            var ledger = new LedgerBuffer();
            var events = new EventBuffer();

            s.Tick = new TickIndex(entryTickA);
            AuctionAnnounce.MaybeSpawnEntrant(s, P, band: 0, ledger, events);   // 1 体目 → スロット 5
            Assert.True(s.CompaniesArr[5].Active);
            Assert.Equal(entryTickA, s.CompaniesArr[5].EntryTick.Value);
            MarkEntrantAsLicensed(s, 5);   // set-aside 不適格化 → 2 体目の参入経路を開ける

            s.Tick = new TickIndex(entryTickB);
            AuctionAnnounce.MaybeSpawnEntrant(s, P, band: 0, ledger, events);   // 2 体目 → スロット 6
            Assert.True(s.CompaniesArr[6].Active);
            Assert.Equal(entryTickB, s.CompaniesArr[6].EntryTick.Value);
            Assert.Equal(2, s.EntrantsUsed);
        }

        [Fact]
        public void A22_Unlocks_WhenTwoSetAsideEntrantsCoexistLongEnough_AndNationalShareStreakIsMet()
        {
            WorldState s = BuildFixtureWithTwoOpenEntrantSlots(seed: 20260831);
            const int entryA = 5, entryB = 6;
            SpawnBothEntrants(s, entryA, entryB);

            // 2 社とも参入から `N`（＝`A22MinCoexistTicks`）ティック以上、余裕を持って経過
            // ・全国シェア streak も 12 以上。
            s.Tick = new TickIndex(entryB + N + 3);
            s.NationalShareStreak = 12;

            Assert.True(Achievements.ShouldUnlock(s, Achievements.A22),
                "set-aside 参入 2 社が十分な期間共存し、全国シェア 45% を 12 ティック維持していれば A-22 が unlock すること");
        }

        /// <summary>
        /// **EntryTick 連言の検出力（2 体目の下限だけを単離する）**: 1 体目は参入から十分に時間が
        /// 経過して<u>単独では</u>共存下限（`N`）を満たす状態にしたうえで、2 体目参入直後の 1 ティック
        /// （差分 1 &lt; `N`）で unlock しないことを確かめる。
        ///
        /// **1 体目・2 体目を同時刻近辺で参入させる構成だと検出力が無い**——両方の差分が同時に
        /// 小さくなるため、2 本の `EntryTick` 連言のうち<u>どちらか片方だけ</u>を実装から
        /// 削っても本テストは赤くならない（1 体目の連言だけでも false を返せてしまう）。
        /// 1 体目の参入を大きく先行させることで「1 体目側の連言は満たされている・2 体目側の
        /// 連言だけが unlock を止めている」状態を作り、2 体目側の連言を単離して検出する。
        /// </summary>
        [Fact]
        public void A22_DoesNotUnlock_OneTickAfterTheSecondEntrant_EvenWhenTheFirstEntrantAloneAlreadyMeetsTheGate()
        {
            WorldState s = BuildFixtureWithTwoOpenEntrantSlots(seed: 20260831);

            // streak は 2 社が共存するより<u>前</u>から既に 12 以上積み上がっていたと仮定する。
            s.NationalShareStreak = 12;

            const int entryA = 5;
            int entryB = entryA + N + 1;   // 1 体目の参入から十分に間を空ける
            SpawnBothEntrants(s, entryA, entryB);

            // 2 体目参入が完了した直後の 1 ティック（`CheckAll` が呼ばれる時点の位相を再現）。
            s.Tick = new TickIndex(entryB + 1);
            int diffA = s.Tick.Value - s.CompaniesArr[5].EntryTick.Value;
            int diffB = s.Tick.Value - s.CompaniesArr[6].EntryTick.Value;
            Assert.True(diffA >= N, $"1 体目単独では共存下限を満たしていること（前提の確認。実測 diffA={diffA}, N={N}）");
            Assert.Equal(1, diffB);   // 2 体目側の下限が単独で unlock を止めていることの前提

            Assert.False(Achievements.ShouldUnlock(s, Achievements.A22),
                "1 体目単独では共存下限を満たしていても、2 体目参入直後の 1 ティックでは unlock しないこと（2 体目側の EntryTick 連言の検出力）");
        }

        [Fact]
        public void A22_BoundaryTicks_UnlocksExactlyAtCoexistThreshold_NotOneTickBefore()
        {
            WorldState s = BuildFixtureWithTwoOpenEntrantSlots(seed: 20260901);
            const int entryA = 5, entryB = 6;
            SpawnBothEntrants(s, entryA, entryB);
            s.NationalShareStreak = 12;

            // 閾値の 1 手前（2 体目側の差分 = N - 1）: unlock しないこと。
            s.Tick = new TickIndex(entryB + N - 1);
            int diffAAtBoundaryMinusOne = s.Tick.Value - s.CompaniesArr[5].EntryTick.Value;
            int diffBAtBoundaryMinusOne = s.Tick.Value - s.CompaniesArr[6].EntryTick.Value;
            Assert.Equal(N - 1, diffBAtBoundaryMinusOne);
            Assert.True(diffAAtBoundaryMinusOne >= N,
                $"1 体目側は境界の妨げにならないこと（前提の確認。実測={diffAAtBoundaryMinusOne}, N={N}）");
            Assert.False(Achievements.ShouldUnlock(s, Achievements.A22),
                $"2 体目側の共存ティック数が N-1（={N - 1}。閾値 {N} の 1 手前）では unlock しないこと");

            // ちょうど閾値（2 体目側の差分 = N）: unlock すること。
            s.Tick = new TickIndex(entryB + N);
            int diffBAtBoundary = s.Tick.Value - s.CompaniesArr[6].EntryTick.Value;
            Assert.Equal(N, diffBAtBoundary);
            Assert.True(Achievements.ShouldUnlock(s, Achievements.A22),
                $"2 体目側の共存ティック数がちょうど閾値 N（={N}）に達したら unlock すること");
        }
    }
}

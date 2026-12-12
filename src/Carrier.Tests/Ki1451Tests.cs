using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Core.TickPipeline;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>KI-1451/1441/1442/1452（REV-051）: DEC-076 4 の除外はプレイヤーに掛けず、
    /// CanSubmitBid・CloseRegistry・SC-10 名簿が同じ世代つき保有述語を使う。</summary>
    public class Ki1451Tests
    {
        private const int Player = AuctionValuation.PlayerSlot;   // 0（フィクスチャで世代0を保有）
        private const int AiSlot = 1;                              // フィクスチャで世代1を保有
        private const int AiHeldGen = 1;
        private const int PlayerHeldGen = 0;

        [Fact]
        public void CanSubmitBid_AcceptsPlayer_WhenPlayerAlreadyHoldsTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);   // AcceptBids・BandOf(AuctionIndex=0)=0
            s.BidCap[Player] = new Money(long.MaxValue / 4);   // ④ AboveSelfCap を回避
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero,
                band: 0, gen: PlayerHeldGen);

            ReasonCode r = AuctionBidding.CanSubmitBid(s, AuctionParams.Default, Player, in lot, new Money(2_000));

            Assert.NotEqual(ReasonCode.NotEligible, r);
        }

        [Fact]
        public void CanSubmitBid_StillRejectsAi_WhenAiAlreadyHoldsTheLotsGeneration()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);
            Lot lot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero,
                band: 0, gen: AiHeldGen);

            ReasonCode r = AuctionBidding.CanSubmitBid(s, AuctionParams.Default, AiSlot, in lot, new Money(2_000));

            Assert.Equal(ReasonCode.NotEligible, r);
        }

        [Fact]
        public void CloseRegistry_ExcludesGenerationHolder_FromOpenCount_AndRoster()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 0;
            for (int c = 2; c < Dim.Companies; c++)   // 会社2〜4を退場させ、母数を0(player)・1(AI)に絞る
            {
                Company co = s.CompaniesArr[c];
                co.Active = false;
                s.CompaniesArr[c] = co;
            }
            M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero, band: band, gen: AiHeldGen);
            M3AuctionFixture.MakeDominant(s, Player);   // AUC-6 は支配的な単独入札者だけに発動する
            var ev = new EventBuffer();

            AuctionAnnounce.CloseRegistry(s, AuctionParams.Default, band, ev);

            bool aiInRoster = false, playerInRoster = false, repriced = false;
            foreach (var e in ev.Items)
            {
                if (e is AuctionEvent.BidderRosterEntry entry && entry.Pool == PoolKind.Normal)
                {
                    if (entry.Company == new EntityId(AiSlot + 1)) aiInRoster = true;
                    if (entry.Company == new EntityId(Player + 1)) playerInRoster = true;
                }
                if (e is AuctionEvent.SoleBidderRepricing) repriced = true;
            }
            Assert.False(aiInRoster, "会社1は世代1保有で除外 —— 名簿に載らないこと");
            Assert.True(playerInRoster, "対照が空虚 —— プレイヤーは名簿に残ること");
            Assert.True(repriced, "適格入札者は実質1者（プレイヤー）—— 単独入札者局面のはず（KI-1441）");
        }

        [Fact]
        public void EligibilityUsedForRoster_MatchesAcceptance_ForPlayerAndAi()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(18);
            s.BidCap[Player] = new Money(long.MaxValue / 4);

            Lot playerLot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero,
                band: 0, gen: PlayerHeldGen);
            bool playerRosterEligible = AuctionBidding.IsEligible(s, Player, PoolKind.Normal, playerLot.Gen);
            bool playerAccepted =
                AuctionBidding.CanSubmitBid(s, AuctionParams.Default, Player, in playerLot, new Money(2_000))
                != ReasonCode.NotEligible;
            Assert.Equal(playerRosterEligible, playerAccepted);
            Assert.True(playerRosterEligible, "SC-10 名簿は eligible.yes、CanSubmitBid も NotEligible を返さないこと");

            WorldState s2 = M3AuctionFixture.Create();
            s2.Tick = new TickIndex(18);
            Lot aiLot = M3AuctionFixture.MakeLot(s2, PoolKind.Normal, new Money(1_000), Money.Zero,
                band: 0, gen: AiHeldGen);
            bool aiRosterEligible = AuctionBidding.IsEligible(s2, AiSlot, PoolKind.Normal, aiLot.Gen);
            bool aiAccepted =
                AuctionBidding.CanSubmitBid(s2, AuctionParams.Default, AiSlot, in aiLot, new Money(2_000))
                != ReasonCode.NotEligible;
            Assert.Equal(aiRosterEligible, aiAccepted);
            Assert.False(aiRosterEligible, "SC-10 名簿も eligible.no のはず（受理判定と一致）");
        }

        // KI-1492: SnapshotBuilder は Carrier.Tests から参照できない（M6-14。Carrier.Tests.csproj 冒頭コメント）
        // ため、名簿が呼ぶ本体（AuctionBidding.CurrentNormalBidGen）を直接検査する。
        [Fact]
        public void CurrentNormalBidGen_DuringExtraordinaryWindow_UsesStagnantBand_NotCalendarBand()
        {
            WorldState s = M3AuctionFixture.Create();
            s.Tick = new TickIndex(5);       // 臨時 AcceptBids（phase 5）
            const int calendarBand = 0;       // BandOf(AuctionIndex=0)=0（フィクスチャ既定）
            const int stagnantBand = 3;
            const int unheldGen = 9;
            s.ExtraordinaryPending[stagnantBand] = true;

            M3AuctionFixture.MakeLot(s, PoolKind.Normal, Money.Zero, Money.Zero,
                band: calendarBand, gen: AiHeldGen);   // 誤って選べば AI は除外されるはずの世代
            Lot stagnantLot = M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(1_000), Money.Zero,
                band: stagnantBand, gen: unheldGen);

            int? gen = AuctionBidding.CurrentNormalBidGen(s);

            Assert.Equal(unheldGen, gen);
            Assert.NotEqual(AuctionCalendar.NormalLotGenOf(s, calendarBand), gen);

            bool rosterEligible = AuctionBidding.IsEligible(s, AiSlot, PoolKind.Normal, gen!.Value);
            bool accepted =
                AuctionBidding.CanSubmitBid(s, AuctionParams.Default, AiSlot, in stagnantLot, new Money(2_000))
                != ReasonCode.NotEligible;
            Assert.Equal(rosterEligible, accepted);
            Assert.True(rosterEligible, "滞留帯域の世代は AI 未保有 —— 適格のはず");
        }

        [Fact]
        public void T12_SkipsReapply_ForBandWithNoNormalLot()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 2;
            M3AuctionFixture.MakeLot(s, PoolKind.SetAside, Money.Zero, Money.Zero, band: band, gen: 9);
            Assert.True(AuctionInvariants.CheckInvLot(s, band, out string dBefore), dBefore);

            // T12 の破産ループを実際に発火させる（帯域 2 のロットとは無関係のはず）
            s.Cash[1] = new Money(-1);
            s.Undrawn[1] = Money.Zero;
            s.NegStreak[1] = 1;

            TickCtx x = M4PoolFixture.BareCtx(s);
            Tick.T12_AiBankruptcy(x);

            Assert.Single(x.S.ActiveLots, l => l.Band == band && l.PoolKind == PoolKind.SetAside);
            Assert.DoesNotContain(x.S.CarriedLots, l => l.Band == band);
            Assert.DoesNotContain(x.Ev.Items, e => e is AuctionEvent.AuctionUnsold u && u.Band == band);
            Assert.True(AuctionInvariants.CheckInvLot(x.S, band, out string dAfter), dAfter);
        }

        [Fact]
        public void SettlePool_ExcludesCompany_ThatAcquiredTheGeneration_BeforeSettlement()
        {
            WorldState s = M3AuctionFixture.Create();
            const int band = 1, gen = 9;   // gen 9: フィクスチャのどの会社も未保有
            const int excluded = 1, winner = 2;

            M3AuctionFixture.MakeLot(s, PoolKind.Normal, new Money(500_000_000L), Money.Zero, band: band, gen: gen);

            // KI-1491: 決済直前に別帯域で同世代の免許を得た会社（臨時オークション決済を模す）
            s.Licenses.Add(new License
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Holder = new EntityId(excluded + 1), Status = LicenseStatus.Active,
                Band = 3, Gen = gen, Expiry = new TickIndex(400),
                Tier = AuctionParams.TierLow, VPubFrozen = Money.Zero, GrantedTick = new TickIndex(-100),
            });

            s.Bids[excluded] = new Money(900_000_000L);   // 除外されなければ最高値で落札するはず
            s.Bids[winner] = new Money(600_000_000L);

            var ledger = new LedgerBuffer();
            var events = new EventBuffer();
            AuctionSettlement.Settle(s, AuctionParams.Default, band, ledger, events);

            Assert.Contains(events.Items, e => e is AuctionEvent.AuctionResult r && r.Company == new EntityId(winner + 1));
            Assert.DoesNotContain(events.Items, e => e is AuctionEvent.AuctionResult r && r.Company == new EntityId(excluded + 1));
        }
    }
}

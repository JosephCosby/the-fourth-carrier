using System.Linq;
using Carrier.Core.Commands;
using Carrier.Core.Governance;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Carrier.Persistence;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>AUC-17f: 新しい世代の最初の競りで負けた自社への追加の 1 枚（自社だけ・世代に 1 回・最低価格 max(R, 0.5×自社の入札)・予告の 10 期後の phase 9）</summary>
    public class SecondChanceAuctionTests
    {
        private const int Player = AuctionValuation.PlayerSlot;
        private static readonly AuctionParams P = AuctionParams.Default;

        /// <summary>創業から始めた自社。シェアは最小でない（AUC-27c の枠なし）。通常オークションを告知して世代 2 の開放ロットを出す。</summary>
        private static WorldState Founded(bool founded = true)
        {
            WorldState s = M3AuctionFixture.Create();
            s.FoundedTick = founded ? 0 : -1;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++) s.SubN[WorldState.IdxCMS(Player, m, g)] = 5_000_000;
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            return s;
        }

        private static Lot Open(WorldState s) => s.ActiveLots.Find(l => l.PoolKind == PoolKind.Normal);

        /// <summary>自社の入札の上限（余力 − K_duty）がちょうど 4R になるよう現金を置く。</summary>
        private static Money SetPlayerCapacity(WorldState s, in Lot open)
        {
            s.Undrawn[Player] = Money.Zero;
            s.Cash[Player] = Money.Zero;
            Money c0 = AuctionBidding.ComputeBidCapacity(s, Player) - AuctionBidding.DutyBuildout(s, Player, in open);
            s.Cash[Player] = open.Reserve * 4 - c0;
            return AuctionBidding.ComputeBidCapacity(s, Player) - AuctionBidding.DutyBuildout(s, Player, in open);
        }

        /// <summary>全 AI の開放の入札を自社より上にして、自社が 5 位（4 ロット）で負ける形にする。</summary>
        private static void AiBidsAbove(WorldState s, Money above)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (c != Player && AuctionBidding.IsEligible(s, c, PoolKind.Normal, Open(s).Gen)) s.Bids[c] = above * 2;
        }

        private static void StepAt(WorldState s, int tick, EventBuffer ev)
        {
            s.Tick = new TickIndex(tick);
            AuctionEngine.Step(s, P, new LedgerBuffer(), ev);
        }

        /// <summary>通常の決済の期まで進めて Step する（自社は b、AI は上）。</summary>
        private static EventBuffer SettleNormal(WorldState s, Money playerBid, bool aiOutbid = true)
        {
            Lot open = Open(s);
            Money cap = SetPlayerCapacity(s, in open);
            s.Bids[Player] = playerBid.Raw < 0 ? cap : playerBid;
            if (aiOutbid) AiBidsAbove(s, s.Bids[Player]);
            var ev = new EventBuffer();
            StepAt(s, AuctionCalendar.NormalSettleTick(s).Value, ev);
            return ev;
        }

        private static readonly Money UseCapacity = new Money(-1);

        [Fact]
        public void LosingWithAValidBid_OnTheFirstAuctionOfTheGeneration_NoticesAnExtraLotTenTicksLater()
        {
            WorldState s = Founded();
            Lot open = Open(s);
            int gen = open.Gen;
            int settle = AuctionCalendar.NormalSettleTick(s).Value;
            Assert.Equal(19, settle);
            SettleNormal(s, UseCapacity);

            Assert.False(AuctionBidding.HoldsGeneration(s, Player, gen), "前提: 自社は負けた");
            Assert.True(AuctionSecondChance.IsPending(s));
            Assert.Equal(settle + 10, s.SecondChance.SettleTick);
            Assert.Equal(9, AuctionCalendar.PhaseOf(new TickIndex(s.SecondChance.SettleTick)));
            Assert.Equal(AuctionCalendar.BandOf(0), s.SecondChance.Band);
            Assert.Equal(gen, s.SecondChance.Gen);
            Assert.True((s.SecondChance.SeenGenMask & (1 << gen)) != 0);
            Assert.Empty(s.ActiveLots);   // ロットは告知の期（予告の 2 期後）に出る
        }

        [Fact]
        public void TheExtraLot_IsFrozenToTheLostGeneration_PlayerOnly_PricedAtMaxOfReserveAndHalfTheBid()
        {
            WorldState s = Founded();
            int gen = Open(s).Gen;
            SettleNormal(s, UseCapacity);
            Money minPrice = s.SecondChance.MinPrice;
            Assert.True(minPrice.Raw > 0);

            s.CurrentGen = gen + 1;   // 世代が進んでも 17f のロットは負けた世代 g のまま
            var ev = new EventBuffer();
            StepAt(s, 21, ev);   // phase 1 = 決済 −8
            Assert.Single(s.ActiveLots);
            Lot lot = s.ActiveLots[0];
            Assert.Equal(gen, lot.Gen);
            Assert.Equal(PoolKind.Normal, lot.PoolKind);
            Assert.True(lot.Reserve >= minPrice, "最低価格 ≥ 0.5 × 入札");
            Assert.True(ev.Items.OfType<AuctionEvent.AuctionAnnounced>().Any(a => a.Gen == gen && a.LotCount == 1));

            // 自社だけ: AI は資格も名簿もない
            Assert.True(AuctionBidding.IsEligibleForLot(s, Player, in lot));
            for (int c = 1; c < Dim.Companies; c++) Assert.False(AuctionBidding.IsEligibleForLot(s, c, in lot), "AI " + c);
            Assert.Equal(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, 1, in lot, lot.Reserve * 2));
            Assert.Equal(0, Carrier.Core.Ai.AiBidPolicy.AuctionReserve(s, P, 1).Raw);
            Assert.True(AuctionInvariants.CheckInvLot(s, lot.Band, out _));
            Assert.True(AuctionInvariants.CheckInvBand(s, out _));

            // 登録の締切（phase 5）は自社だけを名簿に載せる
            var ev2 = new EventBuffer();
            StepAt(s, 25, ev2);
            var roster = ev2.Items.OfType<AuctionEvent.BidderRosterEntry>().ToList();
            Assert.Single(roster);
            Assert.Equal(new EntityId(Player + 1), roster[0].Company);
        }

        [Fact]
        public void BidAtTheBidTick_SettlesAtTheMinimumPrice_AndGrantsGenerationGToThePlayer()
        {
            WorldState s = Founded();
            int gen = Open(s).Gen;
            SettleNormal(s, UseCapacity);
            StepAt(s, 21, new EventBuffer());
            StepAt(s, 25, new EventBuffer());
            Lot lot = s.ActiveLots[0];

            // 入札の期（phase 8）より前は受理しない・AI は受理しない・自社は最低価格で受理する
            s.Tick = new TickIndex(27);
            Assert.Equal(ReasonCode.NotBidPhase, AuctionBidding.CanSubmitBid(s, P, Player, in lot, lot.Reserve));
            s.Tick = new TickIndex(28);
            Assert.Equal(AuctionStage.AcceptBids, AuctionSecondChance.StageAt(s));
            Assert.Equal(ReasonCode.NotEligible, AuctionBidding.CanSubmitBid(s, P, 1, in lot, lot.Reserve));
            s.Cash[Player] = lot.Reserve * 50;
            s.BidCap[Player] = lot.Reserve * 2;
            Assert.Equal(ReasonCode.None, AuctionBidding.CanSubmitBid(s, P, Player, in lot, lot.Reserve));
            AuctionBidding.AcceptBids(s, P, Player, in lot, lot.Reserve, new LedgerBuffer(), new EventBuffer());
            StepAt(s, 28, new EventBuffer());   // 入札の期の Step は AI を回さない（17f の入札は C-16 だけ）
            Assert.Equal(lot.Reserve, s.Bids[Player]);
            Assert.True(AuctionInvariants.IsBondWindow(s));

            var ev = new EventBuffer();
            s.Cash[Player] = lot.Reserve * 50;
            StepAt(s, 29, ev);
            var res = ev.Items.OfType<AuctionEvent.AuctionResult>().ToList();
            Assert.Single(res);
            Assert.Equal(new EntityId(Player + 1), res[0].Company);
            Assert.Equal(lot.Reserve, res[0].ClearingPrice);
            Assert.True(AuctionBidding.HoldsBandGeneration(s, Player, lot.Band, gen));
            Assert.False(AuctionSecondChance.IsPending(s), "決済で予告を下ろす");
            Assert.Empty(s.ActiveLots);
        }

        [Fact]
        public void NoBid_LeavesTheLotUnsold_AndItIsDroppedNotCarried()
        {
            WorldState s = Founded();
            SettleNormal(s, UseCapacity);
            int carriedBefore = s.CarriedLots.Count;
            StepAt(s, 21, new EventBuffer());
            Assert.Single(s.ActiveLots);
            var ev = new EventBuffer();
            StepAt(s, 29, ev);
            Assert.Empty(s.ActiveLots);
            Assert.Equal(carriedBefore, s.CarriedLots.Count);
            Assert.False(AuctionSecondChance.IsPending(s));
            Assert.Empty(ev.Items.OfType<AuctionEvent.AuctionResult>());
        }

        [Fact]
        public void MinimumPrice_IsHalfOfThePlayersBid_WhenThatIsAboveTheReserve()
        {
            WorldState s = Founded();
            Lot open = Open(s);
            SettleNormal(s, UseCapacity);
            // 入札 = 4R（上限）→ 0.5 × 4R = 2R が R を上回る
            Assert.Equal(open.Reserve * 2, s.SecondChance.MinPrice);
            StepAt(s, 21, new EventBuffer());
            Assert.True(s.ActiveLots[0].Reserve >= open.Reserve * 2);
            Assert.True(s.ActiveLots[0].Reserve >= s.SecondChance.MinPrice);
        }

        [Fact]
        public void LowBid_UnderHalfTheCapacity_DoesNotOpenIt()
        {
            WorldState s = Founded();
            Lot open = Open(s);
            // 余力 4R に対し入札 R（0.25）: ε ＝ 0.5 を満たさない（低く入れて負け、最低価格で買う道）
            SettleNormal(s, open.Reserve);
            Assert.False(AuctionBidding.HoldsGeneration(s, Player, open.Gen), "前提: 負けた");
            Assert.False(AuctionSecondChance.IsPending(s));
            Assert.True((s.SecondChance.SeenGenMask & (1 << open.Gen)) != 0, "最初の競りは済んだ");
        }

        [Fact]
        public void WinningTheFirstAuction_DoesNotOpenIt()
        {
            WorldState s = Founded();
            SettleNormal(s, UseCapacity, aiOutbid: false);
            Assert.True(AuctionBidding.HoldsGeneration(s, Player, 2));
            Assert.False(AuctionSecondChance.IsPending(s));
        }

        [Fact]
        public void AGenerationUsedOnce_DoesNotOpenAgain()
        {
            WorldState s = Founded();
            int gen = Open(s).Gen;
            s.SecondChance.SeenGenMask = 1 << gen;   // 世代 g の最初の競りは済んでいる（2 回目以降の負けは出ない）
            SettleNormal(s, UseCapacity);
            Assert.False(AuctionBidding.HoldsGeneration(s, Player, gen), "前提: 負けた");
            Assert.False(AuctionSecondChance.IsPending(s));
        }

        [Fact]
        public void NotFoundedPlayer_NeverOpensIt_AndLeavesTheStateUntouched()
        {
            WorldState s = Founded(founded: false);
            SettleNormal(s, UseCapacity);
            Assert.False(AuctionSecondChance.IsPending(s));
            Assert.Equal(0, s.SecondChance.SeenGenMask);
        }

        [Fact]
        public void WithAnAuc27cSlot_TheBidOnlyCountsInTheSlot_SoItDoesNotOpenIt()
        {
            WorldState s = M3AuctionFixture.Create();
            s.FoundedTick = 0;   // 自社の加入者は最小のまま → 枠が出る
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Assert.True(AuctionBidding.PlayerBidsOnlySetAside(s, AuctionCalendar.BandOf(s.AuctionIndex)), "前提: 枠がある");
            SettleNormal(s, UseCapacity);
            Assert.False(AuctionSecondChance.IsPending(s));
        }

        [Fact]
        public void IfAnExtraordinaryAuctionIsPendingOnTheBand_ItDoesNotOpenIt_AndNoExtraordinaryStartsOnTheBandInTheWindow()
        {
            WorldState s = Founded();
            s.ExtraordinaryPending[AuctionCalendar.BandOf(s.AuctionIndex)] = true;
            SettleNormal(s, UseCapacity);
            Assert.False(AuctionSecondChance.IsPending(s));

            WorldState t = Founded();
            SettleNormal(t, UseCapacity);
            int band = t.SecondChance.Band;
            Assert.True(AuctionSecondChance.IsBandBusy(t, band));
            for (int i = 0; i < 3; i++) t.Licenses.Add(new License { Id = EntityIdAllocator.Next(ref t.NextEntityId), Holder = new EntityId(2), Status = LicenseStatus.Revoked, Band = band, Gen = 1, Expiry = new TickIndex(400) });
            t.Tick = new TickIndex(21);
            AuctionLotSupply.Step(t, P, new EventBuffer());
            Assert.False(t.ExtraordinaryPending[band], "17f の帯域に臨時を重ねない");
        }

        [Fact]
        public void TheBlackout_IsPhase9AndItsNeighbours_OnlyWhileAnnounced()
        {
            WorldState s = Founded();
            SettleNormal(s, UseCapacity);
            var before = new bool[Dim.BlackoutLen];
            AuctionBlackout.Contribute(before, s);
            Assert.False(before[9]);
            StepAt(s, 21, new EventBuffer());
            var set = new bool[Dim.BlackoutLen];
            AuctionBlackout.Contribute(set, s);
            Assert.True(set[8] && set[9] && set[10]);
            // 選挙結果が同じ位相を塞ぐ（通常版）ので、位相の集合は増えない
            var election = new bool[Dim.BlackoutLen];
            ElectionBlackout.SteadyStatePhases(election);
            Assert.True(election[8] && election[9] && election[10]);
        }

        [Fact]
        public void TheDeskProposal_Type23_IsOfferedInTheWindow_WithTheMinimumPrice()
        {
            WorldState s = Founded();
            SettleNormal(s, UseCapacity);
            StepAt(s, 21, new EventBuffer());   // 告知（lead 8）
            s.Tick = new TickIndex(22);          // lead 7 = ロットが見える最初の期
            s.BidCap[Player] = Money.Zero;
            (int li, int step, Money rec) = ProposalGenerator.SpectrumState(s);
            Assert.True(li >= 0, "17f の窓でも自社に入札資格のロットが見える");
            Assert.Equal(s.ActiveLots[0].Reserve, rec);
            Assert.Equal(1, step);   // 上限を置く段
            s.BidCap[Player] = rec;
            s.Tick = new TickIndex(28);
            (int li2, int step2, _) = ProposalGenerator.SpectrumState(s);
            Assert.Equal(li, li2);
            Assert.Equal(2, step2);   // 入札の期
            s.Tick = new TickIndex(29);
            Assert.Equal(-1, ProposalGenerator.SpectrumState(s).Lot);
        }

        [Fact]
        public void TheState_RoundTripsThroughTheSave_AndIsOmittedWhenDefault()
        {
            WorldState s = Founded();
            SettleNormal(s, UseCapacity);
            Assert.True(AuctionSecondChance.IsPending(s));
            WorldState back = Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(s));
            Assert.Equal(s.SecondChance, back.SecondChance);

            var plain = M3AuctionFixture.Create();
            byte[] bytes = Serializer.ToCanonicalBytes(plain);
            Assert.Equal(default(SecondChanceState), Serializer.FromCanonicalBytes(bytes).SecondChance);
            plain.SecondChance.SeenGenMask = 0b101;
            Assert.Equal(0b101, Serializer.FromCanonicalBytes(Serializer.ToCanonicalBytes(plain)).SecondChance.SeenGenMask);
        }

        [Fact]
        public void AnOldSave_ReadsTheGenerationsUpToTheCurrentOneAsAlreadyHavingHadTheirFirstAuction()
        {
            Assert.True(SaveFile.SchemaVersion >= 48);   // 版 48 の読み込みの直しは、版が上がっても版 47 以下のセーブに掛かる
            WorldState s = M3AuctionFixture.Create();
            s.FoundedTick = 0;
            s.CurrentGen = 2;
            SaveFile.PostLoadFixups[48](s);
            Assert.Equal(0b111, s.SecondChance.SeenGenMask);
            Assert.False(AuctionSecondChance.IsPending(s));
            WorldState ipo = M3AuctionFixture.Create();   // 創業でない世界は印を立てない
            SaveFile.PostLoadFixups[48](ipo);
            Assert.Equal(0, ipo.SecondChance.SeenGenMask);
        }

        [Fact]
        public void AnOldSave_ReadsTheOpeningStageTargetAsTheOpeningRate_ButLeavesMetAndOtherStagesAlone()
        {
            WorldState s = M3AuctionFixture.Create();
            var old = new[] { 2_500L, 3_500L, 4_500L };   // 開局の段を足す前の全国の率（低）
            for (int i = 0; i < 3; i++)
            {
                var ms = Carrier.Core.Law.LicenseRules.MakeMilestones(new TickIndex(0), 1);
                ms[0].TargetCov = Carrier.Core.Law.LicenseRules.BpToFx(old[0]);
                ms[1].TargetCov = Carrier.Core.Law.LicenseRules.BpToFx(old[1]);
                ms[0].Met = i == 1;
                s.Licenses.Add(new License { Id = new EntityId(9000 + i), Tier = 1, Milestones = i == 2 ? new[] { ms[0] } : ms });
            }
            SaveFile.PostLoadFixups[48](s);
            int n = s.Licenses.Count;
            Assert.Equal(Carrier.Core.Law.LicenseRules.BpToFx(750), s.Licenses[n - 3].Milestones[0].TargetCov);
            Assert.Equal(Carrier.Core.Law.LicenseRules.BpToFx(old[1]), s.Licenses[n - 3].Milestones[1].TargetCov);
            Assert.Equal(Carrier.Core.Law.LicenseRules.BpToFx(old[0]), s.Licenses[n - 2].Milestones[0].TargetCov);   // 達成済み
            Assert.Equal(Carrier.Core.Law.LicenseRules.BpToFx(old[0]), s.Licenses[n - 1].Milestones[0].TargetCov);   // 段が 1 つだけ
        }
    }
}

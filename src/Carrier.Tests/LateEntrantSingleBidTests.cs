using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;
using Carrier.Core.Politics;
using Xunit;

namespace Carrier.Tests
{
    /// <summary>AUC-7／27c: 後発事業者枠がある競りでは自社の入札は枠だけに効き、開放のロットへの入札は受けず、決済の開放の有効入札にも数えない</summary>
    public class LateEntrantSingleBidTests
    {
        private const int Player = AuctionValuation.PlayerSlot;
        private static readonly AuctionParams P = AuctionParams.Default;

        private static WorldState SmallPlayer()
        {
            WorldState s = M3AuctionFixture.Create();
            s.FoundedTick = 0;
            for (int m = 0; m < Dim.Markets; m++)
                for (int g = 0; g < Dim.Segments; g++)
                {
                    int i = WorldState.IdxCMS(Player, m, g);
                    if (s.SubN[i] > 1) s.SubN[i] = 1;
                }
            return s;
        }

        private static Lot FirstLot(WorldState s, PoolKind pk) => s.ActiveLots.Find(l => l.PoolKind == pk);

        private static int FirstOpenAi(WorldState s, in Lot open)
        {
            for (int c = 0; c < Dim.Companies; c++)
                if (c != Player && AuctionBidding.IsEligible(s, c, PoolKind.Normal, open.Gen)) return c;
            return -1;
        }

        [Fact]
        public void HighBid_TakesTheSetAsideSlotAtItsReserve_AndNotAnOpenLot()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            Lot sa = FirstLot(s, PoolKind.SetAside), open = FirstLot(s, PoolKind.Normal);
            Assert.True(sa.Id.Value != 0 && open.Id.Value != 0, "前提: 枠と開放のロットがある");
            for (int c = 0; c < Dim.Companies; c++)
                if (c != Player && AuctionBidding.IsEligible(s, c, PoolKind.Normal, open.Gen)) s.Bids[c] = open.Reserve * 2;
            s.Bids[Player] = open.Reserve * 10;
            s.Cash[Player] = open.Reserve * 20;

            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, P, band, new LedgerBuffer(), ev);

            bool wonOpen = false, wonSa = false; Money saPrice = Money.Zero;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.AuctionResult r && r.Company.Value == Player + 1)
                {
                    if (r.Pool == PoolKind.Normal) wonOpen = true; else { wonSa = true; saPrice = r.ClearingPrice; }
                }
            Assert.False(wonOpen, "枠のあるあいだ自社の入札は開放で戦わない");
            Assert.True(wonSa);
            Assert.Equal(sa.Reserve, saPrice);
        }

        [Fact]
        public void BidThatCouldNotSettleInOpen_IsNotForfeitedThenSettledInTheSlot()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            Lot sa = FirstLot(s, PoolKind.SetAside), open = FirstLot(s, PoolKind.Normal);
            int ai = FirstOpenAi(s, in open);
            Assert.True(ai >= 0, "前提: 開放に適格な AI がいる");
            for (int c = 0; c < Dim.Companies; c++) if (c != Player) s.Bids[c] = Money.Zero;
            s.Bids[ai] = open.Reserve * 3;
            s.Bids[Player] = open.Reserve * 10;
            // 現金 0・保証金だけ: 開放の価格（3R）には足りず、枠の R_SA には足りる（直す前は開放で没収した後に枠で拾われた）
            s.Cash[Player] = Money.Zero;
            Money bond = AuctionBidding.Bond(P, s.Bids[Player]);
            Assert.True(bond >= sa.Reserve && bond < open.Reserve * 3, "前提: 保証金が R_SA 以上・3R 未満");

            var ledger = new LedgerBuffer();
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, P, band, ledger, ev);

            for (int i = 0; i < ledger.Count; i++)
            {
                JournalEntry e = ledger.At(i);
                Assert.False(e.Company.Value == Player + 1 && e.Fs == FsCode.S7, "保証金を没収していない");
            }
            bool wonSa = false;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.AuctionResult r && r.Company.Value == Player + 1 && r.Pool == PoolKind.SetAside) wonSa = true;
            Assert.True(wonSa, "枠で R_SA を払って免許を取る");
        }

        // AUC-27c: 枠の適格は告知の期の値で固める。告知の後に自社が最小でなくなっても、枠の資格も開放からの除外も INV-LOT の数も変わらない
        [Fact]
        public void RankSwapAfterAnnounce_KeepsTheSlot_AndKeepsThePlayerOutOfOpen()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            Lot sa = FirstLot(s, PoolKind.SetAside), open = FirstLot(s, PoolKind.Normal);
            int eligibleBefore = 0;
            for (int c = 0; c < Dim.Companies; c++) if (AuctionBidding.IsEligibleOpen(s, c, band, open.Gen)) eligibleBefore++;
            Assert.Equal(sa.Gen, s.LateEntrantGen);

            // 告知の後に自社の加入者が増え、最小でなくなる
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = i / (Dim.Markets * Dim.Segments) == Player ? 1_000_000 : 1;
            Assert.True(AuctionBidding.IsLateEntrant(s, sa.Gen));
            Assert.False(AuctionBidding.IsLateEntrant(s, sa.Gen, honorFrozen: false), "前提: 今のシェアでは最小でない");
            Assert.True(AuctionBidding.IsEligibleForLot(s, Player, in sa));
            Assert.False(AuctionBidding.IsEligibleOpen(s, Player, band, open.Gen));
            Assert.True(AuctionBidding.PlayerBidsOnlySetAside(s, band));
            Assert.Equal(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in open, open.Reserve * 2));
            Assert.NotEqual(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in sa, sa.Reserve));
            int eligibleAfter = 0;
            for (int c = 0; c < Dim.Companies; c++) if (AuctionBidding.IsEligibleOpen(s, c, band, open.Gen)) eligibleAfter++;
            Assert.Equal(eligibleBefore, eligibleAfter);
            Assert.True(AuctionInvariants.CheckPlayerNeverSetAsideEligible(s, out _));
            Assert.True(AuctionInvariants.CheckInvLot(s, band, out _));

            // 枠を落札でき、決済の後に印を戻すと枠は消える
            s.Bids[Player] = sa.Reserve * 2;
            s.Cash[Player] = sa.Reserve * 20;
            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, P, band, new LedgerBuffer(), ev);
            bool wonSa = false;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.AuctionResult r && r.Company.Value == Player + 1 && r.Pool == PoolKind.SetAside) wonSa = true;
            Assert.True(wonSa);
            s.LateEntrantGen = -1;
            Assert.False(AuctionBidding.IsLateEntrant(s, sa.Gen));
        }

        // k70: 固めた値は通常の競りの帯域のロットだけに効く。臨時の別の帯域の同じ世代の繰越の枠は今のシェアで判定される
        // （直す前は帯域を見ず、固めた値が別の帯域の繰越の枠にも効いて、参入社が生まれず枠が売れ残った）
        [Fact]
        public void FrozenValue_DoesNotReachACarriedSlotInAnotherBand()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            Lot sa = FirstLot(s, PoolKind.SetAside);
            Assert.Equal(sa.Gen, s.LateEntrantGen);
            for (int i = 0; i < s.SubN.Length; i++) s.SubN[i] = i / (Dim.Markets * Dim.Segments) == Player ? 1_000_000 : 1;
            Assert.False(AuctionBidding.IsLateEntrant(s, sa.Gen, honorFrozen: false), "前提: 今のシェアでは最小でない");

            int other = (band + 1) % Dim.Bands;
            Lot elsewhere = sa;
            elsewhere.Band = other;
            Assert.True(AuctionBidding.IsEligibleForLot(s, Player, in sa), "通常の競りの帯域の枠は固めた値で適格");
            Assert.False(AuctionBidding.IsEligibleForLot(s, Player, in elsewhere), "別の帯域の同じ世代の枠は今のシェアで判定される");
            Assert.False(AuctionBidding.PlayerBidsOnlySetAside(s, other));

            // 臨時の告知の再凍結: 繰越の枠に適格者がいない（参入枠も尽きた）ので捨てる。直す前は固めた値で適格と見て残した
            s.EntrantsUsed = AuctionAnnounce.EntrantSlotsLifetime;
            for (int c = 0; c < Dim.Companies; c++) s.CompaniesArr[c].EverHeldLicense |= c != Player;
            s.CarriedLots.Add(new Lot { Id = EntityIdAllocator.Next(ref s.NextEntityId), Band = other, Gen = sa.Gen, PoolKind = PoolKind.SetAside, VPub = sa.VPub, Reserve = sa.Reserve, Tier = sa.Tier, KBuildout = sa.KBuildout });
            AuctionAnnounce.RefreezeCarried(s, other, sa.Gen, sa.VPub, sa.Reserve * 2, sa.Reserve, sa.Tier, sa.KBuildout);
            Assert.DoesNotContain(s.CarriedLots, l => l.Band == other);
            Assert.DoesNotContain(s.ActiveLots, l => l.Band == other);
        }

        // 決済の期の AuctionEngine.Step が固めた値を -1 に戻す（戻さないと、決済から次の告知までの間に繰越の枠へ固めた値が効く・k13 のレビュー P2-4）
        [Fact]
        public void SettleStage_ResetsLateEntrantGen()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Lot sa = FirstLot(s, PoolKind.SetAside);
            Assert.Equal(sa.Gen, s.LateEntrantGen);
            int start = s.Tick.Value;
            for (int t = start; t < start + 20 && AuctionCalendar.NormalStage(s) != AuctionStage.Settle; t++) s.Tick = new TickIndex(t + 1);
            Assert.Equal(AuctionStage.Settle, AuctionCalendar.NormalStage(s));
            Assert.Equal(sa.Gen, s.LateEntrantGen);
            AuctionEngine.Step(s, P, new LedgerBuffer(), new EventBuffer());
            Assert.Equal(-1, s.LateEntrantGen);
        }

        // 新しい告知は前の競りの固定値を持ち越さない。枠のない告知は -1。固定値は保存で往復し、-1 は書かない
        [Fact]
        public void LateEntrantGen_IsResetByTheNextAnnounce_AndSurvivesTheSave()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Assert.True(s.LateEntrantGen >= 0);
            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(Carrier.Persistence.Serializer.ToCanonicalBytes(s));
            Assert.Equal(s.LateEntrantGen, back.LateEntrantGen);

            WorldState none = M3AuctionFixture.Create();   // FoundedTick < 0: 枠の無い世界
            none.LateEntrantGen = 2;
            AuctionAnnounce.Announce(none, P, new EventBuffer());
            Assert.Equal(-1, none.LateEntrantGen);
            WorldState back2 = Carrier.Persistence.Serializer.FromCanonicalBytes(Carrier.Persistence.Serializer.ToCanonicalBytes(none));
            Assert.Equal(-1, back2.LateEntrantGen);
        }

        [Fact]
        public void CannotBidOnAnOpenLotWhileTheSlotIsOffered_ButCanBidOnTheSlot()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Lot sa = FirstLot(s, PoolKind.SetAside), open = FirstLot(s, PoolKind.Normal);
            Assert.True(AuctionBidding.PlayerBidsOnlySetAside(s, open.Band));
            Assert.Equal(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in open, open.Reserve * 2));
            Assert.NotEqual(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in sa, sa.Reserve));
        }

        [Fact]
        public void WithoutASlot_OpenBidStillWorks()
        {
            WorldState s = M3AuctionFixture.Create();   // 後発事業者枠の無い世界（FoundedTick < 0）
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Lot open = FirstLot(s, PoolKind.Normal);
            Assert.False(AuctionBidding.PlayerBidsOnlySetAside(s, open.Band));
            Assert.NotEqual(ReasonCode.NotEligible, AuctionBidding.CheckBidTerms(s, P, Player, in open, open.Reserve * 2));
        }

        // AUC-27c・AUC-5: 枠のある自社は開放の資格者に数えない。数えると開放のロットが AI の数だけ残り、入札した AI が全員 R で落札した
        [Fact]
        public void WithASlot_OpenLotsDoNotCountThePlayer_SoOneOpenBidderLoses()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            Lot open = FirstLot(s, PoolKind.Normal);
            Assert.False(AuctionBidding.IsEligibleOpen(s, Player, band, open.Gen));
            int bidders = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligibleOpen(s, c, band, open.Gen)) { s.Bids[c] = open.Reserve * (2 + c); bidders++; }
            int openLots = s.ActiveLots.FindAll(l => l.Band == band && l.PoolKind == PoolKind.Normal).Count;
            Assert.True(bidders >= 2, "前提: 開放に入札できる AI が 2 社以上");
            Assert.Equal(bidders - 1, openLots);

            var ev = new EventBuffer();
            AuctionSettlement.Settle(s, P, band, new LedgerBuffer(), ev);
            int openWins = 0;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.AuctionResult r && r.Pool == PoolKind.Normal)
                {
                    openWins++;
                    Assert.True(r.ClearingPrice > open.Reserve, "負けた AI の額で決まる（R ではない）");
                }
            Assert.Equal(bidders - 1, openWins);
        }

        // AUC-8c ③: 自社が資格停止中は後発事業者枠を足さない（入札できない枠を出して売れ残らせない）。停止の欄は保存で往復する
        [Fact]
        public void WhileSuspended_NoSlotIsAdded_AndTheSuspensionSurvivesTheSave()
        {
            WorldState s = SmallPlayer();
            s.BidderSuspendedUntil[Player] = s.Tick.Value + 30;
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            Assert.DoesNotContain(s.ActiveLots, l => l.PoolKind == PoolKind.SetAside);

            WorldState back = Carrier.Persistence.Serializer.FromCanonicalBytes(Carrier.Persistence.Serializer.ToCanonicalBytes(s));
            Assert.Equal(s.BidderSuspendedUntil[Player], back.BidderSuspendedUntil[Player]);
        }

        // AUC-2・27c: 帯域が set-aside だけの回でも、枠のある自社は名簿に載る（名簿の世代を開放のロットから取っていて、無いと自社を落としていた）
        [Fact]
        public void SetAsideOnlyBand_PlayerWithTheSlot_IsOnTheRoster()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            s.ActiveLots.RemoveAll(l => l.Band == band && l.PoolKind == PoolKind.Normal);
            var ev = new EventBuffer();
            AuctionAnnounce.CloseRegistry(s, P, band, ev);
            Assert.Contains(ev.Items, e => e is AuctionEvent.BidderRosterEntry r && r.Company.Value == Player + 1 && r.Pool == PoolKind.SetAside);
        }

        // AUC-27c・AUC-6: 枠のある自社は開放の名簿に載らない（載ると開放の数に入り、支配的な AI が単独でも AUC-6 が発動しない）
        [Fact]
        public void WithASlot_PlayerIsOnlyOnTheSetAsideRoster()
        {
            WorldState s = SmallPlayer();
            AuctionAnnounce.Announce(s, P, new EventBuffer());
            int band = AuctionCalendar.BandOf(s.AuctionIndex);
            var ev = new EventBuffer();
            AuctionAnnounce.CloseRegistry(s, P, band, ev);
            bool openEntry = false, saEntry = false;
            foreach (GameEvent e in ev.Items)
                if (e is AuctionEvent.BidderRosterEntry r && r.Company.Value == Player + 1)
                {
                    if (r.Pool == PoolKind.Normal) openEntry = true; else saEntry = true;
                }
            Assert.False(openEntry);
            Assert.True(saEntry);
        }
    }
}

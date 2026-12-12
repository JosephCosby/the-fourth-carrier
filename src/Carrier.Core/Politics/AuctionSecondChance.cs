using System;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// AUC-17f: 新しい世代の最初の競りで負けた自社への追加の 1 枚（創業から始めた自社だけ・世代に 1 回・予告の 10 期後の phase 9）。
    /// 状態は <see cref="WorldState.SecondChance"/> 1 欄。段は決済のティックから数える（告知 −8・締切 −4・入札 −1・決済 0）。
    /// </summary>
    public static class AuctionSecondChance
    {
        /// <summary>予告（通常オークションの決済の期）から 17f の決済まで。次の通常の告知（決済 −8 ＝ 予告 +12）より前に終える。</summary>
        public const int NoticeToSettle = 10;

        // ε: 自社の入札 ≥ ε × 余力（低く入れて負け、最低価格で買う道をふさぐ）。κ: 最低価格 ＝ max(R, κ × 入札)
        private const long EpsNum = 1, EpsDen = 2, KappaNum = 1, KappaDen = 2;

        /// <summary>通常オークション決済の前に控える物（決済で入札が消える）。</summary>
        public struct Probe
        {
            public bool HasLot;
            public int Gen;
            public bool FirstInGen;
            public bool Valid;
            public Money Bid;
        }

        /// <summary>世代 gen 以下の全世代を済みにした印（版 47 以下のセーブの読込）。</summary>
        public static int SeenThrough(int gen)
        {
            if (gen < 0) return 0;
            if (gen >= Dim.Gens) gen = Dim.Gens - 1;
            return (1 << (gen + 1)) - 1;
        }

        public static bool IsPending(WorldState s) => s.SecondChance.SettleTick > 0;

        public static bool IsBandBusy(WorldState s, int band) => IsPending(s) && s.SecondChance.Band == band;

        private static int Lead(WorldState s) => s.SecondChance.SettleTick - s.Tick.Value;

        /// <summary>告知の後から決済までか（ロットがある間）。</summary>
        public static bool IsAnnounced(WorldState s) => IsPending(s) && Lead(s) >= 0 && Lead(s) <= AuctionCalendar.AnnounceLead;

        public static AuctionStage StageAt(WorldState s)
        {
            if (!IsPending(s)) return AuctionStage.None;
            int lead = Lead(s);
            return lead == AuctionCalendar.AnnounceLead ? AuctionStage.Announce
                : lead == AuctionCalendar.CloseRegistryLead ? AuctionStage.CloseRegistry
                : lead == AuctionCalendar.BidLead ? AuctionStage.AcceptBids
                : lead == 0 ? AuctionStage.Settle
                : AuctionStage.None;
        }

        /// <summary>17f のロットか（予告中の帯域の、告知の後のロット。同じ帯域に別の競りは重ならない）。</summary>
        public static bool IsLot(WorldState s, in Lot lot)
            => IsAnnounced(s) && lot.PoolKind == PoolKind.Normal && lot.Band == s.SecondChance.Band;

        /// <summary>
        /// 稟議の 23 型が見る「今の窓」: 17f が告知から決済までなら 17f、そうでなければ今の通常オークション。
        /// 17f の窓（phase 1〜9）は通常の告知（phase 11）より前に終わるので重ならない。
        /// </summary>
        public static int WindowBandAndLead(WorldState s, out int lead)
        {
            if (IsAnnounced(s)) { lead = Lead(s); return s.SecondChance.Band; }
            lead = AuctionCalendar.NormalSettleTick(s).Value - s.Tick.Value;
            return AuctionCalendar.BandOf(s.AuctionIndex);
        }

        /// <summary>通常オークション A の決済の直前に、自社の入札と A のロットを控える。</summary>
        public static Probe Capture(WorldState s, AuctionParams P, int band)
        {
            var p = default(Probe);
            if (s.FoundedTick < 0) return p;
            int li = -1;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal) { li = i; break; }
            if (li < 0) return p;
            Lot lot = s.ActiveLots[li];
            p.HasLot = true;
            p.Gen = lot.Gen;
            p.FirstInGen = (s.SecondChance.SeenGenMask & (1 << lot.Gen)) == 0;

            int me = AuctionValuation.PlayerSlot;
            Money b = s.Bids[me];
            if (b.Raw <= 0 || AuctionBidding.PlayerBidsOnlySetAside(s, band)) return p;
            if (!AuctionBidding.IsEligibleForLot(s, me, in lot) || b < lot.Reserve) return p;
            // 余力は入札の保証金を戻した額で見る（決済の期の現金は保証金の分だけ入札の期より少ない）
            Money room = AuctionBidding.ComputeBidCapacity(s, me) + AuctionBidding.Bond(P, b) - AuctionBidding.DutyBuildout(s, me, in lot);
            if ((Int128)b.Raw * EpsDen < (Int128)room.Raw * EpsNum) return p;
            p.Valid = true;
            p.Bid = b;
            return p;
        }

        /// <summary>通常オークション A の決済の後: 世代の最初の競りの印を立て、条件が揃えば 17f を予告する。</summary>
        public static void AfterNormalSettle(WorldState s, int band, in Probe p, EventBuffer events)
        {
            if (!p.HasLot || p.Gen < 0 || p.Gen >= Dim.Gens) return;
            SecondChanceState sc = s.SecondChance;
            sc.SeenGenMask |= 1 << p.Gen;
            s.SecondChance = sc;
            if (!p.Valid || !p.FirstInGen || IsPending(s)) return;
            int me = AuctionValuation.PlayerSlot;
            if (AuctionBidding.HoldsGeneration(s, me, p.Gen) || AuctionBidding.IsSuspended(s, me) || s.ExtraordinaryPending[band]) return;

            sc = s.SecondChance;
            sc.Band = band;
            sc.Gen = p.Gen;
            sc.SettleTick = s.Tick.Value + NoticeToSettle;
            sc.MinPrice = Round.Ceil(p.Bid, KappaNum, KappaDen);
            s.SecondChance = sc;
            events.Add(new AuctionEvent.ExtraordinaryAuctionNoticed(band, s.Tick, new TickIndex(sc.SettleTick)));
        }

        /// <summary>告知（決済 −8）: 世代 g・A と同じ帯域のロットを 1 枚。V_pub・R・義務ティア・K_buildout はここで凍結する。条件が崩れていれば取り下げる。</summary>
        public static void Announce(WorldState s, AuctionParams P, EventBuffer events)
        {
            int band = s.SecondChance.Band, gen = s.SecondChance.Gen;
            if (AuctionBidding.HoldsGeneration(s, AuctionValuation.PlayerSlot, gen) || s.ExtraordinaryPending[band] || AuctionAnnounce.CountLots(s, band) > 0)
            {
                Clear(s);
                return;
            }
            Money vPub = AuctionValuation.ComputeVpub(s, P, gen);
            Fx rhoOpen = P.RhoOpen(s.Regime, s.SetasideTriggerActive);
            Money resOpen = Fx.MulToMoney(vPub, rhoOpen, Rounding.Ceiling);
            int tier = AuctionAnnounce.TierCovFor(s, P);
            Money kBuild = AuctionValuation.ComputeKBuildout(s, P, vPub, tier);
            Money reserve = Money.Max(resOpen, s.SecondChance.MinPrice);
            s.ActiveLots.Add(new Lot
            {
                Id = EntityIdAllocator.Next(ref s.NextEntityId),
                Band = band, Gen = gen, PoolKind = PoolKind.Normal,
                VPub = vPub, Reserve = reserve, Tier = tier, KBuildout = kBuild,
            });
            events.Add(new AuctionEvent.AuctionAnnounced(
                s.Tick, band, gen, 1, 0, reserve, Money.Zero, tier, kBuild, AuctionValuation.Cap(P, vPub)));
        }

        /// <summary>登録締切（決済 −4）: 名簿は自社だけ。AUC-6 の再凍結は掛けない。</summary>
        public static void CloseRegistry(WorldState s, EventBuffer events)
        {
            int band = s.SecondChance.Band;
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.Band != band || !AuctionBidding.IsEligibleForLot(s, AuctionValuation.PlayerSlot, in lot)) continue;
                events.Add(new AuctionEvent.BidderRosterEntry(s.Tick, band, PoolKind.Normal, new EntityId(AuctionValuation.PlayerSlot + 1)));
                return;
            }
        }

        /// <summary>決済（予告 +10 期）。売れ残りは繰り越さず捨てる（AI へ向かう供給を増やさない）。</summary>
        public static void Settle(WorldState s, AuctionParams P, LedgerBuffer ledger, EventBuffer events)
        {
            AuctionSettlement.Settle(s, P, s.SecondChance.Band, ledger, events, dropUnsold: true);
            Clear(s);
        }

        private static void Clear(WorldState s)
        {
            SecondChanceState sc = s.SecondChance;
            sc.Band = 0; sc.Gen = 0; sc.SettleTick = 0; sc.MinPrice = Money.Zero;
            s.SecondChance = sc;
        }
    }
}

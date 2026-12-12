using System;
using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public abstract record AuctionEvent : GameEvent
    {
        /// <summary>AUC-1 告知（phase 11／臨時は phase 18）。**公開情報のみ**（AUC-1 の公開粒度表）。</summary>
        public sealed record AuctionAnnounced(
            TickIndex Tick, int Band, int Gen, int LotCount, int SetAsideCount,
            Money ReserveOpen, Money ReserveSetAside, int Tier, Money KBuildout, Money Cap) : AuctionEvent;

        /// <summary>AUC-2 適格入札者名簿の公開。**社名のみ・入札額は非公開。**1 社につき 1 件発行する。</summary>
        public sealed record BidderRosterEntry(TickIndex Tick, int Band, PoolKind Pool, EntityId Company) : AuctionEvent;

        /// <summary>AUC-6b 単独入札者局面の再凍結（`40-03` §3.4「黙って値を変えない」）。</summary>
        public sealed record SoleBidderRepricing(
            TickIndex Tick, int Band, Money NewReserve, int NewTier, Money NewKBuildout) : AuctionEvent;

        /// <summary>
        /// 入札の受理。**入札額を載せない**（上記の拘束）。
        /// プレイヤー経路（T1 の `C-16 SubmitBid` の `Apply`）・AI 経路（T8 §3.8）の双方がこの 1 件を発行する。
        /// </summary>
        public sealed record BidAccepted(EntityId Company, EntityId Lot) : AuctionEvent;

        /// <summary>AUC-40 結果の公開 —— **落札者と決定価格のみ。**1 落札者につき 1 件。</summary>
        public sealed record AuctionResult(
            TickIndex Tick, int Band, PoolKind Pool, EntityId Company, EntityId Lot, Money ClearingPrice) : AuctionEvent;

        /// <summary>プールが不成立（有効入札 0）だったことの公開。決定価格を持たない。</summary>
        public sealed record AuctionUnsold(TickIndex Tick, int Band, PoolKind Pool, int CarriedLots) : AuctionEvent;

        /// <summary>AUC-9b・C-BETA。`cap` が拘束した ＝ **較正不足の警報**（`40-03` §3.6.1・CHK-05）。</summary>
        public sealed record CapBoundDiagnostic(
            TickIndex Tick, int Band, Money Cap, Money PriceBeforeCap) : AuctionEvent;

        /// <summary>AUC-8c ① 決済不能。ロットは規制当局へ戻る（INV-BAND）。</summary>
        public sealed record LotReturnedToRegulator(TickIndex Tick, EntityId Lot, int Band) : AuctionEvent;

        /// <summary>AUC-8c ③ 入札資格停止。Until は次の通常オークションの決済の期（暦は 20 期か 40 期）。</summary>
        public sealed record BidderSuspended(EntityId Company, TickIndex Until) : AuctionEvent;

        /// <summary>AUC-38 ＋ `31` §8.1.1 規則 BC-1。AI 落札者の義務 capex 発注（マーケット別）。</summary>
        public sealed record CapexOrderPlaced(
            EntityId Company, int Market, int Gen, Money Amount, TickIndex OrderTick) : AuctionEvent;

        /// <summary>AUC-17c／AUC-17e 臨時オークションの予告（滞留 3 枚到達時に即時。FR-401）。</summary>
        public sealed record ExtraordinaryAuctionNoticed(
            int Band, TickIndex NoticeTick, TickIndex SettleTick) : AuctionEvent;

        public sealed record EntrantAdmitted(
            TickIndex Tick, int Band, EntityId Company, int EntrantsUsed, Money InitialCapital) : AuctionEvent;

    }
}

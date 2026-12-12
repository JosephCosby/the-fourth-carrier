using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AuctionInvariants
    {
        /// <summary>通常オークションの拘束区間は phase 18（入札）〜 phase 19（決済完了）。AUC-8b。</summary>
        public const int NormalBidPhase = 18;
        /// <summary>臨時オークションの入札は phase 5、決済は phase 6（AUC-17e）。</summary>
        public const int ExtraordinaryBidPhase = 5;

        /// <summary>
        /// 当ティックが**保証金の拘束区間の内側**か。
        /// 拘束は入札ティックの T15 で `#76` に現れ、決済ティックの T15 で解放される。
        /// ∴ **ティック終端（T18）で `#76` が非 0 でよいのは入札ティックだけ**である。
        /// </summary>
        public static bool IsBondWindow(WorldState s)
        {
            if (AuctionCalendar.NormalStage(s) == AuctionStage.AcceptBids) return true;
            if (AuctionSecondChance.StageAt(s) == AuctionStage.AcceptBids) return true;   // AUC-17f の入札の期（phase 8）
            int phase = AuctionCalendar.PhaseOf(s.Tick);
            if (phase != ExtraordinaryBidPhase) return false;
            for (int b = 0; b < Dim.Bands; b++) if (s.ExtraordinaryPending[b]) return true;
            return false;
        }

        public static bool CheckBondInvariant(WorldState s, AuctionParams P, out string detail)
        {
            bool window = IsBondWindow(s);
            for (int c = 0; c < Dim.Companies; c++)
            {
                long actual = s.BidBondLocked[c].Raw;
                if (!window)
                {
                    // (i) 決済後の全ティック: 拘束は 1 CU も残ってはならない
                    if (actual != 0)
                    {
                        detail = $"CHK-06(i) 拘束区間外で bid_bond_locked[{c}] = {actual}"
                               + $"（tick={s.Tick.Value} phase={AuctionCalendar.PhaseOf(s.Tick)}）";
                        return false;
                    }
                    continue;
                }
                // (ii) 拘束区間内: 厳密一致（二重ロックはここで落ちる）
                long expected = s.Bids[c].Raw == 0 ? 0 : AuctionBidding.Bond(P, s.Bids[c]).Raw;
                if (actual != expected)
                {
                    detail = $"CHK-06(ii) 拘束区間内で bid_bond_locked[{c}] = {actual}（期待 {expected}"
                           + $" = ceil(γ_bond × bids[{c}]={s.Bids[c].Raw})。tick={s.Tick.Value}）";
                    return false;
                }
            }
            detail = "";
            return true;
        }

        /// <summary>
        /// **CHK-08 ＝ INV-SA**: プレイヤーが set-aside のロットに入札できるのは AUC-27c の後発事業者枠だけ。
        /// 枠の適格（創業の自社・有効な免許 1 枚以上・そのロットの世代の免許なし・全国シェアが免許事業者の中で最も低い）を、
        /// IsLateEntrant を呼ばずに免許の一覧から数えて確かめる（全免許剥奪状態は適格にならない）。最小のシェアは告知で固めた世代（LateEntrantGen）の枠なら問わない。
        /// 世代を見ない経路（生涯フラグ `ever_held_license` 由来・CHK-18）も見る。
        /// </summary>
        public static bool CheckPlayerNeverSetAsideEligible(WorldState s, out string detail)
        {
            int me = AuctionValuation.PlayerSlot;
            if (AuctionBidding.IsEligible(s, me, PoolKind.SetAside))
            {
                detail = "CHK-08 プレイヤーが set-aside 適格になっている"
                       + $"（ever_held_license={s.CompaniesArr[me].EverHeldLicense}）";
                return false;
            }
            var id = new EntityId(me + 1);
            Fx mine = AuctionValuation.NationalShare(s, me);
            for (int i = 0; i < s.ActiveLots.Count; i++)
            {
                Lot lot = s.ActiveLots[i];
                if (lot.PoolKind != PoolKind.SetAside || !AuctionBidding.IsEligibleForLot(s, me, in lot)) continue;
                bool licensed = false, sameGen = false, lowest = true;
                for (int k = 0; k < s.Licenses.Count; k++)
                {
                    License l = s.Licenses[k];
                    if (l.Holder != id || l.Status != LicenseStatus.Active) continue;
                    licensed = true;
                    if (l.Gen == lot.Gen) sameGen = true;
                }
                for (int c = 0; c < Dim.Companies; c++)
                    if (c != me && s.CompaniesArr[c].Active && Law.Concentration.HoldsActiveLicense(s, new EntityId(c + 1))
                        && AuctionValuation.NationalShare(s, c).Raw < mine.Raw) lowest = false;
                if (s.FoundedTick < 0 || !licensed || sameGen || (!lowest && !(s.LateEntrantGen == lot.Gen && lot.Band == AuctionCalendar.BandOf(s.AuctionIndex))))   // 告知で固めた枠は順位が入れ替わっても適格（AUC-27c）
                {
                    detail = $"CHK-08 自社が後発事業者枠の外で set-aside のロットに適格（創業 {s.FoundedTick >= 0}・免許 {licensed}・同じ世代 {sameGen}・最小のシェア {lowest}）";
                    return false;
                }
            }
            detail = "";
            return true;
        }

        /// <summary>
        /// **CHK-01 ＝ INV-LOT**（開放プール限定）: `N_open ≤ max(1, 開放適格者 − 1)`。
        /// </summary>
        public static bool CheckInvLot(WorldState s, int band, out string detail)
        {
            int nOpen = 0;
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal) nOpen++;

            int? gen = AuctionCalendar.NormalLotGenOf(s, band);   // KI-1493: 走査を 1 本に集約
            if (!gen.HasValue)   // KI-1492: 開放ロットが無い帯域は適格数の再適用をスキップ（nOpen は必ず 0）
            {
                detail = "";
                return true;
            }
            int eligible = 0;
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsEligibleOpen(s, c, band, gen.Value)) eligible++;   // AUC-5・7b・27c
            int lim = eligible - 1; if (lim < 1) lim = 1;
            if (nOpen > lim)
            {
                detail = $"CHK-01 N_open={nOpen} > max(1, 適格 {eligible} − 1)={lim}";
                return false;
            }
            detail = "";
            return true;
        }

        /// <summary>
        /// **CHK-02 ＝ INV-BAND**（`auction.md`§2.4.3 AUC-17b。v1.2.13 でプールスコープを明確化）:
        /// 同一帯域**かつ同一プール**（開放プール同士・set-aside プール同士）のロットは
        /// `gen`／`tier` が同一であること。**プール間の同質性は要求しない**——AUC-6b の
        /// sole-bidder 再凍結は開放プールのみを対象とするため、開放プールと set-aside プールの
        /// 間では告知後にティアが乖離しうる（これは INV-BAND の破れではない。同ファイル「証明が
        /// プール内同質性で足りる理由」: AUC-7 により両プールへの適格性は相互排他のため、
        /// ロット間の選好が発生しうるのは同一プール内に限られる）。
        /// （`expiry` はロットではなく免許の属性であるため、ロット側では `tier` までを検査する。）
        /// </summary>
        public static bool CheckInvBand(WorldState s, out string detail)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++)
                for (int j = i + 1; j < s.ActiveLots.Count; j++)
                {
                    Lot a = s.ActiveLots[i], b = s.ActiveLots[j];
                    if (a.Band != b.Band) continue;             // 別帯域 ＝ 別オークション（区画）
                    if (a.PoolKind != b.PoolKind) continue;     // プール間の乖離は許容（AUC-17b。v1.2.13）
                    if (a.Gen != b.Gen || a.Tier != b.Tier)
                    {
                        detail = $"CHK-02 同一帯域 {a.Band} の同一プール（{a.PoolKind}）のロットで"
                               + $" gen/tier が不一致（{a.Gen}/{a.Tier} vs {b.Gen}/{b.Tier}）";
                        return false;
                    }
                }
            detail = "";
            return true;
        }
    }
}

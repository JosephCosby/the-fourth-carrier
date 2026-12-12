using System;
using Carrier.Core.Ai;
using Carrier.Core.Commands;
using Carrier.Core.Ledger;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    public static class AuctionEngine
    {
        /// <summary>
        /// 段 14 の入口。`40-01` の T8 から、`33` §11.2 の第 8〜14 段の**最後**に呼ぶ。
        /// （`40-03` §2.2「T8 内部の順序は `33` §11.2 の相対順序を保つ」）
        /// </summary>
        public static void Step(WorldState s, AuctionParams P, LedgerBuffer ledger, EventBuffer events)
        {
            // ── ⓪ LIC-7 更新審査（`40-03` §4.5）───────────────────────────────
            // ★**告知より前**に置く。更新拒否 → `Expired` になった免許が、
            //   **同一ティックの `Announce` で AUC-17 のロットに合流する**（電波を遊休化させない）。
            //   置き場の根拠と代償は `LicenseRenewalCycle` のヘッダに書いた。
            LicenseRenewalCycle.Step(s, P, ledger, events);

            int phase = AuctionCalendar.PhaseOf(s.Tick);
            int normalBand = AuctionCalendar.BandOf(s.AuctionIndex);

            // ── ① 通常オークション ────────────────────────────────────────────
            // ★§3.1: `t ≡ 18` では通常の入札受理と臨時の告知が併走しうる。
            //   **通常の入札受理を先に行う** —— 臨時の告知が `active_lots` を増やしてから入札を回すと、
            //   同一ティックで告知されたばかりのロットに入札できてしまう（AUC-3「入札は 1 回」の破れ）。
            switch (AuctionCalendar.NormalStage(s))
            {
                case AuctionStage.Announce:
                    AuctionAnnounce.Announce(s, P, events);
                    AuctionAnnounce.MaybeSpawnEntrant(s, P, normalBand, ledger, events);
                    break;
                case AuctionStage.CloseRegistry:
                    AuctionAnnounce.CloseRegistry(s, P, normalBand, events);
                    break;
                case AuctionStage.AcceptBids:
                    RunAiBidRound(s, P, normalBand, ledger, events);
                    break;
                case AuctionStage.Settle:
                    AuctionSecondChance.Probe second = AuctionSecondChance.Capture(s, P, normalBand);   // AUC-17f: 決済で入札が消える前に控える
                    AuctionSettlement.Settle(s, P, normalBand, ledger, events);
                    AuctionSecondChance.AfterNormalSettle(s, normalBand, in second, events);
                    s.LateEntrantGen = -1;   // AUC-27c: 告知で固めた枠の適格はこの競りの決済まで
                    // ★通常オークションの決済だけが `auction_index` を前進させる（F-23）。
                    //   臨時で前進させると `33` AUC-1 が「変更しない」と定めた公開カレンダー（帯域列）が動く。
                    AuctionSettlement.AdvanceAuctionIndex(s);
                    break;
            }

            // ── ①b 新しい世代の最初の競りで負けた自社への追加の 1 枚（AUC-17f。決済 −8／−4／−1／0 ＝ phase 1／5／8／9）────
            // 入札は T1 の C-16 が受理済み。AI は入札も名簿への登録もしない（資格は IsEligibleForLot が自社だけに絞る）
            switch (AuctionSecondChance.StageAt(s))
            {
                case AuctionStage.Announce: AuctionSecondChance.Announce(s, P, events); break;
                case AuctionStage.CloseRegistry: AuctionSecondChance.CloseRegistry(s, events); break;
                case AuctionStage.Settle: AuctionSecondChance.Settle(s, P, ledger, events); break;
            }

            // ── ② 臨時オークション（AUC-17c／AUC-17e。帯域番号の昇順に 1 帯域ずつ）────
            for (int band = 0; band < Dim.Bands; band++)
            {
                if (!s.ExtraordinaryPending[band]) continue;
                // 段は予告で決まった決済から数える（AUC-17e）。告知でロットを供出するまでは締切・入札・決済を動かさない。
                // phase だけで段を決めると、予告が phase 19・0〜6 に来たとき告知より先に phase 6 が来て空の決済で旗を下ろし、予告が 2 回出た
                AuctionStage stage = AuctionCalendar.ExtraordinaryStageAt(phase);
                if (stage != AuctionStage.Announce && AuctionAnnounce.CountLots(s, band) == 0) break;
                switch (stage)
                {
                    case AuctionStage.Announce:
                        // 予告 → 最初の phase 18 で告知 → 8 ティック後の phase 6 で決済
                        if (!AuctionAnnounce.HasLot(s, band, PoolKind.Normal)
                            && !AuctionAnnounce.HasLot(s, band, PoolKind.SetAside))
                            AnnounceExtraordinary(s, P, band, events);
                        AuctionAnnounce.MaybeSpawnEntrant(s, P, band, ledger, events);   // ★KI-027
                        break;
                    case AuctionStage.CloseRegistry:
                        AuctionAnnounce.CloseRegistry(s, P, band, events);
                        break;
                    case AuctionStage.AcceptBids:
                        RunAiBidRound(s, P, band, ledger, events);
                        break;
                    case AuctionStage.Settle:
                        AuctionSettlement.Settle(s, P, band, ledger, events);
                        s.ExtraordinaryPending[band] = false;
                        break;
                }
                break;   // 1 回の phase につき 1 帯域に限る（INV-BAND。§3.9）
            }
        }

        /// <summary>
        /// 臨時オークションの告知。**帯域は滞留帯域**であり `BandOf(auction_index)` を用いない
        /// （INV-BAND: 返還免許を異なる帯域のオークションに混ぜてはならない）。
        /// </summary>
        private static void AnnounceExtraordinary(WorldState s, AuctionParams P, int band, EventBuffer events)
        {
            int gen = AuctionCalendar.GenOf(s);
            Money vPub = AuctionValuation.ComputeVpub(s, P, gen);
            Fx rhoOpen = P.RhoOpen(s.Regime, s.SetasideTriggerActive);
            Money resOpen = Fx.MulToMoney(vPub, rhoOpen, Rounding.Ceiling);
            Money resSa = Round.Ceil(resOpen, P.ReserveSetAsideNum, P.ReserveSetAsideDen);
            int tier = AuctionAnnounce.TierCovFor(s, P);                     // ★KI-022: 難易度シフト込み
            Money kBuild = AuctionValuation.ComputeKBuildout(s, P, vPub, tier);

            // AUC-8c ③: 停止中に告知した臨時は、決済の期が停止の終わりを越えても決済まで入札させない（告知の数え方と入札の資格をそろえる）
            int settle = AuctionCalendar.FirstPhase6AtLeastNTicksAfter(s.Tick, 1).Value;
            for (int c = 0; c < Dim.Companies; c++)
                if (AuctionBidding.IsSuspended(s, c) && s.BidderSuspendedUntil[c] < settle) s.BidderSuspendedUntil[c] = settle;

            AuctionAnnounce.SupplyReturnedLicenses(s, band, gen, vPub, resOpen, tier, kBuild);
            AuctionAnnounce.RefreezeCarried(s, band, gen, vPub, resOpen, resSa, tier, kBuild);   // DC-16
            AuctionAnnounce.EnforceInvLotOnSupply(s, band, gen);   // KI-1442

            events.Add(new AuctionEvent.AuctionAnnounced(
                s.Tick, band, gen, AuctionAnnounce.CountLots(s, band), AuctionAnnounce.CountSetAsideLots(s, band),
                resOpen, resSa, tier, kBuild, AuctionValuation.Cap(P, vPub)));
        }

        /// <summary>
        /// phase 18（臨時は phase 5）の入札受付フェーズ —— **AI 全社を回す**（AUC-30／AUC-31）。
        /// **プレイヤーは T1 のコマンド経路で既に `#77` へ載っている**（`40-01` §5.2「T1 は T8 より前」）。
        /// </summary>
        public static void RunAiBidRound(WorldState s, AuctionParams P, int band,
                                         LedgerBuffer ledger, EventBuffer events)
        {
            Span<int> order = stackalloc int[Dim.Companies];
            for (int i = 0; i < Dim.Companies; i++) order[i] = i;      // ★裁定 3 ＝ D-1: EntityId 昇順
            RunAiBidRound(s, P, band, ledger, events, order);
        }

        /// <summary>
        /// 反復順序を明示する版。**検査専用の入口**（順序不変性のプロパティ検査に用いる）。
        /// 本番経路は必ず昇順で呼ぶこと。
        /// </summary>
        public static void RunAiBidRound(WorldState s, AuctionParams P, int band,
                                         LedgerBuffer ledger, EventBuffer events, ReadOnlySpan<int> order)
        {
            for (int i = 0; i < order.Length; i++)
                AiBidPolicy.Submit(s, P, order[i], band, ledger, events);
        }
    }
}

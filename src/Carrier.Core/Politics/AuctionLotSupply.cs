using System;
using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>
    /// 返還免許の滞留計数と臨時オークションの起動（`40-03` §3.9・`33` AUC-17／AUC-17c／AUC-17e）。
    /// **T8 内・`Announce` の前**に走る。
    /// 通常オークションへの合流（AUC-17）は `AuctionAnnounce.SupplyReturnedLicenses` が持つ。
    /// </summary>
    public static class AuctionLotSupply
    {
        public static int Stagnant(WorldState s, int band)
        {
            int n = 0;
            for (int i = 0; i < s.Licenses.Count; i++)
            {
                License l = s.Licenses[i];
                if (l.Band != band) continue;
                if (IsReturnedToRegulator(l.Status)) n++;
            }
            return n;
        }

        /// <summary>同じ帯域の繰越ロットの枚数（滞留から引く・AUC-17 の滞留の数え）</summary>
        public static int CountCarried(WorldState s, int band)
        {
            int n = 0;
            for (int i = 0; i < s.CarriedLots.Count; i++) if (s.CarriedLots[i].Band == band) n++;
            return n;
        }

        public static bool IsReturnedToRegulator(LicenseStatus st)
            => Law.LicenseRules.IsReturnedToRegulator(st);

        /// <summary>
        /// `HasScheduledAuction(s, band)`（`40-03` §3.9・auction.md AUC-17c）:
        /// **当該帯域が、今の回または次の回で通常オークションの対象になる** ——
        /// 臨時は phase 18 → 翌周期の phase 6 にまたがるため、**両方の帯域を避けないと INV-BAND の
        /// 区画（`band`）が壊れる。**
        /// </summary>
        public static bool HasScheduledAuction(WorldState s, int band)
            => band == AuctionCalendar.BandOf(s.AuctionIndex)
            || band == AuctionCalendar.BandOf(s.AuctionIndex + 1);

        /// <summary>
        /// `LotSupply.Step`（`40-03` §3.9）。滞留が閾値に達した帯域について臨時オークションを予告する。
        /// **予告は滞留 3 枚到達ティックに即時**（FR-401）。
        /// **1 回の phase 6 で開催する臨時は 1 帯域に限る**ため、帯域番号の昇順に 1 件だけ立てる。
        /// </summary>
        public static void Step(WorldState s, AuctionParams P, EventBuffer events)
        {
            for (int band = 0; band < Dim.Bands; band++)
            {
                if (s.ExtraordinaryPending[band]) continue;            // #100: 二重起動防止
                if (HasScheduledAuction(s, band)) continue;            // 同一帯域の次回に合流（AUC-17）
                if (AuctionSecondChance.IsBandBusy(s, band)) continue; // AUC-17f の窓の帯域に臨時を重ねない（INV-BAND）
                if (Stagnant(s, band) - CountCarried(s, band) < P.StagnantThreshold) continue;   // まだ供出していない返還だけを数える（売れ残った臨時を立て直さない）

                // 既に別帯域の臨時が走っているなら立てない（1 回の phase 6 で 1 帯域。INV-BAND）
                bool otherPending = false;
                for (int b2 = 0; b2 < Dim.Bands; b2++) if (s.ExtraordinaryPending[b2]) { otherPending = true; break; }
                if (otherPending) continue;

                s.ExtraordinaryPending[band] = true;
                TickIndex settle = AuctionCalendar.FirstPhase6AtLeastNTicksAfter(
                    s.Tick, P.ExtraordinaryNoticeLead);                // AUC-17e
                events.Add(new AuctionEvent.ExtraordinaryAuctionNoticed(band, s.Tick, settle));
                break;                                                 // 帯域番号の昇順に 1 帯域ずつ
            }
        }
    }

    public static class AuctionBlackout
    {
        /// <summary>ブラックアウト幅 B ＝ 3 ⇒ h ＝ (B−1)/2 ＝ 1（`40-03` §8.4）。</summary>
        public const int HalfWidth = 1;

        public static void Contribute(bool[] set, WorldState s)
        {
            if (set is null || set.Length < Dim.BlackoutLen) return;
            Mark(set, 19);   // 通常の決済は不定期でも phase 19（見送る周期も同じ位相を塞ぐ・暦を周期ごとに変えない）
            for (int b = 0; b < Dim.Bands; b++)
                if (s.ExtraordinaryPending[b] && AuctionAnnounce.CountLots(s, b) > 0) { Mark(set, 6); break; }   // 告知した後の決済の周期だけ（AUC-17e）
            if (AuctionSecondChance.IsAnnounced(s)) Mark(set, 9);   // AUC-17f の決済（phase 9）。選挙結果の位相と同じで、位相の集合は増えない
        }

        private static void Mark(bool[] set, int phase)
        {
            for (int d = -HalfWidth; d <= HalfWidth; d++)
                set[((phase + d) % Dim.BlackoutLen + Dim.BlackoutLen) % Dim.BlackoutLen] = true;   // OR 合成
        }
    }
}

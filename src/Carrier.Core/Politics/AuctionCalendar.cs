using System;
using Carrier.Core.Model;

namespace Carrier.Core.Politics
{
    /// <summary>オークションの手続段（`40-03` §3.1 のフェーズ暦が指す先）。</summary>
    public enum AuctionStage
    {
        None = 0,
        /// <summary>告知・凍結（AUC-1・AUC-19b）。</summary>
        Announce = 1,
        /// <summary>登録締切・名簿公開（AUC-2）＋ AUC-6 の再凍結判定。</summary>
        CloseRegistry = 2,
        AcceptBids = 3,
        /// <summary>開札・決済（AUC-9〜AUC-12）。</summary>
        Settle = 4,
    }

    /// <summary>オークションの種別（`33` AUC-17c・AUC-17e）。</summary>
    public enum AuctionKind { Normal = 0, Extraordinary = 1 }

    /// <summary>
    /// フェーズ暦（`40-03` §3.1・`33` AUC-1／AUC-2／AUC-3／AUC-17e）。
    /// **純関数のみ。**状態を書かない。
    /// </summary>
    public static class AuctionCalendar
    {
        /// <summary>1 オークション周期（`33` §1.2・`contracts/calendar-and-phases`）。</summary>
        public const int CycleTicks = 20;

        /// <summary>phase(t) ＝ t mod 20（負のティックでも 0..19 に落とす）。</summary>
        public static int PhaseOf(TickIndex t) => ((t.Value % CycleTicks) + CycleTicks) % CycleTicks;

        // 通常オークションは不定期（32 点の 19・PL 裁定 scratch/dec097/auction-irregular/answer-2.md の J1）。
        // 決済は phase 19 に固定（取引のブラックアウトの暦で、決済の 8〜2 期前の準備の窓 phase 11〜17 を丸ごと空けられるのは 19 だけ・FR-847／FR-848）。
        // 初回は t=19 に必ず開き、以後は開いた次の周期を 80% で開く・20% で見送る（見送った次の周期は必ず開く）。間隔は 20 期が 80%・40 期が 20%（平均 24）。
        // 段は決済からの相対: 告知 −8（＝予告。8 期前）・登録締切 −4・入札 −1・決済 0。
        public const int FirstNormalSettleTick = 19;
        private const int SkipOneInN = 5;
        public const int AnnounceLead = 8, CloseRegistryLead = 4, BidLead = 1;
        private const int NormalGapPurposeId = 6;

        /// <summary>測定台専用: true の間（このスレッドだけ）通常オークションを旧の 20 期固定で開く（不定期化の前後の供給と ROIC の比べ・PL 裁定 answer-v8 の K2）。本番のコードは立てない</summary>
        [ThreadStatic] public static bool MeasureFixedCycle;

        /// <summary>通常オークションの第 index 回（auction_index）の決済ティック。シードだけから決まる純関数（保存の型を増やさない）</summary>
        public static TickIndex NormalSettleTick(long masterSeed, int index)
        {
            int t = FirstNormalSettleTick;
            if (MeasureFixedCycle) return new TickIndex(t + CycleTicks * index);
            for (int i = 0; i < index; i++)
                t += CycleTicks * (Carrier.Core.Rng.Rng.DrawBelow((ulong)masterSeed, Carrier.Core.Rng.StreamId.WorldGen, i, 0, 0, NormalGapPurposeId, SkipOneInN) == 0 ? 2 : 1);
            return new TickIndex(t);
        }

        /// <summary>今の通常オークション（auction_index の回）の決済ティック</summary>
        public static TickIndex NormalSettleTick(WorldState s) => NormalSettleTick(s.MasterSeed, s.AuctionIndex);

        /// <summary>通常オークションの段（決済ティックからの相対）。決済ティック settle に対し、tick がどの段か</summary>
        public static AuctionStage NormalStageAt(TickIndex tick, TickIndex settle)
        {
            int lead = settle.Value - tick.Value;
            return lead == AnnounceLead ? AuctionStage.Announce
                : lead == CloseRegistryLead ? AuctionStage.CloseRegistry
                : lead == BidLead ? AuctionStage.AcceptBids
                : lead == 0 ? AuctionStage.Settle
                : AuctionStage.None;
        }

        /// <summary>この世界のこのティックの通常オークションの段</summary>
        public static AuctionStage NormalStage(WorldState s) => NormalStageAt(s.Tick, NormalSettleTick(s));

        /// <summary>
        /// 臨時オークション（AUC-17e。決済 −8／−4／−1 の相対オフセット）:
        /// 18 → Announce（前周期）／ 2 → CloseRegistry ／ 5 → AcceptBids ／ 6 → Settle。
        /// </summary>
        public static AuctionStage ExtraordinaryStageAt(int phase) => phase switch
        {
            18 => AuctionStage.Announce,
            2 => AuctionStage.CloseRegistry,
            5 => AuctionStage.AcceptBids,
            6 => AuctionStage.Settle,
            _ => AuctionStage.None,
        };

        /// <summary>
        /// AUC-17e「開催（決済）ティックは、予告ティックから 8 ティック以上後に到来する最初の phase 6」。
        /// </summary>
        public static TickIndex FirstPhase6AtLeastNTicksAfter(TickIndex notice, int lead)
        {
            int t = notice.Value + lead;
            for (int k = 0; k < CycleTicks; k++)
            {
                if (PhaseOf(new TickIndex(t + k)) == 6) return new TickIndex(t + k);
            }
            throw new InvalidOperationException("phase 6 が 20 ティック内に見つからない（暦の破れ）");
        }

        /// <summary>
        /// **［欠陥 F-2］帯域・世代のカレンダー。**
        /// `40-03` §3.3 は `band, gen = Calendar.BandOf(s.auction_index)` と書くが、
        /// **`Calendar.BandOf` の定義は設計コーパスのどこにも無い**（`33` AUC-1 は
        /// 「開催ティック・帯域・世代はキャンペーン開始時に全期間分公開」とだけ定め、内容を与えていない）。
        ///
        /// 本実装は **`band = auction_index mod 6`**（帯域を巡回・INV-BAND を満たす）と、
        /// **`gen = s.current_gen`**（#22。「当該世代」＝ 現行技術世代）を暫定として置く。
        /// **正本側の確定を要する**（→ 判定記録 F-2）。
        /// </summary>
        public static int BandOf(int auctionIndex)
            => ((auctionIndex % Dim.Bands) + Dim.Bands) % Dim.Bands;

        /// <summary>同上（世代）。`gen` は #22 `current_gen` を用いる。［欠陥 F-2］</summary>
        public static int GenOf(WorldState s)
        {
            int g = s.CurrentGen;
            if (g < 0) return 0;
            if (g >= Dim.Gens) return Dim.Gens - 1;
            return g;
        }

        /// <summary>KI-1493: 帯域の開放プールロットの世代を読む唯一の走査。無ければ null。</summary>
        public static int? NormalLotGenOf(WorldState s, int band)
        {
            for (int i = 0; i < s.ActiveLots.Count; i++)
                if (s.ActiveLots[i].Band == band && s.ActiveLots[i].PoolKind == PoolKind.Normal)
                    return s.ActiveLots[i].Gen;
            return null;
        }
    }
}

using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Economy
{
    /// <summary>
    /// **LAB-1(b) の毎ティック通知**: ネットワーク品質係数への減衰幅（`0〜0.15`）。
    /// `docs/core/detailed-design/40-03-politics-law.md` §6.4 の疑似コードが毎ティック `events.add(new QualityPenalty(...))` する
    /// パターンをそのまま踏襲する（`Politics.PoliticsEvents.OpinionUpdated` も毎ティック発行される
    /// 既存の先例と同型——`GS6_Events_AreNotDropped` に抵触しない。判定記録 103）。
    /// `PenaltyFraction` は減衰幅そのもの（品質への乗率は `1 − PenaltyFraction`）。
    /// </summary>
    public sealed record QualityPenalty(TickIndex Tick, Fx PenaltyFraction) : GameEvent;

    /// <summary>
    /// **LAB-2 のストライキ発生通知**（`docs/core/domains/politics-law/labor-and-ai-exit.md` §8）。
    /// 発生ティックの `T7_Labor` で発行する。効果（品質×0.75・新規獲得×0.40・SCANDAL+0.15）は
    /// 配管の順序制約（`T4` が `T7` より先に走る）により**翌ティックの `T4`** で適用される
    /// （`#115 strike_pending` 参照）。SCANDAL の加算は本イベントに束ねる——LAB-2 は
    /// 「発生した場合」の帰結を 1 セットとして記す（`33` §6.5 のロビイング発覚のように
    /// `ScandalRaised` を別途二重発行しない。判定記録 103）。
    /// </summary>
    public sealed record StrikeOccurred(TickIndex Tick) : GameEvent;
}

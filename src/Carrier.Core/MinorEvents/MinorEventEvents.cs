using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.MinorEvents
{
    public sealed record MinorEventRaised(EntityId Id, MinorEventKind Family, int Variant, EntityId Market, TickIndex Tick) : GameEvent;

    /// <summary>規則 3: 当ティックの合計影響上限（直近 4 ティック売上高の 3.0%）に達し、次ティックへ繰り延べた。</summary>
    public sealed record MinorEventDeferred(EntityId Id, MinorEventKind Family, int Variant, TickIndex Tick) : GameEvent;

    /// <summary>応答（`RespondToMinorEvent`）が適用され、事象が解決済みへ遷移した。</summary>
    public sealed record MinorEventResolved(EntityId Id, MinorEventKind Family, int Variant, int Choice, TickIndex Tick) : GameEvent;

    /// <summary>
    /// 規則 5: 同一 family の未対応（`#99 deferred_events`）が 4 件を超え、通常の作用先への影響が
    /// 飽和する代わりに `violations`／`O_*` への加算が 1 段階上がった（`docs/core/detailed-design/40-03-politics-law.md` §7
    /// `EscalateUnattended`）。
    /// </summary>
    public sealed record MinorEventEscalated(EntityId Id, MinorEventKind Family, TickIndex Tick) : GameEvent;
}

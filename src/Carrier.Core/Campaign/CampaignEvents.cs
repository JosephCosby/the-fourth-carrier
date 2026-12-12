using Carrier.Core.Commands;
using Carrier.Core.Model;

namespace Carrier.Core.Campaign
{
    public sealed record CampaignAchieved(TickIndex Tick) : GameEvent;

    public sealed record StageAdvancedToGrowth(TickIndex Tick) : GameEvent;

    public sealed record StageAdvancedToNational(TickIndex Tick) : GameEvent;
}

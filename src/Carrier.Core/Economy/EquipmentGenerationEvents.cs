using Carrier.Core.Commands;

namespace Carrier.Core.Economy
{
    public sealed record EquipmentGenerationAdvanced(int NewGen) : GameEvent;

    public sealed record EquipmentGenerationAnnounced(int Gen) : GameEvent;
}

using labyItems.Models.Rules;

namespace labyItems.Models.Characters;

public sealed record PowerAllocationOffer(
    string Source,
    int Level,
    PowerAllocationDefinition Definition,
    IReadOnlyList<DynamicPowerOption> CastablePowers);

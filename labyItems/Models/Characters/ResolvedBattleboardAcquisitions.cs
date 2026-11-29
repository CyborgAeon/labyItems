namespace labyItems.Models.Characters;

public sealed record ResolvedBattleboardAcquisitions(
    IReadOnlyList<AbilityDraft> Abilities,
    IReadOnlyList<InnateAbilityDraft> Innates,
    IReadOnlyList<ResolvedAbilityUsage> IntervalAbilities)
{
    public IReadOnlyDictionary<string, int>? EffectivePowerPools { get; init; }
    public IReadOnlyList<labyItems.Models.Rules.DynamicPowerOption> AdditionalCastableSpells { get; init; } = [];
}

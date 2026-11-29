namespace labyItems.Models.Characters;

public sealed record ResolvedMultiClassAcquisitions(
    IReadOnlyList<AbilityDraft> Abilities,
    IReadOnlyList<ResolvedAbilityUsage> UsagePolicies,
    IReadOnlySet<AbilityDraft> ReplacedAbilities);

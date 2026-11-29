using labyItems.Services.Specialisations;

namespace labyItems.Models.Characters;

public sealed record TalentPurchaseOffer(
    string Id,
    string Source,
    string Label,
    AbilityGrant? Grant,
    AcquisitionPurchaseTerms Terms)
{
    public string? RequiredEntitlementId { get; init; }
    public AbilityUsagePolicy? UsageOverride { get; init; }
    public string? UsageWording { get; init; }
    public IReadOnlyList<ChoiceOption> TalentOptions { get; init; } = [];
}

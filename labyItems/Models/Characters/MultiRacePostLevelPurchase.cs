namespace labyItems.Models.Characters;

public sealed record MultiRacePostLevelPurchase
{
    public string Id { get; init; } = string.Empty;
    public string AbilityRef { get; init; } = string.Empty;
    public string? RequiresPurchaseId { get; init; }
    public AbilityUsagePolicy? UsageOverride { get; init; }
    public string? UsageWording { get; init; }
    public AcquisitionPurchaseTerms Terms { get; init; } = new();
}

namespace labyItems.Models.Characters;

public sealed record AcquisitionPurchaseTerms
{
    public int Cost { get; init; }
    public string MaxAvailable { get; init; } = "";
    public int AvailableFromLevel { get; init; } = 6;
    public int MinimumTable { get; init; } = 1;
    public string? ConvertToAbilityRef { get; init; }

    public bool AllowsPurchase(int sourceLevel, int existingCount)
        => sourceLevel >= AvailableFromLevel && Cost > 0 && existingCount >= 0
            && (MaxAvailable == "*" || (int.TryParse(MaxAvailable, out var max) && existingCount < max));
}

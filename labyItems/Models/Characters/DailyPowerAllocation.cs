namespace labyItems.Models.Characters;

public sealed class DailyPowerAllocation
{
    public bool ChooseInnates { get; init; }
    public Dictionary<string, int> Uses { get; init; } = new(StringComparer.OrdinalIgnoreCase);
}

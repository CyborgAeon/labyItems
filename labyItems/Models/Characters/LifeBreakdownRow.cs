namespace labyItems.Models.Characters;

public sealed class LifeBreakdownRow
{
    public string Source { get; init; } = string.Empty;
    public string Name { get; init; } = string.Empty;
    public string DisplaySource => string.IsNullOrEmpty(Name) ? Source : $"{Source}\n{Name}";
    public string Amount { get; init; } = string.Empty;
    public string RunningTotal { get; init; } = string.Empty;
    public bool IsSuppressed { get; init; }
    public double Opacity => IsSuppressed ? 0.45 : 1;
}

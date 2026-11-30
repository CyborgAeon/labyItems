namespace labyItems.Models.ViewModels;

public sealed record CombatQuickFactsVm(string ValueLabel, string ValueText, string TypeText, string ArmourText, bool IsWide)
{
    public static CombatQuickFactsVm Empty { get; } = new(string.Empty, string.Empty, string.Empty, string.Empty, false);
    public bool HasValue => ValueText.Length > 0;
    public bool HasType => TypeText.Length > 0;
    public bool HasArmour => ArmourText.Length > 0;
    public bool ShowTwoCells => HasValue && !IsWide && HasType && !HasArmour;
    public bool ShowThreeCells => HasValue && !IsWide && HasType && HasArmour;
    public bool ShowWideOnly => HasValue && (IsWide || !HasType) && !HasArmour;
    public bool ShowWideWithArmour => HasValue && (IsWide || !HasType) && HasArmour;
}

using labyItems.Models.Characters;
using Microsoft.Maui.Graphics;

namespace labyItems.Pages.Characters.ViewModels;

public sealed class ChoiceSetAbilityRowVm
{
    public ChoiceSetAbilityRowVm(string displayName, string lookupKey,
        AbilityDefinition? effectiveAbility = null, string? grantInstanceId = null,
        int? acquiredLevel = null, int? achievedLevel = null)
    {
        DisplayName = displayName;
        LookupKey = lookupKey;
        EffectiveAbility = effectiveAbility;
        GrantInstanceId = grantInstanceId;
        AcquiredLevel = acquiredLevel;
        AchievedLevel = achievedLevel;
    }

    public string DisplayName { get; }
    public string LookupKey { get; }
    public AbilityDefinition? EffectiveAbility { get; }
    public string? GrantInstanceId { get; }
    public int? AcquiredLevel { get; }
    public int? AchievedLevel { get; }
    public Color RowBackgroundColor { get; set; } = Color.FromArgb("#00000000");
    public bool IsValid => !string.IsNullOrWhiteSpace(DisplayName) || !string.IsNullOrWhiteSpace(LookupKey);
}

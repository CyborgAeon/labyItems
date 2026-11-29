using labyItems.Models.Characters;

namespace labyItems.Services;

internal static class GolemConstructEligibility
{
    public const string ChoiceSet = "choice.multi-race.golem.construct-type";

    public static bool AllowsChoice(CharacterDraft draft, string option)
    {
        var colours = draft.Path is { IsActive: true, Colour: { } pathColour }
            ? [pathColour.ToString()]
            : AbilityAvailabilityService.ResolveManaColours(draft);
        return option.ToUpperInvariant() switch
        {
            "STONE" => !colours.Contains("Blue", StringComparer.OrdinalIgnoreCase),
            "ICE" => !colours.Contains("Red", StringComparer.OrdinalIgnoreCase),
            _ => true
        };
    }

    public static bool HasPowerPrerequisite(CharacterDraft draft, string option)
    {
        if (!AllowsChoice(draft, option))
            return false;

        return option.ToUpperInvariant() switch
        {
            "IRON" => ArmourBonusResolver.ResolveMaxPerSourceTotals(draft.Abilities).Mac >= 1
                || Owns(draft, "MAC 1", "4|mac-1"),
            "STONE" => Owns(draft, "Stability", "ability.stability", "3|stability"),
            "ICE" => Owns(draft, "Immunity to Cold", "ability.immunity-to-cold"),
            "BRONZE" => Owns(draft, "Stockiness", "1|stockiness"),
            _ => false
        };
    }

    private static bool Owns(CharacterDraft draft, params string[] keys)
        => (draft.AdvancementAbilities ?? []).Any(token => Matches(token, keys))
            || (draft.Abilities ?? []).Any(ability =>
                ability != null && !ability.IsActivatedGrant
                && (Matches(ability.AbilityKey, keys) || Matches(ability.Name, keys)));

    private static bool Matches(string? token, string[] keys)
        => !string.IsNullOrWhiteSpace(token) && keys.Contains(token.Trim(), StringComparer.OrdinalIgnoreCase);
}

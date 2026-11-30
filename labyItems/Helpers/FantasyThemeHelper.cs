using labyItems.Models;
using Microsoft.Maui.Graphics;

namespace labyItems.Helpers;

/// <summary>
/// Maps game data (class brackets, races, people types, item types) onto the fantasy theme's
/// seal artwork and heraldic colours. Artwork file names live in <see cref="IconAssets"/>.
/// </summary>
public static class FantasyThemeHelper
{
    private static readonly IReadOnlyDictionary<string, string> BracketKeysByLabel = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Warrior"] = "warrior",
        ["Wizard"] = "wizard",
        ["Priest"] = "priest",
        ["Druid"] = "druid",
        ["Scout"] = "scout",
        ["Neuro"] = "neuro"
    };

    private static readonly IReadOnlyDictionary<string, string> BracketKeysByGlyph = new Dictionary<string, string>
    {
        ["\U0001F6E1"] = "warrior",
        ["\U0001F9D9"] = "wizard",
        ["\U0001FA84"] = "wizard",
        ["\U0001F64F"] = "priest",
        ["✨"] = "priest",
        ["\U0001F33F"] = "druid",
        ["⚔"] = "scout",
        ["\U0001F9E0"] = "neuro"
    };

    private static readonly IReadOnlyDictionary<string, Color> BracketColours = new Dictionary<string, Color>
    {
        ["warrior"] = Color.FromArgb("#8C1C13"),
        ["wizard"] = Color.FromArgb("#23407A"),
        ["priest"] = Color.FromArgb("#9A6B06"),
        ["druid"] = Color.FromArgb("#2F5D34"),
        ["scout"] = Color.FromArgb("#6E4519"),
        ["neuro"] = Color.FromArgb("#5B2A86")
    };

    private static readonly IReadOnlyDictionary<string, string> RaceKeys = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
    {
        ["Human"] = "human",
        ["Halfling"] = "halfling",
        ["Dwarf"] = "dwarf",
        ["Ancient Folk"] = "ancientfolk",
        ["Silver Folk"] = "silverfolk",
        ["Elysian"] = "elysian",
        ["Alfar"] = "alfar",
        ["Ratfolk"] = "ratfolk",
        ["Faerie"] = "faerie",
        ["Ogres"] = "ogre",
        ["Ogre"] = "ogre",
        ["Troll"] = "troll",
        ["Goblin"] = "goblin",
        ["Orc"] = "orc",
        ["Farfolk"] = "farfolk",
        ["Elf"] = "elf",
        ["Half Elf"] = "halfelf",
        ["Athfanal"] = "athfanal",
        ["Half Athfanal"] = "halfathfanal",
        ["Calabrim"] = "calabrim",
        ["Samila"] = "samila",
        ["Crol"] = "crol",
        ["Blauz"] = "blauz",
        ["Ggrutuck"] = "ggrutuck",
        ["Duidoin"] = "duidoin",
        ["Draconian"] = "draconian",
        ["Wyrm-Kin"] = "wyrmkin",
        ["Nightsoil"] = "nightsoil",
        ["Shriel"] = "shriel",
        ["Grinner"] = "grinner"
    };

    private static readonly IReadOnlyDictionary<string, Color> PeopleTypeColours = new Dictionary<string, Color>(StringComparer.OrdinalIgnoreCase)
    {
        ["Standard"] = Color.FromArgb("#530000"),
        ["Tribal"] = Color.FromArgb("#5E3A1A"),
        ["Ishmaic"] = Color.FromArgb("#8A5A13"),
        ["Magic Kin"] = Color.FromArgb("#2C4F6B"),
        ["Baronial"] = Color.FromArgb("#4A0D1F"),
        ["Demon"] = Color.FromArgb("#4A0D1F")
    };

    public static readonly Color DefaultHeraldicColour = Color.FromArgb("#530000");

    /// <summary>Resolves a bracket token ("🛡️ Warrior", "Warrior" or a bare glyph) to a seal key.</summary>
    public static string? GetBracketKey(string? bracketOrGlyph)
    {
        var text = (bracketOrGlyph ?? string.Empty).Trim();
        if (text.Length == 0)
            return null;

        var (glyph, label) = ClassBracketIconHelper.ParseBracketParts(text);
        if (!string.IsNullOrWhiteSpace(label) && BracketKeysByLabel.TryGetValue(label.Trim(), out var byLabel))
            return byLabel;

        var candidate = string.IsNullOrWhiteSpace(glyph) ? text : glyph;
        return BracketKeysByGlyph.TryGetValue(candidate.Replace("️", string.Empty), out var byGlyph) ? byGlyph : null;
    }

    public static string? GetBracketSeal(string? bracketOrGlyph)
        => GetBracketKey(bracketOrGlyph) is { } key ? IconAssets.BracketSeal(key) : null;

    public static string? GetBracketSplitSeal(string? left, string? right)
    {
        var leftKey = GetBracketKey(left);
        var rightKey = GetBracketKey(right);
        if (leftKey == null || rightKey == null)
            return null;

        return leftKey == rightKey ? IconAssets.BracketSeal(leftKey) : IconAssets.BracketSplitSeal(leftKey, rightKey);
    }

    public static Color GetBracketColour(string? bracketOrGlyph)
        => GetBracketKey(bracketOrGlyph) is { } key && BracketColours.TryGetValue(key, out var colour) ? colour : DefaultHeraldicColour;

    public static string? GetRaceSeal(string? raceName)
        => RaceKeys.TryGetValue((raceName ?? string.Empty).Trim(), out var key) ? IconAssets.RaceSeal(key) : null;

    public static Color GetPeopleTypeColour(string? peopleType)
        => PeopleTypeColours.TryGetValue((peopleType ?? string.Empty).Trim(), out var colour) ? colour : DefaultHeraldicColour;

    public static string? GetItemTypeSeal(ItemTypeEnum itemType) => itemType switch
    {
        ItemTypeEnum.EarthPower => IconAssets.ItemTypeSeal("earth"),
        ItemTypeEnum.Magic => IconAssets.ItemTypeSeal("magic"),
        ItemTypeEnum.Physical => IconAssets.ItemTypeSeal("physical"),
        ItemTypeEnum.Spirit => IconAssets.ItemTypeSeal("spirit"),
        ItemTypeEnum.Neuronic => IconAssets.ItemTypeSeal("neuronic"),
        _ => null
    };
}

using System.Text.Json.Serialization;
using labyItems.Models.Enums;

namespace labyItems.Models.Characters;

public sealed record CharacterPathSelection(
    string FromBracket,
    string ToBracket,
    int Level,
    MagicColours? Colour,
    MoralAxis? Alignment)
{
    public string? FromClass { get; init; }
    public string? ToClass { get; init; }

    [JsonIgnore]
    public bool IsActive => Level > 0 && (Normalize(FromBracket), Normalize(ToBracket)) is
        ("wizard", "priest") or ("priest", "wizard");

    private static string Normalize(string? bracket)
        => bracket == null ? string.Empty : new string(bracket.Where(char.IsLetter).Select(char.ToLowerInvariant).ToArray());
}

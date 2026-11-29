namespace labyItems.Models.Rules;

public sealed record DynamicPowerOption(
    string Id,
    string Name,
    int Level,
    RuleCatalogueKind Kind,
    string? Effect,
    string? Source,
    string Colour,
    string Alignment,
    string Sphere,
    bool IsAdvanced,
    IReadOnlyList<string> Fields)
{
    public string DisplayName
    {
        get
        {
            var variant = Kind switch
            {
                RuleCatalogueKind.Spell => Colour,
                RuleCatalogueKind.Miracle => string.Join(", ", new[] { Alignment, Sphere }.Where(value => value.Length > 0)),
                RuleCatalogueKind.Evocation => string.Join(", ", Fields),
                _ => string.Empty
            };
            return variant.Length == 0 ? Name : $"{Name} ({variant})";
        }
    }
}

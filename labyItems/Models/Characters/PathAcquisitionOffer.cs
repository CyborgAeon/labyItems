using labyItems.Models.Enums;

namespace labyItems.Models.Characters;

public sealed record PathAcquisitionOffer(
    string FromClass,
    string FromBracket,
    string ToClass,
    string ToBracket,
    IReadOnlyList<MagicColours> Colours,
    IReadOnlyList<int> ClassCostsByLevel)
{
    public int GetCost(int level) => PathAcquisitionCost + ClassCostsByLevel.Take(level).Sum();
    public const int PathAcquisitionCost = 25;
}

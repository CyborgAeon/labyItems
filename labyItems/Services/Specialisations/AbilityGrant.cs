using System.Collections.ObjectModel;
using labyItems.Models.Characters;
using labyItems.Models.Rules;

namespace labyItems.Services.Specialisations;

public sealed class AbilityGrant
{
    public string Id { get; init; } = string.Empty;
    public DynamicPowerSelection? DynamicSelection { get; init; }
    public AcquisitionPurchaseTerms? AdditionalPurchase { get; init; }
    public int? Level { get; init; }
    public int? Table { get; init; }
    public AbilityDefinition Ability { get; init; } = new();
    public IReadOnlyList<string> StrategyIds { get; init; } = Array.Empty<string>();
    public IReadOnlyDictionary<string, string> Metadata { get; init; } = new ReadOnlyDictionary<string, string>(new Dictionary<string, string>());
}

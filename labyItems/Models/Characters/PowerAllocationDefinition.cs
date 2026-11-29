using labyItems.Models.Rules;

namespace labyItems.Models.Characters;

public sealed class PowerAllocationDefinition
{
    public RuleCatalogueKind Catalogue { get; init; }
    public IReadOnlyList<int> PoolByLevel { get; init; } = [];
    public IReadOnlyList<int> InnateBudgetByLevel { get; init; } = [];
    public IReadOnlyList<RuleClause> InnateRestrictions { get; init; } = [];
    public string? InnateScope { get; init; }
    public string? PoolUseRestriction { get; init; }
    public bool PoolDoesNotStackWithMultiClass { get; init; }
    public bool PoolDoesNotStackWithMultiRace { get; init; }
}

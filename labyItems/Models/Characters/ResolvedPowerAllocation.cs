namespace labyItems.Models.Characters;

public sealed record ResolvedPowerAllocation(
    PowerAllocationDefinition Definition,
    int PoolAmount,
    int InnateBudget,
    int RemainingBudget,
    IReadOnlyDictionary<string, int> InnateUses);

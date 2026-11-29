using labyItems.Models.Characters;
using labyItems.Models.Rules;

namespace labyItems.Services;

public static class PowerAllocationResolver
{
    public static ResolvedPowerAllocation? Resolve(
        PowerAllocationDefinition definition,
        int sourceLevel,
        bool chooseInnates,
        IReadOnlyDictionary<string, int> selectedUses,
        IReadOnlyList<DynamicPowerOption> castablePowers,
        CharacterDraft character,
        Func<string, DynamicPowerOption, bool>? isInScope = null)
    {
        if (sourceLevel <= 0 || sourceLevel > definition.InnateBudgetByLevel.Count)
            return null;

        if (!chooseInnates)
        {
            if (selectedUses.Count != 0 || sourceLevel > definition.PoolByLevel.Count)
                return null;

            return new(definition, definition.PoolByLevel[sourceLevel - 1], 0, 0,
                new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase));
        }

        var budget = definition.InnateBudgetByLevel[sourceLevel - 1];
        var selection = new DynamicPowerSelection(
            $"Allocation:{budget}", definition.Catalogue, budget, false, definition.InnateRestrictions);
        var resolved = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        var remaining = budget;
        foreach (var (id, uses) in selectedUses)
        {
            var power = castablePowers.FirstOrDefault(power => power.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (power == null || power.Level <= 0 || uses <= 0 || uses > remaining / power.Level
                || !DynamicPowerChoiceResolver.IsEligible(selection, power, character)
                || definition.InnateScope is { } scope
                && !(isInScope ?? MiracleAllocationScope.Includes).Invoke(scope, power)
                || !resolved.TryAdd(power.Id, uses))
                return null;

            remaining -= uses * power.Level;
        }

        return new(definition, 0, budget, remaining, resolved);
    }
}

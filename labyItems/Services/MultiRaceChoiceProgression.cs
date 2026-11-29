using System.Globalization;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class MultiRaceChoiceProgression
{
    internal static IReadOnlyList<MultiRaceLevelAbility> ResolveActiveGrants(
        MultiRaceDefinition definition,
        int level,
        IReadOnlyDictionary<string, string> savedSelections,
        IReadOnlyDictionary<string, SpecialisationChoiceSet> templates)
    {
        var grants = new List<MultiRaceLevelAbility>();
        ResolveCore(definition, level, savedSelections, templates, (grant, _) => grants.Add(grant));
        return grants;
    }

    public static IReadOnlyList<(string ChoiceSetRef, int Level)> Resolve(
        MultiRaceDefinition definition,
        int level,
        IReadOnlyDictionary<string, string> savedSelections,
        IReadOnlyDictionary<string, SpecialisationChoiceSet> templates)
        => ResolveCore(definition, level, savedSelections, templates, null);

    internal static IReadOnlyList<(string ChoiceSetRef, int Level)> Resolve(
        MultiRaceDefinition definition,
        int level,
        IReadOnlyDictionary<string, string> savedSelections,
        IReadOnlyDictionary<string, SpecialisationChoiceSet> templates,
        Action<MultiRaceLevelAbility, int> activeGrant)
        => ResolveCore(definition, level, savedSelections, templates, activeGrant);

    private static IReadOnlyList<(string ChoiceSetRef, int Level)> ResolveCore(
        MultiRaceDefinition definition,
        int level,
        IReadOnlyDictionary<string, string> savedSelections,
        IReadOnlyDictionary<string, SpecialisationChoiceSet> templates,
        Action<MultiRaceLevelAbility, int>? activeGrant)
    {
        var unlocked = new List<(string, int)>();
        var activeSelections = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var acquired = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var cap = definition.MaxLevel > 0 ? definition.MaxLevel : 6;
        for (var current = 1; current <= Math.Min(cap, level); current++)
        {
            if (!definition.Levels.TryGetValue(current.ToString(CultureInfo.InvariantCulture), out var entries))
                continue;

            foreach (var entry in entries)
            {
                if (entry.RequiredChoiceSetRef is { } required
                    && (!activeSelections.TryGetValue(required, out var prior)
                        || !string.Equals(prior, entry.RequiredOptionKey, StringComparison.OrdinalIgnoreCase)))
                    continue;
                if (entry.PreReqs is { Count: > 0 } && !entry.PreReqs.All(acquired.Contains))
                    continue;

                activeGrant?.Invoke(entry, current);
                if (!string.IsNullOrWhiteSpace(entry.AbilityRef))
                    acquired.Add(entry.AbilityRef);
                foreach (var reference in entry.ChoiceSetRefs ?? [])
                {
                    if (string.IsNullOrWhiteSpace(reference) || !seen.Add(reference))
                        continue;
                    unlocked.Add((reference, current));
                    if (!savedSelections.TryGetValue(reference, out var selected)
                        || !templates.TryGetValue(reference, out var choice))
                        continue;

                    var option = choice.Options.FirstOrDefault(item =>
                        string.Equals(item.Key, selected, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(item.Label, selected, StringComparison.OrdinalIgnoreCase));
                    if (option == null)
                        continue;

                    activeSelections[reference] = option.Key;
                    foreach (var grant in option.Grants)
                    {
                        if (grant.Ability.Key is { Length: > 0 } key)
                            acquired.Add(key);
                    }
                }
            }
        }
        return unlocked;
    }
}

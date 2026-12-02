using labyItems.Models.Characters;
using labyItems.Models.Rules;

namespace labyItems.Services;

public static class CharacterPowerAllocationService
{
    public const string AllocationSource = "DailyPowerAllocation";

    public static Task<IReadOnlyList<PowerAllocationOffer>> GetOffersAsync(CharacterDraft character)
        => GetOffersAsync(character, savedOnly: false);

    private static async Task<IReadOnlyList<PowerAllocationOffer>> GetOffersAsync(CharacterDraft character, bool savedOnly)
    {
        if (character.MultiClassLevels is not { Count: > 0 })
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogue = await MultiClassService.GetCatalogAsync().ConfigureAwait(false);
        session.RequireVersion(version);

        var offers = new List<PowerAllocationOffer>();
        var candidates = new Dictionary<RuleCatalogueKind, IReadOnlyList<DynamicPowerOption>>();
        foreach (var (source, level) in character.MultiClassLevels)
        {
            if (level <= 0 || !catalogue.MultiClasses.TryGetValue(source, out var multiclass)
                || multiclass.PowerAllocation is not { } definition
                || definition.InnateScope is { } scope && !MiracleAllocationScope.Supports(scope))
                continue;

            var saved = character.DailyPowerAllocations?.GetValueOrDefault(source);
            if (savedOnly && saved == null)
                continue;

            var effectiveLevel = Math.Min(level, definition.InnateBudgetByLevel.Count);
            if (effectiveLevel <= 0)
                continue;

            IReadOnlyList<DynamicPowerOption> castable = [];
            if (!savedOnly || saved is { ChooseInnates: true, Uses.Count: > 0 })
            {
                if (!candidates.TryGetValue(definition.Catalogue, out var stored))
                {
                    var known = BuildKnownPowerKeys(character, definition.Catalogue);
                    var includeElementalStudent = definition.Catalogue == RuleCatalogueKind.Spell
                        && character.ElementalStudentSpellSelections is { Count: > 0 }
                        && ElementalStudentSpellResolver.GetUnlockedSlots(character).Count > 0;
                    var package = known.Count == 0 && !includeElementalStudent
                        ? [] : await ReferenceCatalogueDataSynchronizer
                            .GetPackagedPowersAsync(definition.Catalogue).ConfigureAwait(false);
                    session.RequireVersion(version);
                    var learned = includeElementalStudent
                        ? ElementalStudentSpellResolver.Resolve(character, package).Values.Select(power => power.Id)
                            .ToHashSet(StringComparer.OrdinalIgnoreCase)
                        : null;
                    stored = package.Where(power => (known.Contains(PowerKey(power)) || learned?.Contains(power.Id) == true)
                        && IsAllowedByPath(character, power)).ToArray();
                    candidates.Add(definition.Catalogue, stored);
                }
                castable = stored;
            }

            var budget = definition.InnateBudgetByLevel[effectiveLevel - 1];
            var restriction = new DynamicPowerSelection("Allocation", definition.Catalogue, budget, false,
                definition.InnateRestrictions);
            var legal = castable.Where(power => power.Level > 0
                && DynamicPowerChoiceResolver.IsEligible(restriction, power, character)
                && (definition.InnateScope == null || MiracleAllocationScope.Includes(definition.InnateScope, power))).ToArray();
            offers.Add(new(source, effectiveLevel, definition, legal));
        }

        return offers;
    }

    public static async Task<IReadOnlyList<(PowerAllocationOffer Offer, ResolvedPowerAllocation Allocation)>> ResolveSavedAsync(
        CharacterDraft character)
    {
        if (character.DailyPowerAllocations is not { Count: > 0 } saved)
            return [];

        var offers = await GetOffersAsync(character, savedOnly: true).ConfigureAwait(false);
        var results = new List<(PowerAllocationOffer, ResolvedPowerAllocation)>();
        foreach (var offer in offers)
        {
            if (!saved.TryGetValue(offer.Source, out var selection))
                continue;

            var allocation = PowerAllocationResolver.Resolve(offer.Definition, offer.Level, selection.ChooseInnates,
                selection.Uses, offer.CastablePowers, character);
            if (allocation != null)
                results.Add((offer, allocation));
        }

        return results;
    }

    public static IReadOnlyDictionary<string, int> MergeUnrestrictedPools(
        IReadOnlyDictionary<string, int>? basePools,
        IEnumerable<ResolvedPowerAllocation> allocations)
    {
        var pools = basePools == null
            ? new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase)
            : new Dictionary<string, int>(basePools, StringComparer.OrdinalIgnoreCase);
        var applied = allocations.Where(item => item.PoolAmount > 0 && item.Definition.PoolUseRestriction == null)
            .GroupBy(item => item.Definition.Catalogue);
        foreach (var group in applied)
        {
            var aliases = group.Key switch
            {
                RuleCatalogueKind.Spell => new[] { "Magic", "Mana" },
                RuleCatalogueKind.Miracle => ["Spirit", "Spirits"],
                RuleCatalogueKind.Evocation => ["Earthpower", "Earth Power", "EP"],
                _ => []
            };
            if (aliases.Length == 0)
                continue;

            var key = aliases.FirstOrDefault(pools.ContainsKey) ?? aliases[0];
            // These authored unrestricted pool alternatives are non-cumulative with other multiclass pools.
            pools[key] = pools.GetValueOrDefault(key) + group.Max(item => item.PoolAmount);
        }

        return pools;
    }

    public static IEnumerable<AbilityDraft> ToAbilities((PowerAllocationOffer Offer, ResolvedPowerAllocation Allocation) entry)
    {
        var (offer, allocation) = entry;
        foreach (var power in offer.CastablePowers)
        {
            if (!allocation.InnateUses.TryGetValue(power.Id, out var uses))
                continue;

            yield return new AbilityDraft
            {
                Source = AllocationSource,
                GrantInstanceId = $"{AllocationSource}:{offer.Source}:{power.Id}",
                AbilityKey = power.Id,
                Name = power.Name,
                BattleboardNameOverride = power.Name.Replace(" (", " [", StringComparison.Ordinal).Replace(')', ']'),
                Effect = power.Effect,
                AbilityType = AbilityType.Innate,
                Count = uses
            };
        }

        if (allocation.PoolAmount > 0 && allocation.Definition.PoolUseRestriction is { } restriction)
        {
            var units = allocation.Definition.Catalogue == RuleCatalogueKind.Miracle ? "spirits" : "mana";
            var nonStacking = allocation.Definition.PoolDoesNotStackWithMultiRace
                ? $" Does not stack with {units} from other multiclasses or multiraces."
                : allocation.Definition.PoolDoesNotStackWithMultiClass
                    ? $" Does not stack with {units} from other multiclasses."
                    : string.Empty;
            yield return new AbilityDraft
            {
                Source = AllocationSource,
                GrantInstanceId = $"{AllocationSource}:{offer.Source}:pool",
                Name = $"{offer.Source} daily power",
                Effect = $"+{allocation.PoolAmount} {units}. {restriction} only.{nonStacking}",
                AbilityType = AbilityType.Static
            };
        }
    }

    private static HashSet<(string Name, int Level, bool Advanced, string Detail1, string Detail2)> BuildKnownPowerKeys(
        CharacterDraft character, RuleCatalogueKind catalogue)
        => catalogue switch
        {
            RuleCatalogueKind.Spell => (character.SpellLists ?? []).SelectMany(list => list.Entries)
                .Select(entry => (Key(entry.Name), entry.Level, entry.IsAdvanced, Key(entry.Colour), "")).ToHashSet(),
            RuleCatalogueKind.Miracle => (character.MiracleLists ?? []).Where(list => !list.IsScriptures)
                .SelectMany(list => list.Entries).Select(entry =>
                    (Key(entry.Name), entry.Power, entry.IsAdvanced, Key(entry.Alignment), Key(entry.Sphere))).ToHashSet(),
            RuleCatalogueKind.Evocation => (character.EvocationLists ?? []).SelectMany(list => list.Entries)
                .Concat(character.GetLearnedEvocations())
                .Select(entry => (Key(entry.Name), entry.Power, entry.IsAdvanced, "", "")).ToHashSet(),
            _ => []
        };

    private static (string, int, bool, string, string) PowerKey(DynamicPowerOption power)
        => (Key(power.Name), power.Level, power.IsAdvanced,
            power.Kind == RuleCatalogueKind.Miracle ? Key(power.Alignment) : Key(power.Colour), Key(power.Sphere));

    private static bool IsAllowedByPath(CharacterDraft character, DynamicPowerOption power)
        => power.Kind switch
        {
            RuleCatalogueKind.Spell => PathPowerRules.AllowsOwnSpell(character.Path, power.Colour),
            RuleCatalogueKind.Miracle => PathPowerRules.TryResolveOwnMiracle(character.Path, power.Name, power.Alignment, out _),
            _ => true
        };

    private static string Key(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant();
}

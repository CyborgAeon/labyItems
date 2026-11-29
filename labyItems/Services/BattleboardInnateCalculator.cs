using System.Text.Json;
using System.Text.RegularExpressions;
using labyItems.Helpers;
using labyItems.Models;
using labyItems.Models.Abilities;
using labyItems.Models.Characters;
using labyItems.Services.Specialisations;

namespace labyItems.Services;

public static class BattleboardInnateCalculator
{
    private static readonly Regex LegacyMpInnateRegex = new(
        @"^(?<kind>Spell|Miracle|Evocation)\s*:\s*(?<name>.+?)\s*x(?<count>\d+)\b",
        RegexOptionsCompat.ForRuntime(RegexOptions.IgnoreCase | RegexOptions.Compiled));

    private static readonly Regex UsesPerDayRegex = new(
        @"(?<count>\d+)\s*/\s*day\b",
        RegexOptionsCompat.ForRuntime(RegexOptions.IgnoreCase | RegexOptions.Compiled));

    private static readonly Regex UsesXRegex = new(
        @"\bx(?<count>\d+)\b",
        RegexOptionsCompat.ForRuntime(RegexOptions.IgnoreCase | RegexOptions.Compiled));

    public static IReadOnlyList<Item> ResolveAssignedItems(CharacterDraft? draft)
    {
        var character = draft ?? new CharacterDraft();
        try
        {
            return LiteDbService.GetItemsAssignedToCharacter(
                    character.CharacterRecordId,
                    character.Name,
                    character.PlayerName)
                .ToList();
        }
        catch
        {
            return Array.Empty<Item>();
        }
    }

    public static List<InnateAbilityDraft> Calculate(
        CharacterDraft? draft,
        IEnumerable<Item>? assignedItems = null)
    {
        var character = draft ?? new CharacterDraft();
        return CalculateCore(character.Innates ?? [], assignedItems ?? ResolveAssignedItems(character));
    }

    public static async Task<List<InnateAbilityDraft>> CalculateAsync(CharacterDraft draft, IEnumerable<Item> assignedItems)
        => (await ResolveAcquisitionsAsync(draft, assignedItems).ConfigureAwait(false)).Innates.ToList();

    public static async Task<ResolvedBattleboardAcquisitions> ResolveAcquisitionsAsync(
        CharacterDraft draft, IEnumerable<Item> assignedItems)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var multiClassTask = MultiClassAcquisitionResolver.ResolveAsync(draft);
        var multiRaceTask = MultiRaceInnateResolver.ResolveAsync(draft);
        var fullElfTask = MultiRaceInnateResolver.ResolveFullElfAbilitiesAsync(draft);
        var talentTask = MultiRaceTalentResolver.ResolveAbilitiesAsync(draft);
        var specialisationTask = ResolveSelectedSpecialisationAbilitiesAsync(draft);
        var raceIntervalTask = MultiRaceTalentResolver.ResolveIntervalPoliciesAsync(draft);
        var purchasedInnateTask = ResolvePurchasedInnatesAsync(draft);
        var allocationTask = CharacterPowerAllocationService.ResolveSavedAsync(draft);
        var elementalChoicesTask = ElementalStudentSpellResolver.ResolveAsync(draft);
        await Task.WhenAll(multiClassTask, multiRaceTask, fullElfTask, talentTask, specialisationTask,
            raceIntervalTask, purchasedInnateTask, allocationTask, elementalChoicesTask).ConfigureAwait(false);
        session.RequireVersion(version);

        var isFullElf = MultiRaceInnateResolver.IsCompletedFullElf(draft);
        var savedAbilities = draft.Abilities ?? [];
        var replaced = savedAbilities.Where(ability => ability != null && (
            IsProjectedAbility(ability) || multiClassTask.Result.ReplacedAbilities.Contains(ability)
            || isFullElf && string.Equals(ability.AbilityKey, "ability.half-spirit", StringComparison.OrdinalIgnoreCase))).ToArray();
        var keptAbilities = savedAbilities.Except(replaced).Where(ability => ability != null).ToArray();
        var savedInnates = RemoveProjectedInnates(draft.Innates ?? [], replaced).ToArray();
        var knownKeys = keptAbilities.Select(AbilityIdentity).Where(key => key.Length > 0).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var supplemental = specialisationTask.Result.Where(ability =>
            ability.AbilityType is AbilityType.AtWill or AbilityType.Innate && !knownKeys.Contains(AbilityIdentity(ability))
            && (ability.AbilityType != AbilityType.Innate || !savedInnates.Any(saved => saved.Name.Equals(
                ability.BattleboardNameOverride ?? ability.Name, StringComparison.OrdinalIgnoreCase))))
            .ToArray();
        var allocations = allocationTask.Result;
        var allocatedAbilities = allocations.SelectMany(CharacterPowerAllocationService.ToAbilities);
        var elementalSpells = elementalChoicesTask.Result.Select(pair => new AbilityDraft
        {
            AbilityKey = pair.Value.Id,
            GrantInstanceId = $"{ElementalStudentSpellResolver.Source}::{pair.Key}",
            Source = $"MultiClass:{ElementalStudentSpellResolver.Source}",
            AbilityType = AbilityType.Static,
            Name = pair.Value.DisplayName,
            Effect = $"Cast as a learned spell. {ElementalStudentSpellResolver.GetSlotLabel(pair.Key)}.",
            BattleboardNameOverride = $"Elemental Student – {pair.Value.DisplayName} ({pair.Value.Level} mana)"
        });
        var extractedAbilities = multiClassTask.Result.Abilities.Concat(talentTask.Result).Concat(supplemental)
            .Concat(fullElfTask.Result).Concat(allocatedAbilities).Concat(elementalSpells).ToArray();
        var characterInnates = savedInnates.Concat(multiRaceTask.Result).Concat(ToInnates(extractedAbilities))
            .Concat(purchasedInnateTask.Result).ToArray();
        var resolvedInnates = CalculateCore(characterInnates, assignedItems);
        IReadOnlyDictionary<string, int>? effectivePools = allocations.Count > 0
            ? CharacterPowerAllocationService.MergeUnrestrictedPools(draft.PowerPools, allocations.Select(item => item.Allocation))
            : null;
        if (isFullElf)
            effectivePools = (effectivePools ?? draft.PowerPools ?? [])
                .Where(pair => !MultiRaceInnateResolver.IsSpiritPowerPool(pair.Key))
                .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);

        return new(keptAbilities.Concat(extractedAbilities).ToArray(), resolvedInnates,
            AbilityUsageResolver.ResolveIntervals(multiClassTask.Result.UsagePolicies.Concat(raceIntervalTask.Result), characterInnates))
        {
            EffectivePowerPools = effectivePools,
            AdditionalCastableSpells = elementalChoicesTask.Result.Values.ToArray()
        };
    }

    private static async Task<IReadOnlyList<InnateAbilityDraft>> ResolvePurchasedInnatesAsync(CharacterDraft draft)
    {
        if (draft.AdvancementAbilities is not { Count: > 0 } selections)
            return [];

        var options = (await EvolutionService.GetPurchasedInnateOptionsAsync().ConfigureAwait(false))
            .Where(option => CharacterProgressionTables.HasReachedTable(draft.Points, option.Table)).ToArray();
        if (options.Length == 0)
            return [];

        var counts = selections.Where(selection => !string.IsNullOrWhiteSpace(selection))
            .ToLookup(selection => selection.Trim(), StringComparer.OrdinalIgnoreCase);
        var selected = options.Select(option => (Option: option, Count: CountPurchases(option)))
            .Where(entry => entry.Count > 0).ToArray();
        if (selected.Length == 0)
            return [];

        var classTask = ClassService.GetAllAsync();
        var raceTask = PeopleService.GetAllAsync();
        var definitionTask = SpecialisationDefinitionRepository.GetIndexAsync();
        await Task.WhenAll(classTask, raceTask, definitionTask).ConfigureAwait(false);
        var availability = new AbilityAvailabilityService();
        var result = new List<InnateAbilityDraft>();
        foreach (var (option, count) in selected)
        {
            if (!availability.IsAvailable(option.AvailabilityRules, draft, classTask.Result, raceTask.Result)
                || !definitionTask.Result.AbilityReferences.TryGetValue(option.PurchasedInnateRef!, out var ability))
                continue;

            var quantity = (long)count * option.GrantInnateCount.GetValueOrDefault();
            result.Add(new() { Name = ability.Name, Rank = (int)Math.Min(int.MaxValue, quantity) });
        }
        return result;

        int CountPurchases(EvolutionService.AbilityResult option)
        {
            // Saved purchases use their table row identity. Accept legacy names only when unambiguous.
            var key = AbilityKey.Build(option);
            var matching = counts[key].Count();
            var legacyName = option.DisplayName;
            if (!key.Equals(legacyName, StringComparison.OrdinalIgnoreCase)
                && options.Count(candidate => candidate.DisplayName.Equals(legacyName, StringComparison.OrdinalIgnoreCase)) == 1)
                matching += counts[legacyName].Count();
            var limit = option.CanBuyMultiple ? option.MaxAvailable ?? int.MaxValue : 1;
            return Math.Min(matching, limit);
        }
    }

    private static string AbilityIdentity(AbilityDraft ability)
        => AbilityDefinitionLookupService.NormalizeKey(ability.AbilityKey ?? ability.Name);

    private static bool IsProjectedAbility(AbilityDraft ability)
        => MultiClassAcquisitionResolver.IsDerivedAbility(ability)
            || ability.GrantInstanceId != null && ability.Source?.StartsWith("MultiRace:", StringComparison.OrdinalIgnoreCase) == true;

    private static IEnumerable<InnateAbilityDraft> RemoveProjectedInnates(
        IEnumerable<InnateAbilityDraft> saved, IEnumerable<AbilityDraft> abilities)
    {
        var projected = ToInnates(abilities)
            .GroupBy(innate => (innate.Name.Trim().ToUpperInvariant(), innate.Rank))
            .ToDictionary(group => group.Key, group => group.Count());

        foreach (var innate in saved)
        {
            if (innate == null)
                continue;

            var key = ((innate.Name ?? string.Empty).Trim().ToUpperInvariant(), innate.Rank);
            if (projected.TryGetValue(key, out var matching) && matching > 0)
                projected[key] = matching - 1;
            else
                yield return innate;
        }
    }

    private static IEnumerable<InnateAbilityDraft> ToInnates(IEnumerable<AbilityDraft> abilities)
    {
        foreach (var ability in abilities)
        {
            if (ability?.AbilityType != AbilityType.Innate)
                continue;

            var name = ability.BattleboardNameOverride ?? ability.Name;
            var rank = AbilityDraftBuilder.ResolveInnateRank(ability);
            if (!string.IsNullOrWhiteSpace(name) && rank > 0)
                yield return new InnateAbilityDraft { Name = name, Rank = rank };
        }
    }

    private static List<InnateAbilityDraft> CalculateCore(IEnumerable<InnateAbilityDraft> innates, IEnumerable<Item> items)
    {
        var totals = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (var innate in innates)
            AddInnate(totals, innate?.Name, innate?.Rank ?? 0);

        foreach (var item in items)
        {
            var payload = ItemEmailService.TryDeserializeItemPayload(item?.PayloadJson);
            foreach (var ability in payload?.Item?.Abilities ?? [])
            {
                foreach (var innate in ExtractItemInnates(ability))
                    AddInnate(totals, innate.Name, innate.Rank);
            }
        }

        return totals.OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => new InnateAbilityDraft { Name = entry.Key, Rank = entry.Value })
            .ToList();
    }

    private static async Task<List<AbilityDraft>> ResolveSelectedSpecialisationAbilitiesAsync(CharacterDraft draft)
    {
        if (draft?.SpecialisationSelections == null || draft.SpecialisationSelections.Count == 0)
            return new List<AbilityDraft>();

        var index = await SpecialisationDefinitionRepository.GetIndexAsync();
        var lookup = await AbilityDefinitionLookupService.GetLookupAsync();
        var resolved = new List<AbilityDraft>();
        var achievedTable = CharacterProgressionTables.GetHighestTableReached(draft.Points);

        foreach (var selection in draft.SpecialisationSelections)
        {
            if (!TryResolveSpecialisationDefinition(index.Definitions, selection.Key, out var definition))
                continue;

            foreach (var grant in definition.PassiveGrants ?? Array.Empty<AbilityGrant>())
                AddGrantedAbilityDraft(resolved, grant, lookup, achievedTable);

            var selectedTokens = ParseSelectionTokens(selection.Value);
            if (selectedTokens.Count == 0)
                continue;

            foreach (var choiceSet in definition.ChoiceSets ?? Array.Empty<SpecialisationChoiceSet>())
            {
                foreach (var option in choiceSet.Options ?? Array.Empty<ChoiceOption>())
                {
                    if (!SelectionMatchesOption(selectedTokens, option))
                        continue;

                    foreach (var grant in option.Grants ?? Array.Empty<AbilityGrant>())
                        AddGrantedAbilityDraft(resolved, grant, lookup, achievedTable);
                }
            }
        }

        return resolved;
    }

    private static bool TryResolveSpecialisationDefinition(
        IReadOnlyDictionary<string, SpecialisationDefinition> definitions,
        string? selectionKey,
        out SpecialisationDefinition definition)
    {
        definition = null!;

        var raw = (selectionKey ?? string.Empty).Trim();
        if (raw.Length == 0 || definitions.Count == 0)
            return false;

        if (definitions.TryGetValue(raw, out var direct) && direct != null)
        {
            definition = direct;
            return true;
        }

        var wanted = AbilityDefinitionLookupService.NormalizeKey(raw);
        foreach (var pair in definitions)
        {
            if (AbilityDefinitionLookupService.NormalizeKey(pair.Key).Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                definition = pair.Value;
                return true;
            }

            if (AbilityDefinitionLookupService.NormalizeKey(pair.Value.Key).Equals(wanted, StringComparison.OrdinalIgnoreCase))
            {
                definition = pair.Value;
                return true;
            }
        }

        return false;
    }

    private static List<string> ParseSelectionTokens(string? raw)
    {
        return (raw ?? string.Empty)
            .Split(new[] { '|', ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(token => token.Trim())
            .Where(token => token.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static bool SelectionMatchesOption(IReadOnlyCollection<string> selectedTokens, ChoiceOption option)
    {
        foreach (var token in selectedTokens)
        {
            if (token.Equals(option.Key, StringComparison.OrdinalIgnoreCase)
                || token.Equals(option.Label, StringComparison.OrdinalIgnoreCase)
                || AbilityDefinitionLookupService.NormalizeKey(token)
                    .Equals(AbilityDefinitionLookupService.NormalizeKey(option.Key), StringComparison.OrdinalIgnoreCase)
                || AbilityDefinitionLookupService.NormalizeKey(token)
                    .Equals(AbilityDefinitionLookupService.NormalizeKey(option.Label), StringComparison.OrdinalIgnoreCase))
            {
                return true;
            }
        }

        return false;
    }

    private static void AddGrantedAbilityDraft(
        ICollection<AbilityDraft> target,
        AbilityGrant? grant,
        IReadOnlyDictionary<string, AbilityDefinition> lookup,
        int achievedTable)
    {
        var definition = ResolveGrantedAbilityDefinition(grant, lookup);
        if (definition == null)
            return;

        foreach (var draft in AbilityDraftBuilder.ParseAbility(
                     definition,
                     levelGained: grant?.Level,
                     achievedLevel: 8,
                     tableGained: grant?.Table,
                     achievedTable: achievedTable))
        {
            if (draft == null)
                continue;

            target.Add(draft);
        }
    }

    private static AbilityDefinition? ResolveGrantedAbilityDefinition(
        AbilityGrant? grant,
        IReadOnlyDictionary<string, AbilityDefinition> lookup)
    {
        var candidate = grant?.Ability;
        if (candidate == null)
            return null;

        if (!string.IsNullOrWhiteSpace(candidate.Name)
            || !string.IsNullOrWhiteSpace(candidate.Type)
            || !string.IsNullOrWhiteSpace(candidate.Effect))
        {
            return candidate;
        }

        return AbilityDefinitionLookupService.Find(
            lookup,
            candidate.AbilityRef ?? candidate.Key ?? candidate.Name);
    }

    private static void AddInnate(Dictionary<string, int> totals, string? rawName, int rank)
    {
        var name = NormalizeInnateName(rawName);
        if (name.Length == 0)
            return;

        var safeRank = Math.Max(0, rank);
        if (safeRank == 0)
            return;

        totals[name] = totals.TryGetValue(name, out var existing) ? existing + safeRank : safeRank;
    }

    private static IEnumerable<InnateAbilityDraft> ExtractItemInnates(CalcResult? ability)
    {
        if (ability == null)
            yield break;

        var type = (ability.AbilityType ?? string.Empty).Trim();
        var isTypedCasting =
            type.Equals("Spell", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Miracle", StringComparison.OrdinalIgnoreCase)
            || type.Equals("Evocation", StringComparison.OrdinalIgnoreCase);

        if (isTypedCasting)
        {
            var foundStructured = false;
            foreach (var innate in ExtractTypedCastingInnates(ability, type))
            {
                foundStructured = true;
                yield return innate;
            }

            if (foundStructured)
                yield break;

            if (TryExtractLegacyMpInnate(ability.Summary, out var parsedName, out var parsedCount)
                || TryExtractLegacyMpInnate(ability.AbilityName, out parsedName, out parsedCount))
            {
                yield return new InnateAbilityDraft { Name = parsedName, Rank = parsedCount };
                yield break;
            }

            var fallbackName = NormalizeInnateName(ability.AbilityName);
            var fallbackCount = ResolveInnateUses(ability);
            if (fallbackName.Length > 0 && fallbackCount > 0)
                yield return new InnateAbilityDraft { Name = fallbackName, Rank = fallbackCount };

            yield break;
        }

        if (TryExtractLegacyMpInnate(ability.Summary, out var legacyName, out var legacyCount)
            || TryExtractLegacyMpInnate(ability.AbilityName, out legacyName, out legacyCount))
        {
            yield return new InnateAbilityDraft { Name = legacyName, Rank = legacyCount };
        }
    }

    private static IEnumerable<InnateAbilityDraft> ExtractTypedCastingInnates(CalcResult ability, string type)
    {
        if (type.Equals("Spell", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var innate in ExtractFromTypedCollection(ability, "spells", "spellName"))
                yield return innate;
            yield break;
        }

        if (type.Equals("Miracle", StringComparison.OrdinalIgnoreCase))
        {
            foreach (var innate in ExtractFromTypedCollection(ability, "miracles", "miracleName"))
                yield return innate;
            yield break;
        }

        foreach (var innate in ExtractFromTypedCollection(ability, "evocations", "evocationName"))
            yield return innate;
    }

    private static IEnumerable<InnateAbilityDraft> ExtractFromTypedCollection(
        CalcResult ability,
        string detailKey,
        string nameKey)
    {
        object? raw = null;
        if (!TryGetDetailValue(ability, detailKey, out raw) || raw == null)
        {
            var alternateKey = detailKey.EndsWith("s", StringComparison.OrdinalIgnoreCase)
                ? detailKey[..^1]
                : $"{detailKey}s";
            if (!TryGetDetailValue(ability, alternateKey, out raw) || raw == null)
                yield break;
        }

        if (raw is JsonElement json)
        {
            if (json.ValueKind == JsonValueKind.Object)
            {
                if (TryExtractInnate(json, nameKey, out var innate))
                    yield return innate;
                yield break;
            }

            if (json.ValueKind == JsonValueKind.String)
            {
                if (TryExtractInnateFromText(json.GetString(), out var innate))
                    yield return innate;
                yield break;
            }

            if (json.ValueKind != JsonValueKind.Array)
                yield break;

            foreach (var entry in json.EnumerateArray())
            {
                if (entry.ValueKind == JsonValueKind.String)
                {
                    if (TryExtractInnateFromText(entry.GetString(), out var fromText))
                        yield return fromText;
                    continue;
                }

                if (TryExtractInnate(entry, nameKey, out var innate))
                    yield return innate;
            }

            yield break;
        }

        if (raw is string text)
        {
            if (TryExtractInnateFromText(text, out var fromText))
                yield return fromText;
            yield break;
        }

        if (raw is not IEnumerable<object> entries)
        {
            if (TryExtractInnate(raw, nameKey, out var singleEntry))
                yield return singleEntry;
            yield break;
        }

        foreach (var entry in entries)
        {
            if (entry is string stringEntry)
            {
                if (TryExtractInnateFromText(stringEntry, out var fromText))
                    yield return fromText;
                continue;
            }

            if (TryExtractInnate(entry, nameKey, out var innate))
                yield return innate;
        }
    }

    private static bool TryExtractInnate(JsonElement entry, string nameKey, out InnateAbilityDraft innate)
    {
        innate = new InnateAbilityDraft();
        if (entry.ValueKind != JsonValueKind.Object)
            return false;

        var name = NormalizeInnateName(ReadJsonString(entry, nameKey) ?? ReadJsonString(entry, "name"));
        if (name.Length == 0)
            return false;

        var uses = ResolveInnateUses(entry);
        if (uses <= 0)
            return false;

        innate = new InnateAbilityDraft { Name = name, Rank = uses };
        return true;
    }

    private static bool TryExtractInnate(object? entry, string nameKey, out InnateAbilityDraft innate)
    {
        innate = new InnateAbilityDraft();
        var name = NormalizeInnateName(ReadObjectString(entry, nameKey) ?? ReadObjectString(entry, "name"));
        if (name.Length == 0)
            return false;

        var uses = ResolveInnateUses(entry);
        if (uses <= 0)
            return false;

        innate = new InnateAbilityDraft { Name = name, Rank = uses };
        return true;
    }

    private static bool TryExtractInnateFromText(string? text, out InnateAbilityDraft innate)
    {
        innate = new InnateAbilityDraft();
        if (!TryExtractLegacyMpInnate(text, out var name, out var count))
            return false;

        if (name.Length == 0 || count <= 0)
            return false;

        innate = new InnateAbilityDraft { Name = name, Rank = count };
        return true;
    }

    private static int ResolveInnateUses(CalcResult ability)
    {
        var detailCount = 0;
        detailCount += ReadDetailInt(ability, "basicPerDay");
        detailCount += ReadDetailInt(ability, "advancedPerDay");

        if (detailCount <= 0)
            detailCount = Math.Max(0, ReadDetailInt(ability, "count"));
        if (detailCount <= 0)
            detailCount = Math.Max(0, ReadDetailInt(ability, "uses"));
        if (detailCount <= 0)
            detailCount = Math.Max(0, ReadDetailInt(ability, "perDay"));
        if (detailCount > 0)
            return detailCount;

        if (TryExtractUsesFromText(ability.Summary, out var summaryCount))
            return summaryCount;
        if (TryExtractUsesFromText(ability.AbilityName, out var nameCount))
            return nameCount;

        return 0;
    }

    private static int ResolveInnateUses(JsonElement entry)
    {
        var uses = ReadJsonInt(entry, "basicPerDay") + ReadJsonInt(entry, "advancedPerDay");
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadJsonInt(entry, "count"));
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadJsonInt(entry, "uses"));
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadJsonInt(entry, "perDay"));
        if (uses > 0)
            return uses;

        var name = ReadJsonString(entry, "spellName")
                   ?? ReadJsonString(entry, "miracleName")
                   ?? ReadJsonString(entry, "evocationName")
                   ?? ReadJsonString(entry, "name");

        return TryExtractUsesFromText(name, out var parsed) ? parsed : 0;
    }

    private static int ResolveInnateUses(object? entry)
    {
        var uses = ReadObjectInt(entry, "basicPerDay") + ReadObjectInt(entry, "advancedPerDay");
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadObjectInt(entry, "count"));
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadObjectInt(entry, "uses"));
        if (uses > 0)
            return uses;

        uses = Math.Max(0, ReadObjectInt(entry, "perDay"));
        if (uses > 0)
            return uses;

        var name = ReadObjectString(entry, "spellName")
                   ?? ReadObjectString(entry, "miracleName")
                   ?? ReadObjectString(entry, "evocationName")
                   ?? ReadObjectString(entry, "name");

        return TryExtractUsesFromText(name, out var parsed) ? parsed : 0;
    }

    private static string NormalizeInnateName(string? rawName)
    {
        var value = (rawName ?? string.Empty).Trim();
        if (value.Length == 0)
            return string.Empty;

        if (TryExtractLegacyMpInnate(value, out var parsedName, out _))
            value = parsedName;

        var parenIndex = value.IndexOf(" (", StringComparison.Ordinal);
        if (parenIndex > 0)
            value = value[..parenIndex].Trim();

        if (value.Equals("Spell", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Miracle", StringComparison.OrdinalIgnoreCase)
            || value.Equals("Evocation", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        if (value.StartsWith("Spell list", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("Miracle list", StringComparison.OrdinalIgnoreCase)
            || value.StartsWith("Evocation list", StringComparison.OrdinalIgnoreCase))
        {
            return string.Empty;
        }

        return value;
    }

    private static bool TryExtractLegacyMpInnate(string? text, out string name, out int count)
    {
        name = string.Empty;
        count = 0;

        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
            return false;

        var match = LegacyMpInnateRegex.Match(value);
        if (!match.Success)
            return false;

        var rawName = (match.Groups["name"].Value ?? string.Empty).Trim();
        if (!int.TryParse(match.Groups["count"].Value, out count))
            count = 0;

        name = NormalizeInnateName(rawName);
        count = Math.Max(0, count);

        return name.Length > 0 && count > 0;
    }

    private static bool TryExtractUsesFromText(string? text, out int count)
    {
        count = 0;
        var value = (text ?? string.Empty).Trim();
        if (value.Length == 0)
            return false;

        var perDay = UsesPerDayRegex.Match(value);
        if (perDay.Success && int.TryParse(perDay.Groups["count"].Value, out var parsedPerDay))
        {
            count = Math.Max(0, parsedPerDay);
            return count > 0;
        }

        var xCount = UsesXRegex.Match(value);
        if (xCount.Success && int.TryParse(xCount.Groups["count"].Value, out var parsedX))
        {
            count = Math.Max(0, parsedX);
            return count > 0;
        }

        return false;
    }

    private static bool TryGetDetailValue(CalcResult ability, string key, out object? value)
    {
        value = null;
        if (ability?.Details == null || ability.Details.Count == 0)
            return false;

        foreach (var pair in ability.Details)
        {
            if (!pair.Key.Equals(key, StringComparison.OrdinalIgnoreCase))
                continue;

            value = pair.Value;
            return true;
        }

        return false;
    }

    private static int ReadDetailInt(CalcResult ability, string key)
    {
        if (!TryGetDetailValue(ability, key, out var raw) || raw == null)
            return 0;

        if (raw is int number)
            return number;
        if (raw is long longNumber && longNumber >= int.MinValue && longNumber <= int.MaxValue)
            return (int)longNumber;
        if (raw is JsonElement json)
            return ReadJsonInt(json, null);

        return int.TryParse(raw.ToString(), out var parsed) ? parsed : 0;
    }

    private static int ReadJsonInt(JsonElement element, string? propertyName)
    {
        if (propertyName != null)
        {
            if (element.ValueKind != JsonValueKind.Object
                || !element.TryGetProperty(propertyName, out var property))
            {
                return 0;
            }

            return ReadJsonInt(property, null);
        }

        if (element.ValueKind == JsonValueKind.Number && element.TryGetInt32(out var number))
            return number;

        if (element.ValueKind == JsonValueKind.String
            && int.TryParse(element.GetString(), out var parsed))
        {
            return parsed;
        }

        return 0;
    }

    private static string? ReadJsonString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(propertyName, out var property)
            || property.ValueKind != JsonValueKind.String)
        {
            return null;
        }

        var value = (property.GetString() ?? string.Empty).Trim();
        return value.Length > 0 ? value : null;
    }

    private static int ReadObjectInt(object? entry, string propertyName)
    {
        var raw = ReadObjectValue(entry, propertyName);
        if (raw == null)
            return 0;

        if (raw is int number)
            return number;
        if (raw is long longNumber && longNumber >= int.MinValue && longNumber <= int.MaxValue)
            return (int)longNumber;
        if (raw is JsonElement json)
            return ReadJsonInt(json, null);

        return int.TryParse(raw.ToString(), out var parsed) ? parsed : 0;
    }

    private static string? ReadObjectString(object? entry, string propertyName)
    {
        var raw = ReadObjectValue(entry, propertyName);
        if (raw == null)
            return null;

        if (raw is JsonElement json && json.ValueKind == JsonValueKind.String)
        {
            var parsed = (json.GetString() ?? string.Empty).Trim();
            return parsed.Length > 0 ? parsed : null;
        }

        var value = (raw.ToString() ?? string.Empty).Trim();
        return value.Length > 0 ? value : null;
    }

    private static object? ReadObjectValue(object? entry, string propertyName)
    {
        if (entry == null)
            return null;

        if (entry is Dictionary<string, object?> dict)
        {
            return dict.TryGetValue(propertyName, out var raw) ? raw : null;
        }

        var property = entry.GetType().GetProperty(propertyName);
        return property?.GetValue(entry);
    }
}

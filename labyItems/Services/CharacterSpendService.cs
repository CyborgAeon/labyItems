using labyItems.Models.Characters;
using labyItems.Models.ViewModels;

namespace labyItems.Services;

public sealed class CharacterSpendService
{
    public const string DefaultSpendName = "Current";

    public CharacterSpend Create(CharacterDraft draft, string name)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var normalizedName = NormalizeName(name);
        draft.Spends ??= new Dictionary<string, CharacterSpend>(StringComparer.OrdinalIgnoreCase);
        if (draft.Spends.ContainsKey(normalizedName))
            throw new InvalidOperationException($"A spend named '{normalizedName}' already exists.");

        var spend = new CharacterSpend
        {
            Name = normalizedName,
            InactiveGuilds = draft.Spends.GetValueOrDefault(draft.SelectedSpendName ?? string.Empty)?.InactiveGuilds?.ToList() ?? []
        };
        draft.Spends[normalizedName] = spend;
        ActivateGuildSelections(draft, spend, normalizedName);
        SynchronizeCharacterCreationChoices(draft, spend);
        return spend;
    }

    public void EnsureDefaultSpend(CharacterDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        draft.Spends ??= new Dictionary<string, CharacterSpend>(StringComparer.OrdinalIgnoreCase);
        if (!draft.Spends.TryGetValue(DefaultSpendName, out var spend))
        {
            spend = new CharacterSpend { Name = DefaultSpendName };
            draft.Spends.Add(DefaultSpendName, spend);
        }

        if (string.IsNullOrWhiteSpace(draft.SelectedSpendName))
            draft.SelectedSpendName = DefaultSpendName;

        SynchronizeCharacterCreationChoices(draft, spend);
    }

    public CharacterSpend GetOrCreateSelected(CharacterDraft draft)
    {
        ArgumentNullException.ThrowIfNull(draft);
        draft.Spends ??= new Dictionary<string, CharacterSpend>(StringComparer.OrdinalIgnoreCase);

        var selected = (draft.SelectedSpendName ?? string.Empty).Trim();
        if (selected.Length > 0 && draft.Spends.TryGetValue(selected, out var existing))
        {
            lock (draft.GuildSelectionGate)
            {
                InitializeGuildSelections(draft);
                TrackActiveGuildSelections(draft, existing);
            }
            SynchronizeCharacterCreationChoices(draft, existing);
            return existing;
        }

        var first = draft.Spends
            .OrderBy(pair => pair.Key, StringComparer.OrdinalIgnoreCase)
            .FirstOrDefault();
        if (!string.IsNullOrWhiteSpace(first.Key) && first.Value != null)
        {
            ActivateGuildSelections(draft, first.Value, first.Key);
            SynchronizeCharacterCreationChoices(draft, first.Value);
            return first.Value;
        }

        return Create(draft, DefaultSpendName);
    }

    public CharacterSpend Select(CharacterDraft draft, string name)
    {
        ArgumentNullException.ThrowIfNull(draft);
        var normalizedName = NormalizeName(name);
        if (draft.Spends == null || !draft.Spends.TryGetValue(normalizedName, out var spend))
            throw new KeyNotFoundException($"Spend '{normalizedName}' was not found.");

        ActivateGuildSelections(draft, spend, normalizedName);
        SynchronizeCharacterCreationChoices(draft, spend);
        return spend;
    }

    private static void ActivateGuildSelections(CharacterDraft draft, CharacterSpend next, string name)
    {
        lock (draft.GuildSelectionGate)
        {
            InitializeGuildSelections(draft);
            if (draft.Spends.TryGetValue(draft.SelectedSpendName ?? string.Empty, out var previous))
            {
                previous.GuildBenefitSelections = new(draft.GuildBenefitSelections ?? new(), StringComparer.OrdinalIgnoreCase);
                previous.GuildGrantSelections = CopyGuildGrants(draft.GuildGrantSelections);
            }

            draft.GuildBenefitSelections = new(next.GuildBenefitSelections ?? new(), StringComparer.OrdinalIgnoreCase);
            draft.GuildGrantSelections = CopyGuildGrants(next.GuildGrantSelections);
            draft.SelectedSpendName = name;
            TrackActiveGuildSelections(draft, next);
        }
    }

    private static void InitializeGuildSelections(CharacterDraft draft)
    {
        // Older saves have one character-wide set of choices. Seed each spend from it.
        foreach (var spend in draft.Spends.Values)
        {
            spend.GuildBenefitSelections ??= new(draft.GuildBenefitSelections ?? new(), StringComparer.OrdinalIgnoreCase);
            spend.GuildGrantSelections ??= CopyGuildGrants(draft.GuildGrantSelections);
        }
    }

    private static void TrackActiveGuildSelections(CharacterDraft draft, CharacterSpend spend)
    {
        // Keep existing grant readers and the active spend on the same dictionaries.
        spend.GuildBenefitSelections = draft.GuildBenefitSelections;
        spend.GuildGrantSelections = draft.GuildGrantSelections;
    }

    private static Dictionary<string, Dictionary<string, List<string>>> CopyGuildGrants(
        Dictionary<string, Dictionary<string, List<string>>>? selections)
        => (selections ?? new()).ToDictionary(guild => guild.Key, guild => guild.Value.ToDictionary(
            choice => choice.Key, choice => choice.Value.ToList(), StringComparer.OrdinalIgnoreCase), StringComparer.OrdinalIgnoreCase);

    public void AddGuildMembership(
        CharacterDraft draft, string guildName, Func<string, string> getType, int slotLimit)
    {
        if (draft.Guilds.Contains(guildName, StringComparer.OrdinalIgnoreCase))
            return;

        GetOrCreateSelected(draft);
        foreach (var spend in draft.Spends.Values)
        {
            if (ActiveGuildsOfSameType(draft, spend, guildName, getType).Count() >= slotLimit)
                (spend.InactiveGuilds ??= []).Add(guildName);
        }
        draft.Guilds.Add(guildName);
    }

    public void ToggleGuildActivity(CharacterDraft draft, string guildName)
        => ToggleGuildActivity(draft, guildName, _ => string.Empty, int.MaxValue);

    public void ToggleGuildActivity(
        CharacterDraft draft, string guildName, Func<string, string> getType, int slotLimit)
    {
        if (!draft.Guilds.Contains(guildName, StringComparer.OrdinalIgnoreCase))
            return;

        var spend = GetOrCreateSelected(draft);
        var inactive = spend.InactiveGuilds ??= [];
        if (!inactive.Contains(guildName, StringComparer.OrdinalIgnoreCase))
        {
            inactive.Add(guildName);
            return;
        }

        if (slotLimit <= 0)
            throw new InvalidOperationException("This character has no active slots for this guild type.");

        var active = ActiveGuildsOfSameType(draft, spend, guildName, getType).ToList();
        inactive.RemoveAll(name => string.Equals(name, guildName, StringComparison.OrdinalIgnoreCase));
        inactive.AddRange(active.Take(Math.Max(0, active.Count - slotLimit + 1)));
    }

    private static IEnumerable<string> ActiveGuildsOfSameType(
        CharacterDraft draft, CharacterSpend spend, string guildName, Func<string, string> getType)
    {
        var type = getType(guildName);
        return draft.Guilds.Where(name => !string.Equals(name, guildName, StringComparison.OrdinalIgnoreCase)
            && string.Equals(getType(name), type, StringComparison.OrdinalIgnoreCase)
            && spend.InactiveGuilds?.Contains(name, StringComparer.OrdinalIgnoreCase) != true);
    }

    public void RemoveGuildMembership(CharacterDraft draft, string guildName)
    {
        bool Matches(string name) => string.Equals(name, guildName, StringComparison.OrdinalIgnoreCase);
        if (draft.Guilds.RemoveAll(Matches) == 0)
            return;

        foreach (var spend in draft.Spends.Values)
            spend.InactiveGuilds?.RemoveAll(Matches);

        lock (draft.GuildSelectionGate)
            draft.AdventureGuildGrantSelections.Remove(guildName);
    }

    public bool TryLearnEvocation(CharacterDraft draft, EvocationListEntryDraft evocation)
    {
        var name = (evocation.Name ?? string.Empty).Trim();
        if (name.Length == 0 || evocation.Power < 0)
            return false;

        var spend = GetOrCreateSelected(draft);
        var known = (draft.EvocationLists ?? []).SelectMany(list => list.Entries ?? [])
            .Concat(draft.GetLearnedEvocations());
        if (known.Any(entry => string.Equals(entry.Name?.Trim(), name, StringComparison.OrdinalIgnoreCase)))
            return false;

        AddEntry(spend, new CharacterSpendEntry
        {
            Type = CharacterSpendEntryType.LearnedEvocation,
            Key = name,
            Name = $"learn: {name}",
            Cost = checked(5 * evocation.Power + 10),
            Evocation = new EvocationListEntryDraft { Name = name, Power = evocation.Power, IsAdvanced = evocation.IsAdvanced }
        });
        return true;
    }

    public void LoadSelectedAdvancement(CharacterDraft draft)
    {
        var spend = GetOrCreateSelected(draft);
        // Older characters kept active purchases on the draft, with optional spend rows.
        var hasLegacyAdvancement = draft.AdvancementAbilities?.Count > 0
            || draft.MultiClassLevels?.Count > 0 || draft.MultiRaceLevel > 0 || draft.Path != null;
        if (spend.AdvancementInitialized || !hasLegacyAdvancement)
            ApplyAdvancement(draft, spend);
    }

    public void ApplyAdvancement(CharacterDraft draft, CharacterSpend spend)
    {
        var entries = OrderEntries(spend.Entries ?? []);
        var classes = entries.Where(entry => entry.Type == CharacterSpendEntryType.MultiClass && entry.PurchaseLevel > 0);
        var races = entries.Where(entry => entry.Type == CharacterSpendEntryType.MultiRace && entry.PurchaseLevel > 0);
        var race = races.MaxBy(entry => entry.PurchaseLevel);

        draft.AdvancementAbilities = entries
            .Where(entry => entry.Type == CharacterSpendEntryType.Ability && !entry.IsCharacterCreationChoice
                && !string.Equals(entry.Key, PathAcquisitionService.SpendKey, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.Key).ToList();
        draft.MultiClassLevels = classes.GroupBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.Max(entry => entry.PurchaseLevel.GetValueOrDefault()),
                StringComparer.OrdinalIgnoreCase);
        draft.MultiClassChoiceSelections = CollectChoices(classes);
        draft.MultiRaceKey = race?.Key ?? string.Empty;
        draft.MultiRaceLevel = race?.PurchaseLevel ?? 0;
        draft.MultiRaceChoiceSelections = CollectChoices(races.Where(entry =>
            string.Equals(entry.Key, race?.Key, StringComparison.OrdinalIgnoreCase)));
        draft.Path = spend.Path;
        draft.ElementalStudentSpellSelections = new(spend.ElementalStudentSpellSelections ?? new(), StringComparer.OrdinalIgnoreCase);
        spend.AdvancementInitialized = true;
    }

    private static Dictionary<string, string> CollectChoices(IEnumerable<CharacterSpendEntry> entries)
    {
        var choices = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in entries.OrderBy(entry => entry.PurchaseLevel))
        {
            foreach (var (key, value) in entry.ChoiceSelections ?? new())
                choices[key] = value;
        }

        return choices;
    }

    public void AddEntry(CharacterSpend spend, CharacterSpendEntry entry)
    {
        ArgumentNullException.ThrowIfNull(spend);
        ArgumentNullException.ThrowIfNull(entry);
        spend.Entries ??= new List<CharacterSpendEntry>();
        NormalizeEntry(entry);
        ValidateNextLevel(spend.Entries, entry);
        entry.Position = spend.Entries.Count + 1;
        spend.Entries.Add(entry);
    }

    public void RemoveEntries(CharacterSpend spend, IEnumerable<string> entryIds)
    {
        ArgumentNullException.ThrowIfNull(spend);
        var ids = BuildIdSet(entryIds);
        spend.Entries ??= new List<CharacterSpendEntry>();
        spend.Entries.RemoveAll(entry => ids.Contains(entry.Id));
        NormalizePositions(spend);
    }

    public void MoveToTop(CharacterSpend spend, IEnumerable<string> entryIds)
        => MoveToPosition(spend, entryIds, 1);

    public void MoveToBottom(CharacterSpend spend, IEnumerable<string> entryIds)
    {
        ArgumentNullException.ThrowIfNull(spend);
        MoveToPosition(spend, entryIds, Math.Max(1, spend.Entries?.Count ?? 0));
    }

    public void MoveToPosition(CharacterSpend spend, IEnumerable<string> entryIds, int position)
    {
        ArgumentNullException.ThrowIfNull(spend);
        spend.Entries ??= new List<CharacterSpendEntry>();
        var ids = BuildIdSet(entryIds);
        if (ids.Count == 0 || spend.Entries.Count == 0)
            return;

        var ordered = OrderEntries(spend.Entries);
        var selected = ordered.Where(entry => ids.Contains(entry.Id)).ToList();
        if (selected.Count == 0)
            return;

        var remainder = ordered.Where(entry => !ids.Contains(entry.Id)).ToList();
        var insertionIndex = Math.Clamp(position - 1, 0, remainder.Count);
        remainder.InsertRange(insertionIndex, selected);
        spend.Entries = remainder;
        SetPositionsInCurrentOrder(spend);
    }

    public IReadOnlyList<CharacterSpendRowVm> BuildRows(CharacterSpend spend)
    {
        ArgumentNullException.ThrowIfNull(spend);
        var runningTotal = 0;
        var rows = new List<CharacterSpendRowVm>();
        foreach (var entry in OrderEntries(spend.Entries ?? new List<CharacterSpendEntry>()))
        {
            runningTotal += Math.Max(0, entry.Cost);
            rows.Add(new CharacterSpendRowVm
            {
                Id = entry.Id,
                Position = entry.Position,
                Type = entry.Type,
                Name = entry.Name,
                Cost = Math.Max(0, entry.Cost),
                RunningTotal = runningTotal,
                CharacterLevel = entry.IsCharacterCreationChoice ? entry.CharacterLevel : null,
                PurchaseLevel = entry.PurchaseLevel
            });
        }

        return rows;
    }

    public void SynchronizeCharacterCreationChoices(CharacterDraft draft, CharacterSpend spend)
    {
        ArgumentNullException.ThrowIfNull(draft);
        ArgumentNullException.ThrowIfNull(spend);
        spend.Entries ??= new List<CharacterSpendEntry>();

        var existingByKey = spend.Entries
            .Where(entry => entry.IsCharacterCreationChoice)
            .GroupBy(entry => BuildCreationChoiceKey(entry.Key, entry.CharacterLevel), StringComparer.OrdinalIgnoreCase)
            .ToDictionary(group => group.Key, group => group.First(), StringComparer.OrdinalIgnoreCase);

        var desiredByKey = new Dictionary<string, CharacterSpendEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var ability in draft.CreationSpecialisationAbilities ?? draft.Abilities ?? new List<AbilityDraft>())
        {
            var source = (ability?.Source ?? string.Empty).Trim();
            var name = (ability?.Name ?? string.Empty).Trim();
            var level = ability?.LevelGained;
            if (!source.StartsWith("Specialisation:", StringComparison.OrdinalIgnoreCase)
                || name.Length == 0
                || level is not (>= 1 and <= 8))
            {
                continue;
            }

            var key = (ability?.AbilityKey ?? string.Empty).Trim();
            if (key.Length == 0)
                key = name;
            var identity = BuildCreationChoiceKey(key, level);
            if (!existingByKey.TryGetValue(identity, out var entry))
            {
                entry = new CharacterSpendEntry
                {
                    Type = CharacterSpendEntryType.Ability,
                    Key = key,
                    Cost = 0,
                    CharacterLevel = level,
                    IsCharacterCreationChoice = true
                };
            }

            entry.Name = name;
            entry.Cost = 0;
            desiredByKey[identity] = entry;
        }

        var synchronized = new List<CharacterSpendEntry>();
        foreach (var entry in spend.Entries.OrderBy(entry => entry.Position))
        {
            if (!entry.IsCharacterCreationChoice)
            {
                synchronized.Add(entry);
                continue;
            }

            var identity = BuildCreationChoiceKey(entry.Key, entry.CharacterLevel);
            if (!desiredByKey.Remove(identity, out var desired))
                continue;
            synchronized.Add(desired);
        }

        synchronized.AddRange(desiredByKey.Values
            .OrderBy(entry => entry.CharacterLevel)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase));
        spend.Entries = synchronized;
        SetPositionsInCurrentOrder(spend);
    }

    private static void ValidateNextLevel(IEnumerable<CharacterSpendEntry> existing, CharacterSpendEntry candidate)
    {
        if (candidate.Type is not (CharacterSpendEntryType.MultiClass or CharacterSpendEntryType.MultiRace))
            return;

        var level = candidate.PurchaseLevel.GetValueOrDefault();
        if (level <= 0)
            throw new InvalidOperationException("Multi-class and multi-race entries require a positive purchase level.");

        var previousLevel = existing
            .Where(entry => entry.Type == candidate.Type
                            && string.Equals(entry.Key, candidate.Key, StringComparison.OrdinalIgnoreCase))
            .Select(entry => entry.PurchaseLevel.GetValueOrDefault())
            .DefaultIfEmpty(0)
            .Max();
        if (level != previousLevel + 1)
            throw new InvalidOperationException($"{candidate.Type} levels must be purchased sequentially; expected level {previousLevel + 1}.");
    }

    private static void NormalizeEntry(CharacterSpendEntry entry)
    {
        entry.Id = string.IsNullOrWhiteSpace(entry.Id) ? Guid.NewGuid().ToString("N") : entry.Id.Trim();
        entry.Key = (entry.Key ?? string.Empty).Trim();
        entry.Name = (entry.Name ?? string.Empty).Trim();
        entry.Cost = Math.Max(0, entry.Cost);
        entry.ChoiceSelections ??= new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (entry.Name.Length == 0)
            throw new InvalidOperationException("Spend entries require a display name.");
        if (entry.Key.Length == 0)
            entry.Key = entry.Name;
    }

    private static void NormalizePositions(CharacterSpend spend)
    {
        var ordered = OrderEntries(spend.Entries ?? new List<CharacterSpendEntry>());
        spend.Entries = ordered;
        SetPositionsInCurrentOrder(spend);
    }

    private static void SetPositionsInCurrentOrder(CharacterSpend spend)
    {
        for (var index = 0; index < spend.Entries.Count; index++)
            spend.Entries[index].Position = index + 1;
    }

    private static List<CharacterSpendEntry> OrderEntries(IEnumerable<CharacterSpendEntry> entries)
        => entries
            .Where(entry => entry != null)
            .OrderBy(entry => entry.Position <= 0 ? int.MaxValue : entry.Position)
            .ToList();

    private static HashSet<string> BuildIdSet(IEnumerable<string> entryIds)
        => new(entryIds?.Where(id => !string.IsNullOrWhiteSpace(id)).Select(id => id.Trim())
               ?? Array.Empty<string>(), StringComparer.OrdinalIgnoreCase);

    private static string BuildCreationChoiceKey(string key, int? level)
        => $"{key.Trim()}::{level.GetValueOrDefault()}";

    private static string NormalizeName(string name)
    {
        var normalized = (name ?? string.Empty).Trim();
        if (normalized.Length == 0)
            throw new InvalidOperationException("A spend name is required.");
        return normalized;
    }
}

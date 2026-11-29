using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Models.Enums;
using labyItems.Models.Rules;

namespace labyItems.Services;

public static class ElementalStudentSpellResolver
{
    public const string Source = "Elemental Student";
    public const string StandardGlyph = "standard-glyph";
    public const string DependentGlyph = "dependent-glyph";
    private static readonly RuleClause Standard = new() { Field = "IsStandard", Value = ["True"] };
    private static readonly DynamicPowerSelection Cantrip = new("SpellOfLevel:0", RuleCatalogueKind.Spell, 0, true, [Standard]);
    private static readonly DynamicPowerSelection StandardSpell = new("StandardGlyph", RuleCatalogueKind.Spell, int.MaxValue, false, [Standard]);
    private static readonly DynamicPowerSelection PublishedSpell = new("SpellUpTo:6", RuleCatalogueKind.Spell, 6, false, []);

    public static IReadOnlyList<string> GetUnlockedSlots(CharacterDraft draft)
    {
        var level = Math.Clamp(draft.MultiClassLevels?.GetValueOrDefault(Source) ?? 0, 0, 6);
        var slots = Enumerable.Range(1, level).Select(stage => $"cantrip-{stage}").ToList();
        if (level >= 3)
            slots.Add(StandardGlyph);
        if (level >= 5)
            slots.Add(DependentGlyph);
        return slots;
    }

    public static string GetSlotLabel(string slot) => slot switch
    {
        StandardGlyph => "Level 3 standard glyph",
        DependentGlyph => "Level 5 same-colour glyph",
        _ => $"Additional cantrip {slot["cantrip-".Length..]}"
    };

    public static Task<IReadOnlyList<DynamicPowerOption>> GetCatalogueAsync()
        => ReferenceCatalogueDataSynchronizer.GetPackagedPowersAsync(RuleCatalogueKind.Spell);

    public static async Task<IReadOnlyDictionary<string, DynamicPowerOption>> ResolveAsync(CharacterDraft draft)
    {
        if (draft.ElementalStudentSpellSelections is not { Count: > 0 } || GetUnlockedSlots(draft).Count == 0)
            return new Dictionary<string, DynamicPowerOption>();
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogue = await GetCatalogueAsync().ConfigureAwait(false);
        session.RequireVersion(version);
        return Resolve(draft, catalogue);
    }

    public static IReadOnlyDictionary<string, DynamicPowerOption> Resolve(
        CharacterDraft draft, IReadOnlyList<DynamicPowerOption> catalogue)
    {
        var result = new Dictionary<string, DynamicPowerOption>(StringComparer.OrdinalIgnoreCase);
        var selections = draft.ElementalStudentSpellSelections;
        if (selections is not { Count: > 0 })
            return result;
        foreach (var slot in GetUnlockedSlots(draft))
        {
            if (!selections.TryGetValue(slot, out var id))
                continue;
            var candidate = GetCandidates(draft, slot, catalogue, result)
                .FirstOrDefault(option => option.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (candidate != null)
                result.Add(slot, candidate);
        }

        return result;
    }

    public static IReadOnlyList<DynamicPowerOption> GetOptions(
        CharacterDraft draft, string slot, IReadOnlyList<DynamicPowerOption> catalogue)
    {
        if (!GetUnlockedSlots(draft).Contains(slot))
            return [];

        var selected = Resolve(draft, catalogue)
            .Where(pair => pair.Key != slot)
            .ToDictionary(pair => pair.Key, pair => pair.Value, StringComparer.OrdinalIgnoreCase);
        return GetCandidates(draft, slot, catalogue, selected)
            .OrderBy(option => option.Level).ThenBy(option => option.DisplayName, StringComparer.OrdinalIgnoreCase).ToArray();
    }

    public static bool TrySelect(CharacterDraft draft, string slot, string? optionId, IReadOnlyList<DynamicPowerOption> catalogue)
    {
        if (!GetUnlockedSlots(draft).Contains(slot)
            || optionId != null && !GetOptions(draft, slot, catalogue).Any(option => option.Id == optionId))
            return false;

        draft.ElementalStudentSpellSelections ??= new(StringComparer.OrdinalIgnoreCase);
        if (optionId == null)
            draft.ElementalStudentSpellSelections.Remove(slot);
        else
            draft.ElementalStudentSpellSelections[slot] = optionId;

        if (slot == StandardGlyph && !Resolve(draft, catalogue).ContainsKey(DependentGlyph))
            draft.ElementalStudentSpellSelections.Remove(DependentGlyph);
        return true;
    }

    public static void RemoveLockedSelections(CharacterDraft draft)
    {
        if (draft.ElementalStudentSpellSelections is not { Count: > 0 } saved)
            return;

        var active = GetUnlockedSlots(draft).ToHashSet(StringComparer.OrdinalIgnoreCase);
        foreach (var slot in saved.Keys.Where(slot => !active.Contains(slot)).ToArray())
            saved.Remove(slot);
    }

    private static IEnumerable<DynamicPowerOption> GetCandidates(
        CharacterDraft draft, string slot, IReadOnlyList<DynamicPowerOption> catalogue,
        IReadOnlyDictionary<string, DynamicPowerOption> selected)
    {
        var strategy = slot == StandardGlyph ? StandardSpell : slot == DependentGlyph ? PublishedSpell : Cantrip;
        if (slot == DependentGlyph && !selected.ContainsKey(StandardGlyph))
            return [];

        var selectedIds = selected.Values.Select(option => option.Id).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var known = (draft.SpellLists ?? []).SelectMany(list => list.Entries)
            .Select(entry => (Key(entry.Name), entry.Level, Key(entry.Colour))).ToHashSet();
        var colours = AbilityAvailabilityService.ResolveManaColours(draft)
            .Select(colour => Enum.TryParse<MagicColours>(colour, true, out var parsed) ? (MagicColours?)parsed : null)
            .OfType<MagicColours>().ToArray();

        return catalogue.Where(option =>
            DynamicPowerChoiceResolver.IsEligible(strategy, option, draft)
            && (slot != StandardGlyph || option.Level > 0)
            && (slot != DependentGlyph || option.Level > 0
                && option.Colour.Equals(selected[StandardGlyph].Colour, StringComparison.OrdinalIgnoreCase))
            && !selectedIds.Contains(option.Id)
            && !known.Contains((Key(option.Name), option.Level, Key(option.Colour)))
            && PathPowerRules.AllowsOwnSpell(draft.Path, option.Colour)
            && (!Enum.TryParse<MagicColours>(option.Colour, true, out var colour)
                || !colours.Any(owned => MagicColourOppositionRules.AreOpposites(owned, colour))));
    }

    private static string Key(string? value) => (value ?? string.Empty).Trim().ToUpperInvariant();
}

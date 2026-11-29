using System.Globalization;
using labyItems.Helpers;
using labyItems.Models.Characters;
using labyItems.Models.Enums;

namespace labyItems.Services;

public static class PathAcquisitionService
{
    private const int MinimumTable = 7;
    private const string WizardColourChoice = "choice.wizard-colour.primary";
    public const string SpendKey = "path:standard";
    private static readonly MagicColours[] StandardColours =
        [MagicColours.Red, MagicColours.Blue, MagicColours.Brown, MagicColours.Green, MagicColours.White, MagicColours.Black, MagicColours.Grey];

    public static async Task<IReadOnlyList<PathAcquisitionOffer>> GetOffersAsync(CharacterDraft draft)
    {
        if (!CharacterProgressionTables.HasReachedTable(draft.Points, MinimumTable)
            || draft.Alignment == null || string.IsNullOrWhiteSpace(draft.Class))
            return [];

        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var catalogueTask = MultiClassService.GetCatalogAsync();
        var classesTask = ClassService.GetAllAsync();
        await Task.WhenAll(catalogueTask, classesTask).ConfigureAwait(false);
        session.RequireVersion(version);
        return ResolveOffers(draft, catalogueTask.Result, classesTask.Result);
    }

    private static IReadOnlyList<PathAcquisitionOffer> ResolveOffers(
        CharacterDraft draft, MultiClassCatalog catalogue, IReadOnlyDictionary<string, CharacterClassRecord> classes)
    {
        var first = draft.Class!.Trim();
        var firstKey = Normalize(first);
        if (firstKey is "shaman" or "witchdoctor" || firstKey.EndsWith("mancer", StringComparison.Ordinal))
            return [];

        var options = new List<PathAcquisitionOffer>();
        var existing = draft.Path;
        if (existing == null && (draft.MultiClassLevels ?? []).Values.Any(level => level is > 0 and < 6 or 7))
            return [];

        var sources = (draft.MultiClassLevels ?? []).Where(pair => pair.Value > 0 && !Same(pair.Key, existing?.ToClass))
            .Select(pair => pair.Key).Prepend(first);
        foreach (var source in sources.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            var sourceKey = Normalize(source);
            if (sourceKey is "shaman" or "witchdoctor" || sourceKey.EndsWith("mancer", StringComparison.Ordinal))
                continue;

            var brackets = AbilityAvailabilityService.ResolveAcquiredBrackets(new CharacterDraft { Class = source }, classes);
            if (Same(source, first))
            {
                if (firstKey is "paladin" or "greyknight" or "unholychampion")
                    continue;
            }

            foreach (var from in new[] { "Wizard", "Priest" })
            {
                if (!brackets.Contains(from))
                    continue;

                var to = from == "Wizard" ? "Priest" : "Wizard";
                var destination = to == "Wizard" ? "Wizard" : "Pure-Priest";
                if (existing != null && (!Same(destination, existing.ToClass) || !Same(source, existing.FromClass)))
                    continue;
                if (existing == null && (draft.MultiClassLevels ?? []).Any(pair => pair.Value > 0 && Same(pair.Key, destination)))
                    continue;
                if (sources.Any(sourceClass => !Same(sourceClass, source)
                        && AbilityAvailabilityService.ResolveAcquiredBrackets(new CharacterDraft { Class = sourceClass }, classes).Contains(to))
                    || brackets.Contains(to))
                    continue;

                if (!catalogue.MultiClasses.TryGetValue(destination, out var definition))
                    continue;
                var route = FindFirstClassCostOption(definition, first);
                if (route == null)
                    continue;

                var costs = new List<int>();
                for (var level = 1; level <= Math.Min(8, definition.MaxLevel); level++)
                {
                    if (!route.CostsByLevel.TryGetValue(level.ToString(CultureInfo.InvariantCulture), out var cost) || cost < 0)
                        break;
                    costs.Add(cost);
                }
                if (costs.Count == 0)
                    continue;

                IReadOnlyList<MagicColours> colours = StandardColours;
                if (from == "Wizard")
                {
                    var ownership = Same(source, first)
                        ? AbilityAvailabilityService.ResolveManaColours(draft)
                        : ResolveSecondaryWizardColours(draft, source);
                    colours = ownership
                        .Select(colour => Enum.TryParse<MagicColours>(colour, true, out var parsed) && Enum.IsDefined(parsed)
                            ? (MagicColours?)parsed : null)
                        .OfType<MagicColours>().ToArray();
                }
                if (colours.Count > 0)
                    options.Add(new(source, from, destination, to, colours, costs));
            }
        }

        return options;
    }

    public static async Task ApplyAsync(CharacterDraft draft, PathAcquisitionOffer selected, int level, MagicColours colour)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var offers = await GetOffersAsync(draft).ConfigureAwait(false);
        var offer = offers.FirstOrDefault(item => Same(item.FromClass, selected.FromClass)
            && Same(item.FromBracket, selected.FromBracket) && Same(item.ToClass, selected.ToClass));
        if (offer == null || level <= 0 || level > offer.ClassCostsByLevel.Count || !offer.Colours.Contains(colour)
            || draft.Alignment is not { } alignment)
            throw new InvalidOperationException("This Path or its selections are no longer available.");

        session.Publish(version, () =>
        {
            draft.MultiClassLevels ??= new(StringComparer.OrdinalIgnoreCase);
            draft.MultiClassLevels[offer.ToClass] = level;
            draft.Path = new CharacterPathSelection(offer.FromBracket, offer.ToBracket, level, colour, alignment.Moral)
            {
                FromClass = offer.FromClass,
                ToClass = offer.ToClass
            };
            PublishWizardChoice(draft, draft.Path);
        });
    }

    public static bool Remove(CharacterDraft draft)
    {
        if (draft.Path is not { } path)
            return false;

        if (!string.IsNullOrWhiteSpace(path.ToClass))
        {
            draft.MultiClassLevels?.Remove(path.ToClass);
            if (draft.MultiClassChoiceSelections is { } choices)
            {
                var keys = choices.Keys.Where(key => key.StartsWith(path.ToClass + "::", StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var key in keys)
                    choices.Remove(key);
            }
        }

        PathPowerRules.RemoveAdvancedManticEntitlements(draft);
        draft.Path = null;
        return true;
    }

    public static bool AllowsOrdinaryLevelChange(CharacterDraft draft, string className, int level)
    {
        if (draft.Path is not { ToClass.Length: > 0 } path)
            return true;
        if (IsDestination(path, className))
            return false;
        if (level > 0 && BlocksNewMultiClass(draft, className))
            return false;

        return level >= 6 || !Same(path.FromClass, className);
    }

    public static void Synchronize(CharacterDraft draft)
    {
        if (draft.Path is not { FromClass.Length: > 0, ToClass.Length: > 0 } path)
            return;

        var levels = draft.MultiClassLevels ?? [];
        var ownsOrigin = Same(draft.Class, path.FromClass)
            || levels.Any(entry => entry.Value >= 6 && Same(entry.Key, path.FromClass));
        var destinationLevel = levels.FirstOrDefault(entry => Same(entry.Key, path.ToClass)).Value;
        if (!ownsOrigin || destinationLevel <= 0)
        {
            Remove(draft);
            return;
        }

        draft.Path = path with
        {
            Level = draft.Alignment != null ? Math.Clamp(destinationLevel, 0, 8) : 0,
            Alignment = draft.Alignment?.Moral ?? path.Alignment
        };
        PublishWizardChoice(draft, draft.Path);
    }

    public static int GetSurcharge(CharacterDraft draft)
        => draft.Path is { IsActive: true, ToClass.Length: > 0 } ? PathAcquisitionOffer.PathAcquisitionCost : 0;

    internal static bool BlocksNewMultiClass(CharacterDraft draft, string className)
        => draft.Path is { IsActive: true, Level: < 6 or 7 } path
            && !Same(path.ToClass, className)
            && !(draft.MultiClassLevels ?? []).Any(entry => entry.Value > 0 && Same(entry.Key, className));

    internal static bool IsDestination(CharacterPathSelection path, string? className)
        => path.ToClass is { Length: > 0 } && Same(path.ToClass, className);

    internal static MultiClassAvailabilityOption? FindFirstClassCostOption(MultiClassDefinition definition, string? firstClass)
        => definition.AvailabilityOptions.FirstOrDefault(option => Same(option.Source, firstClass));

    private static IReadOnlyList<string> ResolveSecondaryWizardColours(CharacterDraft draft, string source)
        => (draft.MultiClassChoiceSelections ?? [])
            .Where(choice => choice.Key.StartsWith(source + "::", StringComparison.OrdinalIgnoreCase)
                && choice.Key.EndsWith(WizardColourChoice, StringComparison.OrdinalIgnoreCase))
            .SelectMany(choice => WizardSpellRules.ParseWizardSelections(choice.Value))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .ToArray();

    private static void PublishWizardChoice(CharacterDraft draft, CharacterPathSelection path)
    {
        if (!IsDestination(path, "Wizard") || path.Colour is not { } colour)
            return;

        draft.MultiClassChoiceSelections ??= new(StringComparer.OrdinalIgnoreCase);
        var key = MultiClassAcquisitionResolver.ChoiceStorageKey(path.ToClass!, WizardColourChoice, null);
        draft.MultiClassChoiceSelections[key] = colour.ToString();
    }

    private static bool Same(string? a, string? b) => Normalize(a) == Normalize(b);

    private static string Normalize(string? name)
        => new((name ?? "").Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
}

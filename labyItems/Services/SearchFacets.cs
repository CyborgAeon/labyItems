using System.Text.Json;
using labyItems.Models.Rules;
using labyItems.Models.Search;

namespace labyItems.Services;

internal static class SearchFacets
{
    internal static readonly string[] Books =
    [
        "Almanac", "At the Sharp End", "Classes", "Collated", "Divine Guidance", "Druid's Way",
        "Engarde", "ISP Tables", "Manufacturers Guide", "Oraculum Insight", "Races",
        "Wizard's Grimoire", "Words From Above"
    ];

    internal static readonly string[] Morals = ["Good", "Neutral", "Evil"];
    internal static readonly string[] RaceTraits = ["Spiritless", "Mindless", "Half-Spirit"];

    internal static readonly IReadOnlyDictionary<string, string> AvailabilityTitles = new Dictionary<string, string>
    {
        ["bracket"] = "Brackets", ["class"] = "Classes", ["race"] = "Races",
        ["people"] = "People types", ["moral"] = "Alignment", ["order"] = "Order",
        ["trait"] = "Race traits", ["status"] = "Specialisations", ["mana"] = "Mana colours",
        ["priest"] = "Priest styles", ["path"] = "Paths", ["ability"] = "Required abilities",
        ["guild"] = "Guilds", ["multiclass"] = "Completed multi-classes", ["field"] = "Evocation fields"
    };

    internal static string Normalize(string? text)
        => string.Concat((text ?? "").Where(char.IsLetterOrDigit)).ToLowerInvariant();

    internal static string CleanRuleValue(string value)
    {
        var trimmed = value.Trim();
        var separator = trimmed.IndexOf(' ');
        return separator > 0 && !char.IsLetterOrDigit(trimmed[0]) ? trimmed[(separator + 1)..].Trim() : trimmed;
    }

    internal static string RuleGroup(string field) => Normalize(field) switch
    {
        var key when key.Contains("bracket", StringComparison.Ordinal) => "bracket",
        "completedmulticlass" or "completedmulticlasses" => "multiclass",
        var key when key.Contains("class", StringComparison.Ordinal) => "class",
        "racetag" or "racetags" => "trait",
        var key when key.Contains("race", StringComparison.Ordinal) => "race",
        "peopletype" or "peopletypes" => "people",
        "alignmentmoral" => "moral",
        "alignmentorder" => "order",
        "specialisation" or "specialization" or "hasselectedchoice" or "status" => "status",
        "manacolour" or "manacolours" or "wizardcolour" or "magiccolour" => "mana",
        "prieststyle" => "priest",
        "ownedability" or "ownedabilities" => "ability",
        "path" or "pathcolour" or "pathalignment" => "path",
        "guild" or "guilds" => "guild",
        "chosenfield" or "evocationfield" => "field",
        _ => ""
    };

    internal static string[] RuleGroups(string field)
        => field.Split(['|', ',', ';'], StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(RuleGroup).Where(group => group.Length > 0).Distinct().ToArray();

    internal static bool Matches(IReadOnlySet<string> selected, IEnumerable<string> candidates)
        => selected.Count == 0 || candidates.Any(candidate => selected.Contains(candidate));

    internal static bool MatchesRules(IEnumerable<RuleClause>? rules, string group, IReadOnlySet<string> selection,
        bool requireRestriction = false)
        => selection.Count == 0 || selection.Any(value => Allows(rules, group, value, requireRestriction));

    internal static bool Allows(IEnumerable<RuleClause>? rules, string group, string candidate, bool requireRestriction = false)
    {
        var relevant = (rules ?? []).Where(rule => RuleGroups(rule.Field).Contains(group)).ToArray();
        if (requireRestriction && relevant.Length == 0)
            return false;

        return relevant.All(rule =>
        {
            var matches = (rule.Value ?? []).Any(value => Normalize(CleanRuleValue(value)) == candidate);
            // A combined-field positive rule can still be satisfied by another field.
            return rule.Operator == RuleComparisonOp.NotIn ? !matches : matches || RuleGroups(rule.Field).Length > 1;
        });
    }

    internal static IReadOnlyDictionary<string, string[]> ClassBrackets(
        IReadOnlyDictionary<string, CharacterClassRecord> classes)
        => classes.GroupBy(pair => Normalize(pair.Key)).ToDictionary(group => group.Key, group => group
            .SelectMany(pair => pair.Value.Brackets ?? []).Select(CleanRuleValue).Select(Normalize)
            .Where(value => value.Length > 0).Distinct().ToArray());

    internal static bool MatchesClassAvailability(IEnumerable<RuleClause>? rules, IReadOnlySet<string> classes,
        IReadOnlySet<string> brackets, IReadOnlyDictionary<string, string[]> classBrackets)
    {
        var restrictions = (rules ?? []).Where(rule => RuleGroups(rule.Field).Any(group => group is "class" or "bracket")).ToArray();
        if (restrictions.Length == 0)
            return true;

        var candidates = classes.Count > 0 ? classes : classBrackets.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
        return candidates.Any(candidate =>
        {
            if (!Allows(restrictions, "class", candidate))
                return false;

            var knownBrackets = classBrackets.GetValueOrDefault(candidate) ?? [];
            if (knownBrackets.Length == 0)
                return MatchesRules(restrictions, "bracket", brackets, requireRestriction: true);

            return knownBrackets.Any(bracket => (brackets.Count == 0 || brackets.Contains(bracket))
                && Allows(restrictions, "bracket", bracket));
        }) || (classes.Count == 0 && restrictions.All(rule => !RuleGroups(rule.Field).Contains("class"))
            && MatchesRules(restrictions, "bracket", brackets, requireRestriction: true));
    }

    internal static bool MatchesRaceAvailability(IEnumerable<RuleClause>? rules, IReadOnlySet<string> selection,
        IReadOnlyDictionary<string, string[]> raceTraits)
        => selection.Count == 0 || selection.Any(race => RuleTreeEvaluator.Evaluate(
            (rules ?? []).Where(rule =>
            {
                var groups = RuleGroups(rule.Field);
                return groups.Length > 0 && groups.All(group => group is "race" or "trait");
            }),
            field => RuleGroup(field) switch
            {
                "race" => [race],
                "trait" => raceTraits.GetValueOrDefault(race) ?? [],
                _ => []
            }, Normalize));

    internal static bool MatchesMiracleSphere(IReadOnlySet<string> selected, string? rawSphere)
    {
        if (selected.Count == 0 || selected.Contains("universal"))
            return true;

        return (rawSphere ?? "").Split('/', StringSplitOptions.TrimEntries).Select(sphere =>
        {
            var token = Normalize(sphere);
            if (token.StartsWith("major", StringComparison.Ordinal) || token.StartsWith("minor", StringComparison.Ordinal))
                token = token[5..];
            return token switch
            {
                "goodlywitchcraft" or "evilwitchcraft" => "witchcraft",
                "forces" => "force",
                "communications" => "communication",
                _ => token
            };
        }).Any(sphere => sphere is "universal" or "universalonly" || selected.Contains(sphere));
    }

    internal static string SourceKey(string? book)
    {
        if (BookDirectory.TryResolve(book, out var asset))
            return asset;
        var normalized = Normalize(book);
        var match = Books.FirstOrDefault(name => normalized.Contains(Normalize(name), StringComparison.Ordinal));
        return match != null && BookDirectory.TryResolve(match, out asset) ? asset : normalized;
    }

    internal static bool MatchesSource(IReadOnlySet<string> selected, string? source)
        => selected.Count == 0 || selected.Contains(SourceKey(source));

    internal static string Moral(string? value)
        => Normalize(value) switch { "goodly" => "good", var token => token };

    internal static bool MatchesRange(FilterSnapshot filters, string name, int value)
    {
        var token = filters.Facet(name).FirstOrDefault();
        return token == null || !SearchRange.TryParse(token, out var range) || range.Contains(value);
    }

    internal static JsonElement Property(JsonElement item, string name)
    {
        if (item.ValueKind == JsonValueKind.Object)
            foreach (var property in item.EnumerateObject())
                if (property.Name.Equals(name, StringComparison.OrdinalIgnoreCase))
                    return property.Value;
        return default;
    }

    internal static string? Text(JsonElement item, string name)
        => Property(item, name) is { ValueKind: JsonValueKind.String } value ? value.GetString() : null;

    internal static IReadOnlyList<RuleClause> ReadRules(JsonElement available)
    {
        if (available.ValueKind == JsonValueKind.String)
        {
            try
            {
                using var document = JsonDocument.Parse(available.GetString() ?? "[]");
                return ReadRules(document.RootElement);
            }
            catch (JsonException) { return []; }
        }

        if (available.ValueKind != JsonValueKind.Array)
            return [];

        return available.EnumerateArray().Select(item =>
        {
            var values = Property(item, "value");
            var op = Property(item, "operator");
            return new RuleClause
            {
                Field = Text(item, "field") ?? "",
                Operator = Enum.TryParse<RuleComparisonOp>(op.ToString(), true, out var operation)
                    ? operation : RuleComparisonOp.In,
                Value = values.ValueKind switch
                {
                    JsonValueKind.Array => values.EnumerateArray().Select(value => value.ToString()).ToList(),
                    JsonValueKind.String => [values.GetString()!],
                    JsonValueKind.Number or JsonValueKind.True or JsonValueKind.False => [values.ToString()],
                    _ => []
                }
            };
        }).Where(rule => rule.IsValid).ToList();
    }
}

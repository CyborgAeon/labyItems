namespace labyItems.Models.Rules;

public sealed record DynamicPowerSelection(
    string StrategyId,
    RuleCatalogueKind Catalogue,
    int Level,
    bool ExactLevel,
    IReadOnlyList<RuleClause> Rules,
    bool RestrictToPath = false)
{
    public bool MatchesLevel(int level)
        => level >= 0 && (ExactLevel ? level == Level : level <= Level);

    public static DynamicPowerSelection? ParseSpellStrategy(string? strategyId)
        => TryParse(strategyId, [], out var selection) && selection?.Catalogue == RuleCatalogueKind.Spell
            ? selection
            : null;

    public static bool TryParse(string? strategyId, IReadOnlyList<RuleClause> rules, out DynamicPowerSelection? selection)
    {
        selection = null;
        var parts = strategyId?.Split(':', 2, StringSplitOptions.TrimEntries);
        if (parts is not { Length: 2 } || !int.TryParse(parts[1], out var level) || level < 0)
            return false;

        if (level == 0 && (parts[0].Equals("UndeadDiscern", StringComparison.OrdinalIgnoreCase)
                           || parts[0].Equals("OpposingFear", StringComparison.OrdinalIgnoreCase)))
        {
            var id = parts[0].Equals("UndeadDiscern", StringComparison.OrdinalIgnoreCase) ? "UndeadDiscern:0" : "OpposingFear:0";
            selection = new(id, RuleCatalogueKind.SystemRule, 0, true, rules);
            return true;
        }

        var (catalogue, exact) = parts[0].ToLowerInvariant() switch
        {
            "spelloflevel" => (RuleCatalogueKind.Spell, true),
            "miracleoflevel" => (RuleCatalogueKind.Miracle, true),
            "evocationoflevel" => (RuleCatalogueKind.Evocation, true),
            "spellupto" or "spell" => (RuleCatalogueKind.Spell, false),
            "miracleupto" => (RuleCatalogueKind.Miracle, false),
            "evocationupto" => (RuleCatalogueKind.Evocation, false),
            _ => (RuleCatalogueKind.Ability, false)
        };
        if (catalogue == RuleCatalogueKind.Ability)
            return false;

        selection = new($"{catalogue}{(exact ? "OfLevel" : "UpTo")}:{level}", catalogue, level, exact, rules);
        return true;
    }
}

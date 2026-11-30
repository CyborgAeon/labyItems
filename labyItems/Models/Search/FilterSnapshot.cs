namespace labyItems.Models.Search;

internal sealed class FilterSnapshot
{
    public HashSet<GlobalSearchKind> Kinds { get; init; } = new();
    public HashSet<string> SpellColours { get; init; } = NewSet();
    public HashSet<string> SpellTiers { get; init; } = NewSet();
    public HashSet<string> MiracleSpheres { get; init; } = NewSet();
    public HashSet<string> MiracleTiers { get; init; } = NewSet();
    public HashSet<string> EvocationFields { get; init; } = NewSet();
    public HashSet<string> EvocationTiers { get; init; } = NewSet();
    public HashSet<string> NeuroTypes { get; init; } = NewSet();
    public HashSet<string> GuildTypes { get; init; } = NewSet();

    private Dictionary<string, HashSet<string>> Facets { get; init; } = new(StringComparer.OrdinalIgnoreCase);

    public static FilterSnapshot Empty() => new();

    private static HashSet<string> NewSet(IEnumerable<string>? source = null)
        => new(source ?? [], StringComparer.OrdinalIgnoreCase);

    public FilterSnapshot Clone() => new()
    {
        Kinds = new HashSet<GlobalSearchKind>(Kinds),
        SpellColours = NewSet(SpellColours),
        SpellTiers = NewSet(SpellTiers),
        MiracleSpheres = NewSet(MiracleSpheres),
        MiracleTiers = NewSet(MiracleTiers),
        EvocationFields = NewSet(EvocationFields),
        EvocationTiers = NewSet(EvocationTiers),
        NeuroTypes = NewSet(NeuroTypes),
        GuildTypes = NewSet(GuildTypes),
        Facets = Facets.ToDictionary(pair => pair.Key, pair => NewSet(pair.Value), StringComparer.OrdinalIgnoreCase)
    };

    public HashSet<string>? GetTokens(string prefix) => prefix switch
    {
        "spell-colour:" => SpellColours,
        "spell-tier:" => SpellTiers,
        "miracle-sphere:" => MiracleSpheres,
        "miracle-tier:" => MiracleTiers,
        "evocation-field:" => EvocationFields,
        "evocation-tier:" => EvocationTiers,
        "neuro-type:" => NeuroTypes,
        "guild-type:" => GuildTypes,
        _ => prefix.StartsWith("facet-", StringComparison.Ordinal) ? GetFacet(prefix) : null
    };

    private HashSet<string> GetFacet(string prefix)
    {
        if (!Facets.TryGetValue(prefix, out var values))
            Facets.Add(prefix, values = NewSet());
        return values;
    }

    private static readonly IReadOnlySet<string> NoTokens = NewSet();

    public IReadOnlySet<string> Facet(string name) => Facets.GetValueOrDefault($"facet-{name}:") ?? NoTokens;

    public void SetRange(string name, SearchRange? range)
    {
        var values = GetFacet($"facet-{name}:");
        values.Clear();
        if (range is { } selected)
            values.Add(selected.ToString());
    }

    public IReadOnlyList<string> ToKeys()
        => Kinds.Select(kind => $"kind:{kind}").Concat(ToFilterSet()).ToList();

    public static FilterSnapshot FromKeys(IEnumerable<string> keys)
    {
        var snapshot = new FilterSnapshot();
        var legacyTables = new List<int>();
        foreach (var key in keys)
        {
            if (key.StartsWith("kind:", StringComparison.Ordinal))
            {
                if (Enum.TryParse<GlobalSearchKind>(key[5..], out var kind))
                    snapshot.Kinds.Add(kind);
                continue;
            }

            var separator = key.IndexOf(':');
            if (separator <= 0 || separator >= key.Length - 1)
                continue;

            var prefix = key[..(separator + 1)];
            var token = key[(separator + 1)..];
            if (prefix == "ability-table:")
            {
                if (int.TryParse(token, out var table) && table >= 0)
                    legacyTables.Add(table);
                continue;
            }

            if (prefix == "miracle-sphere:" && token is "goodlywitchcraft" or "evilwitchcraft")
                token = "witchcraft";
            snapshot.GetTokens(prefix)?.Add(token);
        }

        if (legacyTables.Count > 0 && snapshot.Facet("ability-table").Count == 0)
            snapshot.SetRange("ability-table", new SearchRange(legacyTables.Min(), legacyTables.Max()));

        return snapshot;
    }

    public HashSet<string> ToFilterSet()
    {
        var filters = NewSet();
        filters.UnionWith(SpellColours.Select(token => $"spell-colour:{token}"));
        filters.UnionWith(SpellTiers.Select(token => $"spell-tier:{token}"));
        filters.UnionWith(MiracleSpheres.Select(token => $"miracle-sphere:{token}"));
        filters.UnionWith(MiracleTiers.Select(token => $"miracle-tier:{token}"));
        filters.UnionWith(EvocationFields.Select(token => $"evocation-field:{token}"));
        filters.UnionWith(EvocationTiers.Select(token => $"evocation-tier:{token}"));
        filters.UnionWith(NeuroTypes.Select(token => $"neuro-type:{token}"));
        filters.UnionWith(GuildTypes.Select(token => $"guild-type:{token}"));
        foreach (var (prefix, values) in Facets)
            filters.UnionWith(values.Select(value => prefix + value));
        return filters;
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using labyItems.Models.Enums;
using labyItems.Models.Search;
using SQLite;

namespace labyItems.Services;

/// <summary>
/// Optimized search service that performs filtering at the database level instead of in-memory.
/// Supports pagination, FTS-based searching, and efficient index usage.
/// AOT-safe: Does not use reflection for column mapping - relies on sqlite-net type inference.
/// </summary>
public sealed class OptimizedSearchService
{
    // Query timeout recommendations for MAUI on mobile
    private const int QueryTimeoutMs = 5000;
    private const int DefaultPageSize = 50;

    // Simple search result DTO (AOT-compatible)
    public sealed record SearchResultDto
    {
        public string Id { get; init; } = string.Empty;
        public string LookupKey { get; init; } = string.Empty;
        public string Name { get; init; } = string.Empty;
        public string Description { get; init; } = string.Empty;
        public int Kind { get; init; } // GlobalSearchKind enum value
        public string? ExtraInfo { get; init; }
        public int? Power { get; init; }
        public string? Alignment { get; init; }
        public int? AbilityTable { get; init; }
        public string? DataJson { get; init; }
    }

    public sealed record PaginatedResults
    {
        public IReadOnlyList<SearchResultDto> Results { get; init; } = new List<SearchResultDto>();
        public int TotalCount { get; init; }
        public int PageNumber { get; init; }
        public int PageSize { get; init; }
        public bool HasMore => (PageNumber * PageSize) < TotalCount;
    }

    /// <summary>
    /// Searches all content types at the database level with optional pagination.
    /// </summary>
    public async Task<PaginatedResults> SearchAllAsync(
        string searchText,
        GlobalSearchKind? filterKind = null,
        int pageNumber = 1,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var version = LabyrintheSession.Shared.Version;
        var result = await Task.Run(
            () => PerformSearch(searchText, filterKind, pageNumber, pageSize), cancellationToken);
        LabyrintheSession.Shared.RequireVersion(version);
        return result;
    }

    /// <summary>
    /// Searches a specific kind with optional sub-filters.
    /// </summary>
    public async Task<PaginatedResults> SearchByKindAsync(
        GlobalSearchKind kind,
        string searchText,
        IReadOnlySet<string>? subFilters = null,
        int pageNumber = 1,
        int pageSize = DefaultPageSize,
        CancellationToken cancellationToken = default)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var keys = subFilters ?? new HashSet<string>();
        var filters = FilterSnapshot.FromKeys(keys);
        IReadOnlyDictionary<string, string[]>? classBrackets = null;
        IReadOnlyDictionary<string, PeopleRecord>? races = null;
        if (kind == GlobalSearchKind.Ability && filters.Facet("ability-class").Count > 0)
            classBrackets = SearchFacets.ClassBrackets(await ClassService.GetAllAsync().ConfigureAwait(false));
        if (kind == GlobalSearchKind.Ability && filters.Facet("ability-race").Count > 0)
            races = await PeopleService.GetAllAsync().ConfigureAwait(false);

        session.RequireVersion(version);
        var result = await Task.Run(() => PerformSearchByKind(kind, searchText, keys, filters, classBrackets, races, pageNumber, pageSize),
            cancellationToken).ConfigureAwait(false);
        session.RequireVersion(version);
        return result;
    }

    private PaginatedResults PerformSearch(
        string searchText,
        GlobalSearchKind? filterKind,
        int pageNumber,
        int pageSize)
    {
        try
        {
            var results = new List<SearchResultDto>();
            var normalizedSearch = NormalizeSearchText(searchText);
            var isEmptySearch = string.IsNullOrWhiteSpace(normalizedSearch);

            using var conn = ServiceHelper.OpenReadOnlyConnection();
            conn.BusyTimeout = TimeSpan.FromMilliseconds(QueryTimeoutMs);

            // Build queries based on kind filter
            if (filterKind == null || filterKind == GlobalSearchKind.Ability)
                results.AddRange(SearchAbilities(conn, normalizedSearch, isEmptySearch));

            if (filterKind == null || filterKind == GlobalSearchKind.Spell)
                results.AddRange(SearchSpells(conn, normalizedSearch, isEmptySearch));

            if (filterKind == null || filterKind == GlobalSearchKind.Miracle)
                results.AddRange(SearchMiracles(conn, normalizedSearch, isEmptySearch));

            if (filterKind == null || filterKind == GlobalSearchKind.Evocation)
                results.AddRange(SearchEvocations(conn, normalizedSearch, isEmptySearch));

            if (filterKind == null || filterKind == GlobalSearchKind.Neuronic)
                results.AddRange(SearchNeuronics(conn, normalizedSearch, isEmptySearch));

            // Sort and paginate
            var sorted = SortResults(results.Where(r => PointsAppAccess.CanSeeDefinition(r.DataJson)).ToList());
            var paged = Paginate(sorted, pageNumber, pageSize);

            return new PaginatedResults
            {
                Results = paged,
                TotalCount = sorted.Count,
                PageNumber = pageNumber,
                PageSize = pageSize
            };
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("OptimizedSearch.SearchAll", ex);
            return new PaginatedResults();
        }
    }

    private PaginatedResults PerformSearchByKind(
        GlobalSearchKind kind,
        string searchText,
        IReadOnlySet<string> subFilters,
        FilterSnapshot filters,
        IReadOnlyDictionary<string, string[]>? classBrackets,
        IReadOnlyDictionary<string, PeopleRecord>? races,
        int pageNumber,
        int pageSize)
    {
        try
        {
            var normalizedSearch = NormalizeSearchText(searchText);
            var isEmptySearch = string.IsNullOrWhiteSpace(normalizedSearch);

            using var conn = ServiceHelper.OpenReadOnlyConnection();
            conn.BusyTimeout = TimeSpan.FromMilliseconds(QueryTimeoutMs);

            var results = kind switch
            {
                GlobalSearchKind.Ability => SearchAbilities(conn, normalizedSearch, isEmptySearch),
                GlobalSearchKind.Spell => SearchSpellsWithFilters(conn, normalizedSearch, isEmptySearch, subFilters),
                GlobalSearchKind.Miracle => SearchMiraclesWithFilters(conn, normalizedSearch, isEmptySearch, subFilters),
                GlobalSearchKind.Evocation => SearchEvocationsWithFilters(conn, normalizedSearch, isEmptySearch, subFilters),
                GlobalSearchKind.Neuronic => SearchNeuronicsWithFilters(conn, normalizedSearch, isEmptySearch, subFilters),
                _ => new List<SearchResultDto>()
            };

            results = results.Where(r => PointsAppAccess.CanSeeDefinition(r.DataJson)
                && MatchesFacets(kind, r, filters, classBrackets, races)).ToList();
            var paged = Paginate(results, pageNumber, pageSize);

            return new PaginatedResults
            {
                Results = paged,
                TotalCount = results.Count,
                PageNumber = pageNumber,
                PageSize = pageSize
            };
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("OptimizedSearch.SearchByKind", ex);
            return new PaginatedResults();
        }
    }

    private static bool MatchesFacets(GlobalSearchKind kind, SearchResultDto row, FilterSnapshot filters,
        IReadOnlyDictionary<string, string[]>? classBrackets, IReadOnlyDictionary<string, PeopleRecord>? races)
    {
        if (!SearchFacets.MatchesRange(filters, $"{kind.ToString().ToLowerInvariant()}-power", row.Power ?? 0)
            || kind == GlobalSearchKind.Ability
                && !SearchFacets.MatchesRange(filters, "ability-table", row.AbilityTable ?? 0))
            return false;

        if (kind == GlobalSearchKind.Miracle && filters.Facet("miracle-moral") is { Count: > 0 } morals
            && !morals.Contains(SearchFacets.Moral(row.Alignment)))
            return false;

        var sources = filters.Facet("source");
        var abilityGroups = kind == GlobalSearchKind.Ability
            ? SearchFacets.AvailabilityTitles.Keys.Where(group => filters.Facet($"ability-{group}").Count > 0).ToArray()
            : [];
        if (sources.Count == 0 && abilityGroups.Length == 0)
            return true;

        var fallbackBook = kind switch
        {
            GlobalSearchKind.Spell => "Wizard's Grimoire",
            GlobalSearchKind.Miracle => "Words From Above",
            GlobalSearchKind.Evocation => "Druid's Way",
            GlobalSearchKind.Neuronic => "Oraculum Insight",
            GlobalSearchKind.Ability => "Classes",
            _ => null
        };
        try
        {
            using var document = JsonDocument.Parse(row.DataJson ?? "{}");
            var root = document.RootElement;
            var custom = SearchFacets.Property(root, "ownerAccountKey").ValueKind != JsonValueKind.Undefined
                || SearchFacets.Property(root, "nonStandard").ValueKind == JsonValueKind.True;
            var book = SearchFacets.Text(root, "sourceBook") ?? (custom ? null : fallbackBook);
            if (!SearchFacets.MatchesSource(sources, book))
                return false;

            var rules = SearchFacets.ReadRules(SearchFacets.Property(root, "available"));
            if (!abilityGroups.All(group => SearchFacets.MatchesRules(rules, group, filters.Facet($"ability-{group}"))))
                return false;

            if (classBrackets != null && !filters.Facet("ability-class").Any(candidate =>
                SearchFacets.Allows(rules, "class", candidate)
                && (!classBrackets.TryGetValue(candidate, out var brackets) || brackets.Length == 0 || brackets.Any(bracket =>
                    SearchFacets.Allows(rules, "bracket", bracket)
                    && SearchFacets.Matches(filters.Facet("ability-bracket"), [bracket])))))
                return false;

            return races == null || filters.Facet("ability-race").Any(candidate =>
            {
                var race = races.FirstOrDefault(pair => SearchFacets.Normalize(pair.Key) == candidate).Value;
                return race == null || MatchesRaceAvailability(rules, filters, "people", race.PeopleType)
                    && MatchesRaceAvailability(rules, filters, "trait", race.Tags);
            });
        }
        catch (JsonException)
        {
            return abilityGroups.Length == 0 && SearchFacets.MatchesSource(sources, fallbackBook);
        }
    }

    private static bool MatchesRaceAvailability(IEnumerable<Models.Rules.RuleClause> rules, FilterSnapshot filters,
        string group, IEnumerable<string>? tags)
    {
        var values = (tags ?? []).Select(SearchFacets.Normalize).ToArray();
        var selected = filters.Facet($"ability-{group}");
        if (!SearchFacets.Matches(selected, values))
            return false;

        return RuleTreeEvaluator.Evaluate(rules.Where(rule => SearchFacets.RuleGroups(rule.Field).Length == 1
            && SearchFacets.RuleGroup(rule.Field) == group), _ => values, SearchFacets.Normalize);
    }

    private sealed class MiracleSearchRow
    {
        public string id { get; set; } = "";
        public string name { get; set; } = "";
        public string? description { get; set; }
        [Column("is_advanced")]
        public int isAdvanced { get; set; }
        public string? sphere { get; set; }
        [Column("data_json")]
        public string? dataJson { get; set; }
        public int power { get; set; }
        public string? alignment { get; set; }
    }

    // ===== ABILITY SEARCHES =====

    private List<SearchResultDto> SearchAbilities(SQLiteConnection conn, string searchText, bool isEmptySearch)
    {
        const string query = @"
            SELECT id,
                   idx,
                   COALESCE(NULLIF(TRIM(display_name), ''), idx) AS display_name,
                   description,
                   cost,
                   table_id,
                   data_json
            FROM evolution
            WHERE (@empty = 1) OR
                  LOWER(idx) LIKE @search OR
                  LOWER(COALESCE(display_name, '')) LIKE @search
            ORDER BY COALESCE(NULLIF(TRIM(display_name), ''), idx) COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string index, string displayName, string description, int cost, int tableId, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = BuildAbilityLookupKey(row.tableId, row.index),
                Name = row.displayName,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Ability,
                Power = row.cost,
                ExtraInfo = BuildAbilityExtraInfo(row.tableId, row.cost),
                AbilityTable = row.tableId,
                DataJson = row.dataJson
            });
        }

        return results;
    }

    // ===== SPELL SEARCHES =====

    private List<SearchResultDto> SearchSpells(SQLiteConnection conn, string searchText, bool isEmptySearch)
    {
        const string query = @"
            SELECT id, name, description, is_advanced, colour, level, data_json
            FROM spells
            WHERE (@empty = 1) OR
                  LOWER(name) LIKE @search
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int isAdvanced, string colour, int level, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Spell,
                Power = row.level,
                ExtraInfo = BuildSpellExtraInfo(row.level, row.colour, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    private List<SearchResultDto> SearchSpellsWithFilters(
        SQLiteConnection conn,
        string searchText,
        bool isEmptySearch,
        IReadOnlySet<string> subFilters)
    {
        var colourFilters = ExtractFilters(subFilters, "spell-colour:");
        var tierFilters = ExtractFilters(subFilters, "spell-tier:");

        var whereClause = "1=1";

        if (colourFilters.Count > 0)
        {
            var colours = string.Join(',', colourFilters.Select(f => $"'{f.Replace("'", "''")}'"));
            whereClause += $" AND LOWER(colour) IN ({colours})";
        }

        if (tierFilters.Count > 0)
        {
            var hasAdvanced = tierFilters.Contains("Advanced");
            var hasHandbook = tierFilters.Contains("Handbook");

            if (hasAdvanced && !hasHandbook)
                whereClause += " AND is_advanced = 1";
            else if (hasHandbook && !hasAdvanced)
                whereClause += " AND is_advanced = 0";
            // If both selected, no filter needed
        }

        var query = $@"
            SELECT id, name, description, is_advanced, colour, level, data_json
            FROM spells
            WHERE ({whereClause}) AND
                  ((@empty = 1) OR LOWER(name) LIKE @search)
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int isAdvanced, string colour, int level, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Spell,
                Power = row.level,
                ExtraInfo = BuildSpellExtraInfo(row.level, row.colour, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    // ===== MIRACLE SEARCHES =====

    private List<SearchResultDto> SearchMiracles(SQLiteConnection conn, string searchText, bool isEmptySearch)
    {
        const string query = @"
            SELECT id, name, description, is_advanced, sphere, data_json, power, alignment
            FROM miracles
            WHERE (@empty = 1) OR
                  LOWER(name) LIKE @search
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<MiracleSearchRow>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Miracle,
                Power = row.power,
                Alignment = row.alignment,
                ExtraInfo = BuildMiracleExtraInfo(row.sphere, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    private List<SearchResultDto> SearchMiraclesWithFilters(
        SQLiteConnection conn,
        string searchText,
        bool isEmptySearch,
        IReadOnlySet<string> subFilters)
    {
        var sphereFilters = ExtractFilters(subFilters, "miracle-sphere:");
        var tierFilters = ExtractFilters(subFilters, "miracle-tier:");

        var whereClause = "1=1";

        if (tierFilters.Count > 0)
        {
            var hasAdvanced = tierFilters.Contains("Advanced");
            var hasHandbook = tierFilters.Contains("Handbook");

            if (hasAdvanced && !hasHandbook)
                whereClause += " AND is_advanced = 1";
            else if (hasHandbook && !hasAdvanced)
                whereClause += " AND is_advanced = 0";
        }

        var query = $@"
            SELECT id, name, description, is_advanced, sphere, data_json, power, alignment
            FROM miracles
            WHERE ({whereClause}) AND
                  ((@empty = 1) OR LOWER(name) LIKE @search)
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<MiracleSearchRow>())
        {
            if (!SearchFacets.MatchesMiracleSphere(sphereFilters, row.sphere))
                continue;

            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Miracle,
                Power = row.power,
                Alignment = row.alignment,
                ExtraInfo = BuildMiracleExtraInfo(row.sphere, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    // ===== EVOCATION SEARCHES =====

    private List<SearchResultDto> SearchEvocations(SQLiteConnection conn, string searchText, bool isEmptySearch)
    {
        const string query = @"
            SELECT id, name, description, power, is_advanced, fields_json, data_json
            FROM evocs
            WHERE (@empty = 1) OR
                  LOWER(name) LIKE @search
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int power, int isAdvanced, string fieldsJson, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Evocation,
                Power = row.power,
                ExtraInfo = BuildEvocationExtraInfo(row.power, row.fieldsJson, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    private List<SearchResultDto> SearchEvocationsWithFilters(
        SQLiteConnection conn,
        string searchText,
        bool isEmptySearch,
        IReadOnlySet<string> subFilters)
    {
        var fieldFilters = ExtractFilters(subFilters, "evocation-field:");
        var tierFilters = ExtractFilters(subFilters, "evocation-tier:");

        // For field filters, we'd need to parse fields_json which is out of scope for this optimization
        // Just handle tier for now
        var whereClause = "1=1";

        if (tierFilters.Count > 0)
        {
            var hasAdvanced = tierFilters.Contains("Advanced");
            var hasHandbook = tierFilters.Contains("Handbook");

            if (hasAdvanced && !hasHandbook)
                whereClause += " AND is_advanced = 1";
            else if (hasHandbook && !hasAdvanced)
                whereClause += " AND is_advanced = 0";
        }

        var query = $@"
            SELECT id, name, description, power, is_advanced, fields_json, data_json
            FROM evocs
            WHERE ({whereClause}) AND
                  ((@empty = 1) OR LOWER(name) LIKE @search)
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int power, int isAdvanced, string fieldsJson, string dataJson)>())
        {
            if (fieldFilters.Count > 0 && !MatchesEvocationField(row.fieldsJson, fieldFilters))
                continue;

            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Evocation,
                Power = row.power,
                ExtraInfo = BuildEvocationExtraInfo(row.power, row.fieldsJson, row.isAdvanced == 1),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    private static bool MatchesEvocationField(string? fieldsJson, HashSet<string> fieldTokens)
    {
        // Tolerates singular/plural differences (e.g. "forest" vs "forests").
        foreach (var field in ParseStringArray(fieldsJson))
        {
            var normalized = new string(field.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());
            foreach (var token in fieldTokens)
            {
                if (normalized.StartsWith(token, StringComparison.Ordinal) || token.StartsWith(normalized, StringComparison.Ordinal))
                    return true;
            }
        }

        return false;
    }

    // ===== NEURONIC SEARCHES =====

    private List<SearchResultDto> SearchNeuronics(SQLiteConnection conn, string searchText, bool isEmptySearch)
    {
        if (!TableExists(conn, "neuronics"))
            return new List<SearchResultDto>();

        const string query = @"
            SELECT id, name, description, power, type, data_json
            FROM neuronics
            WHERE (@empty = 1) OR
                  LOWER(name) LIKE @search
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int power, string type, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Neuronic,
                Power = row.power,
                ExtraInfo = BuildNeuronicExtraInfo(row.power, row.type),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    private List<SearchResultDto> SearchNeuronicsWithFilters(
        SQLiteConnection conn,
        string searchText,
        bool isEmptySearch,
        IReadOnlySet<string> subFilters)
    {
        if (!TableExists(conn, "neuronics"))
            return new List<SearchResultDto>();

        var typeFilters = ExtractFilters(subFilters, "neuro-type:");
        var whereClause = "1=1";

        if (typeFilters.Count > 0)
        {
            var types = string.Join(',', typeFilters.Select(f => $"'{f.Replace("'", "''")}'"));
            whereClause += $" AND LOWER(type) IN ({types})";
        }

        var query = $@"
            SELECT id, name, description, power, type, data_json
            FROM neuronics
            WHERE ({whereClause}) AND
                  ((@empty = 1) OR LOWER(name) LIKE @search)
            ORDER BY name COLLATE NOCASE
            LIMIT 5000";

        var cmd = conn.CreateCommand(query, QueryTimeoutMs);
        cmd.Bind("@empty", isEmptySearch ? 1 : 0);
        cmd.Bind("@search", $"%{searchText}%");

        var results = new List<SearchResultDto>();
        foreach (var row in cmd.ExecuteQuery<(string id, string name, string description, int power, string type, string dataJson)>())
        {
            results.Add(new SearchResultDto
            {
                Id = row.id,
                LookupKey = row.name,
                Name = row.name,
                Description = row.description ?? string.Empty,
                Kind = (int)GlobalSearchKind.Neuronic,
                Power = row.power,
                ExtraInfo = BuildNeuronicExtraInfo(row.power, row.type),
                DataJson = row.dataJson
            });
        }

        return results;
    }

    // ===== HELPER METHODS =====

    private static string NormalizeSearchText(string text)
    {
        return (text ?? string.Empty).Trim().ToLowerInvariant();
    }

    private static string BuildAbilityLookupKey(int tableId, string name)
        => $"{tableId}|{(name ?? string.Empty).Trim().ToLowerInvariant()}";

    private static string BuildAbilityExtraInfo(int tableId, int cost)
        => $"Table {tableId} - Cost {Math.Max(0, cost)}";

    private static string BuildSpellExtraInfo(int level, string? colour, bool isAdvanced)
    {
        var parts = new List<string> { $"Level {Math.Max(0, level)}" };
        var colourText = (colour ?? string.Empty).Trim();
        if (colourText.Length > 0)
            parts.Add(colourText);
        if (isAdvanced)
            parts.Add("Advanced");
        return string.Join(" - ", parts);
    }

    private static string BuildMiracleExtraInfo(string? sphere, bool isAdvanced)
    {
        var parts = new List<string>();
        var sphereText = (sphere ?? string.Empty).Trim();
        if (sphereText.Length > 0)
            parts.Add(sphereText);
        if (isAdvanced)
            parts.Add("Advanced");
        return string.Join(" - ", parts);
    }

    private static string BuildEvocationExtraInfo(int power, string? fieldsJson, bool isAdvanced)
    {
        var parts = new List<string> { $"{Math.Max(0, power)} EP" };
        var fields = ParseStringArray(fieldsJson);
        if (fields.Count > 0)
            parts.Add(string.Join(", ", fields));
        if (isAdvanced)
            parts.Add("Advanced");
        return string.Join(" - ", parts);
    }

    private static string BuildNeuronicExtraInfo(int power, string? type)
    {
        var parts = new List<string> { $"{Math.Max(0, power)} TBLP" };
        var typeText = (type ?? string.Empty).Trim();
        if (typeText.Length > 0 && !typeText.Equals("None", StringComparison.OrdinalIgnoreCase))
            parts.Add(typeText);

        return string.Join(" - ", parts);
    }

    private static IReadOnlyList<string> ParseStringArray(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return Array.Empty<string>();

        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != System.Text.Json.JsonValueKind.Array)
                return Array.Empty<string>();

            return doc.RootElement
                .EnumerateArray()
                .Where(item => item.ValueKind == System.Text.Json.JsonValueKind.String)
                .Select(item => (item.GetString() ?? string.Empty).Trim())
                .Where(item => item.Length > 0)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
        }
        catch
        {
            return Array.Empty<string>();
        }
    }

    private static List<SearchResultDto> SortResults(List<SearchResultDto> results)
    {
        return results
            .OrderBy(r => r.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(r => r.Kind)
            .ToList();
    }

    private static List<SearchResultDto> Paginate(List<SearchResultDto> results, int pageNumber, int pageSize)
    {
        var skip = (pageNumber - 1) * pageSize;
        return results
            .Skip(Math.Max(0, skip))
            .Take(Math.Max(1, pageSize))
            .ToList();
    }

    private static HashSet<string> ExtractFilters(IReadOnlySet<string> filters, string prefix)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var filter in filters)
        {
            if (filter.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
            {
                var token = filter[prefix.Length..];
                if (token.Length > 0)
                    result.Add(token);
            }
        }
        return result;
    }

    private static bool TableExists(SQLiteConnection conn, string tableName)
    {
        var cmd = conn.CreateCommand(
            "SELECT COUNT(1) FROM sqlite_master WHERE type = 'table' AND name = @tableName",
            QueryTimeoutMs);
        cmd.Bind("@tableName", tableName);
        var count = cmd.ExecuteScalar<int>();
        return count > 0;
    }
}

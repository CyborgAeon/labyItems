using System.Text.Json;
using labyItems.Models.Search;

namespace labyItems.Services;

/// <summary>Device-wide default filters for each menu search; contains no account data.</summary>
public static class GlobalSearchFilterDefaults
{
    private static string PreferenceKey(GlobalSearchKind kind) => $"labyrinthe.search-filter-defaults.v1.{kind}";

    public static IReadOnlyList<string>? Load(GlobalSearchKind kind)
    {
        var json = Preferences.Default.Get(PreferenceKey(kind), string.Empty);
        if (json.Length == 0)
            return null;

        try { return JsonSerializer.Deserialize<List<string>>(json); }
        catch (JsonException) { return null; }
    }

    public static void Save(GlobalSearchKind kind, IReadOnlyList<string> keys)
        => Preferences.Default.Set(PreferenceKey(kind), JsonSerializer.Serialize(keys));

    public static void Clear(GlobalSearchKind kind) => Preferences.Default.Remove(PreferenceKey(kind));
}

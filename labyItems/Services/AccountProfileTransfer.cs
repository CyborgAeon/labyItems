using System.Text.Json;
using labyItems.Models.NonStandard;
using labyItems.Models.Profile;

namespace labyItems.Services;

/// <summary>Exports the signed-in member's saved data and merges an export from another device back in.</summary>
public static class AccountProfileTransfer
{
    public const string FormatName = "labyrinthe-profile";
    public const int CurrentVersion = 1;
    public const long MaxImportBytes = 20 * 1024 * 1024;

    private static readonly JsonSerializerOptions Options = new()
    {
        WriteIndented = true,
        Converters = { new System.Text.Json.Serialization.JsonStringEnumConverter() }
    };

    public static bool CanTransfer => PointsAppAccess.CurrentOwnerKey != null;

    public static async Task<string> ExportAsync()
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var owner = RequireOwner();

        var export = new ProfileExport
        {
            Format = FormatName,
            Version = CurrentVersion,
            AccountKey = owner,
            ExportedUtc = DateTimeOffset.UtcNow,
            Characters = LiteDbService.ExportCharacterRows(),
            Items = LiteDbService.ExportItemRows()
        };

        foreach (var entry in (await NonStandardContentService.GetWalletEntriesAsync()).Where(entry => entry.EntityType != NonStandardEntityType.AppReference))
        {
            export.PointsApps.Add(new ProfilePointsApp
            {
                EntityType = entry.EntityType,
                Name = entry.Name,
                DataJson = entry.DataJson,
                UpdatedAtUtc = entry.UpdatedAtUtc,
                LifeScales = NonStandardContentService.GetLifeScales(entry.EntityType, entry.Name).ToList()
            });
        }

        session.RequireVersion(version);
        return JsonSerializer.Serialize(export, Options);
    }

    public static async Task<ProfileImportResult> ImportAsync(string json)
    {
        var session = LabyrintheSession.Shared;
        var version = session.Version;
        var owner = RequireOwner();

        ProfileExport? export;
        try { export = JsonSerializer.Deserialize<ProfileExport>(json, Options); }
        catch (JsonException) { throw new InvalidOperationException("This file is not a valid profile export."); }

        if (export == null || export.Format != FormatName)
            throw new InvalidOperationException("This file is not a profile export.");
        if (export.Version > CurrentVersion)
            throw new InvalidOperationException("This export was made by a newer version of the app. Update the app and try again.");
        if (!string.Equals(export.AccountKey, owner, StringComparison.Ordinal))
            throw new InvalidOperationException("This export belongs to a different account. Sign in to that account to import it.");

        var characters = LiteDbService.ImportCharacterRows(export.Characters.Select(Normalize));
        var items = LiteDbService.ImportItemRows(export.Items.Select(Normalize));
        var unchanged = characters.Skipped + items.Skipped;

        var local = new Dictionary<(NonStandardEntityType, string), DateTimeOffset>();
        foreach (var entry in (await NonStandardContentService.GetWalletEntriesAsync()).Where(entry => entry.EntityType != NonStandardEntityType.AppReference))
            local[(entry.EntityType, entry.Name.ToLowerInvariant())] = entry.UpdatedAtUtc;
        var imported = 0;
        var failures = new List<string>();
        foreach (var app in export.PointsApps)
        {
            session.RequireVersion(version);
            if (local.TryGetValue((app.EntityType, app.Name.Trim().ToLowerInvariant()), out var localUpdated)
                && app.UpdatedAtUtc <= localUpdated)
            {
                unchanged++;
                continue;
            }

            try
            {
                await NonStandardContentService.SaveAsync(BuildRequest(owner, app));
                imported++;
            }
            catch (Exception ex)
            {
                failures.Add($"{app.Name}: {ex.Message}");
            }
        }

        return new ProfileImportResult(characters.Added, characters.Updated, items.Added, imported, unchanged, failures);
    }

    private static string RequireOwner()
        => PointsAppAccess.CurrentOwnerKey
            ?? throw new InvalidOperationException("Sign in with a member account to export or import profile data.");

    private static NonStandardSaveRequest BuildRequest(string owner, ProfilePointsApp app)
    {
        var request = new NonStandardSaveRequest
        {
            OwnerAccountKey = owner,
            EntityType = app.EntityType,
            Name = app.Name,
            DataJson = app.DataJson
        };

        if (app.EntityType == NonStandardEntityType.CharacterClass)
        {
            request.LifeScaleAssignments = app.LifeScales
                .Select(scale => new NonStandardLifeScaleAssignment { RaceName = scale.Race, ClassName = scale.Class, Points = scale.Points })
                .ToList();
        }
        else if (app.EntityType == NonStandardEntityType.CharacterRace)
        {
            request.RaceLifeScaleEntries = app.LifeScales
                .Select(scale => new RaceLifeScaleClassEntry { ClassName = scale.Class, Points = scale.Points })
                .ToList();
        }

        return request;
    }

    private static IReadOnlyDictionary<string, object?> Normalize(Dictionary<string, object?> row)
        => row.ToDictionary(pair => pair.Key, pair => Normalize(pair.Value), StringComparer.OrdinalIgnoreCase);

    private static object? Normalize(object? value)
    {
        if (value is not JsonElement element)
            return value;

        return element.ValueKind switch
        {
            JsonValueKind.String => element.GetString(),
            JsonValueKind.Number => element.TryGetInt64(out var integer) ? integer : element.GetDouble(),
            JsonValueKind.True => 1L,
            JsonValueKind.False => 0L,
            _ => null
        };
    }
}

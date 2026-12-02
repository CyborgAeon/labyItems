using labyItems.Models.Documents;
using labyItems.Models.NonStandard;
using labyItems.Models.Profile;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Data.Sqlite;

namespace labyItems.Services;

public static class NonStandardContentService
{
    private const int NgramSize = 3;

    private static readonly JsonSerializerOptions PrettyJson = new()
    {
        WriteIndented = true
    };

    public static async Task<IReadOnlyList<NonStandardTemplate>> GetTemplatesAsync(NonStandardEntityType entityType)
    {
        return entityType switch
        {
            NonStandardEntityType.CharacterClass => await GetClassTemplatesAsync(),
            NonStandardEntityType.CharacterRace => await GetRaceTemplatesAsync(),
            NonStandardEntityType.Ability => await GetAbilityTemplatesAsync(),
            NonStandardEntityType.Miracle => await GetMiracleTemplatesAsync(),
            NonStandardEntityType.Spell => await GetSpellTemplatesAsync(),
            NonStandardEntityType.Evocation => await GetEvocationTemplatesAsync(),
            NonStandardEntityType.Neuronic => await GetNeuronicTemplatesAsync(),
            _ => Array.Empty<NonStandardTemplate>()
        };
    }

    public static async Task<IReadOnlyList<NonStandardFieldAlternative>> GetFieldAlternativesAsync(
        NonStandardEntityType entityType,
        string fieldName)
    {
        var normalizedField = NormalizeFieldKey(fieldName);
        if (normalizedField.Length == 0)
            return Array.Empty<NonStandardFieldAlternative>();

        var templates = await GetTemplatesAsync(entityType);
        var options = new List<NonStandardFieldAlternative>();
        foreach (var template in templates)
        {
            if (!TryGetObject(template.Json, out var root))
                continue;

            if (!TryGetProperty(root, normalizedField, out var property))
                continue;

            var rawValue = property.Value.GetRawText();
            var preview = BuildValuePreview(property.Value);
            options.Add(new NonStandardFieldAlternative(
                SourceName: template.Name,
                ValueJson: rawValue,
                DisplayText: $"{template.Name}: {preview}"));
        }

        return options
            .OrderBy(o => o.SourceName, StringComparer.OrdinalIgnoreCase)
            .ThenBy(o => o.DisplayText, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    public static async Task<IReadOnlyList<NonStandardFieldAlternative>> GetArrayEntryAlternativesAsync(
        NonStandardEntityType entityType,
        string fieldName)
    {
        var normalizedField = NormalizeFieldKey(fieldName);
        if (normalizedField.Length == 0)
            return Array.Empty<NonStandardFieldAlternative>();

        var templates = await GetTemplatesAsync(entityType);
        var unique = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        foreach (var template in templates)
        {
            if (!TryGetObject(template.Json, out var root))
                continue;

            if (!TryGetProperty(root, normalizedField, out var property)
                || property.Value.ValueKind != JsonValueKind.Array)
            {
                continue;
            }

            foreach (var entry in property.Value.EnumerateArray())
            {
                if (entry.ValueKind != JsonValueKind.String)
                    continue;

                var text = (entry.GetString() ?? string.Empty).Trim();
                if (text.Length == 0)
                    continue;

                if (!unique.ContainsKey(text))
                    unique[text] = template.Name;
            }
        }

        return unique
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => new NonStandardFieldAlternative(
                SourceName: kvp.Value,
                ValueJson: JsonSerializer.Serialize(new[] { kvp.Key }),
                DisplayText: $"{kvp.Key} ({kvp.Value})"))
            .ToList();
    }

    public static Task SaveAsync(NonStandardSaveRequest request)
    {
        _ = PointsAppAccess.RequireDatabase();
        using var accountWrite = AccountDataAccess.BeginWrite();
        if (request == null)
            throw new ArgumentNullException(nameof(request));
        var owner = PointsAppAccess.RequireOwner(request.OwnerAccountKey);

        var requestedName = (request.Name ?? string.Empty).Trim();
        if (requestedName.Length == 0)
            throw new InvalidOperationException("Name is required.");

        var dbPath = PointsAppAccess.RequireDatabase();
        if (string.IsNullOrWhiteSpace(dbPath))
            throw new InvalidOperationException("Database path is unavailable.");

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();

        EnsureTables(conn);
        var existing = request.ExistingEntry;
        JsonObject? previous = null;
        if (existing != null)
        {
            if (existing.EntityType != request.EntityType || existing.EntityType == NonStandardEntityType.AppReference)
                throw new InvalidOperationException("The saved app type does not match this editor.");

            previous = RequireStoredApp(conn, existing);
            var table = GetWalletTable(existing.EntityType);
            var nameColumn = existing.EntityType == NonStandardEntityType.Ability ? "idx" : "name";
            if (!string.Equals(existing.Name, requestedName, StringComparison.OrdinalIgnoreCase)
                && HasOtherNamedApp(conn, null, table, nameColumn, requestedName, existing.Id))
                throw new InvalidOperationException("An app or rules entry already uses that name.");
        }

        var saveName = existing == null && request.EntityType == NonStandardEntityType.CharacterClass
            ? ResolveClassNameForSave(conn, requestedName)
            : requestedName;

        request.Name = saveName;
        var payload = BuildPayload(request.EntityType, saveName, request.DataJson);
        if (previous != null && request.EntityType is not (NonStandardEntityType.CharacterClass or NonStandardEntityType.CharacterRace))
        {
            foreach (var field in payload)
                previous[field.Key] = field.Value?.DeepClone();
            payload = previous;
        }

        foreach (var key in payload.Select(pair => pair.Key).Where(key => key.Equals("ownerAccountKey", StringComparison.OrdinalIgnoreCase)).ToList())
            payload.Remove(key);
        payload["ownerAccountKey"] = owner;
        AppendAssignmentMetadata(payload, request);

        Execute(conn, "BEGIN IMMEDIATE;");
        if (existing != null && !string.Equals(existing.Name, saveName, StringComparison.Ordinal))
            RenameAppAssociations(conn, existing, saveName);

        switch (request.EntityType)
        {
            case NonStandardEntityType.CharacterClass:
                UpsertClass(conn, saveName, payload, existing?.Id);
                SaveLifeScaleForClass(conn, saveName, request);
                break;
            case NonStandardEntityType.CharacterRace:
                UpsertRace(conn, saveName, payload, existing?.Id);
                SaveLifeScaleForRace(conn, saveName, request);
                break;
            case NonStandardEntityType.Ability:
                UpsertAbility(conn, saveName, payload, existing?.Id);
                break;
            case NonStandardEntityType.Miracle:
                UpsertMiracle(conn, saveName, payload, existing?.Id);
                break;
            case NonStandardEntityType.Spell:
                UpsertSpell(conn, saveName, payload, existing?.Id);
                break;
            case NonStandardEntityType.Evocation:
                UpsertEvocation(conn, saveName, payload, existing?.Id);
                break;
            case NonStandardEntityType.Neuronic:
                UpsertNeuronic(conn, saveName, payload, existing?.Id);
                break;
            default:
                throw new InvalidOperationException($"Unsupported entity type: {request.EntityType}");
        }

        Execute(conn, "COMMIT;");
        InvalidateAppCache(request.EntityType);
        return Task.CompletedTask;
    }

    public static Task<IReadOnlyList<NonStandardWalletEntry>> GetWalletEntriesAsync()
    {
        if (PointsAppAccess.CurrentOwnerKey == null)
            return Task.FromResult<IReadOnlyList<NonStandardWalletEntry>>(Array.Empty<NonStandardWalletEntry>());
        using var accountRead = AccountDataAccess.Workspace?.BeginRead();
        var dbPath = PointsAppAccess.RequireDatabase();
        if (string.IsNullOrWhiteSpace(dbPath))
            return Task.FromResult<IReadOnlyList<NonStandardWalletEntry>>(Array.Empty<NonStandardWalletEntry>());

        var entries = new List<NonStandardWalletEntry>();
        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();

        AppendWalletEntries(conn, entries, NonStandardEntityType.CharacterClass, "classes", "name");
        AppendWalletEntries(conn, entries, NonStandardEntityType.CharacterRace, "races", "name");
        AppendWalletEntries(conn, entries, NonStandardEntityType.Ability, "evolution", "idx");
        AppendWalletEntries(conn, entries, NonStandardEntityType.Miracle, "miracles", "name");
        AppendWalletEntries(conn, entries, NonStandardEntityType.Spell, "spells", "name");
        AppendWalletEntries(conn, entries, NonStandardEntityType.Evocation, "evocs", "name");
        AppendWalletEntries(conn, entries, NonStandardEntityType.Neuronic, "neuronics", "name");

        AppendAppReferences(conn, entries);

        var owner = PointsAppAccess.CurrentOwnerKey!;
        var photoKeys = ReadAppPhotoKeys(conn);
        var ordered = entries.Where(entry => PointsAppAccess.CanSeeDefinition(entry.DataJson))
            .Select(entry => entry with
            {
                OwnerAccountKey = owner,
                HasPhoto = photoKeys.Contains((entry.EntityType, entry.DocumentKey.ToUpperInvariant()))
            })
            .OrderBy(entry => entry.EntityType)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();

        return Task.FromResult<IReadOnlyList<NonStandardWalletEntry>>(ordered);
    }

    private static HashSet<(NonStandardEntityType, string)> ReadAppPhotoKeys(SqliteConnection conn)
    {
        var keys = new HashSet<(NonStandardEntityType, string)>();
        if (ResolveColumnName(conn, "non_standard_documents", "file_kind") == null)
            return keys;

        using var command = conn.CreateCommand();
        command.CommandText = "SELECT DISTINCT entity_type, entity_name FROM non_standard_documents WHERE file_kind='Image';";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            if (Enum.TryParse<NonStandardEntityType>(reader.GetString(0), out var type))
                keys.Add((type, reader.GetString(1).ToUpperInvariant()));
        }
        return keys;
    }

    public static Task SaveAppReferenceAsync(
        string name,
        bool isCampaignContinuity,
        DocumentReferenceCapture attachment,
        string expectedOwnerKey)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        PointsAppAccess.RequireOwner(expectedOwnerKey);
        name = name.Trim();
        if (name.Length == 0)
            throw new InvalidOperationException("App name is required.");

        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        EnsureTables(conn);
        using var transaction = conn.BeginTransaction();
        var id = Guid.NewGuid().ToString("N");
        ExecuteInTransaction(conn, transaction,
            "INSERT INTO app_references (id, name, category, updated_at) VALUES ($id, $name, $category, $now);",
            ("$id", id), ("$name", name),
            ("$category", isCampaignContinuity ? "Campaign continuity app" : "Points app"),
            ("$now", DateTimeOffset.UtcNow.ToString("o")));
        InsertDocumentLink(conn, transaction, NonStandardEntityType.AppReference, id, name, attachment);
        transaction.Commit();
        return Task.CompletedTask;
    }

    public static Task AssignAppAsync(NonStandardWalletEntry entry, string characterId)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);

        var character = LiteDbService.GetCharacterById(characterId)
            ?? throw new InvalidOperationException("This character is no longer in your wallet.");
        var table = GetWalletTable(entry.EntityType);

        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        var payload = RequireStoredApp(conn, entry);

        var previousId = ReadString(payload, "assignedCharacterId");
        if (!string.IsNullOrWhiteSpace(previousId)
            && !string.Equals(previousId, character.Id, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(previousId, entry.AssignedCharacterId, StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidOperationException("This app's assignment changed. Reopen the character's Apps view and try again.");
        }

        AppendAssignmentMetadata(payload, new NonStandardSaveRequest
        {
            AssignedCharacterId = character.Id,
            AssignedCharacterName = character.Name,
            AssignedCharacterPlayerName = character.PlayerName
        });
        Execute(conn, $"UPDATE {table} SET data_json=$json, updated_at=$now WHERE id=$id;",
            ("$json", payload.ToJsonString()), ("$now", DateTimeOffset.UtcNow.ToString("o")), ("$id", entry.Id));
        return Task.CompletedTask;
    }

    private static JsonObject RequireStoredApp(SqliteConnection conn, NonStandardWalletEntry entry)
    {
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        var table = GetWalletTable(entry.EntityType);
        var nameColumn = entry.EntityType == NonStandardEntityType.Ability ? "idx" : "name";
        using var read = conn.CreateCommand();
        read.CommandText = $"SELECT data_json FROM {table} WHERE id=$id AND trim({nameColumn})=$name;";
        read.Parameters.AddWithValue("$id", entry.Id);
        read.Parameters.AddWithValue("$name", entry.Name);
        var stored = read.ExecuteScalar();
        var json = stored as string ?? "{}";
        if (stored == null || !PointsAppAccess.CanSeeDefinition(json)
            || (entry.EntityType != NonStandardEntityType.AppReference && !TryParseNonStandardFlag(json))
            || !TryParseObject(json, out var payload))
        {
            throw new InvalidOperationException("This saved app is no longer available.");
        }

        return payload;
    }

    internal static T ReadSavedDefinition<T>(NonStandardWalletEntry entry, JsonSerializerOptions? options = null)
    {
        using var accountRead = AccountDataAccess.Workspace?.BeginRead();
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        var payload = RequireStoredApp(conn, entry);
        if (entry.EntityType is NonStandardEntityType.Spell or NonStandardEntityType.Miracle or NonStandardEntityType.Evocation)
        {
            var isAdvanced = ReadBool(payload, "isAdvanced", "IsAdvanced", "is_advanced");
            payload["isAdvanced"] = isAdvanced;
            if (entry.EntityType == NonStandardEntityType.Spell && payload.ContainsKey("IsAdvanced"))
                payload["IsAdvanced"] = isAdvanced;
        }
        if (entry.EntityType is NonStandardEntityType.Spell or NonStandardEntityType.Miracle
            or NonStandardEntityType.Evocation or NonStandardEntityType.Neuronic)
        {
            payload["name"] = entry.Name;
            payload["nonStandard"] = true;
            payload["NonStandard"] = true;
        }

        return payload.Deserialize<T>(options) ?? throw new InvalidOperationException("This app has no saved definition.");
    }

    public static Task DeleteAppAsync(NonStandardWalletEntry entry)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        RequireStoredApp(conn, entry);
        EnsureTables(conn);

        var table = GetWalletTable(entry.EntityType);
        var nameColumn = entry.EntityType == NonStandardEntityType.Ability ? "idx" : "name";
        var ngramTable = entry.EntityType switch
        {
            NonStandardEntityType.Ability => "evolution_ngrams",
            NonStandardEntityType.Evocation => "evoc_ngrams",
            _ => null
        };
        var ngramColumn = ngramTable == null ? null : ResolveColumnName(conn, ngramTable,
            entry.EntityType == NonStandardEntityType.Ability ? "evolution_id" : "evoc_id");

        var hasEvocationFts = entry.EntityType == NonStandardEntityType.Evocation
            && ResolveColumnName(conn, "evocs_fts_map", "evoc_id") != null
            && ResolveColumnName(conn, "evocs_fts", "name") != null;

        using var transaction = conn.BeginTransaction();
        if (entry.EntityType == NonStandardEntityType.AppReference
            || !HasOtherNamedApp(conn, transaction, table, nameColumn, entry.Name, entry.Id))
        {
            ExecuteInTransaction(conn, transaction,
                "DELETE FROM non_standard_documents WHERE entity_type=$type AND entity_name=$name COLLATE NOCASE;",
                ("$type", entry.EntityType.ToString()), ("$name", entry.DocumentKey));
            if (entry.EntityType is NonStandardEntityType.CharacterClass or NonStandardEntityType.CharacterRace)
            {
                var column = entry.EntityType == NonStandardEntityType.CharacterClass ? "\"class\"" : "race";
                ExecuteInTransaction(conn, transaction, $"DELETE FROM lifescales WHERE {column}=$name COLLATE NOCASE;",
                    ("$name", entry.Name));
            }
        }

        if (ngramTable != null && ngramColumn != null)
            ExecuteInTransaction(conn, transaction, $"DELETE FROM {ngramTable} WHERE {ngramColumn}=$id;", ("$id", entry.Id));

        if (hasEvocationFts)
        {
            ExecuteInTransaction(conn, transaction,
                "DELETE FROM evocs_fts WHERE rowid IN (SELECT fts_rowid FROM evocs_fts_map WHERE evoc_id=$id);", ("$id", entry.Id));
            ExecuteInTransaction(conn, transaction, "DELETE FROM evocs_fts_map WHERE evoc_id=$id;", ("$id", entry.Id));
        }
        ExecuteInTransaction(conn, transaction, $"DELETE FROM {table} WHERE id=$id;", ("$id", entry.Id));
        transaction.Commit();
        InvalidateAppCache(entry.EntityType);
        return Task.CompletedTask;
    }

    private static bool HasOtherNamedApp(SqliteConnection conn, SqliteTransaction? transaction,
        string table, string nameColumn, string name, string id)
    {
        using var command = conn.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = $"SELECT 1 FROM {table} WHERE {nameColumn}=$name COLLATE NOCASE AND id<>$id LIMIT 1;";
        command.Parameters.AddWithValue("$name", name);
        command.Parameters.AddWithValue("$id", id);
        return command.ExecuteScalar() != null;
    }

    private static void RenameAppAssociations(SqliteConnection conn, NonStandardWalletEntry entry, string name)
    {
        var table = GetWalletTable(entry.EntityType);
        var column = entry.EntityType == NonStandardEntityType.Ability ? "idx" : "name";
        if (HasOtherNamedApp(conn, null, table, column, entry.Name, entry.Id))
            return;

        Execute(conn, "UPDATE non_standard_documents SET entity_name=$name WHERE entity_type=$type AND entity_name=$old COLLATE NOCASE;",
            ("$name", name), ("$type", entry.EntityType.ToString()), ("$old", entry.Name));
        if (entry.EntityType is NonStandardEntityType.CharacterClass or NonStandardEntityType.CharacterRace)
        {
            var scaleColumn = entry.EntityType == NonStandardEntityType.CharacterClass ? "\"class\"" : "race";
            Execute(conn, $"UPDATE lifescales SET {scaleColumn}=$name WHERE {scaleColumn}=$old COLLATE NOCASE;",
                ("$name", name), ("$old", entry.Name));
        }
    }

    private static void InvalidateAppCache(NonStandardEntityType type)
    {
        switch (type)
        {
            case NonStandardEntityType.CharacterClass: ClassService.InvalidateCache(); LifeScalesService.InvalidateCache(); break;
            case NonStandardEntityType.CharacterRace: PeopleService.InvalidateCache(); LifeScalesService.InvalidateCache(); break;
            case NonStandardEntityType.Ability: EvolutionService.InvalidateCache(); break;
            case NonStandardEntityType.Spell: SpellService.InvalidateCache(); break;
            case NonStandardEntityType.Miracle: MiracleService.InvalidateCache(); break;
            case NonStandardEntityType.Evocation: DruidEvocationService.InvalidateCache(); break;
            case NonStandardEntityType.Neuronic: NeuronicService.InvalidateCache(); break;
        }
    }

    private static string GetWalletTable(NonStandardEntityType entityType)
        => entityType switch
        {
            NonStandardEntityType.CharacterClass => "classes",
            NonStandardEntityType.CharacterRace => "races",
            NonStandardEntityType.Ability => "evolution",
            NonStandardEntityType.Miracle => "miracles",
            NonStandardEntityType.Spell => "spells",
            NonStandardEntityType.Evocation => "evocs",
            NonStandardEntityType.Neuronic => "neuronics",
            NonStandardEntityType.AppReference => "app_references",
            _ => throw new InvalidOperationException("Unsupported app type.")
        };

    private static void AppendAppReferences(SqliteConnection conn, ICollection<NonStandardWalletEntry> entries)
    {
        using var command = conn.CreateCommand();
        command.CommandText = "SELECT 1 FROM sqlite_master WHERE type='table' AND name='app_references';";
        if (command.ExecuteScalar() == null)
            return;

        command.CommandText = "SELECT id, name, category, data_json, updated_at FROM app_references;";
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            var json = reader.IsDBNull(3) ? "{}" : reader.GetString(3);
            entries.Add(WithAssignment(new NonStandardWalletEntry(
                NonStandardEntityType.AppReference, reader.GetString(1), json, reader.GetString(2))
            {
                Id = Convert.ToString(reader.GetValue(0)) ?? string.Empty,
                UpdatedAtUtc = ParseTimestamp(reader.GetString(4))
            }));
        }
    }

    private static NonStandardWalletEntry WithAssignment(NonStandardWalletEntry entry)
        => TryParseObject(entry.DataJson, out var payload)
            ? entry with
            {
                AssignedCharacterId = ReadString(payload, "assignedCharacterId"),
                AssignedCharacterName = ReadString(payload, "assignedCharacterName")
            }
            : entry;

    public static IReadOnlyList<ProfileLifeScale> GetLifeScales(NonStandardEntityType entityType, string name)
    {
        if (entityType is not (NonStandardEntityType.CharacterClass or NonStandardEntityType.CharacterRace))
            return [];

        using var accountRead = AccountDataAccess.Workspace?.BeginRead();
        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        EnsureTables(conn);

        using var cmd = conn.CreateCommand();
        var column = entityType == NonStandardEntityType.CharacterClass ? "\"class\"" : "race";
        cmd.CommandText = $"SELECT race, \"class\", body, loc FROM lifescales WHERE lower({column}) = lower($name) ORDER BY race, \"class\", idx;";
        cmd.Parameters.AddWithValue("$name", name);

        var scales = new List<ProfileLifeScale>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var race = reader.GetString(0);
            var className = reader.GetString(1);
            var scale = scales.FirstOrDefault(s => s.Race == race && s.Class == className);
            if (scale == null)
                scales.Add(scale = new ProfileLifeScale(race, className, []));
            scale.Points.Add(new LifeScalePoint(reader.GetInt32(2), reader.GetInt32(3)));
        }

        return scales;
    }

    public static Task<IReadOnlyList<NonStandardDocumentLink>> GetDocumentLinksAsync(
        NonStandardEntityType entityType,
        string entityName)
    {
        var owner = PointsAppAccess.CurrentOwnerKey;
        if (owner == null) return Task.FromResult<IReadOnlyList<NonStandardDocumentLink>>(Array.Empty<NonStandardDocumentLink>());
        using var accountRead = AccountDataAccess.Workspace?.BeginRead();
        var normalizedEntityName = (entityName ?? string.Empty).Trim();
        if (normalizedEntityName.Length == 0)
            return Task.FromResult<IReadOnlyList<NonStandardDocumentLink>>(Array.Empty<NonStandardDocumentLink>());

        var dbPath = PointsAppAccess.RequireDatabase();
        if (string.IsNullOrWhiteSpace(dbPath))
            return Task.FromResult<IReadOnlyList<NonStandardDocumentLink>>(Array.Empty<NonStandardDocumentLink>());

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        EnsureTables(conn);

        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            @"SELECT id, entity_name, display_name, file_path, file_kind, content_type, storage_kind, persistent_reference, source_uri, access_reference, updated_at
FROM non_standard_documents
WHERE entity_type=$entityType AND lower(entity_name)=lower($entityName)
ORDER BY lower(display_name), updated_at DESC;";
        cmd.Parameters.AddWithValue("$entityType", entityType.ToString());
        cmd.Parameters.AddWithValue("$entityName", normalizedEntityName);

        var links = new List<NonStandardDocumentLink>();
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            var id = reader.IsDBNull(0) ? Guid.NewGuid().ToString("N") : reader.GetString(0);
            var storedEntityName = reader.IsDBNull(1) ? normalizedEntityName : reader.GetString(1);
            var displayName = reader.IsDBNull(2) ? string.Empty : reader.GetString(2);
            var filePath = reader.IsDBNull(3) ? string.Empty : reader.GetString(3);
            var fileKind = reader.IsDBNull(4) ? "Document" : reader.GetString(4);
            var contentType = reader.IsDBNull(5) ? null : reader.GetString(5);
            var storageKind = reader.IsDBNull(6) ? DocumentReferenceKinds.LegacyPath : reader.GetString(6);
            var persistentReference = reader.IsDBNull(7) ? filePath : reader.GetString(7);
            var sourceUri = reader.IsDBNull(8) ? null : reader.GetString(8);
            var accessReference = reader.IsDBNull(9) ? null : reader.GetString(9);
            var updatedAtRaw = reader.IsDBNull(10) ? string.Empty : reader.GetString(10);

            links.Add(new NonStandardDocumentLink(
                Id: id,
                EntityType: entityType,
                EntityName: storedEntityName,
                DisplayName: displayName,
                FilePath: filePath,
                FileKind: fileKind,
                ContentType: contentType,
                StorageKind: string.IsNullOrWhiteSpace(storageKind) ? DocumentReferenceKinds.LegacyPath : storageKind,
                PersistentReference: string.IsNullOrWhiteSpace(persistentReference) ? filePath : persistentReference,
                SourceUri: sourceUri,
                AccessReference: accessReference,
                UpdatedAtUtc: ParseTimestamp(updatedAtRaw)) { OwnerAccountKey = owner });
        }

        return Task.FromResult<IReadOnlyList<NonStandardDocumentLink>>(links);
    }

    public static Task SaveDocumentLinkAsync(
        NonStandardEntityType entityType,
        string entityName,
        string displayName,
        DocumentReferenceCapture documentReference,
        string expectedOwnerKey,
        NonStandardWalletEntry? entry = null)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        PointsAppAccess.RequireOwner(expectedOwnerKey);
        using var conn = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        conn.Open();
        EnsureTables(conn);
        if (entry != null)
        {
            if (entry.EntityType != entityType || entry.DocumentKey != entityName)
                throw new InvalidOperationException("The attachment belongs to a different app.");
            RequireStoredApp(conn, entry);
        }

        InsertDocumentLink(conn, null, entityType, entityName, displayName, documentReference);
        return Task.CompletedTask;
    }

    public static DocumentReferenceCapture CreateWebLink(string address)
    {
        if (!Uri.TryCreate(address.Trim(), UriKind.Absolute, out var uri)
            || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp)
            || string.IsNullOrEmpty(uri.Host))
        {
            throw new InvalidOperationException("Enter a complete web link starting with https:// or http://.");
        }

        return new DocumentReferenceCapture(
            DocumentReferenceKinds.WebLink, uri.AbsoluteUri, uri.AbsoluteUri, null, uri.AbsoluteUri, null, null);
    }

    private static void InsertDocumentLink(
        SqliteConnection conn,
        SqliteTransaction? transaction,
        NonStandardEntityType entityType,
        string entityName,
        string displayName,
        DocumentReferenceCapture documentReference)
    {
        var normalizedEntityName = (entityName ?? string.Empty).Trim();
        var normalizedDisplayName = (displayName ?? string.Empty).Trim();
        var normalizedFilePath = (documentReference.DisplayPath ?? documentReference.FileName ?? string.Empty).Trim();
        var normalizedPersistentReference = (documentReference.PersistentReference ?? string.Empty).Trim();
        var normalizedStorageKind = (documentReference.StorageKind ?? string.Empty).Trim();
        if (normalizedEntityName.Length == 0)
            throw new InvalidOperationException("A creation must have a name before documents can be attached.");
        if (normalizedDisplayName.Length == 0)
            throw new InvalidOperationException("Document name is required.");
        if (normalizedPersistentReference.Length == 0)
            throw new InvalidOperationException("A persistent document reference is required.");
        if (normalizedStorageKind.Length == 0)
            throw new InvalidOperationException("A document storage kind is required.");

        if (normalizedStorageKind == DocumentReferenceKinds.WebLink)
            normalizedPersistentReference = CreateWebLink(normalizedPersistentReference).PersistentReference;

        var now = DateTimeOffset.UtcNow.ToString("o");
        ExecuteInTransaction(conn, transaction,
            @"INSERT INTO non_standard_documents
(id, entity_type, entity_name, display_name, file_path, file_kind, content_type, storage_kind, persistent_reference, source_uri, access_reference, created_at, updated_at)
VALUES ($id, $entityType, $entityName, $displayName, $filePath, $fileKind, $contentType, $storageKind, $persistentReference, $sourceUri, $accessReference, $createdAt, $updatedAt);",
            ("$id", Guid.NewGuid().ToString("N")),
            ("$entityType", entityType.ToString()),
            ("$entityName", normalizedEntityName),
            ("$displayName", normalizedDisplayName),
            ("$filePath", normalizedFilePath),
            ("$fileKind", normalizedStorageKind == DocumentReferenceKinds.WebLink
                ? "Web link"
                : normalizedStorageKind == DocumentReferenceKinds.EmbeddedAppPhoto
                    ? "Image"
                    : DetermineDocumentKind(documentReference.ContentType, normalizedFilePath)),
            ("$contentType", string.IsNullOrWhiteSpace(documentReference.ContentType) ? DBNull.Value : documentReference.ContentType),
            ("$storageKind", normalizedStorageKind),
            ("$persistentReference", normalizedPersistentReference),
            ("$sourceUri", string.IsNullOrWhiteSpace(documentReference.SourceUri) ? DBNull.Value : documentReference.SourceUri),
            ("$accessReference", string.IsNullOrWhiteSpace(documentReference.AccessReference) ? DBNull.Value : documentReference.AccessReference),
            ("$createdAt", now),
            ("$updatedAt", now));
    }

    public static bool CanAccessDocument(NonStandardDocumentLink document)
    {
        if (PointsAppAccess.CurrentOwnerKey is not { } owner || document.OwnerAccountKey != owner) return false;
        using var accountRead = AccountDataAccess.Workspace!.BeginRead();
        using var connection = new SqliteConnection($"Data Source={PointsAppAccess.RequireDatabase()};Pooling=False");
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name='non_standard_documents'";
        if (Convert.ToInt32(command.ExecuteScalar()) == 0) return false;
        command.CommandText = "SELECT storage_kind, persistent_reference, file_path, source_uri, access_reference, content_type FROM non_standard_documents WHERE id=$id AND entity_type=$type AND entity_name=$name";
        command.Parameters.AddWithValue("$id", document.Id);
        command.Parameters.AddWithValue("$type", document.EntityType.ToString());
        command.Parameters.AddWithValue("$name", document.EntityName);
        using var reader = command.ExecuteReader();
        if (!reader.Read()) return false;
        string? Value(int column) => reader.IsDBNull(column) ? null : reader.GetString(column);
        var kind = Value(0);
        var reference = Value(1);
        var path = Value(2) ?? string.Empty;
        return document.OwnerAccountKey == AccountDataAccess.Workspace.RequireMemberKey()
            && (string.IsNullOrWhiteSpace(kind) ? DocumentReferenceKinds.LegacyPath : kind) == document.StorageKind
            && (string.IsNullOrWhiteSpace(reference) ? path : reference) == document.PersistentReference
            && path == document.FilePath && Value(3) == document.SourceUri
            && Value(4) == document.AccessReference && Value(5) == document.ContentType;
    }
    public static void RequireDocumentAccess(NonStandardDocumentLink document)
    {
        if (!CanAccessDocument(document))
            throw new InvalidOperationException("Sign in to the member account that owns this linked document.");
    }

    public static Task DeleteDocumentLinkAsync(string id)
    {
        _ = PointsAppAccess.RequireDatabase();
        using var accountWrite = AccountDataAccess.BeginWrite();
        var normalizedId = (id ?? string.Empty).Trim();
        if (normalizedId.Length == 0)
            return Task.CompletedTask;

        var dbPath = PointsAppAccess.RequireDatabase();
        if (string.IsNullOrWhiteSpace(dbPath))
            return Task.CompletedTask;

        using var conn = new SqliteConnection($"Data Source={dbPath};Pooling=False");
        conn.Open();
        EnsureTables(conn);
        Execute(conn, "DELETE FROM non_standard_documents WHERE id=$id;", ("$id", normalizedId));
        return Task.CompletedTask;
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetClassTemplatesAsync()
    {
        var all = await ClassService.GetAllAsync();
        return all
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => new NonStandardTemplate(
                Name: kvp.Key,
                Json: BuildClassTemplateJson(kvp.Value),
                Subtitle: kvp.Value.NonStandard ? "Non-standard" : "Standard"))
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetRaceTemplatesAsync()
    {
        var all = await PeopleService.GetAllAsync();
        return all
            .OrderBy(kvp => kvp.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kvp => new NonStandardTemplate(
                Name: kvp.Key,
                Json: JsonSerializer.Serialize(kvp.Value, PrettyJson),
                Subtitle: kvp.Value.NonStandard ? "Non-standard" : "Standard"))
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetAbilityTemplatesAsync()
    {
        var all = await EvolutionService.GetAllAbilitiesAsync();
        return all
            .OrderBy(a => a.Table)
            .ThenBy(a => a.Index, StringComparer.OrdinalIgnoreCase)
            .Select(a =>
            {
                var model = new JsonObject
                {
                    ["index"] = a.Index,
                    ["displayName"] = string.IsNullOrWhiteSpace(a.DisplayName) ? a.Index : a.DisplayName,
                    ["desc"] = a.Description,
                    ["cost"] = a.Cost,
                    ["table"] = a.Table,
                    ["canBuyMultiple"] = a.CanBuyMultiple,
                    ["preReqs"] = JsonSerializer.SerializeToNode(a.PreReqs) ?? new JsonArray(),
                    ["nonStandard"] = a.IsNonStandard,
                    ["NonStandard"] = a.IsNonStandard
                };

                if (!string.IsNullOrWhiteSpace(a.Available))
                    model["available"] = ParseNodeOrString(a.Available);

                if (a.MaxAvailable is { } max && max > 0)
                    model["maxAvailable"] = max;

                return new NonStandardTemplate(
                    Name: string.IsNullOrWhiteSpace(a.DisplayName) ? a.Index : a.DisplayName,
                    Json: model.ToJsonString(PrettyJson),
                    Subtitle: a.IsNonStandard ? "Non-standard" : $"Table {a.Table}");
            })
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetSpellTemplatesAsync()
    {
        var all = await SpellService.GetAllAsync();
        return all
            .OrderBy(s => s.level)
            .ThenBy(s => s.name, StringComparer.OrdinalIgnoreCase)
            .Select(s => new NonStandardTemplate(
                Name: s.name,
                Json: JsonSerializer.Serialize(s, PrettyJson),
                Subtitle: s.nonStandard ? "Non-standard" : $"Lvl {Math.Max(0, s.level)}"))
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetMiracleTemplatesAsync()
    {
        var all = await MiracleService.GetAllAsync();
        return all
            .OrderBy(m => m.power)
            .ThenBy(m => m.name, StringComparer.OrdinalIgnoreCase)
            .Select(m => new NonStandardTemplate(
                Name: m.name,
                Json: JsonSerializer.Serialize(m, PrettyJson),
                Subtitle: m.nonStandard ? "Non-standard" : $"Power {Math.Max(0, m.power)}"))
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetEvocationTemplatesAsync()
    {
        var all = await DruidEvocationService.GetAllAsync();
        return all
            .OrderBy(e => e.power)
            .ThenBy(e => e.name, StringComparer.OrdinalIgnoreCase)
            .Select(e => new NonStandardTemplate(
                Name: e.name,
                Json: JsonSerializer.Serialize(e, PrettyJson),
                Subtitle: e.nonStandard ? "Non-standard" : $"{Math.Max(0, e.power)} EP"))
            .ToList();
    }

    private static async Task<IReadOnlyList<NonStandardTemplate>> GetNeuronicTemplatesAsync()
    {
        var all = await NeuronicService.GetAllAsync();
        return all.OrderBy(n => n.power).ThenBy(n => n.name, StringComparer.OrdinalIgnoreCase)
            .Select(n => new NonStandardTemplate(n.name, JsonSerializer.Serialize(n, PrettyJson),
                $"{NeuronicService.FormatType(n.Type)} · {Math.Max(0, n.power)} TBLP"))
            .ToList();
    }

    private static JsonObject BuildPayload(NonStandardEntityType entityType, string name, string rawJson)
    {
        if (!TryParseObject(rawJson, out var payload))
            throw new InvalidOperationException("Payload JSON must be a valid JSON object.");

        payload["nonStandard"] = true;
        payload["NonStandard"] = true;
        payload["is_default"] = 0;

        switch (entityType)
        {
            case NonStandardEntityType.Ability:
                payload["index"] = name;
                break;
            case NonStandardEntityType.Spell:
            case NonStandardEntityType.Miracle:
            case NonStandardEntityType.Evocation:
            case NonStandardEntityType.Neuronic:
                payload["name"] = name;
                break;
        }

        return payload;
    }

    private static void AppendAssignmentMetadata(JsonObject payload, NonStandardSaveRequest request)
    {
        var id = (request.AssignedCharacterId ?? string.Empty).Trim();
        var name = (request.AssignedCharacterName ?? string.Empty).Trim();
        var player = (request.AssignedCharacterPlayerName ?? string.Empty).Trim();

        if (id.Length == 0 && name.Length == 0 && player.Length == 0)
            return;

        payload["assignedCharacterId"] = id;
        payload["assignedCharacterName"] = name;
        payload["assignedCharacterPlayerName"] = player;
    }

    private static string BuildClassTemplateJson(CharacterClassRecord record)
    {
        var model = new JsonObject
        {
            ["Brackets"] = JsonSerializer.SerializeToNode(record.Brackets) ?? new JsonArray(),
            ["Levels"] = JsonSerializer.SerializeToNode(record.Levels) ?? new JsonObject(),
            ["Max AC"] = ReadJsonElementNode(record.MaxAC) ?? 0,
            ["CasterLevel"] = record.CasterLevel ?? 8,
            ["nonStandard"] = record.NonStandard,
            ["NonStandard"] = record.NonStandard
        };

        if (record.BuyAs is { Count: > 0 })
            model["Buy as"] = JsonSerializer.SerializeToNode(record.BuyAs);

        if (record.Powerbase is { Count: > 0 })
            model["Powerbase"] = JsonSerializer.SerializeToNode(record.Powerbase);

        if (record.PowerCalculations is { Count: > 0 })
            model["PowerCalculations"] = JsonSerializer.SerializeToNode(record.PowerCalculations);

        if (record.AlignmentRule != null)
            model["alignmentRule"] = JsonSerializer.SerializeToNode(record.AlignmentRule);

        if (record.GuildOverrides != null)
            model["GuildOverrides"] = JsonSerializer.SerializeToNode(record.GuildOverrides);

        if (record.Armour != null)
            model["Armour"] = JsonSerializer.SerializeToNode(record.Armour);

        var powerPerLevel = ReadJsonElementNode(record.PowerPerLevel);
        if (powerPerLevel != null)
            model["PowerPerLevel"] = powerPerLevel;

        return model.ToJsonString(PrettyJson);
    }

    private static void AppendWalletEntries(
        SqliteConnection conn,
        ICollection<NonStandardWalletEntry> destination,
        NonStandardEntityType entityType,
        string table,
        string nameColumn)
    {
        try
        {
            var updatedColumn = ResolveColumnName(conn, table, "updated_at");
            using var cmd = conn.CreateCommand();
            cmd.CommandText = updatedColumn == null
                ? $"SELECT {nameColumn}, data_json, NULL, id FROM {table};"
                : $"SELECT {nameColumn}, data_json, {updatedColumn}, id FROM {table};";
            using var reader = cmd.ExecuteReader();
            while (reader.Read())
            {
                var name = reader.IsDBNull(0) ? string.Empty : reader.GetString(0);
                var dataJson = reader.IsDBNull(1) ? "{}" : reader.GetString(1);
                var updatedAt = updatedColumn == null || reader.FieldCount < 3 || reader.IsDBNull(2)
                    ? DateTimeOffset.UtcNow
                    : ParseTimestamp(reader.GetString(2));
                var trimmedName = (name ?? string.Empty).Trim();
                if (trimmedName.Length == 0)
                    continue;

                if (!TryParseNonStandardFlag(dataJson))
                    continue;

                destination.Add(WithAssignment(new NonStandardWalletEntry(
                    EntityType: entityType,
                    Name: trimmedName,
                    DataJson: dataJson,
                    Subtitle: $"{FormatEntityLabel(entityType)} • Non-standard")
                {
                    Id = Convert.ToString(reader.GetValue(3)) ?? string.Empty,
                    UpdatedAtUtc = updatedAt
                }));
            }
        }
        catch
        {
            // The wallet is best-effort: skip missing/legacy tables.
        }
    }

    private static string ResolveClassNameForSave(SqliteConnection conn, string requestedName)
    {
        var existingId = FindIdByName(conn, "classes", requestedName);
        if (existingId == null)
            return requestedName;

        if (TryIsExistingClassNonStandard(conn, requestedName))
            return requestedName;

        var baseName = $"(NS) {requestedName}";
        if (FindIdByName(conn, "classes", baseName) == null)
            return baseName;

        var suffix = 2;
        while (true)
        {
            var candidate = $"{baseName} ({suffix})";
            if (FindIdByName(conn, "classes", candidate) == null)
                return candidate;

            suffix++;
        }
    }

    private static bool TryIsExistingClassNonStandard(SqliteConnection conn, string className)
    {
        try
        {
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT data_json FROM classes WHERE lower(name)=lower($name) LIMIT 1;";
            cmd.Parameters.AddWithValue("$name", className);
            var scalar = cmd.ExecuteScalar();
            var json = scalar?.ToString() ?? string.Empty;
            return TryParseNonStandardFlag(json);
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseNonStandardFlag(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            foreach (var property in doc.RootElement.EnumerateObject())
            {
                var key = NormalizeFieldKey(property.Name);
                if (!string.Equals(key, NormalizeFieldKey("nonStandard"), StringComparison.OrdinalIgnoreCase))
                    continue;

                if (property.Value.ValueKind == JsonValueKind.True)
                    return true;

                if (property.Value.ValueKind == JsonValueKind.Number
                    && property.Value.TryGetInt32(out var numeric))
                {
                    return numeric != 0;
                }

                if (property.Value.ValueKind == JsonValueKind.String)
                {
                    var text = (property.Value.GetString() ?? string.Empty).Trim();
                    if (bool.TryParse(text, out var boolValue))
                        return boolValue;
                    if (int.TryParse(text, out var intValue))
                        return intValue != 0;
                }
            }
        }
        catch
        {
            return false;
        }

        return false;
    }

    private static string FormatEntityLabel(NonStandardEntityType entityType)
    {
        return entityType switch
        {
            NonStandardEntityType.CharacterClass => "Class",
            NonStandardEntityType.CharacterRace => "Race",
            NonStandardEntityType.Ability => "Ability",
            NonStandardEntityType.Spell => "Spell",
            NonStandardEntityType.Miracle => "Miracle",
            NonStandardEntityType.Evocation => "Evocation",
            NonStandardEntityType.Neuronic => "Neuronic",
            _ => entityType.ToString()
        };
    }

    private static DateTimeOffset ParseTimestamp(string? rawValue)
    {
        if (DateTimeOffset.TryParse(rawValue, out var parsed))
            return parsed;

        return DateTimeOffset.UtcNow;
    }

    private static string DetermineDocumentKind(string? contentType, string filePath)
    {
        var normalizedContentType = (contentType ?? string.Empty).Trim().ToLowerInvariant();
        if (normalizedContentType.StartsWith("image/"))
            return "Image";

        if (normalizedContentType.Contains("pdf"))
            return "PDF";

        var extension = Path.GetExtension(filePath ?? string.Empty).Trim().ToLowerInvariant();
        return extension switch
        {
            ".png" or ".jpg" or ".jpeg" or ".gif" or ".webp" or ".bmp" => "Image",
            ".pdf" => "PDF",
            _ => "Document"
        };
    }

    private static void SaveLifeScaleForClass(SqliteConnection conn, string className, NonStandardSaveRequest request)
    {
        var assignments = NormalizeClassLifeScaleAssignments(request);
        if (assignments.Count == 0)
            throw new InvalidOperationException("A race must be selected for class life-scale mapping.");

        Execute(conn,
            "DELETE FROM lifescales WHERE lower(\"class\")=lower($class);",
            ("$class", className));

        foreach (var assignment in assignments)
            UpsertLifeScale(conn, assignment.RaceName, className, assignment.Points);
    }

    private static void SaveLifeScaleForRace(SqliteConnection conn, string raceName, NonStandardSaveRequest request)
    {
        var entries = NormalizeRaceLifeScaleEntries(request);
        if (entries.Count == 0)
            throw new InvalidOperationException("At least one class must be selected for race life-scale mapping.");

        Execute(conn,
            "DELETE FROM lifescales WHERE lower(race)=lower($race);",
            ("$race", raceName));

        foreach (var (className, points) in entries)
            UpsertLifeScale(conn, raceName, className, points);
    }

    private static List<(string ClassName, IReadOnlyList<LifeScalePoint> Points)> NormalizeRaceLifeScaleEntries(
        NonStandardSaveRequest request)
    {
        var normalized = new Dictionary<string, IReadOnlyList<LifeScalePoint>>(StringComparer.OrdinalIgnoreCase);

        var entries = request.RaceLifeScaleEntries ?? Array.Empty<RaceLifeScaleClassEntry>();
        foreach (var entry in entries)
        {
            if (entry == null)
                continue;

            var className = (entry.ClassName ?? string.Empty).Trim();
            if (className.Length == 0)
                continue;

            var points = NormalizeLifeScalePoints(entry.Points);
            normalized[className] = points;
        }

        if (normalized.Count > 0)
        {
            return normalized
                .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
                .Select(e => (e.Key, e.Value))
                .ToList();
        }

        // Fallback to legacy single-class
        var legacyClass = (request.LifeScaleClassName ?? string.Empty).Trim();
        if (legacyClass.Length > 0)
            normalized[legacyClass] = NormalizeLifeScalePoints(request.LifeScalePoints);

        return normalized
            .OrderBy(e => e.Key, StringComparer.OrdinalIgnoreCase)
            .Select(e => (e.Key, e.Value))
            .ToList();
    }

    private static List<LifeScalePoint> NormalizeLifeScalePoints(IReadOnlyList<LifeScalePoint>? points)
    {
        var normalized = (points ?? Array.Empty<LifeScalePoint>())
            .Select(p => new LifeScalePoint(Math.Max(0, p.Body), Math.Max(0, p.Loc)))
            .ToList();

        if (normalized.Count < 8)
            throw new InvalidOperationException("Life-scale must include 8 levels.");

        return normalized;
    }

    private static List<(string RaceName, IReadOnlyList<LifeScalePoint> Points)> NormalizeClassLifeScaleAssignments(
        NonStandardSaveRequest request)
    {
        var normalized = new Dictionary<string, IReadOnlyList<LifeScalePoint>>(StringComparer.OrdinalIgnoreCase);
        var requestedAssignments = request.LifeScaleAssignments ?? Array.Empty<NonStandardLifeScaleAssignment>();

        foreach (var assignment in requestedAssignments)
        {
            if (assignment == null)
                continue;

            var raceName = (assignment.RaceName ?? string.Empty).Trim();
            if (raceName.Length == 0)
                continue;

            var points = NormalizeLifeScalePoints(assignment.Points);
            normalized[raceName] = points;
        }

        if (normalized.Count > 0)
        {
            return normalized
                .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
                .Select(entry => (entry.Key, entry.Value))
                .ToList();
        }

        var fallbackRace = (request.LifeScaleRaceName ?? string.Empty).Trim();
        if (fallbackRace.Length > 0)
            normalized[fallbackRace] = NormalizeLifeScalePoints(request.LifeScalePoints);

        return normalized
            .OrderBy(entry => entry.Key, StringComparer.OrdinalIgnoreCase)
            .Select(entry => (entry.Key, entry.Value))
            .ToList();
    }

    private static void UpsertLifeScale(SqliteConnection conn, string raceName, string className, IReadOnlyList<LifeScalePoint> points)
    {
        Execute(conn,
            "DELETE FROM lifescales WHERE lower(race)=lower($race) AND lower(\"class\")=lower($class);",
            ("$race", raceName),
            ("$class", className));

        for (var index = 0; index < points.Count; index++)
        {
            var point = points[index];
            Execute(conn,
                "INSERT INTO lifescales (race, \"class\", idx, body, loc) VALUES ($race, $class, $idx, $body, $loc);",
                ("$race", raceName),
                ("$class", className),
                ("$idx", index + 1),
                ("$body", point.Body),
                ("$loc", point.Loc));
        }
    }

    private static string SerializeWithSavedAssignment(SqliteConnection conn, string table, string id, JsonObject payload)
    {
        if (string.IsNullOrWhiteSpace(ReadString(payload, "assignedCharacterId")))
        {
            using var command = conn.CreateCommand();
            command.CommandText = $"SELECT data_json FROM {table} WHERE id=$id;";
            command.Parameters.AddWithValue("$id", id);
            if (command.ExecuteScalar() is string previous
                && TryParseObject(previous, out var saved)
                && PointsAppAccess.CanSeeDefinition(previous))
            {
                AppendAssignmentMetadata(payload, new NonStandardSaveRequest
                {
                    AssignedCharacterId = ReadString(saved, "assignedCharacterId"),
                    AssignedCharacterName = ReadString(saved, "assignedCharacterName"),
                    AssignedCharacterPlayerName = ReadString(saved, "assignedCharacterPlayerName")
                });
            }
        }

        return payload.ToJsonString();
    }

    private static void UpsertClass(SqliteConnection conn, string name, JsonObject payload, string? existingId)
    {
        var id = existingId ?? FindIdByName(conn, "classes", name) ?? Guid.NewGuid().ToString();
        var now = DateTime.UtcNow.ToString("o");
        var json = SerializeWithSavedAssignment(conn, "classes", id, payload);

        if (ExistsById(conn, "classes", id))
        {
            Execute(conn,
                "UPDATE classes SET name=$name, name_lower=$lower, data_json=$data, updated_at=$updated WHERE id=$id;",
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$data", json),
                ("$updated", now),
                ("$id", id));
            return;
        }

        Execute(conn,
            "INSERT INTO classes (id, name, name_lower, data_json, created_at, updated_at) VALUES ($id, $name, $lower, $data, $created, $updated);",
            ("$id", id),
            ("$name", name),
            ("$lower", name.ToLowerInvariant()),
            ("$data", json),
            ("$created", now),
            ("$updated", now));
    }

    private static void UpsertRace(SqliteConnection conn, string name, JsonObject payload, string? existingId)
    {
        var id = existingId ?? FindIdByName(conn, "races", name) ?? Guid.NewGuid().ToString();
        var now = DateTime.UtcNow.ToString("o");
        var json = SerializeWithSavedAssignment(conn, "races", id, payload);

        if (ExistsById(conn, "races", id))
        {
            Execute(conn,
                "UPDATE races SET name=$name, name_lower=$lower, data_json=$data, updated_at=$updated WHERE id=$id;",
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$data", json),
                ("$updated", now),
                ("$id", id));
            return;
        }

        Execute(conn,
            "INSERT INTO races (id, name, name_lower, data_json, created_at, updated_at) VALUES ($id, $name, $lower, $data, $created, $updated);",
            ("$id", id),
            ("$name", name),
            ("$lower", name.ToLowerInvariant()),
            ("$data", json),
            ("$created", now),
            ("$updated", now));
    }

    private static void UpsertAbility(SqliteConnection conn, string defaultName, JsonObject payload, string? existingId)
    {
        var index = ReadString(payload, "index", "idx", "name");
        if (index.Length == 0)
            index = defaultName;

        var table = ReadInt(payload, 1, "table", "table_id");
        var description = ReadString(payload, "desc", "description");
        var cost = ReadInt(payload, 0, "cost");
        var canBuyMultiple = ReadBool(payload, "canBuyMultiple", "can_buy_multiple") ? 1 : 0;
        var available = ReadNode(payload, "available")?.ToJsonString() ?? string.Empty;
        if (ReadNode(payload, "available") is JsonValue availableValue
            && availableValue.TryGetValue<string>(out var availableText))
        {
            available = availableText ?? string.Empty;
        }

        var preReqs = ReadNode(payload, "preReqs", "prereqs", "preReq")?.ToJsonString() ?? "[]";
        var now = DateTime.UtcNow.ToString("o");
        var id = existingId ?? FindAbilityId(conn, index, table) ?? Guid.NewGuid().ToString();
        var dataJson = SerializeWithSavedAssignment(conn, "evolution", id, payload);

        if (ExistsById(conn, "evolution", id))
        {
            Execute(conn,
                @"UPDATE evolution
SET idx=$idx,
    idx_lower=$lower,
    description=$description,
    cost=$cost,
    available=$available,
    table_id=$table,
    can_buy_multiple=$multi,
    prereqs_json=$prereqs,
    data_json=$data,
    is_default=0,
    updated_at=$updated
WHERE id=$id;",
                ("$idx", index),
                ("$lower", index.ToLowerInvariant()),
                ("$description", description),
                ("$cost", cost),
                ("$available", available),
                ("$table", table),
                ("$multi", canBuyMultiple),
                ("$prereqs", preReqs),
                ("$data", dataJson),
                ("$updated", now),
                ("$id", id));
        }
        else
        {
            Execute(conn,
                @"INSERT INTO evolution
(id, idx, idx_lower, description, cost, available, table_id, can_buy_multiple, prereqs_json, data_json, is_default, created_at, updated_at)
VALUES ($id, $idx, $lower, $description, $cost, $available, $table, $multi, $prereqs, $data, 0, $created, $updated);",
                ("$id", id),
                ("$idx", index),
                ("$lower", index.ToLowerInvariant()),
                ("$description", description),
                ("$cost", cost),
                ("$available", available),
                ("$table", table),
                ("$multi", canBuyMultiple),
                ("$prereqs", preReqs),
                ("$data", dataJson),
                ("$created", now),
                ("$updated", now));
        }

        ReplaceNgramRows(conn, "evolution_ngrams", "evolution_id", id, index);
    }

    private static void UpsertSpell(SqliteConnection conn, string defaultName, JsonObject payload, string? existingId)
    {
        var name = ReadString(payload, "name");
        if (name.Length == 0)
            name = defaultName;

        var level = ReadInt(payload, 0, "level");
        var colour = ReadString(payload, "colour");
        var range = ReadString(payload, "range");
        var duration = ReadString(payload, "duration");
        var verbal = ReadString(payload, "verbal");
        var description = ReadString(payload, "description");
        var isAdvanced = ReadBool(payload, "isAdvanced", "is_advanced") ? 1 : 0;
        var now = DateTime.UtcNow.ToString("o");
        var id = existingId ?? FindIdByName(conn, "spells", name) ?? Guid.NewGuid().ToString();
        var dataJson = SerializeWithSavedAssignment(conn, "spells", id, payload);
        if (ExistsById(conn, "spells", id))
        {
            Execute(conn,
                @"UPDATE spells
SET name=$name,
    name_lower=$lower,
    level=$level,
    colour=$colour,
    range=$range,
    duration=$duration,
    verbal=$verbal,
    description=$description,
    is_advanced=$isAdvanced,
    data_json=$data,
    updated_at=$updated
WHERE id=$id;",
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$level", level),
                ("$colour", colour),
                ("$range", range),
                ("$duration", duration),
                ("$verbal", verbal),
                ("$description", description),
                ("$isAdvanced", isAdvanced),
                ("$data", dataJson),
                ("$updated", now),
                ("$id", id));
            return;
        }

        Execute(conn,
            @"INSERT INTO spells
(id, name, name_lower, level, colour, range, duration, verbal, description, is_advanced, data_json, created_at, updated_at)
VALUES ($id, $name, $lower, $level, $colour, $range, $duration, $verbal, $description, $isAdvanced, $data, $created, $updated);",
            ("$id", id),
            ("$name", name),
            ("$lower", name.ToLowerInvariant()),
            ("$level", level),
            ("$colour", colour),
            ("$range", range),
            ("$duration", duration),
            ("$verbal", verbal),
            ("$description", description),
            ("$isAdvanced", isAdvanced),
            ("$data", dataJson),
            ("$created", now),
            ("$updated", now));
    }

    private static void UpsertMiracle(SqliteConnection conn, string defaultName, JsonObject payload, string? existingId)
    {
        var name = ReadString(payload, "name");
        if (name.Length == 0)
            name = defaultName;

        var power = ReadInt(payload, 0, "power");
        var sphere = ReadString(payload, "sphere");
        var alignment = ReadString(payload, "alignment");
        var description = ReadString(payload, "description");
        var isAdvanced = ReadBool(payload, "isAdvanced", "is_advanced") ? 1 : 0;
        var now = DateTime.UtcNow.ToString("o");
        var id = existingId ?? FindIdByName(conn, "miracles", name) ?? Guid.NewGuid().ToString();
        var dataJson = SerializeWithSavedAssignment(conn, "miracles", id, payload);
        if (ExistsById(conn, "miracles", id))
        {
            Execute(conn,
                @"UPDATE miracles
SET name=$name,
    name_lower=$lower,
    power=$power,
    sphere=$sphere,
    alignment=$alignment,
    description=$description,
    is_advanced=$isAdvanced,
    data_json=$data,
    updated_at=$updated
WHERE id=$id;",
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$power", power),
                ("$sphere", sphere),
                ("$alignment", alignment),
                ("$description", description),
                ("$isAdvanced", isAdvanced),
                ("$data", dataJson),
                ("$updated", now),
                ("$id", id));
            return;
        }

        Execute(conn,
            @"INSERT INTO miracles
(id, name, name_lower, power, sphere, alignment, description, is_advanced, data_json, created_at, updated_at)
VALUES ($id, $name, $lower, $power, $sphere, $alignment, $description, $isAdvanced, $data, $created, $updated);",
            ("$id", id),
            ("$name", name),
            ("$lower", name.ToLowerInvariant()),
            ("$power", power),
            ("$sphere", sphere),
            ("$alignment", alignment),
            ("$description", description),
            ("$isAdvanced", isAdvanced),
            ("$data", dataJson),
            ("$created", now),
            ("$updated", now));
    }

    private static void UpsertEvocation(SqliteConnection conn, string defaultName, JsonObject payload, string? existingId)
    {
        var name = ReadString(payload, "name");
        if (name.Length == 0)
            name = defaultName;

        var power = ReadInt(payload, 0, "power");
        var range = ReadString(payload, "range");
        var duration = ReadString(payload, "duration");
        var verbal = ReadString(payload, "verbal");
        var description = ReadString(payload, "description");
        var fields = ReadNode(payload, "fields")?.ToJsonString() ?? "[]";
        var isAdvanced = ReadBool(payload, "isAdvanced", "is_advanced") ? 1 : 0;
        var now = DateTime.UtcNow.ToString("o");
        var id = existingId ?? FindIdByName(conn, "evocs", name) ?? Guid.NewGuid().ToString();
        var dataJson = SerializeWithSavedAssignment(conn, "evocs", id, payload);
        if (ExistsById(conn, "evocs", id))
        {
            Execute(conn,
                @"UPDATE evocs
SET name=$name,
    name_lower=$lower,
    power=$power,
    range=$range,
    duration=$duration,
    verbal=$verbal,
    fields_json=$fields,
    description=$description,
    is_advanced=$isAdvanced,
    data_json=$data,
    is_default=0,
    updated_at=$updated
WHERE id=$id;",
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$power", power),
                ("$range", range),
                ("$duration", duration),
                ("$verbal", verbal),
                ("$fields", fields),
                ("$description", description),
                ("$isAdvanced", isAdvanced),
                ("$data", dataJson),
                ("$updated", now),
                ("$id", id));
        }
        else
        {
            Execute(conn,
                @"INSERT INTO evocs
(id, name, name_lower, power, range, duration, verbal, fields_json, description, is_advanced, data_json, is_default, created_at, updated_at)
VALUES ($id, $name, $lower, $power, $range, $duration, $verbal, $fields, $description, $isAdvanced, $data, 0, $created, $updated);",
                ("$id", id),
                ("$name", name),
                ("$lower", name.ToLowerInvariant()),
                ("$power", power),
                ("$range", range),
                ("$duration", duration),
                ("$verbal", verbal),
                ("$fields", fields),
                ("$description", description),
                ("$isAdvanced", isAdvanced),
                ("$data", dataJson),
                ("$created", now),
                ("$updated", now));
        }

        ReplaceNgramRows(conn, "evoc_ngrams", "evoc_id", id, name);
    }

    private static void UpsertNeuronic(SqliteConnection conn, string defaultName, JsonObject payload, string? existingId)
    {
        var name = ReadString(payload, "name");
        if (name.Length == 0) name = defaultName;
        var id = existingId ?? FindIdByName(conn, "neuronics", name) ?? Guid.NewGuid().ToString();
        var now = DateTime.UtcNow.ToString("o");
        var values = new (string, object?)[]
        {
            ("$id", id), ("$name", name), ("$lower", name.ToLowerInvariant()),
            ("$power", ReadInt(payload, 0, "power")), ("$type", ReadString(payload, "tree", "type")),
            ("$range", ReadString(payload, "range")), ("$duration", ReadString(payload, "duration")),
            ("$immunities", ReadString(payload, "immunities")), ("$description", ReadString(payload, "description")),
            ("$notes", ReadString(payload, "notes")), ("$asPer", ReadString(payload, "asPer")),
            ("$todo", ReadString(payload, "todo")), ("$damage", ReadNode(payload, "Damage")?.ToJsonString() ?? string.Empty),
            ("$data", SerializeWithSavedAssignment(conn, "neuronics", id, payload)), ("$now", now)
        };
        if (ExistsById(conn, "neuronics", id))
            Execute(conn, @"UPDATE neuronics SET name=$name,name_lower=$lower,power=$power,type=$type,range=$range,duration=$duration,immunities=$immunities,description=$description,notes=$notes,as_per=$asPer,todo=$todo,damage_json=$damage,data_json=$data,is_default=0,updated_at=$now WHERE id=$id;", values);
        else
            Execute(conn, @"INSERT INTO neuronics (id,name,name_lower,power,type,range,duration,immunities,description,notes,as_per,todo,damage_json,data_json,is_default,created_at,updated_at) VALUES ($id,$name,$lower,$power,$type,$range,$duration,$immunities,$description,$notes,$asPer,$todo,$damage,$data,0,$now,$now);", values);
    }

    private static void ReplaceNgramRows(
        SqliteConnection conn,
        string table,
        string idColumnFallback,
        string rowId,
        string searchableText)
    {
        var tokenColumn = ResolveColumnName(conn, table, "token", "ngram");
        if (tokenColumn == null)
            return;

        var idColumn = ResolveColumnName(conn, table, idColumnFallback) ?? idColumnFallback;

        Execute(conn, $"DELETE FROM {table} WHERE {idColumn}=$id;", ("$id", rowId));

        var normalized = ServiceHelper.NormalizeForNgrams((searchableText ?? string.Empty).ToLowerInvariant());
        var tokens = ServiceHelper.GenerateNGrams(normalized, NgramSize)
            .Where(token => !string.IsNullOrWhiteSpace(token))
            .Distinct(StringComparer.Ordinal)
            .ToList();

        foreach (var token in tokens)
        {
            Execute(conn,
                $"INSERT INTO {table} ({tokenColumn}, {idColumn}) VALUES ($token, $id);",
                ("$token", token),
                ("$id", rowId));
        }
    }

    private static string? ResolveColumnName(SqliteConnection conn, string tableName, params string[] candidates)
    {
        var wanted = new HashSet<string>(candidates.Select(NormalizeFieldKey), StringComparer.OrdinalIgnoreCase);
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"PRAGMA table_info({tableName});";
        using var reader = cmd.ExecuteReader();
        while (reader.Read())
        {
            if (reader.FieldCount < 2)
                continue;

            var columnName = reader.IsDBNull(1) ? string.Empty : reader.GetString(1);
            if (wanted.Contains(NormalizeFieldKey(columnName)))
                return columnName;
        }

        return null;
    }

    private static void EnsureTables(SqliteConnection conn)
    {
        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS classes (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
name_lower TEXT,
data_json TEXT,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS races (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
name_lower TEXT,
data_json TEXT,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS lifescales (
race TEXT NOT NULL,
""class"" TEXT NOT NULL,
idx INTEGER NOT NULL,
body INTEGER NOT NULL,
loc INTEGER NOT NULL
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS evolution (
id TEXT PRIMARY KEY,
idx TEXT NOT NULL,
idx_lower TEXT,
description TEXT,
cost INTEGER,
available TEXT,
table_id INTEGER,
can_buy_multiple INTEGER,
prereqs_json TEXT,
data_json TEXT,
is_default INTEGER,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS evolution_ngrams (
token TEXT,
evolution_id TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS spells (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
name_lower TEXT,
level INTEGER,
colour TEXT,
range TEXT,
duration TEXT,
verbal TEXT,
description TEXT,
is_advanced INTEGER,
data_json TEXT,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS miracles (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
name_lower TEXT,
power INTEGER,
sphere TEXT,
alignment TEXT,
description TEXT,
is_advanced INTEGER,
data_json TEXT,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS evocs (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
name_lower TEXT,
power INTEGER,
range TEXT,
duration TEXT,
verbal TEXT,
fields_json TEXT,
description TEXT,
is_advanced INTEGER,
data_json TEXT,
is_default INTEGER,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS evoc_ngrams (
token TEXT,
evoc_id TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS non_standard_documents (
id TEXT PRIMARY KEY,
entity_type TEXT NOT NULL,
entity_name TEXT NOT NULL,
display_name TEXT NOT NULL,
file_path TEXT NOT NULL,
file_kind TEXT NOT NULL,
content_type TEXT,
storage_kind TEXT,
persistent_reference TEXT,
source_uri TEXT,
access_reference TEXT,
created_at TEXT,
updated_at TEXT
);");

        Execute(conn,
            @"CREATE TABLE IF NOT EXISTS app_references (
id TEXT PRIMARY KEY,
name TEXT NOT NULL,
category TEXT NOT NULL,
data_json TEXT,
updated_at TEXT NOT NULL
);");

        EnsureColumn(conn, "non_standard_documents", "storage_kind", "TEXT");
        EnsureColumn(conn, "non_standard_documents", "persistent_reference", "TEXT");
        EnsureColumn(conn, "non_standard_documents", "source_uri", "TEXT");
        EnsureColumn(conn, "non_standard_documents", "access_reference", "TEXT");
    }

    private static void EnsureColumn(SqliteConnection conn, string tableName, string columnName, string sqlType)
    {
        if (ResolveColumnName(conn, tableName, columnName) != null)
            return;

        Execute(conn, $"ALTER TABLE {tableName} ADD COLUMN {columnName} {sqlType};");
    }

    private static JsonNode ParseNodeOrString(string text)
    {
        var raw = (text ?? string.Empty).Trim();
        if (raw.Length == 0)
            return string.Empty;

        try
        {
            return JsonNode.Parse(raw) ?? raw;
        }
        catch
        {
            return raw;
        }
    }

    private static JsonNode? ReadJsonElementNode(JsonElement element)
    {
        if (element.ValueKind is JsonValueKind.Undefined or JsonValueKind.Null)
            return null;

        try
        {
            return JsonNode.Parse(element.GetRawText());
        }
        catch
        {
            return null;
        }
    }

    private static bool TryGetObject(string json, out JsonElement root)
    {
        root = default;
        if (string.IsNullOrWhiteSpace(json))
            return false;

        try
        {
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return false;

            root = doc.RootElement.Clone();
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryParseObject(string json, out JsonObject payload)
    {
        payload = new JsonObject();
        if (string.IsNullOrWhiteSpace(json))
            return true;

        try
        {
            var node = JsonNode.Parse(json);
            if (node is JsonObject obj)
            {
                payload = obj;
                return true;
            }

            return false;
        }
        catch
        {
            return false;
        }
    }

    private static bool TryGetProperty(JsonElement root, string normalizedField, out JsonProperty property)
    {
        foreach (var candidate in root.EnumerateObject())
        {
            if (!string.Equals(NormalizeFieldKey(candidate.Name), normalizedField, StringComparison.OrdinalIgnoreCase))
                continue;

            property = candidate;
            return true;
        }

        property = default;
        return false;
    }

    private static string BuildValuePreview(JsonElement value)
    {
        return value.ValueKind switch
        {
            JsonValueKind.String => (value.GetString() ?? string.Empty).Trim(),
            JsonValueKind.Array => $"Array[{value.GetArrayLength()}] {Truncate(value.GetRawText(), 64)}",
            JsonValueKind.Object => $"Object {Truncate(value.GetRawText(), 64)}",
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            JsonValueKind.Null => "null",
            _ => value.GetRawText()
        };
    }

    private static string Truncate(string text, int max)
    {
        var value = (text ?? string.Empty).Trim();
        if (value.Length <= max)
            return value;

        return value[..max] + "...";
    }

    private static string NormalizeFieldKey(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return string.Empty;

        var chars = value
            .Trim()
            .ToLowerInvariant()
            .Where(char.IsLetterOrDigit)
            .ToArray();

        return new string(chars);
    }

    private static JsonNode? ReadNode(JsonObject payload, params string[] keys)
    {
        foreach (var key in keys)
            if (payload.TryGetPropertyValue(key, out var value))
                return value;

        var wanted = new HashSet<string>(keys.Select(NormalizeFieldKey), StringComparer.OrdinalIgnoreCase);
        foreach (var property in payload)
        {
            if (wanted.Contains(NormalizeFieldKey(property.Key)))
                return property.Value;
        }

        return null;
    }

    private static string ReadString(JsonObject payload, params string[] keys)
    {
        var node = ReadNode(payload, keys);
        if (node is JsonValue value)
        {
            if (value.TryGetValue<string>(out var text))
                return (text ?? string.Empty).Trim();

            if (value.TryGetValue<int>(out var number))
                return number.ToString();

            if (value.TryGetValue<double>(out var decimalNumber))
                return decimalNumber.ToString(System.Globalization.CultureInfo.InvariantCulture);

            if (value.TryGetValue<bool>(out var boolean))
                return boolean ? "true" : "false";
        }

        return node?.ToJsonString() ?? string.Empty;
    }

    private static int ReadInt(JsonObject payload, int fallback, params string[] keys)
    {
        var node = ReadNode(payload, keys);
        if (node is JsonValue value)
        {
            if (value.TryGetValue<int>(out var number))
                return number;

            if (value.TryGetValue<double>(out var decimalNumber))
                return (int)Math.Truncate(decimalNumber);

            if (value.TryGetValue<string>(out var text)
                && int.TryParse((text ?? string.Empty).Trim(), out var parsed))
            {
                return parsed;
            }
        }

        return fallback;
    }

    private static bool ReadBool(JsonObject payload, params string[] keys)
    {
        var node = ReadNode(payload, keys);
        if (node is JsonValue value)
        {
            if (value.TryGetValue<bool>(out var boolean))
                return boolean;

            if (value.TryGetValue<int>(out var number))
                return number != 0;

            if (value.TryGetValue<string>(out var text))
            {
                var trimmed = (text ?? string.Empty).Trim();
                if (bool.TryParse(trimmed, out var parsedBool))
                    return parsedBool;

                if (int.TryParse(trimmed, out var parsedInt))
                    return parsedInt != 0;
            }
        }

        return false;
    }

    private static string? FindIdByName(SqliteConnection conn, string table, string name)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT id FROM {table} WHERE lower(name)=lower($name) LIMIT 1;";
        cmd.Parameters.AddWithValue("$name", name);
        var scalar = cmd.ExecuteScalar();
        return scalar?.ToString();
    }

    private static string? FindAbilityId(SqliteConnection conn, string index, int table)
    {
        using (var exact = conn.CreateCommand())
        {
            exact.CommandText = "SELECT id FROM evolution WHERE lower(idx)=lower($idx) AND table_id=$table LIMIT 1;";
            exact.Parameters.AddWithValue("$idx", index);
            exact.Parameters.AddWithValue("$table", table);
            var byTable = exact.ExecuteScalar();
            if (byTable != null)
                return byTable.ToString();
        }

        using var fallback = conn.CreateCommand();
        fallback.CommandText = "SELECT id FROM evolution WHERE lower(idx)=lower($idx) LIMIT 1;";
        fallback.Parameters.AddWithValue("$idx", index);
        var scalar = fallback.ExecuteScalar();
        return scalar?.ToString();
    }

    private static bool ExistsById(SqliteConnection conn, string table, string id)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT 1 FROM {table} WHERE id=$id LIMIT 1;";
        cmd.Parameters.AddWithValue("$id", id);
        var scalar = cmd.ExecuteScalar();
        return scalar != null;
    }

    private static void Execute(SqliteConnection conn, string sql, params (string Name, object? Value)[] parameters)
        => ExecuteInTransaction(conn, null, sql, parameters);

    private static void ExecuteInTransaction(
        SqliteConnection conn,
        SqliteTransaction? transaction,
        string sql,
        params (string Name, object? Value)[] parameters)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = transaction;
        cmd.CommandText = sql;
        foreach (var (name, value) in parameters)
        {
            cmd.Parameters.AddWithValue(name, value ?? DBNull.Value);
        }

        cmd.ExecuteNonQuery();
    }
}

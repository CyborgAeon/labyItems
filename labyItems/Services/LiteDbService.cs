using System.Globalization;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization.Metadata;
using labyItems.Models;
using labyItems.Models.Characters;
using Microsoft.Data.Sqlite;
using Microsoft.Maui.Storage;

namespace labyItems.Services;

public static class LiteDbService
{
    private const string CharactersTableName = "wallet_characters";
    private const string ItemsTableName = "wallet_items";
    private static readonly object SchemaSync = new();
    private static readonly HashSet<string> _schemaEnsured = new();
    private static readonly JsonSerializerOptions DraftSnapshotOptions = new()
    {
        TypeInfoResolver = new DefaultJsonTypeInfoResolver
        {
            Modifiers =
            {
                type =>
                {
                    if (type.Type != typeof(CharacterDraft))
                        return;

                    foreach (var property in type.Properties.Where(property => property.Name.StartsWith("Avatar", StringComparison.Ordinal)))
                        property.ShouldSerialize = (draft, _) => ((CharacterDraft)draft).AvatarStorageKind != DocumentReferenceKinds.EmbeddedPortrait;
                }
            }
        }
    };
    public static Func<string>? PersonalDatabasePathProvider { get; set; }

    public static void InsertItem(Item item)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        ArgumentNullException.ThrowIfNull(item);

        item.Id = EnsureId(item.Id);
        item.CreatedDate = EnsureCreatedDate(item.CreatedDate);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
INSERT INTO {ItemsTableName}
(
    id,
    item_type,
    maker_id,
    maker_name,
    maker_player_name,
    maker_class,
    maker_race,
    maker_race_subtype,
    maker_race_subtype_key,
    maker_notes,
    maker_points,
    witness_name,
    recipient_player_name,
    recipient_character_name,
    recipient_character_class,
    description,
    payload_json,
    isp,
    created_date,
    does_not_blow_up_on_death,
    assigned_character_id,
    assigned_character_name,
    assigned_character_player_name
)
VALUES
(
    @id,
    @item_type,
    @maker_id,
    @maker_name,
    @maker_player_name,
    @maker_class,
    @maker_race,
    @maker_race_subtype,
    @maker_race_subtype_key,
    @maker_notes,
    @maker_points,
    @witness_name,
    @recipient_player_name,
    @recipient_character_name,
    @recipient_character_class,
    @description,
    @payload_json,
    @isp,
    @created_date,
    @does_not_blow_up_on_death,
    @assigned_character_id,
    @assigned_character_name,
    @assigned_character_player_name
)
ON CONFLICT(id) DO UPDATE SET
    item_type = excluded.item_type,
    maker_id = excluded.maker_id,
    maker_name = excluded.maker_name,
    maker_player_name = excluded.maker_player_name,
    maker_class = excluded.maker_class,
    maker_race = excluded.maker_race,
    maker_race_subtype = excluded.maker_race_subtype,
    maker_race_subtype_key = excluded.maker_race_subtype_key,
    maker_notes = excluded.maker_notes,
    maker_points = excluded.maker_points,
    witness_name = excluded.witness_name,
    recipient_player_name = excluded.recipient_player_name,
    recipient_character_name = excluded.recipient_character_name,
    recipient_character_class = excluded.recipient_character_class,
    description = excluded.description,
    payload_json = excluded.payload_json,
    isp = excluded.isp,
    created_date = excluded.created_date,
    does_not_blow_up_on_death = excluded.does_not_blow_up_on_death,
    assigned_character_id = excluded.assigned_character_id,
    assigned_character_name = excluded.assigned_character_name,
    assigned_character_player_name = excluded.assigned_character_player_name;";

        BindItemParameters(cmd, item);
        cmd.ExecuteNonQuery();
    }

    public static bool UpdateItem(Item item)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        ArgumentNullException.ThrowIfNull(item);

        var id = (item.Id ?? string.Empty).Trim();
        if (id.Length == 0)
            return false;

        item.Id = id;
        item.CreatedDate = EnsureCreatedDate(item.CreatedDate);

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
UPDATE {ItemsTableName} SET
    item_type = @item_type,
    maker_id = @maker_id,
    maker_name = @maker_name,
    maker_player_name = @maker_player_name,
    maker_class = @maker_class,
    maker_race = @maker_race,
    maker_race_subtype = @maker_race_subtype,
    maker_race_subtype_key = @maker_race_subtype_key,
    maker_notes = @maker_notes,
    maker_points = @maker_points,
    witness_name = @witness_name,
    recipient_player_name = @recipient_player_name,
    recipient_character_name = @recipient_character_name,
    recipient_character_class = @recipient_character_class,
    description = @description,
    payload_json = @payload_json,
    isp = @isp,
    created_date = @created_date,
    does_not_blow_up_on_death = @does_not_blow_up_on_death,
    assigned_character_id = @assigned_character_id,
    assigned_character_name = @assigned_character_name,
    assigned_character_player_name = @assigned_character_player_name
WHERE id = @id;";

        BindItemParameters(cmd, item);
        var affected = cmd.ExecuteNonQuery();
        return affected > 0;
    }

    public static bool DeleteItem(string id)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        var normalizedId = (id ?? string.Empty).Trim();
        if (normalizedId.Length == 0)
            return false;

        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"DELETE FROM {ItemsTableName} WHERE id = @id;";
        cmd.Parameters.AddWithValue("@id", normalizedId);
        return cmd.ExecuteNonQuery() > 0;
    }

    public static void DeleteChar(string id)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        var normalizedId = (id ?? string.Empty).Trim();
        if (normalizedId.Length == 0)
            return;

        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        using (var deleteCharacter = conn.CreateCommand())
        {
            deleteCharacter.Transaction = tx;
            deleteCharacter.CommandText = $"DELETE FROM {CharactersTableName} WHERE id = @id;";
            deleteCharacter.Parameters.AddWithValue("@id", normalizedId);
            deleteCharacter.ExecuteNonQuery();
        }

        using (var clearAssignments = conn.CreateCommand())
        {
            clearAssignments.Transaction = tx;
            clearAssignments.CommandText = $@"
UPDATE {ItemsTableName}
SET assigned_character_id = '',
    assigned_character_name = '',
    assigned_character_player_name = ''
WHERE assigned_character_id = @id;";
            clearAssignments.Parameters.AddWithValue("@id", normalizedId);
            clearAssignments.ExecuteNonQuery();
        }

        tx.Commit();
    }

    private static string NormalizeKey(string s) => (s ?? string.Empty).Trim().ToLowerInvariant();

    public static void RepairItemsCollection()
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        // Legacy LiteDB corruption-recovery hook. SQLite storage no longer needs collection-level repair.
        using var conn = OpenConnection();
        _ = conn;
    }

    public static IEnumerable<Item> GetTemplatesByCharacterId(string characterId)
    {
        var normalizedCharacterId = NormalizeKey(characterId ?? string.Empty);
        if (normalizedCharacterId.Length == 0)
            return Enumerable.Empty<Item>();

        var items = GetItems()
            .Where(item => string.Equals(
                NormalizeKey(item.Maker?.Id ?? string.Empty),
                normalizedCharacterId,
                StringComparison.Ordinal))
            .OrderByDescending(item => item.CreatedDate)
            .ToList();

        return items
            .DistinctBy(item => $"{item.ItemType}::{NormalizeKey(item.Description)}")
            .OrderBy(item => item.ItemType)
            .ThenBy(item => NormalizeKey(item.Description));
    }

    public static IEnumerable<Item> GetItems()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
SELECT
    id,
    item_type,
    maker_id,
    maker_name,
    maker_player_name,
    maker_class,
    maker_race,
    maker_race_subtype,
    maker_race_subtype_key,
    maker_notes,
    maker_points,
    witness_name,
    recipient_player_name,
    recipient_character_name,
    recipient_character_class,
    description,
    payload_json,
    isp,
    created_date,
    does_not_blow_up_on_death,
    assigned_character_id,
    assigned_character_name,
    assigned_character_player_name
FROM {ItemsTableName}
ORDER BY datetime(created_date) DESC, rowid DESC;";

        using var reader = cmd.ExecuteReader();
        var results = new List<Item>();
        while (reader.Read())
            results.Add(ReadItem(reader));

        return results;
    }

    public static IEnumerable<Item> GetItemsAssignedToCharacter(
        string? characterRecordId,
        string? characterName,
        string? playerName)
    {
        var recordId = NormalizeKey(characterRecordId ?? string.Empty);
        var name = NormalizeKey(characterName ?? string.Empty);
        var player = NormalizeKey(playerName ?? string.Empty);

        if (recordId.Length == 0 && name.Length == 0)
            return Enumerable.Empty<Item>();

        return GetItems()
            .Where(item =>
            {
                var assignedId = NormalizeKey(item.AssignedCharacterId ?? string.Empty);
                if (recordId.Length > 0 && assignedId.Length > 0)
                    return string.Equals(assignedId, recordId, StringComparison.Ordinal);

                if (name.Length == 0)
                    return false;

                var assignedName = NormalizeKey(item.AssignedCharacterName ?? string.Empty);
                if (!string.Equals(assignedName, name, StringComparison.Ordinal))
                    return false;

                if (player.Length == 0)
                    return true;

                var assignedPlayer = NormalizeKey(item.AssignedCharacterPlayerName ?? string.Empty);
                return string.Equals(assignedPlayer, player, StringComparison.Ordinal);
            })
            .OrderByDescending(item => item.CreatedDate)
            .ToList();
    }

    public static IEnumerable<Character> GetCharacters()
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
SELECT
    id,
    name,
    race,
    race_subtype,
    race_subtype_key,
    class,
    player_name,
    notes,
    draft_snapshot,
    updated_utc,
    avatar_storage_kind,
    avatar_persistent_reference,
    avatar_source_uri,
    avatar_access_reference,
    avatar_display_path,
    avatar_file_name,
    avatar_content_type,
    points,
    guilds_json,
    points_apps_json,
    specialisations_json
FROM {CharactersTableName}
ORDER BY name COLLATE NOCASE ASC, rowid ASC;";

        using var reader = cmd.ExecuteReader();
        var results = new List<Character>();
        while (reader.Read())
            results.Add(ReadCharacter(reader));

        return results;
    }

    public static Character? GetCharacterById(string id)
    {
        var normalizedId = (id ?? string.Empty).Trim();
        if (normalizedId.Length == 0)
            return null;

        using var conn = OpenConnection();
        return GetCharacterById(conn, normalizedId);
    }

    private static Character? GetCharacterById(SqliteConnection conn, string id)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
SELECT
    id,
    name,
    race,
    race_subtype,
    race_subtype_key,
    class,
    player_name,
    notes,
    draft_snapshot,
    updated_utc,
    avatar_storage_kind,
    avatar_persistent_reference,
    avatar_source_uri,
    avatar_access_reference,
    avatar_display_path,
    avatar_file_name,
    avatar_content_type,
    points,
    guilds_json,
    points_apps_json,
    specialisations_json
FROM {CharactersTableName}
WHERE id = @id
LIMIT 1;";
        cmd.Parameters.AddWithValue("@id", id);

        using var reader = cmd.ExecuteReader();
        return reader.Read() ? ReadCharacter(reader) : null;
    }

    public static void UpsertCharacter(Character c)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        ArgumentNullException.ThrowIfNull(c);

        c.Id = EnsureId(c.Id);
        c.UpdatedUtc = DateTime.UtcNow;

        using var conn = OpenConnection();
        UpsertCharacter(conn, c);
    }

    public static Character UpsertDraft(CharacterDraft draft, long? expectedSessionVersion = null)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        if (expectedSessionVersion is long version)
            LabyrintheSession.Shared.RequireVersion(version);
        ArgumentNullException.ThrowIfNull(draft);

        using var conn = OpenConnection();

        var requestedId = (draft.CharacterRecordId ?? string.Empty).Trim();
        var existing = requestedId.Length == 0 ? null : GetCharacterById(conn, requestedId);
        if (existing != null)
            ApplyAvatarToDraft(existing, draft);

        var entity = MapFromDraft(draft, existing?.Id);

        try
        {
            UpsertCharacter(conn, entity);
        }
        catch (Exception ex)
        {
            Helpers.RuntimeLog.Write(
                "SQLITE_UPSERT_DRAFT",
                $"Failed upserting character draft. Character='{draft.Name}' Player='{draft.PlayerName}' RecordId='{draft.CharacterRecordId}'.",
                ex);
            throw;
        }

        draft.CharacterRecordId = entity.Id;
        return entity;
    }

    private static Character MapFromDraft(CharacterDraft draft, string? idOverride)
    {
        return new Character
        {
            Id = EnsureId(idOverride),
            Name = draft.Name ?? string.Empty,
            PlayerName = draft.PlayerName ?? string.Empty,
            Class = draft.Class ?? string.Empty,
            Race = draft.Race ?? string.Empty,
            RaceSubtype = draft.RaceSubtype ?? string.Empty,
            RaceSubtypeKey = draft.RaceSubtypeKey ?? string.Empty,
            Notes = draft.Notes ?? string.Empty,
            AvatarStorageKind = draft.AvatarStorageKind ?? string.Empty,
            AvatarPersistentReference = draft.AvatarPersistentReference ?? string.Empty,
            AvatarSourceUri = draft.AvatarSourceUri ?? string.Empty,
            AvatarAccessReference = draft.AvatarAccessReference ?? string.Empty,
            AvatarDisplayPath = draft.AvatarDisplayPath ?? string.Empty,
            AvatarFileName = draft.AvatarFileName ?? string.Empty,
            AvatarContentType = draft.AvatarContentType ?? string.Empty,
            Guilds = new List<string>(draft.Guilds ?? new List<string>()),
            Specialisations = new Dictionary<string, string>(draft.SpecialisationSelections, StringComparer.OrdinalIgnoreCase),
            Points = draft.Points,
            DraftSnapshot = JsonSerializer.Serialize(draft, DraftSnapshotOptions),
            UpdatedUtc = DateTime.UtcNow
        };
    }

    public static CharacterDraft? ToDraft(Character character)
    {
        if (character == null)
            return null;

        if (!string.IsNullOrWhiteSpace(character.DraftSnapshot))
        {
            try
            {
                var draft = JsonSerializer.Deserialize<CharacterDraft>(character.DraftSnapshot);
                if (draft != null)
                {
                    draft.CharacterRecordId = character.Id;
                    if (draft.Guilds == null || !draft.Guilds.Any(name => !string.IsNullOrWhiteSpace(name)))
                        draft.Guilds = character.Guilds?.ToList() ?? [];
                    ApplyAvatarToDraft(character, draft);
                    foreach (var kvp in character.Specialisations ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
                        draft.SpecialisationSelections[kvp.Key] = kvp.Value;
                    return draft;
                }
            }
            catch
            {
                // Fall back to manual draft reconstruction.
            }
        }

        var reconstructed = new CharacterDraft
        {
            CharacterRecordId = character.Id,
            Name = character.Name ?? string.Empty,
            PlayerName = character.PlayerName ?? string.Empty,
            Class = character.Class ?? string.Empty,
            Race = character.Race ?? string.Empty,
            RaceSubtype = character.RaceSubtype ?? string.Empty,
            RaceSubtypeKey = character.RaceSubtypeKey ?? string.Empty,
            Notes = character.Notes ?? string.Empty,
            AvatarStorageKind = character.AvatarStorageKind ?? string.Empty,
            AvatarPersistentReference = character.AvatarPersistentReference ?? string.Empty,
            AvatarSourceUri = character.AvatarSourceUri ?? string.Empty,
            AvatarAccessReference = character.AvatarAccessReference ?? string.Empty,
            AvatarDisplayPath = character.AvatarDisplayPath ?? string.Empty,
            AvatarFileName = character.AvatarFileName ?? string.Empty,
            AvatarContentType = character.AvatarContentType ?? string.Empty,
            Points = (int)character.Points
        };

        reconstructed.Guilds = character.Guilds?.ToList() ?? new List<string>();
        foreach (var kvp in character.Specialisations ?? new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase))
            reconstructed.SpecialisationSelections[kvp.Key] = kvp.Value;

        return reconstructed;
    }

    internal static void ApplyAvatarToDraft(Character character, CharacterDraft draft)
    {
        draft.AvatarStorageKind = character.AvatarStorageKind ?? string.Empty;
        draft.AvatarPersistentReference = character.AvatarPersistentReference ?? string.Empty;
        draft.AvatarSourceUri = character.AvatarSourceUri ?? string.Empty;
        draft.AvatarAccessReference = character.AvatarAccessReference ?? string.Empty;
        draft.AvatarDisplayPath = character.AvatarDisplayPath ?? string.Empty;
        draft.AvatarFileName = character.AvatarFileName ?? string.Empty;
        draft.AvatarContentType = character.AvatarContentType ?? string.Empty;
    }

    private static void BindItemParameters(SqliteCommand cmd, Item item)
    {
        var maker = item.Maker ?? new Character();

        cmd.Parameters.AddWithValue("@id", EnsureId(item.Id));
        cmd.Parameters.AddWithValue("@item_type", (int)item.ItemType);
        cmd.Parameters.AddWithValue("@maker_id", (maker.Id ?? string.Empty).Trim());
        cmd.Parameters.AddWithValue("@maker_name", maker.Name ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_player_name", maker.PlayerName ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_class", maker.Class ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_race", maker.Race ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_race_subtype", maker.RaceSubtype ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_race_subtype_key", maker.RaceSubtypeKey ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_notes", maker.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("@maker_points", maker.Points);
        cmd.Parameters.AddWithValue("@witness_name", item.WitnessName ?? string.Empty);
        cmd.Parameters.AddWithValue("@recipient_player_name", item.RecipientPlayerName ?? string.Empty);
        cmd.Parameters.AddWithValue("@recipient_character_name", item.RecipientCharacterName ?? string.Empty);
        cmd.Parameters.AddWithValue("@recipient_character_class", item.RecipientCharacterClass ?? string.Empty);
        cmd.Parameters.AddWithValue("@description", item.Description ?? string.Empty);
        cmd.Parameters.AddWithValue("@payload_json", item.PayloadJson ?? string.Empty);
        cmd.Parameters.AddWithValue("@isp", item.Isp);
        cmd.Parameters.AddWithValue("@created_date", ToStorageDate(item.CreatedDate));
        cmd.Parameters.AddWithValue("@does_not_blow_up_on_death", item.DoesNotBlowUpOnDeath ? 1 : 0);
        cmd.Parameters.AddWithValue("@assigned_character_id", item.AssignedCharacterId ?? string.Empty);
        cmd.Parameters.AddWithValue("@assigned_character_name", item.AssignedCharacterName ?? string.Empty);
        cmd.Parameters.AddWithValue("@assigned_character_player_name", item.AssignedCharacterPlayerName ?? string.Empty);

        item.Maker = maker;
        item.Id = EnsureId(item.Id);
    }

    private static Character ReadCharacter(SqliteDataReader reader)
    {
        return new Character
        {
            Id = ReadString(reader, "id"),
            Name = ReadString(reader, "name"),
            Race = ReadString(reader, "race"),
            RaceSubtype = ReadString(reader, "race_subtype"),
            RaceSubtypeKey = ReadString(reader, "race_subtype_key"),
            Class = ReadString(reader, "class"),
            PlayerName = ReadString(reader, "player_name"),
            Notes = ReadString(reader, "notes"),
            DraftSnapshot = ReadString(reader, "draft_snapshot"),
            UpdatedUtc = ParseStorageDate(ReadString(reader, "updated_utc"), DateTime.UtcNow),
            AvatarStorageKind = ReadString(reader, "avatar_storage_kind"),
            AvatarPersistentReference = ReadString(reader, "avatar_persistent_reference"),
            AvatarSourceUri = ReadString(reader, "avatar_source_uri"),
            AvatarAccessReference = ReadString(reader, "avatar_access_reference"),
            AvatarDisplayPath = ReadString(reader, "avatar_display_path"),
            AvatarFileName = ReadString(reader, "avatar_file_name"),
            AvatarContentType = ReadString(reader, "avatar_content_type"),
            Points = ReadInt64(reader, "points"),
            Guilds = DeserializeStringList(ReadString(reader, "guilds_json")),
            PointsApps = DeserializeStringList(ReadString(reader, "points_apps_json")),
            Specialisations = DeserializeStringDictionary(ReadString(reader, "specialisations_json"))
        };
    }

    private static Item ReadItem(SqliteDataReader reader)
    {
        return new Item
        {
            Id = ReadString(reader, "id"),
            ItemType = ReadItemType(ReadInt32(reader, "item_type")),
            Maker = new Character
            {
                Id = ReadString(reader, "maker_id"),
                Name = ReadString(reader, "maker_name"),
                PlayerName = ReadString(reader, "maker_player_name"),
                Class = ReadString(reader, "maker_class"),
                Race = ReadString(reader, "maker_race"),
                RaceSubtype = ReadString(reader, "maker_race_subtype"),
                RaceSubtypeKey = ReadString(reader, "maker_race_subtype_key"),
                Notes = ReadString(reader, "maker_notes"),
                Points = ReadInt64(reader, "maker_points")
            },
            WitnessName = ReadString(reader, "witness_name"),
            RecipientPlayerName = ReadString(reader, "recipient_player_name"),
            RecipientCharacterName = ReadString(reader, "recipient_character_name"),
            RecipientCharacterClass = ReadString(reader, "recipient_character_class"),
            Description = ReadString(reader, "description"),
            PayloadJson = ReadString(reader, "payload_json"),
            Isp = ReadInt32(reader, "isp"),
            CreatedDate = ParseStorageDate(ReadString(reader, "created_date"), DateTime.Now),
            DoesNotBlowUpOnDeath = ReadInt32(reader, "does_not_blow_up_on_death") != 0,
            AssignedCharacterId = ReadString(reader, "assigned_character_id"),
            AssignedCharacterName = ReadString(reader, "assigned_character_name"),
            AssignedCharacterPlayerName = ReadString(reader, "assigned_character_player_name")
        };
    }

    private static ItemTypeEnum ReadItemType(int raw)
        => Enum.IsDefined(typeof(ItemTypeEnum), raw) ? (ItemTypeEnum)raw : ItemTypeEnum.None;

    private static void UpsertCharacter(SqliteConnection conn, Character c)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $@"
INSERT INTO {CharactersTableName}
(
    id,
    name,
    race,
    race_subtype,
    race_subtype_key,
    class,
    player_name,
    notes,
    draft_snapshot,
    updated_utc,
    avatar_storage_kind,
    avatar_persistent_reference,
    avatar_source_uri,
    avatar_access_reference,
    avatar_display_path,
    avatar_file_name,
    avatar_content_type,
    points,
    guilds_json,
    points_apps_json,
    specialisations_json
)
VALUES
(
    @id,
    @name,
    @race,
    @race_subtype,
    @race_subtype_key,
    @class,
    @player_name,
    @notes,
    @draft_snapshot,
    @updated_utc,
    @avatar_storage_kind,
    @avatar_persistent_reference,
    @avatar_source_uri,
    @avatar_access_reference,
    @avatar_display_path,
    @avatar_file_name,
    @avatar_content_type,
    @points,
    @guilds_json,
    @points_apps_json,
    @specialisations_json
)
ON CONFLICT(id) DO UPDATE SET
    name = excluded.name,
    race = excluded.race,
    race_subtype = excluded.race_subtype,
    race_subtype_key = excluded.race_subtype_key,
    class = excluded.class,
    player_name = excluded.player_name,
    notes = excluded.notes,
    draft_snapshot = excluded.draft_snapshot,
    updated_utc = excluded.updated_utc,
    avatar_storage_kind = excluded.avatar_storage_kind,
    avatar_persistent_reference = excluded.avatar_persistent_reference,
    avatar_source_uri = excluded.avatar_source_uri,
    avatar_access_reference = excluded.avatar_access_reference,
    avatar_display_path = excluded.avatar_display_path,
    avatar_file_name = excluded.avatar_file_name,
    avatar_content_type = excluded.avatar_content_type,
    points = excluded.points,
    guilds_json = excluded.guilds_json,
    points_apps_json = excluded.points_apps_json,
    specialisations_json = excluded.specialisations_json;";

        cmd.Parameters.AddWithValue("@id", c.Id);
        cmd.Parameters.AddWithValue("@name", c.Name ?? string.Empty);
        cmd.Parameters.AddWithValue("@race", c.Race ?? string.Empty);
        cmd.Parameters.AddWithValue("@race_subtype", c.RaceSubtype ?? string.Empty);
        cmd.Parameters.AddWithValue("@race_subtype_key", c.RaceSubtypeKey ?? string.Empty);
        cmd.Parameters.AddWithValue("@class", c.Class ?? string.Empty);
        cmd.Parameters.AddWithValue("@player_name", c.PlayerName ?? string.Empty);
        cmd.Parameters.AddWithValue("@notes", c.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("@draft_snapshot", c.DraftSnapshot ?? string.Empty);
        cmd.Parameters.AddWithValue("@updated_utc", ToStorageDate(c.UpdatedUtc));
        cmd.Parameters.AddWithValue("@avatar_storage_kind", c.AvatarStorageKind ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_persistent_reference", c.AvatarPersistentReference ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_source_uri", c.AvatarSourceUri ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_access_reference", c.AvatarAccessReference ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_display_path", c.AvatarDisplayPath ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_file_name", c.AvatarFileName ?? string.Empty);
        cmd.Parameters.AddWithValue("@avatar_content_type", c.AvatarContentType ?? string.Empty);
        cmd.Parameters.AddWithValue("@points", c.Points);
        cmd.Parameters.AddWithValue("@guilds_json", SerializeStringList(c.Guilds));
        cmd.Parameters.AddWithValue("@points_apps_json", SerializeStringList(c.PointsApps));
        cmd.Parameters.AddWithValue("@specialisations_json", SerializeStringDictionary(c.Specialisations));

        cmd.ExecuteNonQuery();
    }

    public static List<Dictionary<string, object?>> ExportCharacterRows()
    {
        var rows = ReadAllRows(CharactersTableName);
        // Keep local portraits out of character transfers.
        foreach (var row in rows)
            foreach (var key in row.Keys.Where(key => key.StartsWith("avatar_", StringComparison.OrdinalIgnoreCase)).ToList())
                row.Remove(key);
        return rows;
    }

    public static List<Dictionary<string, object?>> ExportItemRows() => ReadAllRows(ItemsTableName);

    /// <summary>Adds missing characters and replaces those whose incoming copy is newer. Local avatars are kept.</summary>
    public static (int Added, int Updated, int Skipped) ImportCharacterRows(IEnumerable<IReadOnlyDictionary<string, object?>> rows)
        => MergeRows(CharactersTableName, rows, "updated_utc", "avatar_");

    /// <summary>Adds items that are not already stored; existing items are left unchanged.</summary>
    public static (int Added, int Updated, int Skipped) ImportItemRows(IEnumerable<IReadOnlyDictionary<string, object?>> rows)
        => MergeRows(ItemsTableName, rows, null, null);

    private static List<Dictionary<string, object?>> ReadAllRows(string table)
    {
        using var conn = OpenConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = $"SELECT * FROM {table};";
        using var reader = cmd.ExecuteReader();
        var rows = new List<Dictionary<string, object?>>();
        while (reader.Read())
        {
            var row = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
            for (var i = 0; i < reader.FieldCount; i++)
                row[reader.GetName(i)] = reader.IsDBNull(i) ? null : reader.GetValue(i);
            rows.Add(row);
        }
        return rows;
    }

    private static (int Added, int Updated, int Skipped) MergeRows(
        string table,
        IEnumerable<IReadOnlyDictionary<string, object?>> rows,
        string? timestampColumn,
        string? protectedPrefix)
    {
        using var accountWrite = AccountDataAccess.BeginWrite();
        using var conn = OpenConnection();
        using var tx = conn.BeginTransaction();

        var columns = new List<string>();
        using (var info = conn.CreateCommand())
        {
            info.Transaction = tx;
            info.CommandText = $"PRAGMA table_info({table});";
            using var reader = info.ExecuteReader();
            while (reader.Read())
                columns.Add(reader.GetString(1));
        }

        var added = 0;
        var updated = 0;
        var skipped = 0;
        foreach (var raw in rows)
        {
            var row = new Dictionary<string, object?>(raw, StringComparer.OrdinalIgnoreCase);
            var id = (row.GetValueOrDefault("id")?.ToString() ?? string.Empty).Trim();
            if (id.Length == 0)
            {
                skipped++;
                continue;
            }

            object? existing;
            using (var lookup = conn.CreateCommand())
            {
                lookup.Transaction = tx;
                lookup.CommandText = timestampColumn == null
                    ? $"SELECT 1 FROM {table} WHERE id = @id;"
                    : $"SELECT \"{timestampColumn}\" FROM {table} WHERE id = @id;";
                lookup.Parameters.AddWithValue("@id", id);
                existing = lookup.ExecuteScalar();
            }

            var isInsert = existing == null;
            if (!isInsert)
            {
                var isNewer = timestampColumn != null
                    && ParseUtc(row.GetValueOrDefault(timestampColumn)?.ToString()) > ParseUtc(existing?.ToString());
                if (!isNewer)
                {
                    skipped++;
                    continue;
                }
            }

            row["id"] = id;
            var writable = columns
                .Where(column => row.GetValueOrDefault(column) != null
                    && (protectedPrefix == null || !column.StartsWith(protectedPrefix, StringComparison.OrdinalIgnoreCase)))
                .ToList();
            if (!isInsert && writable.Count <= 1)
            {
                skipped++;
                continue;
            }

            using var write = conn.CreateCommand();
            write.Transaction = tx;
            write.CommandText = isInsert
                ? $"INSERT INTO {table} ({string.Join(",", writable.Select(c => $"\"{c}\""))}) VALUES ({string.Join(",", writable.Select((_, i) => $"@p{i}"))});"
                : $"UPDATE {table} SET {string.Join(",", writable.Where(c => !c.Equals("id", StringComparison.OrdinalIgnoreCase)).Select(c => $"\"{c}\" = @p{writable.IndexOf(c)}"))} WHERE id = @p{writable.FindIndex(c => c.Equals("id", StringComparison.OrdinalIgnoreCase))};";
            for (var i = 0; i < writable.Count; i++)
                write.Parameters.AddWithValue($"@p{i}", row[writable[i]]);
            write.ExecuteNonQuery();
            if (isInsert) added++; else updated++;
        }

        tx.Commit();
        return (added, updated, skipped);
    }

    private static DateTimeOffset ParseUtc(string? value)
        => DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var parsed)
            ? parsed
            : DateTimeOffset.MinValue;

    private static SqliteConnection OpenConnection()
    {
        var accountRead = AccountDataAccess.Workspace?.BeginRead();
        try
        {
            var dbPath = PersonalDatabasePathProvider?.Invoke() ?? Path.Combine(FileSystem.AppDataDirectory, ServiceHelper.DbFileName);
            Directory.CreateDirectory(Path.GetDirectoryName(dbPath) ?? FileSystem.AppDataDirectory);
            EnsureWritableDatabaseFiles(dbPath);
            SqliteConnection connection;
            try { connection = OpenConnectionInternal(dbPath); }
            catch (SqliteException ex) when (IsReadonlySqlite(ex))
            {
                Helpers.RuntimeLog.Write("SQLITE_RO_RECOVER", "Retrying an account database with a writable clone.", ex);
                RecoverWritableDatabase(dbPath);
                connection = OpenConnectionInternal(dbPath);
            }
            if (accountRead != null)
                connection.StateChange += (_, args) =>
                {
                    if (args.CurrentState == System.Data.ConnectionState.Closed) accountRead.Dispose();
                };
            return connection;
        }
        catch
        {
            accountRead?.Dispose();
            throw;
        }
    }

    private static void EnsureWritableDatabaseFiles(string dbPath)
    {
        EnsureWritableFile(dbPath);
        EnsureWritableFile(dbPath + "-wal");
        EnsureWritableFile(dbPath + "-shm");
    }

    private static void EnsureWritableFile(string path)
    {
        try
        {
            if (!File.Exists(path))
                return;

            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.ReadOnly) == 0)
                return;

            File.SetAttributes(path, attributes & ~FileAttributes.ReadOnly);
        }
        catch (Exception ex)
        {
            Helpers.RuntimeLog.Write("SQLITE_FILE_ATTR", $"Failed ensuring writable file attributes for '{path}'.", ex);
        }
    }

    private static SqliteConnection OpenConnectionInternal(string dbPath)
    {
        var conn = new SqliteConnection($"Data Source={dbPath};Mode=ReadWriteCreate;Pooling=False");
        try
        {
            conn.Open();
            EnsureSchema(conn);
            return conn;
        }
        catch { conn.Dispose(); throw; }
    }

    private static bool IsReadonlySqlite(SqliteException ex)
        => ex.SqliteErrorCode == 8
           || ex.SqliteExtendedErrorCode == 8
           || ex.Message.Contains("readonly", StringComparison.OrdinalIgnoreCase);

    private static void RecoverWritableDatabase(string dbPath)
    {
        var backupPath = dbPath + ".rwcopy";
        try
        {
            EnsureWritableDatabaseFiles(dbPath);

            if (File.Exists(dbPath))
            {
                using (var source = new FileStream(dbPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite))
                using (var target = new FileStream(backupPath, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    source.CopyTo(target);
                }

                EnsureWritableFile(dbPath);
                File.Delete(dbPath);
                File.Move(backupPath, dbPath, true);
            }

            EnsureWritableDatabaseFiles(dbPath);
            Helpers.RuntimeLog.Write(
                "SQLITE_RO_RECOVER",
                $"SQLite writable recovery completed for '{dbPath}'. NewState: {DescribeFileState(dbPath)}");
        }
        catch (Exception ex)
        {
            Helpers.RuntimeLog.Write(
                "SQLITE_RO_RECOVER",
                $"SQLite writable recovery failed for '{dbPath}'. State: {DescribeFileState(dbPath)}",
                ex);
        }
        finally
        {
            try
            {
                if (File.Exists(backupPath))
                    File.Delete(backupPath);
            }
            catch
            {
                // best effort
            }
        }
    }

    private static string DescribeFileState(string dbPath)
    {
        try
        {
            var exists = File.Exists(dbPath);
            var attributes = exists ? File.GetAttributes(dbPath).ToString() : "<missing>";
            var length = exists ? new FileInfo(dbPath).Length : 0;
            var dir = Path.GetDirectoryName(dbPath) ?? FileSystem.AppDataDirectory;
            var dirWritable = CanWriteDirectory(dir);
            return $"exists={exists}, attrs={attributes}, length={length}, dir={dir}, dirWritable={dirWritable}";
        }
        catch (Exception ex)
        {
            return $"state-error:{ex.GetType().Name}:{ex.Message}";
        }
    }

    private static bool CanWriteDirectory(string directoryPath)
    {
        try
        {
            Directory.CreateDirectory(directoryPath);
            var probe = Path.Combine(directoryPath, $".laby_rw_probe_{Guid.NewGuid():N}");
            using (File.Create(probe))
            {
            }

            File.Delete(probe);
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static void EnsureSchema(SqliteConnection conn)
    {
        if (_schemaEnsured.Contains(conn.DataSource))
            return;

        lock (SchemaSync)
        {
            if (_schemaEnsured.Contains(conn.DataSource))
                return;

            using var cmd = conn.CreateCommand();
            cmd.CommandText = $@"
CREATE TABLE IF NOT EXISTS {CharactersTableName}
(
    id TEXT PRIMARY KEY NOT NULL,
    name TEXT NOT NULL DEFAULT '',
    race TEXT NOT NULL DEFAULT '',
    race_subtype TEXT NOT NULL DEFAULT '',
    race_subtype_key TEXT NOT NULL DEFAULT '',
    class TEXT NOT NULL DEFAULT '',
    player_name TEXT NOT NULL DEFAULT '',
    notes TEXT NOT NULL DEFAULT '',
    draft_snapshot TEXT NOT NULL DEFAULT '',
    updated_utc TEXT NOT NULL DEFAULT '',
    avatar_storage_kind TEXT NOT NULL DEFAULT '',
    avatar_persistent_reference TEXT NOT NULL DEFAULT '',
    avatar_source_uri TEXT NOT NULL DEFAULT '',
    avatar_access_reference TEXT NOT NULL DEFAULT '',
    avatar_display_path TEXT NOT NULL DEFAULT '',
    avatar_file_name TEXT NOT NULL DEFAULT '',
    avatar_content_type TEXT NOT NULL DEFAULT '',
    points INTEGER NOT NULL DEFAULT 0,
    guilds_json TEXT NOT NULL DEFAULT '[]',
    points_apps_json TEXT NOT NULL DEFAULT '[]',
    specialisations_json TEXT NOT NULL DEFAULT '{{}}'
);

CREATE TABLE IF NOT EXISTS {ItemsTableName}
(
    id TEXT PRIMARY KEY NOT NULL,
    item_type INTEGER NOT NULL DEFAULT 0,
    maker_id TEXT NOT NULL DEFAULT '',
    maker_name TEXT NOT NULL DEFAULT '',
    maker_player_name TEXT NOT NULL DEFAULT '',
    maker_class TEXT NOT NULL DEFAULT '',
    maker_race TEXT NOT NULL DEFAULT '',
    maker_race_subtype TEXT NOT NULL DEFAULT '',
    maker_race_subtype_key TEXT NOT NULL DEFAULT '',
    maker_notes TEXT NOT NULL DEFAULT '',
    maker_points INTEGER NOT NULL DEFAULT 0,
    witness_name TEXT NOT NULL DEFAULT '',
    recipient_player_name TEXT NOT NULL DEFAULT '',
    recipient_character_name TEXT NOT NULL DEFAULT '',
    recipient_character_class TEXT NOT NULL DEFAULT '',
    description TEXT NOT NULL DEFAULT '',
    payload_json TEXT NOT NULL DEFAULT '',
    isp INTEGER NOT NULL DEFAULT 0,
    created_date TEXT NOT NULL DEFAULT '',
    does_not_blow_up_on_death INTEGER NOT NULL DEFAULT 0,
    assigned_character_id TEXT NOT NULL DEFAULT '',
    assigned_character_name TEXT NOT NULL DEFAULT '',
    assigned_character_player_name TEXT NOT NULL DEFAULT ''
);

CREATE INDEX IF NOT EXISTS idx_wallet_characters_name
    ON {CharactersTableName}(name COLLATE NOCASE);

CREATE INDEX IF NOT EXISTS idx_wallet_items_created_date
    ON {ItemsTableName}(created_date DESC);

CREATE INDEX IF NOT EXISTS idx_wallet_items_assigned_character_id
    ON {ItemsTableName}(assigned_character_id);

CREATE INDEX IF NOT EXISTS idx_wallet_items_assigned_character_name
    ON {ItemsTableName}(assigned_character_name COLLATE NOCASE);

CREATE INDEX IF NOT EXISTS idx_wallet_items_assigned_character_player_name
    ON {ItemsTableName}(assigned_character_player_name COLLATE NOCASE);

CREATE INDEX IF NOT EXISTS idx_wallet_items_maker_id
    ON {ItemsTableName}(maker_id);";

            cmd.ExecuteNonQuery();
            EnsureColumn(conn, CharactersTableName, "avatar_storage_kind", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_persistent_reference", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_source_uri", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_access_reference", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_display_path", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_file_name", "TEXT NOT NULL DEFAULT ''");
            EnsureColumn(conn, CharactersTableName, "avatar_content_type", "TEXT NOT NULL DEFAULT ''");
            _schemaEnsured.Add(conn.DataSource);
        }
    }

    private static void EnsureColumn(SqliteConnection conn, string tableName, string columnName, string sqlDefinition)
    {
        using (var info = conn.CreateCommand())
        {
            info.CommandText = $"PRAGMA table_info({tableName});";
            using var reader = info.ExecuteReader();
            while (reader.Read())
            {
                var existing = reader.FieldCount > 1 && !reader.IsDBNull(1)
                    ? reader.GetString(1)
                    : string.Empty;

                if (existing.Equals(columnName, StringComparison.OrdinalIgnoreCase))
                    return;
            }
        }

        using var alter = conn.CreateCommand();
        alter.CommandText = $"ALTER TABLE {tableName} ADD COLUMN {columnName} {sqlDefinition};";
        alter.ExecuteNonQuery();
    }

    private static string EnsureId(string? raw)
    {
        var id = (raw ?? string.Empty).Trim();
        return id.Length == 0 ? Guid.NewGuid().ToString("N") : id;
    }

    private static DateTime EnsureCreatedDate(DateTime value)
        => value == default ? DateTime.Now : value;

    private static string ToStorageDate(DateTime value)
        => (value == default ? DateTime.UtcNow : value).ToString("o", CultureInfo.InvariantCulture);

    private static DateTime ParseStorageDate(string? raw, DateTime fallback)
    {
        if (DateTime.TryParse(
                raw,
                CultureInfo.InvariantCulture,
                DateTimeStyles.RoundtripKind,
                out var parsed))
        {
            return parsed;
        }

        if (DateTime.TryParse(raw, out parsed))
            return parsed;

        return fallback;
    }

    private static string ReadString(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (ordinal < 0 || reader.IsDBNull(ordinal))
            return string.Empty;

        return reader.GetString(ordinal);
    }

    private static int ReadInt32(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (ordinal < 0 || reader.IsDBNull(ordinal))
            return 0;

        var value = reader.GetValue(ordinal);
        return value switch
        {
            int i => i,
            long l when l >= int.MinValue && l <= int.MaxValue => (int)l,
            _ => int.TryParse(value.ToString(), out var parsed) ? parsed : 0
        };
    }

    private static long ReadInt64(SqliteDataReader reader, string column)
    {
        var ordinal = reader.GetOrdinal(column);
        if (ordinal < 0 || reader.IsDBNull(ordinal))
            return 0;

        var value = reader.GetValue(ordinal);
        return value switch
        {
            long l => l,
            int i => i,
            _ => long.TryParse(value.ToString(), out var parsed) ? parsed : 0
        };
    }

    private static string SerializeStringList(IEnumerable<string>? values)
        => JsonSerializer.Serialize((values ?? Enumerable.Empty<string>())
            .Select(v => v ?? string.Empty)
            .ToList());

    private static List<string> DeserializeStringList(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new List<string>();

        try
        {
            return JsonSerializer.Deserialize<List<string>>(json)
                   ?? new List<string>();
        }
        catch
        {
            return new List<string>();
        }
    }

    private static string SerializeStringDictionary(IDictionary<string, string>? values)
    {
        var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (values != null)
        {
            foreach (var pair in values)
            {
                var key = (pair.Key ?? string.Empty).Trim();
                if (key.Length == 0)
                    continue;

                dict[key] = pair.Value ?? string.Empty;
            }
        }

        return JsonSerializer.Serialize(dict);
    }

    private static Dictionary<string, string> DeserializeStringDictionary(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json)
                         ?? new Dictionary<string, string>();
            return new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }
}

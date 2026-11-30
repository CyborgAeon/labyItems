using System.Reflection;
using Microsoft.Data.Sqlite;

namespace labyItems.Services;

internal static class ReferenceDatabaseStamp
{
    // Increment when the public database preparation or schema changes.
    internal const int SchemaRevision = 1;
    internal static string BundledFingerprint { get; } = ReadBundledFingerprint("ReferenceCatalogueFingerprint");
    internal static string BundledStatisticsFingerprint { get; } = ReadBundledFingerprint("WorldStatisticsFingerprint");

    private static string ReadBundledFingerprint(string key) => typeof(ReferenceDatabaseStamp).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>()
        .FirstOrDefault(attribute => attribute.Key == key)?.Value ?? "";

    internal static bool IsCurrent(string path, string fingerprint, Action<SqliteConnection> validate)
    {
        if (!File.Exists(path) || string.IsNullOrWhiteSpace(fingerprint))
            return false;

        try
        {
            using var connection = Open(path, SqliteOpenMode.ReadOnly);
            using var command = connection.CreateCommand();
            command.CommandText = "SELECT fingerprint FROM app_reference_stamp WHERE schema_revision = $revision";
            command.Parameters.AddWithValue("$revision", SchemaRevision);
            if (!string.Equals(command.ExecuteScalar() as string, fingerprint, StringComparison.Ordinal))
                return false;

            validate(connection);
            return true;
        }
        catch (Exception ex) when (ex is SqliteException or InvalidOperationException or IOException)
        {
            return false;
        }
    }

    internal static void Write(string path, string fingerprint)
    {
        using var connection = Open(path, SqliteOpenMode.ReadWrite);
        using var command = connection.CreateCommand();
        command.CommandText = """
            CREATE TABLE IF NOT EXISTS app_reference_stamp (
                id INTEGER PRIMARY KEY CHECK (id = 1), schema_revision INTEGER NOT NULL, fingerprint TEXT NOT NULL);
            INSERT OR REPLACE INTO app_reference_stamp VALUES (1, $revision, $fingerprint);
            """;
        command.Parameters.AddWithValue("$revision", SchemaRevision);
        command.Parameters.AddWithValue("$fingerprint", fingerprint);
        command.ExecuteNonQuery();
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode)
    {
        var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = mode, Pooling = false
        }.ToString());
        try
        {
            connection.Open();
            return connection;
        }
        catch
        {
            connection.Dispose();
            throw;
        }
    }
}

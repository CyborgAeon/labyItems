using System.Diagnostics;
using labyItems.Helpers;
using Microsoft.Extensions.DependencyInjection;
using System.Security.Cryptography;
using Microsoft.Data.Sqlite;
using Microsoft.Maui.Storage;

namespace labyItems.Services;

public static class AccountStorageCoordinator
{
    private static bool _initialized;
    internal static bool UsesReturningStartup { get; private set; }
    public static async Task InitializeAsync(IServiceProvider services, bool firstLoad)
    {
        if (_initialized) return;
        var root = Path.Combine(FileSystem.AppDataDirectory, "account-vaults");
        Directory.CreateDirectory(root);
        var publicDb = Path.Combine(root, "public.db");
        var timer = Stopwatch.StartNew();
        var current = !firstLoad && ReferenceDatabaseStamp.IsCurrent(publicDb, ReferenceDatabaseStamp.BundledFingerprint,
            connection => ReferenceDatabaseReadiness.Validate(connection));
        if (!current)
            await PreparePublicDatabaseAsync(services, publicDb).ConfigureAwait(false);
        RuntimeLog.Write("STARTUP", $"Public catalogue {(current ? "verified" : "prepared")} in {timer.ElapsedMilliseconds} ms.");

        if (firstLoad)
            await WorldRegionRepository.EnsurePublicStatisticsAsync().ConfigureAwait(false);

        timer.Restart();
        // Capture the unowned legacy database and calendar data in an encrypted archive.
        var legacy = Path.Combine(root, "legacy.vault");
        if (!File.Exists(legacy))
        {
            var staging = Path.Combine(FileSystem.CacheDirectory, "legacy-staging");
            Directory.CreateDirectory(staging);
            var oldDb = Path.Combine(FileSystem.AppDataDirectory, "laby.db");
            if (File.Exists(oldDb))
            {
                using var original = new SqliteConnection($"Data Source={oldDb};Pooling=False");
                using var backup = new SqliteConnection($"Data Source={Path.Combine(staging, "laby.db")};Pooling=False");
                original.Open(); backup.Open(); original.BackupDatabase(backup);
            }
            var oldCalendar = Path.Combine(FileSystem.AppDataDirectory, "calendar-cache");
            if (Directory.Exists(oldCalendar))
            {
                var target = Path.Combine(staging, "calendar");
                Directory.CreateDirectory(target);
                foreach (var file in Directory.EnumerateFiles(oldCalendar)) File.Copy(file, Path.Combine(target, Path.GetFileName(file)), true);
            }
            var bytes = AccountWorkspace.SealDirectory(staging, await ReadKeyAsync("legacy"));
            await File.WriteAllBytesAsync(legacy + ".tmp", bytes);
            File.Move(legacy + ".tmp", legacy);
            Directory.Delete(staging, true);
            if (Directory.Exists(oldCalendar)) Directory.Delete(oldCalendar, true);
        }
        var isolationMarker = Path.Combine(root, "legacy-isolated.v1");
        if (!File.Exists(isolationMarker))
        {
            // Complete this step even if a previous process stopped just after
            // publishing the encrypted legacy archive.
            var oldDb = Path.Combine(FileSystem.AppDataDirectory, "laby.db");
            SqliteConnection.ClearAllPools();
            File.Copy(publicDb, oldDb + ".public.tmp", true);
            File.Move(oldDb + ".public.tmp", oldDb, overwrite: true);
            foreach (var suffix in new[] { "-wal", "-shm" })
                if (File.Exists(oldDb + suffix)) File.Delete(oldDb + suffix);
            var oldCalendar = Path.Combine(FileSystem.AppDataDirectory, "calendar-cache");
            if (Directory.Exists(oldCalendar)) Directory.Delete(oldCalendar, true);
            await File.WriteAllTextAsync(isolationMarker, "Legacy data archived; public catalogue contains packaged data only.");
        }
        var working = Path.Combine(FileSystem.CacheDirectory, "account-workspaces");
        // Recover unsaved workspace files after an interrupted shutdown before
        // deleting plaintext. No recovered archive is opened by the login screen.
        if (Directory.Exists(working))
        {
            foreach (var directory in Directory.EnumerateDirectories(working))
            {
                var name = Path.GetFileName(directory);
                if (name.Length == 64 && name.All(Uri.IsHexDigit))
                {
                    var recovered = AccountWorkspace.SealDirectory(directory, await ReadKeyAsync(name));
                    var path = Path.Combine(root, name + ".vault");
                    await File.WriteAllBytesAsync(path + ".tmp", recovered);
                    File.Move(path + ".tmp", path, true);
                }
                Directory.Delete(directory, true);
            }
        }
        var workspace = new AccountWorkspace(LabyrintheSession.Shared, root, working, publicDb, ReadKeyAsync);
        AccountDataAccess.Workspace = workspace;
        AccountDataAccess.CacheDirectoryProvider = () =>
        {
            var path = Path.Combine(workspace.RequireDirectory(), "exports");
            Directory.CreateDirectory(path);
            return path;
        };
        ServiceHelper.RuntimeDatabasePathProvider = () =>
        {
            try { return workspace.RequireDatabase(); }
            catch (InvalidOperationException) { return publicDb; }
        };
        LiteDbService.PersonalDatabasePathProvider = workspace.RequireDatabase;
        CalendarEventStore.Shared.Cache = new WorkspaceCalendarEventCache(workspace);
        // A device-wide biometric cannot establish which member is holding a shared phone.
        new DeviceSavedLoginStorage().Remove();
        UsesReturningStartup = !firstLoad;
        _initialized = true;
        RuntimeLog.Write("STARTUP", $"Account storage isolation and recovery completed in {timer.ElapsedMilliseconds} ms.");
    }

    private static async Task PreparePublicDatabaseAsync(IServiceProvider services, string publicDb)
    {
        // Publish only a complete database built from the trusted package.
        var staged = publicDb + ".preparing";
        DeleteStagingFiles(staged);
        try
        {
            await using (var source = await FileSystem.OpenAppPackageFileAsync("laby.db").ConfigureAwait(false))
            await using (var target = File.Create(staged))
                await source.CopyToAsync(target).ConfigureAwait(false);

            LightweightMigrator.ApplyInitialSchema(staged, null);
            await services.GetRequiredService<IEvolutionDataSynchronizer>().EnsureCurrentAsync(staged).ConfigureAwait(false);
            await services.GetRequiredService<IAbilityDefinitionDataSynchronizer>().EnsureCurrentAsync(staged).ConfigureAwait(false);
            await services.GetRequiredService<ICharacterReferenceDataSynchronizer>().EnsureCurrentAsync(staged).ConfigureAwait(false);
            await services.GetRequiredService<IReferenceCatalogueDataSynchronizer>().EnsureCurrentAsync(staged).ConfigureAwait(false);
            ReferenceDatabaseReadiness.Validate(staged);
            ReferenceDatabaseStamp.Write(staged, ReferenceDatabaseStamp.BundledFingerprint);

            SqliteConnection.ClearAllPools();
            using (var connection = new SqliteConnection(new SqliteConnectionStringBuilder
            {
                DataSource = staged, Pooling = false
            }.ToString()))
            {
                connection.Open();
                using var command = connection.CreateCommand();
                command.CommandText = "PRAGMA journal_mode = DELETE";
                if (!string.Equals(command.ExecuteScalar() as string, "delete", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Could not prepare the public catalogue for publication.");
            }

            File.Move(staged, publicDb, overwrite: true);
        }
        finally
        {
            SqliteConnection.ClearAllPools();
            DeleteStagingFiles(staged);
        }
    }

    private static void DeleteStagingFiles(string path)
    {
        File.Delete(path);
        foreach (var suffix in new[] { "-wal", "-shm", "-journal" })
            File.Delete(path + suffix);
    }

    private static async Task<byte[]> ReadKeyAsync(string account)
    {
        var name = KeyName(account);
        var saved = await SecureStorage.Default.GetAsync(name);
        if (saved != null) return Convert.FromBase64String(saved);
        var key = RandomNumberGenerator.GetBytes(32);
        await SecureStorage.Default.SetAsync(name, Convert.ToBase64String(key));
        return key;
    }

    private static string KeyName(string account)
    {
        var installation = Preferences.Default.Get("labyrinthe.vault-installation", "");
        if (installation.Length == 0)
        {
            installation = Guid.NewGuid().ToString("N");
            Preferences.Default.Set("labyrinthe.vault-installation", installation);
        }
        return "labyrinthe.vault-key." + installation + "." + account;
    }

    /// <summary>Removes the encrypted vault, its key and any leftover working files. The account must not be open.</summary>
    public static void DeleteAccountData(string email)
    {
        var account = AccountWorkspace.AccountKey(email);
        var root = Path.Combine(FileSystem.AppDataDirectory, "account-vaults");
        foreach (var path in new[] { Path.Combine(root, account + ".vault"), Path.Combine(root, account + ".vault.tmp") })
            if (File.Exists(path)) File.Delete(path);
        var working = Path.Combine(FileSystem.CacheDirectory, "account-workspaces", account);
        if (Directory.Exists(working)) Directory.Delete(working, true);
        SecureStorage.Default.Remove(KeyName(account));
    }

    public static void ResetCaches()
    {
        SpellService.InvalidateCache(); MiracleService.InvalidateCache();
        SpellDamageService.InvalidateCache(); MiracleDamageService.InvalidateCache();
        EvocationDamageService.InvalidateCache(); MiracleHealingService.InvalidateCache();
        MultiClassService.InvalidateCache(); MultiRaceService.InvalidateCache();
        SystemRulesService.InvalidateCache();
        DruidEvocationService.InvalidateCache(); NeuronicService.InvalidateCache();
        ClassService.InvalidateCache(); PeopleService.InvalidateCache();
        LifeScalesService.InvalidateCache(); EvolutionService.InvalidateCache();
        AbilityDetailsLookupService.InvalidateCache();
        AbilityDefinitionLookupService.InvalidateCache();
        GuildsService.InvalidateCache(); SpecialisationService.InvalidateCache();
        Specialisations.SpecialisationDefinitionRepository.InvalidateCache();
        labyItems.Pages.Characters.ViewModels.AdvanceAbilitySearchVm.InvalidateAccountCache();
        labyItems.Pages.Calculator.MpCalculatorPageBase.InvalidateAccountCache();
    }
}

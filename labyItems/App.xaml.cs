using System.Collections.Generic;
using System.Runtime.ExceptionServices;
using labyItems.Controls;
using labyItems.Converters;
using labyItems.Helpers;
using labyItems.Models;
using labyItems.Pages;
using labyItems.Services;
using Microsoft.Maui.Controls;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Devices;
using Microsoft.Maui.Graphics;
using Microsoft.Maui.Storage;

namespace labyItems;

public partial class App : Application
{
    private const string FirstStartupCompletedKey = "app.first-startup-completed";
    private readonly IStartupInitializationService _startupInitializationService;
    private readonly ICacheMaintenanceService _cacheMaintenanceService;
    private readonly IServiceProvider _services;
    private readonly Pages.StartupDataRefreshPage? _startupPage;
    private Task? _returningStartup;
    private CancellationTokenSource? _startupCts;
    private bool _startupInProgress;
    private bool _startupCompleted;
    private static readonly object FirstChanceSync = new();
    private static readonly HashSet<string> FirstChanceSignatures = new(StringComparer.Ordinal);
    private const int FirstChanceSignatureCap = 64;

    public App(IStartupInitializationService startupInitializationService,
        ICacheMaintenanceService cacheMaintenanceService, IServiceProvider services)
    {
        var loginTimer = System.Diagnostics.Stopwatch.StartNew();
        _startupInitializationService = startupInitializationService;
        _cacheMaintenanceService = cacheMaintenanceService;
        _services = services;
        Theming.ThemePalette.LoadPreference();
        InitializeComponent();
        ApplyThemeResources();

        if (Preferences.Default.Get(FirstStartupCompletedKey, false))
        {
            var login = new LoginPage(EnsureReturningStorageAsync);
            login.Appearing += LogReturningLoginVisible;
            MainPage = CreateNavigation(login);
        }
        else
        {
            _startupPage = new Pages.StartupDataRefreshPage();
            _startupPage.RetryRequested += OnRetryRequested;
            MainPage = CreateNavigation(_startupPage);
            MainPage.Appearing += OnMainPageAppearing;
        }

        void LogReturningLoginVisible(object? sender, EventArgs args)
        {
            if (sender is Page page)
                page.Appearing -= LogReturningLoginVisible;
            RuntimeLog.Write("STARTUP", $"Returning login appeared in {loginTimer.ElapsedMilliseconds} ms.");
        }

        RuntimeLog.Write(
            "RUNTIME",
            $"Startup platform={DeviceInfo.Platform} version={DeviceInfo.VersionString} model={DeviceInfo.Model} " +
            $"mono_env='{Environment.GetEnvironmentVariable("MONO_ENV_OPTIONS") ?? "<unset>"}' " +
            $"mono_log_level='{Environment.GetEnvironmentVariable("MONO_LOG_LEVEL") ?? "<unset>"}' " +
            $"mono_log_mask='{Environment.GetEnvironmentVariable("MONO_LOG_MASK") ?? "<unset>"}'");

        AppDomain.CurrentDomain.UnhandledException += (s, e) =>
        {
            RuntimeLog.Write("UNHANDLED", "Unhandled app-domain exception.", e.ExceptionObject as Exception);
        };
        TaskScheduler.UnobservedTaskException += (s, e) =>
        {
            RuntimeLog.Write("UNOBSERVED", "Unobserved task exception.", e.Exception);
        };
        AppDomain.CurrentDomain.FirstChanceException += (s, e) =>
        {
            TryLogFirstChance(e);
        };
    }

    internal void ApplyThemeResources()
    {
        var dictionaries = Resources.MergedDictionaries;
        var previousStyles = dictionaries.OfType<Resources.Styles.AppStyles>().FirstOrDefault();
        var colors = new Resources.Styles.AppColors();
        Theming.ThemePalette.ApplyToColorDictionary(colors);
        var styles = new Resources.Styles.AppStyles(colors);
        if (previousStyles is not null)
            dictionaries.Remove(previousStyles);
        dictionaries.Add(styles);
#if MACCATALYST
        var platformStyles = dictionaries.OfType<Resources.Styles.MacCatalystStyles>().FirstOrDefault();
        if (platformStyles is not null)
            dictionaries.Remove(platformStyles);
        dictionaries.Add(new Resources.Styles.MacCatalystStyles());
#endif
        UserAppTheme = Theming.ThemePalette.IsDark ? AppTheme.Dark : AppTheme.Light;
    }

    private static NavigationPage CreateNavigation(Page page) => new(page) { BarTextColor = Colors.White };

    private Task EnsureReturningStorageAsync()
    {
        if (_returningStartup == null || _returningStartup.IsFaulted || _returningStartup.IsCanceled)
            _returningStartup = Task.Run(PrepareReturningStorageAsync);

        return _returningStartup;
    }

    private async Task PrepareReturningStorageAsync()
    {
        var timer = System.Diagnostics.Stopwatch.StartNew();
        try
        {
            await AccountStorageCoordinator.InitializeAsync(_services, firstLoad: false).ConfigureAwait(false);
            AccountStorageCoordinator.ResetCaches();
            RuntimeLog.Write("STARTUP", $"Returning storage ready in {timer.ElapsedMilliseconds} ms.");
            _ = RunDeferredCacheMaintenanceAsync();
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("STARTUP", "Returning storage preparation failed.", ex);
            throw;
        }
    }

    private async Task RunDeferredCacheMaintenanceAsync()
    {
        try
        {
            await _cacheMaintenanceService.RunStartupCleanupAsync().ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            RuntimeLog.Write("STARTUP", "Deferred cache cleanup failed.", ex);
        }
    }

    private void OnMainPageAppearing(object? sender, EventArgs e)
    {
        if (sender is Page page)
        {
            page.Appearing -= OnMainPageAppearing;
        }

        _ = RunStartupInitializationAsync();
    }

    private void OnRetryRequested(object? sender, EventArgs e)
    {
        _ = RunStartupInitializationAsync(forceRestart: true);
    }

    private async Task RunStartupInitializationAsync(bool forceRestart = false)
    {
        if (_startupCompleted || _startupPage is not { } startupPage)
            return;

        if (_startupInProgress)
            return;

        _startupInProgress = true;
        _startupCts?.Cancel();
        _startupCts?.Dispose();
        _startupCts = new CancellationTokenSource();

        var cancellationToken = _startupCts.Token;
        var startupStopwatch = System.Diagnostics.Stopwatch.StartNew();

        try
        {
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                startupPage.SetWorking("Starting app", "Preparing startup tasks...");
            });

            var progress = new Progress<StartupProgressInfo>(info =>
            {
                MainThread.BeginInvokeOnMainThread(() => startupPage.SetWorking(info.Phase, info.Message));
            });

            await Task.Run(() => AccountStorageCoordinator.InitializeAsync(_services, firstLoad: true), cancellationToken);
            var result = await _startupInitializationService.InitializeAsync(progress, cancellationToken);
            startupStopwatch.Stop();

            RuntimeLog.Write(
                "STARTUP",
                $"Startup sequence finished in {startupStopwatch.ElapsedMilliseconds} ms. " +
                $"PhaseCount={result.Phases.Count}.");

            AccountStorageCoordinator.ResetCaches();
            var navigationTimer = System.Diagnostics.Stopwatch.StartNew();
            RuntimeLog.Write("STARTUP", "First navigation phase started.");
            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                Preferences.Default.Set(FirstStartupCompletedKey, true);
                MainPage = CreateNavigation(new LoginPage());
            });
            navigationTimer.Stop();
            RuntimeLog.Write("STARTUP", $"First navigation phase completed in {navigationTimer.ElapsedMilliseconds} ms.");

            _startupCompleted = true;
        }
        catch (OperationCanceledException)
        {
            startupStopwatch.Stop();
            RuntimeLog.Write("STARTUP", "Startup sequence was canceled.");

            if (!forceRestart)
            {
                await MainThread.InvokeOnMainThreadAsync(() =>
                {
                    startupPage.SetError(
                        "Startup canceled",
                        "Initialization was canceled. Tap Retry to continue.");
                });
            }
        }
        catch (Exception ex)
        {
            startupStopwatch.Stop();
            RuntimeLog.Write("STARTUP", "Startup sequence failed.", ex);

            await MainThread.InvokeOnMainThreadAsync(() =>
            {
                startupPage.SetError(
                    "Startup failed",
                    "The app could not finish initialization. You can retry.");
            });
        }
        finally
        {
            _startupInProgress = false;
        }
    }

    private static void TryLogFirstChance(FirstChanceExceptionEventArgs args)
    {
        var ex = args.Exception;
        if (ex == null)
            return;

        if (!ShouldCaptureFirstChance(ex))
            return;

        if (!TryTrackFirstChanceSignature($"{ex.GetType().FullName}|{ex.Message}"))
            return;

        RuntimeLog.Write("FIRST_CHANCE", "Captured first-chance exception matching AOT/persistence filters.", ex);
    }

    private static bool ShouldCaptureFirstChance(Exception ex)
    {
        var message = ex.Message ?? string.Empty;
        if (message.Contains("sqlite", StringComparison.OrdinalIgnoreCase)
            || message.Contains("database", StringComparison.OrdinalIgnoreCase)
            || message.Contains("attempting to jit compile method", StringComparison.OrdinalIgnoreCase)
            || message.Contains("aot-only mode", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        var typeName = ex.GetType().FullName ?? string.Empty;
        return typeName.Contains("Sqlite", StringComparison.OrdinalIgnoreCase)
               || typeName.Contains("Database", StringComparison.OrdinalIgnoreCase);
    }

    private static bool TryTrackFirstChanceSignature(string signature)
    {
        lock (FirstChanceSync)
        {
            if (FirstChanceSignatures.Contains(signature))
                return false;

            if (FirstChanceSignatures.Count >= FirstChanceSignatureCap)
                FirstChanceSignatures.Clear();

            FirstChanceSignatures.Add(signature);
            return true;
        }
    }
}

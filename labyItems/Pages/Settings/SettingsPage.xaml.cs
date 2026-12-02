using System.Windows.Input;
using labyItems.Services;
using labyItems.Theming;

namespace labyItems.Pages.Settings;

public partial class SettingsPage : ContentPage
{
    private readonly SettingsVm _vm = new();
    private bool _isDeleting;
    private bool _isTransferring;

    public SettingsPage()
    {
        DeleteAccountCommand = new Command<StoredAccountRowVm>(async row => await ConfirmDeleteAsync(row));
        InitializeComponent();
        BindingContext = _vm;
        ThemeSwitch.IsToggled = ThemePalette.IsDark;
        var template = Preferences.Default.Get(BookingCalendarExport.TemplatePreferenceKey, BookingCalendarExport.DefaultTemplate);
        CalendarTemplateEntry.Text = BookingCalendarExport.IsValidTemplate(template) ? template : BookingCalendarExport.DefaultTemplate;
    }

    public ICommand DeleteAccountCommand { get; }

    private void OnCalendarTemplateChanged(object? sender, TextChangedEventArgs e)
    {
        var valid = BookingCalendarExport.IsValidTemplate(e.NewTextValue);
        CalendarTemplateError.IsVisible = !valid;
        if (valid)
            Preferences.Default.Set(BookingCalendarExport.TemplatePreferenceKey, e.NewTextValue);
    }

    private void OnResetCalendarTemplateClicked(object? sender, EventArgs e)
        => CalendarTemplateEntry.Text = BookingCalendarExport.DefaultTemplate;

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        DeleteStaleExports();
        try { await _vm.LoadAccountsAsync(); }
        catch (Exception ex) { ServiceHelper.LogDbError("Settings account list failed", ex); }
    }

    private async void OnThemeToggled(object? sender, ToggledEventArgs e)
    {
        if (e.Value == ThemePalette.IsDark || Window is not { } window ||
            Application.Current is not App app)
            return;

        if (_isDeleting || _isTransferring || !LabyrintheSession.Shared.IsAuthenticated)
        {
            ThemeSwitch.IsToggled = ThemePalette.IsDark;
            return;
        }

        ThemePalette.SavePreference(e.Value);
        app.ApplyThemeResources();
        var navigation = new NavigationPage(new ItemRoutePage());
        window.Page = navigation;
        await navigation.PushAsync(new SettingsPage(), false);
    }

    private static readonly FilePickerFileType JsonFileType = new(new Dictionary<DevicePlatform, IEnumerable<string>>
    {
        [DevicePlatform.iOS] = ["public.json"],
        [DevicePlatform.MacCatalyst] = ["public.json"],
        [DevicePlatform.Android] = ["application/json", "text/plain"],
        [DevicePlatform.WinUI] = [".json"]
    });

    private static void DeleteStaleExports()
    {
        try
        {
            if (!AccountProfileTransfer.CanTransfer || AccountDataAccess.CacheDirectoryProvider is not { } provider)
                return;

            foreach (var file in Directory.EnumerateFiles(provider(), "labyrinthe-profile-*.json"))
                File.Delete(file);
        }
        catch (Exception)
        {
            // Cleanup is best effort; the next visit retries.
        }
    }

    private async void OnExportClicked(object? sender, EventArgs e)
    {
        if (_isTransferring)
            return;

        _isTransferring = true;
        try
        {
            var json = await AccountProfileTransfer.ExportAsync();
            var directory = AccountDataAccess.CacheDirectoryProvider?.Invoke()
                ?? throw new InvalidOperationException("Account storage is unavailable.");
            DeleteStaleExports();
            var path = Path.Combine(directory, $"labyrinthe-profile-{DateTime.UtcNow:yyyyMMdd-HHmmss}.json");
            await File.WriteAllTextAsync(path, json);
            await Share.Default.RequestAsync(new ShareFileRequest
            {
                Title = "Export profile",
                File = new ShareFile(path, "application/json")
            });
        }
        catch (Exception ex)
        {
            await DisplayAlert("Export failed", ex.Message, "OK");
        }
        finally
        {
            _isTransferring = false;
        }
    }

    private async void OnImportClicked(object? sender, EventArgs e)
    {
        if (_isTransferring)
            return;

        _isTransferring = true;
        try
        {
            var picked = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose a profile export",
                FileTypes = JsonFileType
            });
            if (picked == null)
                return;

            var confirmed = await DisplayAlert(
                "Import data?",
                $"Merge {picked.FileName} into this account. New characters, items and points apps are added, and newer characters and points apps replace the matching ones on this device. Nothing is deleted.",
                "Import",
                "Cancel");
            if (!confirmed)
                return;

            var result = await AccountProfileTransfer.ImportAsync(await ReadLimitedAsync(picked));
            await DisplayAlert("Import complete", result.Summary, "OK");
        }
        catch (Exception ex)
        {
            await DisplayAlert("Import failed", ex.Message, "OK");
        }
        finally
        {
            _isTransferring = false;
        }
    }

    private static async Task<string> ReadLimitedAsync(FileResult file)
    {
        await using var stream = await file.OpenReadAsync();
        using var buffer = new MemoryStream();
        var chunk = new byte[81920];
        int read;
        while ((read = await stream.ReadAsync(chunk)) > 0)
        {
            if (buffer.Length + read > AccountProfileTransfer.MaxImportBytes)
                throw new InvalidOperationException("This file is too large to be a profile export.");
            buffer.Write(chunk, 0, read);
        }

        return System.Text.Encoding.UTF8.GetString(buffer.GetBuffer(), 0, (int)buffer.Length);
    }


    private async Task ConfirmDeleteAsync(StoredAccountRowVm? row)
    {
        if (row == null || _isDeleting || Window is not { } window)
            return;

        var warning = $"This permanently deletes the saved login and all data stored on this device for {row.Name}: "
            + "characters, wallet items, custom points apps, calendar cache and generated files. This cannot be undone. "
            + "Information held on the Labyrinthe website is not affected.";
        if (row.IsCurrent)
            warning += " You will be signed out.";

        if (!await DisplayAlert("Delete account data?", warning, "Delete", "Cancel"))
            return;

        _isDeleting = true;
        try
        {
            await AccountDeletion.DeleteAsync(row.Account, window);
            if (row.IsCurrent)
                return;

            await _vm.LoadAccountsAsync();
        }
        catch (Exception ex)
        {
            ServiceHelper.LogDbError("Account deletion failed", ex);
            var page = window.Page;
            if (page != null)
                await page.DisplayAlert("Could not delete account", ex.Message, "OK");
        }
        finally
        {
            _isDeleting = false;
        }
    }
}

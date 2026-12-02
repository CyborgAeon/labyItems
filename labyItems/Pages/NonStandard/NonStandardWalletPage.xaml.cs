using labyItems.Models;
using labyItems.Models.NonStandard;
using System.Collections.ObjectModel;
using labyItems.Services;

namespace labyItems.Pages.NonStandard;

public partial class NonStandardWalletPage : ContentPage
{
    private readonly string? _owner = PointsAppAccess.CurrentOwnerKey;
    private readonly long _sessionVersion = LabyrintheSession.Shared.Version;
    private readonly Character? _character;
    private bool _saving;
    private bool _showPhotos;
    private IReadOnlyList<NonStandardWalletEntry> _entries = [];

    public ObservableCollection<NonStandardWalletEntryVm> Entries { get; } = new();
    public bool IsHub => _character == null;
    public bool IsCharacterView => _character != null;
    public string Heading => IsHub ? "Apps Hub" : $"Apps for {_character!.Name}";
    public bool ShowPhotos => _showPhotos;
    public bool ShowApps => !_showPhotos;
    public string EmptyText => ShowPhotos ? "No apps with photos yet." : "No apps saved yet.";

    public NonStandardWalletPage(Character? character = null)
    {
        _character = character;
        InitializeComponent();
        BindingContext = this;
    }

    protected override async void OnAppearing()
    {
        base.OnAppearing();
        await ReloadAsync();
    }

    private async Task ReloadAsync()
    {
        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            var entries = await NonStandardContentService.GetWalletEntriesAsync();
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            _entries = entries;
            RefreshRows();
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Load failed", ex);
        }
    }

    private void RefreshRows()
    {
        var rows = _entries.Where(entry => !ShowPhotos || entry.HasPhoto)
            .Select(entry => new NonStandardWalletEntryVm(entry)
            {
                IsCharacterView = IsCharacterView,
                IsAssignedHere = _character != null && string.Equals(
                    entry.AssignedCharacterId, _character.Id, StringComparison.OrdinalIgnoreCase)
            })
            .OrderByDescending(entry => entry.IsAssignedHere)
            .ThenBy(entry => entry.Name, StringComparer.OrdinalIgnoreCase)
            .ThenBy(entry => entry.Subtitle, StringComparer.OrdinalIgnoreCase);

        Entries.Clear();
        foreach (var row in rows)
            Entries.Add(row);
    }

    private void OnAppsTabClicked(object sender, EventArgs e) => SetPhotoTab(false);
    private void OnPhotosTabClicked(object sender, EventArgs e) => SetPhotoTab(true);

    private void SetPhotoTab(bool showPhotos)
    {
        _showPhotos = showPhotos;
        OnPropertyChanged(nameof(ShowPhotos));
        OnPropertyChanged(nameof(ShowApps));
        OnPropertyChanged(nameof(EmptyText));
        RefreshRows();
    }

    private async void OnCreateNewClicked(object sender, EventArgs e)
        => await Navigation.PushAsync(new NonStandardDashboardPage());

    private async void OnSaveReferenceClicked(object sender, EventArgs e)
        => await SaveReferenceAsync(false);

    private async void OnPickPhotoClicked(object sender, EventArgs e)
        => await SaveReferenceAsync(true);

    private async Task SaveReferenceAsync(bool pickPhoto)
    {
        if (_saving)
            return;

        _saving = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            var owner = PointsAppAccess.RequireOwner(_owner);
            var attachment = pickPhoto ? await AppPhotoPicker.PickAsync(_sessionVersion) : null;
            if (pickPhoto && attachment == null)
                return;

            var category = await DisplayActionSheet("App type", "Cancel", null, "Points app", "Campaign continuity app");
            if (category is not ("Points app" or "Campaign continuity app"))
                return;

            var name = await DisplayPromptAsync("Save app reference", "Name the app.", accept: "Continue",
                initialValue: Path.GetFileNameWithoutExtension(attachment?.FileName));
            if (string.IsNullOrWhiteSpace(name))
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            if (!pickPhoto)
            {
                var documents = ServiceHelper.ResolveService<IDocumentReferenceService>() ?? new DocumentReferenceService();
                attachment = await NonStandardDocumentLinksPage.PickAttachmentAsync(this, documents, _sessionVersion);
            }

            if (attachment == null)
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await NonStandardContentService.SaveAppReferenceAsync(name, category == "Campaign continuity app", attachment, owner);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Save failed", ex);
        }
        finally
        {
            _saving = false;
        }
    }

    private async void OnAssignClicked(object sender, EventArgs e)
    {
        if (_saving || _character == null || ResolveVm(sender) is not { CanAssign: true } vm)
            return;

        _saving = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await NonStandardContentService.AssignAppAsync(vm.Entry, _character.Id);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Assignment failed", ex);
        }
        finally
        {
            _saving = false;
        }
    }

    private Task ShowFailureAsync(string title, Exception error)
        => LabyrintheSession.Shared.Version == _sessionVersion
            ? DisplayAlert(title, error.Message, "OK")
            : Task.CompletedTask;

    private async void OnReviewClicked(object sender, EventArgs e)
    {
        if (ResolveVm(sender) is not { } vm)
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await Navigation.PushAsync(NonStandardAppPages.CreateReview(vm.Entry));
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Preview failed", ex);
        }
    }

    private async void OnEditClicked(object sender, EventArgs e)
    {
        if (ResolveVm(sender) is not { } vm)
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await NonStandardAppPages.OpenEditorAsync(Navigation, vm.Entry);
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Open editor failed", ex);
        }
    }

    private async void OnFilesClicked(object sender, EventArgs e)
    {
        if (ResolveVm(sender) is not { } vm)
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await Navigation.PushAsync(new NonStandardDocumentLinksPage(vm.Entry));
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Open attachments failed", ex);
        }
    }

    private async void OnDeleteClicked(object sender, EventArgs e)
    {
        if (_saving || ResolveVm(sender) is not { } vm)
            return;

        _saving = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            if (!await DisplayAlert("Delete app", $"Delete “{vm.Name}” and its attachments and assignment?", "Delete", "Cancel"))
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await NonStandardContentService.DeleteAppAsync(vm.Entry);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            await ShowFailureAsync("Delete failed", ex);
        }
        finally
        {
            _saving = false;
        }
    }

    private static NonStandardWalletEntryVm? ResolveVm(object sender)
        => (sender as BindableObject)?.BindingContext as NonStandardWalletEntryVm;
}

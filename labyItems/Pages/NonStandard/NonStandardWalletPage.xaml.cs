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

    public ObservableCollection<NonStandardWalletEntryVm> Entries { get; } = new();
    public bool IsHub => _character == null;
    public bool IsCharacterView => _character != null;
    public string Heading => IsHub ? "Apps Hub" : $"Apps for {_character!.Name}";
    public string EmptyText => IsHub
        ? "No apps saved yet."
        : "Save an app in Apps Hub to assign it here.";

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
            var rows = entries.Select(entry => new NonStandardWalletEntryVm(entry)
                {
                    IsCharacterView = !IsHub,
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
        catch (Exception ex)
        {
            await ShowFailureAsync("Load failed", ex);
        }
    }

    private async void OnCreateNewClicked(object sender, EventArgs e)
        => await Navigation.PushAsync(new NonStandardDashboardPage());

    private async void OnSaveReferenceClicked(object sender, EventArgs e)
    {
        if (_saving)
            return;

        _saving = true;
        try
        {
            var owner = PointsAppAccess.RequireOwner(_owner);
            var category = await DisplayActionSheet("App type", "Cancel", null, "Points app", "Campaign continuity app");
            if (category is not ("Points app" or "Campaign continuity app"))
                return;

            var name = await DisplayPromptAsync("Save app reference", "Name the app.", accept: "Continue");
            if (string.IsNullOrWhiteSpace(name))
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            var documents = ServiceHelper.ResolveService<IDocumentReferenceService>() ?? new DocumentReferenceService();
            var attachment = await NonStandardDocumentLinksPage.PickAttachmentAsync(this, documents, _sessionVersion);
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
        var vm = ResolveVm(sender);
        if (vm == null)
            return;

        await OpenReviewAsync(vm.Entry);
    }

    private async void OnEditClicked(object sender, EventArgs e)
    {
        var vm = ResolveVm(sender);
        if (vm == null)
            return;

        await OpenEntryAsync(vm.Entry);
    }

    private async void OnFilesClicked(object sender, EventArgs e)
    {
        var vm = ResolveVm(sender);
        if (vm == null)
            return;

        await Navigation.PushAsync(new NonStandardDocumentLinksPage(vm.Entry));
    }

    private static NonStandardWalletEntryVm? ResolveVm(object sender)
    {
        if (sender is not BindableObject bindable)
            return null;

        return (bindable as Button)?.CommandParameter as NonStandardWalletEntryVm
            ?? bindable.BindingContext as NonStandardWalletEntryVm;
    }

    private async Task OpenEntryAsync(NonStandardWalletEntry entry)
    {
        if (entry.EntityType == NonStandardEntityType.CharacterClass)
        {
            var page = new NonStandardClassCreatePage();
            await Navigation.PushAsync(page);
            await page.LoadFromWalletEntryAsync(entry);
            return;
        }

        var pageLegacy = new NonStandardLegacyCreatePage
        {
            FixedEntityTypeKey = entry.EntityType.ToString()
        };

        await Navigation.PushAsync(pageLegacy);
        await pageLegacy.LoadFromWalletEntryAsync(entry);
    }

    private async Task OpenReviewAsync(NonStandardWalletEntry entry)
    {
        if (entry.EntityType == NonStandardEntityType.CharacterClass)
        {
            var page = new NonStandardClassCreatePage
            {
                IsReviewOnly = true
            };
            await Navigation.PushAsync(page);
            await page.LoadFromWalletEntryAsync(entry);
            return;
        }

        var pageLegacy = new NonStandardLegacyCreatePage
        {
            FixedEntityTypeKey = entry.EntityType.ToString(),
            IsReviewOnly = true
        };

        await Navigation.PushAsync(pageLegacy);
        await pageLegacy.LoadFromWalletEntryAsync(entry);
    }
}

using labyItems.Models.Documents;
using labyItems.Models.NonStandard;
using System.Collections.ObjectModel;
using labyItems.Services;

namespace labyItems.Pages.NonStandard;

public partial class NonStandardDocumentLinksPage : ContentPage
{
    private readonly long _sessionVersion = LabyrintheSession.Shared.Version;
    private bool _adding;
    private readonly string _pointsAppOwner = PointsAppAccess.CurrentOwnerKey ?? string.Empty;
    private readonly NonStandardWalletEntry _entry;
    private readonly IDocumentReferenceService _documentReferenceService;

    public ObservableCollection<NonStandardDocumentLinkVm> Documents { get; } = new();
    public string AppTitle => $"{_entry.Name} • {(_entry.Subtitle ?? string.Empty).Replace("â€¢", "•")}";
    public string SummaryText
        => Documents.Count == 0
            ? "No links or files yet."
            : $"{Documents.Count} attachment{(Documents.Count == 1 ? string.Empty : "s")}";

    public NonStandardDocumentLinksPage(NonStandardWalletEntry entry)
    {
        PointsAppAccess.RequireOwner(entry.OwnerAccountKey);
        _entry = entry;
        _documentReferenceService = ServiceHelper.ResolveService<IDocumentReferenceService>() ?? new DocumentReferenceService();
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
            PointsAppAccess.RequireOwner(_pointsAppOwner);
            var documents = await NonStandardContentService.GetDocumentLinksAsync(_entry.EntityType, _entry.DocumentKey);
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            Documents.Clear();
            foreach (var document in documents)
                Documents.Add(new NonStandardDocumentLinkVm(document));

            OnPropertyChanged(nameof(SummaryText));
        }
        catch (Exception ex)
        {
            if (Window == null || LabyrintheSession.Shared.Version != _sessionVersion) return;
            await DisplayAlert("Load failed", ex.Message, "OK");
        }
    }

    private async void OnBackClicked(object sender, EventArgs e)
        => await Navigation.PopAsync();

    private async void OnUploadClicked(object sender, EventArgs e)
        => await AddAttachmentAsync(false);

    private async void OnPickPhotoClicked(object sender, EventArgs e)
        => await AddAttachmentAsync(true);

    private async Task AddAttachmentAsync(bool pickPhoto)
    {
        if (_adding)
            return;

        _adding = true;
        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            PointsAppAccess.RequireOwner(_pointsAppOwner);
            var attachment = pickPhoto
                ? await AppPhotoPicker.PickAsync(_sessionVersion)
                : await PickAttachmentAsync(this, _documentReferenceService, _sessionVersion);
            if (attachment == null)
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            var suggestedName = attachment.StorageKind == DocumentReferenceKinds.WebLink
                ? new Uri(attachment.PersistentReference).Host
                : Path.GetFileNameWithoutExtension(attachment.FileName ?? attachment.DisplayPath ?? "Linked file");
            var displayName = pickPhoto ? suggestedName : await DisplayPromptAsync(
                "Attachment name", "Name this link or file.", accept: "Save", initialValue: suggestedName);

            if (string.IsNullOrWhiteSpace(displayName))
                return;

            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            await NonStandardContentService.SaveDocumentLinkAsync(
                _entry.EntityType, _entry.DocumentKey, displayName, attachment, _pointsAppOwner, _entry);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            if (Window == null || LabyrintheSession.Shared.Version != _sessionVersion) return;
            await DisplayAlert("Save failed", ex.Message, "OK");
        }
        finally
        {
            _adding = false;
        }
    }

    internal static async Task<DocumentReferenceCapture?> PickAttachmentAsync(
        ContentPage page, IDocumentReferenceService documents, long sessionVersion)
    {
        var action = await page.DisplayActionSheet(
            "Add a link or file", "Cancel", null, "Paste web link", "Take photo", "Choose photo or PDF");
        LabyrintheSession.Shared.RequireVersion(sessionVersion);

        switch (action)
        {
            case "Paste web link":
                var link = await page.DisplayPromptAsync(
                    "Web link", "Paste the address of the app.", accept: "Save", keyboard: Keyboard.Url);
                return string.IsNullOrWhiteSpace(link) ? null : NonStandardContentService.CreateWebLink(link);

            case "Take photo":
                return await documents.CapturePhotoAsync();

            case "Choose photo or PDF":
                return await documents.PickDocumentAsync();

            default:
                return null;
        }
    }

    private async void OnOpenDocumentClicked(object sender, EventArgs e)
    {
        var vm = ResolveVm(sender);
        if (vm == null)
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            if (vm.Document.StorageKind == DocumentReferenceKinds.EmbeddedAppPhoto)
            {
                NonStandardContentService.RequireDocumentAccess(vm.Document);
                await Navigation.PushAsync(new AppPhotoPage(vm.Document));
                return;
            }

            var available = await _documentReferenceService.IsAvailableAsync(vm.Document);
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            if (!available)
            {
                await DisplayAlert("Missing file", "That file is no longer available on this device.", "OK");
                return;
            }

            await _documentReferenceService.OpenAsync(vm.Document);
        }
        catch (Exception ex)
        {
            if (Window == null || LabyrintheSession.Shared.Version != _sessionVersion) return;
            await DisplayAlert("Open failed", ex.Message, "OK");
        }
    }

    private async void OnDeleteDocumentClicked(object sender, EventArgs e)
    {
        var vm = ResolveVm(sender);
        if (vm == null)
            return;

        var confirm = await DisplayAlert("Remove attachment", $"Remove \"{vm.DisplayName}\" from this app?", "Remove", "Cancel");
        if (!confirm)
            return;

        try
        {
            LabyrintheSession.Shared.RequireVersion(_sessionVersion);
            NonStandardContentService.RequireDocumentAccess(vm.Document);
            await NonStandardContentService.DeleteDocumentLinkAsync(vm.Document.Id);
            await ReloadAsync();
        }
        catch (Exception ex)
        {
            if (Window == null || LabyrintheSession.Shared.Version != _sessionVersion) return;
            await DisplayAlert("Remove failed", ex.Message, "OK");
        }
    }

    private static NonStandardDocumentLinkVm? ResolveVm(object sender)
    {
        if (sender is not BindableObject bindable)
            return null;

        return (bindable as Button)?.CommandParameter as NonStandardDocumentLinkVm
            ?? bindable.BindingContext as NonStandardDocumentLinkVm;
    }
}

using labyItems.Controls;
using labyItems.Models.NonStandard;
using labyItems.Services;

namespace labyItems.Pages.NonStandard;

internal sealed class AppPhotoPage : ContentPage
{
    public AppPhotoPage(NonStandardDocumentLink photo)
    {
        NonStandardContentService.RequireDocumentAccess(photo);
        var sessionVersion = LabyrintheSession.Shared.Version;
        Title = photo.DisplayName;
        NavigationPage.SetHasNavigationBar(this, false);
        Shell.SetNavBarIsVisible(this, false);

        var header = new DetailPageHeader { HeaderText = photo.DisplayName };
        var image = new Image
        {
            Aspect = Aspect.AspectFit,
            Source = ImageSource.FromStream(() =>
            {
                LabyrintheSession.Shared.RequireVersion(sessionVersion);
                NonStandardContentService.RequireDocumentAccess(photo);
                return new MemoryStream(Convert.FromBase64String(photo.PersistentReference), writable: false);
            })
        };
        var layout = new Grid
        {
            RowDefinitions = [new RowDefinition(GridLength.Auto), new RowDefinition(GridLength.Star)]
        };
        layout.Add(header);
        layout.Add(image, 0, 1);
        Content = layout;
    }
}

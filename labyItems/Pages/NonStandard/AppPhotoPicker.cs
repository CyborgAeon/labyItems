using labyItems.Models.Documents;
using labyItems.Services;

namespace labyItems.Pages.NonStandard;

internal static class AppPhotoPicker
{
    public static async Task<DocumentReferenceCapture?> PickAsync(long sessionVersion)
    {
        const int maximumBytes = 12 * 1024 * 1024;
        FileResult? file;
        if (DeviceInfo.Platform == DevicePlatform.Android || DeviceInfo.Platform == DevicePlatform.iOS)
        {
            var photos = await MediaPicker.Default.PickPhotosAsync(new MediaPickerOptions { SelectionLimit = 1 });
            file = photos.FirstOrDefault();
        }
        else
        {
            file = await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose an app photo",
                FileTypes = DocumentReferenceService.AllowedImageTypes
            });
        }

        LabyrintheSession.Shared.RequireVersion(sessionVersion);
        if (file == null)
            return null;

        await using var source = await file.OpenReadAsync();
        using var photo = new MemoryStream();
        var buffer = new byte[81920];
        int count;
        while ((count = await source.ReadAsync(buffer)) > 0)
        {
            if (photo.Length + count > maximumBytes)
                throw new InvalidOperationException("Choose a photo smaller than 12 MB.");
            photo.Write(buffer, 0, count);
        }

        LabyrintheSession.Shared.RequireVersion(sessionVersion);
        if (photo.Length == 0)
            throw new InvalidOperationException("The selected photo is empty.");

        var name = Path.GetFileName(file.FileName);
        return new DocumentReferenceCapture(DocumentReferenceKinds.EmbeddedAppPhoto,
            Convert.ToBase64String(photo.GetBuffer(), 0, (int)photo.Length),
            null, null, name, name, file.ContentType);
    }
}

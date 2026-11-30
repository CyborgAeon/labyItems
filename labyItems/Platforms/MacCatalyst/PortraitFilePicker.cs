using Foundation;
using Microsoft.Maui.ApplicationModel;
using UIKit;
using UniformTypeIdentifiers;

namespace labyItems.Pages.Characters;

internal static class PortraitFilePicker
{
    internal static async Task<Stream?> OpenAsync()
    {
        var presenter = Platform.GetCurrentUIViewController()
            ?? throw new InvalidOperationException("The image picker is unavailable.");
        using var picker = new UIDocumentPickerViewController([UTType.CreateFromIdentifier("public.image")!], asCopy: false);
        var selected = new TaskCompletionSource<NSUrl?>(TaskCreationOptions.RunContinuationsAsynchronously);
        using var pickerDelegate = new SelectionDelegate(selected);
        picker.Delegate = pickerDelegate;
        presenter.PresentViewController(picker, true, null);

        var url = await selected.Task;
        if (url is null)
            return null;

        return await Task.Run<Stream>(() =>
        {
            var accessing = url.StartAccessingSecurityScopedResource();
            try
            {
                var path = url.Path ?? throw new IOException("The selected image has no file path.");
                using var input = File.OpenRead(path);
                var stream = new MemoryStream();
                try
                {
                    input.CopyTo(stream);
                    stream.Position = 0;
                    return stream;
                }
                catch
                {
                    stream.Dispose();
                    throw;
                }
            }
            finally
            {
                if (accessing)
                    url.StopAccessingSecurityScopedResource();
            }
        });
    }

    private sealed class SelectionDelegate(TaskCompletionSource<NSUrl?> selected) : UIDocumentPickerDelegate
    {
        public override void DidPickDocument(UIDocumentPickerViewController controller, NSUrl[] urls)
        {
            if (urls.Length > 0)
                selected.TrySetResult(urls[0]);
            else
                selected.TrySetException(new IOException("The file picker returned no image."));
        }

        public override void WasCancelled(UIDocumentPickerViewController controller)
            => selected.TrySetResult(null);
    }
}

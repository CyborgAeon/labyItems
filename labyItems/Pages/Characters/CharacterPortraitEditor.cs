using labyItems.Models;
using labyItems.Models.Documents;
using labyItems.Services;
#if IOS || MACCATALYST
using CoreGraphics;
using Foundation;
using ImageIO;
using UIKit;
using PhotoImage = CoreGraphics.CGImage;
#elif ANDROID
using Android.Graphics;
using Rect = Microsoft.Maui.Graphics.Rect;
using AndroidX.ExifInterface.Media;
using PhotoImage = Android.Graphics.Bitmap;
#else
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Processing;
using PhotoImage = SixLabors.ImageSharp.Image;
using PhotoRectangle = SixLabors.ImageSharp.Rectangle;
using PhotoSize = SixLabors.ImageSharp.Size;

#endif

namespace labyItems.Pages.Characters;

internal static class CharacterPortraitEditor
{
    private const int PreviewLimit = 2560;
    private const int PortraitSize = 512;

    public static async Task<bool> OpenAsync(Page host, Character character, long sessionVersion)
    {
        var session = LabyrintheSession.Shared;
        session.RequireVersion(sessionVersion);

        PhotoImage? image = null;
        try
        {
            var editor = new PortraitCropPage(
                LoadPreviewAsync,
                SaveCropAsync,
                character.AvatarStorageKind.Length > 0
                    ? () => SaveAsync(character, null, sessionVersion)
                    : null);
            await host.Navigation.PushAsync(editor);
            return await editor.Selection;
        }
        finally
        {
            image?.Dispose();
        }

        async Task<(byte[] Preview, int Width, int Height)?> LoadPreviewAsync(bool capture)
        {
            using var stream = await OpenPhotoStreamAsync(capture);
            session.RequireVersion(sessionVersion);
            if (stream is null)
                return null;

            var next = await Task.Run(() => LoadPhoto(stream));

            try
            {
                var preview = await RenderAsync(() => EncodeJpeg(next, 88));
                session.RequireVersion(sessionVersion);
                image?.Dispose();
                image = next;
                return (preview, (int)next.Width, (int)next.Height);
            }
            catch
            {
                next.Dispose();
                throw;
            }
        }

        async Task SaveCropAsync(Rect crop)
        {
            var source = image ?? throw new InvalidOperationException("Choose a portrait first.");
            var portrait = await RenderAsync(() => CreatePortrait(source, crop));
            await SaveAsync(character, portrait, sessionVersion);
        }
    }

    private static async Task<Stream?> OpenPhotoStreamAsync(bool capture)
    {
#if MACCATALYST
        if (!capture)
            return await PortraitFilePicker.OpenAsync();
#endif

        var photo = capture
            ? await CapturePhotoAsync()
            : await FilePicker.Default.PickAsync(new PickOptions
            {
                PickerTitle = "Choose a portrait",
                FileTypes = DocumentReferenceService.AllowedImageTypes
            });

        return photo is null ? null : await photo.OpenReadAsync();
    }

    private static Task<T> RenderAsync<T>(Func<T> render)
    {
#if IOS || MACCATALYST
        return MainThread.InvokeOnMainThreadAsync(render);
#else
        return Task.Run(render);
#endif
    }

    private static async Task SaveAsync(Character character, DocumentReferenceCapture? portrait, long sessionVersion)
    {
        var session = LabyrintheSession.Shared;
        var updatedUtc = await Task.Run(() =>
        {
            using var read = AccountDataAccess.Workspace?.BeginRead();
            session.RequireVersion(sessionVersion);
            var latest = LiteDbService.GetCharacterById(character.Id)
                ?? throw new InvalidOperationException("This character is no longer in the wallet.");
            ApplyPortrait(latest, portrait);
            LiteDbService.UpsertCharacter(latest);
            return latest.UpdatedUtc;
        });
        session.Publish(sessionVersion, () =>
        {
            ApplyPortrait(character, portrait);
            character.UpdatedUtc = updatedUtc;
        });
    }

    private static async Task<FileResult?> CapturePhotoAsync()
    {
        if (!MediaPicker.Default.IsCaptureSupported)
            throw new InvalidOperationException("This device does not support taking photos from the app.");

        return await MediaPicker.Default.CapturePhotoAsync(new MediaPickerOptions { Title = "Take a portrait" });
    }

    private static PhotoImage LoadPhoto(Stream stream)
    {
#if IOS || MACCATALYST
        using var data = NSData.FromStream(stream);
        using var source = CGImageSource.FromData(data);
        return source?.CreateThumbnail(0, new CGImageThumbnailOptions
        {
            CreateThumbnailFromImageAlways = true,
            CreateThumbnailWithTransform = true,
            MaxPixelSize = PreviewLimit
        }) ?? throw new InvalidOperationException("This photo could not be opened.");
#elif ANDROID
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        if (OperatingSystem.IsAndroidVersionAtLeast(28))
        {
            using var bytes = Java.Nio.ByteBuffer.Wrap(buffer.ToArray());
            using var source = ImageDecoder.CreateSource(bytes);
            using var listener = new PreviewDecodeListener();
            return ImageDecoder.DecodeBitmap(source, listener);
        }

        buffer.Position = 0;
        using var options = new BitmapFactory.Options { InJustDecodeBounds = true };
        BitmapFactory.DecodeStream(buffer, null, options);
        var sampleSize = 1;
        while (Math.Max(options.OutWidth, options.OutHeight) / sampleSize > PreviewLimit * 2)
            sampleSize *= 2;

        options.InJustDecodeBounds = false;
        options.InSampleSize = sampleSize;
        buffer.Position = 0;
        using var bitmap = BitmapFactory.DecodeStream(buffer, null, options)
            ?? throw new InvalidOperationException("This photo could not be opened.");
        buffer.Position = 0;
        using var exif = new ExifInterface(buffer);
        using var transform = new Matrix();
        if (exif.IsFlipped)
            transform.PostScale(-1, 1);
        transform.PostRotate(exif.RotationDegrees);
        var oriented = Bitmap.CreateBitmap(bitmap, 0, 0, bitmap.Width, bitmap.Height, transform, true);
        return ReferenceEquals(oriented, bitmap) ? bitmap.Copy(Bitmap.Config.Argb8888!, false)! : oriented;
#else
        var image = PhotoImage.Load(stream);
        try
        {
            image.Mutate(context => context.AutoOrient());
            if (Math.Max(image.Width, image.Height) > PreviewLimit)
            {
                image.Mutate(context => context.Resize(new ResizeOptions
                {
                    Size = new PhotoSize(PreviewLimit, PreviewLimit),
                    Mode = ResizeMode.Max
                }));
            }
            return image;
        }
        catch
        {
            image.Dispose();
            throw;
        }
#endif
    }

#if ANDROID
    private sealed class PreviewDecodeListener : Java.Lang.Object, ImageDecoder.IOnHeaderDecodedListener
    {
        public void OnHeaderDecoded(ImageDecoder decoder, ImageDecoder.ImageInfo info, ImageDecoder.Source source)
        {
            decoder.Allocator = ImageDecoderAllocator.Software;
            var longestSide = Math.Max(info.Size.Width, info.Size.Height);
            if (longestSide > PreviewLimit)
            {
                decoder.SetTargetSize(
                    Math.Max(1, info.Size.Width * PreviewLimit / longestSide),
                    Math.Max(1, info.Size.Height * PreviewLimit / longestSide));
            }
        }
    }
#endif

    private static DocumentReferenceCapture CreatePortrait(PhotoImage image, Rect crop)
    {
        var side = Math.Clamp((int)Math.Round(crop.Width), 1, (int)Math.Min(image.Width, image.Height));
        var x = Math.Clamp((int)Math.Round(crop.Center.X - side / 2.0), 0, (int)image.Width - side);
        var y = Math.Clamp((int)Math.Round(crop.Center.Y - side / 2.0), 0, (int)image.Height - side);
#if IOS || MACCATALYST
        using var clipped = image.WithImageInRect(new CGRect(x, y, side, side))
            ?? throw new InvalidOperationException("This portrait could not be cropped.");
        using var photo = UIImage.FromImage(clipped);
        using var format = new UIGraphicsImageRendererFormat { Scale = 1, Opaque = true };
        using var renderer = new UIGraphicsImageRenderer(new CGSize(PortraitSize, PortraitSize), format);
        using var jpeg = renderer.CreateJpeg((System.Runtime.InteropServices.NFloat)0.88, _ =>
            photo.Draw(new CGRect(0, 0, PortraitSize, PortraitSize)));
        var bytes = jpeg.ToArray();
#elif ANDROID
        using var portrait = Bitmap.CreateBitmap(PortraitSize, PortraitSize, Bitmap.Config.Argb8888!);
        using var canvas = new Canvas(portrait);
        using var source = new Android.Graphics.Rect(x, y, x + side, y + side);
        using var destination = new Android.Graphics.Rect(0, 0, PortraitSize, PortraitSize);
        using var paint = new Android.Graphics.Paint(PaintFlags.FilterBitmap);
        canvas.DrawBitmap(image, source, destination, paint);
        var bytes = EncodeJpeg(portrait, 88);
#else
        using var clipped = image.Clone(context => context
            .Crop(new PhotoRectangle(x, y, side, side))
            .Resize(PortraitSize, PortraitSize));
        var bytes = EncodeJpeg(clipped, 88);
#endif
        return new DocumentReferenceCapture(
            DocumentReferenceKinds.EmbeddedPortrait, Convert.ToBase64String(bytes),
            null, null, null, "portrait.jpg", "image/jpeg");
    }

    private static byte[] EncodeJpeg(PhotoImage image, int quality)
    {
#if IOS || MACCATALYST
        using var photo = UIImage.FromImage(image);
        using var data = photo.AsJPEG((System.Runtime.InteropServices.NFloat)(quality / 100.0))
            ?? throw new InvalidOperationException("This photo could not be previewed.");
        return data.ToArray();
#else
        using var stream = new MemoryStream();
#if ANDROID
        if (!image.Compress(Bitmap.CompressFormat.Jpeg!, quality, stream))
            throw new InvalidOperationException("This photo could not be encoded.");
#else
        image.Save(stream, new JpegEncoder { Quality = quality });
#endif
        return stream.ToArray();
#endif
    }

    private static void ApplyPortrait(Character character, DocumentReferenceCapture? portrait)
    {
        character.AvatarStorageKind = portrait?.StorageKind ?? string.Empty;
        character.AvatarPersistentReference = portrait?.PersistentReference ?? string.Empty;
        character.AvatarSourceUri = portrait?.SourceUri ?? string.Empty;
        character.AvatarAccessReference = portrait?.AccessReference ?? string.Empty;
        character.AvatarDisplayPath = portrait?.DisplayPath ?? string.Empty;
        character.AvatarFileName = portrait?.FileName ?? string.Empty;
        character.AvatarContentType = portrait?.ContentType ?? string.Empty;
    }
}

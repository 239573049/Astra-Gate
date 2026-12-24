using AwAUI.Graphics;
using AwAUI.Imaging;
using AwAUI.Platform;

namespace Astra.Desktop.Components.Overview;

/// <summary>Where a rendered bill goes: the OS save dialog and clipboard in the app, a stand-in in tests.</summary>
public interface IBillImageTarget
{
    /// <summary>Saves <paramref name="image"/> as a PNG under a name the user confirms; false when they cancelled.</summary>
    Task<bool> SaveAsync(string suggestedName, Bitmap image);

    /// <summary>Puts <paramref name="image"/> on the clipboard; false when there is no clipboard.</summary>
    Task<bool> CopyAsync(Bitmap image);
}

/// <summary>The save dialog and clipboard of a window's <paramref name="platform"/>.</summary>
internal sealed class PlatformBillImageTarget(PlatformServices platform) : IBillImageTarget
{
    /// <inheritdoc />
    public async Task<bool> SaveAsync(string suggestedName, Bitmap image)
    {
        var options = new FilePickerOptions { SuggestedFileName = suggestedName, DefaultExtension = "png" };
        options.FileTypes.Add(new FilePickerFileType("PNG") { Patterns = { "*.png" }, MimeTypes = { "image/png" }, AppleUniformTypeIdentifiers = { "public.png" } });
        var picked = await platform.Files.PickSaveFileAsync(options);
        switch (picked.Status)
        {
            case PickerStatus.Cancelled: return false;
            case PickerStatus.Failed: throw new IOException(picked.Error?.Message, picked.Error);
            case PickerStatus.Unsupported: throw new NotSupportedException(picked.Error?.Message);
            case PickerStatus.Ok: break;
            default: throw new InvalidOperationException(picked.Status.ToString());
        }
        await using var stream = await picked.Value!.OpenWriteAsync();
        // A larger file replaced by this one must not keep its tail.
        if (stream.CanSeek) stream.SetLength(0);
        await stream.WriteAsync(PngCodec.Encode(image));
        return true;
    }

    /// <inheritdoc />
    /// <remarks>AwAUI writes the picture to the pasteboard at once instead of promising it, so it can be pasted after the bitmap is gone (and after this app).</remarks>
    public Task<bool> CopyAsync(Bitmap image) => platform.Clipboard.SetImageAsync(image);
}

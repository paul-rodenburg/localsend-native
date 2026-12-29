using Microsoft.UI;
using Microsoft.Windows.Storage.Pickers;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace LocalSend;

/// <summary>Lets the user choose what to send.</summary>
internal static class Pickers
{
    public static async Task<IReadOnlyList<string>> PickFiles(WindowId window) =>
        [.. (await new FileOpenPicker(window).PickMultipleFilesAsync()).Select(f => f.Path)];

    public static async Task<string?> PickFolder(WindowId window) => (await new FolderPicker(window).PickSingleFolderAsync())?.Path;

    public static bool CanRead(DataPackageView data) => data.Contains(StandardDataFormats.StorageItems)
        || data.Contains(StandardDataFormats.WebLink) || data.Contains(StandardDataFormats.Text) || data.Contains(StandardDataFormats.Bitmap);

    /// <summary>What was copied or dropped, or nothing if it cannot be sent.</summary>
    public static async Task<Item[]> Read(DataPackageView data)
    {
        if (data.Contains(StandardDataFormats.StorageItems))
        {
            var paths = (await data.GetStorageItemsAsync()).Select(i => i.Path).Where(p => p != "").ToList();
            if (paths.Count > 0) return Selection.ItemsOf(paths);
        }
        if (data.Contains(StandardDataFormats.WebLink)) return [new(Text: (await data.GetWebLinkAsync()).AbsoluteUri)];
        if (data.Contains(StandardDataFormats.Text) && await data.GetTextAsync() is { } text && !string.IsNullOrWhiteSpace(text))
            return [new(Text: text.ReplaceLineEndings("\n"))];
        if (!data.Contains(StandardDataFormats.Bitmap)) return [];
        var png = await ReadPng(await data.GetBitmapAsync());
        var path = Path.Combine(App.Core.Settings.DataFolder, "Clipboard", $"{App.Core.T["Pasted image"]} {DateTime.Now:yyyy-MM-dd HH.mm.ss}.png");
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        await File.WriteAllBytesAsync(path, png);
        return [new(path)];
    }

    public static void Copy(string text)
    {
        var data = new DataPackage();
        data.SetText(text);
        data.SetData("LocalSend.Private", "1");
        Clipboard.SetContent(data);
        // Keeps the text available after the app exits.
        Clipboard.Flush();
    }

    private static async Task<byte[]> ReadPng(RandomAccessStreamReference reference)
    {
        using var source = await reference.OpenReadAsync();
        var bitmap = await (await BitmapDecoder.CreateAsync(source)).GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Straight);
        using var target = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, target);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync();
        target.Seek(0);
        using var memory = new MemoryStream();
        await target.AsStreamForRead().CopyToAsync(memory);
        return memory.ToArray();
    }
}

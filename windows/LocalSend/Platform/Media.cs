using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Graphics.Imaging;
using Windows.Media.Capture;
using Windows.Media.MediaProperties;
using Windows.Storage.Streams;

namespace LocalSend;

internal static class Media
{
    internal static async Task<string?> ConvertPhoto(string path)
    {
        var target = Path.Combine(Path.GetTempPath(), $"LocalSend-{Guid.NewGuid()}.jpg");
        try
        {
            await using var input = File.OpenRead(path);
            var decoder = await BitmapDecoder.CreateAsync(input.AsRandomAccessStream());
            using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore,
                new BitmapTransform(), ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb);
            await using var output = File.Create(target);
            var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.JpegEncoderId, output.AsRandomAccessStream());
            encoder.SetSoftwareBitmap(bitmap);
            await encoder.FlushAsync();
            return target;
        }
        catch (Exception e)
        {
            Log.Warning("JPEG conversion unavailable", e);
            try { File.Delete(target); } catch (Exception cleanup) { Log.Warning("Could not remove incomplete JPEG", cleanup); }
            return null;
        }
    }

    internal static async Task Import(string path)
    {
        var library = FileNames.GuessType(path) switch
        {
            FileType.Image => Environment.SpecialFolder.MyPictures,
            FileType.Video => Environment.SpecialFolder.MyVideos,
            _ => (Environment.SpecialFolder?)null,
        };
        if (library == null) return;
        try
        {
            var root = Environment.GetFolderPath(library.Value);
            if (root == "" || path.StartsWith(root + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)) return;
            var folder = Directory.CreateDirectory(Path.Combine(root, "LocalSend"));
            var target = Path.Combine(folder.FullName, Path.GetFileName(path));
            if (File.Exists(target)) target = Path.Combine(folder.FullName, $"{Guid.NewGuid()}{Path.GetExtension(path)}");
            await Task.Run(() => File.Copy(path, target));
        }
        catch (Exception e) { App.Window.Notify(e.Message); }
    }

    public static async Task<string?> Scan()
    {
        var t = App.Core.T;
        var image = new Image { Width = 400, Height = 300 };
        var dialog = new ContentDialog { Title = t["Scan with the Camera"], Content = image, CloseButtonText = t["Cancel"] };
        using var camera = new MediaCapture();
        try
        {
            await camera.InitializeAsync(new MediaCaptureInitializationSettings { StreamingCaptureMode = StreamingCaptureMode.Video });
            var closed = App.Window.Dialogs.Show(dialog);
            var reader = new ZXing.BarcodeReaderGeneric { AutoRotate = true };
            while (!closed.IsCompleted)
            {
                using var stream = new InMemoryRandomAccessStream();
                await camera.CapturePhotoToStreamAsync(ImageEncodingProperties.CreateJpeg(), stream);
                stream.Seek(0);
                var preview = new BitmapImage { DecodePixelWidth = 640 };
                await preview.SetSourceAsync(stream);
                image.Source = preview;
                stream.Seek(0);
                var decoder = await BitmapDecoder.CreateAsync(stream);
                var pixels = await decoder.GetPixelDataAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Ignore, new BitmapTransform(),
                    ExifOrientationMode.IgnoreExifOrientation, ColorManagementMode.DoNotColorManage);
                var bytes = pixels.DetachPixelData();
                var result = await Task.Run(() => reader.Decode(bytes, (int)decoder.PixelWidth, (int)decoder.PixelHeight,
                    ZXing.RGBLuminanceSource.BitmapFormat.BGRA32));
                if (!closed.IsCompleted && result?.Text?.StartsWith("localsend-native://pair?", StringComparison.Ordinal) == true)
                    return result.Text;
                await Task.Delay(180);
            }
        }
        catch (Exception e) { App.Window.Notify(e.Message); }
        finally { dialog.Hide(); }
        return null;
    }
}

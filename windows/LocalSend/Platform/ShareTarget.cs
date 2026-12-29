using System.Text.Json;
using Windows.ApplicationModel;
using Windows.ApplicationModel.Activation;
using Windows.ApplicationModel.DataTransfer;

namespace LocalSend;

/// <summary>Reads what another app shares through the share dialog of Windows.</summary>
internal static class ShareTarget
{
    /// <summary>The shared content as command line arguments, which can be handed to a running instance.</summary>
    public static string[] Arguments()
    {
        try
        {
            // Throws without the package that the installer registers.
            _ = Package.Current.Id;
        }
        catch (InvalidOperationException)
        {
            return [];
        }

        if (AppInstance.GetActivatedEventArgs() is not ShareTargetActivatedEventArgs { ShareOperation: { } operation })
        {
            return [];
        }
        // The main thread cannot wait for these operations itself.
        var share = Task.Run(async () =>
        {
            var data = operation.Data;
            string? content = null;
            object[]? attachments = null;
            if (data.Contains(StandardDataFormats.Text))
            {
                content = await data.GetTextAsync();
            }
            if (data.Contains(StandardDataFormats.WebLink))
            {
                content = (await data.GetWebLinkAsync()).ToString();
            }
            if (data.Contains(StandardDataFormats.StorageItems))
            {
                attachments = [.. (await data.GetStorageItemsAsync()).Select(i => new { type = 3, path = i.Path })];
            }
            return JsonSerializer.Serialize(new { content, attachments }, Native.Json);
        }).GetAwaiter().GetResult();
        return ["--share", share];
    }
}

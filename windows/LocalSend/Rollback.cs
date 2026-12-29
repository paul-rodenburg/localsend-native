using System.Runtime.InteropServices;
using Velopack;

namespace LocalSend;

/// <summary>Offers to restore the previous version if an update does not start.</summary>
internal static partial class Rollback
{
    private static string? file;
    private static LaunchRecord? launch;

    /// <summary>Runs before WinUI, because a broken update may never show a window.</summary>
    public static void CheckLaunch(Settings settings)
    {
        var t = new Strings(LocalSendApp.LocaleOf(settings));
        try
        {
            if (new UpdateManager(new ReleaseSource()) is not { IsInstalled: true, CurrentVersion: { } current })
            {
                return;
            }
            file = Path.Combine(Path.GetDirectoryName(settings.FilePath)!, "launch.json");
            launch = LaunchRecord.Begin(file, $"{current.Major}.{current.Minor}.{current.Patch}");
            if (!launch.OfferRollback)
            {
                return;
            }
            const uint YesNo = 0x4, Yes = 6;
            if (Show(Updater.Text(t["Version {0} did not start correctly. Download and restore an earlier version?"], launch.Version), YesNo) != Yes)
            {
                Succeeded();
                return;
            }
            var previous = Task.Run(async () =>
            {
                using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(10));
                foreach (var release in (await ReleaseCatalog.List(timeout.Token)).Where(v => v is { Installable: true, Prerelease: false } && v.Version < current))
                {
                    if (await ReleaseCatalog.Find(release, timeout.Token) is var (manager, update))
                    {
                        await manager.DownloadUpdatesAsync(update, null, timeout.Token);
                        return (manager, update.TargetFullRelease);
                    }
                }
                return ((UpdateManager, VelopackAsset)?)null;
            }).GetAwaiter().GetResult();
            if (previous is not var (found, package))
            {
                Show(t["No compatible earlier stable release was found."]);
                return;
            }
            settings.AutomaticUpdates = false;
            found.ApplyUpdatesAndRestart(package);
        }
        catch (Exception e)
        {
            Log.Error("Could not check the last starts", e);
            if (launch?.OfferRollback == true)
            {
                Show(t["Could not restore an earlier version."] + "\n" + e.Message);
            }
        }
    }

    /// <summary>The app has a working window.</summary>
    public static void Succeeded()
    {
        launch?.Succeed(file!);
        launch = null;
    }

    private static int Show(string text, uint type = 0)
    {
        const uint Warning = 0x30;
        return MessageBox(0, text, "LocalSend", type | Warning);
    }

    [LibraryImport("user32", EntryPoint = "MessageBoxW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int MessageBox(nint window, string text, string caption, uint type);
}

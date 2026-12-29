using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Velopack;

namespace LocalSend;

/// <summary>
/// Finds, downloads and installs releases from GitHub. This is only possible if the app was installed by the setup of build.ps1, or
/// comes from its portable zip.
/// </summary>
internal sealed class Updater(MainWindow window)
{
    private static Strings T => App.Core.T;

    private static Settings Settings => App.Core.Settings;

    private UpdateManager manager = Create();
    private CancellationTokenSource? restoring;
    private bool checking;
    private DateTime? lastCheck;

    /// <summary>Is a function, because the language can change.</summary>
    private Func<string>? status;

    /// <summary>The state changed.</summary>
    public event Action? Changed;

    public bool IsInstalled => manager.IsInstalled;

    /// <summary>For example "Version 1.0.0 (1) · Installed".</summary>
    public string VersionText
    {
        get
        {
            var version = Text(T["Version {0}"], $"{CurrentVersion} ({AppInfo.BuildNumber})");
            return manager is { IsInstalled: true, IsPortable: false } ? $"{version} · {T["Installed"]}" : version;
        }
    }

    public SemanticVersion CurrentVersion => manager.CurrentVersion ?? SemanticVersion.Parse(AppInfo.Version);

    public string? Status => status == null ? null : status() + (lastCheck is { } time ? " " + Text(T["Checked {0}."], $"{time:g}") : "");

    public bool CanCheck => !checking && !IsRestoring;

    public bool IsRestoring => restoring != null;

    /// <summary>There is a newer version.</summary>
    public bool IsAvailable { get; private set; }

    /// <summary>The downloaded version, which only needs a restart.</summary>
    public VelopackAsset? Ready { get; private set; }

    /// <summary>A transfer would be interrupted.</summary>
    private static bool IsBusy => App.Core.Busy || App.Core.Status?.Link != null;

    private bool CanPrompt => window.IsShown && !window.Dialogs.IsOpen && !IsBusy;

    /// <summary>Looks for an update after the app was started.</summary>
    public async Task Start()
    {
        if (!manager.IsInstalled)
        {
            return;
        }
        if (manager.UpdatePendingRestart is { } pending)
        {
            SetAvailable(true, pending);
        }
        if (Settings.AutomaticUpdates)
        {
            await Check(manual: false);
        }
    }

    public void SetPrereleases(bool value)
    {
        Settings.Prereleases = value;
        manager = Create();
        SetAvailable(false);
        SetStatus(null);
    }

    /// <summary>Downloads the latest version. The user is asked before, unless the check was automatic.</summary>
    public async Task Check(bool manual)
    {
        if (!CanCheck)
        {
            return;
        }
        if (!manager.IsInstalled)
        {
            SetStatus(() => T["Install LocalSend using the Velopack installer to enable updates."]);
            return;
        }
        checking = true;
        SetStatus(() => T["Checking for updates…"]);
        var downloading = false;
        try
        {
            var update = await manager.CheckForUpdatesAsync();
            lastCheck = DateTime.Now;
            if (update == null)
            {
                SetAvailable(false);
                SetStatus(() => T["You’re up to date."]);
                return;
            }
            var package = update.TargetFullRelease;
            var version = package.Version.ToString();
            SetAvailable(true, Ready?.Version == package.Version ? Ready : null);
            SetStatus(() => Text(T["Version {0} is available."], version));
            if (manual && (!CanPrompt
                || !await Dialogs.Confirm(Text(T["Update to {0}"], version), Notes(package.NotesMarkdown), T["Download update"], T["Later"])))
            {
                return;
            }
            downloading = true;
            await manager.DownloadUpdatesAsync(update, percent => window.DispatcherQueue.TryEnqueue(() =>
            {
                if (downloading)
                {
                    SetStatus(() => Text(T["Downloading update · {0}"], $"{percent / 100.0:P0}"));
                }
            }));
            downloading = false;
            SetAvailable(true, package);
            SetStatus(() => T["Update downloaded."]);
            // Otherwise it stays available in the sidebar, and is installed on the next start.
            await Offer();
        }
        catch (Exception e)
        {
            Log.Warning("Could not update the app", e);
            SetStatus(() => T["Couldn’t check for or install updates."]);
            if (manual && CanPrompt)
            {
                await Dialogs.Message(T["Updates"],
                    e is NoReleasesException ? T["No Windows updates have been published on GitHub yet."] : downloading ? T["Couldn’t download the update. Check your connection and free disk space, then try again."] : T["Couldn’t check GitHub Releases. Check your connection or try again later."]);
            }
        }
        finally
        {
            downloading = false;
            checking = false;
            Changed?.Invoke();
        }
    }

    /// <summary>The user wants to install the downloaded update.</summary>
    public async Task Install()
    {
        if (IsBusy || !CanCheck)
        {
            // Shows what is preventing it.
            window.ShowUpdates();
            if (IsBusy)
            {
                SetStatus(() => T["Finish the transfer before updating."]);
            }
            return;
        }
        await Offer();
    }

    /// <summary>Installs another version. Its download can be cancelled with <see cref="CancelRestore"/>.</summary>
    public async Task Restore(PublishedVersion version)
    {
        if (!CanCheck)
        {
            return;
        }
        window.ShowUpdates();
        if (IsBusy)
        {
            SetStatus(() => T["Finish the transfer before updating."]);
            return;
        }
        using var source = new CancellationTokenSource();
        restoring = source;
        try
        {
            SetStatus(() => T["Checking for updates…"]);
            var (found, update) = await ReleaseCatalog.Find(version, source.Token) ?? throw new InvalidDataException($"{version.Tag} has no package");
            await found.DownloadUpdatesAsync(update, percent => window.DispatcherQueue.TryEnqueue(() =>
            {
                if (restoring == source && !source.IsCancellationRequested)
                {
                    SetStatus(() => Text(T["Downloading update · {0}"], $"{percent / 100.0:P0}"));
                }
            }), source.Token);
            source.Token.ThrowIfCancellationRequested();
            string Ready() => Text(T["Version {0} is ready to restore"], $"{version.Version}");
            SetStatus(Ready);
            if (CanPrompt && await Dialogs.Confirm(Ready(), Ui.Column(8, Ui.Text(T["LocalSend downloads this version and restarts. Automatic updates are turned off so it stays installed. Settings and features added later may be unavailable."]), SelectionHint()), T["Restart now"]) && !IsBusy)
            {
                // Otherwise the restored version would update itself straight away.
                Settings.AutomaticUpdates = false;
                await Restart(found, update.TargetFullRelease);
            }
        }
        catch (OperationCanceledException) when (source.IsCancellationRequested)
        {
            SetStatus(() => T["Stopped"]);
        }
        catch (Exception e)
        {
            Log.Warning("Could not restore a version", e);
            SetStatus(() => T["Couldn’t get this version from GitHub. Check your internet connection and try again."]);
        }
        finally
        {
            restoring = null;
            Changed?.Invoke();
        }
    }

    public void CancelRestore() => restoring?.Cancel();

    internal static string Text(string text, string value) => text.Replace("{0}", value);

    private static UpdateManager Create() => new(new ReleaseSource(Settings.Prereleases));

    private static ScrollViewer Notes(string? markdown) => new() { Content = MarkdownView.Render(markdown), MaxHeight = 440 };

    private static TextBlock? SelectionHint() => App.Core.Selection.Files.Count == 0 ? null : Ui.Text(T["Restarting clears the selection. Your files stay intact."], "Secondary");

    private async Task Offer()
    {
        if (Ready is { } package && CanPrompt
            && await Dialogs.Confirm(Text(T["Update ready · {0}"], $"{package.Version}"), Ui.Column(8, SelectionHint(), Notes(package.NotesMarkdown)),
                T["Restart now"], T["Later"])
            && !IsBusy)
        {
            await Restart(manager, package);
        }
    }

    private async Task Restart(UpdateManager source, VelopackAsset package)
    {
        // Replaces the files once this process has ended.
        source.WaitExitThenApplyUpdates(package);
        await window.Exit();
    }

    private void SetStatus(Func<string>? value)
    {
        status = value;
        Changed?.Invoke();
    }

    private void SetAvailable(bool available, VelopackAsset? ready = null)
    {
        IsAvailable = available;
        Ready = ready;
        Changed?.Invoke();
    }
}

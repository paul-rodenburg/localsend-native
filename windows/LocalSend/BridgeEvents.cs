using System.Text.Json;
using Microsoft.Windows.AppNotifications;
using Microsoft.Windows.AppNotifications.Builder;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;
using Windows.Networking.Connectivity;
using Windows.System;
using Microsoft.UI.Xaml;
using Microsoft.Windows.System.Power;
using Prompt = LocalSend.Dialogs;

namespace LocalSend;

public sealed partial class MainWindow
{
    private bool notifications;
    private NetworkName? network;
    private readonly DispatcherTimer refreshTimer = new() { Interval = TimeSpan.FromSeconds(30) };
    private readonly Dictionary<string, string> pendingActions = [];

    private void InitializeBridge()
    {
        Core.Changed += Changed;
        Core.Interaction += (kind, e) => Interact(kind, e).Forget();
        var queue = DispatcherQueue;
        Native.Start(json => queue.TryEnqueue(() =>
        {
            try { Core.Handle(json); }
            catch (Exception error) { Log.Error("Could not handle a bridge event", error); Notify(error.Message); }
        }));
        Core.Start();
        ReportNetwork().Forget();
        NetworkInformation.NetworkStatusChanged += NetworkChanged;
        // Devices that left stay visible until the next search. Without a window, the queue needs it less often.
        refreshTimer.Tick += (_, _) =>
        {
            refreshTimer.Interval = TimeSpan.FromSeconds(AppWindow.IsVisible && !IsMinimized ? 30 : 60);
            Native.Send(new { command = "refresh", scan = false });
        };
        refreshTimer.Start();
        PowerManager.SystemSuspendStatusChanged += PowerChanged;
        // Reports a new name or time zone.
        Activated += (_, e) => { if (e.WindowActivationState != WindowActivationState.Deactivated) Core.Start(); };
        Clipboard.ContentChanged += ClipboardChanged;
        SingleInstance.Listen(args =>
        {
            ShowToFront();
            HandleArguments(args).Forget();
        }).Forget();
        if (!Core.Settings.IsPortable)
        {
            try { ShellIntegration.RegisterProtocol(); }
            catch (Exception e) { Log.Warning("Could not register native links", e); }
        }
        try
        {
            AppNotificationManager.Default.NotificationInvoked += NotificationInvoked;
            AppNotificationManager.Default.Register();
            notifications = true;
        }
        catch (Exception e) { Log.Warning("Notifications unavailable", e); }
    }

    private void ShutdownBridge()
    {
        Clipboard.ContentChanged -= ClipboardChanged;
        NetworkInformation.NetworkStatusChanged -= NetworkChanged;
        PowerManager.SystemSuspendStatusChanged -= PowerChanged;
        refreshTimer.Stop();
        if (notifications) AppNotificationManager.Default.Unregister();
        ShellIntegration.KeepAwake(false);
    }

    private void PowerChanged(object? sender, object args) => DispatcherQueue.TryEnqueue(() =>
    {
        if (PowerManager.SystemSuspendStatus is SystemSuspendStatus.AutoResume or SystemSuspendStatus.ManualResume) Native.Send(new { command = "restart" });
    });

    private void NetworkChanged(object sender) => DispatcherQueue.TryEnqueue(async () =>
    {
        await ReportNetwork();
        Native.Send(new { command = "restart" });
    });

    private async Task ReportNetwork()
    {
        try { network = await Task.Run(() => CurrentNetwork.Identify(Core.T)); }
        catch (Exception e) { network = null; Log.Warning("Cannot identify network", e); }
        Native.Send(new { command = "network", network });
    }

    private async void ClipboardChanged(object? sender, object args)
    {
        if (Core.Options is not { ShareClipboard: true, Encryption: true, Compatibility: false }) return;
        try
        {
            var data = Clipboard.GetContent();
            if (!data.Contains(StandardDataFormats.Text) || data.AvailableFormats.Any(format =>
                format is "ExcludeClipboardContentFromMonitorProcessing" or "CanIncludeInClipboardHistory" or "CanUploadToCloudClipboard"
                or "Clipboard Viewer Ignore" or "LocalSend.Private" or "Password" or "KeePassXC")) return;
            var text = await data.GetTextAsync();
            if (text.Length != 0 && Core.Options is { ShareClipboard: true, Encryption: true, Compatibility: false })
                Native.Send(new { command = "clipboard", text });
        }
        catch (Exception e) { Log.Warning("Clipboard unavailable", e); }
    }

    private void Changed(string kind)
    {
        if (kind == "knownDevices" && !Core.Settings.IsPortable) UpdateJumpList().Forget();
        if (kind is "transfer" or "state")
        {
            var arrived = Core.Transfers.Values.Where(t => t is { Incoming: true, Done: false } && !transferItems.ContainsKey(t.Id)).MaxBy(t => t.Start);
            UpdateTransfers();
            if (arrived != null && !Dialogs.IsOpen) SelectTransfer(arrived.Id);
        }
        if (kind is "status" or "visibility" or "settings") UpdateIdentity();
        if (kind is "requestEnded" or "transfer")
        {
            foreach (var (token, id) in pendingActions.ToArray())
            {
                if (Core.Requests.ContainsKey(id)) continue;
                pendingActions.Remove(token);
                AppNotificationManager.Default.RemoveByTagAsync(token).AsTask().Forget();
            }
        }
        if (kind is "state" or "transfer" or "progress")
        {
            var active = Core.Transfers.Values.Where(t => t.State == "active").ToArray();
            if (active.Length == 0) Taskbar.Clear();
            else Taskbar.ShowProgress(active.Average(t => t.Fraction));
            if (kind != "progress") ShellIntegration.KeepAwake(active.Length > 0);
        }
        if (kind is "status" or "state" or "transfer") UpdateStatus();
        else if (kind == "progress")
        {
            updateBar();
            UpdateProgress();
        }
    }

    private Action updateBar = () => { };

    /// <summary>Shows a problem with the server above every page, and the running transfer below all others.</summary>
    private void UpdateStatus()
    {
        var t = Core.T;
        var status = Core.Status;
        problem.IsOpen = status?.Error != null;
        if (status?.Error != null)
        {
            problem.Message = status.PortInUse
                ? t.Format("Port {0} is used by another app, often another copy of LocalSend. Nearby devices cannot reach this Mac.", status.Port) : status.Error;
            var next = status.Port < 65535 ? status.Port + 1 : Address.DefaultPort;
            problem.Content = Ui.Row(8, status.PortInUse ? Ui.Button(t.Format("Use Port {0}", next), null, () => Core.Change(Core.Options with { Port = next })) : null,
                Ui.Button(t["Try Again"], null, () => Native.Send(new { command = "restart" })));
            ((StackPanel)problem.Content).Margin = new Thickness(0, 0, 0, 12);
        }
        items[(int)HomeTab.Link].InfoBadge = status?.Link == null ? null : new InfoBadge();

        updateBar = () => { };
        transferBar.Visibility = Newest is { } transfer && SelectedTransfer != transfer.Id ? Visibility.Visible : Visibility.Collapsed;
        if (transferBar.Visibility == Visibility.Collapsed) return;
        transfer = Newest!;
        var details = Ui.Text("", "Secondary");
        var bar = new ProgressBar { Maximum = 1, IsIndeterminate = transfer.State != "active" };
        updateBar = () =>
        {
            var more = Core.Active.Count() - 1;
            details.Text = more > 0 ? t.Format("{0} more", more) : transfer.Details(t);
            bar.Value = transfer.Fraction;
        };
        updateBar();
        transferBar.Child = Ui.Fill(1, 14, Ui.Icon(Glyph.Of(transfer.Device), 22, "AccentIcon"),
            Ui.Column(6, Ui.Fill(0, 12, Ui.Line(transfer.Title(t), "BodyStrongTextBlockStyle"), details), bar),
            Ui.IconButton(Glyph.Cancel, t["Cancel"], () => Native.Send(new { command = "cancel", id = transfer.Id })));
    }

    private async Task UpdateJumpList()
    {
        // App identity is available when the signed share-target package is installed.
        if (!Windows.UI.StartScreen.JumpList.IsSupported()) return;
        var list = await Windows.UI.StartScreen.JumpList.LoadCurrentAsync();
        list.Items.Clear();
        foreach (var device in Core.Known.Where(d => d.Favorite && !d.Blocked).Take(10))
        {
            var link = "localsend-native://send?to=" + Uri.EscapeDataString(device.Fingerprint);
            list.Items.Add(Windows.UI.StartScreen.JumpListItem.CreateWithArguments(link, Core.T.Format("Send to {0}", device.Name)));
        }
        await list.SaveAsync();
    }

    /// <summary>Notifications appear while the app is in the background.</summary>
    private bool Toast(string title, string text, Action<AppNotificationBuilder, string>? add = null)
    {
        if (!notifications || !Core.Settings.Notifications || (AppWindow.IsVisible && !IsMinimized && GetForegroundWindow() == handle)) return false;
        try
        {
            var token = Guid.NewGuid().ToString("N")[..16];
            var builder = new AppNotificationBuilder().SetTag(token).AddText(title).AddText(text);
            add?.Invoke(builder, token);
            AppNotificationManager.Default.Show(builder.BuildNotification());
            return true;
        }
        catch (Exception e) { Log.Warning("Could not show a notification", e); return false; }
    }

    private bool Toast(Request request)
    {
        if (request.Message is { } message)
            return Toast(request.Device.Name, message, (builder, token) =>
            {
                texts[token] = message;
                builder.AddButton(new AppNotificationButton(Core.T["Copy"]).AddArgument("copy", token));
            });
        var what = request.Files.Length == 1 ? request.Files[0].Name : Core.T.Files(request.Files.Length);
        return Toast(request.Device.Name, Core.T.Format("Wants to send you {0} ({1}).", what, Format.FileSize(request.Files.Sum(f => f.Size))), (builder, token) =>
        {
            pendingActions[token] = request.Id;
            builder.AddButton(new AppNotificationButton(Core.T["Accept"]).AddArgument("accept", token))
                .AddButton(new AppNotificationButton(Core.T["Decline"]).AddArgument("decline", token));
        });
    }

    private bool Toast(Transfer transfer) => Toast(transfer.Title(Core.T), transfer.Error ?? transfer.Details(Core.T), (builder, token) =>
    {
        if (transfer.SavedPaths.FirstOrDefault() is not { } path) return;
        texts[token] = path;
        builder.AddButton(new AppNotificationButton(Core.T["Show in Folder"]).AddArgument("show", token));
    });

    /// <summary>What the buttons of notifications are about.</summary>
    private readonly Dictionary<string, string> texts = [];

    private void NotificationInvoked(AppNotificationManager sender, AppNotificationActivatedEventArgs args) =>
        DispatcherQueue.TryEnqueue(() =>
        {
            foreach (var (action, token) in args.Arguments)
            {
                if (action is "accept" or "decline" && pendingActions.TryGetValue(token, out var id) && Core.Requests.TryGetValue(id, out var request))
                {
                    Core.Answer(id, action == "accept" ? [.. request.Files.Select(f => f.Id)] : null);
                    return;
                }
                if (action is "copy" or "show" && texts.TryGetValue(token, out var text))
                {
                    if (action == "copy") Pickers.Copy(text);
                    else ShellIntegration.ShowInFolder(text);
                    return;
                }
            }
            ShowToFront();
        });

    private async Task Interact(string kind, JsonElement e)
    {
        string? Value(string key) => e.TryGetProperty(key, out var value) ? value.GetString() : null;
        var id = Value("id")!;
        var error = Value("error");
        var t = Core.T;
        switch (kind)
        {
            case "request":
                var request = e.Deserialize<Request>(Native.Json)!;
                if (!Toast(request)) ShowToFront();
                if (request.Message is { } message) await Prompt.Received(request.Device, message);
                else await Prompt.Request(request);
                break;
            case "state":
                if (Value("state") is "pin" or "pinInvalid")
                {
                    ShowToFront();
                    if (await Prompt.Pin(Core.Transfers[id].Device.Name, Value("state") == "pinInvalid") is { } pin)
                        Native.Send(new { command = "pin", id, pin });
                    else Native.Send(new { command = "cancel", id });
                }
                else if (Core.Transfers.TryGetValue(id, out var transfer) && transfer.Done && transfer.State != "cancelled"
                    && !Toast(transfer) && SelectedTransfer != id) Notify(error ?? transfer.Title(t));
                break;
            case "downloadRequest":
                ShowToFront();
                SelectTab(HomeTab.Link);
                break;
            case "convert":
                var path = await Media.ConvertPhoto(Value("path")!);
                Native.Send(new { command = "converted", id, path });
                break;
            case "fileState":
                if (Core.Settings.ImportMedia && Core.Transfers[id].Incoming && Value("state") == "finished" && Value("path") is { } file)
                    await Media.Import(file);
                break;
            case "clipboard":
                if (Core.Options is { ShareClipboard: true, Encryption: true, Compatibility: false })
                {
                    Pickers.Copy(Value("text")!);
                    Notify(t.Format("Copied on {0}.", e.GetProperty("device").GetProperty("name").GetString()!));
                }
                break;
            case "paired":
                if (error != null) break;
                Notify( t.Format("Paired with {0}.", e.GetProperty("device").GetProperty("name").GetString()!));
                break;
            case "backedUp": Notify(error ?? t["The backup was saved."]); break;
            case "restored": Notify(error ?? t["The settings were restored."]); break;
            case "notice": Notify(Value("text")!); break;
        }
    }

    private List<TrayEntry> TrayMenu()
    {
        var t = Core.T;
        var entries = new List<TrayEntry> { new(t["Open LocalSend"], ShowToFront), new() };
        if (Core.Options is { } options)
        {
            entries.Add(new(t["Send Files To"], Items: Core.Devices.Length == 0 ? [new(t["No Devices Nearby"])]
                : [.. Core.Devices.Select(d => new TrayEntry(d.Name, () => ChooseFiles(d).Forget()))]));
            if (Core.Status?.Link != null) entries.Add(new(t["Link active"], () => { ShowToFront(); SelectTab(HomeTab.Link); }));
            entries.Add(new());
            entries.Add(new(t["Visible To"], Items: [.. new[] { ("everyone", "Everyone"), ("favorites", "Favorites"), ("hidden", "Nobody") }
                .Select(c => new TrayEntry(t[c.Item2], () => Core.SetVisibility(c.Item1), Checked: Core.Visibility == c.Item1))]));
            entries.Add(new(t["Accept Automatically"], Items: [.. new[] { ("off", "Off"), ("favorites", "Favorites"), ("everyone", "Everyone") }
                .Select(c => new TrayEntry(t[c.Item2], () => Core.Change(options with { Accept = c.Item1 }), Checked: options.Accept == c.Item1))]));
            entries.Add(new(t.Format("Open {0}", Path.GetFileName(Core.Destination)), () => ShellIntegration.Open(Core.Destination)));
            entries.Add(new());
        }
        entries.Add(new(t["Settings…"], () => { ShowToFront(); SelectTab(HomeTab.Settings); }));
        entries.Add(new(t["Quit LocalSend"], () => Exit().Forget()));
        return entries;
    }

    private async Task ChooseFiles(Device device)
    {
        ShowToFront();
        SelectTab(HomeTab.Send);
        await SendTab.ChooseFiles(device);
    }

    public async Task HandleArguments(IReadOnlyList<string> args)
    {
        if (await Core.Selection.AddArguments(args)) SelectTab(HomeTab.Send);
        foreach (var arg in args.Where(a => a.StartsWith("localsend-native://", StringComparison.OrdinalIgnoreCase)))
        {
            if (!Uri.TryCreate(arg, UriKind.Absolute, out var uri)) continue;
            var query = System.Web.HttpUtility.ParseQueryString(uri.Query);
            ShowToFront();
            switch (uri.Host)
            {
                case "pair": Prompt.Pair(arg).Forget(); break;
                case "add" when query["text"] is { Length: > 0 } text:
                    Core.Selection.AddMessage(text);
                    SelectTab(HomeTab.Send);
                    break;
                case "send" when query["to"] is { Length: > 0 } fingerprint:
                    // A favorite is listed soon after the start, also when it is away.
                    for (var i = 0; i < 20 && Core.Devices.All(d => d.Fingerprint != fingerprint); i++) await Task.Delay(250);
                    if (Core.Devices.FirstOrDefault(d => d.Fingerprint == fingerprint) is { } device) await ChooseFiles(device);
                    break;
            }
        }
    }

    private bool RunShortcut(VirtualKey key)
    {
        if (Microsoft.UI.Xaml.Input.FocusManager.GetFocusedElement(root.XamlRoot) is TextBox or PasswordBox) return false;
        if (ShortcutsPage.Pressed(key) is not { } shortcut || Shortcuts.Owner(shortcut, Core.Settings.Shortcuts) is not { } action) return false;
        switch (action.Id)
        {
            case "addFiles": SelectTab(HomeTab.Send); SendTab.AddFiles().Forget(); break;
            case "paste": Paste().Forget(); break;
            case "newMessage": SelectTab(HomeTab.Send); SendTab.AddText().Forget(); break;
            case "sendToTargets": (tabs[(int)HomeTab.Send] as SendTab)?.SendToTargets(); break;
            case "showSend": SelectTab(HomeTab.Send); break;
            case "showReceive": SelectTab(HomeTab.Receive); break;
            case "showLink": SelectTab(HomeTab.Link); break;
            case "showHistory": SelectTab(HomeTab.History); break;
            case "showStatistics": SelectTab(HomeTab.Statistics); break;
            case "search": Native.Send(new { command = "refresh", scan = true }); break;
            case "connect": Prompt.Address().Forget(); break;
            case "pair": Prompt.Pair().Forget(); break;
            case "hide": Core.SetVisibility("hidden"); break;
        }
        return true;
    }

    [System.Runtime.InteropServices.LibraryImport("user32")]
    private static partial nint GetForegroundWindow();
}

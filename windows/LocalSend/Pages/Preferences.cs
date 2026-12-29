using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.Windows.Storage.Pickers;

namespace LocalSend;

public sealed partial class GeneralPage : SettingsPage
{
    private bool autostart = ShellIntegration.AutostartEnabled;
    private bool autostartHidden = ShellIntegration.AutostartHidden;

    public override string Title => T["General"];

    protected override UIElement BuildContent()
    {
        // No language is that of Windows. Another choice rebuilds this page, which cannot happen while the list is still closing.
        string?[] tags = [null, .. Strings.Locales.Select(l => l.Tag)];
        var language = Select([T["Same as Windows"], .. Strings.Locales.Select(l => l.Name)], () => Math.Max(0, Array.IndexOf(tags, Settings.Locale)),
            index => DispatcherQueue.TryEnqueue(() => Settings.Locale = tags[index]));
        return Ui.SettingsScroll(
            Group(Title, false,
                Toggle(Glyph.Power, T["Open at login"], () => autostart, value =>
                {
                    if (value) ShellIntegration.EnableAutostart(autostartHidden);
                    else ShellIntegration.DisableAutostart();
                    autostart = value;
                    Update();
                }),
                Toggle(Glyph.Hide, T["Start without a window at login"], () => autostartHidden, value =>
                {
                    ShellIntegration.EnableAutostart(value);
                    autostartHidden = value;
                }, enabled: () => autostart),
                Toggle(Glyph.Tray, T["Keep running when the window closes"], () => Settings.MinimizeToTray, value => Settings.MinimizeToTray = value,
                    () => T["Your Mac stays visible to other devices until you quit."]),
                Toggle(Glyph.Info, T["Notify me in the background"], () => Settings.Notifications, value => Settings.Notifications = value)),
            Group(Title, false, Toggle(Glyph.Send, T["Send To"], () => ShellIntegration.SendToEnabled, value => ShellIntegration.SendToEnabled = value)),
            Group(Title, false, Option(Glyph.Globe, T["Language"], language)),
            Group(Title, false,
                Toggle(Glyph.Pin, T["Always on top"], () => Settings.AlwaysOnTop, value => Settings.AlwaysOnTop = value),
                Toggle(Glyph.Window, T["Remember window position"], () => Settings.SaveWindowPlacement, value => Settings.SaveWindowPlacement = value)));
    }
}

public sealed partial class NamePage : SettingsPage
{
    private static readonly string[] sources = ["computer", "custom", "random"];

    public override string Title => T["Device Name"];

    protected override UIElement BuildContent() => Ui.SettingsScroll(
        Group(Title, false,
            Option(Glyph.Rename, T["Name"], Select([T["Name of this Mac"], T["Custom name"], T["Random name"]],
                () => Array.IndexOf(sources, S.NameSource), i => Core.Change(S with { NameSource = sources[i] }))),
            Option(Glyph.Pc, Environment.MachineName, Ui.Button(T["Change…"], null, () => ShellIntegration.Open("ms-settings:about")),
                () => T["Follows the name in the settings of Windows."], () => S.NameSource == "computer"),
            Field(Glyph.Edit, T["Custom name"], () => S.CustomName, value => Core.Change(S with { CustomName = value }),
                available: () => S.NameSource == "custom", placeholder: () => Environment.MachineName),
            Option(Glyph.Dice, T["Random name"], Ui.Button(T["New Name"], null, () => Native.Send(new { command = "randomName" })),
                () => T["Does not reveal whose Mac this is."], () => S.NameSource == "random")),
        Group(Title, false, Option(Glyph.View, T["Other devices see"], description: () => Core.Name)));
}

public sealed partial class AppearancePage : SettingsPage
{
    public override string Title => T["Appearance"];

    protected override UIElement BuildContent()
    {
        ColorMode[] colors = [ColorMode.System, ColorMode.LocalSend, ColorMode.Oled, ColorMode.Yaru, ColorMode.Custom];
        var color = Select([T["System"], T["LocalSend"], "OLED", "Yaru", T["Custom"]],
            () => Array.IndexOf(colors, Settings.Color), index => ChangeColor(colors[index]).Forget());
        // Lets the user choose another custom color.
        var opened = Settings.Color;
        color.DropDownOpened += (_, _) => opened = Settings.Color;
        color.DropDownClosed += (_, _) =>
        {
            if (opened == ColorMode.Custom && colors[color.SelectedIndex] == ColorMode.Custom)
            {
                ChangeColor(ColorMode.Custom).Forget();
            }
        };
        return Ui.SettingsScroll(Group(Title, false,
            Option(Glyph.Brightness, T["Theme"], Select([T["System"], T["Light"], T["Dark"]], () => (int)Settings.Theme, index => Settings.Theme = (ThemeMode)index)),
            Option(Glyph.Color, T["Color"], color),
            Toggle(Glyph.Animation, T["Animations"], () => Settings.EnableAnimations, value => Settings.EnableAnimations = value)));
    }

    private async Task ChangeColor(ColorMode color)
    {
        if (color == ColorMode.Custom)
        {
            if (await Dialogs.CustomColor(Settings.CustomColor) is not { } custom)
            {
                Update();
                return;
            }
            Settings.CustomColor = custom;
        }
        Settings.Color = color;
        if (color == ColorMode.Oled)
        {
            Settings.Theme = ThemeMode.Dark;
        }
    }
}

public sealed partial class ReceivingPage : SettingsPage
{
    private static readonly (string Kind, string Title, string Glyph)[] kinds =
        [("photos", "Photos", "\uE8B9"), ("videos", "Videos", "\uE714"), ("audio", "Audio", "\uE8D6"), ("documents", "Documents", Glyph.Document), ("archives", "Archives", "\uE7B8")];

    public override string Title => T["Receiving"];

    protected override UIElement BuildContent() => Ui.SettingsScroll(
        Group(Title, false, [AcceptRow(), .. PinRows()]),
        Group(Title, false,
            DestinationRow(),
            Toggle(Glyph.Folder, T["A folder for each sender"], () => S.SenderFolders, value => Core.Change(S with { SenderFolders = value }),
                () => T["Files go to a folder with the name of the device."])),
        Group(T["Folders by kind"], true, [.. kinds.Select(k => FolderRow(k.Glyph, T[k.Title], T["Same as other files"],
            () => S.FolderRules.FirstOrDefault(r => r.Kind == k.Kind)?.Folder, folder =>
            {
                var others = S.FolderRules.Where(r => r.Kind != k.Kind);
                Core.Change(S with { FolderRules = folder == null ? [.. others] : [.. others, new(k.Kind, folder)] });
            }))]),
        Group(Title, false,
            Toggle(Glyph.Photo, T["Copy received photos and videos to Pictures and Videos"], () => Settings.ImportMedia,
                value => Settings.ImportMedia = value, () => T["The files also stay in their folder."]),
            Toggle(Glyph.History, T["Keep a history"], () => S.KeepHistory, value => Core.Change(S with { KeepHistory = value }),
                () => T["Of files and messages that you send and receive."]),
            Toggle(Glyph.Checksum, T["Verify received files"], () => S.VerifyChecksums, value => Core.Change(S with { VerifyChecksums = value }),
                () => T["Applies when the sender provides checksums."])));
}

public sealed partial class SendingPage : SettingsPage
{
    public override string Title => T["Sending"];

    protected override UIElement BuildContent()
    {
        long[] speeds = [500, 1000, 2000, 5000, 10_000, 25_000, 50_000];
        if (S.SpeedLimit != 0 && !speeds.Contains(S.SpeedLimit)) speeds = [.. speeds.Append(S.SpeedLimit).Order()];
        speeds = [0, .. speeds];
        return Ui.SettingsScroll(
            Group(Title, false,
                Toggle(Glyph.Document, T["Convert HEIC photos to JPEG"], () => S.ConvertPhotos, value => Core.Change(S with { ConvertPhotos = value }),
                    () => T["For devices that cannot open photos from an iPhone. Your own files do not change."]),
                Toggle(Glyph.Checksum, T["Create checksums for sent files"], () => S.CreateChecksums, value => Core.Change(S with { CreateChecksums = value }),
                    () => T["Lets the other device verify them. Reads every file twice, so large transfers start later."]),
                Option(Glyph.Speed, T["Speed limit"], Select(
                    speeds.Select(s => s == 0 ? T["Unlimited"] : T.Format("{0}/s", Format.FileSize(s * 1000))),
                    () => Array.IndexOf(speeds, S.SpeedLimit), i => Core.Change(S with { SpeedLimit = speeds[i] })),
                    () => T["For sending and receiving together, so that others can use the network, too."])),
            Group(T["Send new files automatically"], false,
                Toggle(Glyph.Sync, T["Send new files automatically"], () => S.Watch != null, value => Watch(value).Forget(),
                    () => T[S.Watch == null && Targets().Count == 0 ? "Make a device a favorite first."
                        : "Files that appear in a folder are sent to one device. They wait when it is not nearby."],
                    enabled: () => S.Watch != null || Targets().Count > 0),
                Option(Glyph.Folder, T["Folder"], Ui.Button(T["Change…"], null, async () =>
                {
                    if (S.Watch is { } watch && await Window.PickFolder() is { } folder) Core.Change(S with { Watch = watch with { Folder = folder } });
                }), () => S.Watch is not { } watch ? "" : Directory.Exists(watch.Folder) ? watch.Folder
                    : $"{watch.Folder}\n{T["This folder is not available. Choose it again."]}", () => S.Watch != null),
                Option(Glyph.Favorite, T["Send to"], Target(), available: () => S.Watch != null)));
    }

    /// <summary>Only favorites can be found again later.</summary>
    private static List<(string Id, string Name)> Targets()
    {
        var list = Core.Known.Where(d => (d.Favorite || d.Paired) && !d.Blocked).Select(d => (d.Fingerprint, d.Name)).ToList();
        if (S.Watch is { } watch && list.All(d => d.Fingerprint != watch.Fingerprint))
            list.Add((watch.Fingerprint, Core.Known.FirstOrDefault(d => d.Fingerprint == watch.Fingerprint)?.Name ?? T["Unknown device"]));
        return list;
    }

    private ComboBox Target()
    {
        var box = new ComboBox { Width = 200 };
        List<(string Id, string Name)> targets = [];
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex != -1 && S.Watch is { } watch && targets[box.SelectedIndex].Id != watch.Fingerprint)
                Core.Change(S with { Watch = watch with { Fingerprint = targets[box.SelectedIndex].Id } });
        };
        OnUpdate(() =>
        {
            var current = Targets();
            if (!current.SequenceEqual(targets))
            {
                targets = current;
                box.Items.Clear();
                foreach (var target in targets) box.Items.Add(target.Name);
            }
            box.SelectedIndex = targets.FindIndex(d => d.Id == S.Watch?.Fingerprint);
        });
        return box;
    }

    private async Task Watch(bool enabled)
    {
        var folder = enabled && Targets().Count > 0 ? await Window.PickFolder() : null;
        if (!enabled) Core.Change(S with { Watch = null });
        else if (folder != null && Targets() is [var first, ..]) Core.Change(S with { Watch = new Watch(folder, first.Id) });
        // The switch turns back if nothing was chosen.
        else Update();
    }
}

public sealed partial class NetworkPage : SettingsPage
{
    public override string Title => T["Network"];

    protected override UIElement BuildContent()
    {
        long[] waits = [500, 1000, 2000, 5000];
        if (!waits.Contains(S.DiscoveryTimeout)) waits = [.. waits.Append(S.DiscoveryTimeout).Order()];
        return Ui.SettingsScroll(
            Group(Title, false, Toggle(Glyph.Sync, T["Compatibility mode"], () => S.Compatibility, value => Core.Change(S with { Compatibility = value }),
                () => T["Sending and receiving always work with the original LocalSend app. Turn this on to never use anything else, not even between native apps. Interrupted transfers, pairing and the shared clipboard then stop working."])),
            Group(Title, false,
                Field(Glyph.Port, T["Port"], () => $"{S.Port}", value =>
                {
                    if (ushort.TryParse(value, out var port) && port >= 1024) Core.Change(S with { Port = port });
                    else Window.Notify("1024 – 65535");
                }, () => S.Port == Address.DefaultPort ? null : T.Format("Some devices only find this Mac on the default port {0}.", Address.DefaultPort)),
                Toggle(Glyph.Lock, T["Encryption"], () => S.Encryption, value => Core.Change(S with { Encryption = value }),
                    () => T[S.Encryption ? "Files are encrypted and devices prove their identity."
                        : "Others on this network can read your files, and favorites are not recognized."]),
                Option(Glyph.Timer, T["Wait for devices"], Select(waits.Select(w => T.Format("{0} s", w / 1000.0)),
                    () => Array.IndexOf(waits, S.DiscoveryTimeout), i => Core.Change(S with { DiscoveryTimeout = waits[i] })))),
            Group(Title, false, Command(Glyph.Check, T["Check the connection"], T["Check…"], () => Dialogs.Check().Forget())),
            Group(T["Status"], true,
                Command(Glyph.Server, T["Server"], T["Restart LocalSend"], () => Native.Send(new { command = "restart" }),
                    () => Core.Status is { } status ? status.Error ?? T.Format("Running on port {0}", status.Port) : T["Starting…"]),
                Option(Glyph.Broadcast, T["Discovery"], description: () => T[Core.Status?.Multicast == true ? "Listening" : "Not available"]),
                Option(Glyph.Shield, T["Fingerprint"], Ui.IconButton(Glyph.Copy, T["Copy"], () => Pickers.Copy(Core.Status?.Fingerprint ?? "")),
                    () => Core.Status?.Fingerprint)));
    }
}

public sealed partial class BackupPage : SettingsPage
{
    public override string Title => T["Backup"];

    protected override UIElement BuildContent() => Ui.SettingsScroll(Group(Title, false,
        Command(Glyph.Save, T["Save a backup"], T["Save…"], () => Save().Forget(),
            () => T["Contains your settings and devices, and also your PIN. The history stays on this Mac."]),
        Command(Glyph.Undo, T["Restore a backup"], T["Restore…"], () => Restore().Forget(), () => T["Backups of the app for macOS work, too."])));

    private static async Task Save()
    {
        var picker = new FileSavePicker(Window.AppWindow.Id) { SuggestedFileName = T["LocalSend backup"] };
        picker.FileTypeChoices.Add("JSON", new List<string> { ".json" });
        if (await picker.PickSaveFileAsync() is { } file)
            Native.Send(new { command = "backup", path = file.Path, app = Settings.Backup() });
    }

    private static async Task Restore()
    {
        var picker = new FileOpenPicker(Window.AppWindow.Id);
        picker.FileTypeFilter.Add(".json");
        if (await picker.PickSingleFileAsync() is { } file && await Dialogs.Confirm(T["Replace your current settings?"],
            T["All settings and devices are replaced by those in the backup."], T["Restore"]))
            Native.Send(new { command = "restore", path = file.Path });
    }
}

/// <summary>Who can find this PC on a network.</summary>
public sealed partial class VisibilityPage : SettingsPage
{
    private static readonly string[] audiences = ["everyone", "favorites", "hidden"];

    /// <summary>The networks in the list, to notice when that changes.</summary>
    private string shown = "";

    public override string Title => T["Visibility"];

    private static string Shown => string.Join('\n', S.NetworkRules.Select(r => r.Id).Append("").Append(Core.Network?.Id));

    protected override bool Rebuilds(string kind) => kind is "settings" or "visibility" && Shown != shown;

    protected override UIElement BuildContent()
    {
        shown = Shown;
        var rows = S.NetworkRules.Select(Rule).ToList();
        if (Core.Network is { } network && S.NetworkRules.All(r => r.Id != network.Id))
        {
            rows.Add(Command(Glyph.Add, network.Name, T["Add"],
                () => Core.Change(S with { NetworkRules = [.. S.NetworkRules, new(network.Id, network.Name, "everyone")] }),
                () => T["The network that this Mac uses now. It is recognized by its router."]));
        }
        string?[] values = [null, .. audiences];
        return Ui.SettingsScroll(
            Group(Title, false,
                VisibilityRow(current: false),
                Option(Glyph.Globe, T["Other networks"], Select([T["Same as above"], .. AudienceNames],
                    () => Array.IndexOf(values, S.NewNetworks), i => Core.Change(S with { NewNetworks = values[i] })),
                    () => T["Applies to all networks that are not in the list below, such as public Wi-Fi."])),
            rows.Count == 0 ? null : Group(T["Networks"], true, rows));
    }

    private Row Rule(NetworkRule rule)
    {
        var id = rule.Id;
        NetworkRule Current() => S.NetworkRules.FirstOrDefault(r => r.Id == id) ?? rule;
        void Change(NetworkRule changed) => Core.Change(S with { NetworkRules = [.. S.NetworkRules.Select(r => r.Id == id ? changed : r)] });
        var select = Select(AudienceNames, () => Array.IndexOf(audiences, Current().Visibility), i => Change(Current() with { Visibility = audiences[i] }));
        Ui.Name(select, rule.Name);
        return Option(Glyph.Network, rule.Name, Ui.Row(6, select,
            Ui.IconButton(Glyph.Rename, T["Name"], async () =>
            {
                var field = new TextBox { Text = Current().Name, MaxLength = 100 };
                if (await Dialogs.Confirm(T["Name"], field, T["Save"]) && field.Text.Trim() is { Length: > 0 } name)
                {
                    Change(Current() with { Name = name });
                    Rebuild();
                }
            }),
            Ui.IconButton(Glyph.Delete, T["Remove"], () => Core.Change(S with { NetworkRules = [.. S.NetworkRules.Where(r => r.Id != id)] }))),
            () => id == Core.Network?.Id ? T["Connected"] : null);
    }
}

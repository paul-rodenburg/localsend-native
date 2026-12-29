using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>Everything the user can decide about one device.</summary>
internal static class DeviceEditor
{
    private static ComboBox Choice(string title, string[] options, int index)
    {
        var box = new ComboBox { Header = App.Core.T[title], HorizontalAlignment = HorizontalAlignment.Stretch };
        foreach (var text in options) box.Items.Add(App.Core.T[text]);
        box.SelectedIndex = index;
        return box;
    }

    public static async Task Edit(KnownDevice device)
    {
        var t = App.Core.T;
        var name = new TextBox { Header = t["Name"], PlaceholderText = device.Alias, Text = device.Nickname };
        string[] icons = ["", "phone", "tablet", "laptop", "desktop", "server", "tv", "game", "camera", "printer", "home", "work", "person", "heart"];
        var icon = Choice("Icon", ["Automatic", "Phone", "Tablet", "Laptop", "Desktop", "Server", "TV", "Game console", "Camera",
            "Printer", "Home", "Work", "Person", "Heart"], Math.Max(0, Array.IndexOf(icons, device.Icon)));
        var accept = Choice("Accept files", ["Same as for others", "Always", "Ask every time"], device.Accept switch { null => 0, true => 1, false => 2 });
        var folder = device.Folder;
        var path = Ui.Text(folder ?? t["Same as for others"], "Secondary");
        var folders = Ui.Column(6, Ui.Text(t["Save to"]), path, Ui.Row(6, Ui.Button(t["Choose Folder…"], Glyph.Folder, async () =>
        {
            if (await App.Window.PickFolder() is { } selected) path.Text = folder = selected;
        }), Ui.Button(t["Reset"], null, () => { folder = null; path.Text = t["Same as for others"]; })));
        var favorite = Ui.Check(t["Favorite"], device.Favorite, _ => { });
        // They have no meaning for a device that is declined anyway.
        var options = new ContentControl
        {
            HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false, IsEnabled = !device.Blocked,
            Content = Ui.Column(10, favorite, Ui.Text(t["Always listed. Files wait until the device is nearby."], "Secondary"), accept, folders),
        };
        var blocked = Ui.Check(t["Block"], device.Blocked, value => options.IsEnabled = !value);
        var paired = device.Paired;
        Button? unpair = null;
        unpair = Ui.Button(t["Unpair"], null, () => { paired = false; unpair!.IsEnabled = false; });
        var details = Ui.Text(string.Join(" · ", new[] { device.Alias, device.Model, device.Address?.Host }.Where(s => !string.IsNullOrEmpty(s))), "Secondary");
        var content = Ui.Column(10, details, Ui.Text(device.Fingerprint, "Secondary", selectable: true), name, icon, options, blocked,
            Ui.Text(t["The device disappears here, and everything it sends is declined."], "Secondary"), device.Paired ? unpair : null);
        content.Padding = new Thickness(0, 0, 16, 0);
        if (await Dialogs.Confirm(device.Name, new ScrollViewer { Content = content }, t["Save"]))
            App.Core.SetDevice(device with
            {
                Nickname = name.Text.Trim(), Icon = icons[icon.SelectedIndex], Favorite = favorite.IsChecked == true, Blocked = blocked.IsChecked == true,
                Paired = paired, Accept = accept.SelectedIndex switch { 1 => true, 2 => false, _ => null }, Folder = folder,
            });
    }
}

/// <summary>The devices that the user decided something about.</summary>
public sealed partial class DevicesPage : SettingsPage
{
    public override string Title => T["Devices"];

    protected override bool Rebuilds(string kind) => kind == "knownDevices";

    protected override UIElement BuildContent() => Ui.SettingsScroll(
        Core.Known.Length == 0 ? Ui.Empty(Glyph.Favorite, T["No devices"], T["Right-click a nearby device to make it a favorite, or pair one."])
            : Group(Title, false, [.. Core.Known.Select(device => Option(Glyph.Of(device.Icon == "" ? device.Kind : device.Icon), device.Name,
                Ui.Row(6, Ui.Button(T["Edit…"], null, () => DeviceEditor.Edit(device).Forget()), Ui.IconButton(Glyph.Delete, T["Remove"], () => Core.Forget(device))),
                () => Details(device)))]),
        Group(T["Pair a device"], false,
            Command(Glyph.QrCode, T["Pair a device"], T["Pair…"], () => Dialogs.Pair().Forget(),
                () => T["Scan a code on another Mac or PC with this version of LocalSend."]),
            Toggle(Glyph.Copy, T["Share the clipboard with paired devices"], () => S.ShareClipboard, value => Core.Change(S with { ShareClipboard = value }),
                () => T["Text that you copy on one device can be pasted on the others. Turn it on for each device. Passwords from password managers are left out."],
                enabled: () => !S.Compatibility)));

    private static string Details(KnownDevice device) => string.Join(" · ", new[]
    {
        device.Blocked ? T["Blocked"] : null, device.Paired ? T["Paired"] : device.Favorite ? T["Favorite"] : null,
        device.Name == device.Alias ? null : device.Alias, device.Address?.Host,
    }.OfType<string>());
}

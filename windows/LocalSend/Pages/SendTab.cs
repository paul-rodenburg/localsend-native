using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.ApplicationModel.DataTransfer;

namespace LocalSend;

public sealed partial class SendTab : EnginePage
{
    /// <summary>The chosen devices, or null while a click on a device sends at once.</summary>
    private HashSet<string>? targets;

    public override string Title => T["Send"];

    protected override bool Observes(string kind) => kind is "devices" or "searching" or "knownDevices";

    public override void Opened()
    {
        base.Opened();
        Core.Selection.Changed += Rebuild;
    }

    public override void Closed()
    {
        base.Closed();
        Core.Selection.Changed -= Rebuild;
    }

    protected override UIElement Build()
    {
        targets?.IntersectWith(Core.Devices.Select(d => d.Fingerprint));
        var files = Core.Selection.Files;
        // Windows has separate dialogs for files and folders.
        var add = Ui.IconButton(Glyph.Add, T["Add files or folders"], () => { });
        add.Flyout = Ui.Menu((T["Choose Files…"], Glyph.Document, () => AddFiles().Forget()), (T["Choose Folder…"], Glyph.Folder, () => AddFolder().Forget()));
        return Ui.Page(Title, files.Count == 0 ? null : $"{T.Items(files.Count)} · {Format.FileSize(Core.Selection.TotalSize)}",
            Ui.Scroll(14, [files.Count == 0 ? DropZone() : Chosen(), .. Devices()]), add,
            Ui.IconButton(Glyph.Text, T["Write a message"], () => AddText().Forget()),
            Ui.IconButton(Glyph.Paste, T["Add the contents of the clipboard"], () => Window.Paste().Forget()),
            Ui.IconButton(Glyph.Refresh, T["Search for devices"], () => Native.Send(new { command = "refresh", scan = true })));
    }

    private static Border DropZone()
    {
        var buttons = Actions(
            Ui.Button(T["Choose Files…"], Glyph.Document, () => AddFiles().Forget(), accent: true),
            Ui.Button(T["Choose Folder…"], Glyph.Folder, () => AddFolder().Forget()),
            Ui.Button(T["Write Message…"], Glyph.Text, () => AddText().Forget()));
        var content = Ui.Column(12, Ui.Icon(Glyph.Send, 40, "AccentIcon"), Ui.Text(T["Drop files here"], "SubtitleTextBlockStyle", center: true),
            Ui.Text(T["Files, folders, links and text go straight to the other device."], "Secondary", center: true), buttons);
        content.Margin = new Thickness(0, 20, 0, 16);
        return Ui.Card(content);
    }

    private static StackPanel Chosen()
    {
        var list = new Border
        {
            Style = Ui.Style("SettingCard"),
            // Only creates the rows that are visible.
            Child = new ItemsRepeater
            {
                ItemTemplate = (DataTemplate)Application.Current.Resources["LazyRow"],
                ItemsSource = Core.Selection.Files.Select((file, index) => new RowItem(NameOf(file), _ => Chosen(file, index))).ToList(),
            },
        };
        return Ui.Column(10, Ui.Fill(0, 8, Ui.Text(T["Ready to send"], "SubtitleTextBlockStyle"), Ui.Button(T["Clear"], null, Core.Selection.Clear)), list);
    }

    private static string NameOf(SelectedFile file) => file.IsMessage ? Messages.CreateLabel(file.Bytes!).ReplaceLineEndings(" ") : file.Name;

    private static StackPanel Chosen(SelectedFile file, int index)
    {
        var name = NameOf(file);
        var edit = file.IsMessage ? Ui.IconButton(Glyph.Edit, T["Edit…"], () => Edit(file, index).Forget()) : null;
        var row = Ui.Fill(1, 12, Ui.Thumbnail(file, 32), Ui.Line(name), Ui.Row(4, Ui.Text(Format.FileSize(file.Size), "Secondary"), edit,
            Ui.IconButton(Glyph.Cancel, T.Format("Remove {0}", name), () => Core.Selection.RemoveAt(index))));
        row.Padding = new Thickness(12, 6, 8, 6);
        return Ui.Column(0, index == 0 ? null : new Border { Style = Ui.Style("SettingDivider") }, row);
    }

    private static async Task Edit(SelectedFile file, int index)
    {
        if (await Dialogs.MessageInput(T["New message"], T["Save"], System.Text.Encoding.UTF8.GetString(file.Bytes!)) is { } message)
            Core.Selection.UpdateMessage(index, message);
    }

    private IEnumerable<UIElement?> Devices()
    {
        var devices = Core.Devices;
        var title = Ui.Row(10, Ui.Text(T["Devices"], "SubtitleTextBlockStyle"),
            Core.Searching ? new ProgressRing { Width = 18, Height = 18 } : null);
        var add = new DropDownButton
        {
            Content = T["Add Device"],
            Flyout = Ui.Menu((T["Connect to Address…"], Glyph.Network, () => Dialogs.Address().Forget()),
                (T["Pair a Device…"], Glyph.QrCode, () => Dialogs.Pair().Forget())),
        };
        var several = Ui.Button(T[targets == null ? "Choose Several" : "Cancel"], null, () => { targets = targets == null ? [] : null; Rebuild(); });
        ToolTipService.SetToolTip(several, targets == null ? T["Send to several devices at once"] : null);
        several.Visibility = targets != null || devices.Length > 1 ? Visibility.Visible : Visibility.Collapsed;
        add.Visibility = targets == null ? Visibility.Visible : Visibility.Collapsed;
        var header = Ui.Fill(0, 8, title, several, add);
        header.Margin = new Thickness(0, 10, 0, 0);
        yield return header;

        if (devices.Length == 0)
        {
            yield return Ui.Card(Ui.Empty(Glyph.Broadcast, T[Core.Searching ? "Looking for devices…" : "No devices found"],
                T["Open LocalSend on the other device and connect both to the same network. A VPN or a guest network can keep them apart."],
                Actions(Ui.Button(T["Check the Connection…"], null, () => Dialogs.Check().Forget()))));
            yield break;
        }
        yield return new ItemsRepeater
        {
            Layout = new UniformGridLayout { MinItemWidth = 280, MinColumnSpacing = 10, MinRowSpacing = 10, ItemsStretch = UniformGridLayoutItemsStretch.Fill },
            ItemsSource = devices.Select(Card).ToList(),
        };
        if (targets == null)
        {
            yield return Ui.Text(T[devices.All(d => !d.Online)
                ? "Your favorites are not nearby. You can already send, and the files follow as soon as they are."
                : Core.Selection.Files.Count == 0 ? "Click a device to choose files, or drop them on it." : "Click a device to send."], "Secondary");
            yield break;
        }
        var send = Ui.Button(targets.Count == 1 ? T["Send to 1 Device"] : T.Format("Send to {0} Devices", targets.Count), Glyph.Send, SendToTargets, accent: true);
        send.IsEnabled = targets.Count > 0 && Core.Selection.Files.Count > 0;
        yield return Ui.Fill(0, 12, Ui.Text(T[Core.Selection.Files.Count == 0 ? "Add files, then choose the devices." : "Choose the devices that get the files."], "Secondary"), send);
    }

    private Button Card(Device device)
    {
        var chosen = targets?.Contains(device.Fingerprint) == true;
        var name = Ui.Row(6, Ui.Line(device.Name, "BodyStrongTextBlockStyle"),
            device.Favorite ? Mark(Glyph.FavoriteFilled, T["Favorite"]) : null, device.Paired ? Mark(Glyph.Link, T["Paired"]) : null);
        var details = Ui.Line(device.Details(T), "Secondary");
        var grid = Ui.Fill(1, 14, Ui.Icon(Glyph.Of(device), 26, "AccentIcon"), Ui.Column(3, name, details));
        if (targets != null)
        {
            var mark = Mark(chosen ? "\uE73D" : "\uE739", T[chosen ? "Chosen" : "Not chosen"]);
            mark.FontSize = 20;
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            Grid.SetColumn(mark, 2);
            grid.Children.Add(mark);
        }
        grid.Opacity = device.Online ? 1 : 0.6;
        var button = Ui.Button(null, null, () => Pick(device).Forget(), style: "CardButton");
        button.Content = grid;
        button.MinHeight = 72;
        Ui.Name(button, $"{device.Name}, {details.Text}");
        ToolTipService.SetToolTip(button, T.Format(device.Online ? "Send to {0}" : "Files are sent when {0} comes nearby.", device.Name));
        button.ContextFlyout = Ui.Menu(
            (T["Send Files…"], Glyph.Document, () => ChooseFiles(device).Forget()),
            (T["Send Message…"], Glyph.Text, () => SendMessage(device).Forget()),
            Ui.Separator,
            (T[device.Favorite ? "Remove from Favorites" : "Add to Favorites"], Glyph.Favorite, () => Core.ToggleFavorite(device)),
            (T["Edit Device…"], Glyph.Edit, () => DeviceEditor.Edit(Core.Details(device)).Forget()),
            device.Address is { } address ? (T["Copy Address"], Glyph.Copy, () => Pickers.Copy(address.Host)) : null,
            Ui.Separator,
            (T["Block"], Glyph.Block, () => Core.Block(device)));

        button.AllowDrop = true;
        button.DragOver += (_, e) =>
        {
            if (!Pickers.CanRead(e.DataView)) return;
            e.Handled = true;
            e.AcceptedOperation = DataPackageOperation.Copy;
            e.DragUIOverride.Caption = T.Format("Send to {0}", device.Name);
        };
        button.Drop += async (_, e) =>
        {
            e.Handled = true;
            var deferral = e.GetDeferral();
            try { Send(device, await Pickers.Read(e.DataView)); }
            catch (Exception error) { Window.Notify(error.Message); }
            finally { deferral.Complete(); }
        };
        return button;
    }

    private static FontIcon Mark(string glyph, string name)
    {
        var icon = Ui.Icon(glyph, 13, "AccentIcon");
        Ui.Describe(icon, name);
        return icon;
    }

    /// <summary>Sends the selection, or asks for files when it is empty.</summary>
    private async Task Pick(Device device)
    {
        if (targets != null)
        {
            if (!targets.Remove(device.Fingerprint)) targets.Add(device.Fingerprint);
            Rebuild();
        }
        else if (Core.Selection.Files.Count == 0) await ChooseFiles(device);
        else Send(device, Core.Selection.Items);
    }

    internal static async Task ChooseFiles(Device device) => Send(device, Selection.ItemsOf(await Window.PickFiles()));

    private static async Task SendMessage(Device device)
    {
        if (await Dialogs.MessageInput(T.Format("Message to {0}", device.Name), T["Send"]) is { } text) Send(device, [new(Text: text)]);
    }

    internal static void Send(Device device, Item[] items)
    {
        if (items.Length == 0) return;
        if (Core.Send(device, items) is { } id) Window.SelectTransfer(id);
    }

    public void SendToTargets()
    {
        var items = Core.Selection.Items;
        var chosen = Core.Devices.Where(d => targets?.Contains(d.Fingerprint) == true).ToList();
        if (items.Length == 0 || chosen.Count == 0) return;
        string? id = null;
        foreach (var device in chosen) id = Core.Send(device, items);
        targets = null;
        Rebuild();
        if (id != null) Window.SelectTransfer(id);
    }

    internal static async Task AddFiles() => await Core.Selection.AddPaths(await Window.PickFiles());

    private static async Task AddFolder()
    {
        if (await Window.PickFolder() is { } folder) await Core.Selection.AddPaths([folder]);
    }

    internal static async Task AddText()
    {
        if (await Dialogs.MessageInput(T["New message"], T["Add"]) is { } text) Core.Selection.AddMessage(text);
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LocalSend;

public sealed partial class HistoryTab : AppPage
{
    private enum Column { Name, Device, Size, Date }

    private string query = "";
    private int shown;
    private Column order = Column.Date;
    private bool descending = true;
    private Action refresh = () => { };
    private ListView? list;

    public override string Title => T["History"];

    public override void Opened() => Core.Changed += Changed;

    public override void Closed() => Core.Changed -= Changed;

    private void Changed(string kind)
    {
        if (kind is "history") refresh();
    }

    private List<HistoryEntry> Entries()
    {
        var entries = Core.History.Where(e => (shown == 0 || e.Incoming == (shown == 1)) &&
            (e.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || e.Device.Contains(query, StringComparison.CurrentCultureIgnoreCase)))
            .OrderBy(e => e.Date);
        var sorted = order switch
        {
            Column.Name => entries.OrderBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase),
            Column.Device => entries.OrderBy(e => e.Device, StringComparer.CurrentCultureIgnoreCase),
            Column.Size => entries.OrderBy(e => e.Size),
            _ => entries,
        };
        return [.. descending ? sorted.Reverse() : sorted];
    }

    private List<HistoryEntry> Chosen => [.. list!.SelectedItems.OfType<RowItem>().Select(r => (HistoryEntry)r.Tag!)];

    protected override UIElement Build()
    {
        var search = new TextBox { Text = query, PlaceholderText = T["Name or device"], MinWidth = 160 };
        Ui.Name(search, T["Name or device"]);
        var clear = Ui.IconButton(Glyph.Delete, T["Clear history"], async () =>
        {
            if (await Dialogs.Confirm(T["Clear the history?"], T["The files stay where they are."], T["Clear History"]))
                Native.Send(new { command = "clearHistory" });
        });
        var filter = Ui.Choice([T["All"], T["Received"], T["Sent"]], shown, i => { shown = i; refresh(); });
                Ui.Name(filter, T["Show"]);
        var columns = Columns();
        // Lines up with the texts in the rows.
        columns.Padding = new Thickness(4, 0, 12, 0);
        var header = Ui.Column(8, Ui.Fill(0, 12, search, filter), columns);
        header.MaxWidth = Ui.SettingsWidth;
        header.Padding = new Thickness(Ui.SettingsPadding, 0, Ui.SettingsPadding, 0);

        var rows = Ui.SettingsList(null, []);
        list = rows;
        rows.SelectionMode = ListViewSelectionMode.Extended;
        rows.ItemContainerStyle = Ui.Style("SelectableRowContainer");
        rows.DoubleTapped += (_, _) => Open(Chosen);
        rows.ContextRequested += (_, e) =>
        {
            if ((e.OriginalSource as FrameworkElement)?.DataContext is RowItem item && !rows.SelectedItems.Contains(item)) rows.SelectedItem = item;
            if (Chosen is not { Count: > 0 } chosen) return;
            var menu = Menu(chosen);
            if (e.TryGetPosition(rows, out var point)) menu.ShowAt(rows, point);
            else menu.ShowAt((e.OriginalSource as FrameworkElement) ?? rows);
            e.Handled = true;
        };
        rows.KeyDown += (_, e) =>
        {
            if (Chosen is not { Count: > 0 } chosen) return;
            if (e.Key == VirtualKey.Delete) Remove(chosen);
            else if (e.Key == VirtualKey.Enter) Open(chosen);
            else return;
            e.Handled = true;
        };
        var empty = new ContentControl { VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center, IsTabStop = false };
        refresh = () =>
        {
            var entries = Entries();
            rows.ItemsSource = entries.Select(e => new RowItem(e.Name, _ => Entry(e)) { Tag = e }).ToList();
            empty.Content = entries.Count > 0 ? null : query == ""
                ? Ui.Empty(Glyph.History, T["Nothing here yet"], T["Files and messages that you send and receive appear here."])
                : Ui.Empty(Glyph.History, T["Nothing found."], query);
            clear.IsEnabled = Core.History.Length > 0;
        };
        search.TextChanged += (_, _) => { query = search.Text.Trim(); refresh(); };
        refresh();
        Grid.SetRow(rows, 1);
        Grid.SetRow(empty, 1);
        return Ui.Page(Title, null, new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { header, rows, empty } }, clear);
    }

    /// <summary>The parts of a row or of the header, below each other in all rows.</summary>
    private static Grid Line(FrameworkElement name, FrameworkElement device, FrameworkElement size, FrameworkElement date)
    {
        var grid = new Grid { ColumnSpacing = 12 };
        foreach (var (index, (element, width)) in new[]
        {
            (name, new GridLength(2, GridUnitType.Star)), (device, new GridLength(1, GridUnitType.Star)), (size, new GridLength(80)), (date, new GridLength(130)),
        }.Index())
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            element.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(element, index);
            grid.Children.Add(element);
        }
        // With little space, the size and then the date are left out.
        grid.SizeChanged += (_, e) =>
        {
            void Show(int index, double width, bool visible)
            {
                grid.ColumnDefinitions[index].Width = new GridLength(visible ? width : 0);
                ((FrameworkElement)grid.Children[index]).Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
            }
            Show(2, 80, e.NewSize.Width >= 560);
            Show(3, 130, e.NewSize.Width >= 460);
        };
        return grid;
    }

    private static string NameOf(Column column) => column switch
    {
        Column.Name => T["Name"], Column.Device => T["Device"], Column.Size => T["Size"], _ => T["Date"],
    };

    /// <summary>Clicking a column sorts by it, and again in the other direction.</summary>
    private Grid Columns()
    {
        Button Header(Column column)
        {
            var chosen = order == column;
            var button = Ui.Button(null, null, () =>
            {
                // Names start with A, while the latest date and the largest size are usually wanted.
                descending = order == column ? !descending : column is Column.Date or Column.Size;
                order = column;
                Rebuild();
            }, style: "SubtleButtonStyle");
            button.Content = Ui.Row(6, Ui.Text(NameOf(column), "Secondary"), chosen ? Ui.Icon(descending ? Glyph.Down : Glyph.Up, 10, "SecondaryIcon") : null);
            button.Padding = new Thickness(8, 4, 8, 4);
            button.HorizontalAlignment = HorizontalAlignment.Left;
            Ui.Name(button, NameOf(column));
            return button;
        }
        return Line(Header(Column.Name), Header(Column.Device), Header(Column.Size), Header(Column.Date));
    }

    private static bool Exists(HistoryEntry entry) => entry.Path == null || File.Exists(entry.Path) || Directory.Exists(entry.Path);

    private static Grid Entry(HistoryEntry e)
    {
        var missing = !Exists(e);
        var time = DateTimeOffset.FromUnixTimeMilliseconds(e.Date).LocalDateTime;
        var icon = Ui.Icon(e.Incoming ? Glyph.Receive : Glyph.Send, 14, "SecondaryIcon");
        var device = Ui.Fill(1, 8, icon, Ui.Line(e.Device));
        ToolTipService.SetToolTip(device, T.Format(e.Incoming ? "Received from {0}" : "Sent to {0}", e.Device));
        Ui.Name(icon, T.Format(e.Incoming ? "Received from {0}" : "Sent to {0}", e.Device));
        var name = Ui.Fill(1, 12, Ui.Thumbnail(e.Path == null ? FileType.Text : FileNames.GuessType(e.Name), missing ? null : e.Path, size: 32), Ui.Line(e.Name.ReplaceLineEndings(" ")));
        var grid = Line(name, device, Ui.Line(Format.FileSize(e.Size), "Secondary"), Ui.Line($"{time:g}", "Secondary"));
        grid.Padding = new Thickness(12, 6, 12, 6);
        grid.Opacity = missing ? 0.6 : 1;
        ToolTipService.SetToolTip(grid, missing ? T.Format("{0} was moved or deleted", e.Name) : e.Name);
        return grid;
    }

    private static void Open(List<HistoryEntry> chosen)
    {
        foreach (var entry in chosen)
        {
            if (entry.Path == null)
            {
                Pickers.Copy(entry.Name);
                Window.Notify(T["Message copied."]);
            }
            else if (Exists(entry)) ShellIntegration.Open(entry.Path);
            else Window.Notify(T.Format("{0} was moved or deleted", entry.Name));
        }
    }

    private static void Remove(List<HistoryEntry> chosen) => Native.Send(new { command = "removeHistory", ids = chosen.Select(e => e.Id).ToArray() });

    private static MenuFlyout Menu(List<HistoryEntry> chosen)
    {
        var files = chosen.Where(e => e.Path != null && Exists(e)).ToList();
        var menu = Ui.Menu(
            files.Count > 0 ? (T["Open"], Glyph.Open, () => Open(files)) : null,
            files.Count > 0 ? (T["Show in Folder"], Glyph.Folder, () => ShellIntegration.ShowInFolder(files[0].Path!)) : null,
            (T["Copy"], Glyph.Copy, () => Pickers.Copy(string.Join('\n', chosen.Select(e => e.Path ?? e.Name)))),
            // Only the entry goes away, never the file.
            (T["Remove from History"], Glyph.Delete, () => Remove(chosen)));
        var again = new MenuFlyoutSubItem { Text = T["Send Again"], Icon = Ui.Icon(Glyph.Send) };
        // The device of the entries comes first, when they have the same one.
        var devices = Core.Devices.OrderByDescending(d => chosen.All(e => e.Fingerprint == d.Fingerprint));
        foreach (var item in Ui.Menu([.. devices.Select(d => ((string, string?, Action)?)(d.Name, Glyph.Of(d), () => SendAgain(chosen, d).Forget())),
            Ui.Separator, (T["Choose Later…"], null, () => SendAgain(chosen, null).Forget())]).Items.ToList()) again.Items.Add(item);
        menu.Items.Insert(files.Count > 0 ? 2 : 0, again);
        return menu;
    }

    /// <summary>Sends entries again: to a device, or to one that is chosen next.</summary>
    private static async Task SendAgain(List<HistoryEntry> chosen, Device? device)
    {
        var items = chosen.Where(Exists).Select(e => e.Path == null ? new Item(Text: e.Name) : new Item(e.Path)).ToArray();
        if (items.Length < chosen.Count) Window.Notify(T["Some files were moved or deleted."]);
        if (items.Length == 0) return;
        if (device != null) SendTab.Send(device, items);
        else
        {
            await Core.Selection.Add(items);
            Window.SelectTab(HomeTab.Send);
        }
    }
}

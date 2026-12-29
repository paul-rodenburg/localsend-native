using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LocalSend;

/// <summary>The parts of the sidebar that follow the engine.</summary>
public sealed partial class MainWindow
{
    /// <summary>The name of this PC and who can find it. Leads to the settings for that.</summary>
    private readonly Button identity = new()
    {
        Style = Ui.Style("SubtleButtonStyle"), Margin = new Thickness(4, 0, 4, 4), Padding = new Thickness(12, 8, 12, 8),
        HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left,
    };
    private readonly Dictionary<string, NavigationViewItem> transferItems = [];
    private readonly Dictionary<string, TransferPage> transferPages = [];
    private NavigationViewItemHeader? transfersHeader;

    /// <summary>The running transfer that the bar at the bottom is about.</summary>
    private Transfer? Newest => Core.Active.MaxBy(t => t.Start);

    private string? SelectedTransfer => (navigation.SelectedItem as NavigationViewItem)?.Tag as string;

    public void SelectTransfer(string id)
    {
        UpdateTransfers();
        if (transferItems.GetValueOrDefault(id) is { } item) navigation.SelectedItem = item;
    }

    private void ShowTransfer(string id)
    {
        if (!transferPages.TryGetValue(id, out var page))
        {
            transferPages[id] = page = new TransferPage(id);
            page.Rebuild();
            page.Opened();
        }
        if (ReferenceEquals(navigation.Content, page)) return;
        Animate(page);
        navigation.Content = page;
        UpdateStatus();
    }

    /// <summary>Lists every transfer in the sidebar, the newest first.</summary>
    private void UpdateTransfers()
    {
        var header = navigation.MenuItems.IndexOf(transfersHeader);
        if (header == -1 && Core.Transfers.Count > 0)
        {
            header = navigation.MenuItems.Count;
            navigation.MenuItems.Add(transfersHeader = new NavigationViewItemHeader { Content = Core.T["Transfers"] });
        }
        foreach (var (id, item) in transferItems.ToList())
        {
            if (Core.Transfers.ContainsKey(id)) continue;
            var selected = SelectedTransfer == id;
            var incoming = transferPages.GetValueOrDefault(id)?.Incoming == true;
            transferItems.Remove(id);
            if (transferPages.Remove(id, out var page)) page.Closed();
            if (selected) SelectTab(incoming ? HomeTab.Receive : HomeTab.Send);
            navigation.MenuItems.Remove(item);
        }
        foreach (var transfer in Core.Transfers.Values.OrderBy(t => t.Start))
        {
            if (!transferItems.TryGetValue(transfer.Id, out var item))
            {
                transferItems[transfer.Id] = item = new NavigationViewItem { Tag = transfer.Id };
                navigation.MenuItems.Insert(header + 1, item);
            }
            UpdateItem(item, transfer);
        }
        if (Core.Transfers.Count == 0 && header != -1) navigation.MenuItems.RemoveAt(header);
    }

    private void UpdateItem(NavigationViewItem item, Transfer transfer)
    {
        var id = transfer.Id;
        item.Icon = Ui.Icon(Glyph.Of(transfer));
        var name = Ui.Line(transfer.Device.Name);
        item.Content = transfer.State == "active"
            ? Ui.Fill(0, 8, name, new ProgressRing { Width = 16, Height = 16, MinWidth = 16, MinHeight = 16, IsIndeterminate = false, Maximum = 1, Value = transfer.Fraction }) : name;
        Ui.Describe(item, transfer.Title(Core.T));
        item.ContextFlyout = Ui.Menu(transfer.Done
            ? (Core.T["Remove"], Glyph.Cancel, () => { if (Core.Transfers.TryGetValue(id, out var ended)) Core.Remove(ended); })
            : (Core.T["Cancel"], Glyph.Cancel, () => Native.Send(new { command = "cancel", id })));
    }

    private void UpdateProgress()
    {
        foreach (var transfer in Core.Active)
        {
            if (transferItems.GetValueOrDefault(transfer.Id)?.Content is Grid { Children: [_, ProgressRing ring] }) ring.Value = transfer.Fraction;
        }
    }

    private void UpdateSelection()
    {
        var count = Core.Selection.Files.Count;
        items[(int)HomeTab.Send].InfoBadge = count == 0 ? null : new InfoBadge { Value = count };
    }

    private void UpdateIdentity()
    {
        var t = Core.T;
        var online = Core.Status is { Error: null };
        var presence = Ui.Text(t[Core.Status == null ? "Starting…" : !online ? "Not reachable" : Core.Visibility switch
        {
            "hidden" => "Hidden", "favorites" => "Visible to favorites", _ => "Visible nearby",
        }], "CaptionTextBlockStyle");
        var dot = new Microsoft.UI.Xaml.Shapes.Ellipse
        {
            Width = 8, Height = 8,
            Fill = (Brush)Application.Current.Resources[!online ? "SystemFillColorCautionBrush" : Core.Visibility == "hidden" ? "SystemFillColorNeutralBrush" : "SystemFillColorSuccessBrush"],
        };
        identity.Content = Ui.Fill(1, 14, Ui.Icon(Glyph.Pc, 20), Ui.Column(2, Ui.Line(Core.Name, "BodyStrongTextBlockStyle"), Ui.Row(6, dot, presence)));
        Ui.Describe(identity, t.Format("Settings for {0}", Core.Name));
    }
}

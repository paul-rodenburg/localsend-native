using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

public sealed partial class ReceiveTab : SettingsPage
{
    public override string Title => T["Receive"];

    protected override bool Rebuilds(string kind) => kind == "status";

    protected override UIElement BuildContent()
    {
        // Its ring turns while this PC can be found.
        var logo = Ui.Logo(112);
        var turning = Ui.Rotation(logo, TimeSpan.FromSeconds(30));
        logo.HorizontalAlignment = HorizontalAlignment.Center;
        var name = Ui.Text("", "TitleTextBlockStyle", center: true);
        var readiness = Ui.Text("", "Secondary", center: true);
        OnUpdate(() =>
        {
            name.Text = Core.Name;
            readiness.Text = T[Core.Status == null ? "Starting…" : Core.Status.Error != null ? "Other devices cannot reach this Mac" : Core.Visibility switch
            {
                "hidden" => "Hidden from other devices",
                "favorites" => "Ready to receive from your favorites",
                _ => "Ready to receive from devices on this network",
            }];
            var active = Core.Status is { Error: null } && Core.Visibility != "hidden";
            logo.Opacity = active ? 1 : 0.4;
            if (active && Core.Settings.EnableAnimations) turning.Begin();
            else turning.Stop();
        });
        // It would keep the processor busy on a page that is not visible.
        logo.Unloaded += (_, _) => turning.Stop();
        var open = Ui.Button(T["Open Folder"], Glyph.Folder, () => ShellIntegration.Open(Core.Destination));
        ToolTipService.SetToolTip(open, T.Format("Open {0}", Path.GetFileName(Core.Destination)));
        var hero = Ui.Column(8, logo, name, readiness,
            Core.Status?.Encryption == false ? Ui.Text(T["Encryption is off."], "Warning", center: true) : null);
        hero.Padding = new Thickness(0, 8, 0, 8);
        var addresses = Core.Status?.Addresses ?? [];
        return Ui.Page(Title, null, Ui.SettingsScroll(hero,
            Group(T["Receive"], false, [AcceptRow(), VisibilityRow(current: false), DestinationRow(), .. PinRows()]),
            addresses.Length == 0 ? null : Group(T["This Mac's addresses"], true, [.. addresses.Select(address =>
                Option(Glyph.Network, address, Ui.IconButton(Glyph.Copy, T["Copy"], () => Pickers.Copy(address))))])), open);
    }
}

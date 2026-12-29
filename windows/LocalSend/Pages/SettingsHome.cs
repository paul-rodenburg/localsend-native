using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>The first page of the settings. It lists the same pages as the sidebar in macos/Sources/SettingsView.swift.</summary>
public sealed partial class SettingsHome : SettingsPage
{
    /// <param name="Settings">What the search finds on the page.</param>
    private sealed record Category(string Title, string Glyph, string Summary, Func<AppPage> Create, params string[] Settings);

    // Each group is a card.
    private static readonly Category[][] groups =
    [
        [
            new("General", LocalSend.Glyph.Settings, "Choose how LocalSend works with Windows.", () => new GeneralPage(), "Open at login", "Start without a window at login",
                "Keep running when the window closes", "Notify me in the background", "Send To", "Language", "Always on top", "Remember window position"),
            new("Updates", LocalSend.Glyph.Sync, "Get new versions and read what changed.", () => new UpdatesPage(), "Automatic updates", "Include prereleases", "Release notes", "Earlier versions"),
            new("Backup", LocalSend.Glyph.History, "Save your settings and devices, or move them to another computer.", () => new BackupPage(), "Save a backup", "Restore a backup"),
        ],
        [
            new("Device Name", LocalSend.Glyph.Pc, "Choose the name that other devices see.", () => new NamePage(), "Name of this Mac", "Custom name", "Random name"),
            new("Appearance", LocalSend.Glyph.Color, "Choose how LocalSend looks.", () => new AppearancePage(), "Theme", "Light", "Dark", "Color", "Animations"),
            new("Shortcuts", LocalSend.Glyph.Keyboard, "Choose the keys for the commands in the menus.", () => new ShortcutsPage(), [.. Shortcuts.Actions.Select(a => a.Title)]),
        ],
        [
            new("Receiving", LocalSend.Glyph.Receive, "Choose who can send you files and where they go.", () => new ReceivingPage(), "Accept automatically", "Save to", "Require a PIN",
                "Keep a history", "Verify received files", "A folder for each sender", "Folders by kind", "Copy received photos and videos to Pictures and Videos"),
            new("Sending", LocalSend.Glyph.Send, "Choose what happens when you send files.", () => new SendingPage(), "Convert HEIC photos to JPEG", "Create checksums for sent files",
                "Speed limit", "Send new files automatically"),
            new("Devices", LocalSend.Glyph.Favorite, "Devices you know. They are recognized by their certificate, not by their name.", () => new DevicesPage(), "Favorites", "Block", "Pair a device",
                "Share the clipboard with paired devices"),
        ],
        [
            new("Visibility", LocalSend.Glyph.View, "Choose who can find this Mac, and make exceptions for a network.", () => new VisibilityPage(), "Who can find this Mac", "Other networks", "Networks"),
            new("Network", LocalSend.Glyph.Globe, "Change how this Mac connects to devices nearby.", () => new NetworkPage(), "Compatibility mode", "Port", "Encryption", "Wait for devices",
                "Server", "Discovery", "Fingerprint", "Check the connection"),
        ],
    ];

    public override string Title => T["Settings"];

    protected override UIElement BuildContent()
    {
        var search = new TextBox { PlaceholderText = T["Search settings"], Text = Query };
        Ui.Name(search, T["Search settings"]);
        var nothing = Ui.Text(T["Nothing found."], "Secondary", center: true);
        nothing.Margin = new Thickness(0, 32, 0, 0);
        void Search()
        {
            Query = search.Text.Trim();
            Filter();
            nothing.Visibility = If(!AnyVisible);
        }
        search.TextChanged += (_, _) => Search();
        OnUpdate(() => DispatcherQueue.TryEnqueue(() => nothing.Visibility = If(!AnyVisible)));
        return Ui.SettingsScroll([search, .. groups.Select((group, index) => Group("", false, [.. group.Select(Link)])),
            Group(T["LocalSend Help"], false,
                Option(Glyph.Help, T["LocalSend Help"], Ui.Link("localsend.org", "https://localsend.org")),
                Option(Glyph.Bug, T["Report an Issue"], Ui.Link("GitHub", ReleaseSource.Repository + "/issues")),
                Option(Glyph.Info, T["License Notices"], open: () => Window.OpenSettings(new LicensesPage()))),
            nothing]);
    }

    private static Row Link(Category category) => Option(category.Glyph, T[category.Title], open: () => Window.OpenSettings(category.Create()),
        description: () => T[category.Summary], keywords: () => category.Settings.Select(s => T[s]));
}

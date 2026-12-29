using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

public sealed partial class UpdatesPage : SettingsPage
{
    public override string Title => T["Updates"];

    private static Updater Updater => Window.Updater;

    public override void Opened()
    {
        base.Opened();
        Updater.Changed += Update;
    }

    public override void Closed()
    {
        base.Closed();
        Updater.Changed -= Update;
    }

    protected override UIElement BuildContent()
    {
        var version = Ui.Text("", "Secondary");
        var status = Ui.Text("", "Secondary");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetLiveSetting(status, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
        var check = Ui.Button(T["Check for updates"], null, () => Updater.Check(manual: true).Forget(), accent: true);
        var actions = Ui.Row(8, check);
        var name = Ui.Text("LocalSend", "SettingTitle");
        name.FontSize = 16;
        var header = Ui.Fill(1, 14, Ui.Logo(38), Ui.Column(3, name, version));
        var top = new Grid
        {
            ColumnSpacing = 16,
            ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto } },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children = { header, actions },
        };
        top.SizeChanged += (_, e) =>
        {
            var stacked = e.NewSize.Width < 550;
            Grid.SetRow(actions, stacked ? 1 : 0);
            Grid.SetColumn(actions, stacked ? 0 : 1);
            Grid.SetColumnSpan(actions, stacked ? 2 : 1);
            actions.Margin = new Thickness(0, stacked ? 12 : 0, 0, 0);
            actions.Orientation = e.NewSize.Width < 360 ? Orientation.Vertical : Orientation.Horizontal;
        };
        actions.VerticalAlignment = VerticalAlignment.Center;
        var card = Ui.Column(12, top, status);
        card.Padding = new Thickness(20, 18, 20, 18);

        var choose = new Button();
        choose.Click += (_, _) =>
        {
            if (Updater.IsRestoring)
            {
                Updater.CancelRestore();
            }
            else
            {
                Window.OpenSettings(new VersionsPage());
            }
        };
        var prereleases = Toggle(Glyph.Lab, T["Include prereleases"], () => Settings.Prereleases, Updater.SetPrereleases, () => T["Get early versions from GitHub. They can be less stable."]);
        OnUpdate(() =>
        {
            version.Text = Updater.VersionText;
            status.Text = Updater.Status ?? "";
            status.Visibility = If(Updater.Status != null);
            check.IsEnabled = Updater.CanCheck;
            prereleases.Element.IsHitTestVisible = Updater.CanCheck;
            choose.IsEnabled = Updater.CanCheck || Updater.IsRestoring;
            choose.Content = Updater.IsRestoring ? T["Cancel"] : T["Choose version…"];
        });
        return Ui.SettingsScroll(
            Group(Title, false, Custom("LocalSend", card)),
            Group(Title, false,
                Toggle(Glyph.Refresh, T["Automatic updates"], () => Settings.AutomaticUpdates, value => Settings.AutomaticUpdates = value,
                    () => T["Check for and download updates at startup. Restart when ready to install."]),
                prereleases),
            Group(Title, false,
                Option(Glyph.Document, T["Release notes"], open: () => Window.OpenSettings(new ChangelogPage())),
                Option(Glyph.History, T["Earlier versions"], choose, () => T["Go back to a version published on GitHub."]),
                Option(Glyph.Link, T["Source code and issues"], Ui.Link("GitHub", ReleaseSource.Repository))));
    }
}

/// <summary>Lets the user go back to an earlier release.</summary>
public sealed partial class VersionsPage : AppPage
{
    private readonly ContentControl content = new() { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
    private Task<IReadOnlyList<PublishedVersion>>? loading;

    public override string Title => T["Earlier versions"];

    private static Updater Updater => Window.Updater;

    public override void Opened() => Load().Forget();

    protected override UIElement Build()
    {
        (content.Parent as Panel)?.Children.Remove(content);
        if (loading is { IsCompletedSuccessfully: true })
        {
            Show(loading.Result);
        }
        return Ui.SettingsScroll(content);
    }

    private async Task Load()
    {
        content.Content = new ProgressRing { Margin = new Thickness(0, 24, 0, 24) };
        try
        {
            loading = ReleaseCatalog.List(CancellationToken.None);
            Show(await loading);
        }
        catch (Exception e)
        {
            Log.Warning("Could not load the published versions", e);
            content.Content = Note(T["Couldn’t get the versions from GitHub. Check your internet connection and try again."]);
        }
    }

    private void Show(IReadOnlyList<PublishedVersion> versions)
    {
        var earlier = versions.Where(v => v.Version < Updater.CurrentVersion).ToList();
        var note = earlier.Count == 0 ? T["No earlier versions were found on GitHub."] : Updater.IsInstalled ? T["LocalSend downloads this version and restarts. Automatic updates are turned off so it stays installed. Settings and features added later may be unavailable."] : T["Install LocalSend using the Velopack installer to enable updates."];
        content.Content = Ui.Column(6, [Note(note), .. earlier.Select((version, index) => Item(version, expanded: index == 0))]);
    }

    private static Expander Item(PublishedVersion version, bool expanded)
    {
        var restorable = Updater.IsInstalled && version.Installable;
        var button = Ui.Button(restorable ? T["Restore"] : T["View on GitHub"], null, () =>
        {
            if (restorable)
            {
                Updater.Restore(version).Forget();
            }
            else
            {
                ShellIntegration.Open(version.Page);
            }
        });
        var date = $"{version.Date.ToLocalTime():d}" + (version.Prerelease ? $" · {T["Prerelease"]}" : "");
        var header = Ui.Fill(1, 14, Ui.Icon(Glyph.History, 22), Ui.Column(4, Ui.Text($"{version.Version}", "SettingTitle"), Ui.Text(date, "SettingDescription")), button);
        header.Padding = new Thickness(4, 14, 4, 14);
        var expander = new Expander
        {
            Header = header,
            Content = Ui.Column(8, version.Installable ? null : Ui.Text(T["This version can’t be restored from the app. Download its installer from GitHub."], "Secondary"), MarkdownView.Render(version.Notes)),
            IsExpanded = expanded,
            HorizontalAlignment = HorizontalAlignment.Stretch,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
        };
        Ui.Name(expander, $"{version.Version}");
        return expander;
    }

    private static TextBlock Note(string text)
    {
        var note = Ui.Text(text, "SettingDescription");
        note.Margin = new Thickness(0, 0, 0, 8);
        return note;
    }
}

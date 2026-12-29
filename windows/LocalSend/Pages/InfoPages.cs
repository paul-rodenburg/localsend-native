using System.Text.RegularExpressions;
using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;

namespace LocalSend;

public sealed partial class ChangelogPage : AppPage
{
    public override string Title => T["Release Notes"];
    protected override UIElement Build() => Ui.SettingsScroll(Changelog.Load().Select((release, index) =>
    {
        var card = new Border { Style = Ui.Style("SettingCard"), Child = MarkdownView.Render(release.Markdown), Padding = new Thickness(20, 14, 20, 16) };
        var heading = Ui.Text(release.Version, "SettingGroup");
        if (index == 0) heading.Margin = new Thickness(0, 0, 0, 10);
        return Ui.Column(0, heading, card);
    }));
}

public sealed partial class LicensesPage : AppPage
{
    public override string Title => T["License Notices"];

    private static UIElement Credits() => Ui.Column(4,
        Ui.Title(T.Format("Published by {0}", AppInfo.Publisher)),
        Ui.Link(T["Original LocalSend by Tien Nam Do and contributors"], "https://github.com/localsend/localsend/graphs/contributors"));

    protected override UIElement Build() => Ui.SettingsList(Credits(), File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Assets", "Licenses.txt"))
        .ReplaceLineEndings("\n").Split("\n\f\n").Select(section => new RowItem(section.Split('\n')[0], _ =>
        {
            var (title, text) = section.Split('\n', 2) is [var first, var rest] ? (first, rest) : (section, "");
            var expander = new Expander
            {
                Header = title,
                HorizontalAlignment = HorizontalAlignment.Stretch,
                HorizontalContentAlignment = HorizontalAlignment.Stretch,
                Margin = new Thickness(0, 0, 0, 4),
            };
            expander.Expanding += (_, _) => expander.Content ??= Ui.Text(text.Trim(), selectable: true);
            return expander;
        })));
}

using System.Globalization;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LocalSend;

public sealed partial class StatisticsTab : EnginePage
{
    private static readonly int[] periods = [7, 30, 365];
    private int period = 1;

    public override string Title => T["Statistics"];

    protected override bool Observes(string kind) => kind is "statistics" or "knownDevices";

    protected override UIElement Build()
    {
        var statistics = Core.Statistics;
        var total = statistics.Total;
        var used = total.SentFiles + total.ReceivedFiles > 0;
        var reset = Ui.IconButton(Glyph.Undo, T["Reset the statistics"], async () =>
        {
            if (await Dialogs.Confirm(T["Reset the statistics?"], T["The history stays as it is."], T["Reset"]))
                Native.Send(new { command = "resetStatistics" });
        });
        reset.IsEnabled = used;
        if (!used) return Ui.Page(Title, null, Ui.Scroll(14, Ui.Empty(Glyph.Chart, T["Nothing here yet"], T["Your transfers are counted on this Mac only."])), reset);

        var tiles = new Grid { ColumnSpacing = 12, ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() } };
        tiles.Children.Add(Tile(T["Received"], Glyph.Receive, total.Received, total.ReceivedFiles));
        tiles.Children.Add(Tile(T["Sent"], Glyph.Send, total.Sent, total.SentFiles));
        Grid.SetColumn((FrameworkElement)tiles.Children[1], 1);
        var choice = Ui.Choice([T["7 days"], T["30 days"], T["1 year"]], period, i => { period = i; Rebuild(); });
        Ui.Name(choice, T["Period"]);
        return Ui.Page(Title, null, Ui.Scroll(14, tiles, Ui.Card(Ui.Column(12, Ui.Fill(0, 8, Ui.Text(T["Per day"], "SubtitleTextBlockStyle"), choice), Chart(statistics))),
            statistics.Devices.Count == 0 ? null : PerDevice(statistics)), reset);
    }

    private static Border Tile(string title, string glyph, long size, long files) => Ui.Card(Ui.Fill(1, 16, Ui.Icon(glyph, 28, "AccentIcon"),
        Ui.Column(2, Ui.Text(title, "Secondary"), Ui.Text(Format.FileSize(size), "TitleTextBlockStyle"), Ui.Text(T.Files((int)Math.Min(files, int.MaxValue)), "Secondary"))));

    /// <summary>Two bars for every day, or for every month of a year.</summary>
    private StackPanel Chart(Statistics statistics)
    {
        var today = DateOnly.FromDateTime(DateTime.Today);
        var first = today.AddDays(1 - periods[period]);
        var monthly = period == 2;
        DateOnly Slot(DateOnly day) => monthly ? new(day.Year, day.Month, 1) : day;
        var slots = new SortedDictionary<DateOnly, (long Received, long Sent)>();
        for (var day = first; day <= today; day = day.AddDays(1)) slots[Slot(day)] = (0, 0);
        foreach (var (name, amount) in statistics.Days)
        {
            if (!DateOnly.TryParseExact(name, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var day) || day < first || day > today) continue;
            var (received, sent) = slots[Slot(day)];
            slots[Slot(day)] = (received + amount.Received, sent + amount.Sent);
        }

        const double Height = 180;
        var peak = Math.Max(1, slots.Values.Max(v => Math.Max(v.Received, v.Sent)));
        Brush incoming = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"], outgoing = new SolidColorBrush(Windows.UI.Color.FromArgb(255, 217, 119, 6));
        Border Bar(long value, Brush brush) => new()
        {
            Height = value == 0 ? 0 : Math.Max(2, Height * value / peak), Background = brush, CornerRadius = new(2, 2, 0, 0),
            VerticalAlignment = VerticalAlignment.Bottom, MaxWidth = 22,
        };
        var bars = new Grid { Height = Height, ColumnSpacing = slots.Count > 20 ? 3 : 10 };
        foreach (var (index, (day, (received, sent))) in slots.Index())
        {
            bars.ColumnDefinitions.Add(new ColumnDefinition());
            // The background makes the tooltip appear above short bars, too.
            var group = new Grid
            {
                Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent), ColumnSpacing = 1,
                ColumnDefinitions = { new ColumnDefinition(), new ColumnDefinition() }, Children = { Bar(received, incoming), Bar(sent, outgoing) },
            };
            Grid.SetColumn((FrameworkElement)group.Children[1], 1);
            Grid.SetColumn(group, index);
            ToolTipService.SetToolTip(group, $"{Label(day)}\n{T["Received"]}: {Format.FileSize(received)}\n{T["Sent"]}: {Format.FileSize(sent)}");
            bars.Children.Add(group);
        }
        string Label(DateOnly day) => day.ToString(monthly ? "Y" : "d MMM", CultureInfo.CurrentCulture);

        var scale = new Grid { Height = Height, Margin = new Thickness(0, 0, 10, 0) };
        foreach (var (value, position) in new[] { (peak, VerticalAlignment.Top), (peak / 2, VerticalAlignment.Center), (0L, VerticalAlignment.Bottom) })
        {
            var label = Ui.Text(Format.FileSize(value), "Secondary");
            label.FontSize = 12;
            label.VerticalAlignment = position;
            scale.Children.Add(label);
        }
        var lines = new Grid { Height = Height };
        foreach (var position in new[] { VerticalAlignment.Top, VerticalAlignment.Center, VerticalAlignment.Bottom })
            lines.Children.Add(new Border { Style = Ui.Style("SettingDivider"), VerticalAlignment = position });
        var plot = new Grid { Children = { lines, bars } };
        var last = Ui.Text(Label(slots.Keys.Last()), "Secondary");
        last.HorizontalAlignment = HorizontalAlignment.Right;
        var dates = new Grid { Children = { Ui.Text(Label(slots.Keys.First()), "Secondary"), last } };
        Grid.SetColumn(plot, 1);
        Grid.SetColumn(dates, 1);
        Grid.SetRow(dates, 1);
        var chart = new Grid
        {
            RowSpacing = 6, ColumnDefinitions = { new ColumnDefinition { Width = GridLength.Auto }, new ColumnDefinition() },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } }, Children = { scale, plot, dates },
        };
        Ui.Name(chart, string.Join(", ", slots.Where(s => s.Value.Received + s.Value.Sent > 0)
            .Select(s => $"{Label(s.Key)}: {T["Received"]} {Format.FileSize(s.Value.Received)}, {T["Sent"]} {Format.FileSize(s.Value.Sent)}")));
        StackPanel Legend(string name, Brush brush) => Ui.Row(6, new Border { Width = 10, Height = 10, CornerRadius = new(2), Background = brush }, Ui.Text(name, "Secondary"));
        return Ui.Column(12, chart, Ui.Row(16, Legend(T["Received"], incoming), Legend(T["Sent"], outgoing)));
    }

    private static Border PerDevice(Statistics statistics)
    {
        var devices = statistics.Devices.OrderByDescending(d => d.Value.Sent + d.Value.Received).Take(10).ToList();
        var most = Math.Max(1, devices[0].Value.Sent + devices[0].Value.Received);
        return Ui.Card(Ui.Column(14, [Ui.Text(T["Per device"], "SubtitleTextBlockStyle"), .. devices.Select(d => Ui.Column(6,
            Ui.Fill(0, 12, Ui.Line(Core.Known.FirstOrDefault(k => k.Fingerprint == d.Key)?.Name ?? d.Value.Name ?? d.Key),
                Ui.Text($"↓ {Format.FileSize(d.Value.Received)}  ↑ {Format.FileSize(d.Value.Sent)}", "Secondary")),
            new ProgressBar { Maximum = most, Value = d.Value.Sent + d.Value.Received }))]));
    }
}

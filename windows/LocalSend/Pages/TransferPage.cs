using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace LocalSend;

/// <summary>One transfer with its files.</summary>
public sealed partial class TransferPage : EnginePage
{
    private readonly string id;
    private readonly Dictionary<string, RowItem> rows = [];
    private Transfer transfer;
    private Action progress = () => { }, count = () => { };
    private string? current;

    public TransferPage(string id)
    {
        this.id = id;
        transfer = Core.Transfers[id];
        Incoming = transfer.Incoming;
    }

    public bool Incoming { get; }

    public override string Title => transfer.Device.Name;

    /// <summary>The file that is on its way.</summary>
    private string? Current => transfer.State == "active" ? transfer.Files.FirstOrDefault(f => !transfer.Results.ContainsKey(f.Id))?.Id : null;

    public override void Opened()
    {
        base.Opened();
        Core.FileChanged += RefreshFile;
    }

    public override void Closed()
    {
        Core.FileChanged -= RefreshFile;
        base.Closed();
    }

    protected override bool Observes(string kind)
    {
        if (!Core.Transfers.TryGetValue(id, out var latest)) return false;
        var changed = latest != transfer || shown != latest.State;
        transfer = latest;
        if (kind == "progress") progress();
        // Other transfers cause the same events.
        return kind is "transfer" or "state" && changed;
    }

    private string shown = "";

    private void RefreshFile(string transferId, string file)
    {
        if (transferId != id) return;
        rows.GetValueOrDefault(file)?.Refresh?.Invoke();
        if (Current is { } next && next != current) rows.GetValueOrDefault(next)?.Refresh?.Invoke();
        current = Current;
        count();
    }

    protected override UIElement Build()
    {
        rows.Clear();
        shown = transfer.State;
        current = Current;
        var details = Ui.Text("", "Secondary", center: true);
        // How long it takes is only known while files are on their way.
        var bar = new ProgressBar { Maximum = 1, IsIndeterminate = !transfer.Done && transfer.State != "active" };
        var highest = Ui.Text("", "Secondary");
        highest.FontSize = 12;
        var graph = new Microsoft.UI.Xaml.Shapes.Polyline
            { Stroke = (Brush)Application.Current.Resources["AccentFillColorDefaultBrush"], StrokeThickness = 2, Height = 52, FlowDirection = FlowDirection.LeftToRight };
        var speed = Ui.Column(4, graph, highest);
        void Update()
        {
            bar.Value = transfer.Fraction;
            details.Text = transfer.Details(T);
            speed.Visibility = transfer.Samples.Count > 3 ? Visibility.Visible : Visibility.Collapsed;
            if (transfer.Samples.Count < 4 || graph.ActualWidth == 0 && speed.ActualWidth == 0) return;
            var (peak, start, end) = (transfer.Samples.Max(s => s.Speed), transfer.Samples[0].Time, transfer.Samples[^1].Time);
            var points = new PointCollection();
            foreach (var (time, value) in transfer.Samples)
                points.Add(new((time - start) / Math.Max(0.1, end - start) * speed.ActualWidth, 50 - 48.0 * value / peak));
            graph.Points = points;
            highest.Text = T.Format("Highest speed {0}/s", Format.FileSize(peak));
        }
        speed.SizeChanged += (_, e) => { if (e.NewSize.Width != e.PreviousSize.Width) Update(); };
        speed.Loaded += (_, _) => Update();
        Update();
        progress = Update;

        var icon = Ui.Icon(Glyph.Of(transfer.Device), 56, "AccentIcon");
        var state = Ui.Row(8, transfer.Done ? Ui.Icon(Glyph.Of(transfer), 20, transfer.State == "finished" ? "AccentIcon" : "WarningIcon") : null,
            Ui.Text(transfer.Title(T), "SubtitleTextBlockStyle", center: true));
        state.HorizontalAlignment = HorizontalAlignment.Center;
        var status = Ui.Column(14, bar, speed);
        status.MaxWidth = 460;
        var heading = Ui.Text("", "SettingGroup");
        count = () => heading.Text = transfer.Files.Length == 0 ? "" : transfer.Done ? T["Files"]
            : T.Format("{0} of {1} files", transfer.Results.Count, transfer.Files.Length);
        count();
        var hero = Ui.Column(14, icon, Ui.Column(4, state, details), transfer.Error == null ? null : Ui.Text(transfer.Error, "Warning", selectable: true, center: true),
            status, Buttons(), heading);
        foreach (var file in transfer.Files) rows[file.Id] = new RowItem(file.Name, row => FileRow(file, row));
        return Ui.Page(Title, T[transfer.Incoming ? "Incoming" : "Outgoing"], Ui.SettingsList(hero, transfer.Files.Select(f => rows[f.Id])));
    }

    private StackPanel Buttons()
    {
        if (!transfer.Done) return Actions(Ui.Button(T["Cancel"], null, () => Native.Send(new { command = "cancel", id })));
        var saved = transfer.SavedPaths.ToList();
        return Actions(saved.Count == 0 ? null : Ui.Button(T["Show in Folder"], Glyph.Folder, () => ShellIntegration.ShowInFolder(saved[0]), accent: true),
            saved.Count == 1 ? Ui.Button(T["Open"], Glyph.Open, () => ShellIntegration.Open(saved[0])) : null,
            !transfer.Incoming && transfer.State != "finished" && transfer.Items.Length > 0
                ? Ui.Button(T["Try Again"], Glyph.Retry, () => { if (Core.SendAgain(transfer) is { } next) Window.SelectTransfer(next); }, accent: true) : null,
            Ui.Button(T["Done"], null, () => Core.Remove(transfer)));
    }

    private ContentControl FileRow(TransferFile file, RowItem row)
    {
        var item = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
        string? Path() => transfer.Results.GetValueOrDefault(file.Id)?.Path;
        item.DoubleTapped += (_, _) => { if (Path() is { } path) ShellIntegration.Open(path); };
        row.Refresh = () =>
        {
            var result = transfer.Results.GetValueOrDefault(file.Id);
            FrameworkElement? mark = null;
            if (result != null)
            {
                var finished = result.State == "finished";
                mark = Ui.Icon(finished ? Glyph.Accept : Glyph.Warning, 14, finished ? "AccentIcon" : "WarningIcon");
                Ui.Describe(mark, T[finished ? "Finished" : "Failed"]);
            }
            else if (file.Id == Current) mark = new ProgressRing { Width = 16, Height = 16, MinWidth = 16, MinHeight = 16 };
            var end = new Grid { Width = 20, Children = { mark ?? new Border() } };
            var type = FileNames.GuessType(file.Name);
            var content = Ui.Fill(1, 12, Ui.Thumbnail(type, result?.Path, size: 32),
                Ui.Column(2, Ui.Line(file.Name), result?.Error == null ? null : Ui.Text(result.Error, "Warning")), Ui.Text(Format.FileSize(file.Size), "Secondary"), end);
            content.Padding = new Thickness(12, 6, 12, 6);
            // Without a background, only the texts would react to the mouse.
            content.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
            item.Content = content;
            item.ContextFlyout = result?.Path is not { } path ? null : Ui.Menu((T["Open"], Glyph.Open, () => ShellIntegration.Open(path)),
                (T["Show in Folder"], Glyph.Folder, () => ShellIntegration.ShowInFolder(path)));
        };
        row.Refresh();
        return item;
    }
}

using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>A page with groups of settings, each in its own row.</summary>
public abstract partial class SettingsPage : AppPage
{
    private const double ControlWidth = 200;

    /// <param name="Element">The row including its divider.</param>
    /// <param name="IsAvailable">Whether the setting currently applies.</param>
    /// <param name="Keywords">What else can be found, for example on the page that the row opens.</param>
    protected sealed record Row(
        string Title, StackPanel Element, Border Divider, TextBlock Hint, Func<string?>? Description, Func<bool> IsAvailable, Func<IEnumerable<string>> Keywords);

    private sealed record Section(string Title, TextBlock? Heading, Border Card, IReadOnlyList<Row> Rows);

    private readonly List<Section> sections = [];
    private Action update = () => { };
    private bool ready;

    protected static Settings Settings => Core.Settings;

    /// <summary>The settings of the engine, or null until it has started.</summary>
    protected static BridgeSettings S => Core.Options;

    /// <summary>Whether the rows themselves depend on this event of the engine. Otherwise they are only updated.</summary>
    protected virtual bool Rebuilds(string kind) => false;

    protected string Query { get; set; } = "";

    /// <summary>Whether the search found something.</summary>
    protected bool AnyVisible => sections.Any(s => s.Card.Visibility == Visibility.Visible);

    public override void Opened()
    {
        Settings.Changed += OnSettingChanged;
        Core.Changed += OnEngineChanged;
    }

    public override void Closed()
    {
        Settings.Changed -= OnSettingChanged;
        Core.Changed -= OnEngineChanged;
    }

    protected sealed override UIElement Build()
    {
        sections.Clear();
        update = () => { };
        ready = S != null;
        if (!ready)
        {
            return Ui.SettingsScroll(Ui.Text(T["Starting…"], "Secondary"));
        }
        var content = BuildContent();
        Update();
        return content;
    }

    protected abstract UIElement BuildContent();

    /// <summary>Has to run whenever a setting or the server changes.</summary>
    protected void OnUpdate(Action action) => update += action;

    /// <summary>Updates everything that depends on other settings or the server.</summary>
    protected void Update()
    {
        update();
        Filter();
    }

    /// <summary>Hides the settings that do not apply or do not match the search.</summary>
    protected void Filter()
    {
        bool Matches(string text) => text.Contains(Query, StringComparison.CurrentCultureIgnoreCase);
        foreach (var section in sections)
        {
            var all = section.Title != "" && Matches(section.Title);
            var shown = false;
            foreach (var row in section.Rows)
            {
                // A row that opens another page lists the matches on that page.
                var found = Query == "" ? [] : row.Keywords().Where(Matches).Distinct().Take(3).ToList();
                var visible = row.IsAvailable() && (all || Query == "" || found.Count > 0 || Matches(row.Title));
                row.Element.Visibility = If(visible);
                row.Divider.Visibility = If(visible && shown);
                shown |= visible;
                row.Hint.Text = found.Count > 0 ? string.Join(" · ", found) : row.Description?.Invoke() ?? "";
                row.Hint.Visibility = If(row.Hint.Text != "");
            }
            section.Card.Visibility = If(shown);
            section.Heading?.Visibility = If(shown);
        }
    }

    protected static Visibility If(bool condition) => condition ? Visibility.Visible : Visibility.Collapsed;

    /// <summary>Settings that belong together. Without a visible heading, the title is only used for the search.</summary>
    protected StackPanel Group(string title, bool heading, params IReadOnlyList<Row> rows)
    {
        var text = heading ? Ui.Text(title, "SettingGroup") : null;
        var card = new Border { Style = Ui.Style("SettingCard"), Child = Ui.Column(0, rows.Select(r => r.Element)) };
        if (!heading)
        {
            card.Margin = new Thickness(0, 16, 0, 0);
        }
        sections.Add(new Section(title, text, card, rows));
        return Ui.Column(0, text, card);
    }

    protected static Row Option(
        string glyph, string title, FrameworkElement? control = null, Func<string?>? description = null, Func<bool>? available = null, Action? open = null,
        Func<IEnumerable<string>>? keywords = null)
    {
        var hint = Ui.Text("", "SettingDescription");
        var text = Ui.Column(4, Ui.Text(title, "SettingTitle"), hint);
        var grid = new Grid
        {
            Style = Ui.Style("SettingRow"),
            ColumnDefinitions =
            {
                new ColumnDefinition { Width = new GridLength(38) }, new ColumnDefinition(), new ColumnDefinition { Width = GridLength.Auto },
            },
            RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition { Height = GridLength.Auto } },
            Children = { Ui.Icon(glyph, 22), text },
        };
        Grid.SetColumn(text, 1);
        text.VerticalAlignment = VerticalAlignment.Center;
        if (open != null)
        {
            control = Ui.Chevron();
        }
        if (control != null)
        {
            control.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(control, 2);
            grid.Children.Add(control);
            if (control is Button)
            {
                // Its content is what it does or the current value, which must be read out as well.
                AutomationProperties.SetHelpText(control, title);
            }
            else if (control is Control)
            {
                Ui.Name(control, title);
            }
        }
        if (control is Panel || control?.Width >= ControlWidth)
        {
            // With little space, wide controls are below the text.
            grid.SizeChanged += (_, e) =>
            {
                var stacked = e.NewSize.Width < 520;
                Grid.SetRow(control, stacked ? 1 : 0);
                Grid.SetColumn(control, stacked ? 1 : 2);
                Grid.SetColumnSpan(control, stacked ? 2 : 1);
                control.HorizontalAlignment = stacked ? HorizontalAlignment.Left : HorizontalAlignment.Right;
                control.Margin = new Thickness(0, stacked ? 12 : 0, 0, 0);
            };
        }

        FrameworkElement content = grid;
        if (open != null)
        {
            var button = Ui.Button(null, null, open, style: "SubtleButtonStyle");
            button.Content = grid;
            button.Padding = new Thickness(0);
            button.HorizontalAlignment = HorizontalAlignment.Stretch;
            button.HorizontalContentAlignment = HorizontalAlignment.Stretch;
            Ui.Name(button, title);
            content = button;
        }
        return Custom(title, content, hint, description, available, keywords);
    }

    /// <summary>A row with any content.</summary>
    protected static Row Custom(
        string title, FrameworkElement content, TextBlock? hint = null, Func<string?>? description = null, Func<bool>? available = null,
        Func<IEnumerable<string>>? keywords = null)
    {
        var divider = new Border { Style = Ui.Style("SettingDivider") };
        return new Row(title, Ui.Column(0, divider, content), divider, hint ?? new TextBlock(), description, available ?? (() => true), keywords ?? (() => []));
    }

    protected Row Toggle(string glyph, string label, Func<bool> get, Action<bool> set, Func<string?>? description = null, Func<bool>? available = null,
        Func<bool>? enabled = null)
    {
        // Without its texts, the switch would leave space for them.
        var toggle = new ToggleSwitch { OnContent = null, OffContent = null, MinWidth = 0, IsOn = get(), Margin = new Thickness(0, -4, -12, -4) };
        var updating = false;
        toggle.Toggled += (_, _) =>
        {
            if (!updating && toggle.IsOn != get())
            {
                set(toggle.IsOn);
            }
        };
        OnUpdate(() =>
        {
            updating = true;
            toggle.IsOn = get();
            toggle.IsEnabled = enabled?.Invoke() ?? true;
            updating = false;
        });
        return Option(glyph, label, toggle, description, available);
    }

    protected ComboBox Select(IEnumerable<object> options, Func<int> get, Action<int> set)
    {
        var box = new ComboBox { Width = ControlWidth };
        foreach (var option in options)
        {
            box.Items.Add(new ComboBoxItem { Content = option });
        }
        box.SelectedIndex = get();
        box.SelectionChanged += (_, _) =>
        {
            if (box.SelectedIndex != -1 && box.SelectedIndex != get())
            {
                set(box.SelectedIndex);
            }
        };
        OnUpdate(() => box.SelectedIndex = get());
        return box;
    }

    private void OnEngineChanged(string kind)
    {
        if (kind == "restored" || ready != (S != null) || (ready && Rebuilds(kind))) Rebuild();
        else if (ready && kind is "settings" or "visibility" or "knownDevices" or "status") Update();
    }

    private void OnSettingChanged(string property)
    {
        // Another language rebuilds the whole window.
        if (ready && property != nameof(Settings.Locale)) Update();
    }
}

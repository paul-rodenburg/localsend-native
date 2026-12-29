using Microsoft.UI.Text;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Microsoft.UI.Xaml.Media.Imaging;

namespace LocalSend;

/// <summary>Code points of Segoe Fluent Icons.</summary>
internal static class Glyph
{
    public const string Accept = "\uE8FB", Add = "\uE710", Cancel = "\uE711", Copy = "\uE8C8", Delete = "\uE74D", Dice = "\uE8B1", Document = "\uE8A5",
        Down = "\uE74B", Edit = "\uE70F", Favorite = "\uE734", FavoriteFilled = "\uE735", Folder = "\uE8B7", Globe = "\uE774", Help = "\uE897",
        History = "\uE81C", Info = "\uE946", Key = "\uE8D7", More = "\uE712", Open = "\uE8A7", Paste = "\uE77F", Pc = "\uE977",
        Play = "\uE768", QrCode = "\uED14", Receive = "\uE896", Refresh = "\uE72C", Retry = "\uE72C", Send = "\uE724", Settings = "\uE713",
        Shield = "\uEA18", Speed = "\uEC4A", Stop = "\uE71A", Sync = "\uE895", Target = "\uE8B0", Text = "\uE8E4", Tv = "\uE7F4",
        Undo = "\uE7A7", Bug = "\uEBE8", Warning = "\uE7BA", Chart = "\uE9D2", Camera = "\uE722", Block = "\uE8F8",
        Check = "\uE9D9", Clock = "\uE823", Error = "\uEA39", Keyboard = "\uE765", View = "\uE890", Photo = "\uE8B9", Save = "\uE74E", Up = "\uE74A";

    // Settings
    public const string Animation = "\uE945", Brightness = "\uE706", Broadcast = "\uEC05", Checksum = "\uE928", Color = "\uE790", Finish = "\uE930",
        Hide = "\uED1A", Lab = "\uE8FF", Link = "\uE71B", Lock = "\uE72E", Menu = "\uEC50", Network = "\uE968", Pin = "\uE718", Port = "\uE839", Power = "\uE7E8",
        Rename = "\uE8AC", Server = "\uE95A", Tag = "\uE8EC", Timer = "\uE916", Tray = "\uE921", Update = "\uE777", Window = "\uE737";

    public static string Of(Transfer transfer) => transfer.State switch
    {
        "finished" => Accept, "failed" or "interrupted" => Warning, "declined" or "cancelled" or "cancelledByPeer" or "busy" => Cancel,
        "pin" or "pinInvalid" => Lock, "queued" => Clock, _ => transfer.Incoming ? Receive : Send,
    };

    public static string Of(Device device) => Of(device.Icon == "" ? device.Kind : device.Icon);

    public static string Of(string kind) => kind switch
    {
        "phone" or "mobile" => "\uE8EA", "tablet" => "\uE70A", "laptop" => "\uE7F8", "server" => Network,
        "tv" => Tv, "game" => "\uE7FC", "camera" => "\uE722", "printer" => "\uE749", "home" => "\uE80F",
        "work" => "\uE821", "person" => "\uE77B", "heart" => "\uEB51", "web" => Globe, _ => Pc,
    };

    public static string Of(FileType type) => type switch
    {
        FileType.Image => "\uE8B9",
        FileType.Video => "\uE714",
        FileType.Pdf => "\uEA90",
        FileType.Text => Text,
        FileType.Apk => "\uE71D",
        _ => Document,
    };
}

/// <summary>Short forms to create controls.</summary>
internal static class Ui
{
    public const double PageWidth = 700;

    /// <summary>The pages of the settings are wider, with their title above them.</summary>
    public const double SettingsWidth = 1080, SettingsPadding = 28;

    public static Style Style(string key) => (Style)Application.Current.Resources[key];

    public static TextBlock Text(string text, string style = "BodyTextBlockStyle", bool selectable = false, bool center = false) => new()
    {
        Text = text,
        Style = Style(style),
        TextWrapping = TextWrapping.Wrap,
        IsTextSelectionEnabled = selectable,
        TextAlignment = center ? TextAlignment.Center : TextAlignment.Start,
        HorizontalAlignment = center ? HorizontalAlignment.Center : HorizontalAlignment.Stretch,
    };

    public static TextBlock Title(string text) => Text(text, "BodyStrongTextBlockStyle");

    /// <summary>A text that is cut off instead of being wrapped.</summary>
    public static TextBlock Line(string text, string style = "BodyTextBlockStyle")
    {
        var block = Text(text, style);
        block.TextWrapping = TextWrapping.NoWrap;
        block.TextTrimming = TextTrimming.CharacterEllipsis;
        return block;
    }

    public static FontIcon Icon(string glyph, double size = 16, string? style = null) => new() { Glyph = glyph, FontSize = size, Style = style == null ? null : Style(style) };

    /// <summary>Marks something that opens another page.</summary>
    public static FontIcon Chevron(string? style = null)
    {
        var icon = Icon("\uE76C", 14, style);
        icon.MirroredWhenRightToLeft = true;
        return icon;
    }

    public static StackPanel Column(double spacing, params IEnumerable<UIElement?> children) => Stack(Orientation.Vertical, spacing, children);

    public static StackPanel Row(double spacing, params IEnumerable<UIElement?> children) => Stack(Orientation.Horizontal, spacing, children);

    /// <summary>Lets the child at an index take the remaining width.</summary>
    public static Grid Fill(int index, double spacing, params UIElement[] children)
    {
        var grid = new Grid { ColumnSpacing = spacing };
        for (var i = 0; i < children.Length; i++)
        {
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = i == index ? new GridLength(1, GridUnitType.Star) : GridLength.Auto });
            Grid.SetColumn((FrameworkElement)children[i], i);
            if (children[i] is FrameworkElement { VerticalAlignment: VerticalAlignment.Stretch } child)
            {
                child.VerticalAlignment = VerticalAlignment.Center;
            }
            grid.Children.Add(children[i]);
        }
        return grid;
    }

    public static Border Card(UIElement child) => new() { Style = Style("Card"), Child = child };

    public static Border Badge(string text) => new() { Style = Style("Badge"), Child = Text(text, "CaptionTextBlockStyle"), VerticalAlignment = VerticalAlignment.Center };

    public static Button Button(string? text, string? glyph, Action onClick, bool accent = false, string? style = null)
    {
        var button = new Button { Style = Style(style ?? (accent ? "AccentButtonStyle" : "DefaultButtonStyle")), Content = Label(text, glyph) };
        button.Click += (_, _) => onClick();
        if (text != null)
        {
            Name(button, text);
        }
        return button;
    }

    /// <summary>A button without a border that only shows an icon.</summary>
    public static Button IconButton(string glyph, string tooltip, Action onClick)
    {
        var button = Button(null, glyph, onClick, style: "SubtleButtonStyle");
        button.Padding = new Thickness(8);
        Describe(button, tooltip);
        return button;
    }

    public static HyperlinkButton Link(string text, string url)
    {
        var button = new HyperlinkButton { Content = text };
        button.Click += (_, _) => ShellIntegration.Open(url);
        return button;
    }

    public static object? Label(string? text, string? glyph)
    {
        if (text == null || glyph == null)
        {
            return glyph == null ? text : Icon(glyph);
        }
        return Row(8, Icon(glyph), new TextBlock { Text = text });
    }

    public static void Describe(FrameworkElement element, string tooltip)
    {
        ToolTipService.SetToolTip(element, tooltip);
        Name(element, tooltip);
    }

    /// <summary>Sets the name for screen readers.</summary>
    public static void Name(FrameworkElement element, string name) => Microsoft.UI.Xaml.Automation.AutomationProperties.SetName(element, name);

    public static CheckBox Check(string text, bool value, Action<bool> onChanged)
    {
        var box = new CheckBox { Content = text, IsChecked = value };
        box.Click += (_, _) => onChanged(box.IsChecked == true);
        return box;
    }

    /// <summary>A menu with an item for each action. A missing one is left out, and an empty text separates them.</summary>
    public static MenuFlyout Menu(params IEnumerable<(string Text, string? Glyph, Action Run)?> items)
    {
        var menu = new MenuFlyout();
        foreach (var (text, glyph, run) in items.OfType<(string, string?, Action)>())
        {
            if (text == "")
            {
                menu.Items.Add(new MenuFlyoutSeparator());
                continue;
            }
            var item = new MenuFlyoutItem { Text = text, Icon = glyph == null ? null : Icon(glyph) };
            item.Click += (_, _) => run();
            menu.Items.Add(item);
        }
        return menu;
    }

    public static readonly (string, string?, Action)? Separator = ("", null, () => { });

    /// <summary>What a page shows when it has nothing yet.</summary>
    public static StackPanel Empty(string glyph, string title, string text, params UIElement[] actions)
    {
        var icon = Icon(glyph, 36, "SecondaryIcon");
        var panel = Column(10, [icon, Text(title, "SubtitleTextBlockStyle", center: true), Text(text, "Secondary", center: true), .. actions]);
        panel.MaxWidth = 460;
        panel.Padding = new Thickness(16, 32, 16, 32);
        return panel;
    }

    /// <summary>A choice between a few options that are all visible.</summary>
    public static SelectorBar Choice(IReadOnlyList<string> options, int selected, Action<int> onChanged)
    {
        var bar = new SelectorBar { HorizontalAlignment = HorizontalAlignment.Center };
        foreach (var option in options)
        {
            bar.Items.Add(new SelectorBarItem { Text = option });
        }
        bar.SelectedItem = bar.Items[selected];
        bar.SelectionChanged += (_, _) => onChanged(bar.Items.IndexOf(bar.SelectedItem));
        return bar;
    }

    /// <summary>The image itself, or an icon for its type.</summary>
    public static Border Thumbnail(FileType type, string? path, byte[]? bytes = null, int size = 48)
    {
        var icon = Icon(Glyph.Of(type), size / 2);
        var border = new Border { Style = Style("Thumbnail"), Width = size, Height = size, Child = icon };
        if (type == FileType.Image && (path != null || bytes != null))
        {
            // Decoding a small version needs much less memory.
            var bitmap = new BitmapImage { DecodePixelWidth = size * 2 };
            bitmap.ImageOpened += (_, _) => border.Child = null;
            border.Background = new ImageBrush { ImageSource = bitmap, Stretch = Stretch.UniformToFill };
            bitmap.ImageFailed += (_, _) => border.ClearValue(Border.BackgroundProperty);
            if (bytes != null)
            {
                bitmap.SetSourceAsync(new MemoryStream(bytes).AsRandomAccessStream()).AsTask().Forget();
            }
            else if (Uri.TryCreate(path, UriKind.Absolute, out var uri))
            {
                bitmap.UriSource = uri;
            }
        }
        return border;
    }

    public static Border Thumbnail(SelectedFile file, int size) => Thumbnail(file.Type, file.Path, file.Bytes, size);

    /// <summary>The logo in the accent color.</summary>
    public static FrameworkElement Logo(double size) => new Viewbox
    {
        Width = size,
        Height = size,
        Child = new BitmapIcon { UriSource = AssetUri("logo-512-white.png"), ShowAsMonochrome = true, Style = Style("AccentBitmap") },
    };

    public static Uri AssetUri(string name) => new(Path.Combine(AppContext.BaseDirectory, "Assets", name));

    /// <summary>Turns an element around its center.</summary>
    public static Storyboard Rotation(FrameworkElement element, TimeSpan duration, bool reverse = false)
    {
        var rotation = new RotateTransform();
        element.RenderTransform = rotation;
        element.RenderTransformOrigin = new Windows.Foundation.Point(0.5, 0.5);
        var animation = new DoubleAnimation { From = 0, To = reverse ? -360 : 360, Duration = duration, RepeatBehavior = RepeatBehavior.Forever };
        Storyboard.SetTarget(animation, rotation);
        Storyboard.SetTargetProperty(animation, "Angle");
        return new Storyboard { Children = { animation } };
    }

    public static ScrollViewer? ScrollViewerOf(DependencyObject? element)
    {
        if (element is null or ScrollViewer) return element as ScrollViewer;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
        {
            if (ScrollViewerOf(VisualTreeHelper.GetChild(element, i)) is { } viewer) return viewer;
        }
        return null;
    }

    /// <summary>A list that only creates the rows that are visible.</summary>
    public static ListView List(UIElement? header, IEnumerable<RowItem> rows) => new()
    {
        Header = header == null ? null : new ContentControl
        {
            Content = header,
            MaxWidth = PageWidth,
            HorizontalContentAlignment = HorizontalAlignment.Stretch,
            IsTabStop = false,
            Margin = new Thickness(0, 0, 0, 8),
        },
        SelectionMode = ListViewSelectionMode.None,
        Padding = new Thickness(20, 16, 20, 24),
        ItemTemplate = (DataTemplate)Application.Current.Resources["LazyRow"],
        ItemContainerStyle = Style("LazyRowContainer"),
        ItemContainerTransitions = [],
        ItemsSource = rows.ToList(),
    };

    /// <summary>A list on a page of the settings.</summary>
    public static ListView SettingsList(UIElement? header, IEnumerable<RowItem> rows)
    {
        var list = List(header, rows);
        list.Padding = new Thickness(SettingsPadding, 4, SettingsPadding, 32);
        list.ItemContainerStyle = Style("SettingsRowContainer");
        if (list.Header is ContentControl control)
        {
            control.MaxWidth = SettingsWidth - 2 * SettingsPadding;
        }
        return list;
    }

    /// <summary>A tab: its title and commands stay above the content.</summary>
    public static Grid Page(string title, string? subtitle, UIElement content, params UIElement?[] commands)
    {
        var name = Line(title, "TitleTextBlockStyle");
        Microsoft.UI.Xaml.Automation.AutomationProperties.SetHeadingLevel(name, Microsoft.UI.Xaml.Automation.Peers.AutomationHeadingLevel.Level1);
        var header = Fill(0, 12, Column(2, name, subtitle == null ? null : Line(subtitle, "Secondary")), Row(4, commands));
        header.MaxWidth = SettingsWidth;
        header.MinHeight = 72;
        header.Padding = new Thickness(SettingsPadding, 20, SettingsPadding, 12);
        Grid.SetRow((FrameworkElement)content, 1);
        return new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { header, content } };
    }

    /// <summary>The content of a page of the settings.</summary>
    public static ScrollViewer SettingsScroll(params IEnumerable<UIElement?> children) => Scroll(0, children);

    /// <summary>Content in the center of a page that scrolls if it is too long.</summary>
    public static ScrollViewer Scroll(double spacing, params IEnumerable<UIElement?> children)
    {
        var column = Column(spacing, children);
        column.MaxWidth = SettingsWidth;
        column.Padding = new Thickness(SettingsPadding, 4, SettingsPadding, 32);
        // Directly in the viewer, a column that does not use the whole width would not be centered.
        return new ScrollViewer { Content = new Grid { Children = { column } }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    private static StackPanel Stack(Orientation orientation, double spacing, IEnumerable<UIElement?> children)
    {
        var panel = new StackPanel { Orientation = orientation, Spacing = spacing };
        foreach (var child in children)
        {
            if (child == null)
            {
                continue;
            }
            if (orientation == Orientation.Horizontal && child is FrameworkElement { VerticalAlignment: VerticalAlignment.Stretch } element)
            {
                element.VerticalAlignment = VerticalAlignment.Center;
            }
            panel.Children.Add(child);
        }
        return panel;
    }
}

/// <summary>A row of <see cref="Ui.List"/>.</summary>
/// <param name="name">Describes the row to screen readers.</param>
public sealed class RowItem(string name, Func<RowItem, UIElement> create)
{
    /// <summary>What the row is about, for a list in which rows can be selected.</summary>
    public object? Tag { get; init; }

    /// <summary>Updates the row, if it is visible.</summary>
    public Action? Refresh { get; set; }

    public override string ToString() => name;

    internal UIElement Create() => create(this);
}

public sealed partial class LazyRow : ContentControl
{
    private RowItem? item;

    public LazyRow()
    {
        HorizontalContentAlignment = HorizontalAlignment.Stretch;
        IsTabStop = false;
        DataContextChanged += (_, e) =>
        {
            if (e.NewValue == item)
            {
                return;
            }
            // The row is reused for another item.
            item?.Refresh = null;
            item = e.NewValue as RowItem;
            Content = item?.Create();
        };
    }
}

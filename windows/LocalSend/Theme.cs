using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Media;
using Windows.UI;
using Windows.UI.ViewManagement;

namespace LocalSend;

/// <summary>Applies the selected color to the controls.</summary>
internal static class Theme
{
    private static readonly Color teal = Color.FromArgb(255, 0, 150, 136);
    private static readonly Color orange = Color.FromArgb(255, 233, 84, 32);

    /// <summary>The accent color, or null for the one of Windows.</summary>
    private static Color? AccentOf(Settings settings) => settings.Color switch
    {
        ColorMode.LocalSend => teal,
        ColorMode.Yaru => orange,
        ColorMode.Custom => Color.FromArgb(255, (byte)(settings.CustomColor >> 16), (byte)(settings.CustomColor >> 8), (byte)settings.CustomColor),
        _ => null,
    };

    public static ElementTheme ElementTheme(Settings settings) => settings.Color == ColorMode.Oled
        ? Microsoft.UI.Xaml.ElementTheme.Dark
        : settings.Theme switch
        {
            ThemeMode.Light => Microsoft.UI.Xaml.ElementTheme.Light,
            ThemeMode.Dark => Microsoft.UI.Xaml.ElementTheme.Dark,
            _ => Microsoft.UI.Xaml.ElementTheme.Default,
        };

    public static void Apply(Settings settings, FrameworkElement root)
    {
        var resources = Application.Current.Resources;
        var accent = AccentOf(settings);
        var system = new UISettings();
        var colors = new Dictionary<string, Color>();
        foreach (var (key, blend, type) in new[]
        {
            ("", 0, UIColorType.Accent),
            ("Light1", 0.25, UIColorType.AccentLight1), ("Light2", 0.5, UIColorType.AccentLight2), ("Light3", 0.7, UIColorType.AccentLight3),
            ("Dark1", -0.2, UIColorType.AccentDark1), ("Dark2", -0.4, UIColorType.AccentDark2), ("Dark3", -0.6, UIColorType.AccentDark3),
        })
        {
            colors[key] = accent is { } color ? Blend(color, blend) : system.GetColorValue(type);
            resources["SystemAccentColor" + key] = colors[key];
        }

        // These brushes are shared, and keep the color with which they were created.
        var themes = resources.MergedDictionaries[0].ThemeDictionaries;
        foreach (var (theme, brush, key) in new[]
        {
            ("Light", "Primary", "Dark2"), ("Light", "Secondary", "Dark3"), ("Light", "Tertiary", "Dark1"),
            ("Default", "Primary", "Light3"), ("Default", "Secondary", "Light3"), ("Default", "Tertiary", "Light2"),
        })
        {
            ((SolidColorBrush)((ResourceDictionary)themes[theme])[$"AccentTextFillColor{brush}Brush"]).Color = colors[key];
        }
        foreach (var (theme, key) in new[] { ("Light", "Dark1"), ("Default", "Light2") })
        {
            foreach (var brush in new[] { "Default", "Secondary", "Tertiary" })
            {
                ((SolidColorBrush)((ResourceDictionary)themes[theme])[$"AccentFillColor{brush}Brush"]).Color = colors[key];
            }
        }

        // The controls only look up the colors again when their theme changes.
        var requested = ElementTheme(settings);
        var opposite = (requested == Microsoft.UI.Xaml.ElementTheme.Default ? root.ActualTheme : requested) == Microsoft.UI.Xaml.ElementTheme.Dark
            ? Microsoft.UI.Xaml.ElementTheme.Light
            : Microsoft.UI.Xaml.ElementTheme.Dark;
        root.RequestedTheme = opposite;
        root.RequestedTheme = requested;
    }

    /// <summary>Blends with white, or with black for a negative amount.</summary>
    private static Color Blend(Color color, double amount)
    {
        byte Channel(byte value) => (byte)Math.Round(amount >= 0 ? value + (255 - value) * amount : value * (1 + amount));
        return Color.FromArgb(255, Channel(color.R), Channel(color.G), Channel(color.B));
    }
}

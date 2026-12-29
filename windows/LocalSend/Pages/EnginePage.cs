using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>A page that is created again when something changes in the engine.</summary>
public abstract partial class EnginePage : AppPage
{
    protected abstract bool Observes(string kind);

    public override void Opened() => Core.Changed += Changed;

    public override void Closed() => Core.Changed -= Changed;

    private void Changed(string kind)
    {
        if (Observes(kind)) Rebuild();
    }

    /// <summary>Buttons in the center, below each other when there is little space.</summary>
    internal static StackPanel Actions(params UIElement?[] buttons)
    {
        var row = Ui.Row(8, buttons);
        row.HorizontalAlignment = HorizontalAlignment.Center;
        row.Loaded += (_, _) =>
        {
            if (row.Parent is not FrameworkElement parent) return;
            row.Measure(new(double.PositiveInfinity, double.PositiveInfinity));
            var needed = row.DesiredSize.Width;
            void Adjust() => row.Orientation = parent.ActualWidth < needed ? Orientation.Vertical : Orientation.Horizontal;
            parent.SizeChanged += (_, _) => Adjust();
            Adjust();
        };
        return row;
    }
}

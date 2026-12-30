using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.System;

namespace LocalSend;

/// <summary>
/// Shows the settings and their sub pages in the same place. The title leads back, stays above the pages, and these slide beneath it
/// like in the settings of Windows.
/// </summary>
public sealed partial class SettingsTab : AppPage
{
    private static readonly Windows.UI.ViewManagement.UISettings system = new();

    private readonly SettingsHome home = new();
    /// <summary>The open pages, starting with <see cref="home"/>, each with the control that opened it.</summary>
    private readonly List<(AppPage Page, Control? Origin)> pages = [];
    private Grid header = new();
    private Grid host = new();
    private Storyboard? slide;

    public SettingsTab() => pages.Add((home, null));

    public override string Title => T["Settings"];

    /// <summary>The page on top.</summary>
    public AppPage Current => pages[^1].Page;

    public override void Opened() => home.Opened();

    public override void Closed()
    {
        foreach (var (page, _) in pages)
        {
            page.Closed();
        }
    }

    /// <summary>Shows a page that belongs to the current one.</summary>
    public void Open(AppPage page)
    {
        var previous = pages[^1].Page;
        pages.Add((page, XamlRoot == null ? null : FocusManager.GetFocusedElement(XamlRoot) as Control));
        page.Rebuild();
        host.Children.Add(page);
        page.Opened();
        Show(previous, forward: true, animate: true);
        FocusLater(header.Children.OfType<Button>().LastOrDefault());
    }

    /// <summary>Returns to a page above the current one, 0 being the settings themselves.</summary>
    public void Back(int depth, bool animate = true)
    {
        if (depth >= pages.Count - 1)
        {
            return;
        }
        var (previous, _) = pages[^1];
        var origin = pages[depth + 1].Origin;
        foreach (var (page, _) in pages[(depth + 1)..])
        {
            page.Closed();
        }
        pages.RemoveRange(depth + 1, pages.Count - depth - 1);
        Show(previous, forward: false, animate);
        FocusLater(origin);
    }

    public override bool OnKey(VirtualKey key)
    {
        if (key != VirtualKey.Escape || pages.Count == 1)
        {
            return false;
        }
        Back(pages.Count - 2);
        return true;
    }

    protected override UIElement Build()
    {
        EndSlide();
        host.Children.Clear();
        header = new Grid { MaxWidth = Ui.SettingsWidth, Padding = new Thickness(Ui.SettingsPadding, 20, Ui.SettingsPadding, 12) };
        header.SizeChanged += (_, e) =>
        {
            if (IsNarrow(e.NewSize.Width) != IsNarrow(e.PreviousSize.Width) && e.PreviousSize.Width > 0)
            {
                BuildHeader();
            }
        };
        host = new Grid();
        Grid.SetRow(host, 1);
        foreach (var (page, _) in pages)
        {
            page.Rebuild();
            host.Children.Add(page);
        }
        Show(null, forward: true, animate: false);

        var area = new Grid { RowDefinitions = { new RowDefinition { Height = GridLength.Auto }, new RowDefinition() }, Children = { header, host } };
        // Pages that slide stay beside the sidebar.
        var visual = Microsoft.UI.Xaml.Hosting.ElementCompositionPreview.GetElementVisual(area);
        visual.Clip = visual.Compositor.CreateInsetClip();
        return area;
    }

    private static bool IsNarrow(double width) => width < 640;

    private static void FocusLater(Control? control) =>
        // A page that was just shown cannot take the focus before its layout is ready.
        control?.DispatcherQueue.TryEnqueue(() => control.Focus(FocusState.Programmatic));

    private void Show(AppPage? previous, bool forward, bool animate)
    {
        BuildHeader();
        EndSlide();
        if (previous != null && animate && Core.Settings.EnableAnimations && system.AnimationsEnabled)
        {
            Slide(previous, pages[^1].Page, forward ? 200 : -200);
        }
    }

    private void BuildHeader()
    {
        header.Children.Clear();
        header.ColumnDefinitions.Clear();
        void Add(FrameworkElement element, GridLength width)
        {
            Grid.SetColumn(element, header.ColumnDefinitions.Count);
            header.ColumnDefinitions.Add(new ColumnDefinition { Width = width });
            header.Children.Add(element);
        }

        var narrow = header.ActualWidth > 0 && IsNarrow(header.ActualWidth);
        var size = narrow && pages.Count > 1 ? 20 : 28;
        // With little space, only the page above is shown.
        for (var i = narrow ? Math.Max(0, pages.Count - 2) : 0; i < pages.Count - 1; i++)
        {
            var depth = i;
            var button = new Button { Content = pages[i].Page.Title, Style = Ui.Style("Breadcrumb"), FontSize = size };
            Ui.Name(button, pages[i].Page.Title);
            button.Click += (_, _) => Back(depth);
            Add(button, GridLength.Auto);
            var chevron = Ui.Chevron("SecondaryIcon");
            chevron.Margin = new Thickness(14, 4, 12, 0);
            Add(chevron, GridLength.Auto);
        }
        var title = Ui.Line(pages[^1].Page.Title, "TitleTextBlockStyle");
        title.FontSize = size;
        title.VerticalAlignment = VerticalAlignment.Center;
        AutomationProperties.SetHeadingLevel(title, AutomationHeadingLevel.Level1);
        Add(title, new GridLength(1, GridUnitType.Star));
    }

    /// <summary>Ends an animation that is still running and leaves only the current page.</summary>
    private void EndSlide()
    {
        slide?.Stop();
        slide = null;
        foreach (var element in host.Children.ToList())
        {
            var index = pages.FindIndex(p => p.Page == element);
            if (index == -1)
            {
                host.Children.Remove(element);
            }
            else
            {
                element.Visibility = index == pages.Count - 1 ? Visibility.Visible : Visibility.Collapsed;
                // A page that slid away ignores the mouse, and does not always slide back.
                element.IsHitTestVisible = true;
            }
        }
    }

    /// <summary>The same movement as in the settings of Windows: the old page leaves in 150 ms, then the new one arrives in 300 ms.</summary>
    private void Slide(AppPage from, AppPage to, double distance)
    {
        TimeSpan leave = TimeSpan.FromMilliseconds(150), arrive = TimeSpan.FromMilliseconds(450);
        var story = new Storyboard();
        void Animate(DependencyObject target, string property, params ReadOnlySpan<DoubleKeyFrame> frames)
        {
            var animation = new DoubleAnimationUsingKeyFrames();
            foreach (var frame in frames)
            {
                animation.KeyFrames.Add(frame);
            }
            Storyboard.SetTarget(animation, target);
            Storyboard.SetTargetProperty(animation, property);
            story.Children.Add(animation);
        }
        static KeySpline Curve(double x1, double y1, double x2, double y2) => new() { ControlPoint1 = new(x1, y1), ControlPoint2 = new(x2, y2) };

        // A page that was closed is still needed until it has left.
        if (!host.Children.Contains(from))
        {
            host.Children.Add(from);
        }
        from.RenderTransform = new TranslateTransform();
        to.RenderTransform = new TranslateTransform();
        from.Visibility = Visibility.Visible;
        from.IsHitTestVisible = false;
        Animate(from.RenderTransform, "X", new SplineDoubleKeyFrame { KeyTime = leave, Value = -distance, KeySpline = Curve(0.7, 0, 1, 0.5) });
        Animate(from, "Opacity", new DiscreteDoubleKeyFrame { KeyTime = leave, Value = 0 });
        Animate(to.RenderTransform, "X",
            new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = distance },
            new DiscreteDoubleKeyFrame { KeyTime = leave, Value = distance },
            new SplineDoubleKeyFrame { KeyTime = arrive, Value = 0, KeySpline = Curve(0.1, 0.9, 0.2, 1) });
        Animate(to, "Opacity", new DiscreteDoubleKeyFrame { KeyTime = TimeSpan.Zero, Value = 0 }, new DiscreteDoubleKeyFrame { KeyTime = leave, Value = 1 });
        story.Completed += (_, _) =>
        {
            if (slide == story)
            {
                EndSlide();
            }
        };
        slide = story;
        story.Begin();
    }
}

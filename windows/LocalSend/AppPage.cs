using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LocalSend;

/// <summary>A page or tab of the window. The content is created in code, because every text depends on the selected language.</summary>
public abstract partial class AppPage : UserControl
{
    protected static MainWindow Window => App.Window;

    protected static LocalSendApp Core => App.Core;

    protected static Strings T => Core.T;

    public abstract string Title { get; }

    /// <summary>Creates the content again, for example in another language.</summary>
    public void Rebuild()
    {
        // Keeps the position, for example when a device appears.
        var offset = Ui.ScrollViewerOf(Content)?.VerticalOffset ?? 0;
        Content = Build();
        if (offset > 0)
        {
            ((FrameworkElement)Content).Loaded += (_, _) => Ui.ScrollViewerOf(Content)?.ChangeView(null, offset, null, disableAnimation: true);
        }
    }

    public virtual void Opened() { }

    /// <summary>The page was removed. It is never opened again.</summary>
    public virtual void Closed() { }

    /// <summary>A key that no control has handled. Returns whether the page has.</summary>
    public virtual bool OnKey(VirtualKey key) => false;

    protected abstract UIElement Build();
}

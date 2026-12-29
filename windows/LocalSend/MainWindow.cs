using System.Runtime.InteropServices;
using Microsoft.UI;
using Microsoft.UI.Input;
using Microsoft.UI.Windowing;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Animation;
using Windows.ApplicationModel.DataTransfer;
using Windows.Graphics;
using Windows.System;

namespace LocalSend;

public enum HomeTab { Send, Receive, Link, History, Statistics, Settings }

/// <summary>
/// The only window. Its sidebar has the same entries as the one in macos/Sources/MainView.swift: the tabs, and below them every transfer.
/// </summary>
public sealed partial class MainWindow : Window
{
    private const int MinWidth = 400, MinHeight = 500;

    private readonly nint handle;
    private readonly Grid root = new();
    private readonly TitleBar titleBar = new() { Title = "LocalSend" };
    private readonly NavigationView navigation = new()
    {
        IsBackButtonVisible = NavigationViewBackButtonVisible.Collapsed,
        IsSettingsVisible = false,
        IsPaneToggleButtonVisible = false,
        OpenPaneLength = 230,
    };
    private readonly InfoBar notification = new()
    {
        HorizontalAlignment = HorizontalAlignment.Center,
        VerticalAlignment = VerticalAlignment.Bottom,
        Margin = new Thickness(24),
        MaxWidth = 600,
    };
    private readonly DispatcherTimer notificationTimer = new() { Interval = TimeSpan.FromSeconds(4) };
    private readonly NavigationViewItem updateItem = new() { SelectsOnInvoked = false, Icon = Ui.Icon(Glyph.Update), InfoBadge = new InfoBadge() };
    private readonly InfoBadge updateBadge = new();
    private readonly Border dropOverlay = new() { Style = Ui.Style("Overlay"), Visibility = Visibility.Collapsed };

    private readonly AppPage[] tabs = new AppPage[Enum.GetValues<HomeTab>().Length];
    private readonly NavigationViewItem[] items = new NavigationViewItem[Enum.GetValues<HomeTab>().Length];
    private readonly InfoBar problem = new() { Severity = InfoBarSeverity.Warning, IsClosable = false, Margin = new Thickness(16, 0, 16, 8) };
    private readonly Border transferBar = new() { Style = Ui.Style("Card"), Margin = new Thickness(16, 8, 16, 16), Padding = new Thickness(16, 10, 8, 10), MaxWidth = 720 };
    private readonly TrayIcon tray;

    public MainWindow(Settings settings)
    {
        // The pages already need it while they are created.
        App.Window = this;
        Core = new LocalSendApp(settings, Native.Send);
        handle = WinRT.Interop.WindowNative.GetWindowHandle(this);
        Taskbar = new Taskbar(handle);
        Dialogs = new DialogHost(root);
        Updater = new Updater(this);
        Updater.Changed += UpdateNavigation;
        var icon = Path.Combine(AppContext.BaseDirectory, "Assets", "logo.ico");
        tray = new TrayIcon(handle, icon);
        tray.Clicked += ShowToFront;
        tray.Menu = TrayMenu;
        Title = "LocalSend";
        AppWindow.SetIcon(icon);
        BuildLayout();
        Content = root;
        ExtendsContentIntoTitleBar = true;
        SetTitleBar(titleBar);
        ApplyTheme();
        RestorePlacement();

        AppWindow.Closing += (_, e) =>
        {
            e.Cancel = true;
            Close(minimize: Core.Settings.MinimizeToTray);
        };
        settings.Changed += OnSettingChanged;
        notificationTimer.Tick += (_, _) => notification.IsOpen = false;
    }

    public LocalSendApp Core { get; }

    internal Taskbar Taskbar { get; }

    internal DialogHost Dialogs { get; }

    internal Updater Updater { get; }

    public bool IsShown => AppWindow.IsVisible && !IsMinimized;

    /// <summary>The selected tab, or null for a transfer.</summary>
    private HomeTab? Tab => Array.IndexOf(items, navigation.SelectedItem) is >= 0 and var index ? (HomeTab)index : null;

    private bool IsMinimized => AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized };

    private double Scale => GetDpiForWindow(handle) / 96.0;

    /// <summary>Starts everything after the window was created.</summary>
    public async Task Start(IReadOnlyList<string> args)
    {
        SelectTab(HomeTab.Send);
        if (!args.Contains(Program.HiddenFlag))
        {
            ShowToFront();
        }

        InitializeBridge();
        await HandleArguments(args);
        ShowNews();
        Rollback.Succeeded();
        Updater.Start().Forget();
    }

    /// <summary>Shows a short message.</summary>
    public void Notify(string message)
    {
        notification.IsOpen = false;
        notification.Message = message;
        notification.IsOpen = true;
        notificationTimer.Stop();
        notificationTimer.Start();
    }

    public void SelectTab(HomeTab tab) => navigation.SelectedItem = items[(int)tab];

    /// <summary>Shows a page of the settings.</summary>
    public void OpenSettings(AppPage page)
    {
        SelectTab(HomeTab.Settings);
        ((SettingsTab)tabs[(int)HomeTab.Settings]).Open(page);
    }

    /// <summary>Shows a page of the settings, from anywhere.</summary>
    public void ShowSettings(AppPage page)
    {
        SelectTab(HomeTab.Settings);
        ((SettingsTab)tabs[(int)HomeTab.Settings]).Back(0, animate: false);
        OpenSettings(page);
    }

    /// <summary>Shows the settings for updates.</summary>
    public void ShowUpdates()
    {
        if (tabs[(int)HomeTab.Settings] is not SettingsTab { Current: UpdatesPage }) ShowSettings(new UpdatesPage());
        else SelectTab(HomeTab.Settings);
    }

    public void ShowToFront()
    {
        AppWindow.Show();
        if (AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Minimized } presenter)
        {
            presenter.Restore();
        }
        Activate();
        SetForegroundWindow(handle);
    }

    /// <summary>Lets the user select a folder.</summary>
    public Task<string?> PickFolder() => Pickers.PickFolder(AppWindow.Id);

    public Task<IReadOnlyList<string>> PickFiles() => Pickers.PickFiles(AppWindow.Id);

    private void BuildLayout()
    {
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        root.RowDefinitions.Add(new RowDefinition());
        root.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
        foreach (var element in new FrameworkElement[] { navigation, dropOverlay, notification })
        {
            Grid.SetRow(element, 2);
            root.Children.Add(element);
        }
        Grid.SetRow(problem, 1);
        Grid.SetRow(transferBar, 3);
        root.Children.Add(problem);
        root.Children.Add(transferBar);
        transferBar.Visibility = Visibility.Collapsed;
        transferBar.Tapped += (_, _) => { if (Newest is { } transfer) SelectTransfer(transfer.Id); };
        root.Children.Add(titleBar);
        titleBar.IconSource = new ImageIconSource { ImageSource = new Microsoft.UI.Xaml.Media.Imaging.BitmapImage(Ui.AssetUri("logo.ico")) };
        navigation.SelectionChanged += (_, _) => ShowTab();
        navigation.ItemInvoked += (_, e) =>
        {
            if (e.InvokedItemContainer == updateItem)
            {
                Updater.Install().Forget();
            }
            else if (navigation.Content is SettingsTab settings && e.InvokedItemContainer == items[(int)HomeTab.Settings])
            {
                settings.Back(0);
            }
        };

        root.SizeChanged += (_, e) =>
        {
            // With little space, the tabs are above the content.
            navigation.PaneDisplayMode = e.NewSize.Width switch
            {
                >= 800 => NavigationViewPaneDisplayMode.Left,
                >= 700 => NavigationViewPaneDisplayMode.LeftCompact,
                _ => NavigationViewPaneDisplayMode.Top,
            };
            // It only fits in the wide sidebar.
            identity.Visibility = e.NewSize.Width >= 800 ? Visibility.Visible : Visibility.Collapsed;
        };
        identity.Click += (_, _) => ShowSettings(new NamePage());
        navigation.PaneFooter = identity;
        Core.Selection.Changed += UpdateSelection;

        root.AllowDrop = true;
        root.DragEnter += OnDragOver;
        root.DragOver += OnDragOver;
        root.DragLeave += (_, _) => dropOverlay.Visibility = Visibility.Collapsed;
        root.Drop += OnDrop;
        root.KeyDown += OnKeyDown;
        ApplyLocale();
    }

    private void ApplyLocale()
    {
        var t = Core.T;
        root.FlowDirection = t.RightToLeft ? FlowDirection.RightToLeft : FlowDirection.LeftToRight;
        var selected = Tab ?? HomeTab.Send;
        foreach (var page in transferPages.Values) page.Closed();
        transferPages.Clear();
        transferItems.Clear();
        for (var index = HomeTab.Send; index < HomeTab.Settings; index++)
        {
            tabs[(int)index]?.Closed();
            tabs[(int)index] = null!;
        }
        // Keeps the page on which the language was changed.
        tabs[(int)HomeTab.Settings]?.Rebuild();
        items[(int)HomeTab.Settings]?.InfoBadge = null;
        navigation.MenuItems.Clear();
        navigation.FooterMenuItems.Clear();
        foreach (var (index, (title, glyph)) in new[]
        {
            (t["Send"], Glyph.Send), (t["Receive"], Glyph.Receive), (t["Browser Link"], Glyph.Link), (t["History"], Glyph.History),
            (t["Statistics"], Glyph.Chart), (t["Settings"], Glyph.Settings),
        }.Index())
        {
            items[index] = new NavigationViewItem { Content = title, Icon = Ui.Icon(glyph) };
            if (index < (int)HomeTab.Settings) navigation.MenuItems.Add(items[index]);
        }
        navigation.FooterMenuItems.Add(updateItem);
        navigation.FooterMenuItems.Add(items[(int)HomeTab.Settings]);
        items[(int)HomeTab.Settings].InfoBadge = updateBadge;
        updateItem.Content = t["Update ready"];
        ToolTipService.SetToolTip(updateItem, t["Restart now"]);
        UpdateNavigation();
        dropOverlay.Child = Ui.Column(24, Ui.Icon(Glyph.Receive, 96), Ui.Text(t["Drop files here"], "SubtitleTextBlockStyle", center: true));
        ((FrameworkElement)dropOverlay.Child).VerticalAlignment = VerticalAlignment.Center;
        UpdateTransfers();
        UpdateSelection();
        UpdateIdentity();
        SelectTab(selected);
    }

    private void ApplyTheme()
    {
        var black = Core.Settings.Color == ColorMode.Oled;
        foreach (var key in new[] { "NavigationViewContentBackground", "NavigationViewContentGridBorderBrush" })
        {
            if (black)
            {
                navigation.Resources[key] = new SolidColorBrush(Colors.Black);
            }
            else
            {
                navigation.Resources.Remove(key);
            }
        }
        Theme.Apply(Core.Settings, root);
        SystemBackdrop = black ? null : new MicaBackdrop();
        root.Background = new SolidColorBrush(black ? Colors.Black : Colors.Transparent);
        // Transparent makes the whole area accept dropped files.
        AppWindow.TitleBar.PreferredTheme = root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;
        root.ActualThemeChanged -= OnActualThemeChanged;
        root.ActualThemeChanged += OnActualThemeChanged;
    }

    private void OnActualThemeChanged(FrameworkElement sender, object args) =>
        AppWindow.TitleBar.PreferredTheme = root.ActualTheme == ElementTheme.Dark ? TitleBarTheme.Dark : TitleBarTheme.Light;

    private void OnSettingChanged(string property)
    {
        switch (property)
        {
            case nameof(Settings.Locale):
                ApplyLocale();
                // The name of the network is a text, too.
                ReportNetwork().Forget();
                break;
            case nameof(Settings.Theme) or nameof(Settings.Color) or nameof(Settings.CustomColor):
                ApplyTheme();
                break;
            case nameof(Settings.AlwaysOnTop):
                ((OverlappedPresenter)AppWindow.Presenter).IsAlwaysOnTop = Core.Settings.AlwaysOnTop;
                break;
        }
    }

    /// <summary>A dot at the settings announces an update. Once it is downloaded, it has its own item.</summary>
    private void UpdateNavigation()
    {
        updateItem.Visibility = Updater.Ready == null ? Visibility.Collapsed : Visibility.Visible;
        updateBadge.Visibility = Updater is { IsAvailable: true, Ready: null } ? Visibility.Visible : Visibility.Collapsed;
    }

    private void ShowTab()
    {
        if (navigation.SelectedItem == null)
        {
            return;
        }
        if (Tab is not { } tab)
        {
            ShowTransfer((string)((NavigationViewItem)navigation.SelectedItem).Tag);
            return;
        }
        var index = (int)tab;
        if (tabs[index] == null)
        {
            tabs[index] = (HomeTab)index switch
            {
                HomeTab.Send => new SendTab(),
                HomeTab.Receive => new ReceiveTab(),
                HomeTab.Link => new LinkTab(),
                HomeTab.History => new HistoryTab(),
                HomeTab.Statistics => new StatisticsTab(),
                _ => new SettingsTab(),
            };
            tabs[index].Rebuild();
            tabs[index].Opened();
        }
        if (ReferenceEquals(navigation.Content, tabs[index]))
        {
            return;
        }
        (tabs[index] as SettingsTab)?.Back(0, animate: false);
        Animate(tabs[index]);
        navigation.Content = tabs[index];
        UpdateStatus();
    }

    private void Animate(UIElement element) => element.Transitions = Core.Settings.EnableAnimations
        ? [new EntranceThemeTransition { FromHorizontalOffset = 0, FromVerticalOffset = 24 }]
        : [];

    private void OnKeyDown(object sender, KeyRoutedEventArgs e)
    {
        // Text fields and buttons have already handled their own keys.
        if (e.Handled || Dialogs.IsOpen)
        {
            return;
        }
        bool IsDown(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(Windows.UI.Core.CoreVirtualKeyStates.Down);
        if (RunShortcut(e.Key))
        {
            e.Handled = true;
        }
        else if (!IsDown(VirtualKey.Control) && !IsDown(VirtualKey.Shift) && !IsDown(VirtualKey.Menu))
        {
            if ((navigation.Content as AppPage)?.OnKey(e.Key) == true)
            {
                e.Handled = true;
            }
        }
    }

    public async Task Paste()
    {
        try
        {
            var read = await Pickers.Read(Clipboard.GetContent());
            if (read.Length == 0)
            {
                Notify(Core.T["Nothing selected"]);
                return;
            }
            await Core.Selection.Add(read);
            SelectTab(HomeTab.Send);
        }
        catch (COMException e)
        {
            // Another app keeps the clipboard open.
            Notify(e.Message);
        }
    }

    private void OnDragOver(object sender, DragEventArgs e)
    {
        if (Dialogs.IsOpen || !Pickers.CanRead(e.DataView))
        {
            return;
        }
        e.AcceptedOperation = DataPackageOperation.Copy;
        e.DragUIOverride.Caption = Core.T["Release to add"];
        // There, the files can also be dropped on a device.
        dropOverlay.Visibility = Tab == HomeTab.Send ? Visibility.Collapsed : Visibility.Visible;
    }

    private async void OnDrop(object sender, DragEventArgs e)
    {
        dropOverlay.Visibility = Visibility.Collapsed;
        var deferral = e.GetDeferral();
        try
        {
            await Core.Selection.Add(await Pickers.Read(e.DataView));
            SelectTab(HomeTab.Send);
        }
        catch (COMException exception)
        {
            Notify(exception.Message);
        }
        finally
        {
            deferral.Complete();
        }
    }

    /// <summary>Shows what has changed since the version that was used before.</summary>
    private void ShowNews()
    {
        var settings = Core.Settings;
        var version = AppInfo.Version;
        var previous = settings.WhatsNew;
        if (!settings.IsFirstStart && previous != null && Changelog.IsNewer(version, previous))
            ShowSettings(new ChangelogPage());
        settings.WhatsNew = version;
    }

    private void RestorePlacement()
    {
        var settings = Core.Settings;
        var presenter = (OverlappedPresenter)AppWindow.Presenter;
        presenter.IsAlwaysOnTop = settings.AlwaysOnTop;

        if (settings is { SaveWindowPlacement: true, WindowPlacement: { } saved } && saved.Width >= MinWidth && saved.Height >= MinHeight)
        {
            // Moving first lets the size use the scale of the display that contains the window.
            AppWindow.Move(new PointInt32((int)(saved.X * Scale), (int)(saved.Y * Scale)));
            var bounds = new RectInt32((int)(saved.X * Scale), (int)(saved.Y * Scale), (int)(saved.Width * Scale), (int)(saved.Height * Scale));
            if (IsOnScreen(bounds))
            {
                AppWindow.MoveAndResize(bounds);
                SetMinimumSize(presenter);
                return;
            }
        }

        var area = DisplayArea.Primary.WorkArea;
        AppWindow.Move(new PointInt32(area.X, area.Y));
        var (width, height) = area.Width / Scale < 1200 ? (MinWidth, MinHeight) : (900, 600);
        var size = new SizeInt32((int)(width * Scale), (int)(height * Scale));
        AppWindow.MoveAndResize(new RectInt32(area.X + (area.Width - size.Width) / 2, area.Y + (area.Height - size.Height) / 2, size.Width, size.Height));
        SetMinimumSize(presenter);
    }

    private void SetMinimumSize(OverlappedPresenter presenter)
    {
        presenter.PreferredMinimumWidth = (int)(MinWidth * Scale);
        presenter.PreferredMinimumHeight = (int)(MinHeight * Scale);
    }

    /// <summary>Whether the title bar can be reached with the mouse.</summary>
    private static bool IsOnScreen(RectInt32 window)
    {
        // The collection cannot be enumerated directly.
        var areas = DisplayArea.FindAll();
        for (var i = 0; i < areas.Count; i++)
        {
            var area = areas[i].WorkArea;
            if (window.X < area.X + area.Width - 50 && window.X + window.Width > area.X + 50 && window.Y >= area.Y - 10 && window.Y < area.Y + area.Height - 30)
            {
                return true;
            }
        }
        return false;
    }

    private void SavePlacement()
    {
        // A minimized or maximized window has no useful size.
        if (Core.Settings.SaveWindowPlacement && AppWindow.Presenter is OverlappedPresenter { State: OverlappedPresenterState.Restored })
        {
            var (position, size) = (AppWindow.Position, AppWindow.Size);
            Core.Settings.WindowPlacement = new(position.X / Scale, position.Y / Scale, size.Width / Scale, size.Height / Scale);
        }
    }

    private void Close(bool minimize)
    {
        if (minimize)
        {
            SavePlacement();
            AppWindow.Hide();
        }
        else
        {
            Exit().Forget();
        }
    }

    public async Task Exit()
    {
        if (Core.Busy)
        {
            ShowToFront();
            if (!await global::LocalSend.Dialogs.Confirm(Core.T["Quit while files are being transferred?"], Core.T["The transfers will be cancelled."], Core.T["Quit"], Core.T["Keep Transferring"])) return;
            // Tells the other devices before the connections break.
            foreach (var transfer in Core.Active.ToList()) Native.Send(new { command = "cancel", id = transfer.Id });
            AppWindow.Hide();
            await Task.Delay(500);
        }
        SavePlacement();
        AppWindow.Hide();
        tray.Dispose();
        ShutdownBridge();
        Application.Current.Exit();
    }

    [LibraryImport("user32")]
    private static partial uint GetDpiForWindow(nint window);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}

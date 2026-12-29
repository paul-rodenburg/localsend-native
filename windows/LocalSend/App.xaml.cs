using Microsoft.UI.Xaml;

namespace LocalSend;

public partial class App : Application
{
    public App()
    {
        InitializeComponent();
        UnhandledException += (_, e) =>
        {
            // A failed action must not end a running transfer.
            Log.Error("Unhandled exception", e.Exception);
            e.Handled = Window?.AppWindow.IsVisible == true;
        };
    }

    public static MainWindow Window { get; internal set; } = null!;

    public static LocalSendApp Core => Window.Core;

    protected override void OnLaunched(LaunchActivatedEventArgs args)
    {
        new MainWindow(Program.Settings);
        Window.Start(Program.Arguments).Forget();
    }
}

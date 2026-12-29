using System.Runtime.InteropServices;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Velopack;

namespace LocalSend;

internal static partial class Program
{
    public const string HiddenFlag = "--hidden";

    public static string Executable { get; } = Environment.ProcessPath!;

    public static string[] Arguments { get; private set; } = [];

    public static Settings Settings { get; private set; } = null!;

    [STAThread]
    private static void Main(string[] args)
    {
        AttachConsole(uint.MaxValue);
        Log.Verbose = args.Contains("-v") || args.Contains("--verbose");
        // The setup and the updater start the app to announce what they do. This ends the process after that.
        if (args.FirstOrDefault()?.StartsWith("--velo") == true)
        {
            Updates().Run();
            return;
        }
        WinRT.ComWrappersSupport.InitializeComWrappers();
        // The language that Windows itself uses comes first, then the others that the user prefers.
        LocalSendApp.SystemLanguages = [System.Globalization.CultureInfo.CurrentUICulture.Name, .. Windows.System.UserProfile.GlobalizationPreferences.Languages];
        Arguments = [.. args, .. ShareTarget.Arguments()];

        // The running instance may only come to the front if this one allows it.
        AllowSetForegroundWindow(uint.MaxValue);
        using var instance = new SingleInstance();
        if (instance.Forward(Arguments))
        {
            return;
        }

        Settings = LoadSettings();
        // Installs an update that was already downloaded, which restarts the app.
        Updates().SetAutoApplyOnStartup(Settings.AutomaticUpdates).SetArgs(args).Run();
        Rollback.CheckLaunch(Settings);

        Application.Start(_ =>
        {
            SynchronizationContext.SetSynchronizationContext(new DispatcherQueueSynchronizationContext(DispatcherQueue.GetForCurrentThread()));
            new App();
        });
    }

    private static VelopackApp Updates() => VelopackApp.Build()
        .OnFirstRun(_ => ShellIntegration.TakeOver())
        .OnBeforeUninstallFastCallback(_ => ShellIntegration.Remove());

    private static Settings LoadSettings()
    {
        var settings = Settings.Load(Path.GetDirectoryName(Executable)!, Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData));
        if (settings.IsFirstStart && !new Windows.UI.ViewManagement.UISettings().AnimationsEnabled)
        {
            settings.EnableAnimations = false;
        }
        if (!settings.IsPortable && settings.IsFirstStart)
        {
            ShellIntegration.SendToEnabled = true;
        }
        return settings;
    }

    [LibraryImport("kernel32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AttachConsole(uint processId);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AllowSetForegroundWindow(uint processId);
}

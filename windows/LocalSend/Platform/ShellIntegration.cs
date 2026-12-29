using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace LocalSend;

internal static partial class ShellIntegration
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ValueName = "LocalSend";

    private static readonly string sendToShortcut = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.SendTo), "LocalSend.lnk");

    /// <summary>The entry in the "Send to" menu of the file explorer.</summary>
    public static bool SendToEnabled
    {
        get => File.Exists(sendToShortcut);
        set
        {
            try
            {
                if (!value)
                {
                    File.Delete(sendToShortcut);
                    return;
                }
                var shortcut = OpenShortcut();
                shortcut.TargetPath = Program.Executable;
                shortcut.Save();
            }
            catch (Exception e)
            {
                Log.Warning("Could not change the entry in the context menu", e);
            }
        }
    }

    /// <summary>The existing shortcut, or a new one that is not saved yet.</summary>
    private static dynamic OpenShortcut()
    {
        dynamic shell = Activator.CreateInstance(Type.GetTypeFromProgID("WScript.Shell")!)!;
        return shell.CreateShortcut(sendToShortcut);
    }

    public static bool AutostartEnabled => AutostartCommand != null;

    public static bool AutostartHidden => AutostartCommand?.Contains(Program.HiddenFlag) == true;

    private static string? AutostartCommand
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
    }

    public static void EnableAutostart(bool hidden)
    {
        using var key = Registry.CurrentUser.CreateSubKey(RunKey);
        key.SetValue(ValueName, $"\"{Program.Executable}\"{(hidden ? " " + Program.HiddenFlag : "")}");
    }

    public static void DisableAutostart()
    {
        using var key = Registry.CurrentUser.OpenSubKey(RunKey, writable: true);
        key?.DeleteValue(ValueName, throwOnMissingValue: false);
    }

    /// <summary>Lets the entries of an installation that this one replaces start this app.</summary>
    public static void TakeOver()
    {
        if (SendToEnabled)
        {
            SendToEnabled = true;
        }
        if (AutostartEnabled)
        {
            EnableAutostart(AutostartHidden);
        }
    }

    private const string ProtocolKey = @"Software\Classes\localsend-native";
    private static string ProtocolCommand => $"\"{Program.Executable}\" \"%1\"";

    public static void RegisterProtocol()
    {
        using var key = Registry.CurrentUser.CreateSubKey(ProtocolKey);
        key.SetValue("", "URL:LocalSend Native");
        key.SetValue("URL Protocol", "");
        using var command = key.CreateSubKey(@"shell\open\command");
        command.SetValue("", ProtocolCommand);
    }

    public static void Remove()
    {
        using (var command = Registry.CurrentUser.OpenSubKey(ProtocolKey + @"\shell\open\command"))
            if (command?.GetValue("") as string == ProtocolCommand)
                Registry.CurrentUser.DeleteSubKeyTree(ProtocolKey, false);
        if (AutostartCommand?.Contains($"\"{Program.Executable}\"", StringComparison.OrdinalIgnoreCase) == true)
        {
            DisableAutostart();
        }
        try
        {
            if (SendToEnabled && string.Equals(OpenShortcut().TargetPath, Program.Executable, StringComparison.OrdinalIgnoreCase))
            {
                SendToEnabled = false;
            }
        }
        catch (Exception e)
        {
            Log.Warning("Could not read the entry in the context menu", e);
        }
    }

    /// <summary>Opens a file, folder or link with its default app. Returns whether that was possible.</summary>
    public static bool Open(string target)
    {
        try
        {
            Process.Start(new ProcessStartInfo(target) { UseShellExecute = true })?.Dispose();
            return true;
        }
        catch (Exception e)
        {
            Log.Warning($"Could not open {target}", e);
            return false;
        }
    }

    public static void ShowInFolder(string path)
    {
        if (!File.Exists(path))
        {
            Open(Path.GetDirectoryName(path)!);
            return;
        }
        Process.Start("explorer.exe", $"/select,\"{path.Replace('/', '\\')}\"")?.Dispose();
    }

    /// <summary>Prevents the computer from going to sleep.</summary>
    public static void KeepAwake(bool enabled)
    {
        const uint Continuous = 0x80000000, SystemRequired = 1, DisplayRequired = 2;
        SetThreadExecutionState(enabled ? Continuous | SystemRequired | DisplayRequired : Continuous);
    }

    [LibraryImport("kernel32")]
    private static partial uint SetThreadExecutionState(uint flags);
}

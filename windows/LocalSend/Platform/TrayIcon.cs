using System.Runtime.InteropServices;

namespace LocalSend;

/// <summary>An entry of the menu of the tray icon. Without anything else, it is a line between others.</summary>
internal sealed record TrayEntry(string Label = "", Action? Run = null, IReadOnlyList<TrayEntry>? Items = null, bool Checked = false);

/// <summary>The icon in the notification area. Its messages are received by the window it belongs to.</summary>
internal sealed partial class TrayIcon : IDisposable
{
    private const uint CallbackMessage = 0x8000 + 1; // WM_APP
    private const uint LeftButtonUp = 0x0202, RightButtonUp = 0x0205;

    private readonly nint window;
    private readonly nint icon;
    private readonly uint taskbarCreated = RegisterWindowMessage("TaskbarCreated");

    // Referenced here because the window only keeps the pointer.
    private readonly SubclassProcedure procedure;

    public TrayIcon(nint window, string iconPath)
    {
        this.window = window;
        procedure = OnMessage;
        icon = LoadImage(0, iconPath, 1, GetSystemMetrics(49), GetSystemMetrics(50), 0x10);
        SetWindowSubclass(window, procedure, 1, 0);
        Add();
    }

    public event Action? Clicked;

    public Func<IReadOnlyList<TrayEntry>> Menu { get; set; } = () => [];

    public void Dispose()
    {
        var data = CreateData();
        Shell_NotifyIcon(2, ref data);
        RemoveWindowSubclass(window, procedure, 1);
        DestroyIcon(icon);
    }

    private void Add()
    {
        var data = CreateData();
        if (!Shell_NotifyIcon(0, ref data))
        {
            Log.Warning("Could not create the tray icon");
        }
    }

    private NotifyIconData CreateData() => new()
    {
        Size = Marshal.SizeOf<NotifyIconData>(),
        Window = window,
        Id = 1,
        Flags = 1 | 2 | 4, // message, icon, tooltip
        CallbackMessage = CallbackMessage,
        Icon = icon,
        Tip = "LocalSend",
        Info = "",
        InfoTitle = "",
    };

    private nint OnMessage(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == CallbackMessage)
        {
            switch ((uint)lParam & 0xffff)
            {
                case LeftButtonUp:
                    Clicked?.Invoke();
                    break;
                case RightButtonUp:
                    ShowMenu();
                    break;
            }
            return 0;
        }
        if (message == taskbarCreated)
        {
            // The explorer was restarted.
            Add();
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }

    private void ShowMenu()
    {
        var actions = new List<Action?>();
        nint Create(IReadOnlyList<TrayEntry> entries)
        {
            var menu = CreatePopupMenu();
            foreach (var entry in entries)
            {
                // Names of devices can contain the character that underlines the next one.
                var label = entry.Label.Replace("&", "&&");
                if (entry.Items != null)
                {
                    AppendMenu(menu, 0x10, (nuint)Create(entry.Items), label); // popup
                    continue;
                }
                actions.Add(entry.Run);
                var flags = entry.Label == "" ? 0x800u : (entry.Checked ? 8u : 0) | (entry.Run == null ? 1u : 0); // separator, checked, grayed
                AppendMenu(menu, flags, (nuint)actions.Count, label);
            }
            return menu;
        }
        var menu = Create(Menu());
        GetCursorPos(out var position);
        // Otherwise the menu stays open when the user clicks somewhere else.
        SetForegroundWindow(window);
        var selected = TrackPopupMenuEx(menu, 0x0100 | 0x0002, position.X, position.Y, window, 0); // return the command, right button
        DestroyMenu(menu);
        if (selected > 0)
        {
            actions[selected - 1]?.Invoke();
        }
    }

    private delegate nint SubclassProcedure(nint window, uint message, nint wParam, nint lParam, nuint id, nuint data);

    private struct Point
    {
        public int X, Y;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int Size;
        public nint Window;
        public uint Id;
        public uint Flags;
        public uint CallbackMessage;
        public nint Icon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string Tip;
        public uint State;
        public uint StateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string Info;
        public uint Version;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string InfoTitle;
        public uint InfoFlags;
        public Guid Guid;
        public nint BalloonIcon;
    }

    [DllImport("shell32", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool Shell_NotifyIcon(uint message, ref NotifyIconData data);

    [DllImport("comctl32")]
    private static extern bool SetWindowSubclass(nint window, SubclassProcedure procedure, nuint id, nuint data);

    [DllImport("comctl32")]
    private static extern bool RemoveWindowSubclass(nint window, SubclassProcedure procedure, nuint id);

    [LibraryImport("comctl32")]
    private static partial nint DefSubclassProc(nint window, uint message, nint wParam, nint lParam);

    [LibraryImport("user32", EntryPoint = "RegisterWindowMessageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial uint RegisterWindowMessage(string name);

    [LibraryImport("user32", EntryPoint = "LoadImageW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint LoadImage(nint instance, string name, uint type, int width, int height, uint flags);

    [LibraryImport("user32")]
    private static partial int GetSystemMetrics(int index);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyIcon(nint icon);

    [LibraryImport("user32")]
    private static partial nint CreatePopupMenu();

    [LibraryImport("user32", EntryPoint = "AppendMenuW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AppendMenu(nint menu, uint flags, nuint id, string text);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool DestroyMenu(nint menu);

    [LibraryImport("user32")]
    private static partial int TrackPopupMenuEx(nint menu, uint flags, int x, int y, nint window, nint parameters);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetCursorPos(out Point position);

    [LibraryImport("user32")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool SetForegroundWindow(nint window);
}

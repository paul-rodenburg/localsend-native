namespace LocalSend;

/// <summary>A command with a keyboard shortcut. The IDs are the same as in macos/Sources/Shortcuts.swift.</summary>
public sealed record AppAction(string Id, string Group, string Title, string Standard);

/// <summary>Written the way Windows shows it, such as Ctrl+Shift+P.</summary>
public static class Shortcuts
{
    public static readonly IReadOnlyList<AppAction> Actions =
    [
        new("addFiles", "Files", "Add Files…", "Ctrl+O"),
        new("paste", "Files", "Add Clipboard Contents", "Ctrl+V"),
        new("newMessage", "Files", "New Message…", "Ctrl+N"),
        new("sendToTargets", "Files", "Send to Chosen Devices", "Ctrl+Enter"),
        new("showSend", "Pages", "Send", "Ctrl+1"),
        new("showReceive", "Pages", "Receive", "Ctrl+2"),
        new("showLink", "Pages", "Browser Link", "Ctrl+3"),
        new("showHistory", "Pages", "History", "Ctrl+4"),
        new("showStatistics", "Pages", "Statistics", "Ctrl+5"),
        new("search", "Devices", "Search for Devices", "Ctrl+R"),
        new("connect", "Devices", "Connect to Address…", "Ctrl+K"),
        new("pair", "Devices", "Pair a Device…", "Ctrl+Shift+P"),
        new("hide", "Devices", "Hide from All Devices", ""),
    ];

    private static readonly string[] reserved = ["Ctrl+C", "Ctrl+X", "Ctrl+A", "Ctrl+Z", "Ctrl+Y", "Alt+F4"];

    /// <summary>A default gives way when the user has assigned the same shortcut to another action.</summary>
    public static string Key(AppAction action, IReadOnlyDictionary<string, string> changes) =>
        changes.TryGetValue(action.Id, out var key) ? key : changes.Values.Contains(action.Standard) ? "" : action.Standard;

    public static AppAction? Owner(string shortcut, IReadOnlyDictionary<string, string> changes) =>
        shortcut == "" ? null : Actions.FirstOrDefault(a => Key(a, changes) == shortcut);

    /// <summary>Any other action that uses the shortcut loses it. Only differences from the defaults are returned.</summary>
    public static Dictionary<string, string> Set(AppAction action, string shortcut, IReadOnlyDictionary<string, string> changes) =>
        Actions.Select(a =>
        {
            var current = a == action ? shortcut : Key(a, changes);
            return (Action: a, Key: a != action && current == shortcut ? "" : current);
        }).Where(a => a.Key != a.Action.Standard).ToDictionary(a => a.Action.Id, a => a.Key);

    /// <summary>The shortcut for a key with its number in Windows, or null if it cannot be used for one.</summary>
    public static string? Text(int key, bool control, bool shift, bool alt)
    {
        var name = key switch
        {
            >= 'A' and <= 'Z' or >= '0' and <= '9' => ((char)key).ToString(),
            >= 0x70 and <= 0x7B => $"F{key - 0x6F}",
            0x0D => "Enter", 0x2E => "Delete", 0x08 => "Backspace",
            0x25 => "Left", 0x26 => "Up", 0x27 => "Right", 0x28 => "Down",
            _ => null,
        };
        return name == null ? null : (control ? "Ctrl+" : "") + (alt ? "Alt+" : "") + (shift ? "Shift+" : "") + name;
    }

    /// <summary>The reason why the shortcut cannot be used.</summary>
    public static string? Problem(string shortcut, Strings t)
    {
        if (reserved.Contains(shortcut)) return t.Format("{0} is reserved. Choose another shortcut.", shortcut);
        var name = shortcut.Split('+')[^1];
        return name is ['F', _, ..] || shortcut.Contains("Ctrl+") || shortcut.Contains("Alt+") ? null
            : t["Include Ctrl or Alt in the shortcut, or use a function key."];
    }
}

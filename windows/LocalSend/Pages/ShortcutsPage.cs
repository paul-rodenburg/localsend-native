using Microsoft.UI.Input;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;
using Windows.UI.Core;

namespace LocalSend;

public sealed partial class ShortcutsPage : SettingsPage
{
    public override string Title => T["Shortcuts"];

    /// <summary>The shortcut of a key that was pressed, with the modifiers that are held down.</summary>
    internal static string? Pressed(VirtualKey key)
    {
        static bool Down(VirtualKey key) => InputKeyboardSource.GetKeyStateForCurrentThread(key).HasFlag(CoreVirtualKeyStates.Down);
        return Shortcuts.Text((int)key, Down(VirtualKey.Control), Down(VirtualKey.Shift), Down(VirtualKey.Menu));
    }

    protected override UIElement BuildContent()
    {
        var defaults = Ui.Button(T["Restore Defaults"], Glyph.Undo, () => Settings.Shortcuts = []);
        defaults.HorizontalAlignment = HorizontalAlignment.Right;
        defaults.Margin = new Thickness(0, 16, 0, 0);
        OnUpdate(() => defaults.IsEnabled = Settings.Shortcuts.Count > 0);
        return Ui.SettingsScroll([.. Shortcuts.Actions.GroupBy(a => a.Group).Select(group => Group(T[group.Key], true, [.. group.Select(Shortcut)])), defaults]);
    }

    private Row Shortcut(AppAction action)
    {
        string Key() => Shortcuts.Key(action, Settings.Shortcuts);
        var change = Ui.Button(null, null, () => Record(action).Forget());
        change.MinWidth = 120;
        var reset = Ui.IconButton(Glyph.Undo, T["Restore default shortcut"], () => Assign(action, action.Standard).Forget());
        var remove = Ui.IconButton(Glyph.Cancel, T["Remove shortcut"], () => Assign(action, "").Forget());
        OnUpdate(() =>
        {
            var key = Key();
            change.Content = key == "" ? T["Add shortcut"] : key;
            Ui.Name(change, $"{T[action.Title]}: {change.Content}");
            reset.Visibility = If(key != action.Standard && action.Standard != "");
            remove.Visibility = If(key != "");
        });
        var glyph = action.Id switch
        {
            "addFiles" => Glyph.Add, "paste" => Glyph.Paste, "newMessage" => Glyph.Text, "sendToTargets" or "showSend" => Glyph.Send,
            "showReceive" => Glyph.Receive, "showLink" => Glyph.Link, "showHistory" => Glyph.History, "showStatistics" => Glyph.Chart,
            "search" => Glyph.Refresh, "connect" => Glyph.Network, "pair" => Glyph.QrCode, _ => Glyph.Hide,
        };
        return Option(glyph, T[action.Title], Ui.Row(6, reset, remove, change));
    }

    private static async Task Record(AppAction action)
    {
        string? pressed = null;
        var text = Ui.Text(T["Press a shortcut…"], "SubtitleTextBlockStyle", center: true);
        // Takes the focus, so that keys arrive here instead of at a button.
        var area = new ContentControl { Content = text, IsTabStop = true, UseSystemFocusVisuals = false, HorizontalContentAlignment = HorizontalAlignment.Center, Height = 72, MinWidth = 280 };
        var dialog = new ContentDialog { Style = Ui.Style("DefaultContentDialogStyle"), Title = T[action.Title], Content = area, CloseButtonText = T["Cancel"] };
        area.Loaded += (_, _) => area.Focus(FocusState.Programmatic);
        area.PreviewKeyDown += (_, e) =>
        {
            if (e.Key is VirtualKey.Control or VirtualKey.Shift or VirtualKey.Menu or VirtualKey.Escape or VirtualKey.Tab
                or VirtualKey.LeftWindows or VirtualKey.RightWindows) return;
            e.Handled = true;
            var shortcut = Pressed(e.Key);
            var problem = shortcut == null ? T["This key cannot be used as a shortcut."] : Shortcuts.Problem(shortcut, T);
            if (problem != null)
            {
                text.Text = problem;
                text.Style = Ui.Style("BodyTextBlockStyle");
                return;
            }
            pressed = shortcut;
            dialog.Hide();
        };
        await Window.Dialogs.Show(dialog);
        if (pressed != null) await Assign(action, pressed);
    }

    private static async Task Assign(AppAction action, string shortcut)
    {
        if (Shortcuts.Owner(shortcut, Settings.Shortcuts) is { } owner && owner != action &&
            !await Dialogs.Confirm(T["Replace the shortcut?"],
                T.Format("{0} is already used for “{1}”, which will no longer have a shortcut.", shortcut, T[owner.Title]), T["Replace"])) return;
        Settings.Shortcuts = Shortcuts.Set(action, shortcut, Settings.Shortcuts);
    }
}

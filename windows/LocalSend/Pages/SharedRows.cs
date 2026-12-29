using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.System;

namespace LocalSend;

/// <summary>Rows that are on several pages.</summary>
public abstract partial class SettingsPage
{
    private static readonly string[] accepts = ["off", "favorites", "everyone"], audiences = ["everyone", "favorites", "hidden"];

    protected static string[] AudienceNames => [T["Everyone"], T["Favorites"], T["Nobody"]];

    protected static string AudienceName(string visibility) => AudienceNames[Array.IndexOf(audiences, visibility)];

    protected Row AcceptRow() => Option(Glyph.Receive, T["Accept automatically"],
        Select([T["Off"], T["Favorites"], T["Everyone"]], () => Array.IndexOf(accepts, S.Accept), i => Core.Change(S with { Accept = accepts[i] })),
        () => T[S.Accept switch
        {
            "favorites" => "Files from your favorites are saved without asking.",
            "everyone" => "Anyone on this network can save files to your Mac.",
            _ => "You confirm every transfer.",
        }]);

    /// <param name="current">Changes the rule of the current network, if there is one.</param>
    protected Row VisibilityRow(bool current) => Option(Glyph.Hide, T["Who can find this Mac"],
        Select(AudienceNames, () => Array.IndexOf(audiences, current ? Core.Visibility : S.Visibility), i =>
        {
            if (current) Core.SetVisibility(audiences[i]);
            else Core.Change(S with { Visibility = audiences[i] });
        }),
        () => Core.NetworkHasRule
            ? T.Format("This network has its own rule: {0} ({1}).", AudienceName(Core.Visibility), Core.Network!.Name)
            : T[S.Visibility switch
            {
                "favorites" => "Only your favorites can find this Mac. Requests from others are declined.",
                "hidden" => "No device can find this Mac and all requests are declined. You can still send.",
                _ => "All devices on the network can find this Mac and ask to send files.",
            }]);

    protected Row DestinationRow() => FolderRow(Glyph.Folder, T["Save to"], T["Downloads"], () => S.Destination,
        folder => Core.Change(S with { Destination = folder }));

    protected Row[] PinRows() =>
    [
        Toggle(Glyph.Lock, T["Require a PIN"], () => S.RequirePin,
            value => Core.Change(S with { RequirePin = value, Pin = value && S.Pin == "" ? NewPin() : S.Pin }),
            () => T["Senders have to enter it before you see their request."]),
        Field(Glyph.Key, T["PIN"], () => S.Pin, value => { if (value != "") Core.Change(S with { Pin = value }); }, available: () => S.RequirePin),
    ];

    protected static string NewPin() => System.Security.Cryptography.RandomNumberGenerator.GetInt32(1_000_000).ToString("D6");

    /// <param name="standard">What null means.</param>
    protected Row FolderRow(string glyph, string title, string standard, Func<string?> get, Action<string?> set)
    {
        var reset = Ui.IconButton(Glyph.Undo, standard, () => set(null));
        OnUpdate(() => reset.Visibility = If(get() != null));
        return Option(glyph, title, Ui.Row(6, reset, Ui.Button(T["Choose Folder…"], null, async () =>
        {
            if (await Window.PickFolder() is { } folder) set(folder);
        })), () => get() is not { } folder ? standard : Directory.Exists(folder) ? folder
            : $"{folder}\n{T["This folder is not available. Choose it again. Until then, files go to Downloads."]}");
    }

    /// <summary>A text that applies when the user leaves the field or presses Enter.</summary>
    protected Row Field(string glyph, string title, Func<string> get, Action<string> set, Func<string?>? description = null,
        Func<bool>? available = null, Func<string>? placeholder = null)
    {
        var box = new TextBox { Width = ControlWidth, MaxLength = 100, Text = get() };
        void Apply()
        {
            if (box.Text.Trim() != get()) set(box.Text.Trim());
            // Shows the previous value if this one is not possible.
            box.Text = get();
        }
        box.LostFocus += (_, _) => Apply();
        box.KeyDown += (_, e) =>
        {
            if (e.Key != VirtualKey.Enter) return;
            e.Handled = true;
            Apply();
        };
        OnUpdate(() =>
        {
            box.PlaceholderText = placeholder?.Invoke() ?? "";
            if (box.FocusState == FocusState.Unfocused) box.Text = get();
        });
        return Option(glyph, title, box, description, available);
    }

    /// <summary>A button that opens a page, for something that is not a setting itself.</summary>
    protected static Row Command(string glyph, string title, string button, Action run, Func<string?>? description = null) =>
        Option(glyph, title, Ui.Button(button, null, run), description);
}

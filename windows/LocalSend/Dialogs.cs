using System.Text.Json;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.UI;

namespace LocalSend;

internal static class Dialogs
{
    private static LocalSendApp Core => App.Core;

    private static Strings T => Core.T;

    private static Task<ContentDialogResult> Show(ContentDialog dialog) => App.Window.Dialogs.Show(dialog);

    private static ContentDialog Create(string title, object content, string close, string? confirm = null) => new()
    {
        Style = Ui.Style("DefaultContentDialogStyle"),
        Title = title,
        Content = content,
        PrimaryButtonText = confirm ?? "",
        CloseButtonText = close,
        DefaultButton = confirm == null ? ContentDialogButton.Close : ContentDialogButton.Primary,
    };

    public static Task Message(string title, string text) => Show(Create(title, Ui.Text(text, selectable: true), T["Close"]));

    public static Task Error(string error) => Message(T["Failed"], error);

    public static Task<bool> Confirm(string title, string text, string confirm, string? cancel = null) => Confirm(title, Ui.Text(text), confirm, cancel);

    public static async Task<bool> Confirm(string title, FrameworkElement content, string confirm, string? cancel = null) =>
        await Show(Create(title, content, cancel ?? T["Cancel"], confirm)) == ContentDialogResult.Primary;

    /// <summary>Asks for the PIN of the other device.</summary>
    public static async Task<string?> Pin(string device, bool invalid)
    {
        var password = new PasswordBox();
        Ui.Name(password, T["PIN"]);
        var hint = invalid ? Ui.Text(T["That PIN is not correct."], "Warning") : null;
        return await Confirm(T.Format("Enter the PIN of {0}", device), Ui.Column(8, password, hint), T["Send"]) && password.Password != "" ? password.Password : null;
    }

    /// <summary>Returns null if there is no text.</summary>
    public static async Task<string?> MessageInput(string title, string confirm, string initial = "")
    {
        var text = new TextBox
        {
            Text = initial, AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinWidth = 400, MinHeight = 120, MaxHeight = 400,
        };
        return await Confirm(title, text, confirm) && !string.IsNullOrWhiteSpace(text.Text) ? text.Text.ReplaceLineEndings("\n") : null;
    }

    /// <summary>Shows a message that was received.</summary>
    public static async Task Received(Device device, string message)
    {
        var link = Uri.TryCreate(message.Trim(), UriKind.Absolute, out var url) && url.Scheme is "http" or "https" ? url : null;
        var text = new ScrollViewer { Content = Ui.Text(message, selectable: true), MaxHeight = 320 };
        var dialog = Create(device.Name, Ui.Column(12, Ui.Text(T[link == null ? "sent you a message" : "sent you a link"], "Secondary"), text), T["Close"], T["Copy"]);
        if (link != null) dialog.SecondaryButtonText = T["Open Link"];
        var result = await Show(dialog);
        if (result == ContentDialogResult.Primary) Pickers.Copy(message);
        else if (result == ContentDialogResult.Secondary) ShellIntegration.Open(link!.AbsoluteUri);
    }

    /// <summary>Asks whether files may be received. Leaving the question means no.</summary>
    public static async Task Request(Request request)
    {
        var device = request.Device;
        var selected = request.Files.Select(f => f.Id).ToHashSet();
        var favorite = false;
        var amount = Ui.Text("", "Secondary");
        var icon = Ui.Icon(Glyph.Of(device), 40, "AccentIcon");
        var list = Ui.List(null, []);
        list.Padding = new Thickness(0);
        list.MaxHeight = 240;
        var folder = Ui.Line(T.Format("Save to {0}", Path.GetFileName(request.Folder.TrimEnd('\\', '/'))), "Secondary");
        ToolTipService.SetToolTip(folder, request.Folder);
        var content = Ui.Column(12, Ui.Fill(1, 16, icon, Ui.Column(3,
                Ui.Text(request.Files.Length == 1 ? T["wants to send you a file"] : T.Format("wants to send you {0} files", request.Files.Length)),
                Ui.Text(device.Details(T), "Secondary", selectable: true))),
            request.Verified ? null : Ui.Text(T["This connection is not encrypted, so the sender's identity is not confirmed."], "Warning"),
            list, Ui.Fill(0, 12, folder, amount),
            request.Verified && !device.Favorite ? Ui.Check(T.Format("Add {0} to favorites", device.Name), favorite, value => favorite = value) : null);
        content.MinWidth = 380;
        var dialog = Create(device.Name, content, T["Decline"], T["Accept"]);
        if (device.Fingerprint != "") dialog.SecondaryButtonText = T["Decline and Block"];
        void Update()
        {
            dialog.IsPrimaryButtonEnabled = selected.Count != 0;
            amount.Text = T.Format("{0} of {1} · {2}", selected.Count, request.Files.Length, Format.FileSize(request.Files.Where(f => selected.Contains(f.Id)).Sum(f => f.Size)));
        }
        list.ItemsSource = request.Files.Select(file => new RowItem(file.Name, _ => Ui.Fill(0, 8, Ui.Check(file.Name, selected.Contains(file.Id), value =>
        {
            if (value) selected.Add(file.Id); else selected.Remove(file.Id);
            Update();
        }), Ui.Text(Format.FileSize(file.Size), "Secondary")))).ToList();
        Update();
        // The sender can cancel, and a notification can answer.
        void Changed(string kind)
        {
            if (!Core.Requests.ContainsKey(request.Id)) App.Window.Dialogs.Close(dialog);
        }
        Core.Changed += Changed;
        var result = await Show(dialog);
        Core.Changed -= Changed;
        if (!Core.Requests.ContainsKey(request.Id)) return;
        if (result == ContentDialogResult.Secondary) Core.Block(device);
        if (result == ContentDialogResult.Primary && favorite) Core.ToggleFavorite(device);
        Core.Answer(request.Id, result == ContentDialogResult.Primary ? [.. selected] : null);
    }

    /// <summary>Shows the code of this PC, or takes the one of another device.</summary>
    public static async Task Pair(string code = "")
    {
        var dialog = Create(T["Pair your devices"], "", T["Cancel"], T["Pair"]);
        var entering = code != "";
        var working = false;
        string? error = null;
        var body = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false };
        var method = Ui.Choice([T["Show a Code"], T["Use a Code"]], entering ? 1 : 0, i =>
        {
            (entering, error) = (i == 1, null);
            Native.Send(new { command = "showPairing", active = !entering });
            Build();
        });
        Ui.Name(method, T["Method"]);
        var content = Ui.Column(16, Ui.Text(T["Paired devices are favorites that prove who they are. They can also share the clipboard."], "Secondary"), method, body);
        content.Width = 400;
        dialog.Content = new ScrollViewer { Content = content };
        void Build()
        {
            dialog.PrimaryButtonText = entering ? T["Pair"] : "";
            dialog.IsPrimaryButtonEnabled = code != "" && !working;
            body.Content = Ui.Column(14, entering ? Enter() : Code(), error == null ? null : Ui.Text(error, "Warning", center: true));
        }
        StackPanel Code()
        {
            if (Core.PairingCode is not { } shown)
                return EnginePage.Actions(Ui.Button(T["Show a New Code"], Glyph.Refresh, () => Native.Send(new { command = "showPairing", active = true })));
            return Ui.Column(14, QrCode(shown),
                Ui.Text(T["On the other Mac or PC, choose Pair a Device and scan this code. It works once and for five minutes."], "Secondary", center: true),
                EnginePage.Actions(Ui.Button(T["Copy Code"], Glyph.Copy, () => Pickers.Copy(shown))));
        }
        StackPanel Enter()
        {
            var field = new TextBox { Text = code, Header = T["Code"], PlaceholderText = T["Or paste the code here"], TextWrapping = TextWrapping.Wrap, MaxHeight = 160 };
            field.TextChanged += (_, _) =>
            {
                code = field.Text.Trim();
                dialog.IsPrimaryButtonEnabled = code != "" && !working;
            };
            return Ui.Column(14, EnginePage.Actions(Ui.Button(T["Scan with the Camera"], Glyph.Camera, async () =>
                {
                    if (await Media.Scan() is not { } scanned) return;
                    code = scanned;
                    Start();
                })), field, Ui.Text(T["Only pair with a device that you can see."], "Secondary", center: true),
                working ? new ProgressBar { IsIndeterminate = true } : null);
        }
        void Start()
        {
            (working, error) = (true, null);
            Native.Send(new { command = "pair", code });
            Build();
        }
        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            Start();
        };
        void Changed(string kind)
        {
            if (kind == "pairing" && !entering) Build();
        }
        void Answered(string kind, JsonElement e)
        {
            if (kind != "paired") return;
            working = false;
            error = e.GetProperty("error").GetString();
            if (error == null) App.Window.Dialogs.Close(dialog);
            else Build();
        }
        Core.Changed += Changed;
        Core.Interaction += Answered;
        Build();
        if (!entering) Native.Send(new { command = "showPairing", active = true });
        await Show(dialog);
        Core.Changed -= Changed;
        Core.Interaction -= Answered;
        Native.Send(new { command = "showPairing", active = false });
    }

    public static async Task<int?> CustomColor(int initial)
    {
        var picker = new ColorPicker
        {
            Color = Color.FromArgb(255, (byte)(initial >> 16), (byte)(initial >> 8), (byte)initial),
            ColorSpectrumShape = ColorSpectrumShape.Ring,
            IsAlphaEnabled = false,
            IsMoreButtonVisible = false,
        };
        var dialog = Create(T["Custom"], new ScrollViewer { Content = picker }, T["Cancel"], T["Done"]);
        return await Show(dialog) == ContentDialogResult.Primary ? picker.Color.R << 16 | picker.Color.G << 8 | picker.Color.B : null;
    }

    /// <summary>Stays open until a device answers at the address.</summary>
    public static async Task Address()
    {
        var field = new TextBox { Header = T["IP address"], PlaceholderText = "192.168.1.20" };
        var status = Ui.Text("", "Secondary");
        var bar = new ProgressBar { IsIndeterminate = true, Visibility = Visibility.Collapsed };
        var dialog = Create(T["Connect to an address"], Ui.Column(12, field, bar, status), T["Cancel"], T["Connect"]);
        dialog.IsPrimaryButtonEnabled = false;
        var probing = false;
        void Update(string text, bool active)
        {
            (probing, status.Text) = (active, text);
            bar.Visibility = active ? Visibility.Visible : Visibility.Collapsed;
            dialog.IsPrimaryButtonEnabled = !active && LocalSend.Address.Parse(field.Text) != null;
        }
        field.TextChanged += (_, _) => Update("", false);
        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            if (LocalSend.Address.Parse(field.Text) is not { } address) return;
            Update(T["Looking for the device…"], true);
            Native.Send(new { command = "probe", address });
        };
        var found = false;
        void Answered(string kind, JsonElement e)
        {
            if (kind != "probed" || !probing) return;
            found = e.GetProperty("found").GetBoolean();
            if (found) dialog.Hide();
            else Update(T.Format("No device answered at {0}.", e.GetProperty("host").GetString()!), false);
        }
        Core.Interaction += Answered;
        await Show(dialog);
        Core.Interaction -= Answered;
        if (found) App.Window.SelectTab(HomeTab.Send);
    }

    /// <summary>Finds out why devices do not see each other.</summary>
    public static async Task Check()
    {
        var field = new TextBox { PlaceholderText = "192.168.1.20" };
        Ui.Name(field, T["Address"]);
        var result = new ContentControl { HorizontalContentAlignment = HorizontalAlignment.Stretch, IsTabStop = false, MinWidth = 380 };
        var dialog = Create(T["Check the connection"], Ui.Column(12, Ui.Text(T["Enter the address of a device that is missing, or leave it empty."]), field, result),
            T["Done"], T["Check"]);
        void Start()
        {
            result.Content = new ProgressBar { IsIndeterminate = true };
            Native.Send(new { command = "check", address = LocalSend.Address.Parse(field.Text) });
        }
        dialog.PrimaryButtonClick += (_, e) =>
        {
            e.Cancel = true;
            Start();
        };
        void Answered(string kind, JsonElement e)
        {
            if (kind == "checked")
                result.Content = new ScrollViewer { MaxHeight = 320, Content = Ui.Column(12, e.GetProperty("findings").Deserialize<Finding[]>(Native.Json)!.Select(Row)) };
        }
        Core.Interaction += Answered;
        Start();
        await Show(dialog);
        Core.Interaction -= Answered;
    }

    private static Grid Row(Finding finding)
    {
        var (glyph, style, name) = finding.Level switch
        {
            "good" => (Glyph.Accept, "AccentIcon", "Good"), "warning" => (Glyph.Warning, "WarningIcon", "Warning"), _ => (Glyph.Error, "WarningIcon", "Problem"),
        };
        var icon = Ui.Icon(glyph, 16, style);
        Ui.Describe(icon, T[name]);
        return Ui.Fill(1, 12, icon, Ui.Column(2, Ui.Text(finding.Title, selectable: true), finding.Advice == "" ? null : Ui.Text(finding.Advice, "Secondary", selectable: true)));
    }

    public static UIElement QrCode(string text)
    {
        const int Margin = 4;
        var modules = new ZXing.QrCode.QRCodeWriter().encode(text, ZXing.BarcodeFormat.QR_CODE, 0, 0);
        var size = modules.Width;
        var figures = new GeometryGroup();
        for (var i = 0; i < size * size; i++)
        {
            if (modules[i % size, i / size])
            {
                // Overlapping a little hides gaps between the modules.
                figures.Children.Add(new RectangleGeometry { Rect = new(i % size + Margin, i / size + Margin, 1.06, 1.06) });
            }
        }
        // Many apps cannot read inverted codes, so the colors do not depend on the theme.
        var code = new Viewbox
        {
            Width = 240,
            Height = 240,
            Child = new Grid
            {
                Width = size + 2 * Margin,
                Height = size + 2 * Margin,
                FlowDirection = FlowDirection.LeftToRight,
                Background = new SolidColorBrush(Microsoft.UI.Colors.White),
                Children = { new Microsoft.UI.Xaml.Shapes.Path { Data = figures, Fill = new SolidColorBrush(Microsoft.UI.Colors.Black) } },
            },
        };
        Ui.Name(code, T.Format("QR code for {0}", text));
        return code;
    }
}

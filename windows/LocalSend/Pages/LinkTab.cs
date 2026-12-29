using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace LocalSend;

/// <summary>Exchanges files with devices that only have a browser.</summary>
public sealed partial class LinkTab : SettingsPage
{
    private bool share = true, encryption, requirePin;
    private string pin = NewPin();

    public override string Title => T["Browser Link"];

    protected override bool Rebuilds(string kind) => kind is "status" or "downloadRequest" or "downloading";

    public override void Opened()
    {
        base.Opened();
        Core.Selection.Changed += Rebuild;
        Core.Changed += CheckStart;
    }

    public override void Closed()
    {
        base.Closed();
        Core.Selection.Changed -= Rebuild;
        Core.Changed -= CheckStart;
    }

    private void CheckStart(string kind)
    {
        if (kind is "transfer" or "state" && Core.Options != null) Update();
    }

    protected override UIElement BuildContent() => Ui.Page(Title, null, Core.Status is { Link: not null } status ? Active(status) : Setup());

    private ScrollViewer Setup()
    {
        var hero = Ui.Empty(Glyph.Globe, T["Exchange files without the app"],
            T["Open a link or scan a code on the other device. Any browser on this network works."]);
        var files = Core.Selection.Files;
        var start = Ui.Button(null, null, () =>
        {
            if (share) Native.Send(new { command = "shareLink", items = Core.Selection.Items, pin = requirePin ? pin : null, encryption });
            else Native.Send(new { command = "receiveLink", encryption });
        }, accent: true);
        start.HorizontalAlignment = HorizontalAlignment.Center;
        start.Margin = new Thickness(0, 20, 0, 0);
        OnUpdate(() =>
        {
            start.Content = Ui.Label(T[share ? "Start Sharing" : "Start Receiving"], Glyph.Play);
            start.IsEnabled = (!share || (files.Count > 0 && (!requirePin || pin != ""))) && !Core.Active.Any() && Core.Status is { Error: null };
        });
        bool Shares() => share;
        return Ui.SettingsScroll(hero,
            Group(Title, false,
                Option(Glyph.Sync, T["Direction"], Select([T["Share files"], T["Receive files"]], () => share ? 0 : 1, i => { share = i == 0; Update(); })),
                Option(Glyph.Document, T["Files"], Ui.Button(T[files.Count == 0 ? "Choose Files…" : "Add More…"], null, () => SendTab.AddFiles().Forget()),
                    () => files.Count == 0 ? T["Nothing selected"]
                        : string.Join(", ", files.Take(5).Select(f => f.IsMessage ? Messages.CreateLabel(f.Bytes!) : f.Name)) + (files.Count > 5 ? ", …" : ""), Shares),
                Toggle(Glyph.Lock, T["Require a PIN"], () => requirePin, value => { requirePin = value; Update(); },
                    () => T["Visitors enter it before they see the files."], Shares),
                Field(Glyph.Key, T["PIN"], () => pin, value => { pin = value; Update(); }, available: () => share && requirePin),
                Toggle(Glyph.Shield, T["Encrypt the connection"], () => encryption, value => { encryption = value; Update(); },
                    () => T[encryption ? "Browsers warn about the certificate, because this Mac made it itself."
                        : "Others on this network could read the files. Turn this on when you don't trust it."])),
            start);
    }

    private ScrollViewer Active(ServerStatus status)
    {
        var link = status.Links.FirstOrDefault();
        var hero = Ui.Column(14, link == null ? Ui.Empty(Glyph.Network, T["No network"], "") : Dialogs.QrCode(link),
            link == null ? null : Ui.Text(link, "SubtitleTextBlockStyle", selectable: true, center: true),
            Ui.Text(T[status.Link == "share" ? "Scan the code or open the address to download the files." : "Scan the code or open the address to send files to this Mac."], "Secondary", center: true),
            EnginePage.Actions(link == null ? null : Ui.Button(T["Copy Link"], Glyph.Copy, () => Pickers.Copy(link)),
                Ui.Button(T["Stop"], Glyph.Stop, () => Native.Send(new { command = "stopLink" }), accent: true)));
        hero.Padding = new Thickness(0, 8, 0, 8);
        return Ui.SettingsScroll(hero,
            Core.DownloadRequests.Count == 0 ? null : Group(T["Waiting for your approval"], true, [.. Core.DownloadRequests.Select(request =>
                Option(Glyph.Globe, request.Host, Ui.Row(8, Ui.Button(T["Decline"], null, () => Core.AnswerDownload(request, false)),
                    Ui.Button(T["Allow"], null, () => Core.AnswerDownload(request, true), accent: true)), () => request.BrowserName(T)))]),
            status.Links.Length < 2 ? null : Group(T["Other addresses"], true, [.. status.Links.Skip(1).Select(other =>
                Option(Glyph.Link, other, Ui.IconButton(Glyph.Copy, T["Copy Link"], () => Pickers.Copy(other))))]),
            Core.Downloads.Count == 0 ? null : Group(T["Downloads"], true, [.. Core.Downloads.Take(50).Select(name => Option(Glyph.Receive, name))]));
    }
}

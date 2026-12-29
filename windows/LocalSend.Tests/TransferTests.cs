using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading.Channels;

namespace LocalSend.Tests;

public class TransferTests
{
    [Fact]
    public void EveryEventFromTheSharedProtocolIsHandled()
    {
        var commands = new List<object>();
        var dir = Directory.CreateTempSubdirectory();
        var app = new LocalSendApp(Settings.Load(dir.FullName, dir.FullName), commands.Add);
        var events = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText("messages.json")).GetProperty("events");
        foreach (var e in events.EnumerateArray())
        {
            app.Handle(e.GetRawText());
            if (e.GetProperty("event").GetString() == "request" && app.Requests.Count > 0)
            {
                app.Answer("1", ["file"]);
                app.Answer("1", null);
                Assert.Single(commands);
            }
        }
        var transfer = Assert.Single(app.Transfers).Value;
        Assert.True(transfer.Done);
        Assert.Single(transfer.Results);
        Assert.Single(transfer.Samples);
        Assert.Empty(app.Requests);
        app.Change(app.Options with { SpeedLimit = 1024 });
        Assert.Equal(1024, app.Options.SpeedLimit);
        dir.Delete(true);
    }

    [Fact]
    public async Task NativeEngineStartsAndPersistsAQueuedTransfer()
    {
        var dir = Directory.CreateTempSubdirectory();
        var events = Channel.CreateUnbounded<string>();
        Native.Start(json => events.Writer.TryWrite(json));
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(15));
        var settings = Settings.Load(dir.FullName, dir.FullName);
        var app = new LocalSendApp(settings, Native.Send);
        async Task Until(Func<bool> done)
        {
            while (!done()) app.Handle(await events.Reader.ReadAsync(timeout.Token));
        }
        Directory.CreateDirectory(settings.DataFolder);
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();
        File.WriteAllText(Path.Combine(settings.DataFolder, "settings.json"), JsonSerializer.Serialize(new { visibility = "hidden", port }));
        app.Start();
        await Until(() => app.Status != null);
        Assert.Null(app.Status!.Error);
        var device = new KnownDevice(new string('F', 64), "Téléphone", null, "phone", null, true, false, false, "", "", null, null);
        app.SetDevice(device);
        await Until(() => app.Known.Length > 0);
        app.Change(app.Options with { SpeedLimit = 512 });
        app.Send(device.Fingerprint, [new(Text: "hello")]);
        await Until(() => app.Transfers.Values.Any(t => t.State == "queued"));
        var transfer = Assert.Single(app.Transfers).Value;
        Assert.Equal(device.Alias, transfer.Device.Alias);
        var queue = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText(Path.Combine(settings.DataFolder, "queue.json")));
        Assert.Equal("hello", queue[0].GetProperty("items")[0].GetProperty("text").GetString());
        Native.Send(new { command = "cancel", id = transfer.Id });
        await Until(() => transfer.Done);
        Assert.Equal("cancelled", transfer.State);
        var backup = Path.Combine(dir.FullName, "backup.json");
        var saved = false;
        app.Interaction += (kind, e) =>
        {
            if (kind == "backedUp") saved = e.GetProperty("error").ValueKind == JsonValueKind.Null;
        };
        Native.Send(new { command = "backup", path = backup, app = settings.Backup() });
        await Until(() => saved);
        app.Change(app.Options with { SpeedLimit = 2048 });
        Native.Send(new { command = "restore", path = backup });
        await Until(() => app.Options.SpeedLimit == 512);
        Assert.Equal(device.Fingerprint, Assert.Single(app.Known).Fingerprint);
        dir.Delete(true);
    }
}

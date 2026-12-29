using System.Text.Json;
using System.Text.Json.Nodes;

namespace LocalSend.Tests;

public class SettingsTests
{
    [Fact]
    public void WindowsPreferencesRoundTripSeparately()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var settings = Settings.Load(root.FullName, root.FullName);
            settings.Locale = "nl";
            settings.Theme = ThemeMode.Dark;
            var backup = JsonSerializer.SerializeToElement(settings.Backup());
            settings.Theme = ThemeMode.System;
            settings.Restore(backup);
            var loaded = Settings.Load(root.FullName, root.FullName);
            Assert.Equal(ThemeMode.Dark, loaded.Theme);
            Assert.Equal("nl", loaded.Locale);
            Assert.False(Directory.Exists(loaded.DataFolder));
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public void EditingVisibilityKeepsOtherNetworkRules()
    {
        var dir = Directory.CreateTempSubdirectory();
        try
        {
            var commands = new List<object>();
            var app = new LocalSendApp(Settings.Load(dir.FullName, dir.FullName), commands.Add);
            var events = JsonSerializer.Deserialize<JsonElement>(File.ReadAllText("messages.json")).GetProperty("events");
            app.Handle(events.EnumerateArray().Single(e => e.GetProperty("event").GetString() == "settings").GetRawText());
            app.Handle("""{"event":"visibility","visibility":"hidden","network":{"name":"Office","id":"office"}}""");
            app.Change(app.Options with { NewNetworks = "hidden", NetworkRules = [new("home", "Home", "everyone")] });
            app.SetVisibility("favorites");
            Assert.Equal("favorites", app.Options.NetworkRules.Single(r => r.Id == "office").Visibility);
            Assert.Equal("everyone", app.Options.NetworkRules.Single(r => r.Id == "home").Visibility);
            Assert.Equal("hidden", app.Options.NewNetworks);
        }
        finally { dir.Delete(true); }
    }

    [Fact]
    public void SettingsAndDevicesPreserveEveryBridgeField()
    {
        var messages = JsonNode.Parse(File.ReadAllText("messages.json"))!["events"]!.AsArray();
        JsonNode Event(string kind) => messages.Single(e => e!["event"]!.GetValue<string>() == kind)!;
        var settings = Event("settings")["settings"]!;
        var devices = Event("knownDevices")["devices"]!;
        Assert.True(JsonNode.DeepEquals(settings, JsonSerializer.SerializeToNode(settings.Deserialize<BridgeSettings>(Native.Json), Native.Json)));
        Assert.True(JsonNode.DeepEquals(devices, JsonSerializer.SerializeToNode(devices.Deserialize<KnownDevice[]>(Native.Json), Native.Json)));
    }
}

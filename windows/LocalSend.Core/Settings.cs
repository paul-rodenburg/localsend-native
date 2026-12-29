using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace LocalSend;

public enum ThemeMode { System, Light, Dark }
public enum ColorMode { System, LocalSend, Oled, Yaru, Custom }
public record Placement(double X, double Y, double Width, double Height);

/// <summary>Only Windows preferences. The engine has its own settings.json under DataFolder.</summary>
public sealed class Settings
{
    private JsonObject values = [];
    public event Action<string>? Changed;
    public required string FilePath { get; init; }
    public required bool IsPortable { get; init; }
    public bool IsFirstStart { get; private set; }
    public string DataFolder => Path.Combine(Path.GetDirectoryName(FilePath)!, "Native");

    public static Settings Load(string executableDirectory, string appData)
    {
        const string name = "windows.json";
        var parent = Path.GetDirectoryName(executableDirectory);
        var portableFolder = parent != null && File.Exists(Path.Combine(parent, "Update.exe")) ? parent : executableDirectory;
        var portable = File.Exists(Path.Combine(portableFolder, ".portable"))
            || File.Exists(Path.Combine(portableFolder, name)) || File.Exists(Path.Combine(executableDirectory, name))
            || File.Exists(Path.Combine(portableFolder, "settings.json")) || File.Exists(Path.Combine(executableDirectory, "settings.json"));
        var folder = portable ? portableFolder : Path.Combine(appData, "LocalSend");
        Directory.CreateDirectory(folder);
        var file = Path.Combine(folder, name);
        if (portable && !File.Exists(file) && File.Exists(Path.Combine(executableDirectory, name)))
            File.Copy(Path.Combine(executableDirectory, name), file);
        var result = new Settings { FilePath = file, IsPortable = portable, IsFirstStart = !File.Exists(file) };
        try
        {
            if (!result.IsFirstStart) result.values = JsonNode.Parse(File.ReadAllText(file)) as JsonObject ?? [];
        }
        catch (JsonException e) { Log.Warning("Could not read Windows settings", e); }
        return result;
    }

    public JsonObject Backup() => values.DeepClone().AsObject();

    public void Restore(JsonElement app)
    {
        values = JsonNode.Parse(app.GetRawText())!.AsObject();
        Write();
        foreach (var key in new[] { nameof(Locale), nameof(Theme), nameof(AlwaysOnTop) }) Changed?.Invoke(key);
    }

    public ThemeMode Theme { get => Get(ThemeMode.System); set => Set(value); }
    public ColorMode Color { get => Get(ColorMode.LocalSend); set => Set(value); }
    public int CustomColor { get => Get(0x009688); set => Set(value); }
    public string? Locale { get => Get<string?>(null) is { } tag && Strings.Locales.Any(l => l.Tag == tag) ? tag : null; set => Set(value); }
    public bool MinimizeToTray { get => Get(false); set => Set(value); }
    public bool AlwaysOnTop { get => Get(false); set => Set(value); }
    public bool EnableAnimations { get => Get(true); set => Set(value); }
    public bool SaveWindowPlacement { get => Get(true); set => Set(value); }
    public Placement? WindowPlacement { get => Get<Placement?>(null); set => Set(value); }
    public bool AutomaticUpdates { get => Get(true); set => Set(value); }
    public bool Prereleases { get => Get(false); set => Set(value); }
    public bool Notifications { get => Get(true); set => Set(value); }
    public bool ImportMedia { get => Get(false); set => Set(value); }
    public string? WhatsNew { get => Get<string?>(null); set => Set(value); }
    public Dictionary<string, string> Shortcuts { get => Get<Dictionary<string, string>>([]); set => Set(value); }

    private T Get<T>(T fallback, [CallerMemberName] string key = "")
    {
        try
        {
            if (values[key] is { } node && node.Deserialize<T>() is { } value &&
                (value is not Enum option || Enum.IsDefined(option.GetType(), option))) return value;
        }
        catch (JsonException) { }
        return fallback;
    }

    private void Set<T>(T value, [CallerMemberName] string key = "")
    {
        values[key] = JsonSerializer.SerializeToNode(value);
        Write();
        Changed?.Invoke(key);
    }

    private void Write()
    {
        File.WriteAllText(FilePath + ".tmp", values.ToJsonString());
        File.Move(FilePath + ".tmp", FilePath, overwrite: true);
    }
}

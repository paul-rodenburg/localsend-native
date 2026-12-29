using System.Text.Json.Serialization;

namespace LocalSend;

public enum FileType { Image, Video, Pdf, Text, Apk, Other }
public sealed record Address(string Host, int Port, bool Https = true)
{
    public const int DefaultPort = 53317;

    /// <summary>An address from a text field, with or without a port. The engine also tries it without encryption.</summary>
    public static Address? Parse(string text)
    {
        var host = text.Trim();
        // An IPv6 address has several colons and no port.
        if (host.Split(':') is [var name, var last] && int.TryParse(last, out var port) && port is >= 1 and <= 65535)
            return name == "" ? null : new(name, port);
        return host == "" ? null : new(host, DefaultPort);
    }
}
public sealed record NetworkName(string Id, string Name);
public sealed record NetworkRule(string Id, string Name, string Visibility);
public sealed record FolderRule(string Kind, string Folder);
public sealed record Watch(string Folder, string Fingerprint);

// All fields of bridge/src/settings.rs must round-trip on every edit.
public sealed record BridgeSettings(
    string NameSource, string CustomName, string RandomName, int Port, bool Encryption,
    bool RequirePin, string Pin, bool VerifyChecksums, bool CreateChecksums, long DiscoveryTimeout,
    bool Compatibility, string Accept, string? Destination, bool SenderFolders, FolderRule[] FolderRules,
    bool KeepHistory, string Visibility, NetworkRule[] NetworkRules, string? NewNetworks,
    bool ConvertPhotos, long SpeedLimit, Watch? Watch, bool ShareClipboard);

public sealed record Device(string Fingerprint, string Name, string Alias, string? Model, string Kind,
    string Icon, Address? Address, bool Favorite, bool Paired, bool Online)
{
    /// <summary>What to show below the name, without repeating it.</summary>
    public string Details(Strings t) => string.Join(" · ", new[]
        { Online ? null : t["Not nearby"], Alias, Model, Online ? Address?.Host : null }.Where(s => !string.IsNullOrEmpty(s) && s != Name));
}
public sealed record KnownDevice(string Fingerprint, string Alias, string? Model, string Kind,
    Address? Address, bool Favorite, bool Blocked, bool Paired, string Nickname, string Icon, bool? Accept, string? Folder)
{
    [JsonIgnore]
    public string Name => Nickname == "" ? Alias : Nickname;
}
public sealed record HistoryEntry(string Id, long Date, bool Incoming, string Name, string Device,
    string Fingerprint, long Size, string? Path);
public sealed record Amount(long Sent, long Received, long SentFiles, long ReceivedFiles, string? Name = null);
public sealed record Statistics(Amount Total, Dictionary<string, Amount> Days, Dictionary<string, Amount> Devices);
public sealed record Finding(string Level, string Title, string Advice);
public sealed record ServerStatus(int Port, string Fingerprint, string[] Addresses, bool Encryption,
    string? Link, string[] Links, string? Error, bool PortInUse, bool Multicast);
public sealed record TransferFile(string Id, string Name, long Size, string Mime);
public sealed record Request(string Id, Device Device, bool Verified, TransferFile[] Files, string? Message, string Folder);
public sealed record DownloadRequest(string Id, string Host, string? Browser)
{
    /// <summary>A short name from the user agent. The order matters, because browsers imitate each other.</summary>
    public string BrowserName(Strings t)
    {
        if (Browser == null) return t["Unknown browser"];
        string? Find(params (string Part, string Name)[] names) => names.FirstOrDefault(n => Browser.Contains(n.Part)).Name;
        var browser = Find(("Edg", "Edge"), ("Firefox", "Firefox"), ("FxiOS", "Firefox"), ("CriOS", "Chrome"), ("Chrome", "Chrome"), ("Safari", "Safari"));
        var system = Find(("iPhone", "iPhone"), ("iPad", "iPad"), ("Android", "Android"), ("Windows", "Windows"), ("Mac OS", "Mac"), ("Linux", "Linux"));
        return browser == null ? Browser : system == null ? browser : t.Format("{0} on {1}", browser, system);
    }
}
public sealed record FileResult(string File, string State, string? Path, string? Error);
public sealed record Transfer(string Id, bool Incoming, Device Device, TransferFile[] Files)
{
    public string State { get; internal set; } = "preparing";
    public string? Error { get; internal set; }
    public long Bytes { get; internal set; }
    public long Speed { get; internal set; }
    /// <summary>The speeds so far with the seconds since the start, for the graph.</summary>
    public List<(double Time, long Speed)> Samples { get; } = [];
    public Dictionary<string, FileResult> Results { get; } = [];
    /// <summary>Kept to send again.</summary>
    public Item[] Items { get; internal set; } = [];
    public DateTime Start { get; } = DateTime.UtcNow;
    public long Total { get; } = Files.Sum(f => f.Size);
    public IEnumerable<string> SavedPaths => Results.Values.Select(r => r.Path).OfType<string>();
    public bool Done => State is "finished" or "failed" or "declined" or "busy" or "cancelled" or "cancelledByPeer";
    public double Fraction => Done && State == "finished" ? 1 : Math.Clamp((double)Bytes / Math.Max(1, Total), 0, 1);

    internal void Update(long bytes, long speed, double time)
    {
        (Bytes, Speed) = (bytes, speed);
        if (speed <= 0 || (Samples.Count > 0 && time - Samples[^1].Time < 0.5)) return;
        Samples.Add((time, speed));
        // A long transfer keeps every other point.
        if (Samples.Count > 400) for (var i = Samples.Count - 1; i > 0; i -= 2) Samples.RemoveAt(i);
    }

    public string Title(Strings t) => t.Format(State switch
    {
        "queued" => "Waiting for {0} to come nearby",
        "preparing" => "Preparing…",
        "waiting" => "Waiting for {0} to accept…",
        "pin" or "pinInvalid" => "PIN required",
        "interrupted" => "Connection lost. Continues when {0} is back.",
        "finished" => Incoming ? "Received from {0}" : "Sent to {0}",
        "failed" => Results.Values.Any(r => r.State == "finished") ? "Some files failed" : "Transfer failed",
        "declined" => "{0} declined",
        "busy" => "{0} is busy with another transfer",
        "cancelled" => "Cancelled",
        "cancelledByPeer" => "Cancelled by {0}",
        _ => Incoming ? "Receiving from {0}" : "Sending to {0}",
    }, Device.Name);

    /// <summary>Progress, speed and the remaining time.</summary>
    public string Details(Strings t)
    {
        if (State is not ("active" or "interrupted")) return $"{t.Files(Math.Max(Files.Length, Items.Length))} · {Format.FileSize(Total)}";
        var text = t.Format("{0} of {1}", Format.FileSize(Bytes), Format.FileSize(Total));
        if (Speed <= 0 || State != "active") return text;
        var left = TimeSpan.FromSeconds(Math.Min(1e6, (double)Math.Max(0, Total - Bytes) / Speed));
        return $"{text} · {t.Format("{0}/s", Format.FileSize(Speed))} · {t.Format("{0} left", Format.Duration(left))}";
    }
}

public sealed record Item(
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Path = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? Text = null);

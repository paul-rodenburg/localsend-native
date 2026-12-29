using System.Text.Json;

namespace LocalSend;

/// <summary>UI-thread snapshots of the engine. Rust owns persistence, discovery and the transfer queue.</summary>
public sealed class LocalSendApp
{
    private readonly Action<object> send;
    public Settings Settings { get; }
    public Strings T { get; private set; }
    public static IReadOnlyList<string> SystemLanguages { get; set; } = ["en"];
    public static string LocaleOf(Settings settings) => settings.Locale ?? Strings.BestLocale(SystemLanguages);
    public Selection Selection { get; } = new();
    public BridgeSettings Options { get; private set; } = null!;
    public KnownDevice[] Known { get; private set; } = [];
    public Device[] Devices { get; private set; } = [];
    public HistoryEntry[] History { get; private set; } = [];
    public Statistics Statistics { get; private set; } = new(new(0, 0, 0, 0), [], []);
    public NetworkName? Network { get; private set; }
    public string Visibility { get; private set; } = "everyone";
    public ServerStatus? Status { get; private set; }
    public bool Searching { get; private set; }
    public string? PairingCode { get; private set; }
    public Dictionary<string, Transfer> Transfers { get; } = [];
    public Dictionary<string, Request> Requests { get; } = [];
    /// <summary>Browsers that wait to download the shared files, and what others downloaded.</summary>
    public List<DownloadRequest> DownloadRequests { get; } = [];
    public List<string> Downloads { get; } = [];
    /// <summary>Without the ones that wait for their device, which survive a restart.</summary>
    public IEnumerable<Transfer> Active => Transfers.Values.Where(t => !t.Done && t.State != "queued");
    /// <summary>A rule for the current network applies instead of the visibility in the settings.</summary>
    public bool NetworkHasRule => Network != null && Options != null && Visibility != Options.Visibility;
    /// <summary>Where files from all devices go, unless there is a rule for them.</summary>
    public string Destination => Options?.Destination is { } folder && Directory.Exists(folder) ? folder : KnownFolders.Downloads;
    public bool Busy => Requests.Count > 0 || Active.Any();
    public event Action<string>? Changed;
    public event Action<string, string>? FileChanged;
    public event Action<string, JsonElement>? Interaction;
    public string Name => Options?.NameSource switch
    {
        "custom" when Options.CustomName.Trim().Length != 0 => Options.CustomName.Trim(),
        "random" => Options.RandomName,
        _ => Environment.MachineName,
    };

    public LocalSendApp(Settings settings, Action<object> send)
    {
        Settings = settings;
        this.send = send;
        T = new(LocaleOf(settings));
        settings.Changed += key =>
        {
            if (key != nameof(Settings.Locale)) return;
            T = new(LocaleOf(settings));
            Start();
        };
    }

    private object? platform;

    /// <summary>Tells the engine about this PC, and later when something changed.</summary>
    public void Start()
    {
        var current = new
        {
            name = "Windows", computerName = Environment.MachineName, dataFolder = Settings.DataFolder,
            downloads = KnownFolders.Downloads, language = LocaleOf(Settings), utcOffset = (int)DateTimeOffset.Now.Offset.TotalMinutes
        };
        if (current.Equals(platform)) return;
        platform = current;
        send(new { command = "start", platform = current });
    }

    public void Change(BridgeSettings settings)
    {
        if (Options == null || Options == settings) return;
        send(new { command = "settings", settings });
        // The bridge only echoes changes it made itself.
        Options = settings;
        Changed?.Invoke("settings");
    }

    public void SetVisibility(string value)
    {
        if (Network is { } n && (Options.NewNetworks != null || Options.NetworkRules.Any(r => r.Id == n.Id)))
            Change(Options with { NetworkRules = [.. Options.NetworkRules.Where(r => r.Id != n.Id), new(n.Id, n.Name, value)] });
        else Change(Options with { Visibility = value });
    }

    public KnownDevice Details(Device d) => Known.FirstOrDefault(k => k.Fingerprint == d.Fingerprint)
        ?? new(d.Fingerprint, d.Alias, d.Model, d.Kind, d.Address, d.Favorite, false, d.Paired, "", d.Icon, null, null);

    public void ToggleFavorite(Device device) => SetDevice(Details(device) with { Favorite = !device.Favorite });

    public void Block(Device device) => SetDevice(Details(device) with { Blocked = true });

    /// <summary>Only the user's decisions are forgotten. The device can still be found nearby.</summary>
    public void Forget(KnownDevice device) => SetDevice(device with
        { Favorite = false, Paired = false, Blocked = false, Nickname = "", Icon = "", Accept = null, Folder = null });

    public void SetDevice(KnownDevice device) => send(new { command = "setDevice", device });

    /// <summary>Returns the ID of the transfer, or null if there is nothing to send.</summary>
    public string? Send(Device device, Item[] items) => Send(device.Fingerprint, items, device);

    public string? Send(string fingerprint, Item[] items, Device? last = null)
    {
        if (items.Length == 0 || fingerprint.Length == 0) return null;
        var id = Guid.NewGuid().ToString();
        send(new { command = "send", id, fingerprint, items });
        // Preparing and even failure can precede the first list of files.
        if ((Devices.FirstOrDefault(d => d.Fingerprint == fingerprint) ?? last) is { } device)
        {
            Transfers[id] = new Transfer(id, false, device, []) { Items = items };
            Changed?.Invoke("transfer");
        }
        return id;
    }

    public string? SendAgain(Transfer transfer)
    {
        Transfers.Remove(transfer.Id);
        return Send(transfer.Device.Fingerprint, transfer.Items, transfer.Device);
    }

    public void Remove(Transfer transfer)
    {
        if (transfer.Done && Transfers.Remove(transfer.Id)) Changed?.Invoke("transfer");
    }

    public void AnswerDownload(DownloadRequest request, bool accept)
    {
        if (!DownloadRequests.Remove(request)) return;
        send(new { command = "answerDownload", id = request.Id, accept });
        Changed?.Invoke("downloadRequest");
    }

    public void Answer(string id, string[]? files)
    {
        if (!Requests.Remove(id)) return;
        send(new { command = "answer", id, files });
        Changed?.Invoke("requestEnded");
    }

    public void Handle(string json)
    {
        var e = JsonSerializer.Deserialize<JsonElement>(json);
        var kind = e.GetProperty("event").GetString()!;
        string Id() => e.GetProperty("id").GetString()!;
        TModel Read<TModel>(string? key = null) => (key == null ? e : e.GetProperty(key)).Deserialize<TModel>(Native.Json)!;
        switch (kind)
        {
            case "settings": Options = Read<BridgeSettings>("settings"); break;
            case "knownDevices": Known = Read<KnownDevice[]>("devices"); break;
            case "devices": Devices = Read<Device[]>("devices"); break;
            case "history": History = Read<HistoryEntry[]>("entries"); break;
            case "statistics": Statistics = Read<Statistics>("statistics"); break;
            case "visibility":
                Visibility = Read<string>("visibility");
                Network = Read<NetworkName?>("network");
                break;
            case "status":
                Status = Read<ServerStatus>();
                if (Status.Link != "share")
                {
                    DownloadRequests.Clear();
                    Downloads.Clear();
                }
                break;
            case "searching": Searching = Read<bool>("active"); break;
            case "pairing": PairingCode = Read<string?>("code"); break;
            case "request":
                var request = Read<Request>();
                if (request.Message == null) Requests[request.Id] = request;
                Interaction?.Invoke(kind, e);
                break;
            case "requestEnded": Requests.Remove(Id()); break;
            case "transfer":
                Requests.Remove(Id());
                var known = Transfers.GetValueOrDefault(Id());
                var started = Read<Transfer>();
                if (known != null) (started.State, started.Error, started.Items) = (known.State, known.Error, known.Items);
                Transfers[Id()] = started;
                break;
            case "state":
                if (Transfers.TryGetValue(Id(), out var transfer))
                {
                    transfer.State = Read<string>("state");
                    transfer.Error = Read<string?>("error");
                    if (transfer.State == "finished") transfer.Bytes = transfer.Total;
                    if (transfer.State != "active") transfer.Speed = 0;
                    if (transfer is { State: "finished", Incoming: false }) Selection.Remove(transfer.Items);
                }
                Interaction?.Invoke(kind, e);
                break;
            case "progress":
                if (Transfers.TryGetValue(Id(), out var active))
                    active.Update(Read<long>("bytes"), Read<long>("speed"), (DateTime.UtcNow - active.Start).TotalSeconds);
                break;
            case "fileState":
                if (Transfers.TryGetValue(Id(), out var owner))
                {
                    var result = Read<FileResult>();
                    owner.Results[result.File] = result;
                    FileChanged?.Invoke(owner.Id, result.File);
                    Interaction?.Invoke(kind, e);
                }
                break;
            case "restored":
                if (e.GetProperty("app").ValueKind == JsonValueKind.Object && Read<string?>("error") == null)
                    Settings.Restore(e.GetProperty("app"));
                goto case "notice";
            case "downloadRequest":
                DownloadRequests.Add(Read<DownloadRequest>());
                Interaction?.Invoke(kind, e);
                break;
            case "downloading": Downloads.Insert(0, $"{Read<string>("name")} → {Read<string>("host")}"); break;
            case "probed": case "convert": case "paired":
            case "clipboard": case "backedUp": case "checked": case "notice":
                Interaction?.Invoke(kind, e);
                break;
            default: throw new JsonException($"Unknown bridge event {kind}");
        }
        Changed?.Invoke(kind);
    }
}

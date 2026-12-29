using System.Text;
using System.Text.Json;

namespace LocalSend;

/// <summary>A file the user wants to send.</summary>
public sealed record SelectedFile
{
    /// <summary>The name to send, with a slash between directories.</summary>
    public required string Name { get; init; }
    public required FileType Type { get; init; }
    public required long Size { get; init; }

    /// <summary>Null when the file only exists as <see cref="Bytes"/>.</summary>
    public string? Path { get; init; }
    public byte[]? Bytes { get; init; }

    /// <summary>A typed or pasted text.</summary>
    public bool IsMessage => Type == FileType.Text && Bytes != null;

    public static SelectedFile FromPath(string path, string? name = null)
    {
        var info = new FileInfo(path);
        name ??= info.Name;
        return new SelectedFile
        {
            Name = name,
            Type = FileNames.GuessType(name),
            Size = info.Length,
            Path = path,
        };
    }

    public static SelectedFile FromMessage(string message)
    {
        var bytes = Encoding.UTF8.GetBytes(message);
        return new SelectedFile { Name = $"{Guid.NewGuid()}.txt", Type = FileType.Text, Size = bytes.Length, Bytes = bytes };
    }

    public Item ToItem() => IsMessage ? new(Text: Encoding.UTF8.GetString(Bytes!)) : new(Path);
}

/// <summary>The files selected for sending. They stay selected to be sent to several devices.</summary>
public sealed class Selection
{
    private List<SelectedFile> files = [];

    public event Action? Changed;

    public IReadOnlyList<SelectedFile> Files => files;

    public long TotalSize => files.Sum(f => f.Size);

    public void AddMessage(string message) => Update([.. files, SelectedFile.FromMessage(message)]);

    public void UpdateMessage(int index, string message)
    {
        var updated = files.ToList();
        updated[index] = SelectedFile.FromMessage(message);
        Update(updated);
    }

    public Item[] Items => [.. files.Select(f => f.ToItem())];

    public async Task Add(IEnumerable<Item> items)
    {
        var list = items.ToList();
        await AddPaths(list.Select(i => i.Path).OfType<string>());
        foreach (var text in list.Select(i => i.Text).OfType<string>()) AddMessage(text);
    }

    public static Item[] ItemsOf(IEnumerable<string> paths) => [.. paths.Select(p => new Item(p))];

    // Keep folders intact. Rust lists their contents, including on a later queued send.
    public async Task<bool> AddPaths(IEnumerable<string> paths)
    {
        var (found, added) = await Task.Run(() =>
        {
            var found = false;
            var result = new List<SelectedFile>();
            foreach (var path in paths)
            {
                if (File.Exists(path))
                {
                    found = true;
                    result.Add(SelectedFile.FromPath(Path.GetFullPath(path)));
                }
                else if (Directory.Exists(path))
                {
                    found = true;
                    result.Add(new SelectedFile { Name = new DirectoryInfo(path).Name, Type = FileType.Other, Size = 0, Path = Path.GetFullPath(path) });
                }
            }
            return (found, result);
        });
        var known = files.Where(f => f.Path != null).Select(f => f.Path!).ToHashSet(StringComparer.OrdinalIgnoreCase);
        added.RemoveAll(f => !known.Add(f.Path!));
        if (added.Count > 0) Update([.. files, .. added]);
        CountFolders(added.Where(f => Directory.Exists(f.Path))).Forget();
        return found;
    }

    /// <summary>The size of a large folder takes a while, so it follows later.</summary>
    private async Task CountFolders(IEnumerable<SelectedFile> folders)
    {
        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, AttributesToSkip = FileAttributes.ReparsePoint };
        foreach (var folder in folders.ToList())
        {
            var size = await Task.Run(() => new DirectoryInfo(folder.Path!).EnumerateFiles("*", options).Sum(f => f.Length));
            var index = files.IndexOf(folder);
            if (index == -1) continue;
            var updated = files.ToList();
            updated[index] = folder with { Size = size };
            Update(updated);
        }
    }

    /// <summary>Adds what the app was started with. Returns whether there was anything.</summary>
    public async Task<bool> AddArguments(IReadOnlyList<string> args)
    {
        var added = false;
        var paths = new List<string>();
        for (var i = 0; i < args.Count; i++)
        {
            switch (args[i])
            {
                case "--share" when i + 1 < args.Count:
                    added = true;
                    var share = JsonSerializer.Deserialize<Share>(args[++i], Native.Json)!;
                    if (!string.IsNullOrWhiteSpace(share.Content))
                    {
                        AddMessage(share.Content);
                    }
                    paths.AddRange(share.Attachments?.Select(a => a.Path) ?? []);
                    break;
                case "--text" or "-t" when i + 1 < args.Count:
                    if (args[++i].Trim() is { Length: > 0 } text)
                    {
                        added = true;
                        AddMessage(text);
                    }
                    break;
                case var arg when !arg.StartsWith('-'):
                    paths.Add(arg);
                    break;
            }
        }
        return (paths.Count > 0 && await AddPaths(paths)) || added;
    }

    public void RemoveAt(int index)
    {
        var updated = files.ToList();
        updated.RemoveAt(index);
        Update(updated);
    }

    public void Clear() => Update([]);

    /// <summary>What arrived is no longer needed. What failed stays, so that it can be sent again.</summary>
    public void Remove(IEnumerable<Item> items)
    {
        var sent = items.ToHashSet();
        if (files.Any(f => sent.Contains(f.ToItem()))) Update([.. files.Where(f => !sent.Contains(f.ToItem()))]);
    }

    private void Update(List<SelectedFile> updated)
    {
        files = updated;
        Changed?.Invoke();
    }

    /// <summary>What another app shared, see <c>--share</c>.</summary>
    private sealed record Share(string? Content, IReadOnlyList<Attachment>? Attachments);

    private sealed record Attachment(string Path);
}

using System.Text.Json;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace LocalSend;

/// <summary>A release on GitHub.</summary>
/// <param name="Installable">Whether it carries an update package. Others only have separate downloads.</param>
public sealed record PublishedVersion(SemanticVersion Version, string Tag, bool Prerelease, DateTimeOffset Date, string Notes, string Page, bool Installable);

public static class ReleaseCatalog
{
    private const int PageSize = 100;

    private static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(30) };

    /// <summary>All published versions, newest first.</summary>
    public static Task<IReadOnlyList<PublishedVersion>> List(CancellationToken token) => List(async page =>
    {
        var api = ReleaseSource.Repository.Replace("https://github.com/", "https://api.github.com/repos/");
        using var request = new HttpRequestMessage(HttpMethod.Get, $"{api}/releases?per_page={PageSize}&page={page}");
        request.Headers.UserAgent.ParseAdd("LocalSend");
        using var response = await http.SendAsync(request, token);
        response.EnsureSuccessStatusCode();
        return await response.Content.ReadAsStringAsync(token);
    });

    public static async Task<IReadOnlyList<PublishedVersion>> List(Func<int, Task<string>> load, string? channel = null)
    {
        var all = new List<PublishedVersion>();
        for (var page = 1; ; page++)
        {
            using var json = JsonDocument.Parse(await load(page));
            all.AddRange(json.RootElement.EnumerateArray().Select(r => Parse(r, channel ?? ReleaseSource.Channel)).OfType<PublishedVersion>());
            if (json.RootElement.GetArrayLength() < PageSize)
            {
                return [.. all.OrderByDescending(v => v.Version)];
            }
        }
    }

    /// <summary>
    /// Finds the package of a release. Each release has its own feed, so Velopack only gets that one and verifies the package with it.
    /// </summary>
    public static async Task<(UpdateManager Manager, UpdateInfo Update)?> Find(
        PublishedVersion release, CancellationToken token, IFileDownloader? downloader = null, IVelopackLocator? locator = null)
    {
        var source = new SimpleWebSource($"{ReleaseSource.Repository}/releases/download/{Uri.EscapeDataString(release.Tag)}/", downloader);
        var manager = new UpdateManager(source, new UpdateOptions { AllowVersionDowngrade = true, ExplicitChannel = ReleaseSource.Channel }, locator);
        var update = await manager.CheckForUpdatesAsync().WaitAsync(token);
        return update?.TargetFullRelease is { } package && package.PackageId == ReleaseSource.PackageId && package.Version == release.Version
            ? (manager, update)
            : null;
    }

    private static PublishedVersion? Parse(JsonElement release, string channel)
    {
        if (release.GetProperty("draft").GetBoolean())
        {
            return null;
        }
        var tag = release.GetProperty("tag_name").GetString()!;
        var files = release.GetProperty("assets").EnumerateArray().Select(a => a.GetProperty("name").GetString()!).ToList();
        const string Start = ReleaseSource.PackageId + "-";
        var end = ReleaseSource.PackageEnd(channel);
        var other = ReleaseSource.PackageEnd("win-arm64");
        var package = files.Find(f => f.StartsWith(Start, StringComparison.Ordinal) && f.EndsWith(end, StringComparison.Ordinal)
            && (end == other || !f.EndsWith(other, StringComparison.Ordinal)));
        if (!SemanticVersion.TryParse(package?[Start.Length..^end.Length] ?? Normalize(tag), out var version))
        {
            return null;
        }
        return new PublishedVersion(
            version, tag,
            release.GetProperty("prerelease").GetBoolean() || version.IsPrerelease,
            release.GetProperty("published_at").GetDateTimeOffset(),
            release.GetProperty("body").GetString() ?? "",
            $"{ReleaseSource.Repository}/releases/tag/{Uri.EscapeDataString(tag)}",
            package != null && files.Contains($"releases.{channel}.json"));
    }

    /// <summary>Tags can be shorter than a version: "v1.2" is 1.2.0.</summary>
    private static string Normalize(string tag)
    {
        var parts = tag.TrimStart('v', 'V').Split('-', 2);
        var numbers = parts[0].Split('.').ToList();
        while (numbers.Count < 3)
        {
            numbers.Add("0");
        }
        return string.Join('.', numbers) + (parts.Length > 1 ? "-" + parts[1] : "");
    }
}

using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Velopack;
using Velopack.Locators;
using Velopack.Sources;

namespace LocalSend.Tests;

/// <summary>Uses Velopack with small packages and a local copy of the GitHub API.</summary>
public sealed class UpdateTests : IDisposable
{
    private readonly string root = Directory.CreateTempSubdirectory("localsend-updates").FullName;
    private readonly GitHub github;
    private int locators;

    public UpdateTests()
    {
        github = new GitHub(Path.Combine(root, "github"));
        github.Add("v1.0.0", "1.0.0", prerelease: false);
        github.Add("1.0.1", "1.0.1", prerelease: false);
        github.Add("v1.2", "1.2.0", prerelease: false);
        github.Add("v1.3-beta", "1.3.0-beta.1", prerelease: true);
    }

    public void Dispose() => Directory.Delete(root, recursive: true);

    [Theory]
    [InlineData("1.0.1", false, "1.2.0")]
    [InlineData("1.2.0", false, null)]
    [InlineData("1.2.0", true, "1.3.0-beta.1")]
    [InlineData("1.3.0-beta.1", false, null)]
    public async Task FindsTheLatestVersion(string installed, bool prereleases, string? expected)
    {
        var manager = new UpdateManager(new ReleaseSource(prereleases, github), locator: Locator(installed));
        Assert.Equal(expected, (await manager.CheckForUpdatesAsync())?.TargetFullRelease.Version.ToString());
    }

    [Fact]
    public async Task StagesADownloadedUpdate()
    {
        var manager = new UpdateManager(new ReleaseSource(downloader: github), locator: Locator("1.0.0"));
        var update = (await manager.CheckForUpdatesAsync())!;
        Assert.Equal("Notes of 1.2.0", update.TargetFullRelease.NotesMarkdown);
        await manager.DownloadUpdatesAsync(update);
        Assert.Equal("1.2.0", manager.UpdatePendingRestart?.Version.ToString());
    }

    [Fact]
    public async Task ReportsAnEmptyRepository()
    {
        github.Releases.Clear();
        var manager = new UpdateManager(new ReleaseSource(downloader: github), locator: Locator("1.0.0"));
        await Assert.ThrowsAsync<NoReleasesException>(manager.CheckForUpdatesAsync);
    }

    [Fact]
    public async Task ListsPublishedVersions()
    {
        github.Releases.Add(new
        {
            tag_name = "v0.1", draft = false, prerelease = false, published_at = "2025-12-01T00:00:00Z", body = (string?)null, assets = new[] { new { name = "Setup.exe" } },
        });
        github.Releases.Add(new { tag_name = "v9.0", draft = true, prerelease = false, published_at = (string?)null, body = "", assets = Array.Empty<object>() });
        var versions = await ReleaseCatalog.List(_ => Task.FromResult(github.Json));
        Assert.Equal(["1.3.0-beta.1", "1.2.0", "1.0.1", "1.0.0", "0.1.0"], versions.Select(v => v.Version.ToString()));
        Assert.True(versions[0].Prerelease);
        Assert.All(versions.SkipLast(1), v => Assert.True(v.Installable));
        Assert.True(versions[^1] is { Installable: false, Notes: "" });
    }

    [Fact]
    public async Task KeepsArchitecturesApart()
    {
        Assert.Equal(("win", "win-arm64"), (ReleaseSource.ChannelOf(Architecture.X64), ReleaseSource.ChannelOf(Architecture.Arm64)));
        string[] x64 = ["LocalSend-2.0.0-full.nupkg", "releases.win.json"], arm64 = ["LocalSend-2.0.0-win-arm64-full.nupkg", "releases.win-arm64.json"];
        async Task<PublishedVersion> Read(string channel, params IEnumerable<string> files) => (await ReleaseCatalog.List(_ => Task.FromResult(JsonSerializer.Serialize(new[]
        {
            new { tag_name = "v2.0", draft = false, prerelease = false, published_at = "2026-01-01T00:00:00Z", body = "", assets = files.Select(name => new { name }) },
        })), channel)).Single();
        foreach (var channel in new[] { "win", "win-arm64" })
        {
            var own = channel == "win" ? x64 : arm64;
            var other = channel == "win" ? arm64 : x64;
            foreach (var version in new[] { await Read(channel, [.. x64, .. arm64]), await Read(channel, [.. arm64, .. x64]), await Read(channel, own) })
            {
                Assert.True(version is { Installable: true, Prerelease: false });
                Assert.Equal("2.0.0", version.Version.ToString());
            }
            Assert.True(await Read(channel, other) is { Installable: false, Prerelease: false });
        }
    }

    [Fact]
    public async Task ListsMoreThanOnePage()
    {
        var many = Enumerable.Range(0, 130).Select(i => new
        {
            tag_name = $"0.{i}", draft = false, prerelease = false, published_at = "2025-01-01T00:00:00Z", body = "", assets = Array.Empty<object>(),
        }).ToList();
        var versions = await ReleaseCatalog.List(page => Task.FromResult(JsonSerializer.Serialize(many.Skip((page - 1) * 100).Take(100))));
        Assert.Equal(130, versions.Count);
    }

    [Theory]
    [InlineData("1.0.1")]
    [InlineData("v1.0.0")]
    public async Task RestoresExactlyTheChosenVersion(string tag)
    {
        var target = (await ReleaseCatalog.List(_ => Task.FromResult(github.Json))).Single(v => v.Tag == tag);
        var (manager, update) = (await ReleaseCatalog.Find(target, default, github, Locator("1.2.0")))!.Value;
        Assert.True(update.IsDowngrade);
        Assert.Equal(target.Version, update.TargetFullRelease.Version);
        await manager.DownloadUpdatesAsync(update);

        github.Damage = true;
        var (other, damaged) = (await ReleaseCatalog.Find(target, default, github, Locator("1.2.0")))!.Value;
        await Assert.ThrowsAnyAsync<Exception>(() => other.DownloadUpdatesAsync(damaged));
    }

    [Fact]
    public void OffersARollbackAfterFailedStarts()
    {
        var file = Path.Combine(root, "launch.json");
        LaunchRecord Start(string version) => LaunchRecord.Begin(file, version);

        // Without an update, there is nothing to go back to.
        Assert.DoesNotContain(Enumerable.Range(0, 4).Select(_ => Start("1.0.0")), r => r.OfferRollback);
        Assert.Equal([false, false, true], Enumerable.Range(0, 3).Select(_ => Start("1.1.0").OfferRollback));

        Start("1.1.0").Succeed(file);
        Assert.False(Start("1.1.0").OfferRollback);
        // Neither after a downgrade.
        Assert.DoesNotContain(Enumerable.Range(0, 4).Select(_ => Start("1.0.0")), r => r.OfferRollback);

        File.WriteAllText(file, "damaged");
        Assert.Equal(1, Start("1.0.0").Failures);
    }

    [Fact]
    public void VelopackPortableZipKeepsEngineDataOutsideCurrent()
    {
        var portable = Path.Combine(root, "portable");
        var current = Directory.CreateDirectory(Path.Combine(portable, "current")).FullName;
        File.WriteAllText(Path.Combine(portable, "Update.exe"), "");
        File.WriteAllText(Path.Combine(portable, ".portable"), "");
        var settings = Settings.Load(current, root);
        Assert.True(settings.IsPortable);
        Assert.Equal(Path.Combine(portable, "Native"), settings.DataFolder);
        Assert.Equal(Path.Combine(portable, "windows.json"), settings.FilePath);
    }

    [Fact]
    public void KeepsPortableSettingsOutsideOfTheReplacedFolder()
    {
        var current = Directory.CreateDirectory(Path.Combine(root, "app", "current")).FullName;
        File.WriteAllText(Path.Combine(root, "app", "Update.exe"), "");
        Assert.False(Settings.Load(current, root).IsPortable);

        File.WriteAllText(Path.Combine(current, "windows.json"), """{"AlwaysOnTop":true}""");
        var settings = Settings.Load(current, root);
        Assert.True(settings.IsPortable);
        Assert.True(settings.AlwaysOnTop);
        Assert.Equal(Path.Combine(root, "app", "windows.json"), settings.FilePath);
        Assert.Equal(Path.Combine(root, "app", "Native"), settings.DataFolder);
    }

    private TestVelopackLocator Locator(string version)
    {
        var packages = Directory.CreateDirectory(Path.Combine(root, $"packages-{locators++}")).FullName;
        return new TestVelopackLocator(ReleaseSource.PackageId, version, packages, root, root, Path.Combine(root, "Update.exe"), ReleaseSource.Channel);
    }

    private sealed class GitHub(string folder) : IFileDownloader
    {
        private const string Prefix = ReleaseSource.Repository + "/releases/download/";

        public List<object> Releases { get; } = [];

        public string Json => JsonSerializer.Serialize(Releases);

        public bool Damage { get; set; }

        public void Add(string tag, string version, bool prerelease)
        {
            var name = $"{ReleaseSource.PackageId}-{version}{ReleaseSource.PackageEnd(ReleaseSource.Channel)}";
            var file = Path.Combine(Directory.CreateDirectory(Path.Combine(folder, tag)).FullName, name);
            using (var zip = ZipFile.Open(file, ZipArchiveMode.Create))
            {
                using var writer = new StreamWriter(zip.CreateEntry("LocalSend.nuspec").Open());
                writer.Write($"""
                    <?xml version="1.0"?><package xmlns="http://schemas.microsoft.com/packaging/2010/07/nuspec.xsd"><metadata><id>LocalSend</id>
                    <version>{version}</version><title>Test</title><description>Test</description><authors>Test</authors><channel>{ReleaseSource.Channel}</channel>
                    <mainExe>localsend_app.exe</mainExe></metadata></package>
                    """);
            }
            var bytes = File.ReadAllBytes(file);
            File.WriteAllText(Path.Combine(folder, tag, $"releases.{ReleaseSource.Channel}.json"), JsonSerializer.Serialize(new
            {
                Assets = new[]
                {
                    new
                    {
                        ReleaseSource.PackageId, Version = version, Type = "Full", FileName = name, Size = bytes.Length, NotesMarkdown = $"Notes of {version}",
                        SHA1 = Convert.ToHexString(SHA1.HashData(bytes)), SHA256 = Convert.ToHexString(SHA256.HashData(bytes)),
                    },
                },
            }));
            Releases.Insert(0, new
            {
                name = tag, tag_name = tag, draft = false, prerelease, published_at = $"2026-01-0{Releases.Count + 1}T00:00:00Z", body = "Notes",
                assets = new[] { $"releases.{ReleaseSource.Channel}.json", name }.Select(n => new { name = n, url = Prefix + tag + "/" + n, browser_download_url = Prefix + tag + "/" + n }),
            });
        }

        public async Task<string> DownloadString(string url, IDictionary<string, string>? headers, double timeout) =>
            url.StartsWith("https://api.github.com/") ? Json : await File.ReadAllTextAsync(Local(url));

        public async Task<byte[]> DownloadBytes(string url, IDictionary<string, string>? headers, double timeout) =>
            Encoding.UTF8.GetBytes(await DownloadString(url, headers, timeout));

        public Task DownloadFile(
            string url, string targetFile, Action<int> progress, IDictionary<string, string>? headers, double timeout, CancellationToken cancelToken)
        {
            var bytes = File.ReadAllBytes(Local(url));
            if (Damage)
            {
                bytes[^1] ^= 1;
            }
            File.WriteAllBytes(targetFile, bytes);
            progress(100);
            return Task.CompletedTask;
        }

        /// <summary>Velopack may append query parameters.</summary>
        private string Local(string url) => Path.Combine(folder, url.Split('?')[0][Prefix.Length..].Replace('/', Path.DirectorySeparatorChar));
    }
}

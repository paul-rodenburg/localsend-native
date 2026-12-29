using System.Runtime.InteropServices;
using Velopack;
using Velopack.Logging;
using Velopack.Sources;

namespace LocalSend;

public sealed class NoReleasesException : Exception;

/// <summary>The releases on GitHub that contain an update package.</summary>
public sealed class ReleaseSource(bool prereleases = false, IFileDownloader? downloader = null)
    : GithubSource(Repository, accessToken: null, prereleases, downloader)
{
    public const string Repository = "https://github.com/paul-rodenburg/localsend-native";

    /// <summary>Has to stay the same in every release, as well as the channel. See build.ps1.</summary>
    public const string PackageId = "LocalSend";

    /// <summary>Every architecture has its own packages and feed. An x64 app stays one, also when Windows emulates it on ARM64.</summary>
    public static string Channel { get; } = ChannelOf(RuntimeInformation.ProcessArchitecture);

    public static string ChannelOf(Architecture architecture) => architecture == Architecture.Arm64 ? "win-arm64" : "win";

    /// <summary>The end of the names of the packages. Velopack leaves out its default channel.</summary>
    public static string PackageEnd(string channel) => channel == "win" ? "-full.nupkg" : $"-{channel}-full.nupkg";

    private readonly bool includePrereleases = prereleases;

    public override async Task<VelopackAssetFeed> GetReleaseFeed(
        IVelopackLogger logger, string? appId, string channel, Guid? stagingId, VelopackAsset? latestLocalRelease)
    {
        var feed = await base.GetReleaseFeed(logger, appId, channel, stagingId, latestLocalRelease);
        feed.Assets = [.. feed.Assets.Where(a => a.PackageId == PackageId && (includePrereleases || !a.Version.IsPrerelease))];
        // An empty repository is different from an app that is up to date.
        return feed.Assets.Any(a => a.Type == VelopackAssetType.Full) ? feed : throw new NoReleasesException();
    }
}

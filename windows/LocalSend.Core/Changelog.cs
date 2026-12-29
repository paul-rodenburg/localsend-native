namespace LocalSend;

public sealed record Release(string Version, string Markdown);

public static class Changelog
{
    public static Release[] Load()
    {
        using var reader = new StreamReader(typeof(Changelog).Assembly.GetManifestResourceStream("versions.md")!);
        return Native.Ask<Release[]>(new { call = "releaseNotes", platform = "Windows", markdown = reader.ReadToEnd() });
    }

    public static bool IsNewer(string version, string other) =>
        Version.TryParse(version, out var a) && Version.TryParse(other, out var b) && a > b;
}

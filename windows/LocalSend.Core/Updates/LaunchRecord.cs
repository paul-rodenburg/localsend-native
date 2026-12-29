using System.Text.Json;

namespace LocalSend;

/// <summary>Counts the starts that never reached a working window, to offer the previous version after a bad update.</summary>
/// <param name="Previous">The version before the update, or null if this one was not an update.</param>
public sealed record LaunchRecord(string Version, string? Previous, int Failures)
{
    /// <summary>This start counts as a failure until it succeeds, so two earlier ones must have failed.</summary>
    public bool OfferRollback => Failures > 2 && Previous != null;

    /// <summary>Registers a start of the given version.</summary>
    public static LaunchRecord Begin(string file, string version)
    {
        LaunchRecord? last = null;
        try
        {
            last = File.Exists(file) ? JsonSerializer.Deserialize<LaunchRecord>(File.ReadAllText(file)) : null;
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            Log.Warning("Could not read the last starts", e);
        }
        var next = last == null ? new LaunchRecord(version, null, 1)
            : last.Version == version ? last with { Failures = last.Failures + 1 }
            : new LaunchRecord(version, Changelog.IsNewer(version, last.Version) ? last.Version : null, 1);
        next.Save(file);
        return next;
    }

    public void Succeed(string file) => (this with { Failures = 0 }).Save(file);

    private void Save(string file)
    {
        try
        {
            File.WriteAllText(file, JsonSerializer.Serialize(this));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Log.Warning("Could not save the last starts", e);
        }
    }
}

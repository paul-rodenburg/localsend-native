using System.Globalization;

namespace LocalSend;

public static class Format
{
    public static string FileSize(long bytes)
    {
        static string Unit(double value, string unit) => value.ToString("F1", CultureInfo.InvariantCulture) + " " + unit;
        return bytes switch
        {
            < 1_000 => $"{bytes} B",
            < 1_000_000 => Unit(bytes / 1e3, "KB"),
            < 1_000_000_000 => Unit(bytes / 1e6, "MB"),
            _ => Unit(bytes / 1e9, "GB"),
        };
    }

    /// <summary>The two largest units, for example "2m 5s".</summary>
    public static string Duration(TimeSpan time) => time.TotalHours >= 1 ? $"{(int)time.TotalHours}h {time.Minutes}m"
        : time.TotalMinutes >= 1 ? $"{time.Minutes}m {time.Seconds}s" : $"{Math.Max(1, time.Seconds)}s";
}

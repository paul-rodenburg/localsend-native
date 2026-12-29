namespace LocalSend;

/// <summary>Writes to the console, which only exists when the app was started from one.</summary>
public static class Log
{
    /// <summary>Set by <c>--verbose</c>.</summary>
    public static bool Verbose { get; set; }

    public static void Debug(string message) => Write("FINE", message, Verbose);

    public static void Info(string message) => Write("INFO", message, true);

    public static void Warning(string message, Exception? error = null) => Write("WARNING", error == null ? message : $"{message}: {error.Message}", true);

    public static void Error(string message, Exception error) => Write("SEVERE", $"{message}: {error}", true);

    private static void Write(string level, string message, bool enabled)
    {
        if (enabled)
        {
            var line = $"[{DateTime.Now:HH:mm:ss.fff}] [{level}] {message}";
            Console.WriteLine(line);
            System.Diagnostics.Debug.WriteLine(line);
        }
    }

    /// <summary>Observes a task nobody waits for.</summary>
    public static async void Forget(this Task task)
    {
        try
        {
            await task;
        }
        catch (Exception e)
        {
            Warning("Background task failed", e);
        }
    }
}


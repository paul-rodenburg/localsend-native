using System.IO.Pipes;
using System.Security.Principal;
using System.Text.Json;

namespace LocalSend;

/// <summary>Explorer, share target and protocol activations go to the UI that owns the engine.</summary>
internal sealed class SingleInstance : IDisposable
{
    private static readonly string name = $"LocalSend.Native.{WindowsIdentity.GetCurrent().User}";
    private readonly Mutex mutex = new(false, name);

    public bool Forward(string[] args)
    {
        try { if (mutex.WaitOne(0)) return false; }
        catch (AbandonedMutexException) { return false; }
        using var pipe = new NamedPipeClientStream(".", name, PipeDirection.Out, PipeOptions.CurrentUserOnly);
        pipe.Connect(10000);
        JsonSerializer.Serialize(pipe, args);
        return true;
    }

    public static async Task Listen(Action<string[]> receive)
    {
        while (true)
        {
            using var pipe = new NamedPipeServerStream(name, PipeDirection.In, 1, PipeTransmissionMode.Byte,
                PipeOptions.CurrentUserOnly | PipeOptions.Asynchronous);
            await pipe.WaitForConnectionAsync();
            try
            {
                if (await JsonSerializer.DeserializeAsync<string[]>(pipe) is { } args) receive(args);
            }
            catch (Exception e) when (e is IOException or JsonException) { Log.Warning("Could not read activation", e); }
        }
    }

    public void Dispose() => mutex.Dispose();
}

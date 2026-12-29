using System.Runtime.InteropServices;
using System.Text.Json;

namespace LocalSend;

/// <summary>The process-wide callback in bridge/include/localsend.h lives as long as the Rust runtime.</summary>
public static class Native
{
    public static JsonSerializerOptions Json => JsonSerializerOptions.Web;
    private const string Library = "localsend_bridge";
    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    private delegate void Callback(nint json);
    private static readonly Callback callback = Receive;
    private static Action<string>? dispatch;

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool localsend_start(Callback callback);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    [return: MarshalAs(UnmanagedType.U1)]
    private static extern bool localsend_send([MarshalAs(UnmanagedType.LPUTF8Str)] string command);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern nint localsend_ask([MarshalAs(UnmanagedType.LPUTF8Str)] string question);

    [DllImport(Library, CallingConvention = CallingConvention.Cdecl)]
    private static extern void localsend_free(nint answer);

    public static void Start(Action<string> handler)
    {
        if (Interlocked.CompareExchange(ref dispatch, handler, null) != null || !localsend_start(callback))
            throw new InvalidOperationException("Could not start the LocalSend bridge.");
    }

    private static void Receive(nint pointer)
    {
        // Copy before returning to Rust. Never let a managed exception cross the ABI.
        try { dispatch!(Marshal.PtrToStringUTF8(pointer)!); }
        catch (Exception e) { Log.Error("Could not dispatch a bridge event", e); }
    }

    public static void Send(object command)
    {
        if (!localsend_send(JsonSerializer.Serialize(command, Json)))
            throw new InvalidOperationException("The LocalSend bridge rejected a command.");
    }

    internal static T Ask<T>(object question)
    {
        var answer = localsend_ask(JsonSerializer.Serialize(question, Json));
        if (answer == 0) throw new InvalidOperationException("Invalid bridge question.");
        try { return JsonSerializer.Deserialize<T>(Marshal.PtrToStringUTF8(answer)!, Json)!; }
        finally { localsend_free(answer); }
    }
}

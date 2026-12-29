using System.Runtime.InteropServices;

namespace LocalSend;

public static partial class KnownFolders
{
    /// <summary>The downloads folder, which the user may have moved.</summary>
    public static string Downloads
    {
        get
        {
            if (SHGetKnownFolderPath(new Guid("374DE290-123F-4565-9164-39C4925E467B"), 0, 0, out var pointer) == 0)
            {
                var path = Marshal.PtrToStringUni(pointer)!;
                Marshal.FreeCoTaskMem(pointer);
                return path;
            }
            return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        }
    }

    [LibraryImport("shell32")]
    private static partial int SHGetKnownFolderPath(in Guid id, uint flags, nint token, out nint path);
}

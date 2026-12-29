using System.Text;

namespace LocalSend;

public static class Messages
{
    private const int LabelBytes = 256;

    /// <summary>A short text for a list, without decoding everything.</summary>
    public static string CreateLabel(byte[] bytes)
    {
        if (bytes.Length <= LabelBytes)
        {
            return Encoding.UTF8.GetString(bytes);
        }
        // A character cut off at the end decodes to a replacement character.
        var label = Encoding.UTF8.GetString(bytes, 0, LabelBytes);
        return (label.EndsWith('\uFFFD') ? label[..^1] : label) + "…";
    }

}

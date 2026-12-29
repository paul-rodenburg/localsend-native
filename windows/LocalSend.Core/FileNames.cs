namespace LocalSend;

public static class FileNames
{
    /// <summary>The lowercase extension without the dot, or an empty string.</summary>
    public static string Extension(string name) => name.LastIndexOf('.') is >= 0 and var index ? name[(index + 1)..].ToLowerInvariant() : "";

    /// <summary>Guesses the category of a local file.</summary>
    public static FileType GuessType(string name) => Extension(name) switch
    {
        "bmp" or "jpg" or "jpeg" or "heic" or "heif" or "webp" or "png" or "gif" or "svg" or "dng" => FileType.Image,
        "mp4" or "mov" or "m4v" or "webm" or "avi" or "mkv" => FileType.Video,
        "pdf" => FileType.Pdf,
        "txt" => FileType.Text,
        "apk" => FileType.Apk,
        _ => FileType.Other,
    };

}

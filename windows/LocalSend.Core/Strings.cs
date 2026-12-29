using System.Globalization;

namespace LocalSend;

public sealed class Strings
{
    private sealed record Language(string Code);
    public static readonly IReadOnlyList<(string Tag, string Name)> Locales = Native.Ask<Language[]>(new { call = "languages" })
        .Select(l => (l.Code, Name(CultureInfo.GetCultureInfo(l.Code)))).OrderBy(l => l.Item2, StringComparer.InvariantCulture).ToList();

    /// <summary>The language in itself. Some languages do not capitalize it, but a list does.</summary>
    private static string Name(CultureInfo culture) => culture.TextInfo.ToUpper(culture.NativeName[0]) + culture.NativeName[1..];

    public static string BestLocale(IEnumerable<string> preferences)
    {
        foreach (var tag in preferences)
        {
            var match = Locales.FirstOrDefault(l => l.Tag.Equals(tag, StringComparison.OrdinalIgnoreCase)).Tag
                ?? Locales.FirstOrDefault(l => l.Tag.Split('-')[0].Equals(tag.Split('-')[0], StringComparison.OrdinalIgnoreCase)).Tag;
            if (match != null) return match;
        }
        return "en";
    }

    private readonly Dictionary<string, string> texts;
    public bool RightToLeft { get; }
    public Strings(string locale)
    {
        RightToLeft = CultureInfo.GetCultureInfo(locale).TextInfo.IsRightToLeft;
        texts = Native.Ask<Dictionary<string, string>>(new { call = "translations", language = locale, platform = "Windows" });
    }

    public string this[string key] => texts.GetValueOrDefault(key, key);
    public string Format(string key, params object[] args) => string.Format(this[key], args);

    public string Files(int count) => count == 1 ? this["1 file"] : Format("{0} files", count);
    public string Items(int count) => count == 1 ? this["1 item"] : Format("{0} items", count);
}

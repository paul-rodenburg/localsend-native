namespace LocalSend.Tests;

public class StringsTests
{
    [Fact]
    public void ReadsNativeLanguagesAndWindowsNotes()
    {
        Assert.Equal("nl", Strings.BestLocale(["nl-NL"]));
        Assert.NotEqual("Receive", new Strings("nl")["Receive"]);
        Assert.NotEqual("Search settings", new Strings("nl")["Search settings"]);
        Assert.DoesNotContain("Apple silicon", Changelog.Load().First().Markdown);
        Assert.True(Changelog.IsNewer("1.10.0", "1.9.9"));
    }

    [Theory]
    [InlineData("nl", "nl-NL", "en-US")]
    [InlineData("de", "de-AT")]
    [InlineData("es-ES", "es-MX")]
    [InlineData("fr", "xx-XX", "fr-CA")]
    [InlineData("en", "xx-XX")]
    public void StartsInTheLanguageOfWindows(string expected, params string[] preferences) => Assert.Equal(expected, Strings.BestLocale(preferences));

    [Fact]
    public void OnlyRemembersALanguageThatWasChosen()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var settings = Settings.Load(root.FullName, root.FullName);
            Assert.Null(settings.Locale);
            foreach (var (tag, name) in Strings.Locales)
            {
                settings.Locale = tag;
                Assert.Equal(tag, settings.Locale);
                Assert.True(char.IsUpper(name[0]));
            }
            settings.Locale = null;
            Assert.Null(Settings.Load(root.FullName, root.FullName).Locale);
        }
        finally { root.Delete(true); }
    }
}

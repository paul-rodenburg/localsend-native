namespace LocalSend.Tests;

public class ShortcutsTests
{
    private static AppAction Action(string id) => Shortcuts.Actions.Single(a => a.Id == id);

    [Fact]
    public void AShortcutBelongsToOneAction()
    {
        var changes = Shortcuts.Set(Action("pair"), "Ctrl+N", new Dictionary<string, string>());
        Assert.Equal("pair", Shortcuts.Owner("Ctrl+N", changes)?.Id);
        Assert.Equal("", Shortcuts.Key(Action("newMessage"), changes));
        Assert.Null(Shortcuts.Owner("Ctrl+Shift+P", changes));
        changes = Shortcuts.Set(Action("newMessage"), "Ctrl+N", Shortcuts.Set(Action("pair"), "Ctrl+Shift+P", changes));
        Assert.Empty(changes);
    }

    [Fact]
    public void RefusesShortcutsThatWouldBreakTyping()
    {
        var t = new Strings("en");
        Assert.Equal("Ctrl+Shift+P", Shortcuts.Text('P', control: true, shift: true, alt: false));
        Assert.Null(Shortcuts.Text(0x10, control: false, shift: true, alt: false));
        Assert.Null(Shortcuts.Problem("Ctrl+Shift+P", t));
        Assert.Null(Shortcuts.Problem("F5", t));
        Assert.NotNull(Shortcuts.Problem("Shift+P", t));
        Assert.NotNull(Shortcuts.Problem("Ctrl+C", t));
    }

    [Theory]
    [InlineData(" 192.168.1.5 ", "192.168.1.5", 53317)]
    [InlineData("pc.local:8080", "pc.local", 8080)]
    [InlineData("fe80::1", "fe80::1", 53317)]
    [InlineData("", null, 0)]
    [InlineData(":80", null, 0)]
    public void ReadsAddresses(string text, string? host, int port) => Assert.Equal(host == null ? null : new Address(host, port), Address.Parse(text));
}

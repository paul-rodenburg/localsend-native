using System.Text.Json;

namespace LocalSend.Tests;

public class UtilTests
{
    [Fact]
    public async Task FoldersAreSentAsPathsAndTextAsText()
    {
        var folder = Directory.CreateTempSubdirectory();
        try
        {
            var selection = new Selection();
            await selection.AddArguments([folder.FullName, folder.FullName, "--text", "你好"]);
            Assert.Equal(2, selection.Items.Length);
            var items = JsonSerializer.SerializeToElement(selection.Items, Native.Json);
            Assert.Equal("你好", items[0].GetProperty("text").GetString());
            Assert.Equal(folder.FullName, items[1].GetProperty("path").GetString());
            Assert.All(items.EnumerateArray(), i => Assert.Single(i.EnumerateObject()));
        }
        finally { folder.Delete(true); }
    }
}

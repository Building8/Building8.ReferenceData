using System.Text.Json;

namespace Building8.ReferenceData.Integration.Tests;

public sealed class OperatorTests
{
    [Theory]
    [InlineData("discover --sample", "production catalogue")]
    [InlineData("stage-history --sample", "production catalogue")]
    [InlineData("stage-history --files missing", "Supply both")]
    [InlineData("stage-history --downloaded 2026-01-01", "Supply both")]
    [InlineData("promote-history --sample", "production catalogue")]
    [InlineData("compare --out unused --limit 2", "complete")]
    [InlineData("import --source unreviewed --from 2022-01-01", "coverage")]
    [InlineData("search --sample --sample", "only once")]
    [InlineData("import --sample --source example --notice notice.txt", "--descriptor")]
    public async Task RejectsIncompatibleOptionsBeforeAccessingSources(string arguments, string message)
    {
        var error = await Demo.RunForExit("Cli", null, 1, arguments.Split(' '));
        Assert.Contains(message, error);
    }

    [Fact]
    public async Task InventoryIsOfflineAndPartialPlansCannotActivateAnySource()
    {
        var directory = Directory.CreateTempSubdirectory("reference-plan-");
        try
        {
            var root = directory.FullName;
            var json = await Demo.Run("Cli", null, "history-sources", "--root", root);
            var sources = JsonSerializer.Deserialize<JsonElement>(json);
            Assert.Equal(32, sources.GetArrayLength());
            Assert.Equal("2001-01-01", sources[0].GetProperty("from").GetString());
            Assert.Equal(4, sources[8].GetProperty("files").GetArrayLength());
            var path = Path.Combine(root, "partial.json");
            await File.WriteAllTextAsync(path, """[{"sourceId":"TR200018C0","releaseId":"missing"}]""");
            var error = await Demo.RunForExit("Cli", null, 1, "promote-history", "--root", root, "--plan", path);
            Assert.Contains("complete chronological plan", error);
            Assert.False(File.Exists(Path.Combine(root, "current.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "private", "http")));
        }
        finally { directory.Delete(recursive: true); }
    }
}

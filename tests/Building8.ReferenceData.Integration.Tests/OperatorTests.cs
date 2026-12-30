namespace Building8.ReferenceData.Integration.Tests;

public sealed class OperatorTests
{
    [Theory]
    [InlineData("discover --sample", "production catalogue")]
    [InlineData("compare --out unused --limit 2", "complete")]
    [InlineData("import --source unreviewed --from 2022-01-01", "coverage")]
    [InlineData("search --sample --sample", "only once")]
    [InlineData("import --sample --source example --notice notice.txt", "--descriptor")]
    public async Task RejectsIncompatibleOptionsBeforeAccessingSources(string arguments, string message)
    {
        var error = await Demo.RunForExit("Cli", null, 1, arguments.Split(' '));
        Assert.Contains(message, error);
    }
}

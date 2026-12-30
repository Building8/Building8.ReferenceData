using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.OpenDepreciation;
using Building8.ReferenceData.Storage.Sqlite;
using Microsoft.Data.Sqlite;
using SampleBranches;

namespace Building8.ReferenceData.Engine.Tests;

public sealed class SqliteTests : IDisposable
{
    private const string Header = "branchCode,name,weeklyHours\n";
    private readonly string path = Path.Combine(Path.GetTempPath(), $"{Guid.NewGuid():N}.sqlite");
    private readonly SqliteIndex index = new();
    private readonly BranchDataset branches = new();
    private static readonly SourceEdition First = new("BR-1", new(2024, 1, 1), "fixture:BR-1", "csv");
    private static readonly SourceEdition Second = new("BR-2", new(2024, 7, 1), "fixture:BR-2", "csv");
    private static readonly DateTimeOffset Now = new(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
    public void Dispose() => File.Delete(path);

    private static Snapshot Fixture(IReferenceDataset dataset, SourceEdition edition, string relativePath)
    {
        var folder = Path.Combine(AppContext.BaseDirectory, "../../../../Fixtures/fixtures");
        var input = File.ReadAllBytes(Path.Combine(folder, relativePath));
        var parsed = dataset.Parse(edition, input);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        return new(edition.SourceId + "-build", edition, dataset, parsed.Records, true);
    }

    private object? Scalar(string sql)
    {
        using var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = path, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        db.Open();
        using var command = db.CreateCommand();
        command.CommandText = sql;
        return command.ExecuteScalar();
    }

    [Theory]
    [InlineData("")]
    [InlineData("name,branchCode,weeklyHours\nCentral,0010,30")]
    [InlineData(Header + "001,Branch,30")]
    [InlineData(Header + "0000,Branch,30.5")]
    [InlineData(Header + "0010,Branch,169")]
    [InlineData(Header + "0010,,20")]
    [InlineData(Header + "0010,Branch,20,extra")]
    [InlineData(Header + "0010,\"Unclosed,20")]
    public void InvalidCsvBlocksPromotion(string text)
    {
        var result = branches.Parse(First, Encoding.UTF8.GetBytes(text));
        Assert.Contains(result.Diagnostics, d => d.Blocking);
    }

    [Fact]
    public void BranchSearchPreservesSourceCodesAfterReviewedIdentityMapping()
    {
        var snapshot = Fixture(branches, First, "branches/BR-1.csv");
        var original = snapshot.Records.Single(r => r.Id == "0010");
        var remapped = original with { Id = "legacy-key" };
        index.Build(path, [snapshot with { Records = [remapped] }], []);
        Assert.Equal(remapped.Id, Assert.Single(index.Search(path, snapshot.ReleaseId, new("0010"), 0)).Id);
        Assert.Empty(index.Search(path, snapshot.ReleaseId, new("legacy-key"), 0));
        Assert.Throws<OperationCanceledException>(() => branches.Parse(First, [], new(true)));
    }

    [Fact]
    public void CsvPreservesPhysicalLineNumbersAndQuotedMultilineNames()
    {
        var bytes = Encoding.UTF8.GetBytes("\uFEFF" + Header + "\n0001,\"The \"\"Hub\"\", East\nwing\",0\n0012,Central,168");
        var parsed = branches.Parse(First, bytes);
        Assert.Empty(parsed.Diagnostics);
        Assert.Equal("The \"Hub\", East\nwing", parsed.Records[0].Label);
        Assert.Equal([3, 5], parsed.Records.Select(r => r.Evidence[0].Locator.GetProperty("rowIndex").GetInt32()));
        Assert.Contains(branches.Parse(First, [0xff, 0xfe]).Diagnostics, d => d.Code == "encoding" && d.Blocking);
    }

    [Fact]
    public void IndexRoundTripsRecordsAcrossCorrectionsAndMergedPeriods()
    {
        var first = Fixture(branches, First, "branches/BR-1.csv");
        var second = Fixture(branches, Second, "branches/BR-2.csv");
        var superseded = second with { Selected = false, ReleaseId = "old-build" };
        Snapshot[] snapshots = [superseded, second, first];
        var observations = History.Build(snapshots, Now);
        index.Build(path, snapshots, observations);

        var record = index.Get(path, second.ReleaseId, "0011");
        Assert.Equal("Central, East", record?.Label);
        Assert.Equal(3, record!.Evidence[0].Locator.GetProperty("rowIndex").GetInt32());
        Assert.Null(index.Get(path, second.ReleaseId, "0012"));
        Assert.NotNull(index.Get(path, superseded.ReleaseId, "0013"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM releases WHERE selected = 0"));
        Assert.Equal("0011", Scalar("SELECT branchCode FROM branches WHERE label = 'Central, East' LIMIT 1"));
        Assert.Equal(35L, Scalar("SELECT weeklyHours FROM branch_history WHERE id = '0010' AND isCurrent"));
        Assert.Equal("integer", Scalar("SELECT typeof(weeklyHours) FROM branches LIMIT 1"));
        Assert.Equal("2024-07-01", Scalar("SELECT observedToExclusive FROM branch_history WHERE id = '0012'"));
        var merged = Assert.Single(index.History(path, "sample.branches", "0011"));
        Assert.Equal([first.ReleaseId, second.ReleaseId], merged.ReleaseIds);
        Assert.Equal(["BR-1", "BR-2"], merged.Evidence.Select(e => e.SourceId));
        Assert.Equal(First.From, merged.ObservedFrom);
        Assert.Null(merged.ObservedToExclusive);
        Assert.True(merged.IsCurrent);
        Assert.Empty(index.History(path, "other", "0011"));

        var original = Wire.Element(observations.Where(o => o.Id == "0010"));
        var restored = Wire.Element(index.History(path, "sample.branches", "0010"));
        Assert.True(JsonElement.DeepEquals(original, restored));
    }

    [Fact]
    public void FiltersAreLiteralAndPaginationUsesStableIds()
    {
        var snapshot = Fixture(branches, Second, "branches/BR-2.csv");
        index.Build(path, [snapshot], []);
        DataRecord[] Search(string? q = null, string key = "weeklyHours", string value = "35") =>
            index.Search(path, snapshot.ReleaseId, new SearchQuery(q, Filters: new Dictionary<string, string>
            {
                [key] = value
            }), 0);
        Assert.Equal("0010", Assert.Single(Search("aCaCiA")).Id);
        Assert.Equal("0013", Assert.Single(Search(key: "branchCode", value: "0013")).Id);
        Assert.Empty(Search(key: "branchCode", value: "13"));
        Assert.Empty(Search(value: "35' OR 1=1 --"));
        Assert.Empty(Search(key: "name' OR 1=1 --"));
        Assert.Empty(Search("%"));
        Assert.Null(index.Get(path, snapshot.ReleaseId, "' OR 1=1 --"));
        Assert.Equal("0011", Assert.Single(index.Search(path, snapshot.ReleaseId, new(Limit: 1), 1)).Id);
        Assert.Throws<OperationCanceledException>(() => index.Search(path, snapshot.ReleaseId, new(), 0, new(true)));
    }

    [Fact]
    public void FlatProjectionAndInclusiveDisjointRangesMatchSource()
    {
        var adapter = new OpenDepreciationDataset(sample: true);
        var snapshot = Fixture(adapter, new("SIM-2", new(2022, 7, 1), "fixture:SIM-2", "html"), "ato/SIM-2.html");
        index.Build(path, [snapshot], History.Build([snapshot], Now));
        DataRecord[] Find(string code) => index.Search(path, snapshot.ReleaseId,
            new SearchQuery("Portable", "effectiveLife",
                Filters: new Dictionary<string, string> { ["industry"] = code, ["table"] = "A" }), 0);
        var bench = Assert.Single(Find("01110"));
        foreach (var code in new[] { "01115", "01119", "08100" })
            Assert.Equal(bench.Id, Assert.Single(Find(code)).Id);
        foreach (var code in new[] { "01109", "01120", "1110", "011100", "0111b", "01115\0suffix" })
            Assert.Empty(Find(code));
        Assert.Equal(8L, Scalar("SELECT yearsNumerator FROM effective_lives WHERE label = 'Portable' AND parentPath = 'Finishing benches'"));
        Assert.Equal("40/3", Scalar("SELECT yearsNumerator || '/' || yearsDenominator FROM effective_life_history WHERE label = 'Fixed' AND reviewed AND cappedLifeAvailable"));
        Assert.Equal(2L, Scalar("SELECT count(*) FROM code_ranges JOIN effective_lives USING(releaseId, id) WHERE label = 'Fixed'"));
        Assert.Equal(1L, Scalar("SELECT count(*) FROM cross_references"));
        Assert.True(JsonElement.DeepEquals(Wire.Element(bench), Wire.Element(snapshot.Records.Single(row => row.Id == bench.Id))));
    }

    [Fact]
    public void FailureDiscardsOnlyTheNewDatabase()
    {
        var snapshot = Fixture(branches, First, "branches/BR-1.csv");
        var duplicate = snapshot with { Records = [.. snapshot.Records, snapshot.Records[0]] };
        Assert.Throws<SqliteException>(() => index.Build(path, [duplicate], []));
        Assert.False(File.Exists(path));
        index.Build(path, [snapshot], []);
        Assert.Throws<IOException>(() => index.Build(path, [], []));
        Assert.Equal(3L, Scalar("SELECT count(*) FROM branches"));
    }

    [Theory]
    [InlineData("x; DROP TABLE records; --")]
    [InlineData("id")]
    [InlineData("ReleaseId")]
    [InlineData("not a field")]
    public void InvalidProjectionNamesCannotEnterDdl(string name)
    {
        var definition = branches.Definition.Types[0];
        definition.Columns[0] = new(name);
        Assert.Throws<InvalidDataException>(() => index.Build(path, [new("test", First, branches, [], true)], []));
        Assert.False(File.Exists(path));
    }
}

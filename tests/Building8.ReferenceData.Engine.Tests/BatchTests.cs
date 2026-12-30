using System.Text;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.Storage.Sqlite;
using SampleBranches;

namespace Building8.ReferenceData.Engine.Tests;

/// <summary>Exercises atomic backfill from synthetic annual snapshots in an isolated store.</summary>
public sealed class BatchTests : IDisposable
{
    private const string Dataset = "sample.branches";
    private const string Rows = "0010,North,35\n0011,West,40\n0012,South,45";
    private readonly string root = Directory.CreateTempSubdirectory("batch-").FullName;
    private readonly Catalogue store;

    public BatchTests() => store = new(root, new SqliteIndex(), [new BranchDataset()]);

    public void Dispose() => Directory.Delete(root, true);

    private StageResult Stage(int year, string rows = Rows, string? previous = null, int? end = null)
    {
        var edition = new SourceEdition($"BR-{year}", new(year, 1, 1), $"BR-{year}.csv", "csv",
            end.HasValue ? new DateOnly(end.Value, 1, 1) : null);
        var bytes = Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n" + rows);
        var item = store.Stage(Dataset, edition, bytes, "Synthetic", supersedes: previous,
            reason: previous == null ? null : "Correct branch name");
        Assert.True(item.Quality.Accepted);
        return item;
    }

    [Fact]
    public void BackfillBuildsOneRevisionAndPreservesEverySupportingEdition()
    {
        var ids = Enumerable.Range(1994, 32).Select(year => Stage(year).ReleaseId!).ToArray();
        var previous = store.Promote(ids[^1]);
        var latest = Assert.Single(store.Read().Catalogue.Releases);
        var revision = store.PromoteBatch([.. ids.Reverse(), ids[0]]);

        Assert.NotEqual(previous, revision);
        Assert.Equal(32, store.Read().Catalogue.Releases.Length);
        Assert.Equal(latest.VerifiedAt, store.Read().Catalogue.Releases.Single(a => a.ReleaseId == latest.ReleaseId).VerifiedAt);
        Assert.Single(store.Read(previous).Catalogue.Releases);
        Assert.Equal(revision, store.PromoteBatch(ids));
        Assert.Equal(2, Directory.GetDirectories(Path.Combine(root, "catalogues")).Length);
        var period = Assert.Single(store.Index.History(store.Read().Database, Dataset, "0010"));
        Assert.Equal(new DateOnly(1994, 1, 1), period.ObservedFrom);
        Assert.Null(period.ObservedToExclusive);
        Assert.Equal(ids, period.ReleaseIds);
        Assert.Equal(Enumerable.Range(1994, 32).Select(y => $"BR-{y}"), period.Evidence.Select(e => e.SourceId));
    }

    [Fact]
    public void ACorruptCandidateCannotActivateAnEarlierMemberOfTheBatch()
    {
        var active = store.Promote(Stage(2003).ReleaseId!);
        var first = Stage(2001);
        var second = Stage(2002);
        var file = Path.Combine(second.Directory, "records.ndjson");
        var original = File.ReadAllBytes(file);
        File.AppendAllText(file, "bad");
        string[] ids = [first.ReleaseId!, second.ReleaseId!];
        Assert.Throws<InvalidDataException>(() => store.PromoteBatch(ids));
        Assert.Equal(active, store.Read().Id);
        Assert.True(Directory.Exists(first.Directory));
        File.WriteAllBytes(file, original);
        Assert.NotEqual(active, store.PromoteBatch(ids));
        Assert.Equal(3, store.Read().Catalogue.Releases.Length);
    }

    [Fact]
    public void OverlapVolumeAndDuplicateEditionFailuresLeaveTheSelectionAlone()
    {
        var active = store.Promote(Stage(2003).ReleaseId!);
        var first = Stage(2001);
        var alternative = Stage(2001, Rows.Replace("North", "East"));
        var overlap = Stage(2002, end: 2004);
        var partial = Stage(2002, "0010,North,35");
        foreach (var invalid in new[] { alternative, overlap, partial })
        {
            Assert.Throws<InvalidDataException>(() => store.PromoteBatch([first.ReleaseId!, invalid.ReleaseId!]));
            Assert.Equal(active, store.Read().Id);
            Assert.True(Directory.Exists(first.Directory));
            Assert.True(Directory.Exists(invalid.Directory));
        }
        Assert.Single(Directory.GetDirectories(Path.Combine(root, "catalogues")));
    }

    [Fact]
    public void BatchCorrectionRequiresTheSelectedPredecessorAndKeepsItAddressable()
    {
        var first = Stage(2001);
        var active = store.Promote(first.ReleaseId!);
        var replacement = Rows.Replace("North", "East");
        var second = Stage(2002, replacement);
        var unlinked = Stage(2001, replacement);
        Assert.Throws<InvalidDataException>(() => store.PromoteBatch([second.ReleaseId!, unlinked.ReleaseId!]));
        Assert.Equal(active, store.Read().Id);
        var corrected = Stage(2001, replacement, first.ReleaseId);
        store.PromoteBatch([second.ReleaseId!, corrected.ReleaseId!]);
        var current = store.Read();
        Assert.Equal("North", store.Index.Get(current.Database, first.ReleaseId!, "0010")!.Label);
        var period = Assert.Single(store.Index.History(current.Database, Dataset, "0010"));
        Assert.Equal("East", period.Record.Label);
        Assert.Equal([corrected.ReleaseId!, second.ReleaseId!], period.ReleaseIds);
    }

    [Fact]
    public void EmptyOrCancelledBatchCannotCreateACatalogue()
    {
        var first = Stage(2001);
        Assert.Throws<ArgumentException>(() => store.PromoteBatch([]));
        Assert.Throws<OperationCanceledException>(() => store.PromoteBatch([first.ReleaseId!], new(true)));
        Assert.False(File.Exists(Path.Combine(root, "current.json")));
        Assert.True(Directory.Exists(first.Directory));
    }

    [Fact]
    public void DistantComparisonsRetainUnmatchedRecordsAndBoundSuggestionsByType()
    {
        var adapter = new BranchDataset();
        DataRecord Row(string id, string label, string note = "", string type = "branch") =>
            new(Dataset, type, 1, id, label, Wire.Element(new { note }), []);
        var before = new Snapshot("a", new("BR-A", new(2001, 1, 1), "a.csv", "csv"), adapter,
            [Row("old", "North-West")], true);
        var after = new Snapshot("b", new("BR-B", new(2025, 1, 1), "b.csv", "csv"), adapter,
            [
                Row("wrong", "North-West", type: "region"), Row("unrelated", "South"),
                Row("label", "NORTH-WEST"), Row("note", "East", "formerly north-west"),
                .. Enumerable.Range(1, 12).Select(i => Row($"area-{i}", $"North district {i}"))
            ], true);

        var comparison = Changes.Compare(before, after);
        var absent = Assert.Single(comparison.Changes, c => c.Kind == "absent");
        Assert.Equal(["label", "note", .. Enumerable.Range(1, 8).Select(i => $"area-{i}")], absent.ReviewCandidates);
        Assert.Equal(after.Records.Length, comparison.Changes.Count(c => c.Kind == "added"));
    }
}

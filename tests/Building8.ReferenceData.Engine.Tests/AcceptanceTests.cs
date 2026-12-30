using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.OpenDepreciation;
using Building8.ReferenceData.Storage.Sqlite;
using SampleBranches;

namespace Building8.ReferenceData.Engine.Tests;

public sealed class AcceptanceTests : IDisposable
{
    const string Life = "sample.effective-life";
    const string Branch = "sample.branches";
    private readonly string root = Directory.CreateTempSubdirectory("reference-").FullName;
    private readonly Catalogue store;
    private readonly Queries queries;

    private static readonly string Fixtures = Path.GetFullPath("../../../../../tests/Fixtures", AppContext.BaseDirectory);
    private static readonly JsonElement[] Cases = JsonSerializer.Deserialize<JsonElement>(
        File.ReadAllBytes(Path.Combine(Fixtures, "cases.json"))).GetProperty("datasets").EnumerateArray().ToArray();

    public AcceptanceTests()
    {
        store = Local(root);
        queries = new(store);
    }

    private static Catalogue Local(string path) => new(path, new SqliteIndex(), [new OpenDepreciationDataset(true), new BranchDataset()]);
    public void Dispose() => Directory.Delete(root, true);

    private sealed class TestClock(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;
        public override DateTimeOffset GetUtcNow() => Now;
    }

    // Exercise the production freshness guard with invented data, never a live publication.
    private sealed class DatedDirectory : IReferenceDataset
    {
        private readonly BranchDataset sample = new();
        public DatasetDefinition Definition => sample.Definition with { Synthetic = false, TimeZone = "Australia/Sydney" };
        public ParseResult Parse(SourceEdition edition, byte[] bytes, CancellationToken cancellationToken = default) =>
            sample.Parse(edition, bytes, cancellationToken);
        public IReadOnlyDictionary<string, string?> Project(DataRecord record) => sample.Project(record);
        public IEnumerable<Facet> Facets(DataRecord record) => sample.Facets(record);
        public string SearchText(DataRecord record) => sample.SearchText(record);
    }

    [Fact]
    public void StricterPolicyUsesDatasetMidnightAndPreservesPinnedReads()
    {
        var clock = new TestClock(new(2025, 1, 1, 12, 59, 0, TimeSpan.Zero));
        var catalogue = new Catalogue(root, new SqliteIndex(), [new DatedDirectory()], clock);
        var release = catalogue.Stage(Branch, new("D1", new(2024, 1, 1), "directory.csv", "csv"),
            "branchCode,name,weeklyHours\n0010,Acacia,35"u8.ToArray(), "Test only", clock.Now).ReleaseId!;
        catalogue.Promote(release);
        var strict = new Queries(catalogue, new QueryPolicy(maximumVerificationAgeDays: 0));
        var normal = new Queries(catalogue);
        strict.SearchRecords(Branch, new());
        clock.Now = clock.Now.AddMinutes(1);
        Assert.Equal(422, Assert.Throws<QueryException>(() => strict.SearchRecords(Branch, new())).Status);
        var pinned = Wire.Element(strict.SearchRecords(Branch, new(Release: release)));
        Assert.True(pinned.GetProperty("coverage")[0].GetProperty("stale").GetBoolean());
        strict.SearchRecords(Branch, new(AsOf: "2025-01-02"));
        clock.Now = clock.Now.AddDays(29);
        normal.SearchRecords(Branch, new());
        clock.Now = clock.Now.AddDays(1);
        Assert.Equal(422, Assert.Throws<QueryException>(() => normal.SearchRecords(Branch, new())).Status);
    }

    [Theory]
    [InlineData(-1, 1)]
    [InlineData(31, 1)]
    [InlineData(30, 0)]
    [InlineData(0, 121)]
    public void ReadPolicyRejectsUnsafeLimits(int age, int wait) =>
        Assert.Throws<ArgumentOutOfRangeException>(() => new QueryPolicy(age, wait));

    /// <summary>Exercises the Windows directory lock caused by a reader without delete sharing.</summary>
    [Fact]
    public void RenameSucceedsAfterAReaderReleasesTheStagedFile()
    {
        var staging = Directory.CreateDirectory(Path.Combine(root, "staging")).FullName;
        var destination = Path.Combine(root, "approved");
        var file = Path.Combine(staging, "sample.txt");
        File.WriteAllText(file, "verified");
        var first = true;
        Files.Rename(() =>
        {
            // Release the handle when the first move returns or throws, without timing a background task.
            using var reader = first ? File.OpenRead(file) : null;
            first = false;
            Directory.Move(staging, destination);
        });
        Assert.False(Directory.Exists(staging));
        Assert.Equal("verified", File.ReadAllText(Path.Combine(destination, "sample.txt")));
    }

    /// <summary>Unrelated I/O failures must reach the caller immediately.</summary>
    [Fact]
    public void RenameDoesNotRetryMissingDirectories()
    {
        var attempts = 0;
        Assert.Throws<DirectoryNotFoundException>(() => Files.Rename(() =>
        {
            attempts++;
            throw new DirectoryNotFoundException();
        }));
        Assert.Equal(1, attempts);
    }

    private StageResult Stage(int group, int index)
    {
        var item = Cases[group].GetProperty("editions")[index];
        var path = item.GetProperty("file").GetString()!;
        return store.Stage(Cases[group].GetProperty("dataset").GetString()!,
            new(item.GetProperty("sourceId").GetString()!, DateOnly.FromDateTime(item.GetProperty("from").GetDateTime()), path, Path.GetExtension(path)[1..]),
            File.ReadAllBytes(Path.Combine(Fixtures, path)), "Synthetic");
    }

    private string Approve(int group, int index)
    {
        var result = Stage(group, index);
        Assert.True(result.Quality.Accepted);
        return store.Promote(result.ReleaseId!);
    }

    private Snapshot Snapshot(string source) => store.Load(store.Read().Catalogue.Releases.Single(
        x => x.Descriptor.Source.SourceId == source && x.Selected));

    [Fact]
    public void SuppliedCasesAndReplayMatchEverySnapshot()
    {
        for (int g = 0; g < Cases.Length; g++)
        {
            var dataset = Cases[g];
            int index = 0;
            foreach (var edition in dataset.GetProperty("editions").EnumerateArray())
            {
                var result = Stage(g, index++);
                if (edition.GetProperty("expected").GetString() == "blocked")
                {
                    Assert.False(result.Quality.Accepted);
                    Assert.Null(result.ReleaseId);
                    Assert.Contains(result.Quality.Diagnostics, x => x.Code == "missingTable" && x.Blocking);
                    continue;
                }
                Assert.True(result.Quality.Accepted);
                store.Promote(result.ReleaseId!);
                var snapshot = Snapshot(edition.GetProperty("sourceId").GetString()!);
                var records = snapshot.Records;
                if (g == 0)
                {
                    var counts = dataset.GetProperty("acceptedSnapshot");
                    var lives = records.Where(r => r.RecordType == "effectiveLife").ToArray();
                    Assert.Equal(counts.GetProperty("lifeEntries").GetInt32(), lives.Length);
                    foreach (var table in new[] { "A", "B" })
                        Assert.Equal(counts.GetProperty($"table{table}Entries").GetInt32(),
                            lives.Count(x => x.Data.GetProperty("table").GetString() == table));
                    Assert.Equal(counts.GetProperty("crossReferences").GetInt32(), records.Length - lives.Length);
                    Assert.False(records.Single(r => r.RecordType == "crossReference").Data.TryGetProperty("lifeYears", out _));
                    Assert.Equal(2, lives.Count(r => r.Label == "Portable"));
                    Assert.Equal(new[] { 4, 6 }, lives.Where(r => r.Label == "Status screens").Select(Numerator).Order());
                    var fixedRow = lives.Single(x => x.Label == "Fixed");
                    Assert.Equal(40, Numerator(fixedRow));
                    Assert.Equal(3, fixedRow.Data.GetProperty("lifeYears").GetProperty("denominator").GetInt32());
                    Assert.Equal(new[] { "*", "#" }, fixedRow.Data.GetProperty("markers").Deserialize<string[]>());
                }
                else
                {
                    Assert.Equal(3, records.Length);
                    Assert.Equal("Central, East", records.Single(x => x.Id == "0011").Label);
                }
            }
            foreach (var expected in dataset.GetProperty("comparisons").EnumerateArray())
            {
                var a = Snapshot(expected.GetProperty("from").GetString()!);
                var b = Snapshot(expected.GetProperty("to").GetString()!);
                var result = Changes.Compare(a, b);
                Assert.Equal(expected.GetProperty(g == 0 ? "lifeEntries" : "branches").Deserialize<Counts>(Wire.Json),
                    result.Counts[g == 0 ? "effectiveLife" : "branch"]);
                var file = Path.Combine(root, "increment.json");
                File.WriteAllBytes(file, JsonSerializer.SerializeToUtf8Bytes(result.Increment(), Wire.Json));
                var delta = JsonSerializer.Deserialize<Delta>(File.ReadAllBytes(file), Wire.Json)!;
                var replayed = Changes.Replay(Changes.Replay(a, delta), delta);
                Assert.Equal(b.ReleaseId, replayed.ReleaseId);
                Assert.Equal(b.Source, replayed.Source);
                foreach (var (actual, target) in replayed.Records.Zip(b.Records))
                {
                    Assert.Equal(target.Id, actual.Id);
                    Assert.Equal(target.Label, actual.Label);
                    Assert.True(JsonElement.DeepEquals(Wire.Element(target.Evidence), Wire.Element(actual.Evidence)));
                    Assert.True(JsonElement.DeepEquals(target.Data, actual.Data));
                }
                Assert.Equal(b.Records.Length, replayed.Records.Length);
                Assert.Throws<InvalidDataException>(() => Changes.Replay(a with { ReleaseId = "wrong" }, delta));
                foreach (var change in result.Changes.Where(c => c.Kind == "modified"))
                    Assert.Equal(new[] { "close", "open" }, delta.Actions.Where(x => x.Id == change.Id).Select(x => x.Action));
            }
        }
        Assert.Equal("0010", Wire.Element(queries.SearchRecords(Branch, new(Filters: new Dictionary<string,string>
            { ["weeklyHours"] = "35" }))).GetProperty("records")[0].GetProperty("id").GetString());
    }

    private static int Numerator(DataRecord r) => r.Data.GetProperty("lifeYears").GetProperty("numerator").GetInt32();

    [Fact]
    public void RetrievalAndAttributionRemainPinnedAcrossVerificationAndComparisonPages()
    {
        var source = new SourceEdition("first", new(2024, 1, 1), "demo.csv", "csv");
        var bytes = File.ReadAllBytes(Path.Combine(Fixtures, "fixtures/branches/BR-1.csv"));
        var retrieved = new DateTimeOffset(2024, 1, 2, 10, 30, 0, TimeSpan.FromHours(11));
        var id = store.Stage(Branch, source, bytes, "Original attribution", retrieved).ReleaseId!;
        store.Promote(id);
        Approve(1, 1);
        store.Reverify(id, source, bytes);
        var verified = store.Read().Catalogue.Releases.Single(r => r.ReleaseId == id).VerifiedAt;

        void CheckSource(JsonElement result)
        {
            Assert.Equal(id, result.GetProperty("releaseId").GetString());
            Assert.Equal("Original attribution", result.GetProperty("attribution").GetString());
            Assert.Equal(retrieved, result.GetProperty("retrievedAt").GetDateTimeOffset());
            Assert.Equal(verified, result.GetProperty("verifiedAt").GetDateTimeOffset());
        }

        var empty = Wire.Element(queries.SearchRecords(Branch, new("No match", AsOf: "2024-02-01")));
        Assert.Empty(empty.GetProperty("records").EnumerateArray());
        CheckSource(empty);
        Assert.Contains("without warranty", empty.GetProperty("disclaimer").GetString());
        var single = Wire.Element(queries.GetRecord(Branch, "0012", id));
        CheckSource(single);
        var history = Wire.Element(queries.GetRecordHistory(Branch, "0012"));
        CheckSource(Assert.Single(history.GetProperty("sources").EnumerateArray()));
        Assert.Equal(2, history.GetProperty("coverage").GetArrayLength());

        string? cursor = null;
        do
        {
            var page = Wire.Element(queries.CompareReleases(Branch, "first", "BR-2", limit: 1, cursor: cursor));
            var sources = page.GetProperty("sources").EnumerateArray().ToArray();
            Assert.Equal(2, sources.Length);
            CheckSource(Assert.Single(sources, s => s.GetProperty("releaseId").GetString() == id));
            Assert.Contains(sources, s => s.GetProperty("attribution").GetString() == "Synthetic");
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor != null);
    }

    [Fact]
    public void AChangedManifestCannotSupplyUnapprovedAttributionToIndexedResults()
    {
        Approve(1, 0);
        var id = store.Read().Catalogue.Releases.Single().ReleaseId;
        var dir = store.Release(id);
        var manifest = store.Validate(id);
        // Record reads need only the verified index and manifest, even after the first read.
        File.Delete(Path.Combine(dir, "records.ndjson"));
        Assert.Equal("Synthetic", Wire.Element(queries.GetRecord(Branch, "0010")).GetProperty("attribution").GetString());
        Files.Write(Path.Combine(dir, "manifest.json"), manifest with { Attribution = "Tampered" });
        Assert.Equal(503, Assert.Throws<QueryException>(() => queries.GetRecord(Branch, "0010")).Status);
        Assert.Equal(503, Assert.Throws<QueryException>(() => queries.SearchRecords(Branch, new())).Status);
        Assert.Equal(503, Assert.Throws<QueryException>(() => queries.GetRecordHistory(Branch, "0010")).Status);
    }

    [Fact]
    public void SourceAliasCannotShadowAnEarlierReleaseDigest()
    {
        Approve(1,0);
        var first = Snapshot("BR-1");
        var second = store.Stage(Branch, first.Source with { SourceId = first.ReleaseId, From = new(2024, 8, 1) },
            File.ReadAllBytes(Path.Combine(Fixtures, first.Source.Url)), "Synthetic");
        store.Promote(second.ReleaseId!);
        var pinned = Wire.Element(queries.GetRecord(Branch, "0010", first.ReleaseId));
        Assert.Equal("BR-1", pinned.GetProperty("source").GetProperty("sourceId").GetString());
        var dated = Wire.Element(queries.GetRecord(Branch, "0010", asOf: "2024-08-01"));
        Assert.Equal(second.ReleaseId, dated.GetProperty("releaseId").GetString());
    }

    [Fact]
    public async Task RefreshRejectsASelectionWithNoPreferredBuild()
    {
        var id = Approve(1,0);
        var current = store.Read().Catalogue;
        var invalid = current with { Releases = [current.Releases.Single() with { Selected = false }] };
        var bytes = JsonSerializer.SerializeToUtf8Bytes(invalid, Wire.Json);
        await Assert.ThrowsAsync<InvalidDataException>(() => store.InstallAsync(Wire.Digest(bytes),
            (key, destination, ct) => File.WriteAllBytesAsync(destination, bytes, ct), default));
        Assert.Equal(id, store.Read().Id);
    }

    [Fact]
    public void CorrectionCannotDiscardMostOfTheOriginalEdition()
    {
        var current = Approve(1,0);
        var original = Snapshot("BR-1");
        var partial = store.Stage(Branch, original.Source,
            Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n0010,Acacia,35"), "Synthetic",
            supersedes: original.ReleaseId, reason: "Update hours");

        var error = Assert.Throws<InvalidDataException>(() => store.Promote(partial.ReleaseId!));
        Assert.Contains("volume drop", error.Message);
        Assert.Equal(current, store.Read().Id);
        Assert.Equal(3, Snapshot("BR-1").Records.Length);
    }

    [Theory]
    [InlineData("branch.csv")]
    [InlineData("branch.excel.csv")]
    [InlineData("quality.json")]
    [InlineData("ledger.ndjson")]
    public void OmittingAnExportChecksumCannotBypassIntegrityChecks(string file)
    {
        var candidate = Stage(1,0);
        var manifest = store.Validate(candidate.ReleaseId!);
        Assert.True(manifest.Files.Remove(file));
        File.WriteAllBytes(Path.Combine(candidate.Directory, "manifest.json"),
            JsonSerializer.SerializeToUtf8Bytes(manifest, Wire.Json));
        Assert.Throws<InvalidDataException>(() => store.Promote(candidate.ReleaseId!));
        Assert.False(queries.Ready);
    }

    [Fact]
    public void CachedRevisionCannotHideAMissingCatalogueDescriptor()
    {
        Approve(1,0);
        var active = store.Read();
        Assert.True(queries.Ready);
        File.Delete(Path.Combine(Path.GetDirectoryName(active.Database)!, "catalogue.json"));
        Assert.False(queries.Ready);
    }

    [Fact]
    public void ReplayRejectsMetadataFromAnotherRecordOrDataset()
    {
        Approve(0,1);
        Approve(0,2);
        var start = Snapshot("SIM-2");
        Assert.False(Changes.Compare(start, start).Correction);
        var delta = Changes.Compare(start, Snapshot("SIM-3")).Increment();
        var metadata = delta.Metadata[0];
        var record = metadata.After!;
        foreach (var bad in new[] { record with { Id = "other" }, record with { Dataset = Branch } })
        {
            var invalid = delta with { Metadata = [metadata with { After = bad }] };
            Assert.Throws<InvalidDataException>(() => Changes.Replay(start, invalid));
        }
    }

    [Fact]
    public void OversizeVersionReturnsADiagnostic()
    {
        var adapter = new BranchDataset();
        var row = adapter.Parse(new("test", new(2020,1,1), "demo.csv", "csv"),
            Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n0010,Acacia,35")).Records.Single();
        var envelope = Wire.Element(new { row.Dataset, row.RecordType, schemaVersion = long.MaxValue,
            row.Id, row.Label, row.Data, row.Evidence });
        Assert.Contains(new Validation(adapter).Check(envelope), issue => issue.Code == "schema");
    }

    [Fact]
    public void ReverificationRequiresTheSameBytesAndPublisherMetadata()
    {
        var original = Approve(1, 0);
        var selected = Snapshot("BR-1");
        var bytes = File.ReadAllBytes(Path.Combine(Fixtures, selected.Source.Url));
        Assert.Throws<InvalidDataException>(() => store.Reverify(selected.ReleaseId, selected.Source, [0]));
        Assert.Throws<InvalidDataException>(() => store.Reverify(selected.ReleaseId,
            selected.Source with { From = new(2022,1,1) }, bytes));
        Assert.Equal(original, store.Read().Id);
        var old = store.Read().Catalogue.Releases.Single();
        store.Reverify(selected.ReleaseId, selected.Source, bytes);
        var current = store.Read().Catalogue.Releases.Single();
        Assert.Equal(old.ManifestSha256, current.ManifestSha256);
        Assert.True(current.VerifiedAt >= old.VerifiedAt);
    }

    [Fact]
    public void ReorderingAndReappearanceDoNotInventContinuity()
    {
        var first = Approve(1, 0);
        var source = Snapshot("BR-1");
        var rows = File.ReadAllLines(Path.Combine(Fixtures, source.Source.Url));
        var shuffled = Encoding.UTF8.GetBytes(string.Join("\n", rows.Take(1).Concat(rows.Skip(1).Reverse())));
        var candidate = store.Stage(Branch, source.Source with { From = new(2024, 8, 1), SourceId = "again" }, shuffled, "Synthetic");
        Approve(1, 1);
        store.Promote(candidate.ReleaseId!);
        var comparison = Changes.Compare(source, Snapshot("again"));
        Assert.Equal(3, comparison.Counts["branch"].Unchanged);
        Assert.Contains(comparison.Changes, c => c.Moved);
        var periods = Wire.Element(queries.GetRecordHistory(Branch, "0012")).GetProperty("history");
        Assert.Equal(2, periods.GetArrayLength());
        Assert.Equal("reappeared", periods[1].GetProperty("changeKind").GetString());
        Assert.Equal(first, store.Read(first).Id);
    }

    [Fact]
    public void BackfillHistoryAndIncompleteEditionPreserveEvidence()
    {
        Approve(0, 2);
        Approve(0, 0);
        var revision = Approve(0, 1);
        var bench = Snapshot("SIM-1").Records.Single(x => x.Label == "Portable" && Numerator(x) == 10);
        var changed = Changes.Compare(Snapshot("SIM-1"), Snapshot("SIM-2"));
        var modification = Assert.Single(changed.Changes, c => c.Kind == "modified");
        Assert.Equal(bench.Id, modification.Id);
        Assert.Contains("data.lifeYears.numerator", modification.Fields);
        Assert.Equal(8, Numerator(modification.After!));
        Assert.Contains(changed.Changes, x => x.Kind == "unchanged" && x.After!.Label == "Portable" && Numerator(x.After) == 7);
        var next = Changes.Compare(Snapshot("SIM-2"), Snapshot("SIM-3"));
        Assert.Empty(next.Increment().Actions);
        Assert.Contains(next.Changes, x => x.Id == bench.Id && x.Moved && x.Annotations.Contains("data.sourceDate.kind"));
        Assert.Contains(Changes.Compare(Snapshot("SIM-2"), Snapshot("SIM-3"), true).Changes,
            x => x.Id == bench.Id && x.Kind == "modified");
        var before = Wire.Element(queries.GetRecordHistory(Life, bench.Id));
        Assert.Null(Stage(0,3).ReleaseId);
        Assert.Equal(revision, store.Read().Id);
        Assert.True(JsonElement.DeepEquals(before, Wire.Element(queries.GetRecordHistory(Life, bench.Id))));
        var periods = before.GetProperty("history").Deserialize<Observation[]>(Wire.Json)!;
        Assert.Equal(2, periods.Length);
        Assert.Equal(new DateOnly(2021,7,1), periods[0].ObservedFrom);
        Assert.Equal(new DateOnly(2022,7,1), periods[0].ObservedToExclusive);
        Assert.Equal(periods[0].ObservedToExclusive, periods[1].ObservedFrom);
        Assert.True(periods[1].IsCurrent);
        Assert.Equal(2, periods[1].ReleaseIds.Length);
        Assert.Contains(periods[1].Evidence, e => e.SourceId == "SIM-3" && e.Locator.GetProperty("rowIndex").GetInt32() == 5);
        Assert.Equal("SIM-3", Wire.Element(queries.GetRecord(Life, bench.Id)).GetProperty("source").GetProperty("sourceId").GetString());
    }

    [Fact]
    public void ChecksumsBlockCorruptionAndIndexCanBeRebuiltFromReleases()
    {
        var first = Approve(0,0);
        var candidate = Stage(0,1);
        var repeat = Stage(0,1);
        Assert.Equal(candidate.ReleaseId, repeat.ReleaseId);
        var csv = Path.Combine(candidate.Directory, "effective-life.csv");
        var text = File.ReadAllBytes(csv);
        File.AppendAllText(csv, "bad");
        Assert.Throws<InvalidDataException>(() => store.Promote(candidate.ReleaseId!));
        Assert.Equal(first, store.Read().Id);
        File.WriteAllBytes(csv, text);
        var second = store.Promote(candidate.ReleaseId!);
        Assert.Equal(second, Approve(0,1));
        store.Rollback(first);
        Assert.Throws<QueryException>(() => queries.SearchRecords(Life, new(Release:"SIM-2")));
        store.Rollback(second);
        var original = Wire.Element(queries.SearchRecords(Life, new("Fixed"))).GetProperty("records");
        File.Delete(store.Read().Database);
        Assert.False(queries.Ready);
        Directory.Delete(Path.Combine(root, "private"), true);
        store.Reindex();
        Assert.True(JsonElement.DeepEquals(original, Wire.Element(queries.SearchRecords(Life, new("Fixed"))).GetProperty("records")));
    }

    [Fact]
    public async Task InterruptedRefreshAndRetryRetainTheLastGoodPointer()
    {
        var old = Approve(1,0);
        var remote = Local(Path.Combine(root, "remote"));
        var snapshot = Snapshot("BR-1");
        var data = remote.Stage(Branch, snapshot.Source, Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n0010,Other,21"), "Synthetic");
        var id = remote.Promote(data.ReleaseId!);
        Task Fetch(string key, string destination, CancellationToken ct)
        {
            File.Copy(Path.Combine(remote.Root,key), destination);
            return Task.CompletedTask;
        }
        await Assert.ThrowsAsync<IOException>(() => store.InstallAsync(id, (key,path,ct) =>
            key.EndsWith(".csv") ? throw new IOException("Disconnected") : Fetch(key,path,ct), default));
        Assert.Equal(old, store.Read().Id);
        var updated = await store.InstallAsync(id, Fetch, default);
        Assert.Equal(id, updated);
        Assert.NotEqual(old, updated);
        Assert.Equal("Other", Wire.Element(queries.GetRecord(Branch,"0010")).GetProperty("record").GetProperty("label").GetString());
    }

    [Fact]
    public void CorrectionsAndFormulaSafetyPreserveCanonicalData()
    {
        Approve(1,0);
        var first = Snapshot("BR-1");
        byte[] Bytes(string rows) => Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n" + rows);
        var bad = store.Stage(Branch, first.Source, Bytes("0010,A,2\n0010,B,3"), "Synthetic");
        Assert.False(bad.Quality.Accepted);
        var bytes = Bytes("0012,North,15\n0011,\"Central, East\",40\n0010,=1+1,30");
        var correction = store.Stage(Branch, first.Source, bytes, "Synthetic", supersedes: first.ReleaseId, reason: "Correct label");
        Assert.Contains("\"'=1+1\"", File.ReadAllText(Path.Combine(correction.Directory, "branch.excel.csv")));
        Assert.Contains("\"=1+1\"", File.ReadAllText(Path.Combine(correction.Directory, "branch.csv")));
        store.Promote(correction.ReleaseId!);
        var revised = Snapshot("BR-1");
        Assert.True(Changes.Compare(first, revised).Correction);
        Assert.Equal("Acacia", Wire.Element(queries.GetRecord(Branch,"0010",first.ReleaseId)).GetProperty("record").GetProperty("label").GetString());
        Assert.Equal("=1+1", Wire.Element(queries.GetRecord(Branch,"0010")).GetProperty("record").GetProperty("label").GetString());
        Assert.Single(Wire.Element(queries.GetRecordHistory(Branch,"0010")).GetProperty("history").EnumerateArray());
        Assert.False(store.Stage(Branch, first.Source, bytes, "Synthetic",
            mappings:[new("wrong", "0010", "0018", "stale")]).Quality.Accepted);
    }

    [Fact]
    public void CoverageGapsOverlapAndFutureDatesNeverResolveByImportOrder()
    {
        var bytes = Encoding.UTF8.GetBytes("branchCode,name,weeklyHours\n0010,Acacia,30");
        string Add(string name, int year, int? end = null)
        {
            var item = store.Stage(Branch, new(name, new(year,1,1), "demo.csv", "csv",
                end == null ? null : new DateOnly(end.Value,1,1)), bytes, "Synthetic");
            return store.Promote(item.ReleaseId!);
        }
        Add("first", 2020, 2021);
        Add("second", 2022);
        var revision = Add("future", 2099);
        Assert.Throws<InvalidDataException>(() => Add("overlap", 2020));
        Assert.Equal(revision, store.Read().Id);
        Assert.Equal(422, Assert.Throws<QueryException>(() => queries.SearchRecords(Branch,new(AsOf:"2021-07-01"))).Status);
        Assert.Equal(422, Assert.Throws<QueryException>(() => queries.SearchRecords(Branch,new(AsOf:"2019-01-01"))).Status);
        Assert.Equal("second", Wire.Element(queries.SearchRecords(Branch,new())).GetProperty("source").GetProperty("sourceId").GetString());
        Assert.Equal(2, Wire.Element(queries.GetRecordHistory(Branch,"0010")).GetProperty("history").GetArrayLength());
        Assert.False(new Queries(new Catalogue(root, new SqliteIndex(), [new OpenDepreciationDataset()])).Ready);
    }
}

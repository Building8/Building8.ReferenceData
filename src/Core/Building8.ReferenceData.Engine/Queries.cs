using System.Globalization;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

/// <summary>Controls read-time freshness and contention without changing approved release files.</summary>
public sealed class QueryPolicy
{
    /// <summary>Gets the maximum verification age in dataset-local calendar days for unpinned production reads.</summary>
    public int MaximumVerificationAgeDays { get; }

    /// <summary>Gets the maximum wait to enter a busy comparison, excluding the comparison itself.</summary>
    public TimeSpan ComparisonWait { get; }

    /// <summary>Creates an immutable policy shared by all requests to one reader.</summary>
    /// <param name="maximumVerificationAgeDays">Zero requires same-day verification. The safety ceiling is 30 days.</param>
    /// <param name="comparisonWaitSeconds">Seconds to wait for another comparison to finish, from 1 through 120.</param>
    /// <exception cref="ArgumentOutOfRangeException">A value is outside its supported range.</exception>
    public QueryPolicy(int maximumVerificationAgeDays = 30, int comparisonWaitSeconds = 10)
    {
        if (maximumVerificationAgeDays is < 0 or > 30)
            throw new ArgumentOutOfRangeException(nameof(maximumVerificationAgeDays), "Expected 0 to 30 days.");
        if (comparisonWaitSeconds is < 1 or > 120)
            throw new ArgumentOutOfRangeException(nameof(comparisonWaitSeconds), "Expected 1 to 120 seconds.");
        MaximumVerificationAgeDays = maximumVerificationAgeDays;
        ComparisonWait = TimeSpan.FromSeconds(comparisonWaitSeconds);
    }
}

/// <summary>Resolves read requests against one verified catalogue revision per call.</summary>
public sealed class Queries : IReferenceQueries
{
    private const string Api = "v1";
    private readonly Catalogue store;
    private readonly QueryPolicy policy;

    /// <summary>Creates a reader with the default freshness and comparison limits.</summary>
    /// <param name="store">Local catalogue with registered adapters and an index provider.</param>
    public Queries(Catalogue store) : this(store, new QueryPolicy()) { }

    /// <summary>Creates a reader with explicit operational limits.</summary>
    /// <param name="store">Local catalogue with registered adapters and an index provider.</param>
    /// <param name="policy">Read limits to apply for the lifetime of this reader.</param>
    public Queries(Catalogue store, QueryPolicy policy)
    {
        this.store = store ?? throw new ArgumentNullException(nameof(store));
        this.policy = policy ?? throw new ArgumentNullException(nameof(policy));
    }

    /// <inheritdoc/>
    public bool Ready
    {
        get
        {
            try { return store.Read().Catalogue.Releases.Length > 0; }
            catch (Exception e) when (e is IOException or InvalidDataException or QueryException or JsonException
                or UnauthorizedAccessException) { return false; }
        }
    }

    private sealed record Coverage(DateOnly From, DateOnly? ToExclusive, DateTimeOffset VerifiedAt,
        string ReleaseId, string SourceId, bool Stale);

    private Coverage[] Periods(Revision rev, string dataset)
    {
        var adapter = store.Adapter(dataset);
        var list = rev.Catalogue.Releases.Where(x => x.Selected && x.Descriptor.Dataset == dataset)
            .OrderBy(x => x.Descriptor.Source.From).ToArray();
        var today = History.LocalDate(adapter, store.Clock.GetUtcNow());
        return list.Select((x,i) => new Coverage(x.Descriptor.Source.From,
            History.End(x.Descriptor.Source, list.ElementAtOrDefault(i+1)?.Descriptor.Source),
            x.VerifiedAt, x.ReleaseId, x.Descriptor.Source.SourceId, !adapter.Definition.Synthetic &&
            today.DayNumber - History.LocalDate(adapter, x.VerifiedAt).DayNumber > policy.MaximumVerificationAgeDays)).ToArray();
    }

    private Approval Resolve(Revision rev, string dataset, string? release, string? asOf)
    {
        var adapter = store.Adapter(dataset);
        if (release != null && asOf != null) throw new QueryException("Specify release or asOf, never both.");
        if (release == null)
        {
            var day = History.LocalDate(adapter, store.Clock.GetUtcNow());
            if (asOf != null && !DateOnly.TryParseExact(asOf, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out day)) throw new QueryException("Expected ISO date yyyy-MM-dd.");
            var matches = Periods(rev, dataset).Where(p => p.From <= day &&
                (!p.ToExclusive.HasValue || day < p.ToExclusive)).ToArray();
            if (matches.Length != 1) throw new QueryException("No unambiguous verified coverage for that date.", 422);
            if (asOf == null && matches[0].Stale) throw new QueryException("Verification is stale. Pin a release or date.", 422);
            release = matches[0].ReleaseId;
        }
        // A publisher can use an arbitrary identifier. A selected source alias
        // must never shadow an immutable release link in the same dataset.
        var builds = rev.Catalogue.Releases.Where(x => x.Descriptor.Dataset == dataset);
        return builds.SingleOrDefault(x => x.ReleaseId == release)
            ?? builds.SingleOrDefault(x => x.Selected && x.Descriptor.Source.SourceId == release)
            ?? throw new QueryException("Release unavailable in this dataset.", 404);
    }

    private static string Link(string dataset, string id, string file) => $"/v1/datasets/{dataset}/releases/{id}/files/{file}";

    /// <inheritdoc/>
    public object ListDatasets()
    {
        var rev = store.Read();
        return new { apiVersion = Api, revision = rev.Id, datasets = rev.Catalogue.Releases.Select(r => r.Descriptor.Dataset)
            .Distinct().Order(StringComparer.Ordinal).Select(id =>
            {
                var definition = store.Adapter(id).Definition;
                return new { id, definition.Name, definition.Synthetic, coverage = Periods(rev, id) };
            }).ToArray() };
    }

    /// <inheritdoc/>
    public object DescribeDataset(string dataset)
    {
        var d = store.Adapter(dataset).Definition;
        var rev = store.Read();
        var coverage = Periods(rev, dataset);
        var latest = coverage.LastOrDefault()?.ReleaseId ?? throw new QueryException("Dataset has no releases.", 404);
        return new { apiVersion = Api, revision = rev.Id, dataset, d.Name, d.Synthetic, d.TimeZone, d.AdapterVersion,
            d.Filters, d.SearchFields, d.Identity, coverage, envelope = Link(dataset, latest, "record.schema.json"),
            recordTypes = d.Types.Select(t => new { t.RecordType, t.SchemaVersion,
                schema = Link(dataset, latest, $"{t.FileStem}.v{t.SchemaVersion}.schema.json") }) };
    }

    private Manifest ManifestFor(Approval item)
    {
        var path = Path.Combine(store.Release(item.ReleaseId), "manifest.json");
        // Read and verify the exact same bytes once per cited release. No export or private source is needed.
        var bytes = File.ReadAllBytes(path);
        if (Wire.Digest(bytes) != item.ManifestSha256) throw new QueryException("Manifest integrity failure.", 503);
        return JsonSerializer.Deserialize<Manifest>(bytes, Wire.Json)
            ?? throw new QueryException("Missing release manifest.", 503);
    }

    private object SourceFor(Approval item)
    {
        var manifest = ManifestFor(item);
        return new { item.ReleaseId, item.Descriptor.Source, item.Descriptor.SourceSha256,
            manifest.Attribution, manifest.RetrievedAt, item.VerifiedAt };
    }

    /// <inheritdoc/>
    public object ListReleases(string dataset)
    {
        var rev = store.Read();
        return new { apiVersion = Api, revision = rev.Id, dataset, store.Adapter(dataset).Disclaimer, coverage = Periods(rev, dataset),
            releases = rev.Catalogue.Releases.Where(x => x.Descriptor.Dataset == dataset)
                .OrderBy(x => x.Descriptor.Source.From).Select(x =>
                {
                    var d = x.Descriptor;
                    var manifest = ManifestFor(x);
                    return new { x.ReleaseId, x.Selected, x.VerifiedAt, d.Source, d.SourceSha256, d.Schemas,
                        d.Supersedes, d.Reason, d.AdapterVersion, d.Counts, manifest.Attribution, manifest.RetrievedAt, manifest.BuiltAt,
                        files = manifest.Files.Append(new("manifest.json", x.ManifestSha256)).Select(f =>
                            new { name = f.Key, sha256 = f.Value, url = Link(dataset, x.ReleaseId, f.Key) }) };
                }).ToArray() };
    }

    private sealed record Page(string Revision, string Key, int Offset, string ReleaseId);

    private (Revision Revision, Page? Page) Begin(string? cursor, string key, int limit)
    {
        if (limit is < 1 or > PageSize.Maximum) throw new QueryException($"Limit must be 1–{PageSize.Maximum}.");
        if (cursor == null) return (store.Read(), null);
        try
        {
            if (cursor.Length > 1024) throw new FormatException();
            var page = JsonSerializer.Deserialize<Page>(System.Buffers.Text.Base64Url.DecodeFromChars(cursor), Wire.Json);
            if (page == null || page.Key != key || page.Offset is < 1 or > 10_000_000 ||
                page.Revision == null || page.ReleaseId == null) throw new FormatException();
            return (store.Read(page.Revision), page);
        }
        catch (Exception ex) when (ex is FormatException or JsonException or IOException or ArgumentException or QueryException)
        { throw new QueryException("Invalid or expired cursor."); }
    }

    private static string Cursor(Page page) => System.Buffers.Text.Base64Url.EncodeToString(
        JsonSerializer.SerializeToUtf8Bytes(page, Wire.Json));

    /// <inheritdoc/>
    public object SearchRecords(string dataset, SearchQuery query, CancellationToken cancellationToken = default)
    {
        var d = store.Adapter(dataset).Definition;
        if (query.Q?.Length > 300 || query.Type != null && !d.Types.Any(t => t.RecordType == query.Type))
            throw new QueryException("Unsupported type or query too long.");
        if (query.Filters?.Any(f => !d.Filters.Contains(f.Key) || string.IsNullOrEmpty(f.Value) || f.Value.Length > 200) == true)
            throw new QueryException("Unknown or invalid filter.");
        var key = Files.HashJson(new { dataset, query.Q, query.Type, query.Release, query.AsOf,
            filters = (query.Filters ?? new Dictionary<string,string>()).OrderBy(f => f.Key, StringComparer.Ordinal) });
        var (rev, page) = Begin(query.Cursor, key, query.Limit);
        var item = page == null ? Resolve(rev, dataset, query.Release, query.AsOf) : Resolve(rev, dataset, page.ReleaseId, null);
        var offset = page?.Offset ?? 0;
        var rows = store.Index.Search(rev.Database, item.ReleaseId, query with { Limit = query.Limit + 1 }, offset, cancellationToken);
        var manifest = ManifestFor(item);
        return new { apiVersion = Api, dataset, revision = rev.Id, item.ReleaseId, item.Descriptor.Source,
            item.Descriptor.SourceSha256, manifest.Attribution, manifest.RetrievedAt, item.VerifiedAt, store.Adapter(dataset).Disclaimer,
            coverage = Periods(rev, dataset), records = rows.Take(query.Limit).ToArray(),
            nextCursor = rows.Length <= query.Limit ? null : Cursor(new(rev.Id, key, offset + query.Limit, item.ReleaseId)) };
    }

    /// <inheritdoc/>
    public object GetRecord(string dataset, string id, string? release = null, string? asOf = null)
    {
        var rev = store.Read();
        var item = Resolve(rev, dataset, release, asOf);
        var record = store.Index.Get(rev.Database, item.ReleaseId, id) ?? throw new QueryException("Unknown record.", 404);
        var manifest = ManifestFor(item);
        return new { apiVersion = Api, dataset, revision = rev.Id, item.ReleaseId, item.Descriptor.Source,
            item.Descriptor.SourceSha256, manifest.Attribution, manifest.RetrievedAt, item.VerifiedAt, store.Adapter(dataset).Disclaimer,
            coverage = Periods(rev, dataset), record };
    }

    /// <inheritdoc/>
    public object GetRecordHistory(string dataset, string id)
    {
        var rev = store.Read();
        var coverage = Periods(rev, dataset);
        var today = History.LocalDate(store.Adapter(dataset), store.Clock.GetUtcNow());
        var history = store.Index.History(rev.Database, dataset, id).Select(x => x with
        {
            IsCurrent = x.ObservedFrom <= today && (x.ObservedToExclusive == null || today < x.ObservedToExclusive)
                && coverage.Any(p => x.ReleaseIds.Contains(p.ReleaseId) && !p.Stale && p.From <= today &&
                    (p.ToExclusive == null || today < p.ToExclusive))
        }).ToArray();
        if (history.Length == 0) throw new QueryException("Unknown record.", 404);
        var contributing = history.SelectMany(x => x.ReleaseIds).ToHashSet(StringComparer.Ordinal);
        return new { apiVersion = Api, dataset, revision = rev.Id, id, coverage, store.Adapter(dataset).Disclaimer,
            sources = rev.Catalogue.Releases.Where(r => r.Selected && r.Descriptor.Dataset == dataset && contributing.Contains(r.ReleaseId))
                .Select(SourceFor).ToArray(), history };
    }

    private readonly SemaphoreSlim comparisonLock = new(1);
    private (string Key, Comparison Value)? previous;

    /// <summary>Computes or reuses the complete comparison for a pair of releases in a pinned revision.</summary>
    /// <param name="rev">Revision from which to resolve both selectors.</param>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="from">Base release ID or selected edition ID.</param>
    /// <param name="to">Target release ID or selected edition ID.</param>
    /// <param name="full">Treat annotation and source evidence differences as modifications.</param>
    /// <param name="token">Signals that waiting or comparison should stop.</param>
    /// <returns>All records and counts, suitable for a complete export.</returns>
    /// <exception cref="QueryException">A release is unavailable or the comparison worker is busy.</exception>
    public Comparison Compare(Revision rev, string dataset, string from, string to, bool full, CancellationToken token)
    {
        var a = Resolve(rev, dataset, from, null);
        var b = Resolve(rev, dataset, to, null);
        var key = $"{a.ReleaseId}/{b.ReleaseId}/{full}";
        if (!comparisonLock.Wait(policy.ComparisonWait, token)) throw new QueryException("Comparison busy.", 503);
        try
        {
            if (previous is { } entry && entry.Key == key) return entry.Value;
            var result = Changes.Compare(store.Load(a), store.Load(b), full, token);
            previous = (key, result);
            return result;
        }
        finally { comparisonLock.Release(); }
    }

    /// <inheritdoc/>
    public object CompareReleases(string dataset, string from, string to, bool full = false,
        int limit = PageSize.Default, string? cursor = null, CancellationToken cancellationToken = default)
    {
        var key = Files.HashJson(new { dataset, from, to, full });
        var (rev, page) = Begin(cursor, key, limit);
        var result = Compare(rev, dataset, from, to, full, cancellationToken);
        var offset = page?.Offset ?? 0;
        return new { apiVersion = Api, revision = rev.Id, dataset, result.From, result.To, result.Counts,
            result.Correction, result.Boundary, coverage = Periods(rev, dataset), store.Adapter(dataset).Disclaimer,
            sources = rev.Catalogue.Releases.Where(r => r.ReleaseId == result.From || r.ReleaseId == result.To)
                .Select(SourceFor).ToArray(),
            changes = result.Changes.Skip(offset).Take(limit).ToArray(),
            nextCursor = result.Changes.Length <= offset + limit ? null : Cursor(new(rev.Id, key, offset + limit, result.To)) };
    }

    /// <inheritdoc/>
    public Download GetFile(string dataset, string release, string file)
    {
        var item = Resolve(store.Read(), dataset, release, null);
        var manifest = ManifestFor(item);
        var hash = file == "manifest.json" ? item.ManifestSha256 : manifest.Files.GetValueOrDefault(file)
            ?? throw new QueryException("Unknown file.", 404);
        var path = Path.Combine(store.Release(item.ReleaseId), Files.SafeName(file));
        if (Files.Hash(path) != hash) throw new QueryException("File integrity failure.", 503);
        return new(path, Path.GetExtension(file) switch
        {
            ".csv" => "text/csv", ".ndjson" => "application/x-ndjson", ".json" => "application/json", _ => "text/plain"
        }, hash);
    }
}

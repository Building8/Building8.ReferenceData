using System.Globalization;
using System.Text.Json;
using Building8.ReferenceData;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.OpenDepreciation;

CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
using var stop = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) => { e.Cancel = true; stop.Cancel(); };
var token = stop.Token;
if (args.Length == 0 || args[0] is "help" or "--help")
{
    Console.WriteLine($"""
        Building8.ReferenceData
          Run from the solution root. Add --root DIR to override the catalogue directory.
          Production uses REFERENCE_ROOT (default {Composition.ProductionRoot}).
          Demo and --sample use REFERENCE_DEMO_ROOT (default {Composition.SampleRoot}).
          REFERENCE_MAX_AGE_DAYS can tighten verification. REFERENCE_COMPARISON_WAIT_SECONDS limits queue time.

        Try these commands in order, with the CLI executable or DLL before each line
          demo                                 Build and promote the complete sample sequence
          search --sample --release SIM-2 --q Fixed
          search --sample --dataset sample.branches --filter branchCode=0011
          status --sample                      Find the SQLite database

        Operators
          discover                              Review publisher metadata
          discover --history                    Inventory historical versions and document availability only
          history-sources                       List coverage and the required input filenames
          stage-history [--files DIR --downloaded YYYY-MM-DD]
                                                Prepare the full timeline for review without activating it
          promote-history --plan PATH           Activate a reviewed timeline in one revision
          import --source ID [--file PATH --downloaded YYYY-MM-DD] [--supersedes HASH --reason TEXT]
          import --dataset ID --descriptor PATH --file PATH --downloaded YYYY-MM-DD --notice PATH
          validate | promote --release HASH     Check a staged release or approve it
          reverify --release HASH               Recheck a selected official source online
          rollback --revision HASH              Select an earlier verified catalogue
          reindex | status

        Read and export
          datasets
          describe | releases --dataset ID
          search --dataset ID [--q TEXT] [--type TYPE] [--filter name=value] [--limit N --cursor TOKEN]
          get | history --dataset ID --id ID    Search and get take --asOf YYYY-MM-DD or --release ID
          compare --dataset ID --from ID --to ID [--full] [--out DIR]
          export --dataset ID --out DIR [--q TEXT] [--type TYPE] [--filter name=value] [--release ID | --asOf YYYY-MM-DD]

          Use an empty export directory. Compare with --out for the full comparison and incremental replay file.
          import accepts --mappings PATH for reviewed source-bound ID corrections.
          See docs/development/runbook.md for local instructions and docs/hosting/azure.md for Azure.
        """);
    return 0;
}
try
{
    var command = args[0];
    var options = new Dictionary<string,string>();
    var filters = new Dictionary<string,string>();
    for (int i = 1; i < args.Length; i++)
    {
        if (!args[i].StartsWith("--")) throw new ArgumentException("Expected --option.");
        var name = args[i][2..];
        var value = name is "sample" or "full" or "history" ? "true" :
            i + 1 < args.Length && !args[i+1].StartsWith("--") ? args[++i] : throw new ArgumentException($"Value required for --{name}.");
        if (name == "filter")
        {
            var parts = value.Split('=', 2);
            if (parts.Length != 2) throw new ArgumentException("Use --filter name=value.");
            filters.Add(parts[0], parts[1]);
        }
        else if (!options.TryAdd(name, value)) throw new ArgumentException($"Supply --{name} only once.");
    }
    string? Get(string key) => options.GetValueOrDefault(key);
    string Need(string key) => Get(key) ?? throw new ArgumentException($"Missing --{key}.");
    var sample = command == "demo" || Get("sample") != null;
    var root = Composition.ResolveRoot(Get("root"), sample, Environment.GetEnvironmentVariable);
    var store = Composition.Open(root, sample);
    var queries = new Queries(store, Composition.ReadPolicy(Environment.GetEnvironmentVariable));
    var dataset = Get("dataset") ?? (sample ? OpenDepreciationDataset.SampleId : OpenDepreciationDataset.ProductionId);
    var search = new SearchQuery(Get("q"), Get("type"), Get("release"), Get("asOf"), filters,
        Get("limit") is { } limit ? int.Parse(limit) : PageSize.Default, Get("cursor"));
    var full = Get("full") != null;
    var allowed = command switch
    {
        "demo" => "fixtures",
        "discover" => "history",
        "stage-history" => "files downloaded",
        "promote-history" => "plan",
        "import" => "dataset source file downloaded from supersedes reason mappings descriptor notice",
        "promote" or "validate" or "reverify" => "release",
        "rollback" => "revision",
        "search" => "dataset q type release asOf limit cursor",
        "export" => "dataset q type release asOf out",
        "get" => "dataset id release asOf",
        "history" => "dataset id",
        "describe" or "releases" => "dataset",
        "compare" => "dataset from to full limit cursor out",
        "blob-upload" => "container etag",
        "blob-refresh" => "container",
        _ => ""
    };
    var unexpected = options.Keys.Except(("root sample " + allowed).Split(' ')).FirstOrDefault();
    if (unexpected != null) throw new ArgumentException($"Unexpected --{unexpected} for {command}. See --help.");
    if (filters.Count != 0 && command is not ("search" or "export"))
        throw new ArgumentException("--filter works with search or export.");
    if (sample && command is "discover" or "reverify" or "blob-upload" or "blob-refresh"
        or "history-sources" or "stage-history" or "promote-history")
        throw new ArgumentException($"The {command} command requires a production catalogue. Omit --sample.");
    if (command == "compare" && Get("out") != null && (Get("limit") != null || Get("cursor") != null))
        throw new ArgumentException("File comparisons are complete. Omit --limit and --cursor when using --out.");
    object result = command switch
    {
        "demo" => Demo(),
        "discover" when Get("history") != null => await FederalRegister.InspectHistoryAsync(token),
        "discover" => await FederalRegister.DiscoverAsync(token),
        "history-sources" => HistoricalSchedules.AllEditions.Select(s => new
            { s.SourceId, s.From, s.ToExclusive, s.Url, files = HistoricalSchedules.FileNames(s.SourceId) }),
        "stage-history" => await StageHistory(),
        "promote-history" => PromoteHistory(),
        "import" => await Import(),
        "validate" => store.Validate(Need("release")),
        "reverify" when !sample => await Reverify(),
        "promote" => new { revision = store.Promote(Need("release"), token) },
        "rollback" => new { revision = store.Rollback(Need("revision")) },
        "reindex" => new { revision = store.Reindex(token) },
        "status" => store.Read(),
        "datasets" => queries.ListDatasets(),
        "describe" => queries.DescribeDataset(dataset),
        "releases" => queries.ListReleases(dataset),
        "search" => queries.SearchRecords(dataset, search, token),
        "get" => queries.GetRecord(dataset, Need("id"), search.Release, search.AsOf),
        "history" => queries.GetRecordHistory(dataset, Need("id")),
        "compare" when Get("out") != null => Diff(),
        "compare" => queries.CompareReleases(dataset, Need("from"), Need("to"), full, search.Limit, search.Cursor, token),
        "export" => Export(),
        "blob-upload" when !sample => new { etag = await Blob().Upload(store, Need("etag"), token) },
        "blob-refresh" when !sample => new { revision = await Blob().Refresh(store, null, token) },
        _ => throw new ArgumentException("Unsupported command or mode. See --help.")
    };
    Console.WriteLine(JsonSerializer.Serialize(result, Wire.Json));
    return result is StageResult { Quality.Accepted: false } ? 2 : 0;

    BlobCatalogue Blob() => new(Need("container"), Environment.GetEnvironmentVariable("BlobIdentityClientId"));

    object Demo()
    {
        var directory = Path.GetFullPath(Get("fixtures") ?? "tests/Fixtures");
        var plan = JsonSerializer.Deserialize<DemoPlan>(File.ReadAllBytes(Path.Combine(directory, "demo.json")), Wire.Json)!;
        var releases = new List<object>();
        foreach (var group in plan.Datasets)
        foreach (var item in group.Editions)
        {
            var source = new SourceEdition(item.SourceId, item.From, item.File, Path.GetExtension(item.File)[1..],
                CoverageEvidence: "Synthetic sequence in demo.json");
            var stage = store.Stage(group.Dataset, source, File.ReadAllBytes(Path.Combine(directory, item.File)),
                "Synthetic demonstration only. No government data.", cancellationToken: token);
            if (stage.ReleaseId == null) throw new InvalidDataException(JsonSerializer.Serialize(stage.Quality, Wire.Json));
            releases.Add(new { stage.ReleaseId, item.SourceId, revision = store.Promote(stage.ReleaseId, token) });
        }
        var final = store.Read();
        return new { revision = final.Id, final.Database, releases };
    }

    async Task<object> Reverify()
    {
        var id = Need("release");
        var manifest = store.Validate(id);
        var source = manifest.Descriptor.Source;
        var current = await HistoricalSchedules.FetchAsync(source.SourceId, Path.Combine(root, "private", "http"), token);
        return new { revision = store.Reverify(id, current.Edition, current.Bytes, token), source.SourceId };
    }

    async Task<object> StageHistory()
    {
        var files = Get("files");
        if ((files == null) != (Get("downloaded") == null))
            throw new ArgumentException("Supply both --files and --downloaded for local replay, or neither for live downloads.");
        var inputs = HistoricalSchedules.AllEditions;
        List<PlannedEdition> editions = [];
        foreach (var edition in inputs)
        {
            token.ThrowIfCancellationRequested();
            var id = edition.SourceId;
            Console.Error.WriteLine($"[{editions.Count + 1}/{inputs.Length}] {id} from {edition.From:yyyy-MM-dd}");
            var download = files == null
                ? await HistoricalSchedules.FetchAsync(id, Path.Combine(root, "private", "http"), token)
                : await HistoricalSchedules.ReadAsync(id, files, DownloadDate(), token);
            if (download.Edition != edition)
                throw new InvalidDataException($"Could not confirm the reviewed metadata for {id}. Check discovery before retrying.");
            var notice = FederalRegister.Attribution(download.Edition, download.DownloadedAt);
            var stage = store.Stage(dataset, download.Edition, download.Bytes, notice, download.DownloadedAt, cancellationToken: token);
            if (stage.ReleaseId == null)
            {
                var errors = stage.Quality.Diagnostics.Where(d => d.Blocking).Take(5).Select(d => d.Message);
                throw new InvalidDataException($"Blocked {id}. See {stage.Directory}. " + string.Join(" ", errors));
            }
            editions.Add(new(id, stage.ReleaseId, stage.Quality.Counts, stage.Quality.Diagnostics.Length));
        }
        string directory = Path.Combine(root, "private");
        string file = $"history-{Guid.NewGuid():N}.json";
        Save(directory, file, editions);
        return new { plan = Path.Combine(directory, file), editions };
    }

    object PromoteHistory()
    {
        var plan = JsonSerializer.Deserialize<PlannedEdition[]>(File.ReadAllBytes(Need("plan")), Wire.Json);
        var expected = HistoricalSchedules.AllEditions;
        if (plan == null || !plan.Select(p => p?.SourceId).SequenceEqual(expected.Select(e => e.SourceId)))
            throw new InvalidDataException("Expected the complete chronological plan from stage-history.");
        foreach (var (entry, edition) in plan.Zip(expected))
        {
            token.ThrowIfCancellationRequested();
            var release = store.Validate(entry.ReleaseId).Descriptor;
            if (release.Dataset != dataset || release.Synthetic || release.Source != edition ||
                release.ReviewDigest != store.Adapter(dataset).ReviewDigestFor(edition) ||
                entry.Counts == null || entry.Counts.Count != release.Counts.Count ||
                release.Counts.Any(p => entry.Counts.GetValueOrDefault(p.Key, -1) != p.Value))
                throw new InvalidDataException($"Stale or mismatched plan entry for {edition.SourceId}.");
        }
        return new { revision = store.PromoteBatch(plan.Select(p => p.ReleaseId), token), editions = plan.Length };
    }

    async Task<StageResult> Import()
    {
        var adapter = store.Adapter(dataset);
        var id = Get("descriptor") == null ? Need("source") : null;
        var file = Get("file");
        if (Get("descriptor") == null && Get("notice") != null)
            throw new ArgumentException("--notice requires an explicit --descriptor.");
        if (Get("descriptor") == null && !sample && (Get("from") != null || file == null && Get("downloaded") != null))
            throw new ArgumentException("Official imports supply coverage and retrieval dates. Use --downloaded only with --file.");
        if (sample && Get("descriptor") == null && Get("downloaded") != null)
            throw new ArgumentException("Synthetic file imports use --from for coverage. Omit --downloaded.");
        SourceEdition edition;
        byte[] bytes;
        DateTimeOffset fetched;
        string? notice = null;
        if (Get("descriptor") is string descriptor)
        {
            if (adapter is OpenDepreciationDataset && !sample)
                throw new ArgumentException("Use the reviewed --source ID for official data.");
            if (Get("source") != null || Get("from") != null)
                throw new ArgumentException("The descriptor already supplies source and coverage.");
            edition = JsonSerializer.Deserialize<SourceEdition>(await File.ReadAllBytesAsync(descriptor, token), Wire.Json)
                ?? throw new InvalidDataException("Missing source descriptor.");
            if (edition.From == default || !Path.GetExtension(Need("file")).Equals("." + edition.Format,
                StringComparison.OrdinalIgnoreCase)) throw new InvalidDataException("Check coverage and file format.");
            bytes = await File.ReadAllBytesAsync(Need("file"), token);
            fetched = DownloadDate();
            notice = await File.ReadAllTextAsync(Need("notice"), token);
            if (string.IsNullOrWhiteSpace(notice)) throw new InvalidDataException("Missing source notice.");
        }
        else if (sample)
        {
            var filePath = Need("file");
            edition = new(id!, DateOnly.ParseExact(Need("from"), "yyyy-MM-dd"), Path.GetFileName(filePath),
                Path.GetExtension(filePath)[1..], CoverageEvidence: "Synthetic local input");
            bytes = await File.ReadAllBytesAsync(filePath, token);
            fetched = DateTimeOffset.UtcNow;
        }
        else if (adapter is not OpenDepreciationDataset)
            throw new ArgumentException("Supply --descriptor and --file for this dataset.");
        else if (file != null)
        {
            edition = HistoricalSchedules.AllEditions.SingleOrDefault(e => e.SourceId == id)
                ?? throw new ArgumentException("Unknown official edition.");
            bytes = await File.ReadAllBytesAsync(file, token);
            fetched = DownloadDate();
        }
        else
        {
            var download = await HistoricalSchedules.FetchAsync(id!, Path.Combine(root, "private", "http"), token);
            (edition, bytes, fetched) = download;
        }
        var mappings = Get("mappings") is string path ? JsonSerializer.Deserialize<Mapping[]>(File.ReadAllBytes(path), Wire.Json) : null;
        return store.Stage(dataset, edition, bytes, notice ?? (sample ? "Synthetic demonstration only." :
            FederalRegister.Attribution(edition, fetched)), fetched, Get("supersedes"), Get("reason"), mappings, token);
    }

    DateTimeOffset DownloadDate() =>
        new(DateOnly.ParseExact(Need("downloaded"), "yyyy-MM-dd").ToDateTime(TimeOnly.MinValue), TimeSpan.Zero);

    string Output()
    {
        var output = Path.GetFullPath(Need("out"));
        if (Directory.Exists(output) && Directory.EnumerateFileSystemEntries(output).Any())
            throw new IOException("Choose a new or empty export directory.");
        return Directory.CreateDirectory(output).FullName;
    }

    object Diff()
    {
        var comparison = queries.Compare(store.Read(), dataset, Need("from"), Need("to"), full, token);
        var sources = new[] { comparison.From, comparison.To }.Distinct().Select(store.Validate).ToArray();
        var disclaimer = store.Adapter(dataset).Disclaimer;
        var dir = Output();
        WriteNotice(dir, sources, disclaimer);
        Save(dir, "comparison.json", comparison);
        Save(dir, "increment.json", comparison.Increment());
        return new { dir, comparison.From, comparison.To, comparison.Counts, disclaimer,
            sources = sources.Select(m => new { m.ReleaseId, m.Attribution, m.RetrievedAt }) };
    }

    static void WriteNotice(string directory, Manifest[] sources, string disclaimer)
    {
        var notices = sources.Select(m => $"{m.Descriptor.Source.SourceId} ({m.ReleaseId})\n{m.Attribution}");
        File.WriteAllText(Path.Combine(directory, "NOTICE.txt"), string.Join("\n\n", notices) + "\n\n" + disclaimer + "\n");
    }

    object Export()
    {
        var rows = new List<DataRecord>();
        var page = search with { Limit = PageSize.Maximum };
        JsonElement response;
        do
        {
            response = Wire.Element(queries.SearchRecords(dataset, page, token));
            rows.AddRange(response.GetProperty("records").Deserialize<DataRecord[]>(Wire.Json)!);
            page = page with { Cursor = response.GetProperty("nextCursor").GetString() };
        } while (page.Cursor != null);
        var release = response.GetProperty("releaseId").GetString()!;
        var manifest = store.Validate(release);
        var dir = Output();
        using (var writer = new StreamWriter(Path.Combine(dir, "records.ndjson")) { NewLine = "\n" })
            foreach (var row in rows) writer.WriteLine(JsonSerializer.Serialize(row, Wire.Json));
        var adapter = store.Adapter(dataset);
        foreach (var type in adapter.Definition.Types)
            foreach (var safe in new[] { false, true })
                FlatExport.Csv(Path.Combine(dir, type.FileStem + (safe ? ".excel.csv" : ".csv")), release,
                    manifest.Descriptor.Source, adapter, type, rows, safe);
        WriteNotice(dir, [manifest], adapter.Disclaimer);
        Save(dir, "selection.json", new { release, search, manifest.Attribution, manifest.RetrievedAt,
            verifiedAt = response.GetProperty("verifiedAt"), adapter.Disclaimer, count = rows.Count });
        return new { dir, release, count = rows.Count, manifest.Attribution, manifest.RetrievedAt, adapter.Disclaimer };
    }

    static void Save<T>(string dir, string name, T value)
    {
        using var output = File.Create(Path.Combine(dir, name));
        JsonSerializer.Serialize(output, value, Wire.Json);
    }
}
catch (Exception e)
{
    Console.Error.WriteLine(JsonSerializer.Serialize(new { error = e.Message }, Wire.Json));
    return 1;
}

internal sealed record DemoPlan(DemoGroup[] Datasets);
internal sealed record DemoGroup(string Dataset, DemoEdition[] Editions);
internal sealed record DemoEdition(string SourceId, string File, DateOnly From);
internal sealed record PlannedEdition(string SourceId, string ReleaseId, Dictionary<string,int> Counts, int Advisories);

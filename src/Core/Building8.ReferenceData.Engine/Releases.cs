using System.Text.Json.Serialization;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

/// <summary>Documents a reviewed one-to-one correction to an extracted key.</summary>
/// <param name="SourceSha256">Exact source digest for which the decision was reviewed.</param>
/// <param name="OriginalId">Stable key produced by the adapter.</param>
/// <param name="ReviewedId">Replacement key used for this release and its ledger.</param>
/// <param name="Reason">Human-readable justification for the identity decision.</param>
public sealed record Mapping(string SourceSha256, string OriginalId, string ReviewedId, string Reason);

/// <summary>Summarizes reconciliation and validation of a staged extraction.</summary>
/// <param name="Accepted">True when no blocking diagnostics remain. Promotion still checks the selection as a whole.</param>
/// <param name="Rows">Number of physical source rows recorded in the ledger.</param>
/// <param name="Classifications">Source row counts by classification, including rows that produce no records.</param>
/// <param name="Counts">Emitted record counts by type.</param>
/// <param name="Diagnostics">All blocking and advisory findings.</param>
public sealed record Quality(bool Accepted, int Rows, Dictionary<string,int> Classifications,
    Dictionary<string,int> Counts, Diagnostic[] Diagnostics);

/// <summary>Contains the deterministic inputs and content hashes used to derive a release ID.</summary>
/// <param name="Dataset">Registered dataset ID.</param>
/// <param name="Synthetic">True for an isolated demonstration dataset.</param>
/// <param name="Source">Publisher metadata with coverage and provenance.</param>
/// <param name="SourceSha256">Digest of original source bytes.</param>
/// <param name="AdapterVersion">Version of the rules used to extract and normalize records.</param>
/// <param name="Schemas">Payload schema version for each declared record type.</param>
/// <param name="SchemaDigest">Digest of the JSON array of schema file hashes ordered by filename.</param>
/// <param name="MappingDigest">Digest of the reviewed identity mapping file.</param>
/// <param name="ContentSha256">Digest of the canonical, sorted NDJSON records.</param>
/// <param name="Counts">Record totals by type.</param>
/// <param name="Supersedes">Prior release ID for a correction of the same source edition.</param>
/// <param name="Reason">Explanation of the correction when applicable.</param>
/// <param name="ReviewDigest">Optional adapter-supplied digest of reviewed extraction decisions.</param>
public sealed record Descriptor(string Dataset, bool Synthetic, SourceEdition Source, string SourceSha256,
    string AdapterVersion, Dictionary<string,int> Schemas, string SchemaDigest, string MappingDigest,
    string ContentSha256, Dictionary<string,int> Counts, string? Supersedes, string? Reason,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] string? ReviewDigest = null);

/// <summary>Describes a release and authenticates its files when verified against a trusted approval.</summary>
/// <param name="ReleaseId">Digest of the reproducible descriptor.</param>
/// <param name="Descriptor">Content inputs and policy versions, independent of machine paths and timestamps.</param>
/// <param name="Files">Checksums by exact export filename, excluding the manifest itself.</param>
/// <param name="Attribution">Source notice and any conditions for reuse.</param>
/// <param name="RetrievedAt">When the source document was obtained.</param>
/// <param name="BuiltAt">When this immutable directory was first assembled.</param>
public sealed record Manifest(string ReleaseId, Descriptor Descriptor, Dictionary<string,string> Files,
    string Attribution, DateTimeOffset RetrievedAt, DateTimeOffset BuiltAt);

/// <summary>Reports the outcome of a candidate import.</summary>
/// <param name="ReleaseId">Stable release ID, or null when validation blocked this extraction.</param>
/// <param name="Directory">Absolute path to the candidate, retained diagnostic files or an identical existing release.</param>
/// <param name="Quality">Findings available even when the candidate is blocked.</param>
public sealed record StageResult(string? ReleaseId, string Directory, Quality Quality);

public sealed partial class Catalogue
{
    /// <summary>Caches source bytes, parses and validates one edition, then writes a candidate without changing the active catalogue.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="source">Publisher metadata, provenance and coverage.</param>
    /// <param name="bytes">Complete, unmodified source document.</param>
    /// <param name="attribution">Source notice to accompany the exports.</param>
    /// <param name="retrievedAt">Retrieval instant, defaulting to the current UTC time.</param>
    /// <param name="supersedes">Selected release ID being corrected, if applicable.</param>
    /// <param name="reason">Explanation required for a correction.</param>
    /// <param name="mappings">Optional reviewed identity decisions bound to these exact source bytes.</param>
    /// <param name="cancellationToken">Signals that extraction and export should stop.</param>
    /// <returns>The quality report and directory. Only an accepted result carries a promotable ID.</returns>
    /// <exception cref="InvalidDataException">Cached source bytes or an existing immutable release failed verification.</exception>
    public StageResult Stage(string dataset, SourceEdition source, byte[] bytes, string attribution,
        DateTimeOffset? retrievedAt = null, string? supersedes = null, string? reason = null,
        Mapping[]? mappings = null, CancellationToken cancellationToken = default)
    {
        using var writer = Lock();
        var adapter = Adapter(dataset);
        if (File.Exists(Pointer)) ReadSelection();
        var definition = adapter.Definition;
        var hash = Wire.Digest(bytes);
        var retrieved = retrievedAt ?? DateTimeOffset.UtcNow;
        var cache = Directory.CreateDirectory(Path.Combine(Root, "private", hash)).FullName;
        string Local(string file) => Path.Combine(cache, file);
        if (!File.Exists(Local("original"))) File.WriteAllBytes(Local("original"), bytes);
        if (Files.Hash(Local("original")) != hash) throw new InvalidDataException("Damaged source cache.");
        Files.Write(Local($"{Guid.NewGuid():N}.json"), new { source, retrieved, hash });
        var parsed = adapter.Parse(source, bytes, cancellationToken);
        var diagnostics = parsed.Diagnostics.ToList();
        var rows = parsed.Records;
        mappings ??= [];
        var remap = new Dictionary<string,string>();
        foreach (var map in mappings)
        {
            if (map.SourceSha256 != hash || string.IsNullOrWhiteSpace(map.Reason) ||
                rows.Count(x => x.Id == map.OriginalId) != 1 || !remap.TryAdd(map.OriginalId, map.ReviewedId))
                diagnostics.Add(new("mapping", $"Unmatched, stale or ambiguous mapping {map.OriginalId}."));
        }
        string Map(string id) => remap.GetValueOrDefault(id, id);
        var records = rows.Select(r => r with { Id = Map(r.Id) }).OrderBy(x => x.RecordType, StringComparer.Ordinal)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray();
        diagnostics.AddRange(new Validation(adapter).Check(source, records));
        var counts = records.GroupBy(r => r.RecordType).ToDictionary(g => g.Key, g => g.Count());
        if (supersedes != null && string.IsNullOrWhiteSpace(reason))
            diagnostics.Add(new("correction", "A correction needs a reason."));
        var quality = new Quality(!diagnostics.Any(d => d.Blocking), parsed.Ledger.Length,
            parsed.Ledger.GroupBy(x => x.Classification).ToDictionary(g => g.Key, g => g.Count()),
            counts, [.. diagnostics]);
        var dir = Directory.CreateDirectory(Path.Combine(Root, "staging", Guid.NewGuid().ToString("N"))).FullName;
        string Output(string file) => Path.Combine(dir, Files.SafeName(file));
        Files.Write(Output("quality.json"), quality);
        Files.Lines(Output("ledger.ndjson"), parsed.Ledger.Select(l => l with { RecordIds = l.RecordIds.Select(Map).ToArray() }));
        Files.Lines(Output("records.ndjson"), records);
        Files.Write(Output("mappings.json"), mappings);
        if (!quality.Accepted) return new(null, dir, quality);

        File.WriteAllText(Output("record.schema.json"), Validation.EnvelopeSchema);
        foreach (var type in definition.Types)
            File.WriteAllText(Output($"{type.FileStem}.v{type.SchemaVersion}.schema.json"), type.Schema);
        var schemas = Directory.GetFiles(dir, "*.schema.json").Order(StringComparer.Ordinal).Select(Files.Hash).ToArray();
        var descriptor = new Descriptor(dataset, definition.Synthetic, source, hash, definition.AdapterVersion,
            definition.Types.ToDictionary(t => t.RecordType, t => t.SchemaVersion), Files.HashJson(schemas),
            Files.Hash(Output("mappings.json")), Files.Hash(Output("records.ndjson")), counts, supersedes, reason,
            adapter.ReviewDigestFor(source));
        var id = Files.HashJson(descriptor);
        var target = Candidate(id);
        var existing = Directory.Exists(Release(id)) ? Release(id) : target;
        if (Directory.Exists(existing))
        {
            Verify(existing, id);
            Directory.Delete(dir, true);
            return new(id, existing, quality);
        }

        foreach (var type in definition.Types)
        {
            cancellationToken.ThrowIfCancellationRequested();
            FlatExport.Csv(Output(type.FileStem + ".csv"), id, source, adapter, type, records);
            FlatExport.Csv(Output(type.FileStem + ".excel.csv"), id, source, adapter, type, records, true);
        }
        File.WriteAllText(Output("NOTICE.txt"), attribution + "\n\n" + adapter.Disclaimer + "\n");
        var hashes = Directory.GetFiles(dir).Order(StringComparer.Ordinal).ToDictionary(p => Path.GetFileName(p), Files.Hash);
        Files.Write(Output("manifest.json"), new Manifest(id, descriptor, hashes, attribution, retrieved, DateTimeOffset.UtcNow));
        Verify(dir, id);
        Files.Rename(() => Directory.Move(dir, target));
        return new(id, target, quality);
    }

    /// <summary>Verifies the identity, quality report, schema hashes and exported files of a candidate or release.</summary>
    /// <param name="id">Release digest assigned at staging.</param>
    /// <returns>The verified manifest.</returns>
    /// <exception cref="InvalidDataException">The release identity, quality gate or checksums are inconsistent.</exception>
    public Manifest Validate(string id) => Verify(Directory.Exists(Release(id)) ? Release(id) : Candidate(id), id);

    private static readonly string[] RequiredFiles =
        ["records.ndjson", "mappings.json", "record.schema.json", "quality.json", "ledger.ndjson", "NOTICE.txt"];

    internal Manifest Verify(string dir, string id)
    {
        var manifest = Files.Read<Manifest>(Path.Combine(dir, "manifest.json"));
        var descriptor = manifest.Descriptor;
        if (manifest.Files == null || RequiredFiles.Any(name => !manifest.Files.ContainsKey(name)))
            throw new InvalidDataException("Missing required release file checksum.");
        var schemas = manifest.Files.Keys.Where(name => name.EndsWith(".schema.json", StringComparison.Ordinal))
            .Order(StringComparer.Ordinal).ToArray();
        foreach (var schema in schemas.Where(name => name != "record.schema.json"))
        {
            // Derive required exports from the pinned schema filename, even after adapter upgrades.
            var split = schema.LastIndexOf(".v", StringComparison.Ordinal);
            if (split <= 0 || !manifest.Files.ContainsKey(schema[..split] + ".csv") ||
                !manifest.Files.ContainsKey(schema[..split] + ".excel.csv"))
                throw new InvalidDataException($"Missing CSV export checksums for {schema}.");
        }
        if (manifest.ReleaseId != id || id != Files.HashJson(descriptor) ||
            descriptor.Synthetic != Adapter(descriptor.Dataset).Definition.Synthetic ||
            manifest.Files["records.ndjson"] != descriptor.ContentSha256 ||
            manifest.Files["mappings.json"] != descriptor.MappingDigest ||
            Files.HashJson(schemas.Select(name => manifest.Files[name]).ToArray()) != descriptor.SchemaDigest ||
            !Files.Read<Quality>(Path.Combine(dir, "quality.json")).Accepted)
            throw new InvalidDataException("Release identity, schema or quality mismatch.");
        foreach (var (file, hash) in manifest.Files)
            if (Files.Hash(Path.Combine(dir, Files.SafeName(file))) != hash)
                throw new InvalidDataException($"Checksum mismatch for {file}.");
        return manifest;
    }
}

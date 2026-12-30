using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

/// <summary>Pins an approved release and its verification decision to one catalogue revision.</summary>
/// <param name="ReleaseId">Immutable release digest.</param>
/// <param name="ManifestSha256">Digest of the verified manifest, including its file checksums.</param>
/// <param name="Descriptor">Reproducible release metadata needed for selection.</param>
/// <param name="VerifiedAt">Time of approval or the most recent successful source check.</param>
/// <param name="Selected">True for the preferred extraction of a source edition.</param>
public sealed record Approval(string ReleaseId, string ManifestSha256, Descriptor Descriptor, DateTimeOffset VerifiedAt, bool Selected);

/// <summary>Describes a complete, versioned selection of releases and its rebuildable index.</summary>
/// <param name="CreatedAt">Timestamp used to evaluate observations when building this revision.</param>
/// <param name="IndexSha256">Expected digest of the index file.</param>
/// <param name="Releases">All approved builds visible in this revision, including earlier corrections.</param>
public sealed record Selection(DateTimeOffset CreatedAt, string IndexSha256, Approval[] Releases);

/// <summary>Binds a verified catalogue selection to its local database.</summary>
/// <param name="Id">SHA-256 of the serialized catalogue selection.</param>
/// <param name="Catalogue">Approved releases, index checksum and build timestamp.</param>
/// <param name="Database">Absolute path of the verified index file for this revision.</param>
public sealed record Revision(string Id, Selection Catalogue, string Database);

/// <summary>Stages immutable releases, manages catalogue revisions and supplies verified snapshots to readers.</summary>
/// <remarks>Use a separate root for synthetic data. Writes acquire an exclusive local lock and activate a revision only after its index passes verification.</remarks>
public sealed partial class Catalogue
{
    private readonly Dictionary<string,IReferenceDataset> adapters;
    internal ICatalogueIndex Index { get; }
    internal TimeProvider Clock { get; }

    /// <summary>Gets the absolute directory containing private inputs, staged candidates and published revisions.</summary>
    public string Root { get; }
    private string Pointer => Path.Combine(Root, "current.json");
    private string Candidate(string id) => Path.Combine(Root, "staging", Files.Key(id));
    internal string Release(string id) => Path.Combine(Root, "releases", Files.Key(id));
    private string Version(string revision) => Path.Combine(Root, "catalogues", Files.Key(revision));

    /// <summary>Configures a catalogue without creating files or requiring write access.</summary>
    /// <param name="root">Local store directory, resolved to an absolute path at construction.</param>
    /// <param name="index">Local provider used for index construction and lookup.</param>
    /// <param name="datasets">Explicitly registered adapters with unique dataset IDs.</param>
    /// <param name="clock">Optional clock for deterministic date resolution and approval times.</param>
    /// <exception cref="ArgumentException">No adapters were registered, IDs repeat, or synthetic and production adapters are mixed.</exception>
    public Catalogue(string root, ICatalogueIndex index, IEnumerable<IReferenceDataset> datasets, TimeProvider? clock = null)
    {
        Root = Path.GetFullPath(root);
        Index = index;
        Clock = clock ?? TimeProvider.System;
        adapters = datasets.ToDictionary(d => d.Definition.Id);
        if (adapters.Count == 0 || adapters.Values.Select(d => d.Definition.Synthetic).Distinct().Count() != 1)
            throw new ArgumentException("Register either synthetic or production adapters.");
    }

    /// <summary>Resolves the adapter registered for a dataset.</summary>
    /// <param name="id">Registered dataset ID.</param>
    /// <returns>The adapter used by this catalogue.</returns>
    /// <exception cref="QueryException">The dataset is unknown.</exception>
    public IReferenceDataset Adapter(string id) => adapters.TryGetValue(id, out var value)
        ? value : throw new QueryException("Unknown dataset.", 404);

    private FileStream Lock()
    {
        Directory.CreateDirectory(Root);
        return new FileStream(Path.Combine(Root, "writer.lock"), FileMode.OpenOrCreate, FileAccess.Write, FileShare.None);
    }

    private string CurrentId() => File.Exists(Pointer) ? Files.Read<string>(Pointer)
        : throw new QueryException("No active catalogue.", 503);

    private Selection ReadSelection(string? revision = null)
    {
        var id = revision ?? CurrentId();
        var path = Path.Combine(Version(id), "catalogue.json");
        if (Files.Hash(path) != id) throw new InvalidDataException("Catalogue checksum mismatch.");
        var selection = Files.Read<Selection>(path);
        VerifySelection(selection);
        return selection;
    }

    private void VerifySelection(Selection selection)
    {
        if (selection.Releases is not { Length: > 0 })
            throw new InvalidDataException("A catalogue needs at least one approved release.");
        var releases = new HashSet<string>();
        var preferred = new HashSet<(string, string)>();
        foreach (var item in selection.Releases)
        {
            if (item?.Descriptor?.Source == null || !releases.Add(item.ReleaseId) ||
                (item.Selected && !preferred.Add((item.Descriptor.Dataset, item.Descriptor.Source.SourceId))) ||
                Adapter(item.Descriptor.Dataset).Definition.Synthetic != item.Descriptor.Synthetic ||
                Files.HashJson(item.Descriptor) != item.ReleaseId)
                throw new InvalidDataException("Invalid catalogue membership.");
        }
        if (selection.Releases.Any(item => !preferred.Contains((item.Descriptor.Dataset, item.Descriptor.Source.SourceId))))
            throw new InvalidDataException("Each source edition needs one selected build.");
    }

    // Only cache a verified immutable revision. Each request resolves the pointer once.
    private readonly object gate = new();
    private Revision? cached;
    private (long Database, long Catalogue) lastWrite;

    /// <summary>Resolves a single revision and verifies its catalogue and serving index.</summary>
    /// <param name="revision">Specific revision digest, or null to read the active pointer.</param>
    /// <returns>A revision to retain for the duration of the request.</returns>
    /// <exception cref="QueryException">No active catalogue exists or the requested revision key is invalid.</exception>
    /// <exception cref="InvalidDataException">The catalogue or index failed integrity checks.</exception>
    public Revision Read(string? revision = null)
    {
        var id = revision ?? CurrentId();
        var db = Path.Combine(Version(id), "catalogue.sqlite");
        lock (gate)
        {
            var stamp = (File.GetLastWriteTimeUtc(db).Ticks,
                File.GetLastWriteTimeUtc(Path.Combine(Version(id), "catalogue.json")).Ticks);
            if (cached?.Id == id && lastWrite == stamp) return cached;
            var selection = ReadSelection(id);
            if (Files.Hash(db) != selection.IndexSha256) throw new InvalidDataException("Invalid serving index. Run reindex.");
            lastWrite = stamp;
            return cached = new(id, selection, db);
        }
    }

    /// <summary>Loads a complete release after checking the manifest against its approval and verifying exported bytes.</summary>
    /// <param name="approved">Approval from the chosen revision.</param>
    /// <returns>Records and source metadata bound to the registered adapter.</returns>
    /// <exception cref="InvalidDataException">The release or its checksums differ from the approved content.</exception>
    public Snapshot Load(Approval approved)
    {
        var id = approved.ReleaseId;
        var path = Release(id);
        if (Files.Hash(Path.Combine(path, "manifest.json")) != approved.ManifestSha256)
            throw new InvalidDataException("Manifest checksum mismatch.");
        var descriptor = Verify(path, id).Descriptor;
        return new(id, descriptor.Source, Adapter(descriptor.Dataset), Files.Records(path), approved.Selected);
    }

    /// <summary>Approves a complete candidate, rebuilds history and atomically switches the active revision.</summary>
    /// <param name="id">Release digest returned by <see cref="Stage"/>.</param>
    /// <param name="token">Signals cancellation before activation.</param>
    /// <returns>The activated revision ID, or the existing ID when this build is already selected.</returns>
    /// <exception cref="InvalidDataException">A checksum, quality gate, correction rule or coverage invariant failed.</exception>
    /// <exception cref="IOException">The store is unavailable for writing or another writer holds the lock.</exception>
    public string Promote(string id, CancellationToken token = default) => PromoteBatch([id], token);

    /// <summary>Validates multiple releases and activates one revision with a single index build.</summary>
    /// <param name="releaseIds">
    /// Staged release digests or already selected IDs, in any edition order. Repeated IDs are harmless.
    /// Supply at most one build per dataset and source edition. A correction must name the active predecessor.
    /// </param>
    /// <param name="token">Signals cancellation between releases and before activation.</param>
    /// <returns>The activated revision ID, or the existing ID if all releases were already selected.</returns>
    /// <remarks>
    /// One exclusive writer lock covers validation through activation. On failure the original pointer remains
    /// unchanged. Unselected release directories left by an interrupted build can be retried with the same IDs.
    /// </remarks>
    /// <exception cref="ArgumentException">The collection is empty.</exception>
    /// <exception cref="InvalidDataException">A release, correction or combined selection failed validation.</exception>
    /// <exception cref="IOException">A release is missing or the store is unavailable for writing.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested before activation.</exception>
    public string PromoteBatch(IEnumerable<string> releaseIds, CancellationToken token = default)
    {
        ArgumentNullException.ThrowIfNull(releaseIds);
        token.ThrowIfCancellationRequested();
        var ids = releaseIds.Distinct(StringComparer.Ordinal).ToArray();
        if (ids.Length == 0) throw new ArgumentException("Supply at least one release ID.", nameof(releaseIds));
        using var writer = Lock();
        var releases = File.Exists(Pointer) ? ReadSelection().Releases.ToList() : [];
        var originalCount = releases.Count;
        var approved = releases.ToDictionary(r => r.ReleaseId);
        var selected = new Dictionary<(string Dataset, string Source), int>();
        foreach (var (position, release) in releases.Index())
            if (release.Selected) selected.Add((release.Descriptor.Dataset, release.Descriptor.Source.SourceId), position);
        var requested = new HashSet<(string Dataset, string Source)>();
        var staged = new List<string>();
        var verifiedAt = Clock.GetUtcNow();
        foreach (var id in ids)
        {
            token.ThrowIfCancellationRequested();
            var descriptor = Validate(id).Descriptor;
            var key = (descriptor.Dataset, descriptor.Source.SourceId);
            if (!requested.Add(key))
                throw new InvalidDataException("A batch can select only one build of a source edition.");
            var fromStage = !Directory.Exists(Release(id));
            var sourceDir = fromStage ? Candidate(id) : Release(id);
            var hash = Files.Hash(Path.Combine(sourceDir, "manifest.json"));
            if (approved.TryGetValue(id, out var approval))
            {
                if (!approval.Selected) throw new InvalidDataException("Use rollback for an earlier correction.");
                if (fromStage || hash != approval.ManifestSha256)
                    throw new InvalidDataException("Approved manifest mismatch.");
                continue;
            }
            var previous = selected.TryGetValue(key, out var index) ? releases[index] : null;
            if (previous?.ReleaseId != descriptor.Supersedes || (previous != null &&
                (string.IsNullOrWhiteSpace(descriptor.Reason) || previous.Descriptor.Source.From != descriptor.Source.From)))
                throw new InvalidDataException("Correction must identify the selected predecessor and reason.");
            if (previous != null)
            {
                CheckVolume(previous.Descriptor, descriptor);
                releases[index] = previous with { Selected = false };
            }
            var records = Files.Records(sourceDir);
            var invalid = new Validation(Adapter(descriptor.Dataset)).Check(descriptor.Source, records).FirstOrDefault();
            var counts = records.CountBy(r => r.RecordType).ToDictionary();
            if (invalid != null || counts.Count != descriptor.Counts.Count ||
                counts.Any(c => descriptor.Counts.GetValueOrDefault(c.Key) != c.Value))
                throw new InvalidDataException(invalid?.Message ?? "Incorrect record type counts.");
            if (fromStage) staged.Add(id);
            releases.Add(new(id, hash, descriptor, verifiedAt, true));
        }
        token.ThrowIfCancellationRequested();
        return releases.Count == originalCount ? Read().Id : Replace([.. releases], token, staged: staged);
    }

    /// <summary>Recreates the serving index and observed intervals from verified release files.</summary>
    /// <param name="token">Signals cancellation before activation.</param>
    /// <returns>The replacement revision ID. Existing approval times are preserved.</returns>
    /// <exception cref="InvalidDataException">A required catalogue descriptor or approved release failed verification.</exception>
    public string Reindex(CancellationToken token = default)
    {
        using var writer = Lock();
        return Replace(ReadSelection().Releases, token);
    }

    /// <summary>Records a fresh verification only when the publisher metadata and bytes still match a selected release.</summary>
    /// <param name="id">Selected release digest.</param>
    /// <param name="edition">Newly verified source edition and coverage.</param>
    /// <param name="bytes">Original document bytes obtained during the check.</param>
    /// <param name="token">Signals cancellation before activation.</param>
    /// <returns>The updated revision ID. Published release contents stay unchanged.</returns>
    /// <exception cref="InvalidDataException">The release is unselected or the source metadata or content has changed.</exception>
    public string Reverify(string id, SourceEdition edition, byte[] bytes, CancellationToken token = default)
    {
        using var writer = Lock();
        var releases = ReadSelection().Releases;
        var index = Array.FindIndex(releases, r => r.Selected && r.ReleaseId == id);
        if (index < 0) throw new InvalidDataException("Only selected releases can be reverified.");
        var item = releases[index];
        if (item.Descriptor.Source != edition || item.Descriptor.SourceSha256 != Wire.Digest(bytes))
            throw new InvalidDataException("Publisher data changed. Stage and review a new candidate.");
        releases[index] = item with { VerifiedAt = Clock.GetUtcNow() };
        return Replace(releases, token);
    }

    /// <summary>Verifies a retained revision and restores its selection without rewriting releases.</summary>
    /// <param name="revision">Digest of the revision to reactivate.</param>
    /// <returns>The restored revision ID.</returns>
    /// <exception cref="InvalidDataException">The selection, index or an approved release failed verification.</exception>
    public string Rollback(string revision)
    {
        using var writer = Lock();
        var target = Read(revision);
        foreach (var item in target.Catalogue.Releases) Load(item);
        Files.Write(Pointer, target.Id);
        return target.Id;
    }

    private static void CheckVolume(Descriptor prior, Descriptor next)
    {
        foreach (var (type, count) in prior.Counts)
            if (next.Counts.GetValueOrDefault(type) * 2L < count)
                throw new InvalidDataException($"Major volume drop in {type}. Review before promotion.");
    }

    private string Replace(Approval[] releases, CancellationToken token, DateTimeOffset? createdAt = null,
        List<string>? staged = null)
    {
        token.ThrowIfCancellationRequested();
        foreach (var group in releases.Where(x => x.Selected).GroupBy(x => x.Descriptor.Dataset))
        {
            Approval? prior = null;
            foreach (var release in group.OrderBy(x => x.Descriptor.Source.From))
            {
                if (prior != null)
                {
                    CheckVolume(prior.Descriptor, release.Descriptor);
                    var end = History.End(prior.Descriptor.Source, release.Descriptor.Source);
                    if (end <= prior.Descriptor.Source.From)
                        throw new InvalidDataException("Ambiguous or empty source coverage.");
                }
                prior = release;
            }
        }
        // No candidate leaves staging until every release and its neighbours pass preflight.
        if (staged is { Count: > 0 })
        {
            Directory.CreateDirectory(Path.Combine(Root, "releases"));
            foreach (var id in staged)
            {
                token.ThrowIfCancellationRequested();
                Files.Rename(() => Directory.Move(Candidate(id), Release(id)));
            }
        }
        var snapshots = new Snapshot[releases.Length];
        for (int i = 0; i < releases.Length; i++)
        {
            token.ThrowIfCancellationRequested();
            snapshots[i] = Load(releases[i]);
        }
        var now = createdAt ?? Clock.GetUtcNow();
        var history = History.Build(snapshots, now, token);
        var dir = Directory.CreateDirectory(Path.Combine(Root, "catalogues", Guid.NewGuid().ToString("N"))).FullName;
        var db = Path.Combine(dir, "catalogue.sqlite");
        Index.Build(db, snapshots, history, token);
        var path = Path.Combine(dir, "catalogue.json");
        Files.Write(path, new Selection(now, Files.Hash(db), releases));
        var revision = Files.Hash(path);
        token.ThrowIfCancellationRequested();
        if (Directory.Exists(Version(revision))) Directory.Delete(dir, true);
        else Files.Rename(() => Directory.Move(dir, Version(revision)));
        Read(revision);
        token.ThrowIfCancellationRequested();
        Files.Write(Pointer, revision);
        return revision;
    }
}

namespace Building8.ReferenceData.Abstractions;

/// <summary>Supplies the same read-only catalogue operations to in-process, HTTP and protocol clients.</summary>
/// <remarks>
/// Results are JSON-serializable envelopes. Preserve the resolved release IDs to repeat a query after a catalogue change.
/// Keep the disclaimer and source attribution with any values quoted from a result. Retrieval identifies when the
/// source was obtained. Verification can be more recent and does not extend a publication's coverage.
/// </remarks>
/// <exception cref="QueryException">The request is invalid, the requested data is unavailable or the catalogue is unavailable.</exception>
public interface IReferenceQueries
{
    /// <summary>Lists datasets represented in the active catalogue.</summary>
    /// <returns>The revision, dataset names, synthetic flags and selected coverage periods.</returns>
    object ListDatasets();

    /// <summary>Describes the supported query fields, schemas and coverage of a dataset.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <returns>Dataset metadata and links to the published schemas.</returns>
    object DescribeDataset(string dataset);

    /// <summary>Lists approved extractions, including superseded builds that remain addressable.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <returns>The disclaimer and releases with attribution, retrieval and verification times, corrections and download links.</returns>
    object ListReleases(string dataset);

    /// <summary>Searches a single resolved release and returns a bounded page of matching entries.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="query">Text, filters, selection and continuation options.</param>
    /// <param name="cancellationToken">Signals that the index lookup should stop.</param>
    /// <returns>Matching records, attribution, disclaimer, source dates, resolved release ID and an optional next cursor.</returns>
    object SearchRecords(string dataset, SearchQuery query, CancellationToken cancellationToken = default);

    /// <summary>Looks up a stable record ID in one snapshot.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="id">Stable key within the dataset.</param>
    /// <param name="release">Immutable release ID or selected source ID. Omit when using <paramref name="asOf"/>.</param>
    /// <param name="asOf">Calendar date in <c>yyyy-MM-dd</c> form. Omit both selectors for today's verified coverage.</param>
    /// <returns>The entry with its evidence, resolved source, attribution, retrieval time and disclaimer.</returns>
    object GetRecord(string dataset, string id, string? release = null, string? asOf = null);

    /// <summary>Retrieves observed values across the selected editions of a dataset.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="id">Stable record key.</param>
    /// <returns>Observations, evidence, the disclaimer and source attributions for contributing releases.</returns>
    object GetRecordHistory(string dataset, string id);

    /// <summary>Compares entries by stable ID across two approved snapshots of the same dataset.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="from">Base release ID or selected source ID.</param>
    /// <param name="to">Target release ID or selected source ID.</param>
    /// <param name="full">Include annotation and evidence differences when deciding whether a record changed.</param>
    /// <param name="limit">Maximum number of entries in this page, from 1 through 100.</param>
    /// <param name="cursor">Continuation from the previous response for this comparison, or null to start.</param>
    /// <param name="cancellationToken">Signals that comparison should stop.</param>
    /// <returns>Counts, a page of changes, the disclaimer, source attributions and an optional next cursor.</returns>
    object CompareReleases(string dataset, string from, string to, bool full = false,
        int limit = PageSize.Default, string? cursor = null, CancellationToken cancellationToken = default);

    /// <summary>Resolves and verifies an approved file for download.</summary>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="release">Immutable release ID or selected source ID.</param>
    /// <param name="file">Exact filename from the release metadata.</param>
    /// <returns>A verified local file descriptor for the transport to stream.</returns>
    Download GetFile(string dataset, string release, string file);

    /// <summary>Gets whether a usable catalogue is available for reads.</summary>
    bool Ready { get; }
}

/// <summary>Defines the shared v1 paging contract for searches and comparisons.</summary>
public static class PageSize
{
    /// <summary>Number of records returned when the caller omits the limit.</summary>
    public const int Default = 50;

    /// <summary>Largest page a client may request, including an export reader.</summary>
    public const int Maximum = 100;
}

/// <summary>Selects one snapshot and one page of its records.</summary>
/// <param name="Q">Literal search text of up to 300 characters.</param>
/// <param name="Type">Optional record type declared by the adapter.</param>
/// <param name="Release">Release ID or selected source ID. Mutually exclusive with <paramref name="AsOf"/>.</param>
/// <param name="AsOf">Dataset-local day in <c>yyyy-MM-dd</c> form. Omit both selectors for today's verified coverage.</param>
/// <param name="Filters">Declared facet names and values. Every supplied filter must match.</param>
/// <param name="Limit">Maximum page size from 1 through 100.</param>
/// <param name="Cursor">Opaque continuation from the previous page. Repeat the same selectors, text and filters.</param>
public sealed record SearchQuery(string? Q = null, string? Type = null, string? Release = null,
    string? AsOf = null, IReadOnlyDictionary<string,string>? Filters = null, int Limit = PageSize.Default, string? Cursor = null);

/// <summary>Provides trusted server-side metadata for streaming a release file.</summary>
/// <param name="Path">Local absolute path. Do not expose the path to remote clients.</param>
/// <param name="ContentType">Media type for the download.</param>
/// <param name="Sha256">Lowercase hexadecimal content checksum, suitable for constructing a strong entity tag.</param>
public sealed record Download(string Path, string ContentType, string Sha256);

/// <summary>Reports a query failure with a client-safe explanation and status.</summary>
/// <param name="message">Reason the request could not be fulfilled.</param>
/// <param name="status">HTTP status code representing the failure.</param>
public sealed class QueryException(string message, int status = 400) : Exception(message)
{
    /// <summary>Gets the response status to return for this query failure.</summary>
    public int Status { get; } = status;
}

/// <summary>Associates an immutable extraction with the adapter that interprets its entries.</summary>
/// <param name="ReleaseId">Digest identifying the release.</param>
/// <param name="Source">Publisher metadata and coverage.</param>
/// <param name="Adapter">Dataset rules used for projection and comparison.</param>
/// <param name="Records">Complete record set for the release.</param>
/// <param name="Selected">True if this is the preferred extraction of its edition for the catalogue history.</param>
public sealed record Snapshot(string ReleaseId, SourceEdition Source, IReferenceDataset Adapter,
    DataRecord[] Records, bool Selected);

/// <summary>Represents one continuous period of the same published value for a record.</summary>
/// <param name="Id">Stable record key.</param>
/// <param name="ObservedFrom">Inclusive start of the first contributing edition.</param>
/// <param name="ObservedToExclusive">First day outside the observation, or null if no end has been established.</param>
/// <param name="IsCurrent">Whether this period covers the evaluation day, subject to freshness when queried.</param>
/// <param name="ChangeKind">How the period began, such as <c>added</c>, <c>modified</c> or <c>reappeared</c>.</param>
/// <param name="Record">First supporting record of this period.</param>
/// <param name="ReleaseIds">All contributing release IDs in edition order.</param>
/// <param name="Evidence">Supporting source locations and raw fields from every contributing edition.</param>
public sealed record Observation(string Id, DateOnly ObservedFrom, DateOnly? ObservedToExclusive,
    bool IsCurrent, string ChangeKind, DataRecord Record, string[] ReleaseIds, Evidence[] Evidence);

/// <summary>Builds a disposable search index and reads it without changing the approved snapshots.</summary>
public interface ICatalogueIndex
{
    /// <summary>Creates and validates a new index for one catalogue revision.</summary>
    /// <param name="path">Unused target file path in a staging directory.</param>
    /// <param name="snapshots">Approved releases, including any superseded releases retained for pinned reads.</param>
    /// <param name="history">Observed periods derived from the selected snapshots.</param>
    /// <param name="cancellationToken">Signals that index construction should stop.</param>
    void Build(string path, IReadOnlyList<Snapshot> snapshots, IReadOnlyList<Observation> history,
        CancellationToken cancellationToken = default);

    /// <summary>Searches a specific immutable release in stable order.</summary>
    /// <param name="path">Verified index file.</param>
    /// <param name="releaseId">Resolved release digest.</param>
    /// <param name="query">Validated search criteria. The caller may request one extra result to detect a next page.</param>
    /// <param name="offset">Number of matching rows to skip.</param>
    /// <param name="cancellationToken">Signals that the lookup should stop.</param>
    /// <returns>At most the requested number of records, with all supporting evidence.</returns>
    DataRecord[] Search(string path, string releaseId, SearchQuery query, int offset,
        CancellationToken cancellationToken = default);

    /// <summary>Retrieves a single indexed record.</summary>
    /// <param name="path">Verified index file.</param>
    /// <param name="releaseId">Resolved release digest.</param>
    /// <param name="id">Stable record key.</param>
    /// <returns>The record with evidence, or null when the key is absent.</returns>
    DataRecord? Get(string path, string releaseId, string id);

    /// <summary>Reads observed periods for a dataset entry.</summary>
    /// <param name="path">Verified index file.</param>
    /// <param name="dataset">Registered dataset ID.</param>
    /// <param name="id">Stable record key.</param>
    /// <returns>Chronological observations, or an empty array when the key was never observed.</returns>
    Observation[] History(string path, string dataset, string id);
}

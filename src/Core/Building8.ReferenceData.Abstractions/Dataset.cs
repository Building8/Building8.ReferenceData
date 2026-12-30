using System.Text.Json;
using System.Security.Cryptography;

namespace Building8.ReferenceData.Abstractions;

/// <summary>Defines the JSON representation and content hashes shared by adapters and catalogue readers.</summary>
public static class Wire
{
    /// <summary>Gets the shared web defaults used for the lower camel case wire format.</summary>
    public static JsonSerializerOptions Json => JsonSerializerOptions.Web;

    /// <summary>Serializes a typed value into a self-contained JSON element.</summary>
    /// <typeparam name="T">Type of the payload, evidence or locator.</typeparam>
    /// <param name="value">Value to capture.</param>
    /// <returns>An element that can be retained after parsing the source document.</returns>
    public static JsonElement Element<T>(T value) => JsonSerializer.SerializeToElement(value, Json);

    /// <summary>Computes the SHA-256 digest of the supplied bytes without decoding or normalizing them.</summary>
    /// <param name="bytes">Exact content to identify.</param>
    /// <returns>A 64-character lowercase hexadecimal string.</returns>
    public static string Digest(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}

/// <summary>Identifies the part of an original document that supports a value or supplies inherited context.</summary>
/// <param name="SourceId">Source edition in the release manifest.</param>
/// <param name="Locator">Format-specific coordinates. Physical row and table numbers begin at one and include headers.</param>
/// <param name="Raw">Source spellings, markers or layout details retained for verification.</param>
public sealed record Evidence(string SourceId, JsonElement Locator, JsonElement Raw);

/// <summary>Carries one dataset entry independently of the release that contains it.</summary>
/// <param name="Dataset">Registered dataset ID.</param>
/// <param name="RecordType">Payload type declared by the adapter.</param>
/// <param name="SchemaVersion">Positive version of the payload schema.</param>
/// <param name="Id">URL-safe stable key, unique across all types in this dataset.</param>
/// <param name="Label">Display label for this entry.</param>
/// <param name="Data">Typed payload serialized as a JSON object.</param>
/// <param name="Evidence">Primary source row first, followed by any supporting headings or context.</param>
public sealed record DataRecord(string Dataset, string RecordType, int SchemaVersion, string Id,
    string Label, JsonElement Data, Evidence[] Evidence);

/// <summary>Describes a publisher's edition and the calendar interval covered by its observations.</summary>
/// <param name="SourceId">Publisher's edition identifier, shared by all extractions of the same edition.</param>
/// <param name="From">First covered day in the dataset's time zone.</param>
/// <param name="Url">Source URL or local fixture reference used to trace records.</param>
/// <param name="Format">Format understood by the adapter, such as <c>html</c> or <c>csv</c>.</param>
/// <param name="ToExclusive">First uncovered day, or null if the source leaves the end open.</param>
/// <param name="RegisteredOn">Registration date when known. It can differ from <paramref name="From"/>.</param>
/// <param name="Edition">Optional publisher's version label.</param>
/// <param name="CoverageEvidence">Citation or explanation supporting the coverage dates.</param>
/// <param name="Column4">Optional adapter-specific expectation for the fourth source column.</param>
/// <param name="SeriesId">Identifier linking successive editions within a publisher's series.</param>
public sealed record SourceEdition(string SourceId, DateOnly From, string Url, string Format,
    DateOnly? ToExclusive = null, DateOnly? RegisteredOn = null, string? Edition = null,
    string? CoverageEvidence = null, string? Column4 = null, string? SeriesId = null);

/// <summary>Reports a finding from parsing or validation.</summary>
/// <param name="Code">Stable category suitable for grouping related findings.</param>
/// <param name="Message">Review guidance including the affected row or ID where available.</param>
/// <param name="Blocking">True when the candidate must fail the quality gate.</param>
public sealed record Diagnostic(string Code, string Message, bool Blocking = true);

/// <summary>Accounts for one source row, including headings, blanks and rejected content.</summary>
/// <param name="Locator">Coordinates in the original source.</param>
/// <param name="Classification">Primary role assigned by the parser.</param>
/// <param name="RecordIds">Keys emitted by this row, empty when the row carries only context.</param>
/// <param name="Section">Optional logical section within the document.</param>
/// <param name="Context">Optional surrounding information for manual review.</param>
public sealed record LedgerRow(JsonElement Locator, string Classification, string[] RecordIds,
    string? Section = null, string? Context = null);

/// <summary>Collects an adapter's output before generic schema, identity and release checks.</summary>
/// <param name="Records">Parsed records, including any retained for diagnosing an incomplete extraction.</param>
/// <param name="Diagnostics">Errors and warnings found while interpreting the source.</param>
/// <param name="Ledger">Row classifications and links to emitted records.</param>
public sealed record ParseResult(DataRecord[] Records, Diagnostic[] Diagnostics, LedgerRow[] Ledger);

/// <summary>Specifies how the index should interpret a flat projection column.</summary>
public enum ColumnType
{
    /// <summary>Preserve the original string, including any leading zeroes.</summary>
    Text,

    /// <summary>Parse a signed whole number.</summary>
    Integer,

    /// <summary>Parse an approximate floating-point value for display or analysis.</summary>
    Real
}

/// <summary>Declares one field shared by flat files and the serving index.</summary>
/// <param name="Name">Unique column name suitable for use as a SQL identifier.</param>
/// <param name="Type">Storage representation for non-null values.</param>
public sealed record Column(string Name, ColumnType Type = ColumnType.Text);

/// <summary>Indexes one filter value or a range of equally wide numeric codes.</summary>
/// <param name="Name">Filter declared by the adapter.</param>
/// <param name="From">Exact value or inclusive lower bound, retaining leading zeroes.</param>
/// <param name="To">Inclusive upper bound, or null for an exact value.</param>
public sealed record Facet(string Name, string From, string? To = null);

/// <summary>Describes the consumer contract and flat projection of one record type.</summary>
/// <param name="RecordType">Stable payload name used in each record envelope.</param>
/// <param name="SchemaVersion">Version of the consumer-visible payload.</param>
/// <param name="FileStem">Safe basename for this type's CSV and schema exports.</param>
/// <param name="Schema">Complete JSON Schema text for the payload alone.</param>
/// <param name="View">Unique SQL view name for snapshots.</param>
/// <param name="HistoryView">Unique SQL view name for observed intervals.</param>
/// <param name="Columns">Adapter-specific columns in export order. Common identity and provenance columns are added separately.</param>
/// <param name="AnnotationFields">Top-level data properties reported separately from changes that open a new observation.</param>
public sealed record RecordDefinition(string RecordType, int SchemaVersion, string FileStem,
    string Schema, string View, string HistoryView, Column[] Columns, string[] AnnotationFields);

/// <summary>Declares the capabilities of a registered dataset for generic extraction, storage and discovery.</summary>
/// <param name="Id">Stable URL-safe dataset key.</param>
/// <param name="Name">Human-readable dataset title.</param>
/// <param name="AdapterVersion">Version of the extraction and normalization rules.</param>
/// <param name="TimeZone">System time zone ID used to resolve a calendar day.</param>
/// <param name="Synthetic">True for demonstration data isolated from production catalogues.</param>
/// <param name="Types">Supported payload definitions.</param>
/// <param name="Filters">Names accepted as search facets.</param>
/// <param name="Identity">Description of the stable key rules.</param>
/// <param name="SearchFields">Names of the fields used to build searchable text.</param>
/// <param name="ReviewDigest">Optional SHA-256 of the reviewed rules that contribute to release identity.</param>
public sealed record DatasetDefinition(string Id, string Name, string AdapterVersion, string TimeZone,
    bool Synthetic, RecordDefinition[] Types, string[] Filters, string Identity, string[] SearchFields,
    string? ReviewDigest = null);

/// <summary>Interprets an individual dataset behind the common catalogue, export and query interfaces.</summary>
/// <remarks>Implementations should be deterministic for fixed input and safe to reuse across reads.</remarks>
public interface IReferenceDataset
{
    /// <summary>Gets the adapter's version, supported payloads and searchable fields.</summary>
    DatasetDefinition Definition { get; }

    /// <summary>Gets the current data disclaimer to display alongside the approved source attribution.</summary>
    /// <remarks>
    /// Override this text for dataset-specific limitations. It applies to reads of existing releases
    /// without changing their immutable manifests or the date on which the source was obtained.
    /// </remarks>
    string Disclaimer => "This snapshot may contain errors and may be out of date. Check the original source before relying on it. " +
        "To the extent permitted by law, the data is provided as is, without warranty of accuracy, completeness, currency or fitness for a particular purpose.";

    /// <summary>Identifies the review decisions used for one edition without changing earlier releases.</summary>
    /// <param name="edition">Publication to be parsed.</param>
    /// <returns>An edition-specific digest, or the dataset default for adapters with shared review rules.</returns>
    string? ReviewDigestFor(SourceEdition edition) => Definition.ReviewDigest;

    /// <summary>Extracts data and accounts for the source rows of one edition.</summary>
    /// <param name="edition">Reviewed provenance and coverage of the supplied document.</param>
    /// <param name="bytes">Original document contents.</param>
    /// <param name="cancellationToken">Signals that extraction should stop.</param>
    /// <returns>Records, findings and the ledger. Callers must check for blocking findings before accepting records.</returns>
    ParseResult Parse(SourceEdition edition, byte[] bytes, CancellationToken cancellationToken = default);

    /// <summary>Flattens an entry into the columns declared for its type.</summary>
    /// <param name="record">Entry produced by this adapter.</param>
    /// <returns>One invariant string or null per declared column, keyed by name.</returns>
    IReadOnlyDictionary<string, string?> Project(DataRecord record);

    /// <summary>Emits the filter values associated with an entry.</summary>
    /// <param name="record">Entry produced by this adapter.</param>
    /// <returns>Zero or more values, including multiple ranges for the same filter when appropriate.</returns>
    IEnumerable<Facet> Facets(DataRecord record);

    /// <summary>Combines the fields declared for text search.</summary>
    /// <param name="record">Entry produced by this adapter.</param>
    /// <returns>Plain text ready for normalization and indexing.</returns>
    string SearchText(DataRecord record);
}

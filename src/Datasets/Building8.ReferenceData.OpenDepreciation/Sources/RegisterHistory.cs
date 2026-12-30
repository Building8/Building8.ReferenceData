using System.Runtime.CompilerServices;

[assembly: InternalsVisibleTo("Building8.ReferenceData.OpenDepreciation.Tests")]

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>A Register version and its primary document metadata, including gaps in the listing.</summary>
/// <param name="TitleId">Register identifier of the principal instrument.</param>
/// <param name="Name">Instrument title, which can also be the title of a repealed series.</param>
/// <param name="Start">Version start reported by the Register. Commencement requires independent review.</param>
/// <param name="End">Version end reported by the Register, or null when unspecified.</param>
/// <param name="RegisterId">Published version identifier, or null for a window without one.</param>
/// <param name="RegisteredAt">Registration timestamp if supplied by the Register.</param>
/// <param name="LatestRectification">Highest matching primary rectification number, or null if there are no parts.</param>
/// <param name="EpubParts">Distinct primary EPUB parts listed at that rectification.</param>
/// <param name="PdfParts">Distinct primary PDF parts listed at that rectification.</param>
/// <param name="InReviewedSources">Whether the title and version IDs appear together in the embedded source list.
/// This checks neither the published bytes nor the operator's approved catalogue.</param>
public sealed record RegisterWindow(string TitleId, string Name, DateTime Start, DateTime? End,
    string? RegisterId, DateTime? RegisteredAt, int? LatestRectification, int EpubParts, int PdfParts,
    bool InReviewedSources);

/// <summary>Summarises the Register's metadata for principal instrument versions across all matching series.</summary>
/// <param name="Windows">In-force version windows in chronological order, including unidentified versions.</param>
public sealed record RegisterHistory(RegisterWindow[] Windows)
{
    /// <summary>Always true. Inventory results must never be interpreted as approved schedule coverage.</summary>
    public bool MetadataOnly => true;

    /// <summary>Gets the number of version windows. Windows from different series can overlap.</summary>
    public int WindowCount => Windows.Length;

    /// <summary>Gets the number of windows listing both a primary EPUB and a primary PDF.</summary>
    public int WithBothFormats => Windows.Count(w => w.EpubParts > 0 && w.PdfParts > 0);

    /// <summary>Gets the number of windows listing neither a primary EPUB nor a primary PDF.</summary>
    public int WithoutEitherFormat => Windows.Count(w => w.EpubParts == 0 && w.PdfParts == 0);

    /// <summary>Gets the number of windows for which the Register supplies no version ID.</summary>
    public int MissingRegisterId => Windows.Count(w => w.RegisterId == null);
}

public static partial class FederalRegister
{
    internal sealed record InventoryPart(string TitleId, DateTime Start, string? RegisterId, string Format,
        int VolumeNumber, int UniqueTypeNumber, int RectificationVersionNumber);

    /// <summary>Lists version windows and document availability, including earlier and repealed principal instruments.</summary>
    /// <remarks>
    /// Only metadata is requested. No schedule is downloaded, parsed, verified or promoted.
    /// Use <see cref="DiscoverAsync(CancellationToken)"/> to check the reviewed source set.
    /// </remarks>
    /// <param name="cancellationToken">Cancels metadata requests, retries and pagination.</param>
    /// <returns>The Register's version metadata with document counts for each window.</returns>
    /// <exception cref="HttpRequestException">A Register metadata request failed.</exception>
    /// <exception cref="InvalidDataException">The listing was empty or exceeded a safety limit.</exception>
    /// <exception cref="System.Text.Json.JsonException">The response did not match the Register metadata format.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the operation or a request timed out.</exception>
    public static async Task<RegisterHistory> InspectHistoryAsync(CancellationToken cancellationToken = default)
    {
        const string contains = "contains(name,'Effective Life of Depreciating Assets')";
        var titles = (await ReadPages<Title>("Titles", contains, "id,name,isInForce,isPrincipal", cancellationToken))
            .Where(t => t.IsPrincipal && !t.Name.Contains("Amendment", StringComparison.OrdinalIgnoreCase)
                && RegisterId.IsMatch(t.Id)).ToArray();
        if (titles.Length is 0 or > 10) throw new InvalidDataException("Unexpected number of principal titles.");

        List<RegisterWindow> windows = [];
        foreach (var title in titles)
        {
            // Query by title so versions lacking a register ID stay visible alongside published ones.
            var filter = $"titleId eq '{title.Id}'";
            var versions = await ReadPages<Version>("Versions", filter,
                "titleId,registerId,start,end,registeredAt,compilationNumber,isCurrent,isLatest,status", cancellationToken);
            var documents = await ReadPages<InventoryPart>("Documents", filter + " and type eq 'Primary'",
                "titleId,start,registerId,format,volumeNumber,uniqueTypeNumber,rectificationVersionNumber", cancellationToken);
            windows.AddRange(InspectSeries(title, versions, documents));
        }
        if (windows.Count == 0) throw new InvalidDataException("No in-force version windows were found.");
        return new([.. windows.OrderBy(w => w.Start).ThenBy(w => w.TitleId, StringComparer.Ordinal)]);
    }

    internal static IEnumerable<RegisterWindow> InspectSeries(Title title, IEnumerable<Version> versions,
        IEnumerable<InventoryPart> documents)
    {
        var parts = documents.Where(p => p.TitleId == title.Id).ToLookup(p => p.Start);
        var reviewed = HistoricalSchedules.AllEditions.Where(e => e.SeriesId == title.Id).Select(e => e.SourceId).ToHashSet();
        foreach (var version in versions.Where(v => v.TitleId == title.Id && v.Status == "InForce"))
        {
            var matches = parts[version.Start]
                .Where(p => version.RegisterId == null || p.RegisterId == version.RegisterId).ToArray();
            var latest = matches.Max(p => (int?)p.RectificationVersionNumber);
            // Do not fill a missing format with a document from a superseded rectification.
            var current = matches.Where(p => p.RectificationVersionNumber == latest)
                .Select(p => (p.Format, p.VolumeNumber, p.UniqueTypeNumber)).Distinct().ToArray();
            yield return new(title.Id, title.Name, version.Start, version.End, version.RegisterId,
                version.RegisteredAt, latest, current.Count(p => p.Format == "Epub"),
                current.Count(p => p.Format == "Pdf"), version.RegisterId != null && reviewed.Contains(version.RegisterId));
        }
    }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>A full-text response or a publisher-confirmed copy from the private cache.</summary>
/// <param name="Edition">Publication metadata, including whether online verification succeeded.</param>
/// <param name="Bytes">Original HTML bytes used for source hashing and parsing.</param>
/// <param name="DownloadedAt">Retrieval instant of the bytes, retained across HTTP 304 responses.</param>
public sealed record Download(SourceEdition Edition, byte[] Bytes, DateTimeOffset DownloadedAt);

/// <summary>A publication found by querying the Register's titles, versions and document metadata.</summary>
/// <param name="TitleId">Register identifier shared by the title's versions.</param>
/// <param name="Name">Published title.</param>
/// <param name="RegisterId">Register identifier of this specific version.</param>
/// <param name="Start">Register version start. Verify commencement separately before assigning coverage.</param>
/// <param name="End">Version end when supplied by the Register.</param>
/// <param name="RegisteredAt">Registration timestamp reported by the Register.</param>
/// <param name="IsCurrent">Whether the Register marks the version current.</param>
/// <param name="IsLatest">Whether the Register marks it latest in its series.</param>
/// <param name="CompilationNumber">Publisher's compilation number, when available.</param>
/// <param name="PrimaryDocumentLinks">Primary EPUB metadata links for the latest rectification of each part.</param>
/// <param name="Reviewed">Whether the version metadata agrees with a reviewed descriptor. The bytes still require validation.</param>
public sealed record Candidate(string TitleId, string Name, string RegisterId, DateTime Start, DateTime? End,
    DateTime RegisteredAt, bool IsCurrent, bool IsLatest, string? CompilationNumber, string[] PrimaryDocumentLinks,
    bool Reviewed);
/// <summary>Compares online publication metadata with the adapter's embedded descriptors.</summary>
/// <param name="Bootstrap">Known editions with pinned full-text links and reviewed dates.</param>
/// <param name="Candidates">Versions matching the Register discovery query, in source order.</param>
/// <param name="Warnings">New, missing or changed versions requiring operator review.</param>
public sealed record DiscoveryResult(SourceEdition[] Bootstrap, Candidate[] Candidates, string[] Warnings);

/// <summary>Discovers Australian effective-life publications and downloads reviewed HTML sources.</summary>
public static partial class FederalRegister
{
    const string TitleFilter = "contains(name,'Effective Life of Depreciating Assets')";
    static readonly JsonElement Sources = JsonSerializer.Deserialize<JsonElement>(OpenDepreciationDataset.Resource("sources.json"));
    static readonly JsonElement Discovery = Sources.GetProperty("discovery");
    internal static readonly string Api = DiscoveryLink("root", RegisterHttp.ApiHost);
    internal static readonly string ReuseLinks =
        DiscoveryLink("licence", "creativecommons.org") + " • " + DiscoveryLink("terms", RegisterHttp.WebHost);
    static readonly Regex RegisterId = new(@"^F[0-9]{4}[A-Z][0-9]{5}$");
    internal sealed record Title(string Id, string Name, bool IsPrincipal, bool IsInForce);
    internal sealed record Version(string TitleId, DateTime Start, DateTime? End, string? RegisterId, DateTime? RegisteredAt,
        string? CompilationNumber, bool IsCurrent, bool IsLatest, string Status);
    sealed record Part(string RegisterId, string TitleId, DateTime Start, DateTime RetrospectiveStart,
        int RectificationVersionNumber, int VolumeNumber, int UniqueTypeNumber);

    // A reviewed path may change in the manifest. A new origin still requires an adapter change.
    static string DiscoveryLink(string name, string host)
    {
        var value = Discovery.GetProperty(name).GetString();
        if (!Uri.TryCreate(value, UriKind.Absolute, out var link) || link.Scheme != "https" ||
            link.Host != host || !link.IsDefaultPort || link.UserInfo.Length != 0 ||
            (name == "root" && (!link.AbsolutePath.EndsWith('/') || link.Query.Length != 0 || link.Fragment.Length != 0)))
            throw new InvalidDataException($"Invalid discovery.{name} link in sources.json.");
        return link.AbsoluteUri;
    }

    static SourceEdition Descriptor(JsonElement entry)
    {
        string Get(string name) => entry.GetProperty(name).GetString()!;
        DateOnly Date(string name) => DateOnly.ParseExact(Get(name), "yyyy-MM-dd", CultureInfo.InvariantCulture);
        var id = Get("sourceId");
        return new(id, Date("from"), Get("html"), "html",
            Get("toExclusive") == null ? null : Date("toExclusive"), Date("registeredOn"), Get("edition"),
            Get("kind") == "asMade"
                ? "Section 2, commencement table, item 1 (day after registration). " + DiscoveryLink("dateGuidance", RegisterHttp.WebHost) + " paragraph 5."
                : "Compilation cover and version list at " + DiscoveryLink("earlierSeries", RegisterHttp.WebHost),
            Get("column4"), Get("seriesId"));
    }

    /// <summary>Gets a fresh array of the embedded edition descriptors without making a network request.</summary>
    public static SourceEdition[] Editions => Sources.GetProperty("editions").EnumerateArray().Select(Descriptor).ToArray();

    /// <summary>Builds a changed-content attribution notice for a derived schedule release.</summary>
    /// <param name="edition">Edition providing the official identifier and source URL.</param>
    /// <param name="downloadedAt">Actual download instant, rendered using the Australian eastern calendar.</param>
    /// <returns>Attribution, source and licence links, extraction notes and the reference-data disclaimer.</returns>
    public static string Attribution(SourceEdition edition, DateTimeOffset downloadedAt)
    {
        if (HistoricalSchedules.Reviews.TryGetValue(edition.SourceId, out var review))
            return HistoricalSchedules.Notice(review, downloadedAt);
        return RegisterNotice(edition, downloadedAt);
    }

    internal static string RegisterNotice(SourceEdition edition, DateTimeOffset downloadedAt)
    {
        var date = OpenDepreciationDataset.DownloadDate(downloadedAt);
        return $"Based on content from the Federal Register of Legislation at {date}. " +
            "For the latest information on Australian Government legislation please go to https://www.legislation.gov.au.\n" +
            $"Australian Taxation Office • {edition.SourceId} • {edition.Url}\n" +
            $"CC BY 4.0 {ReuseLinks}\n" +
            "Extracted rows and normalised labels, dates, ranges, hierarchy and fractions. " +
            "Excluded arms, logos and separately owned material. Unofficial reference data. No endorsement or tax advice.";
    }

    /// <summary>Checks Register metadata for compilations and replacement instruments without importing records.</summary>
    /// <param name="cancellationToken">Cancels pending requests, retries and pagination.</param>
    /// <returns>Reviewed descriptors, live candidates and any discrepancies.</returns>
    /// <exception cref="HttpRequestException">The Register could not serve a metadata request.</exception>
    /// <exception cref="InvalidDataException">A response exceeds the size, page or candidate limits.</exception>
    /// <exception cref="JsonException">The metadata could not be decoded.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the operation or a request timed out.</exception>
    public static Task<DiscoveryResult> DiscoverAsync(CancellationToken cancellationToken = default) =>
        DiscoverAsync(null, cancellationToken);

    static async Task<DiscoveryResult> DiscoverAsync(SourceEdition? verify, CancellationToken cancellationToken)
    {
        var titles = (await ReadPages<Title>("Titles", TitleFilter, "id,name,isInForce,status,isPrincipal", cancellationToken))
            .Where(t => t.IsPrincipal && !t.Name.Contains("Amendment", StringComparison.OrdinalIgnoreCase)
                && RegisterId.IsMatch(t.Id) && (t.IsInForce || Editions.Any(e => e.SeriesId == t.Id)))
            .ToDictionary(t => t.Id);
        if (titles.Count is 0 or > 10) throw new InvalidDataException("Unexpected number of principal titles.");
        var filter = string.Join(" or ", titles.Keys.Select(id => $"titleId eq '{id}'"));
        var versions = (await ReadPages<Version>("Versions", filter,
            "titleId,registerId,start,end,registeredAt,compilationNumber,isCurrent,isLatest,status", cancellationToken))
            .Where(v => v.RegisterId != null && RegisterId.IsMatch(v.RegisterId) && v.RegisteredAt != null &&
                v.Status == "InForce" && (v.Start >= Editions.Min(e => e.From).ToDateTime(TimeOnly.MinValue) || v.IsCurrent))
            .OrderBy(v => v.Start).ToArray();
        if (versions.Length is 0 or > 30) throw new InvalidDataException("Unexpected number of published versions.");
        filter = "(" + string.Join(" or ", versions.Select(v => $"registerId eq '{v.RegisterId}'")) +
            ") and type eq 'Primary' and format eq 'Epub'";
        var parts = await ReadPages<Part>("Documents", filter,
            "registerId,titleId,start,retrospectiveStart,volumeNumber,uniqueTypeNumber,rectificationVersionNumber", cancellationToken);

        List<Candidate> candidates = [];
        List<string> warnings = [];
        foreach (var v in versions)
        {
            var docs = parts.Where(p => p.RegisterId == v.RegisterId).ToArray();
            var latest = docs.GroupBy(p => (p.VolumeNumber, p.UniqueTypeNumber))
                .Select(group => group.MaxBy(p => p.RectificationVersionNumber)!).ToArray();
            var reviewed = Editions.SingleOrDefault(e => e.SourceId == v.RegisterId);
            bool valid = reviewed != null && latest.Length == 1 && Matches(reviewed, v, latest[0]);
            if (reviewed == null) warnings.Add($"{v.RegisterId}: new publication. Review full text and commencement.");
            else if (!valid)
                warnings.Add($"{v.RegisterId}: metadata, document count or rectification differs from reviewed source.");
            else if (verify != null && verify.SourceId == v.RegisterId)
                await CheckDocumentPartsAsync(verify, latest[0], cancellationToken);
            candidates.Add(new(v.TitleId, titles[v.TitleId].Name, v.RegisterId!, v.Start, v.End,
                v.RegisteredAt!.Value, v.IsCurrent, v.IsLatest, v.CompilationNumber, latest.Select(DocumentLink).ToArray(), valid));
        }
        foreach (var e in Editions.Where(e => !versions.Any(v => v.RegisterId == e.SourceId)))
            warnings.Add($"{e.SourceId}: version missing on register.");
        return new(Editions, [.. candidates], [.. warnings]);
    }

    static bool Matches(SourceEdition edition, Version version, Part part)
    {
        bool original = version.CompilationNumber == "0";
        return edition.SeriesId == version.TitleId && part.TitleId == edition.SeriesId &&
            edition.RegisteredOn == DateOnly.FromDateTime(version.RegisteredAt!.Value)
            && (original
                ? edition.From == edition.RegisteredOn.Value.AddDays(1) && version.IsLatest && version.IsCurrent
                : edition.From == DateOnly.FromDateTime(version.Start) && version.End.HasValue &&
                    edition.ToExclusive == DateOnly.FromDateTime(version.End.Value))
            && edition.Url.Contains("/text/" + (part.RectificationVersionNumber == 0 ? "original" :
                part.RectificationVersionNumber.ToString(CultureInfo.InvariantCulture)) + "/epub/", StringComparison.Ordinal);
    }

    static string DocumentLink(Part part) => Api + FormattableString.Invariant(
        $"documents/find(registerId='{part.RegisterId}',type='Primary',format='Epub',uniqueTypeNumber={part.UniqueTypeNumber},volumeNumber={part.VolumeNumber},rectificationVersionNumber={part.RectificationVersionNumber})");

    // Get the publisher's file listing. Never extract an archive or follow a path from it.
    static async Task CheckDocumentPartsAsync(SourceEdition edition, Part part, CancellationToken token,
        string[]? expected = null)
    {
        var key = FormattableString.Invariant(
            $"titleid='{part.TitleId}',start={part.Start:s},retrospectivestart={part.RetrospectiveStart:s},rectificationversionnumber={part.RectificationVersionNumber},type='Primary',uniqueTypeNumber={part.UniqueTypeNumber},volumeNumber={part.VolumeNumber},format='Epub'");
        var response = await RegisterHttp.ReadAsync(new($"{Api}documents({key})/getzipitems"), null, 64 * 1024, token);
        var files = JsonSerializer.Deserialize<string[]>(response!.Bytes) ?? [];
        var parts = files.Where(path => Path.GetExtension(path).ToLowerInvariant() is ".html" or ".xhtml" or ".htm").ToArray();
        expected ??= [edition.Url];
        if (parts.Length != expected.Length ||
            expected.Any(url => parts.Count(path => url.EndsWith("/epub/" + path, StringComparison.Ordinal)) != 1))
            throw new InvalidDataException("Unexpected EPUB parts. Review the complete document set and reading order.");
    }

    // A historical as-made instrument may commence weeks after registration.
    // Compare its version metadata separately from the reviewed commencement.
    internal static async Task VerifyCompilationAsync(HistoricalSchedules.Review review, CancellationToken token)
    {
        var source = review.Source;
        string filter = $"registerId eq '{source.SourceId}'";
        var versions = await ReadPages<Version>("Versions", filter,
            "titleId,registerId,start,end,registeredAt,compilationNumber,isCurrent,isLatest,status", token);
        var start = source.Edition == "asMade" ? source.RegisteredOn : source.From;
        if (versions.Count != 1 || versions[0] is not { Status: "InForce", RegisteredAt: { } reg, End: { } end } v ||
            v.TitleId != source.SeriesId || v.RegisterId != source.SourceId ||
            DateOnly.FromDateTime(reg) != source.RegisteredOn || DateOnly.FromDateTime(v.Start) != start ||
            DateOnly.FromDateTime(end) != source.ToExclusive)
            throw new InvalidDataException($"Historical metadata changed for {source.SourceId}.");
        var parts = await ReadPages<Part>("Documents", filter + " and type eq 'Primary' and format eq 'Epub'",
            "registerId,titleId,start,retrospectiveStart,volumeNumber,uniqueTypeNumber,rectificationVersionNumber", token);
        var latest = parts.MaxBy(part => part.RectificationVersionNumber);
        if (latest == null || latest.TitleId != source.SeriesId || latest.Start != v.Start ||
            parts.Any(p => p.VolumeNumber != latest.VolumeNumber || p.UniqueTypeNumber != latest.UniqueTypeNumber))
            throw new InvalidDataException($"Unexpected document set for {source.SourceId}.");
        var rectification = latest.RectificationVersionNumber == 0 ? "original" :
            latest.RectificationVersionNumber.ToString(CultureInfo.InvariantCulture);
        if (!source.Url.Contains("/text/" + rectification + "/epub/", StringComparison.Ordinal))
            throw new InvalidDataException($"Changed rectification for {source.SourceId}.");
        await CheckDocumentPartsAsync(source, latest, token, review.Files.Select(f => f.Url).ToArray());
    }

    static async Task<List<T>> ReadPages<T>(string entity, string filter, string fields, CancellationToken token)
    {
        const int pageSize = 50;
        List<T> result = [];
        for (int i = 0; i < 5; i++)
        {
            var url = $"{Api}{entity}?$filter={Uri.EscapeDataString(filter)}&$select={fields}&$top={pageSize}&$skip={result.Count}";
            var response = await RegisterHttp.ReadAsync(new(url), null, 2 * 1024 * 1024, token);
            var page = JsonSerializer.Deserialize<JsonElement>(response!.Bytes);
            var items = page.GetProperty("value").Deserialize<T[]>(Wire.Json)!;
            result.AddRange(items);
            if (items.Length == 0 || items.Length < pageSize && !page.TryGetProperty("@odata.nextLink", out _))
                return result;
        }
        throw new InvalidDataException("Metadata page limit exceeded.");
    }

    /// <summary>Checks edition metadata and the EPUB part list before requesting the pinned HTML document.</summary>
    /// <remarks>
    /// A metadata outage allows retrieval with a warning in the returned edition. Pass that exact
    /// edition to the parser so its metadata gate blocks promotion until verification succeeds.
    /// </remarks>
    /// <param name="sourceId">An identifier from <see cref="Editions"/>, for example <c>F2022C00749</c>.</param>
    /// <param name="cacheDirectory">Private writable directory for source bytes and HTTP cache validators.</param>
    /// <param name="cancellationToken">Cancels network requests, throttling and cache I/O.</param>
    /// <returns>Full source bytes, the checked descriptor and the original retrieval time.</returns>
    /// <exception cref="ArgumentException">The source ID is outside the reviewed set.</exception>
    /// <exception cref="InvalidDataException">Metadata, document parts, response size or cache integrity fail validation.</exception>
    /// <exception cref="HttpRequestException">The full text could not be retrieved.</exception>
    /// <exception cref="IOException">The private cache could not be read or written.</exception>
    /// <exception cref="OperationCanceledException">The caller cancelled the operation or a request timed out.</exception>
    public static async Task<Download> FetchAsync(string sourceId, string cacheDirectory, CancellationToken cancellationToken = default)
    {
        var edition = Editions.SingleOrDefault(e => e.SourceId == sourceId)
            ?? throw new ArgumentException("Specify a reviewed source ID from discovery.");
        try
        {
            var result = await DiscoverAsync(edition, cancellationToken);
            if (result.Warnings.Any(w => w.StartsWith(sourceId + ":", StringComparison.Ordinal)))
                throw new InvalidDataException($"The Register metadata for {sourceId} has changed. Review before importing.");
        }
        catch (Exception ex) when ((ex is HttpRequestException or TaskCanceledException) && !cancellationToken.IsCancellationRequested)
        {
            // A fallback must never pass the descriptor or digest gates as freshly verified.
            edition = edition with { CoverageEvidence = "Pinned link only. Register metadata unavailable. Recheck before promotion." };
        }
        return await RegisterHttp.DownloadAsync(edition, cacheDirectory, cancellationToken);
    }
}

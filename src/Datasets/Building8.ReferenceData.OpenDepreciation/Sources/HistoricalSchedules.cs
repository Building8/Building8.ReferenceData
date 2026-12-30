using System.Globalization;
using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>Reads reviewed historical editions and their ordered source documents.</summary>
/// <remarks>
/// An edition can have two HTML volumes or a dated ATO schedule with amending texts.
/// The source bytes are concatenated verbatim in manifest order. Each part has its own
/// published URL, byte length and SHA-256 in <c>sources/history.json</c>.
/// </remarks>
public static class HistoricalSchedules
{
    internal sealed record Document(string Id, string Url, int Length, string Sha256, int Tables);
    internal sealed record Baseline(int Rows, int Lives, int Referrals);
    internal sealed record Review(SourceEdition Source, Document[] Files, Baseline TableA, Baseline TableB)
    {
        internal bool IsRuling => Source.SeriesId == "TR2000/18";

        internal byte[][] Split(byte[] bytes)
        {
            if (Files.Sum(f => (long)f.Length) != bytes.Length)
                throw new InvalidDataException($"Wrong total length for {Source.SourceId}. Check all source files.");
            var parts = new byte[Files.Length][];
            int start = 0;
            for (int i = 0; i < Files.Length; i++)
            {
                var file = Files[i];
                parts[i] = Files.Length == 1 ? bytes : bytes.AsSpan(start, file.Length).ToArray();
                if (Wire.Digest(parts[i]) != file.Sha256)
                    throw new InvalidDataException($"Changed source {file.Id}. Review its original text before importing.");
                start += file.Length;
            }
            return parts;
        }

        // Keep the combined table index used in the layout review and point directly
        // to the physical table in volume two for readers following the evidence.
        internal ParseResult LocateSecondVolume(ParseResult parsed)
        {
            JsonElement Locate(JsonElement locator)
            {
                var tableIndex = locator.GetProperty("tableIndex").GetInt32();
                if (tableIndex <= Files[0].Tables) return locator;
                int tableInDocument = tableIndex - Files[0].Tables;
                if (tableInDocument > Files[1].Tables)
                    throw new InvalidDataException($"Invalid table coordinate for {Files[1].Id}.");
                return Wire.Element(new
                {
                    tableIndex, rowIndex = locator.GetProperty("rowIndex").GetInt32(),
                    documentId = Files[1].Id, Files[1].Url, tableInDocument
                });
            }
            return parsed with
            {
                Records = parsed.Records.Select(r => r with
                {
                    Evidence = r.Evidence.Select(e => e with { Locator = Locate(e.Locator) }).ToArray()
                }).ToArray(),
                Ledger = parsed.Ledger.Select(l => l with { Locator = Locate(l.Locator) }).ToArray()
            };
        }

        internal void Check(ParseResult parsed, List<Diagnostic> diagnostics)
        {
            foreach (var (section, baseline) in new[] { ("A", TableA), ("B", TableB) })
            {
                var rows = parsed.Ledger.Count(r => r.Section == section);
                var records = parsed.Records.Where(r => r.Data.GetProperty("table").GetString() == section).ToArray();
                int lives = records.Count(r => r.RecordType == "effectiveLife");
                int links = records.Count(r => r.RecordType == "crossReference");
                if (lives == 0 || new Baseline(rows, lives, links) != baseline)
                    diagnostics.Add(new("baseline", $"Table {section} has {rows} ledger rows, {lives} lives and {links} referrals. Recheck the historical baseline."));
            }
            var emitted = parsed.Ledger.SelectMany(l => l.RecordIds).ToHashSet(StringComparer.Ordinal);
            if (!emitted.SetEquals(parsed.Records.Select(r => r.Id)))
                diagnostics.Add(new("ledger", "The ledger and extracted records disagree."));
        }
    }

    internal static readonly IReadOnlyDictionary<string,Review> Reviews =
        JsonSerializer.Deserialize<Review[]>(OpenDepreciationDataset.Resource("history.json"), Wire.Json)!
            .ToDictionary(r => r.Source.SourceId);

    /// <summary>Gets the reviewed historical descriptors, oldest first, without downloading any files.</summary>
    public static SourceEdition[] Editions => Reviews.Values.Select(r => r.Source).OrderBy(s => s.From).ToArray();

    /// <summary>Gets the historical and modern source descriptors in chronological order.</summary>
    public static SourceEdition[] AllEditions => [.. Editions, .. FederalRegister.Editions];

    /// <summary>Returns ordered file names for staging an edition from an offline source directory.</summary>
    /// <param name="sourceId">A reviewed historical or modern source ID.</param>
    /// <returns>Names relative to the input directory, including amendment or second-volume files where needed.</returns>
    /// <exception cref="ArgumentException">The ID is unknown.</exception>
    public static string[] FileNames(string sourceId)
    {
        if (Reviews.TryGetValue(sourceId, out var review))
            return review.Files.Select(f => f.Id + ".html").ToArray();
        if (FederalRegister.Editions.Any(e => e.SourceId == sourceId)) return [sourceId + ".html"];
        throw new ArgumentException("Unknown official edition.", nameof(sourceId));
    }

    /// <summary>Reads a complete ordered set of local source files, verifying historical part hashes.</summary>
    /// <param name="sourceId">Reviewed source ID.</param>
    /// <param name="directory">Directory containing files named by <see cref="FileNames"/>.</param>
    /// <param name="downloadedAt">Original retrieval instant for attribution.</param>
    /// <param name="token">Cancels file reads.</param>
    /// <returns>Input for the adapter. Staging must still validate the parsed result.</returns>
    /// <exception cref="InvalidDataException">An input has an invalid length or hash.</exception>
    public static async Task<Download> ReadAsync(string sourceId, string directory, DateTimeOffset downloadedAt,
        CancellationToken token = default)
    {
        var names = FileNames(sourceId);
        using var content = new MemoryStream();
        foreach (var name in names)
        {
            var file = new FileInfo(Path.Combine(directory, name));
            if (file.Length is < 1 or > 32 * 1024 * 1024)
                throw new InvalidDataException($"Invalid length for {name}.");
            await using var input = file.OpenRead();
            await input.CopyToAsync(content, token);
        }
        var bytes = content.ToArray();
        if (Reviews.TryGetValue(sourceId, out var review)) review.Split(bytes);
        return new(AllEditions.Single(s => s.SourceId == sourceId), bytes, downloadedAt);
    }

    /// <summary>Fetches a pinned source set or delegates modern discovery to the Federal Register adapter.</summary>
    /// <param name="sourceId">Reviewed historical or modern source identifier.</param>
    /// <param name="cacheDirectory">Private cache for the original, unmodified documents.</param>
    /// <param name="token">Cancels network and cache access.</param>
    /// <returns>Exact input bytes with the retrieval time of the last contributing document.</returns>
    /// <exception cref="InvalidDataException">Historical metadata, file membership or hashes have changed.</exception>
    public static async Task<Download> FetchAsync(string sourceId, string cacheDirectory, CancellationToken token = default)
    {
        if (!Reviews.TryGetValue(sourceId, out var review))
            return await FederalRegister.FetchAsync(sourceId, cacheDirectory, token);
        if (!review.IsRuling)
            await FederalRegister.VerifyCompilationAsync(review, token);
        using var content = new MemoryStream();
        DateTimeOffset retrieved = default;
        foreach (var part in review.Files)
        {
            var source = review.Source with { SourceId = part.Id, Url = part.Url, Format = "html" };
            var result = await RegisterHttp.DownloadAsync(source, cacheDirectory, token);
            if (Wire.Digest(result.Bytes) != part.Sha256)
                throw new InvalidDataException($"Changed source {part.Id}. Reconcile before approval.");
            content.Write(result.Bytes);
            if (result.DownloadedAt > retrieved) retrieved = result.DownloadedAt;
        }
        return new(review.Source, content.ToArray(), retrieved);
    }

    internal static byte[] CombineBodies(byte[][] parts)
    {
        if (parts.Length == 1) return parts[0];
        var utf8 = new UTF8Encoding(false, true);
        var html = new StringBuilder("<html><body>");
        foreach (byte[] part in parts)
        {
            var text = utf8.GetString(part);
            int body = text.IndexOf("<body", StringComparison.OrdinalIgnoreCase);
            int start = body < 0 ? -1 : text.IndexOf('>', body);
            int end = text.LastIndexOf("</body>", StringComparison.OrdinalIgnoreCase);
            if (start < 0 || end <= start) throw new InvalidDataException("Missing body in a schedule volume.");
            html.Append(text, start + 1, end - start - 1);
        }
        return utf8.GetBytes(html.Append("</body></html>").ToString());
    }

    internal static string Notice(Review review, DateTimeOffset downloadedAt)
    {
        var date = TimeZoneInfo.ConvertTime(downloadedAt, TimeZoneInfo.FindSystemTimeZoneById("Australia/Sydney"))
            .ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
        string intro = review.IsRuling
            ? $"Based on Australian Taxation Office TR 2000/18 historical Tables A and B, accessed {date}. © Australian Taxation Office for the Commonwealth of Australia.\n" +
              "Derived schedule with headings, fractions and dates normalised. Check the historical source and relevant amendments.\n" +
              "ATO website permission generally allows copying, adaptation and distribution without implying ATO or Commonwealth endorsement. " +
              "Check item-specific restrictions before sale or inclusion in a product for sale. " +
              "https://www.ato.gov.au/law/view?fid=helpabout • https://www.ato.gov.au/about-ato/using-our-website • No endorsement or tax advice."
            : FederalRegister.RegisterNotice(review.Source, downloadedAt);
        if (review.IsRuling && review.Files.Length > 1)
            intro += $"\nBased on content from the Federal Register of Legislation at {date}. For the latest information on Australian Government legislation please go to https://www.legislation.gov.au.\n" +
                     "Determination or amendment provisions applied to dated rows. CC BY 4.0 applies to eligible Register material only. " +
                     "https://creativecommons.org/licenses/by/4.0/ • https://www.legislation.gov.au/terms-of-use";
        return intro + "\n" + string.Join("\n", review.Files.Select(f => $"{f.Id} {f.Url} SHA-256 {f.Sha256}"));
    }
}

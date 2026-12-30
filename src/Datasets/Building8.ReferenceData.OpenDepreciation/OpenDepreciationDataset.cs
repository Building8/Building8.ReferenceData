using System.Globalization;
using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>Registers the schedule adapter explicitly in an application's dataset collection.</summary>
public static class OpenDepreciationRegistration
{
    /// <summary>Adds a single <see cref="OpenDepreciationDataset"/> without accessing the network.</summary>
    /// <param name="datasets">The mutable collection for one catalogue.</param>
    /// <param name="sample">Use <see langword="true"/> only for an isolated synthetic catalogue.</param>
    /// <returns>The same collection for further registrations.</returns>
    /// <exception cref="NotSupportedException">The collection is read-only.</exception>
    public static ICollection<IReferenceDataset> AddOpenDepreciation(this ICollection<IReferenceDataset> datasets,
        bool sample = false)
    {
        datasets.Add(new OpenDepreciationDataset(sample));
        return datasets;
    }
}

/// <summary>Extracts published effective lives and referrals from HTML schedules and retains row evidence.</summary>
/// <param name="sample">
/// Selects <c>sample.effective-life</c> for fixtures. The default <c>au.ato.effective-life</c>
/// requires the edition metadata and source digest to match the reviewed publication.
/// </param>
public sealed class OpenDepreciationDataset(bool sample = false) : IReferenceDataset
{
    /// <summary>Stable dataset identifier for the reviewed Australian schedules.</summary>
    public const string ProductionId = "au.ato.effective-life";

    /// <summary>Stable identifier for the separate synthetic demonstration catalogue.</summary>
    public const string SampleId = "sample.effective-life";

    internal const int MaxHtmlBytes = 32 * 1024 * 1024;
    const string TimeZoneId = "Australia/Sydney";
    static readonly Column[] Scope = [new("table"), new("industry"), new("codeRanges"), new("parentPath")];

    /// <summary>Gets the record schemas, filters, flat views, identity policy and Australian date basis.</summary>
    public DatasetDefinition Definition { get; } = new(
        sample ? SampleId : ProductionId,
        sample ? "Synthetic effective lives" : "OpenDepreciation", "0.1.0", TimeZoneId, sample,
        [
            new("effectiveLife", 1, "effective-life", Resource("effective-life.v1.schema.json"),
                "effective_lives", "effective_life_history",
                [.. Scope, new("years", ColumnType.Real), new("yearsNumerator", ColumnType.Integer),
                    new("yearsDenominator", ColumnType.Integer), new("reviewed", ColumnType.Integer),
                    new("cappedLifeAvailable", ColumnType.Integer), new("dateKind"), new("dateValue")],
                ["sourceDate"]),
            new("crossReference", 1, "cross-reference", Resource("cross-reference.v1.schema.json"),
                "cross_references", "cross_reference_history", [.. Scope, new("targetText")], [])
        ], ["table", "industry"],
        "SHA-256 of normalised dataset, type, table, industry, code ranges, parents and label",
        ["label", "industry", "path", "targetText"],
        sample ? null : Wire.Digest(Encoding.UTF8.GetBytes(Resource("review.json"))));

    internal static string Resource(string name)
    {
        using var reader = new StreamReader(typeof(OpenDepreciationDataset).Assembly.GetManifestResourceStream(name)!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    internal static string DownloadDate(DateTimeOffset downloadedAt) =>
        TimeZoneInfo.ConvertTime(downloadedAt, TimeZoneInfo.FindSystemTimeZoneById(TimeZoneId))
            .ToString("d MMMM yyyy", CultureInfo.InvariantCulture);

    /// <summary>Gets the current limitations to display with this dataset's source attribution.</summary>
    /// <remarks>Applies to both historical and current observations, including releases created before this notice.</remarks>
    public string Disclaimer => Definition.Synthetic
        ? "Synthetic snapshot for demonstration only. These invented values are supplied without warranty and must not be used for tax decisions."
        : "Unofficial snapshot. The source may have changed and errors may exist in the source or extraction. " +
          "Check the dated original and applicable legislation at https://www.legislation.gov.au/ before relying on a value. " +
          "To the extent permitted by law, the data is provided as is, without warranty of accuracy, completeness, currency or fitness for a particular purpose. " +
          "Non-excludable rights remain. Reference only. No tax, legal or financial advice or determination of eligibility or applicable life. " +
          "Building8 is independent of the ATO and the Commonwealth of Australia. Neither endorses this project. " +
          "Check the reuse terms of each source before redistributing data.";

    /// <inheritdoc/>
    public string? ReviewDigestFor(SourceEdition edition) =>
        !Definition.Synthetic && HistoricalSchedules.Reviews.TryGetValue(edition.SourceId, out var review)
            ? Wire.Digest(JsonSerializer.SerializeToUtf8Bytes(new
            {
                review,
                layout = review.IsRuling ? null : CompilationParser.LayoutDigest(edition.SourceId)
            }, Wire.Json))
            : Definition.ReviewDigest;

    /// <summary>Reads both logical schedules offline and classifies each physical schedule row.</summary>
    /// <param name="edition">Source metadata used to attribute evidence and check the column headings.</param>
    /// <param name="bytes">Complete HTML bytes in manifest order. Use <see cref="HistoricalSchedules.ReadAsync"/> for multipart editions.</param>
    /// <param name="cancellationToken">Cancels processing between blocks and rows.</param>
    /// <returns>Records, diagnostics and the row ledger. Blocking diagnostics disqualify the entire extraction.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ParseResult Parse(SourceEdition edition, byte[] bytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        if (Definition.Synthetic || !HistoricalSchedules.Reviews.TryGetValue(edition.SourceId, out var review))
            return new ScheduleParser(Definition, edition).Read(bytes, cancellationToken);
        if (review.Source != edition)
            return new([], [new("sourceMetadata", "Historical edition metadata differs from the reviewed source.")], []);
        try
        {
            var parts = review.Split(bytes);
            var parsed = review.IsRuling
                ? EarlyParser.Parse(Definition, edition, parts[0], cancellationToken,
                    review.Files.Zip(parts).Skip(1).ToDictionary(p => p.First.Id, p => p.Second))
                : CompilationParser.Parse(Definition, edition, HistoricalSchedules.CombineBodies(parts), cancellationToken);
            if (!review.IsRuling && parts.Length == 2)
                parsed = review.LocateSecondVolume(parsed);
            var diagnostics = parsed.Diagnostics.ToList();
            review.Check(parsed, diagnostics);
            return parsed with { Diagnostics = [.. diagnostics] };
        }
        catch (InvalidDataException ex)
        {
            return new([], [new("unreviewed", ex.Message)], []);
        }
    }

    /// <summary>Flattens the schedule payload for CSV and SQL without losing the exact fraction.</summary>
    /// <param name="record">A validated effective life or referral from this dataset.</param>
    /// <returns>Invariant column values. Display years are rounded to six decimal places at most.</returns>
    public IReadOnlyDictionary<string, string?> Project(DataRecord record)
    {
        var data = record.Data;
        var industry = data.GetProperty("industry").Deserialize<Industry>(Wire.Json);
        var values = new Dictionary<string, string?>
        {
            ["table"] = data.GetProperty("table").GetString(),
            ["industry"] = industry?.Label,
            ["codeRanges"] = industry is null ? null : string.Join("; ", industry.CodeRanges.Select(
                range => range.From == range.To ? range.From : range.From + "-" + range.To)),
            ["parentPath"] = string.Join(" > ", data.GetProperty("path").EnumerateArray().Select(v => v.GetString()))
        };
        if (record.RecordType == "crossReference")
            values["targetText"] = data.GetProperty("targetText").GetString();
        else
        {
            var life = data.Deserialize<EffectiveLife>(Wire.Json)!;
            var (n, d) = life.LifeYears;
            values["years"] = ((decimal)n / d).ToString("0.######", CultureInfo.InvariantCulture);
            values["yearsNumerator"] = n.ToString(CultureInfo.InvariantCulture);
            values["yearsDenominator"] = d.ToString(CultureInfo.InvariantCulture);
            values["reviewed"] = life.Markers.Contains("*") ? "1" : "0";
            values["cappedLifeAvailable"] = life.Markers.Contains("#") ? "1" : "0";
            values["dateKind"] = life.SourceDate.Kind;
            values["dateValue"] = life.SourceDate.Value?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        }
        return values;
    }

    /// <summary>Exposes the logical table and each industry interval for exact filtering.</summary>
    /// <param name="record">A validated record from this dataset.</param>
    /// <returns>One table facet followed by any inclusive industry ranges, preserving code width.</returns>
    public IEnumerable<Facet> Facets(DataRecord record)
    {
        yield return new("table", record.Data.GetProperty("table").GetString()!);
        if (record.Data.GetProperty("industry").Deserialize<Industry>(Wire.Json) is { } industry)
            foreach (var range in industry.CodeRanges) yield return new("industry", range.From, range.To);
    }

    /// <summary>Collects searchable wording from the leaf and its context.</summary>
    /// <param name="record">A validated record from this dataset.</param>
    /// <returns>Label, ancestry, industry and any referral target in one search string.</returns>
    public string SearchText(DataRecord record)
    {
        var fields = Project(record);
        return string.Join(" ", record.Label, fields["parentPath"], fields["industry"], fields.GetValueOrDefault("targetText"));
    }
}

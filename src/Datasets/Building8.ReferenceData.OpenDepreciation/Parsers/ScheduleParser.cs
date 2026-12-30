using AngleSharp.Html.Parser;
using Building8.ReferenceData.Abstractions;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using static Building8.ReferenceData.OpenDepreciation.ScheduleHtml;

namespace Building8.ReferenceData.OpenDepreciation;

internal sealed class ScheduleParser(DatasetDefinition dataset, SourceEdition source, bool compilation = false)
{
    static readonly Regex Heading = new(@"^(.+?)\s*\(([0-9][0-9 ,a-z–-]*)\)$",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Referral = new(@"\b(see|use (?:any|the relevant)|may rely|may also use|should use)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex DateSpacing = new(@"(?<=[0-9])(?=[a-zA-Z])|(?<=[a-zA-Z])(?=[0-9])");

    readonly List<DataRecord> records = [];
    readonly List<Diagnostic> diagnostics = [];
    readonly List<LedgerRow> ledger = [];
    readonly List<(int Depth, string Label, Evidence Evidence)> parents = [];
    readonly HashSet<string> identities = new(StringComparer.Ordinal);
    readonly Dictionary<string, int> counts = [];
    string section = "";
    Industry? industry;
    Evidence? heading;
    Evidence? header;
    string? dateKind;

    public ParseResult Read(byte[] bytes, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        if (bytes.Length is 0 or > OpenDepreciationDataset.MaxHtmlBytes || bytes.AsSpan().StartsWith("%PDF"u8) ||
            bytes.AsSpan().StartsWith("PK"u8))
            return new([], [new("unsupported", $"Expected complete UTF-8 HTML up to {OpenDepreciationDataset.MaxHtmlBytes / (1024 * 1024)} MiB.")], []);
        string html;
        try { html = new UTF8Encoding(false, true).GetString(bytes); }
        catch (DecoderFallbackException)
        {
            return new([], [new("encoding", "Input is not valid UTF-8.")], []);
        }

        // Historical inputs are checked by the archive facade against their own pinned manifests.
        var review = dataset.Synthetic || compilation ? null : DocumentReview.Match(source, Wire.Digest(bytes), diagnostics);
        using var document = new HtmlParser().ParseDocument(html);
        var rows = ScheduleHtml.Read(document, diagnostics, token, compilation);
        if (compilation) CompilationParser.ReviewLayout(source.SourceId, rows, diagnostics);
        review?.Apply(rows, diagnostics);
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            if (section != row.Section)
            {
                section = row.Section;
                industry = null;
                heading = header = null;
                parents.Clear();
            }
            var prior = records.Count;
            string classification;
            try
            {
                var hasChildren = i + 1 < rows.Count && rows[i + 1].Section == section && rows[i + 1].Indent > row.Indent;
                classification = Classify(row, hasChildren);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                diagnostics.Add(new("unclassified", $"{row.Position} {row.Label}: {ex.Message}"));
                classification = "unclassified";
            }
            ledger.Add(new(row.Locator, classification, prior < records.Count ? [records[^1].Id] : [],
                section, industry is null ? row.Label : industry.Label + " | " + row.Label));
        }

        foreach (var table in new[] { "A", "B" })
        {
            if (counts.GetValueOrDefault(table) == 0)
                diagnostics.Add(new("missingTable", $"Table {table} is missing or has no effective lives."));
            var actual = ledger.Count(r => r.Section == table);
            if (actual != rows.Count(r => r.Section == table)) diagnostics.Add(new("ledger", $"Incomplete Table {table} ledger."));
            review?.Check(table, actual, counts.GetValueOrDefault(table), diagnostics);
        }
        foreach (var kind in new[] { "blank", "crossReference" })
        {
            int count = ledger.Count(r => r.Classification == kind);
            if (count > 0) diagnostics.Add(kind == "blank"
                ? new("blank", $"{count} empty layout rows retained in ledger.", false)
                : new("unresolvedReference", $"{count} referrals retained as text. No target link inferred.", false));
        }
        if (compilation && records.Count != identities.Count)
            CompilationParser.CombineRepeatedSection(records, diagnostics);
        return new([.. records], [.. diagnostics], [.. ledger]);
    }

    string Classify(PhysicalRow row, bool hasChildren)
    {
        var label = row.Label;
        var life = Clean(row.Cell(1));
        var markers = Clean(row.Cell(2));
        var date = Clean(row.Cell(3));
        if (row.UnsupportedMerge) throw new FormatException("Unsupported row span or unexpected column.");
        if (row.Cells.All(string.IsNullOrWhiteSpace)) return "blank";
        if (label.Length == 0) throw new FormatException("Missing label.");
        if (label.Equals("ASSET", StringComparison.OrdinalIgnoreCase))
        {
            dateKind = date.ToUpperInvariant() switch
            {
                "DATE OF APPLICATION" => "dateOfApplication",
                "LAST UPDATED" => "lastUpdated",
                _ => throw new FormatException($"Unknown fourth column '{date}'.")
            };
            if (life.ToUpperInvariant() is not ("LIFE (YEARS)" or "LIFE (IN YEARS)") ||
                markers.ToUpperInvariant() is not ("REVIEWED" or "REVIEW") ||
                (source.Column4 != null && source.Column4 != dateKind))
                throw new FormatException("Column headings do not match the source descriptor.");
            header = Context(row, "header");
            return "header";
        }

        if (row.Cells.Skip(1).All(string.IsNullOrWhiteSpace))
        {
            if (label.StartsWith("Note:", StringComparison.OrdinalIgnoreCase) ||
                label.StartsWith("Note where ", StringComparison.OrdinalIgnoreCase))
                return "note";
            if (section == "B" && label.Length == 1 && char.IsAsciiLetterUpper(label[0]))
            {
                parents.Clear();
                heading = Context(row, "divider");
                return "divider";
            }
            if (section == "A" && row.Cells.Length < 4 &&
                Heading.Match(compilation ? CompilationParser.IndustryText(label) : label) is { Success: true } h)
            {
                industry = ParseIndustry(h);
                heading = Context(row, "industry");
                parents.Clear();
                // Early compilations have a single column key for the whole section.
                if (!compilation) header = null;
                return "industry";
            }
        }

        if (header is null || dateKind is null || (section == "A" && industry is null))
            throw new FormatException("Missing header or inherited industry.");
        if (row.Cells.Length < 4) throw new FormatException("Missing columns.");
        while (parents.Count > 0 && parents[^1].Depth >= row.Indent) parents.RemoveAt(parents.Count - 1);
        var path = parents.Select(p => p.Label).ToArray();
        DateOnly? parsedDate = null;
        if (date.Length > 0)
        {
            if (compilation) date = CompilationParser.ReviewDate(row, date, diagnostics);
            if (!DateOnly.TryParseExact(DateSpacing.Replace(date, " "), ["d MMM yyyy", "d MMMM yyyy", "yyyy-MM-dd"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                throw new FormatException($"Unrecognised date '{date}'.");
            parsedDate = value;
        }
        if (life.Length == 0)
        {
            if (markers.Length > 0 && !(compilation && markers == "*"))
                throw new FormatException("Missing life for marked row.");
            var match = (compilation ? CompilationParser.Referral : Referral).Match(label);
            // A terminal colon can also occur on an old "use any relevant determinations" referral.
            bool groupHeading = label.EndsWith(':') && (!compilation || hasChildren);
            if (groupHeading || hasChildren && !match.Success)
            {
                var group = label.TrimEnd(':').Trim();
                if (group.Length == 0) throw new FormatException("Empty parent.");
                parents.Add((row.Indent, group, Context(row, "parent")));
                return "parent";
            }
            if ((!compilation && date.Length > 0) || !match.Success)
                throw new FormatException("Expected numeric life, heading or referral.");
            string left = label[..match.Index].TrimEnd(' ', '–', '-', '—', '(');
            string target = label[(match.Index + (match.Value.Equals("see", StringComparison.OrdinalIgnoreCase)
                ? match.Length : 0))..].Trim();
            if (target.Length == 0) throw new FormatException("Missing referral target.");
            Emit(row, "crossReference", left.Length == 0 ? label : left, path, new CrossReference(section, industry, path, target));
            return "crossReference";
        }

        var years = Years.Parse(life);
        var published = ParseMarkers(row, industry, compilation ? source.SourceId : null, diagnostics);
        Emit(row, "effectiveLife", label, path,
            new EffectiveLife(section, industry, path, years, published, new(dateKind, parsedDate)));
        counts[section] = counts.GetValueOrDefault(section) + 1;
        return "effectiveLife";
    }

    /// <summary>Projects only the two effective-life markers. The full cell stays in the row evidence.</summary>
    internal static string[] ParseMarkers(PhysicalRow row, Industry? industry, string? compilationId,
        List<Diagnostic> diagnostics)
    {
        var markers = Clean(row.Cell(2));
        var flags = markers.Replace(" ", "");
        if (flags == "*+" && row is { Section: "A", TableIndex: 11, RowIndex: 11, Label: "Feed bins (including hay racks)" }
            && industry is { Label: "Beef cattle farming", CodeRanges: [{ From: "01420", To: "01420" }] }
            && compilationId is "F2017C00490" or "F2018C00408" or "F2019C00589" or "F2020C00333" or "F2020C00565")
        {
            diagnostics.Add(new("historicalMarker",
                $"{row.Position} '+' identifies a separate primary production provision (F2017L00746 s 4). " +
                "F2021L00908 Schedule 1 item 8 removed it without changing the life. See explanatory statement " +
                "paragraph 11. The raw marker is preserved. No eligibility is inferred.", false));
            flags = "*";
        }
        if (flags.Any(c => c is not ('*' or '#')) || flags.Distinct().Count() != flags.Length)
            diagnostics.Add(new("marker", $"{row.Position} unexpected markers '{markers}'. Check original row."));
        return new[] { "*", "#" }.Where(flags.Contains).ToArray();
    }

    static Industry ParseIndustry(Match heading)
    {
        var ranges = Regex.Split(heading.Groups[2].Value, @"\s+and\s+|,\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)
            .Select(value =>
            {
                var ends = Regex.Split(value, @"\s*(?:to|–|-)\s*", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
                if (ends.Length > 2 || ends.Any(x => x.Length == 0 || !x.All(char.IsAsciiDigit)) ||
                    ends[0].Length != ends[^1].Length || string.CompareOrdinal(ends[0], ends[^1]) > 0)
                    throw new FormatException("Invalid industry code range.");
                return new CodeRange(ends[0], ends[^1]);
            });
        return new(heading.Groups[1].Value.Trim(), ranges.ToArray());
    }

    Evidence Context(PhysicalRow row, string role) => new(source.SourceId, row.Locator,
        Wire.Element(new { role, text = string.Join(" | ", row.Cells), indent = row.Indent }));

    // All archive layouts and current editions must produce the same key for the same asset.
    internal static (string Id, string NormalisedLabel) Identity(DatasetDefinition dataset, string type,
        string section, Industry? industry, string[] path, string label)
    {
        static string Key(string value) => value.Normalize(NormalizationForm.FormC).ToUpperInvariant();
        var identity = new
        {
            dataset = dataset.Id, type, section,
            industry = industry == null ? null : Key(industry.Label),
            ranges = industry?.CodeRanges.OrderBy(c => c.From, StringComparer.Ordinal).ThenBy(c => c.To, StringComparer.Ordinal),
            path = path.Select(Key), label = Key(label)
        };
        return (Wire.Digest(JsonSerializer.SerializeToUtf8Bytes(identity, Wire.Json)), identity.label);
    }

    void Emit<T>(PhysicalRow row, string type, string label, string[] path, T payload)
    {
        var (id, normalisedLabel) = Identity(dataset, type, section, industry, path, label);
        if (!identities.Add(id) && !compilation) diagnostics.Add(new("duplicate", $"{row.Position} duplicate identity {id} ({label})."));
        var raw = Wire.Element(new
        {
            label = row.Cell(0), life = row.Cell(1), markers = row.Cell(2), date = row.Cell(3),
            indent = row.Indent, normalisedLabel
        });
        List<Evidence> evidence = [new(source.SourceId, row.Locator, raw)];
        if (heading != null) evidence.Add(heading);
        evidence.Add(header!);
        evidence.AddRange(parents.Select(p => p.Evidence));
        records.Add(new(dataset.Id, type, 1, id, label, Wire.Element(payload), [.. evidence]));
    }
}

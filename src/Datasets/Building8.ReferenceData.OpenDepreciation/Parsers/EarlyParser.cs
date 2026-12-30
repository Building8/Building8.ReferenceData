using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using Building8.ReferenceData.Abstractions;
using static Building8.ReferenceData.OpenDepreciation.EarlyLayout;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>Interprets a dated TR 2000/18 schedule and any applicable amending tables.</summary>
internal sealed class EarlyParser(DatasetDefinition dataset, SourceEdition source)
{
    const RegexOptions IgnoreCase = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    static readonly Regex Heading = new(
        @"^(.+?)\s*\(\s*(\d{5}(?:\s*(?:to|and|-)\s*\d{5})?)\s*\)(?:\s+and\s+\(\s*(\d{5}(?:\s*(?:to|-)\s*\d{5})?)\s*\))?$", IgnoreCase);
    static readonly Regex Referral = new(@"\b(see|use any relevant)\b", IgnoreCase);
    static readonly Regex DateSpacing = new(@"(?<=[0-9])(?=[a-zA-Z])");

    readonly List<DataRecord> records = [];
    readonly List<LedgerRow> ledger = [];
    readonly List<Diagnostic> diagnostics = [];
    readonly List<(int Depth, string Label, Evidence Evidence)> parents = [];
    Industry? industry;
    Evidence? heading;
    Evidence? header;
    string section = "";

    /// <summary>Reads one reviewed edition. All amendment bytes are keyed by Register identifier.</summary>
    internal static ParseResult Parse(DatasetDefinition dataset, SourceEdition source, byte[] bytes,
        CancellationToken token, IReadOnlyDictionary<string, byte[]>? amendments = null)
    {
        token.ThrowIfCancellationRequested();
        try
        {
            var rows = EarlyLayout.Read(source.SourceId, bytes, amendments, token);
            return new EarlyParser(dataset, source).Read(rows, token);
        }
        catch (Exception ex) when (ex is FormatException or DecoderFallbackException)
        {
            return new([], [new("ruling", ex.Message)], []);
        }
    }

    ParseResult Read(List<Row> rows, CancellationToken token)
    {
        for (int i = 0; i < rows.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var row = rows[i];
            if (section != row.Original.Section)
            {
                section = row.Original.Section;
                industry = null;
                heading = header = null;
                parents.Clear();
            }
            string kind;
            int prior = records.Count;
            try
            {
                bool hasChildren = i + 1 < rows.Count && rows[i + 1].Original.Section == section &&
                    rows[i + 1].Original.Indent > row.Original.Indent;
                kind = row.Omission != null ? "omitted" : Classify(row, hasChildren);
            }
            catch (Exception ex) when (ex is FormatException or OverflowException)
            {
                diagnostics.Add(new("unclassified", $"{row.Original.Position} {row.Label}: {ex.Message}"));
                kind = "unclassified";
            }
            string context = row.Omission != null ? row.Omission + " | " + row.Label :
                industry == null ? row.Label : industry.Label + " | " + row.Label;
            ledger.Add(new(row.Locator, kind, prior < records.Count ? [records[^1].Id] : [], section, context));
        }
        CompilationParser.CombineRepeatedSection(records, diagnostics);
        int referrals = ledger.Count(r => r.Classification == "crossReference");
        if (referrals > 0)
            diagnostics.Add(new("unresolvedReference", $"{referrals} referrals retained as text.", false));
        return new([.. records], [.. diagnostics], [.. ledger]);
    }

    string Classify(Row row, bool hasChildren)
    {
        var raw = row.Original;
        string label = row.Label;
        if (raw.Cells.All(string.IsNullOrWhiteSpace)) return "blank";
        if (label.Length == 0 || raw.Cells.Length > 4) throw new FormatException("Unexpected ruling columns.");
        if (label == "ASSET")
        {
            if (row.Life.Replace(" ", "") != "LIFE(YEARS)" || row.Markers != "REVIEWED" ||
                row.Date != "DATE OF APPLICATION" || source.Column4 is not (null or "dateOfApplication"))
                throw new FormatException("Unexpected column heading.");
            header = Context(row, "header");
            return "header";
        }
        if (raw.Cells.Length == 1)
        {
            if (label.StartsWith("Note where ", StringComparison.OrdinalIgnoreCase)) return "note";
            if (section == "B" && label.Length == 1 && char.IsAsciiLetterUpper(label[0]))
            {
                parents.Clear();
                heading = Context(row, "divider");
                return "divider";
            }
            if (section == "A" && ParseIndustry(label) is { } next)
            {
                parents.Clear();
                industry = next;
                heading = Context(row, "industry");
                return "industry";
            }
        }
        if (header == null || section == "A" && industry == null)
            throw new FormatException("Missing header or industry.");

        while (parents.Count > 0 && parents[^1].Depth >= raw.Indent) parents.RemoveAt(parents.Count - 1);
        var path = parents.Select(p => p.Label).ToArray();
        var (life, flags, date) = ReviewedValues(row);
        if (flags is not ("" or "*" or "* #")) throw new FormatException("Unknown review marker.");
        DateOnly? applied = null;
        if (date.Length > 0)
        {
            if (!DateOnly.TryParseExact(DateSpacing.Replace(date, " "), ["d MMM yyyy", "d MMMM yyyy"],
                CultureInfo.InvariantCulture, DateTimeStyles.None, out var value))
                throw new FormatException($"Invalid date '{date}'.");
            applied = value;
        }

        if (life.Length == 0)
        {
            var match = Referral.Match(label);
            if (!match.Success && hasChildren)
            {
                parents.Add((raw.Indent, label.TrimEnd(':').Trim(), Context(row, "parent")));
                return "parent";
            }
            if (!match.Success) throw new FormatException("Expected a heading with children or a reference.");
            var left = label[..match.Index].TrimEnd(' ', '-', '–', '(', '.');
            int skip = match.Value.Equals("see", StringComparison.OrdinalIgnoreCase) ? match.Length : 0;
            string target = label[(match.Index + skip)..].Trim();
            if (target.Length == 0) throw new FormatException("Missing referral target.");
            Emit(row, "crossReference", left.Length == 0 ? label : left, path,
                new CrossReference(section, industry, path, target));
            return "crossReference";
        }

        if (raw.Cells.Length != 4) throw new FormatException("Incomplete numeric row.");
        Emit(row, "effectiveLife", label, path, new EffectiveLife(section, industry, path, Years.Parse(life),
            flags.Split(' ', StringSplitOptions.RemoveEmptyEntries), new("dateOfApplication", applied)));
        // The original air-conditioning schedule assigns a life to Central type AND
        // to its indented Structural alterations and additions entry.
        if (hasChildren && label == "Central type (including ducting and vents)")
            parents.Add((raw.Indent, label, Context(row, "parent")));
        return "effectiveLife";
    }

    Industry? ParseIndustry(string label)
    {
        // C0-C3 print six digits at the end of the first coal range. C4 Table 16 row 5
        // supplies the five-digit endpoint. Preserve the original in the heading evidence.
        if (source.SourceId is "TR200018C0" or "TR200018C2" or "TR200018C3" &&
            label.Contains("11010 to 110202", StringComparison.Ordinal))
        {
            label = label.Replace("11010 to 110202", "11010 to 11020");
            diagnostics.Add(new("industryEndpoint", "Coal mining 110202 indexed as 11020 per July 2002 Table A.", false));
        }
        var match = Heading.Match(label);
        if (!match.Success) return null;
        List<CodeRange> ranges = [];
        foreach (var codes in match.Groups.Cast<Group>().Skip(2).Where(g => g.Success))
            foreach (var group in Regex.Split(codes.Value, @"\s+and\s+", IgnoreCase))
            {
                var ends = Regex.Split(group, @"\s*(?:to|-)\s*", IgnoreCase);
                if (string.CompareOrdinal(ends[0], ends[^1]) > 0) throw new FormatException("Reversed code range.");
                ranges.Add(new(ends[0], ends[^1]));
            }
        return new(match.Groups[1].Value.Trim(), [.. ranges]);
    }

    // These specific print artefacts were checked against the preceding and succeeding
    // schedules. The unmodified cells, including damaged fractions, stay in evidence.
    (string Life, string Flags, string Date) ReviewedValues(Row row)
    {
        var raw = row.Original;
        string life = row.Life, flags = row.Markers, date = row.Date;
        if (source.SourceId == "TR200018C2")
        {
            if (raw.TableIndex == 5 && raw.RowIndex is 689 or 771 && life == "131/3") life = "13 1/3";
            if (raw.TableIndex == 6 && raw.RowIndex is 321 or 322 && flags == "1/3") flags = "";
            if (raw.TableIndex == 6 && raw.RowIndex == 323 && life == "1/3" && flags == "1/3" && date == "1/3")
                return ("", "", ""); // Telephone Installations is a heading.
        }
        if (source.SourceId is "TR200018C4" or "TR200018C5")
            life = life switch { "51/2" => "5 1/2", "71/2" => "7 1/2", "47 12;" => "47 1/2", _ => life };
        if (source.SourceId is "TR200018C8" or "TR200018C8Q4")
            date = CompilationParser.ReviewDate(raw, date, diagnostics);
        return (life, flags, date);
    }

    Evidence Context(Row row, string role) => new(source.SourceId, row.Locator,
        Wire.Element(new { role, text = string.Join(" | ", row.Original.Cells), indent = row.Original.Indent }));

    void Emit<T>(Row row, string type, string label, string[] path, T payload)
    {
        var (id, normalisedLabel) = ScheduleParser.Identity(dataset, type, section, industry, path, label);
        var raw = row.Original;
        List<Evidence> evidence = [new(source.SourceId, row.Locator, Wire.Element(new
        {
            label = raw.Cell(0), life = raw.Cell(1), markers = raw.Cell(2), date = raw.Cell(3),
            indent = raw.Indent, normalisedLabel
        }))];
        if (heading != null) evidence.Add(heading);
        evidence.Add(header!);
        evidence.AddRange(parents.Select(p => p.Evidence));
        if (row.Supersedes != null) evidence.Add(Context(row.Supersedes, "superseded"));
        records.Add(new(dataset.Id, type, 1, id, label, Wire.Element(payload), [.. evidence]));
    }
}

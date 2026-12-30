using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using Building8.ReferenceData.Abstractions;
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>Interprets the original Word layouts used before July 2021.</summary>
/// <remarks>Called after the archive has verified the original bytes, part order and dates.</remarks>
internal static class CompilationParser
{
    private sealed record Adjustment(string Reason, int[] Indents, Dictionary<string, string> Positions);
    private sealed record Decision(string Position, int[] Indents, string Reason);
    private static readonly ILookup<string, Decision> Layout = JsonSerializer
        .Deserialize<Adjustment[]>(OpenDepreciationDataset.Resource("compilation-layout.json"), Wire.Json)!
        .SelectMany(group => group.Positions.Select(position =>
            (position.Key, Change: new Decision(position.Value, group.Indents, group.Reason))))
        .ToLookup(item => item.Key, item => item.Change, StringComparer.Ordinal);

    /// <summary>Fingerprint only the decisions for this edition. Reviews of other editions cannot affect it.</summary>
    internal static string? LayoutDigest(string sourceId) => Layout.Contains(sourceId)
        ? Wire.Digest(JsonSerializer.SerializeToUtf8Bytes(Layout[sourceId].ToArray(), Wire.Json))
        : null;

    internal static readonly Regex Referral = new(
        @"\b(see|use (?:any|the relevant)|may rely|may (?:also )?use|should use|refer to)\b",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    private static readonly Regex TabWidth = new(@"width:\s*(\d+(?:\.\d+)?)pt", RegexOptions.IgnoreCase);
    private static readonly Regex Raised = new(@"vertical-align:\s*[1-9]\d*(?:\.\d+)?pt", RegexOptions.IgnoreCase);

    /// <summary>Some early mixed fractions raise their numerator by two points instead of using superscript.</summary>
    internal static bool RaisedNumerator(IElement element) => Raised.IsMatch(element.GetAttribute("style") ?? "");

    /// <summary>Classify every schedule row from one reviewed edition's joined HTML volumes.</summary>
    /// <exception cref="OperationCanceledException">Cancellation was requested between rows.</exception>
    internal static ParseResult Parse(DatasetDefinition dataset, SourceEdition source, byte[] bytes, CancellationToken token) =>
        new ScheduleParser(dataset, source, compilation: true).Read(bytes, token);

    /// <summary>Ignore Word's empty leading grid cells before locating the label and superscript life spans.</summary>
    internal static IHtmlTableCellElement[] RemoveSpacers(IHtmlTableCellElement[] cells)
    {
        var start = 0;
        while (start + 1 < cells.Length && cells[start].ChildElementCount == 0 &&
               cells[start].RowSpan == 1 && string.IsNullOrWhiteSpace(cells[start].TextContent))
            start++;
        return start == 0 ? cells : cells[start..];
    }

    /// <summary>Word sometimes encodes two tabs as a single 28.35 pt blank span.</summary>
    internal static int Depth(IHtmlTableCellElement cell, int fallback)
    {
        var first = cell.FirstElementChild;
        if (first == null) return fallback;
        double width = 0;
        foreach (var span in first.Children)
        {
            if (span.LocalName != "span" || !string.IsNullOrWhiteSpace(span.TextContent)) break;
            var tab = TabWidth.Match(span.GetAttribute("style") ?? "");
            if (tab.Success) width += double.Parse(tab.Groups[1].Value, CultureInfo.InvariantCulture);
        }
        return width > 0 ? (int)Math.Clamp(Math.Round(width / 14.17), 1, 64) : fallback;
    }

    /// <summary>Collapse multiple parenthesised code groups for parsing, keeping original text as evidence.</summary>
    internal static string IndustryText(string label)
    {
        // A non-breaking hyphen in a printed industry name belongs to its identity.
        var ranges = Regex.Replace(label, @"(?<=\d)‑(?=\d)", "-");
        ranges = Regex.Replace(ranges, @"(?<=\d) +\)", ")");
        return Regex.Replace(ranges, @"(?<=\d)\)\s+and\s+\((?=\d)", " and ", RegexOptions.IgnoreCase);
    }

    /// <summary>Recognise specific date printing errors. The source string remains on the evidence row.</summary>
    internal static string ReviewDate(PhysicalRow row, string date, List<Diagnostic> diagnostics)
    {
        var reviewed = (row.Label, date) switch
        {
            ("Window blinds, internal", "1 Jul 2004`") => "1 Jul 2004",
            ("Exposure lights", "I Jul 2005" or "I Jan 2006") => "1" + date[1..],
            _ => date
        };
        if (reviewed != date)
            diagnostics.Add(new("datePrinting", $"{row.Position} '{date}' read as '{reviewed}'.", false));
        return reviewed;
    }

    /// <summary>Early compilations print the same logging schedule twice, with different capitalisation.</summary>
    /// <remarks>Keep both ledger entries and their complete source evidence. Any conflicting values block release.</remarks>
    internal static void CombineRepeatedSection(List<DataRecord> records, List<Diagnostic> diagnostics)
    {
        var positions = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < records.Count; i++)
        {
            var current = records[i];
            if (positions.TryAdd(current.Id, i)) continue;
            var index = positions[current.Id];
            var prior = records[index];
            if (current.RecordType != "effectiveLife" || current.Label != prior.Label ||
                current.Data.GetProperty("table").GetString() != "A" ||
                !string.Equals(current.Data.GetProperty("industry").GetProperty("label").GetString(), "Forestry and logging", StringComparison.OrdinalIgnoreCase) ||
                !string.Equals(prior.Data.GetRawText(), current.Data.GetRawText(), StringComparison.OrdinalIgnoreCase))
            {
                diagnostics.Add(new("duplicate", $"Duplicate identity {current.Id} ({current.Label})."));
                continue;
            }
            records[index] = prior with { Evidence = [.. prior.Evidence, .. current.Evidence] };
            records.RemoveAt(i--);
        }
    }

    /// <summary>Apply reviewed tab stops only to a verified edition. A run cannot cross a physical table.</summary>
    internal static void ReviewLayout(string sourceId, List<PhysicalRow> rows, List<Diagnostic> diagnostics)
    {
        if (!Layout.Contains(sourceId)) return;
        var positions = rows.Select((row, index) => (row.Position, index)).ToDictionary(r => r.Position, r => r.index);
        HashSet<int> adjusted = [];
        foreach (var decision in Layout[sourceId])
        {
            var levels = decision.Indents;
            if (string.IsNullOrWhiteSpace(decision.Reason) || levels.Length == 0 ||
                !positions.TryGetValue(decision.Position, out var start) || start + levels.Length > rows.Count ||
                rows[start].TableIndex != rows[start + levels.Length - 1].TableIndex)
            {
                diagnostics.Add(new("invalidReview", $"Invalid layout decision at {decision.Position}."));
                continue;
            }
            for (int offset = 0; offset < levels.Length; offset++)
            {
                int index = start + offset;
                if (levels[offset] is < 0 or > 64 || !adjusted.Add(index))
                    diagnostics.Add(new("invalidReview", $"Invalid or repeated indent at {rows[index].Position}."));
                else
                    rows[index] = rows[index] with { Indent = levels[offset] };
            }
        }
        diagnostics.Add(new("reviewedLayout", $"{adjusted.Count} reviewed rows in sources/compilation-layout.json.", false));
    }
}

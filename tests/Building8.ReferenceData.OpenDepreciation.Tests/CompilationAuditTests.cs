using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

/// <summary>Independently audits the cached 2005–2020 XHTML against the selected NDJSON releases.</summary>
public sealed class CompilationAuditTests
{
    /// <summary>One case per historical Register edition, excluding the earlier ATO rulings.</summary>
    public static TheoryData<string> Editions => new(HistoricalSchedules.Reviews.Values
        .Where(review => !review.IsRuling).Select(review => review.Source.SourceId));

    /// <summary>Checks every physical schedule row count and every emitted numeric or referral locator.</summary>
    /// <param name="sourceId">Edition whose original bytes and approved release must be available locally.</param>
    [Theory, MemberData(nameof(Editions)), Trait("Category", "Compilations")]
    public void ReconcileCachedCompilation(string sourceId)
    {
        Assert.Equal(20, Editions.Count);
        var root = Environment.GetEnvironmentVariable("REFERENCE_CATALOGUE")
            ?? Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts/government");
        var revision = JsonSerializer.Deserialize<string>(File.ReadAllText(Path.Combine(root, "current.json")))!;
        Assert.Matches("^[0-9a-f]{64}$", revision);
        var bytes = File.ReadAllBytes(Path.Combine(root, "catalogues", revision, "catalogue.json"));
        Assert.Equal(revision, Wire.Digest(bytes));
        var selection = JsonSerializer.Deserialize<Selection>(bytes, Wire.Json)!;
        var approval = Assert.Single(selection.Releases, a => a.Selected &&
            a.Descriptor.Dataset == "au.ato.effective-life" && a.Descriptor.Source.SourceId == sourceId);
        var review = HistoricalSchedules.Reviews[sourceId];
        Assert.Equal(review.Source, approval.Descriptor.Source);
        Assert.Matches("^[0-9a-f]{64}$", approval.ReleaseId);
        var hash = approval.Descriptor.SourceSha256;
        Assert.Matches("^[0-9a-f]{64}$", hash);
        var original = File.ReadAllBytes(Path.Combine(root, "private", hash, "original"));
        Assert.Equal(hash, Wire.Digest(original));
        var rows = ReadSchedules(original, review.Files);
        CheckTotals(rows, "A", review.TableA);
        CheckTotals(rows, "B", review.TableB);

        var path = Path.Combine(root, "releases", approval.ReleaseId, "records.ndjson");
        Assert.Equal(approval.Descriptor.ContentSha256, Wire.Digest(File.ReadAllBytes(path)));
        var remaining = rows.Where(r => r.Numeric || r.Referral).ToDictionary(r => (r.Table, r.Number));
        var counts = new Dictionary<(string Section, string Type), int>();
        foreach (var line in File.ReadLines(path))
        {
            var record = JsonSerializer.Deserialize<DataRecord>(line, Wire.Json)!;
            var section = record.Data.GetProperty("table").GetString()!;
            var key = (section, record.RecordType);
            counts[key] = counts.GetValueOrDefault(key) + 1;
            Assert.True(record.Evidence[0].Raw.TryGetProperty("label", out _));
            // A repeated source section contributes two sets of leaf and context evidence.
            foreach (var evidence in record.Evidence.Where(e => e.Raw.TryGetProperty("label", out _)))
            {
                var table = evidence.Locator.GetProperty("tableIndex").GetInt32();
                var number = evidence.Locator.GetProperty("rowIndex").GetInt32();
                Assert.True(remaining.Remove((table, number), out var row), $"Unexpected or repeated row {table}:{number}");
                Assert.Equal(sourceId, evidence.SourceId);
                Assert.Equal(row.Section, section);
                Assert.Equal(row.Numeric ? "effectiveLife" : "crossReference", record.RecordType);
                Assert.Equal(row.Cells[0], evidence.Raw.GetProperty("label").GetString()!.Trim(), ignoreAllWhiteSpace: true);
                if (row.Numeric) CheckLife(row.Cells, record, evidence);
            }
        }
        Assert.Empty(remaining);
        foreach (var (section, baseline) in new[] { ("A", review.TableA), ("B", review.TableB) })
        {
            Assert.Equal(baseline.Lives, counts[(section, "effectiveLife")]);
            Assert.Equal(baseline.Referrals, counts.GetValueOrDefault((section, "crossReference")));
        }
    }

    private sealed record Row(string Section, int Table, int Number, string[] Cells)
    {
        public bool Numeric => Cells.Length >= 2 && Cells[1].Length > 0 && char.IsNumber(Cells[1][0]);

        // Some headings also contain "see". A terminal colon on the rail referral is genuine.
        public bool Referral => !Numeric && Cells.Length > 0 &&
            !Cells[0].StartsWith("Note:", StringComparison.OrdinalIgnoreCase) &&
            (!Cells[0].EndsWith(':') || Cells[0].Contains("use any relevant determinations", StringComparison.OrdinalIgnoreCase)) &&
            Regex.IsMatch(Cells[0], @"\b(see|use any (applicable|relevant)|use the relevant|refer to|may rely|should use|may (also )?use)\b",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    }

    // XML parsing keeps this count independent of the HTML adapter and its layout repairs.
    private static List<Row> ReadSchedules(byte[] bytes, HistoricalSchedules.Document[] parts)
    {
        List<Row> rows = [];
        int start = 0, table = 0;
        foreach (var part in parts)
        {
            Assert.Equal(part.Sha256, Convert.ToHexStringLower(SHA256.HashData(bytes.AsSpan(start, part.Length))));
            using var stream = new MemoryStream(bytes, start, part.Length, writable: false);
            using var xml = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            var doc = XDocument.Load(xml, LoadOptions.PreserveWhitespace);
            var ns = doc.Root!.Name.Namespace;
            int prior = table;
            string? section = null;
            foreach (var element in doc.Descendants(ns + "body").Single().Descendants())
            {
                if (element.Name == ns + "table")
                {
                    table++;
                    if (section == null) continue;
                    int number = 0;
                    foreach (var tr in element.Descendants(ns + "tr"))
                    {
                        var cells = tr.Elements().Select(Text).SkipWhile(string.IsNullOrEmpty).ToArray();
                        rows.Add(new(section, table, ++number, cells));
                    }
                }
                else if (element.Name.LocalName is "p" or "h1" or "h2" or "h3" or "h4" or "h5"
                    && !element.Ancestors(ns + "table").Any())
                {
                    string text = Text(element);
                    if (text.StartsWith("Table A as at", StringComparison.OrdinalIgnoreCase)) section = "A";
                    if (text.StartsWith("Table B as at", StringComparison.OrdinalIgnoreCase)) section = "B";
                    if (text == "Endnotes" || text.StartsWith("Notes to the Income Tax", StringComparison.OrdinalIgnoreCase))
                        section = null;
                }
            }
            Assert.Equal(part.Tables, table - prior);
            start += part.Length;
        }
        Assert.Equal(bytes.Length, start);
        return rows;

        static string Text(XElement cell) => Regex.Replace(cell.Value, @"\s+", " ").Trim();
    }

    private static void CheckTotals(List<Row> rows, string section, HistoricalSchedules.Baseline expected)
    {
        var physical = rows.Where(r => r.Section == section).ToArray();
        int lives = physical.Count(r => r.Numeric);
        // Three early editions print the Forestry table twice with different capitalisation.
        // Only discount repeats when all cells agree. Still reconcile both sets of locators.
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var table in physical.GroupBy(r => r.Table).Where(t => t.Any(r => r.Numeric)))
        {
            string body = string.Join('\n', table.Select(r => string.Join('\t', r.Cells)));
            if (seen.Add(body)) continue;
            Assert.StartsWith("Forestry and logging", body, StringComparison.OrdinalIgnoreCase);
            lives -= table.Count(r => r.Numeric);
        }
        Assert.Equal(expected, new HistoricalSchedules.Baseline(physical.Length, lives, physical.Count(r => r.Referral)));
    }

    private static void CheckLife(string[] cells, DataRecord record, Evidence evidence)
    {
        var data = record.Data.Deserialize<EffectiveLife>(Wire.Json)!;
        // Flattened XML joins raised numerators to whole years. These editions contain
        // only halves and thirds, with one numerator digit and one denominator digit.
        string text = cells[1].Replace("½", "1/2");
        Years years;
        if (!text.Contains('/')) years = new(int.Parse(text, CultureInfo.InvariantCulture), 1);
        else
        {
            Assert.Contains(text[^3..], new[] { "1/2", "1/3", "2/3" });
            int whole = int.Parse("0" + text[..^3], CultureInfo.InvariantCulture);
            int denominator = text[^1] - '0';
            years = new(whole * denominator + (text[^3] - '0'), denominator);
        }
        Assert.Equal(years, data.LifeYears);
        string date = cells[3].TrimEnd('\u0060').Replace("I ", "1 ").Replace("1Jul ", "1 Jul ");
        DateOnly? expected = date.Length == 0 ? null :
            DateOnly.ParseExact(date, ["d MMM yyyy", "d MMMM yyyy"], CultureInfo.InvariantCulture);
        Assert.Equal(new SourceDate("dateOfApplication", expected), data.SourceDate);
        string flags = cells[2].Replace(" ", "");
        if (flags == "*+")
        {
            Assert.Equal("Feed bins (including hay racks)", record.Label);
            Assert.Contains("*+", evidence.Raw.GetProperty("markers").GetString());
            flags = "*";
        }
        Assert.Equal(flags, string.Concat(data.Markers));
    }
}

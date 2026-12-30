using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

/// <summary>Checks archival evidence without registering any partial schedules as complete editions.</summary>
public sealed class ArchiveTests
{
    private sealed record ArchivedText(string Id, string Kind, DateOnly Commencement, string Url, string Sha256, int Tables);

    /// <summary>Replays the original instrument and ten amendments, including both changes to Table B in items 7 and 8.</summary>
    [Fact, Trait("Category", "Archive")]
    public async Task EarlyTextsPreserveOriginalValuesAndTheJanuary2003Replacement()
    {
        var root = Path.GetFullPath("../../../../../", AppContext.BaseDirectory);
        var path = Path.Combine(root, "sources", "early-history.json");
        var texts = JsonSerializer.Deserialize<ArchivedText[]>(await File.ReadAllBytesAsync(path), Wire.Json)!;
        Assert.Equal(11, texts.Select(t => t.Id).Distinct().Count());
        Assert.Equal("F2005B01944", Assert.Single(texts, t => t.Kind == "principal").Id);
        Assert.Equal(10, texts.Count(t => t.Kind == "amendment"));
        Assert.Equal(new DateOnly(2003, 1, 1), Assert.Single(texts, t => t.Id == "F2005B01735").Commencement);
        var replay = Environment.GetEnvironmentVariable("REGISTER_ARCHIVE");
        foreach (var text in texts)
        {
            Assert.DoesNotContain(FederalRegister.Editions, e => e.SourceId == text.Id);
            Assert.Matches(@"^F[0-9]{4}B[0-9]{5}$", text.Id);
            Assert.StartsWith($"https://www.legislation.gov.au/{text.Id}/asmade/", text.Url);
            var bytes = replay is null
                ? (await RegisterHttp.ReadAsync(new(text.Url), null, 32 * 1024 * 1024, CancellationToken.None))!.Bytes
                : await File.ReadAllBytesAsync(Path.Combine(replay, text.Id + ".html"));
            Assert.True(Wire.Digest(bytes) == text.Sha256, $"Recheck changed bytes for {text.Id} before using the archive.");
            using var input = new MemoryStream(bytes);
            using var reader = XmlReader.Create(input, new XmlReaderSettings { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
            var body = XDocument.Load(reader).Root!;
            var tables = body.Descendants(body.Name.Namespace + "table").ToArray();
            Assert.Equal(text.Tables, tables.Length);
            var date = text.Commencement.ToString("d MMMM yyyy", CultureInfo.InvariantCulture);
            Assert.Matches(@"Commencement This Determination (commences|is taken to have commenced) on " + date + @"\.",
                Clean(body.Value));

            const string escalators = "Escalators (machinery and their moving parts)";
            if (text.Id == "F2005B01944")
            {
                CheckRow(tables[47], 7, escalators, new Years(50, 3), "", "1 Jan 2001");
                CheckOriginalLifts(tables[54], 26);
            }
            if (text.Id == "F2005B01735")
            {
                // An amendment contains both the omitted and inserted values in separate tables.
                AssertOperation(tables[10], "omit");
                AssertOperation(tables[11], "insert");
                CheckRow(tables[10], 1, escalators, new Years(50, 3), "", "1 Jan 2001");
                CheckRow(tables[11], 1, escalators, new Years(20, 1), "*", "1 Jan 2003");
                AssertOperation(tables[12], "omit");
                AssertOperation(tables[13], "insert");
                CheckOriginalLifts(tables[12], 1);
                CheckRow(tables[13], 1, "Lifts (including dumbwaiters, hydraulic lifts and traction lifts)",
                    new Years(30, 1), "*", "1 Jan 2003");
            }
        }
    }

    private static string Clean(string text) => Regex.Replace(text, @"\s+", " ").Trim();

    private static void AssertOperation(XElement table, string verb) =>
        Assert.Equal(verb, table.ElementsBeforeSelf().Select(e => Clean(e.Value)).Last(s => s.Length > 0));

    private static void CheckOriginalLifts(XElement table, int heading)
    {
        Assert.Equal("Lifts and Elevators:", Clean(Cells(table, heading)[0].Value));
        CheckRow(table, heading + 1, "Electric", new Years(50, 3), "", "1 Jan 2001");
        CheckRow(table, heading + 2, "Hydraulic", new Years(20, 1), "", "1 Jan 2001");
    }

    private static XElement[] Cells(XElement table, int row) => table.Descendants(table.Name.Namespace + "tr")
        .ElementAt(row - 1).Elements(table.Name.Namespace + "td").ToArray();

    private static void CheckRow(XElement table, int row, string label, Years expected, string marker, string date)
    {
        var cells = Cells(table, row);
        Assert.Equal(4, cells.Length);
        Assert.Equal(label, Clean(cells[0].Value));
        // Word HTML places the numerator in a raised span. Reading InnerText alone turns 16 2/3 into 162/3.
        var life = new XElement(cells[1]);
        foreach (var span in life.Descendants().Where(e => ((string?)e.Attribute("style"))?.Contains("vertical-align:super") == true))
            span.AddBeforeSelf(" ");
        Assert.Equal(expected, Years.Parse(Clean(life.Value)));
        Assert.Equal(marker, Clean(cells[2].Value));
        Assert.Equal(date, Clean(cells[3].Value));
    }
}

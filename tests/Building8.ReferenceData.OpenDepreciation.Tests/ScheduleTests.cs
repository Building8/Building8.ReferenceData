using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

public sealed class ScheduleTests
{
    static readonly OpenDepreciationDataset Adapter = new(sample: true);
    static readonly SourceEdition Source = new("demo", new(2022, 7, 1), "fixture://schedule", "html");
    static string Fixture(int index) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        $"../../../../Fixtures/fixtures/ato/SIM-{index}.html"));
    static ParseResult Read(string html) => Adapter.Parse(Source, Encoding.UTF8.GetBytes(html));

    [Theory]
    [InlineData("13 1/3", 40, 3)]
    [InlineData("13⅓", 40, 3)]
    [InlineData("4.125", 33, 8)]
    [InlineData("11", 11, 1)]
    [InlineData("¾", 3, 4)]
    [InlineData("6 ⅔", 20, 3)]
    [InlineData("8 / 12", 2, 3)]
    public void ExactYears(string text, int n, int d) => Assert.Equal(new Years(n, d), Years.Parse(text));

    [Theory]
    [InlineData("0")]
    [InlineData("2 2/2")]
    [InlineData("7/0")]
    [InlineData("3¹")]
    [InlineData("1/3/4")]
    [InlineData("-2")]
    [InlineData("")]
    public void RejectInvalidValues(string text) => Assert.Throws<FormatException>(() => Years.Parse(text));

    [Theory]
    [InlineData(1, "dateOfApplication")]
    [InlineData(2, "dateOfApplication")]
    [InlineData(3, "lastUpdated")]
    public void EvidenceNamesEveryPhysicalContext(int index, string kind)
    {
        var parsed = Read(Fixture(index));
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Empty(new Validation(Adapter).Check(Source, parsed.Records));
        Assert.Equal(8, parsed.Records.Length);
        Assert.Equal(4, parsed.Records.Count(r => r.RecordType == "effectiveLife" && r.Data.GetProperty("table").GetString() == "A"));
        Assert.Equal(3, parsed.Records.Count(r => r.Data.GetProperty("table").GetString() == "B"));
        Assert.Equal(2, parsed.Records.Count(r => r.Label == "Portable"));
        Assert.Equal(2, parsed.Records.Count(r => r.Label == "Status screens"));
        var redirect = parsed.Records.Single(r => r.RecordType == "crossReference");
        Assert.Equal("Table B Signal lamps", redirect.Data.GetProperty("targetText").GetString());
        Assert.False(redirect.Data.TryGetProperty("lifeYears", out _));
        var fixedRow = parsed.Records.Single(r => r.Label == "Fixed");
        var value = fixedRow.Data.Deserialize<EffectiveLife>(Wire.Json)!;
        Assert.Equal(new Years(40, 3), value.LifeYears);
        Assert.Equal(["*", "#"], value.Markers);
        Assert.Equal(kind, value.SourceDate.Kind);
        Assert.Equal(["Finishing benches"], value.Path);
        Assert.Equal([new CodeRange("01110", "01119"), new CodeRange("08100", "08100")], value.Industry!.CodeRanges);
        Assert.Equal([index == 3 ? 4 : 5, 1, 2, 3], fixedRow.Evidence.Select(e => e.Locator.GetProperty("rowIndex").GetInt32()));
        Assert.Equal("13.333333", Adapter.Project(fixedRow)["years"]);
        Assert.Contains(new Facet("industry", "01110", "01119"), Adapter.Facets(fixedRow));
        Assert.Equal(parsed.Records.Length, parsed.Ledger.Sum(r => r.RecordIds.Length));
    }

    [Fact]
    public void IgnorePreambleAndEndnotesRecogniseContinuationSuperscriptsAndMargins()
    {
        string html = Fixture(2)
            .Replace("<body>", "<body><table><tr><td>Contents</td></tr></table>")
            .Replace("13⅓", "13<sup>1</sup>/<sub>3</sub>")
            .Replace("<td>&nbsp;Fixed", "<td style='margin-left:14pt'><b>Fixed</b>")
            .Replace("<tr><td>&nbsp;Portable", "</table><table><tr><td>&nbsp;Portable")
            .Replace("</body>", "<p>Endnotes</p><table><tr><td>Amendment</td></tr></table></body>");
        var result = Read(html);
        Assert.DoesNotContain(result.Diagnostics, d => d.Blocking);
        var row = result.Records.Single(r => r.Label == "Fixed");
        Assert.Equal(Read(Fixture(2)).Records.Single(r => r.Label == "Fixed").Id, row.Id);
        Assert.Equal(3, row.Evidence[0].Locator.GetProperty("tableIndex").GetInt32());
        Assert.Equal(2, row.Evidence[1].Locator.GetProperty("tableIndex").GetInt32());
        Assert.Equal("40", Adapter.Project(row)["yearsNumerator"]);
    }

    [Theory]
    [InlineData("13⅓", "1/0", "unclassified")]
    [InlineData("1 Jul 2017", "31 Feb 2017", "unclassified")]
    [InlineData("01110 to 01119", "01119 to 01110", "unclassified")]
    [InlineData("DATE OF APPLICATION", "DATE", "unclassified")]
    [InlineData("*#", "*!", "marker")]
    [InlineData("Yard sensors", "Portable", "duplicate")]
    [InlineData("Finishing benches:", "No value", "unclassified")]
    public void BlockLoss(string oldText, string replacement, string code)
    {
        string html = Fixture(2).Replace(oldText, replacement);
        if (replacement == "No value") html = html.Replace("&nbsp;Portable", "Portable");
        Assert.Contains(Read(html).Diagnostics, d => d.Blocking && d.Code == code);
    }

    [Fact]
    public void CssUnitCaseAndLineBreaksPreserveScopeAndFraction()
    {
        var html = Fixture(2).Replace("<td>&nbsp;Fixed", "<td style='margin-left:1EM'>Fixed")
            .Replace("13⅓", "13<span style='vertical-align:\nsuper'>1</span>/3");
        var parsed = Read(html);
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        var fixedRow = parsed.Records.Single(r => r.Label == "Fixed");
        Assert.Equal("Finishing benches", Adapter.Project(fixedRow)["parentPath"]);
        Assert.Equal(new Years(40, 3), fixedRow.Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears);
    }

    [Fact]
    public void DatedParentAndHangingIndentKeepTheirPhysicalContext()
    {
        string html = Fixture(2)
            .Replace(">REVIEWED<", ">REVIEW<")
            .Replace("Finishing benches:</td><td></td><td></td><td></td>",
                "<p style='margin-left:28pt;text-indent:-28pt'>Finishing benches:</p></td><td></td><td></td><td>1 Jul 2017</td>")
            .Replace("13⅓", "13<span style='vertical-align: super'>1</span>/<span style='vertical-align:sub'>3</span>");
        var result = Read(html);
        Assert.DoesNotContain(result.Diagnostics, d => d.Blocking);
        var row = result.Records.Single(r => r.Label == "Fixed");
        Assert.Equal(new Years(40, 3), row.Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears);
        Assert.Equal("Finishing benches", Adapter.Project(row)["parentPath"]);
        Assert.Contains("1 Jul 2017", row.Evidence[^1].Raw.GetProperty("text").GetString());
    }

    [Fact]
    public void RegisterProductionOrSampleExplicitly()
    {
        var production = Assert.Single(new List<IReferenceDataset>().AddOpenDepreciation());
        var synthetic = Assert.Single(new List<IReferenceDataset>().AddOpenDepreciation(true));
        Assert.False(production.Definition.Synthetic);
        Assert.Equal(64, production.Definition.ReviewDigest?.Length);
        Assert.Null(synthetic.Definition.ReviewDigest);
        Assert.NotEqual(production.Definition.Id, synthetic.Definition.Id);
    }

    [Fact]
    public void RejectIncompleteAndUnreviewedDocuments()
    {
        Assert.Contains(Read(Fixture(4)).Diagnostics, d => d.Blocking && d.Code == "missingTable");
        var forged = new OpenDepreciationDataset().Parse(FederalRegister.Editions[0], Encoding.UTF8.GetBytes(Fixture(1)));
        Assert.Contains(forged.Diagnostics, d => d.Blocking && d.Code == "unreviewed");
        Assert.Contains(Read("%PDF").Diagnostics, d => d.Blocking && d.Code == "unsupported");
        Assert.Contains(Read("PK\u0003").Diagnostics, d => d.Blocking && d.Code == "unsupported");
    }

    [Fact]
    public async Task RejectUnreviewedOutboundRequestsAndHonorCancellation()
    {
        await Assert.ThrowsAsync<ArgumentException>(() => FederalRegister.FetchAsync("https://example.test/", "."));
        Assert.Throws<OperationCanceledException>(() => Adapter.Parse(Source, [], new(true)));
    }
}

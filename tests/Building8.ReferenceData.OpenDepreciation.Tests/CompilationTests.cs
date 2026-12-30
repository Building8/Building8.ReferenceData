using Building8.ReferenceData.Abstractions;
using System.Text;
using System.Text.Json;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

/// <summary>Synthetic reproductions of layout features found in the pre-2021 compilations.</summary>
public sealed class CompilationTests
{
    const string Header = "<tr><td>Asset</td><td>Life (years)</td><td>Reviewed</td><td>Date of application</td></tr>";
    const string Industry = "<tr><td>Model‑making (00210‑00220) and (00400 )</td></tr>";
    static readonly DatasetDefinition Definition = new OpenDepreciationDataset(sample: true).Definition;
    static readonly SourceEdition Source = new("fixture", new(2010, 7, 1), "fixture://archive", "html",
        Column4: "dateOfApplication");

    static ParseResult Parse(string rows)
    {
        string html = $"""
            <p>Table A as at 1 July 2010</p>
            <table>{Header}</table>
            <table>{rows}</table>
            <p>Table B</p>
            <table>{Header}<tr><td>Specimen</td><td>5</td><td></td><td></td></tr></table>
            <p>Notes to the Income Tax (fixture)</p>
            <p>Table B</p>
            <table>{Header}<tr><td>Excluded proposal</td><td>9</td><td></td><td></td></tr></table>
            """;
        return CompilationParser.Parse(Definition, Source, Encoding.UTF8.GetBytes(html), default);
    }

    /// <summary>A single key can cover several physical tables. Both grid spacers and tab widths matter.</summary>
    [Fact]
    public void InheritHeaderPreserveAncestryAndSeparateRaisedNumerator()
    {
        var result = Parse(Industry + """
            <tr><td>Benches:</td><td></td><td></td><td></td></tr>
            <tr><td><p><span style="width:14.17pt">&nbsp;</span>Small:</p></td><td></td><td>*</td><td>1 Jan 2008</td></tr>
            <tr><td></td><td><p><span style="width:28.35pt">&nbsp;</span>Wood</p></td>
            <td>13<span style="vertical-align:2pt">1</span>/3</td><td>*</td><td>1Jul2009</td></tr>
            """);
        Assert.DoesNotContain(result.Diagnostics, item => item.Blocking);
        Assert.Equal(2, result.Records.Length);
        Assert.Equal(7, result.Ledger.Length);
        var wood = Assert.Single(result.Records, row => row.Label == "Wood");
        var value = wood.Data.Deserialize<EffectiveLife>(Wire.Json)!;
        Assert.Equal("Model‑making", value.Industry!.Label);
        Assert.Equal([new CodeRange("00210", "00220"), new CodeRange("00400", "00400")], value.Industry!.CodeRanges);
        Assert.Equal(["Benches", "Small"], value.Path);
        Assert.Equal(new Years(40, 3), value.LifeYears);
        Assert.Equal(new SourceDate("dateOfApplication", new(2009, 7, 1)), value.SourceDate);
        Assert.Equal(1, wood.Evidence[2].Locator.GetProperty("tableIndex").GetInt32());
        Assert.Contains("1 Jan 2008", wood.Evidence[^1].Raw.GetProperty("text").GetString());
    }

    /// <summary>Dated, marked referrals and referral text ending in a colon are not numeric observations.</summary>
    [Fact]
    public void PreserveReferralEvidenceAndDoNotInferLives()
    {
        var result = Parse(Industry + """
            <tr><td>Gauge</td><td>8</td><td></td><td></td></tr>
            <tr><td>Fixtures – see Table B Specimen</td><td></td><td>*</td><td>1 Jan 2002</td></tr>
            <tr><td>Profiles – use any relevant determinations for shapes:</td><td></td><td></td><td></td></tr>
            <tr><td>Model makers may use the lives in the tooling schedule</td><td></td><td></td><td></td></tr>
            <tr><td>Refer to assets shown in Table B</td><td></td><td></td><td></td></tr>
            """);
        Assert.DoesNotContain(result.Diagnostics, item => item.Blocking);
        Assert.Equal(4, result.Records.Count(row => row.RecordType == "crossReference"));
        var fixtures = Assert.Single(result.Records, row => row.Label == "Fixtures");
        Assert.Equal("Table B Specimen", fixtures.Data.GetProperty("targetText").GetString());
        Assert.Equal("*", fixtures.Evidence[0].Raw.GetProperty("markers").GetString());
        Assert.Equal("1 Jan 2002", fixtures.Evidence[0].Raw.GetProperty("date").GetString());
    }

    static ParseResult RepeatedGroup(int secondLife) => Parse($"""
        <tr><td>Forestry and logging (03010 to 03030)</td></tr>
        <tr><td>Samples:</td><td></td><td></td><td></td></tr>
        <tr><td>&nbsp;Gauge</td><td>8</td><td>*</td><td>1 Jan 2001</td></tr>
        </table><table>
        <tr><td>Forestry and Logging (03010 to 03030)</td></tr>
        <tr><td>SAMPLES:</td><td></td><td></td><td></td></tr>
        <tr><td>&nbsp;Gauge</td><td>{secondLife}</td><td>*</td><td>1 Jan 2001</td></tr>
        """);

    /// <summary>Both physical rows remain traceable after coalescing a repeated heading and payload.</summary>
    [Fact]
    public void RepeatedLoggingSectionRequiresIdenticalPayload()
    {
        var result = RepeatedGroup(8);
        Assert.DoesNotContain(result.Diagnostics, item => item.Blocking);
        var gauge = Assert.Single(result.Records, row => row.Label == "Gauge");
        Assert.Equal(2, result.Ledger.Count(row => row.RecordIds.Contains(gauge.Id)));
        var sources = gauge.Evidence.Where(e => e.Raw.TryGetProperty("life", out _));
        Assert.Equal([2, 3], sources.Select(e => e.Locator.GetProperty("tableIndex").GetInt32()));
        Assert.Contains(RepeatedGroup(9).Diagnostics, item => item.Code == "duplicate" && item.Blocking);
    }

    /// <summary>Specific date misprints retain their literal evidence. An unrelated row cannot use the exception.</summary>
    [Theory]
    [InlineData("Exposure lights", "I Jan 2006", 2006, 1)]
    [InlineData("Exposure lights", "I Jul 2005", 2005, 7)]
    [InlineData("Window blinds, internal", "1 Jul 2004`", 2004, 7)]
    public void DateReviewPreservesOriginal(string label, string printed, int year, int month)
    {
        ParseResult Read(string name) => Parse(Industry + $"<tr><td>{name}</td><td>8</td><td></td><td>{printed}</td></tr>");
        var result = Read(label);
        Assert.DoesNotContain(result.Diagnostics, item => item.Blocking);
        Assert.Contains(result.Diagnostics, item => item.Code == "datePrinting");
        var record = Assert.Single(result.Records, row => row.Label == label);
        Assert.Equal(printed, record.Evidence[0].Raw.GetProperty("date").GetString());
        Assert.Equal(new DateOnly(year, month, 1), record.Data.Deserialize<EffectiveLife>(Wire.Json)!.SourceDate.Value);
        Assert.Contains(Read("Other").Diagnostics, item => item.Blocking && item.Code == "unclassified");
    }

    /// <summary>A matching label on an unreviewed row cannot authorise a historical symbol.</summary>
    [Fact]
    public void AdditionalSymbolIsNeverConvertedToACap()
    {
        var result = Parse(Industry + "<tr><td>Feed bins (including hay racks)</td><td>5</td><td>*+</td><td></td></tr>");
        Assert.Contains(result.Diagnostics, item => item.Blocking && item.Code == "marker");
        var record = result.Records[0];
        Assert.Equal("*+", record.Evidence[0].Raw.GetProperty("markers").GetString());
        Assert.Equal(["*"], record.Data.Deserialize<EffectiveLife>(Wire.Json)!.Markers);
        Assert.DoesNotContain(result.Diagnostics, item => item.Code == "historicalMarker");
    }

    /// <summary>Tab adjustments target verified physical coordinates and fail on a truncated group.</summary>
    [Fact]
    public void LayoutDecisionsAreEditionSpecific()
    {
        const string id = "F2015L00798";
        Assert.Null(CompilationParser.LayoutDigest("fixture"));
        Assert.Matches("^[0-9a-f]{64}$", CompilationParser.LayoutDigest(id));
        List<PhysicalRow> rows = [new("A", 42, 125, ["Packing:"], 2, false), new("A", 156, 6, ["Child"], 1, false)];
        List<Diagnostic> diagnostics = [];
        CompilationParser.ReviewLayout("fixture", rows, diagnostics);
        Assert.Empty(diagnostics);
        Assert.Equal(1, rows[1].Indent);
        CompilationParser.ReviewLayout(id, rows, diagnostics);
        Assert.DoesNotContain(diagnostics, item => item.Blocking);
        Assert.Equal(2, rows[1].Indent);
        CompilationParser.ReviewLayout(id, [rows[0]], diagnostics);
        Assert.Contains(diagnostics, item => item.Blocking && item.Code == "invalidReview");
    }
}

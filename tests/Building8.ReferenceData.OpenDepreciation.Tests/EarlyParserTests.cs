using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

/// <summary>Exercises the three ruling layouts with original, synthetic rows only.</summary>
public sealed class EarlyParserTests
{
    static readonly DatasetDefinition Dataset = new OpenDepreciationDataset(sample: true).Definition;
    const string Header = "<tr><td>ASSET</td><td>LIFE ( YEARS )</td><td>REVIEWED</td><td>DATE OF APPLICATION</td></tr>";
    const string Industry = "<tr><td colspan='4'>Sample work ( 01230 to 01239 ) and ( 04567 )</td></tr>";
    const string Group = "<tr><td colspan='4'>Sample equipment:</td></tr>";
    const string Blank = "<tr><td></td></tr>";

    static string Life(string label, string years = "13⅓", string marker = "*", string date = "1 Jan 2001") =>
        $"<tr><td>{label}</td><td>{years}</td><td>{marker}</td><td>{date}</td></tr>";

    static string Table(string content) => $"<table>{content}</table>";
    static string Repeat(string value, int count) => string.Concat(Enumerable.Repeat(value, count));
    static byte[] Html(string content) => Encoding.UTF8.GetBytes($"<html><body>{content}</body></html>");

    // Synthetic rows occupy the same physical coordinates as the reviewed layout.
    // Production input must also pass the HistoricalSchedules byte and baseline checks.
    static ParseResult Parse(string id, Dictionary<int, string> tables, Dictionary<string, byte[]>? amendments = null)
    {
        var edition = HistoricalSchedules.Reviews[id].Source;
        int last = id switch { "TR200018C4" => 43, "TR200018C5" => 42, _ => 6 };
        var html = string.Concat(Enumerable.Range(1, last)
            .Select(i => Table(tables.GetValueOrDefault(i, ""))));
        return EarlyParser.Parse(Dataset, edition, Html(html + Table(Life("Endnote example"))), default, amendments);
    }

    [Theory]
    [InlineData("TR200018C0", 5, 6, "--", "13 1/3")]
    [InlineData("TR200018C4", 6, 22, "- ", "13⅓")]
    [InlineData("TR200018C6", 5, 6, "&nbsp;&nbsp;&nbsp;&nbsp;", "13 ⅓")]
    public void EquivalentLayoutsKeepOneIdentityAndTheOriginalEvidence(
        string id, int first, int second, string indent, string years)
    {
        var parsed = Parse(id, new()
        {
            [first] = Header + Industry + Group + Life(indent + "Bench", years, "* #", "1Jul 2001"),
            [second] = Header + "<tr><td>B</td></tr>" + Life("Bench", "8", "", "")
        });
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Equal(2, parsed.Records.Length);
        var item = parsed.Records[0];
        var value = item.Data.Deserialize<EffectiveLife>(Wire.Json)!;
        Assert.Equal(["Sample equipment"], value.Path);
        Assert.Equal([new CodeRange("01230", "01239"), new CodeRange("04567", "04567")], value.Industry!.CodeRanges);
        Assert.Equal(new Years(40, 3), value.LifeYears);
        Assert.Equal(new DateOnly(2001, 7, 1), value.SourceDate.Value);
        Assert.Equal(["*", "#"], value.Markers);
        Assert.Equal(years, item.Evidence[0].Raw.GetProperty("life").GetString());
        Assert.Equal([4, 2, 1, 3], item.Evidence.Select(e => e.Locator.GetProperty("rowIndex").GetInt32()));
        Assert.Equal(ScheduleParser.Identity(Dataset, "effectiveLife", "A", value.Industry, ["Sample equipment"], "Bench").Id,
            item.Id);
        var general = parsed.Records[1].Data.Deserialize<EffectiveLife>(Wire.Json)!;
        Assert.Null(general.Industry);
        Assert.Null(general.SourceDate.Value);
        Assert.Empty(general.Path);
    }

    [Fact]
    public void BrokenFractionsStayVisibleAndAHeadingCannotBecomeANumericObservation()
    {
        var parsed = Parse("TR200018C2", new()
        {
            [5] = Header + Industry + Repeat(Blank, 54) + Group + "<tr><td>--Family:</td></tr>" +
                Life("---Revised", "25") + Repeat(Blank, 629) + Life("Fixture", "131/3"),
            [6] = Header + Repeat(Blank, 319) + Life("Tool", "10", "1/3") + Life("Other", "5", "1/3") +
                Life("Sample family:", "1/3", "1/3", "1/3") + Life("-- Part", "½")
        }, new()
        {
            ["F2005B01944"] = Html(Repeat(Table(""), 4) + Table(Repeat(Blank, 50) + Life("Revised", "30")))
        });
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Equal(5, parsed.Records.Length);
        var revised = parsed.Records[0];
        Assert.Equal(new Years(30, 1), revised.Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears);
        Assert.Equal("principal", revised.Evidence[0].Locator.GetProperty("role").GetString());
        Assert.Contains("25", revised.Evidence[^1].Raw.GetProperty("text").GetString());
        Assert.Equal(new Years(40, 3), parsed.Records[1].Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears);
        Assert.Equal("131/3", parsed.Records[1].Evidence[0].Raw.GetProperty("life").GetString());
        Assert.Empty(parsed.Records[2].Data.Deserialize<EffectiveLife>(Wire.Json)!.Markers);
        Assert.Equal(["Sample family"], parsed.Records[^1].Data.Deserialize<EffectiveLife>(Wire.Json)!.Path);
        Assert.Equal("parent", parsed.Ledger[^2].Classification);

        var broken = Parse("TR200018C4", new()
        {
            [6] = Header + Industry + Life("First", "51/2") + Life("Second", "71/2") + Life("Third", "47 12;")
        });
        Assert.Equal([new Years(11, 2), new(15, 2), new(95, 2)],
            broken.Records.Select(r => r.Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears));
    }

    [Fact]
    public void ExplicitlyExpiredAnnotationsRemainInTheLedgerOnly()
    {
        var parsed = Parse("TR200018C6", new()
        {
            [5] = Header + Industry + Life("Earlier (applicable to 30 June 2003)") + Life("Current")
        });
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Equal("Current", Assert.Single(parsed.Records).Label);
        Assert.Equal("omitted", parsed.Ledger[2].Classification);
        Assert.Contains("30 June 2003", parsed.Ledger[2].Context);
    }

    [Fact]
    public void JanuaryAmendmentKeepsSeparateTableCoordinatesAndRaisedNumerator()
    {
        var amended = Table(Life("Previous")) + Table(Life("Addition", "8")) +
            Table(Life("Anchor")) + Table(Life("Second addition", "13<span style='vertical-align:super'>1</span>/3"));
        var parsed = Parse("TR200018C5", new()
        {
            [14] = Header + Industry + Repeat(Blank, 245) + Life("Previous"),
            [15] = Header + Repeat(Blank, 3) + Industry + Life("Anchor")
        }, new() { ["F2005B01717"] = Html(amended) });
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Equal(["Previous", "Addition", "Second addition", "Anchor"], parsed.Records.Select(r => r.Label));
        var item = parsed.Records[2];
        Assert.Equal(new Years(40, 3), item.Data.Deserialize<EffectiveLife>(Wire.Json)!.LifeYears);
        Assert.All(item.Evidence, e => Assert.Equal("TR200018C5", e.SourceId));
        Assert.Equal("F2005B01717", item.Evidence[0].Locator.GetProperty("documentId").GetString());
        Assert.Equal(4, item.Evidence[0].Locator.GetProperty("tableIndex").GetInt32());
        Assert.Equal(15, item.Evidence[1].Locator.GetProperty("tableIndex").GetInt32());
    }

    [Theory]
    [InlineData("TR200018C8", 0)]
    [InlineData("TR200018C8Q4", 3)]
    public void OctoberAddsThreeRowsWithoutReinstatingTheJulyOmissions(string id, int extra)
    {
        string anchor = Header + Industry + Repeat(Blank, 42) + Group + Life("&nbsp;&nbsp;&nbsp;&nbsp;Example");
        var parsed = Parse(id, new()
        {
            [5] = anchor + Repeat(Blank, 1193) + Life("First") + Repeat(Blank, 5) + Life("Second") +
                Repeat(Blank, 48) + Repeat(Life("Omitted"), 14),
            [6] = Header + Repeat(Blank, 306) + Repeat(Life("Omitted"), 5)
        }, new()
        {
            ["F2005B01633"] = Html(Repeat(Table(""), 52) + Table(Group + Life("&nbsp;New component", "5"))),
            ["F2005B01626"] = Html(Table(Life("Referral (Use any relevant entries)", "", "", "")) + Table(Life("Replacement"))),
            ["F2005B01630"] = Html(Table(" ") + Table(Life("Type 1") + Life("Type 2") + Life("Type 3")))
        });
        Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
        Assert.Equal(19, parsed.Ledger.Count(r => r.Classification == "omitted"));
        Assert.DoesNotContain(parsed.Records, r => r.Label == "Omitted");
        Assert.Single(parsed.Records, r => r.RecordType == "crossReference");
        Assert.Single(parsed.Records, r => r.Label == "Replacement");
        var general = Assert.Single(parsed.Records, r => r.Label == "New component").Data.Deserialize<EffectiveLife>(Wire.Json)!;
        Assert.Equal("B", general.Table);
        Assert.Null(general.Industry);
        Assert.Equal(["Sample equipment"], general.Path);
        var inserted = parsed.Records.Where(r => r.Label.StartsWith("Type ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(extra, inserted.Length);
        Assert.All(inserted, r =>
        {
            Assert.Equal(["Sample equipment"], r.Data.Deserialize<EffectiveLife>(Wire.Json)!.Path);
            Assert.Contains("F2005B01630", r.Evidence[0].Locator.GetProperty("url").GetString());
        });
    }

    [Fact]
    public void MissingAmendmentsOrUnknownColumnsBlockParsing()
    {
        Assert.Contains(Parse("TR200018C5", []).Diagnostics, d => d.Blocking && d.Message.Contains("F2005B01717"));
        var malformed = Parse("TR200018C0", new() { [5] = Header + Industry + Life("Fixture", "1", "?") });
        Assert.Contains(malformed.Diagnostics, d => d.Blocking);
        Assert.Equal("unclassified", malformed.Ledger[^1].Classification);
    }
}

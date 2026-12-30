using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

/// <summary>Checks the five verified historical feed-bin positions and the strict fallback for unknown marks.</summary>
public sealed class MarkerTests
{
    static readonly Industry Cattle = new("Beef cattle farming", [new("01420", "01420")]);
    static readonly PhysicalRow FeedBins = new("A", 11, 11,
        ["Feed bins (including hay racks)", "15", "*+", "1 Jan 2007"], 0, false);

    [Theory]
    [InlineData("F2017C00490")]
    [InlineData("F2018C00408")]
    [InlineData("F2019C00589")]
    [InlineData("F2020C00333")]
    [InlineData("F2020C00565")]
    public void HistoricalPlusIsPreservedWithoutInferringACap(string edition)
    {
        List<Diagnostic> diagnostics = [];
        Assert.Equal(["*"], ScheduleParser.ParseMarkers(FeedBins, Cattle, edition, diagnostics));
        Assert.Equal("*+", FeedBins.Cell(2));
        var finding = Assert.Single(diagnostics);
        Assert.False(finding.Blocking);
        Assert.Equal("historicalMarker", finding.Code);
        Assert.Contains("F2017L00746", finding.Message);
        Assert.Contains("F2021L00908", finding.Message);
    }

    [Fact]
    public void UnknownMarksAndNeighbouringRowsRemainBlocked()
    {
        const string edition = "F2017C00490";
        Blocked(FeedBins, Cattle, "F2016C00690");
        Blocked(FeedBins, Cattle, "F2021C00658");
        Blocked(FeedBins, Cattle, null);
        Blocked(FeedBins with { Section = "B" }, Cattle, edition);
        Blocked(FeedBins with { TableIndex = 10 }, Cattle, edition);
        Blocked(FeedBins with { RowIndex = 12 }, Cattle, edition);
        Blocked(FeedBins with { Cells = ["Other", "15", "*+"] }, Cattle, edition);
        Blocked(FeedBins, Cattle with { CodeRanges = [new("01410", "01410")] }, edition);
        Blocked(FeedBins, null, edition);
        foreach (var mark in new[] { "+", "*++", "#+", "**", "1/3", "?" })
            Blocked(FeedBins with { Cells = [FeedBins.Label, "15", mark] }, Cattle, edition);

        static void Blocked(PhysicalRow row, Industry? industry, string? source)
        {
            List<Diagnostic> diagnostics = [];
            ScheduleParser.ParseMarkers(row, industry, source, diagnostics);
            Assert.Contains(diagnostics, d => d.Code == "marker" && d.Blocking);
        }
    }

    [Fact]
    public void ReviewAndCapAreIndependent()
    {
        List<Diagnostic> diagnostics = [];
        Assert.Equal(["#"], ScheduleParser.ParseMarkers(FeedBins with { Cells = ["Other", "15", "#"] }, Cattle, null, diagnostics));
        Assert.Equal(["*", "#"], ScheduleParser.ParseMarkers(FeedBins with { Cells = ["Other", "15", "* #"] }, Cattle, null, diagnostics));
        Assert.Empty(diagnostics);
    }
}

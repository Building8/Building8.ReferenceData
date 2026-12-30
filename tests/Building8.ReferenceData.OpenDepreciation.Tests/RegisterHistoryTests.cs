using Building8.ReferenceData.Abstractions;
using Part = Building8.ReferenceData.OpenDepreciation.FederalRegister.InventoryPart;
using Window = Building8.ReferenceData.OpenDepreciation.FederalRegister.Version;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

public sealed class RegisterHistoryTests
{
    private static readonly DateTime Start = new(2002, 1, 1);
    private static readonly FederalRegister.Title Title = new("old", "Earlier schedule", true, false);
    private static readonly Window Version = new("old", Start, Start.AddMonths(6), "v1", Start.AddYears(3),
        "1", false, false, "InForce");

    [Fact]
    public void RepealedSeriesRetainsWindowsWithoutAnIdOrFile()
    {
        var missing = Version with { RegisterId = null, RegisteredAt = null, CompilationNumber = null };
        var later = Version with { Start = Start.AddMonths(6), End = null };
        var repeal = Version with { Status = "Repealed" };
        var result = new RegisterHistory([.. FederalRegister.InspectSeries(Title, [missing, later, repeal],
            [new("old", later.Start, "v1", "Epub", 0, 0, 0), new("old", later.Start, "v1", "Pdf", 1, 0, 0)])]);

        Assert.Equal(2, result.WindowCount);
        Assert.Equal(1, result.WithBothFormats);
        Assert.Equal(1, result.WithoutEitherFormat);
        Assert.Equal(1, result.MissingRegisterId);
        var first = result.Windows[0];
        Assert.Null(first.RegisterId);
        Assert.Null(first.RegisteredAt);
        Assert.Null(first.LatestRectification);
        Assert.False(first.InReviewedSources);
        Assert.Equal(Version.Start, first.Start);
        Assert.Equal(Version.End, first.End);
        Assert.Equal(Version.RegisteredAt, result.Windows[1].RegisteredAt);
        var json = Wire.Element(result);
        Assert.True(json.GetProperty("metadataOnly").GetBoolean());
        Assert.True(json.GetProperty("windows")[0].TryGetProperty("registerId", out _));
    }

    [Fact]
    public void LatestRectificationCountsDistinctVolumesAndExcludesUnrelatedFiles()
    {
        Part original = new("old", Start, "v1", "Epub", 0, 0, 0);
        var pdf = original with { Format = "Pdf", RectificationVersionNumber = 1, VolumeNumber = 1 };
        var entry = Assert.Single(FederalRegister.InspectSeries(Title, [Version],
            [original, pdf, pdf, pdf with { VolumeNumber = 2 }, pdf with { UniqueTypeNumber = 1 },
             original with { RegisterId = "different", RectificationVersionNumber = 2 },
             original with { TitleId = "unrelated", RectificationVersionNumber = 3 },
             original with { Start = Start.AddDays(1), RectificationVersionNumber = 4 }]));
        Assert.Equal(1, entry.LatestRectification);
        Assert.Equal(3, entry.PdfParts);
        Assert.Equal(0, entry.EpubParts);
        var report = new RegisterHistory([entry]);
        Assert.Equal(0, report.WithBothFormats);
        Assert.Equal(0, report.WithoutEitherFormat);
    }

    [Fact]
    public void SourceListMembershipDoesNotReplaceRegisterStartWithCommencement()
    {
        var source = FederalRegister.Editions.Single(e => e.SourceId == "F2025L01097");
        var title = new FederalRegister.Title(source.SeriesId!, "Replacement", true, true);
        var registration = new DateTime(2025, 9, 15);
        var version = Version with { TitleId = title.Id, RegisterId = source.SourceId,
            Start = registration, RegisteredAt = registration, End = null };
        var entry = Assert.Single(FederalRegister.InspectSeries(title, [version], []));
        Assert.True(entry.InReviewedSources);
        Assert.Equal(registration, entry.Start);
        Assert.NotEqual(source.From, DateOnly.FromDateTime(entry.Start));
        Assert.Equal(0, entry.EpubParts);
    }
}

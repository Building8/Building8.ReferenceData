using System.Text;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

public sealed class HistoricalSchedulesTests
{
    [Fact]
    public void EveryDaySinceJanuary2001HasOneReviewedSource()
    {
        var editions = HistoricalSchedules.AllEditions;
        Assert.Equal(32, editions.Length);
        Assert.Equal(32, editions.DistinctBy(e => e.SourceId).Count());
        Assert.Equal(new DateOnly(2001, 1, 1), editions[0].From);
        Assert.Null(editions[^1].ToExclusive);
        foreach (var (left, right) in editions.Zip(editions.Skip(1)))
        {
            Assert.True(left.From < right.From);
            Assert.Equal(right.From, left.ToExclusive);
        }
        var replacement = editions.Single(e => e.SourceId == "F2015L00798");
        Assert.Equal(new DateOnly(2015, 6, 11), replacement.RegisteredOn);
        Assert.Equal(new DateOnly(2015, 7, 1), replacement.From);
        Assert.Contains(editions, e => e.From == new DateOnly(2020, 4, 14));
        Assert.Equal(9, editions.Count(e => e.SeriesId == "TR2000/18"));
        Assert.Equal(13, editions.Count(e => e.SeriesId == "F2005B01944"));
    }

    [Fact]
    public void ReviewDigestsAreScopedToHistoricalEditionsAndPreserveTheExistingThree()
    {
        var adapter = new OpenDepreciationDataset();
        Assert.All(FederalRegister.Editions, e => Assert.Equal(adapter.Definition.ReviewDigest, adapter.ReviewDigestFor(e)));
        Assert.Equal(29, HistoricalSchedules.Editions.Select(adapter.ReviewDigestFor).Distinct().Count());
        Assert.All(HistoricalSchedules.Reviews.Values, r =>
        {
            Assert.True(r.TableA.Rows >= r.TableA.Lives && r.TableA.Lives > 0);
            Assert.True(r.TableB.Rows >= r.TableB.Lives && r.TableB.Lives > 0);
            Assert.Equal(r.Source.Url, r.Files[0].Url);
            Assert.All(r.Files, f =>
            {
                Assert.Matches("^[a-zA-Z0-9]+([.]2)?$", f.Id);
                Assert.Matches("^[a-f0-9]{64}$", f.Sha256);
                Assert.True(f.Length > 0 && f.Tables > 0);
                Assert.Contains(new Uri(f.Url).Host, new[] { "www.ato.gov.au", "www.legislation.gov.au" });
            });
        });
    }

    [Fact]
    public void OriginalEvidenceIsTraceableEvenForMultipartAndTwoVolumeEditions()
    {
        Assert.Equal(["TR200018C8.html", "F2005B01633.html", "F2005B01626.html", "F2005B01630.html"],
            HistoricalSchedules.FileNames("TR200018C8Q4"));
        Assert.Equal(["F2009C00075.html", "F2009C00075.2.html"], HistoricalSchedules.FileNames("F2009C00075"));
        Assert.Throws<ArgumentException>(() => HistoricalSchedules.FileNames("../unknown"));
        var review = HistoricalSchedules.Reviews["TR200018C8Q4"];
        string notice = FederalRegister.Attribution(review.Source, DateTimeOffset.UnixEpoch);
        Assert.Contains("Australian Taxation Office", notice);
        Assert.Contains("Federal Register", notice);
        Assert.All(review.Files, file => { Assert.Contains(file.Url, notice); Assert.Contains(file.Sha256, notice); });

        var volume = HistoricalSchedules.Reviews["F2009C00075"];
        var row = new LedgerRow(Wire.Element(new { tableIndex = volume.Files[0].Tables + 1, rowIndex = 5 }), "header", []);
        var result = volume.LocateSecondVolume(new([], [], [row]));
        var locator = Assert.Single(result.Ledger).Locator;
        Assert.Equal(volume.Files[1].Url, locator.GetProperty("url").GetString());
        Assert.Equal(1, locator.GetProperty("tableInDocument").GetInt32());
        Assert.Equal(5, locator.GetProperty("rowIndex").GetInt32());
    }

    [Fact]
    public void PartOrderAndBytesAreCheckedBeforeReadingTables()
    {
        var review = HistoricalSchedules.Reviews["F2009C00075"];
        byte[] first = "<html><body>A</body></html>"u8.ToArray();
        byte[] second = "<html><body>B</body></html>"u8.ToArray();
        review = review with { Files = [
            review.Files[0] with { Length = first.Length, Sha256 = Wire.Digest(first) },
            review.Files[1] with { Length = second.Length, Sha256 = Wire.Digest(second) }
        ] };
        Assert.Throws<InvalidDataException>(() => review.Split(first));
        Assert.Throws<InvalidDataException>(() => review.Split([.. second, .. first]));
        Assert.Throws<InvalidDataException>(() => review.Split([.. first, .. first]));
        var parts = review.Split([.. first, .. second]);
        Assert.Equal("<html><body>AB</body></html>", Encoding.UTF8.GetString(HistoricalSchedules.CombineBodies(parts)));
    }

    [Fact]
    public void RightsAndDisclaimerDistinguishRulingsRegisterAndMixedReleases()
    {
        var adapter = new OpenDepreciationDataset();
        Assert.Contains("Unofficial snapshot", adapter.Disclaimer);
        Assert.Contains("without warranty", adapter.Disclaimer);
        Assert.Contains("Non-excludable", adapter.Disclaimer);
        Assert.Contains("No tax, legal or financial advice", adapter.Disclaimer);
        Assert.Contains("Synthetic", new OpenDepreciationDataset(sample: true).Disclaimer);
        var retrieved = new DateTimeOffset(2025, 7, 10, 20, 0, 0, TimeSpan.Zero);
        foreach (var source in HistoricalSchedules.AllEditions)
        {
            var notice = FederalRegister.Attribution(source, retrieved);
            bool ruling = source.SeriesId == "TR2000/18";
            bool register = !ruling || HistoricalSchedules.FileNames(source.SourceId).Length > 1;
            Assert.Equal(ruling, notice.Contains("https://www.ato.gov.au/about-ato/using-our-website"));
            Assert.Equal(ruling, notice.Contains("https://www.ato.gov.au/law/view?fid=helpabout"));
            Assert.Equal(ruling, notice.Contains("product for sale"));
            Assert.Equal(register, notice.Contains("https://creativecommons.org/licenses/by/4.0/"));
            Assert.Equal(register, notice.Contains("Based on content from the Federal Register of Legislation at 11 July 2025."));
            Assert.Contains("11 July 2025", notice);
            Assert.Contains(source.Url, notice);
        }
    }

    [Fact]
    public void ChangedMetadataIncompleteLedgerAndMissingTablesBlockHistoricalData()
    {
        var adapter = new OpenDepreciationDataset();
        var review = HistoricalSchedules.Reviews["TR200018C5"];
        var forged = review.Source with { From = new(2000, 1, 1) };
        Assert.Contains(adapter.Parse(forged, []).Diagnostics, d => d.Blocking && d.Code == "sourceMetadata");
        Assert.Contains(adapter.Parse(review.Source, []).Diagnostics, d => d.Blocking && d.Code == "unreviewed");
        List<Diagnostic> diagnostics = [];
        review.Check(new([], [], [new(Wire.Element(new { rowIndex = 1 }), "numeric", ["missing"], "A")]), diagnostics);
        Assert.Equal(2, diagnostics.Count(d => d.Blocking && d.Code == "baseline"));
        Assert.Contains(diagnostics, d => d.Blocking && d.Code == "ledger");
    }
}

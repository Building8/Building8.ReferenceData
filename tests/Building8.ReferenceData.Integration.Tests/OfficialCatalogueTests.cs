using System.Text.Json;
using Building8.ReferenceData.OpenDepreciation;
using Microsoft.Data.Sqlite;

namespace Building8.ReferenceData.Integration.Tests;

/// <summary>Reads approved official snapshots through a loopback listener and read-only SQLite views.</summary>
public sealed class OfficialCatalogueTests
{
    private const string Dataset = "/v1/datasets/au.ato.effective-life";

    private static string CatalogueRoot => Environment.GetEnvironmentVariable("REFERENCE_CATALOGUE")
        ?? Path.Combine(Demo.Repository, "artifacts", "government");

    /// <summary>Missing historical editions cannot borrow a value from a later publication's row date.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task EarlyDatesRequireAnApprovedEditionEvenWhenAnAssetHasAnEarlierRowDate()
    {
        await using var host = await TestServer.Start(CatalogueRoot);
        const string query = Dataset + "/records?table=B&q=Escalators&asOf=";
        var first = await host.Get(query + "2021-07-01");
        var coverageStart = first.GetProperty("coverage")[0].GetProperty("from").GetString();
        foreach (var date in new[] { "2000-12-31", "2001-07-01", "2002-12-31", "2003-01-01", "2021-06-30" })
        {
            if (string.CompareOrdinal(date, coverageStart) >= 0) continue;
            using var response = await host.Http.GetAsync(query + date);
            Assert.Equal(System.Net.HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        Assert.Equal("F2021C00658", first.GetProperty("source").GetProperty("sourceId").GetString());
        var escalators = Assert.Single(first.GetProperty("records").EnumerateArray(),
            r => r.GetProperty("label").GetString() == "Escalators (machinery and their moving parts)");
        var data = escalators.GetProperty("data");
        Assert.Equal("2003-01-01", data.GetProperty("sourceDate").GetProperty("value").GetString());
        Assert.Equal(20, data.GetProperty("lifeYears").GetProperty("numerator").GetInt32());
    }

#if VERIFY_HISTORICAL_CATALOGUE
    /// <summary>Tests each edition's inclusive first day and final covered day against the reviewed descriptors.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task EveryReviewedBoundaryResolvesToOneApprovedEdition()
    {
        await using var host = await TestServer.Start(CatalogueRoot);
        var dataset = await host.Get(Dataset);
        var coverage = dataset.GetProperty("coverage");
        var editions = HistoricalSchedules.AllEditions;
        Assert.Equal(32, editions.Length);
        Assert.Equal(editions.Length, coverage.GetArrayLength());
        Assert.Equal(new DateOnly(2001, 1, 1), editions[0].From);
        Assert.Null(editions[^1].ToExclusive);
        using var earlier = await host.Http.GetAsync(Dataset + "/records?asOf=2000-12-31&limit=1");
        Assert.Equal(System.Net.HttpStatusCode.UnprocessableEntity, earlier.StatusCode);

        for (var i = 0; i < editions.Length; i++)
        {
            var edition = editions[i];
            if (i > 0) Assert.Equal(edition.From, editions[i - 1].ToExclusive);
            Assert.Equal(edition.SourceId, coverage[i].GetProperty("sourceId").GetString());
            Assert.Equal(edition.From, coverage[i].GetProperty("from").Deserialize<DateOnly>());
            Assert.Equal(edition.ToExclusive, coverage[i].GetProperty("toExclusive").Deserialize<DateOnly?>());
            var release = coverage[i].GetProperty("releaseId").GetString()!;
            var manifest = await host.Get($"{Dataset}/releases/{release}/files/manifest.json");
            // The last edition is open. Exercise a second day without predicting an end.
            var last = edition.ToExclusive?.AddDays(-1) ?? edition.From.AddDays(1);
            foreach (var day in new[] { edition.From, last })
            {
                var url = FormattableString.Invariant($"{Dataset}/records?asOf={day:yyyy-MM-dd}&limit=1");
                var page = await host.Get(url);
                Assert.Equal(dataset.GetProperty("revision").GetString(), page.GetProperty("revision").GetString());
                Assert.Equal(coverage[i].GetProperty("releaseId").GetString(), page.GetProperty("releaseId").GetString());
                Assert.Equal(edition.SourceId, page.GetProperty("source").GetProperty("sourceId").GetString());
                Assert.Equal(manifest.GetProperty("attribution").GetString(), page.GetProperty("attribution").GetString());
                Assert.Equal(manifest.GetProperty("retrievedAt").GetDateTimeOffset(), page.GetProperty("retrievedAt").GetDateTimeOffset());
                Assert.Contains("without warranty", page.GetProperty("disclaimer").GetString(), StringComparison.OrdinalIgnoreCase);
                var row = Assert.Single(page.GetProperty("records").EnumerateArray());
                Assert.Equal(edition.SourceId, row.GetProperty("evidence")[0].GetProperty("sourceId").GetString());
            }
        }
    }

    /// <summary>Evidence can point into a principal text, an amending document or the second volume.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task DatedRulingsRespectTheOriginalInstrumentAndLaterAmendments()
    {
        await using var host = await TestServer.Start(CatalogueRoot);
        const string records = Dataset + "/records?type=effectiveLife&";
        var first = await host.Get(records + "table=B&q=Escalators&asOf=2001-01-01");
        CheckEntry(first, "Escalators (machinery and their moving parts)", null, 50, 3, 6, 104);

        var jojoba = await host.Get(records + "table=A&q=Jojoba&asOf=2001-07-01");
        CheckEntry(jojoba, "Jojoba", "Agriculture", 30, 1, 5, 51);
        Assert.Equal("F2005B01944", Locator(jojoba.GetProperty("records")[0]).GetProperty("documentId").GetString());

        var pads = await host.Get(records + "table=B&q=Code%20pads&asOf=2004-07-01");
        var items = pads.GetProperty("records").EnumerateArray().ToArray();
        Assert.Equal(2, items.Length);
        Assert.Equal(2, items.Select(r => r.GetProperty("data").GetProperty("path")[1].GetString()).Distinct().Count());
        Assert.All(items, r => Assert.Equal("F2005B01633", Locator(r).GetProperty("documentId").GetString()));

        const string vines = records + "table=A&q=Grapevines&asOf=";
        Assert.Empty((await host.Get(vines + "2004-09-30")).GetProperty("records").EnumerateArray());
        var added = (await host.Get(vines + "2004-10-01")).GetProperty("records").EnumerateArray().ToArray();
        Assert.Equal([15, 15, 20], added.Select(r => r.GetProperty("data").GetProperty("lifeYears")
            .GetProperty("numerator").GetInt32()).Order().ToArray());
        Assert.All(added, r => Assert.Equal("F2005B01630", Locator(r).GetProperty("documentId").GetString()));

        var second = await host.Get(records + "table=B&q=Escalators&asOf=2005-01-01");
        var locator = Locator(Assert.Single(second.GetProperty("records").EnumerateArray()));
        Assert.Equal("F2009C00075.2", locator.GetProperty("documentId").GetString());
        Assert.Equal(5, locator.GetProperty("tableInDocument").GetInt32());

        static JsonElement Locator(JsonElement record) => record.GetProperty("evidence")[0].GetProperty("locator");
    }

    /// <summary>Replays the 1 January 2003 change to a single Table B key and a replacement of two narrower keys.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task EscalatorsChangeLifeWhileLiftsChangeScope()
    {
        await using var host = await TestServer.Start(CatalogueRoot);
        const string boundary = "2003-01-01";
        const string records = Dataset + "/records?table=B&type=effectiveLife&q=";
        const string escalators = "Escalators (machinery and their moving parts)";
        var before = await host.Get(records + "Escalators&asOf=2002-12-31");
        var after = await host.Get(records + "Escalators&asOf=" + boundary);
        var revision = after.GetProperty("revision").GetString()!;
        Assert.Equal("TR200018C4", before.GetProperty("source").GetProperty("sourceId").GetString());
        Assert.Equal("TR200018C5", after.GetProperty("source").GetProperty("sourceId").GetString());
        var escalator = CheckEntry(before, escalators, null, 50, 3, 26, 6);
        Assert.Equal(escalator, CheckEntry(after, escalators, null, 20, 1, 25, 6));
        var history = await host.Get($"{Dataset}/records/{escalator}/history");
        var periods = history.GetProperty("history").EnumerateArray().ToArray();
        var prior = Assert.Single(periods, p => p.GetProperty("observedToExclusive").GetString() == boundary);
        var revised = Assert.Single(periods, p => p.GetProperty("observedFrom").GetString() == boundary);
        Assert.Equal("modified", revised.GetProperty("changeKind").GetString());
        Assert.Equal(before.GetProperty("releaseId").GetString(), prior.GetProperty("releaseIds").EnumerateArray().Last().GetString());
        Assert.Equal(after.GetProperty("releaseId").GetString(), revised.GetProperty("releaseIds")[0].GetString());
        CheckSqliteHistory(revision, escalator, 50, 3, escalator, 20, "B", boundary);

        const string group = "Lifts and Elevators";
        const string combined = "Lifts (including dumbwaiters, hydraulic lifts and traction lifts)";
        var earlier = await host.Get(records + "Lifts&asOf=2002-12-31");
        var later = await host.Get(records + "Lifts&asOf=" + boundary);
        var electric = CheckEntry(earlier, "Electric", null, 50, 3, 33, 26, group);
        var hydraulic = CheckEntry(earlier, "Hydraulic", null, 20, 1, 33, 27, group);
        var broader = CheckEntry(later, combined, null, 30, 1, 32, 25);
        Assert.DoesNotContain(broader, new[] { electric, hydraulic });
        foreach (var old in new[] { electric, hydraulic })
        {
            using var removed = await host.Http.GetAsync($"{Dataset}/records/{old}?asOf={boundary}");
            Assert.Equal(System.Net.HttpStatusCode.NotFound, removed.StatusCode);
        }
        CheckSqliteHistory(revision, electric, 50, 3, broader, 30, "B", boundary);
        CheckSqliteHistory(revision, hydraulic, 20, 1, broader, 30, "B", boundary);
    }
#endif

    /// <summary>Replays example 1 from the explanatory statement to F2025L01097.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task SpecificHatPressEntrySucceedsBroaderHatMachineryCategory()
    {
        await using var host = await TestServer.Start(CatalogueRoot);
        const string url = Dataset + "/records?table=A&industry=13510&q=Hat&asOf=";
        var before = await host.Get(url + "2022-06-30");
        var after = await host.Get(url + "2022-07-01");
        var later = await host.Get(url + "2025-09-16");
        const string machinery = "Hat manufacturing plant and machinery";
        const string press = "Hat pressing machines";
        const string industry = "Clothing manufacturing";
        var oldId = CheckEntry(before, machinery, industry, 40, 3, 63, 5);
        var newId = CheckEntry(after, press, industry, 20, 1, 63, 8);
        Assert.NotEqual(oldId, newId);
        Assert.Equal(newId, CheckEntry(later, press, industry, 20, 1, 64, 8));
        Assert.Equal("Clothing and millinery manufacturing plant",
            before.GetProperty("records")[0].GetProperty("data").GetProperty("path")[0].GetString());
        Assert.Empty(after.GetProperty("records")[0].GetProperty("data").GetProperty("path").EnumerateArray());
        CheckSqliteHistory(after.GetProperty("revision").GetString()!, oldId, 40, 3, newId, 20);
    }

    /// <summary>Checks the two numeric entries, the referral, and both sides of the boundary.</summary>
    [Fact, Trait("Category", "OfficialCatalogue")]
    public async Task GamblingEntryIsReplacedByAReferralAndANarrowerCasinoEntry()
    {
        // Amendment F2022L00823, Schedule 1 items 28 and 30. Scope changed, so the
        // earlier entry cannot be joined to the casino entry solely by its label.
        await using var host = await TestServer.Start(CatalogueRoot);
        const string url = Dataset + "/records?table=A&industry=92010&q=Poker%2Fgaming&asOf=";
        var before = await host.Get(url + "2022-06-30");
        var after = await host.Get(url + "2022-07-01");
        var later = await host.Get(url + "2025-09-16");
        Assert.Equal("F2021C00658", before.GetProperty("source").GetProperty("sourceId").GetString());
        Assert.Equal("F2022C00749", after.GetProperty("source").GetProperty("sourceId").GetString());
        Assert.Equal("F2025L01097", later.GetProperty("source").GetProperty("sourceId").GetString());

        const string machine = "Poker/gaming machines";
        var oldId = CheckEntry(before, machine, "Gambling activities", 7, 1, 204, 3);
        var newId = CheckEntry(after, machine, "Casino operations", 6, 1, 205, 16);
        Assert.NotEqual(oldId, newId);
        Assert.Equal(newId, CheckEntry(later, machine, "Casino operations", 6, 1, 206, 16));
        var redirect = Assert.Single(after.GetProperty("records").EnumerateArray(),
            r => r.GetProperty("recordType").GetString() == "crossReference");
        var data = redirect.GetProperty("data");
        Assert.Equal("Table A Casino operations (92010)", data.GetProperty("targetText").GetString());
        Assert.False(data.TryGetProperty("lifeYears", out _));

        var oldHistory = await host.Get($"{Dataset}/records/{oldId}/history");
        var newHistory = await host.Get($"{Dataset}/records/{newId}/history");
        var last = Assert.Single(oldHistory.GetProperty("history").EnumerateArray(),
            p => p.GetProperty("observedToExclusive").GetString() == "2022-07-01");
        var first = Assert.Single(newHistory.GetProperty("history").EnumerateArray(),
            p => p.GetProperty("observedFrom").GetString() == "2022-07-01");
        Assert.Equal(before.GetProperty("releaseId").GetString(), last.GetProperty("releaseIds").EnumerateArray().Last().GetString());
        Assert.Equal(2, first.GetProperty("releaseIds").GetArrayLength());

        CheckSqliteHistory(after.GetProperty("revision").GetString()!, oldId, 7, 1, newId, 6);

        var expected = new Dictionary<string, string>
        {
            [oldId] = "absent", [newId] = "added", [redirect.GetProperty("id").GetString()!] = "added"
        };
        const string changes = Dataset + "/changes?from=F2021C00658&to=F2022C00749&limit=100";
        string? cursor = null;
        do
        {
            var page = await host.Get(cursor == null ? changes : changes + "&cursor=" + Uri.EscapeDataString(cursor));
            foreach (var change in page.GetProperty("changes").EnumerateArray())
                if (expected.Remove(change.GetProperty("id").GetString()!, out var kind))
                    Assert.Equal(kind, change.GetProperty("kind").GetString());
            cursor = page.GetProperty("nextCursor").GetString();
        } while (cursor != null && expected.Count != 0);
        Assert.Empty(expected);
    }

    private static string CheckEntry(JsonElement page, string label, string? industry,
        int numerator, int denominator, int table, int row, string? parent = null)
    {
        var item = Assert.Single(page.GetProperty("records").EnumerateArray(),
            r => r.GetProperty("label").GetString() == label);
        var data = item.GetProperty("data");
        Assert.Equal(industry == null ? "B" : "A", data.GetProperty("table").GetString());
        if (industry != null)
            Assert.Equal(industry, data.GetProperty("industry").GetProperty("label").GetString());
        else
        {
            Assert.Equal(JsonValueKind.Null, data.GetProperty("industry").ValueKind);
            var path = data.GetProperty("path").EnumerateArray();
            if (parent == null) Assert.Empty(path);
            else Assert.Equal(parent, Assert.Single(path).GetString());
        }
        Assert.Equal(numerator, data.GetProperty("lifeYears").GetProperty("numerator").GetInt32());
        Assert.Equal(denominator, data.GetProperty("lifeYears").GetProperty("denominator").GetInt32());
        var locator = item.GetProperty("evidence")[0].GetProperty("locator");
        Assert.Equal(table, locator.GetProperty("tableIndex").GetInt32());
        Assert.Equal(row, locator.GetProperty("rowIndex").GetInt32());
        return item.GetProperty("id").GetString()!;
    }

    private static void CheckSqliteHistory(string revision, string oldId, int oldNumerator,
        int oldDenominator, string newId, int newYears, string table = "A", string boundary = "2022-07-01")
    {
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.Combine(CatalogueRoot, "catalogues", revision, "catalogue.sqlite"),
            Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        connection.Open();
        using var query = connection.CreateCommand();
        query.CommandText = """
            SELECT id, yearsNumerator, yearsDenominator, observedFrom, observedToExclusive
            FROM effective_life_history
            WHERE "table" = $table AND (
                (id = $old AND observedToExclusive = $boundary) OR
                (id = $new AND observedFrom = $boundary))
            ORDER BY observedFrom
            """;
        query.Parameters.AddWithValue("$old", oldId);
        query.Parameters.AddWithValue("$new", newId);
        query.Parameters.AddWithValue("$table", table);
        query.Parameters.AddWithValue("$boundary", boundary);
        using var rows = query.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(oldId, rows.GetString(0));
        Assert.Equal(oldNumerator, rows.GetInt32(1));
        Assert.Equal(oldDenominator, rows.GetInt32(2));
        Assert.Equal(boundary, rows.GetString(4));
        Assert.True(rows.Read());
        Assert.Equal(newId, rows.GetString(0));
        Assert.Equal(newYears, rows.GetInt32(1));
        Assert.Equal(1, rows.GetInt32(2));
        Assert.Equal(boundary, rows.GetString(3));
        Assert.False(rows.Read());
    }
}

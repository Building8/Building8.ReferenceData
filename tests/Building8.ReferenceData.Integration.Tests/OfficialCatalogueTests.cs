using System.Text.Json;
using Microsoft.Data.Sqlite;

namespace Building8.ReferenceData.Integration.Tests;

/// <summary>Reads locally approved C07, C08 and 2025 snapshots through a real loopback listener.</summary>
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
        foreach (var date in new[] { "2001-07-01", "2002-12-31", "2003-01-01", "2021-06-30" })
        {
            using var response = await host.Http.GetAsync(query + date);
            Assert.Equal(System.Net.HttpStatusCode.UnprocessableEntity, response.StatusCode);
        }
        var first = await host.Get(query + "2021-07-01");
        Assert.Equal("F2021C00658", first.GetProperty("source").GetProperty("sourceId").GetString());
        var escalators = Assert.Single(first.GetProperty("records").EnumerateArray(),
            r => r.GetProperty("label").GetString() == "Escalators (machinery and their moving parts)");
        var data = escalators.GetProperty("data");
        Assert.Equal("2003-01-01", data.GetProperty("sourceDate").GetProperty("value").GetString());
        Assert.Equal(20, data.GetProperty("lifeYears").GetProperty("numerator").GetInt32());
    }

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
        var last = oldHistory.GetProperty("history").EnumerateArray().Last();
        var first = newHistory.GetProperty("history")[0];
        Assert.Equal("2022-07-01", last.GetProperty("observedToExclusive").GetString());
        Assert.Equal("2022-07-01", first.GetProperty("observedFrom").GetString());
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

    private static string CheckEntry(JsonElement page, string label, string industry,
        int numerator, int denominator, int table, int row)
    {
        var item = Assert.Single(page.GetProperty("records").EnumerateArray(),
            r => r.GetProperty("label").GetString() == label);
        var data = item.GetProperty("data");
        Assert.Equal(industry, data.GetProperty("industry").GetProperty("label").GetString());
        Assert.Equal(numerator, data.GetProperty("lifeYears").GetProperty("numerator").GetInt32());
        Assert.Equal(denominator, data.GetProperty("lifeYears").GetProperty("denominator").GetInt32());
        var locator = item.GetProperty("evidence")[0].GetProperty("locator");
        Assert.Equal(table, locator.GetProperty("tableIndex").GetInt32());
        Assert.Equal(row, locator.GetProperty("rowIndex").GetInt32());
        return item.GetProperty("id").GetString()!;
    }

    private static void CheckSqliteHistory(string revision, string oldId, int oldNumerator,
        int oldDenominator, string newId, int newYears)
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
            WHERE "table" = 'A' AND id IN ($old, $new)
            ORDER BY observedFrom
            """;
        query.Parameters.AddWithValue("$old", oldId);
        query.Parameters.AddWithValue("$new", newId);
        using var rows = query.ExecuteReader();
        Assert.True(rows.Read());
        Assert.Equal(oldId, rows.GetString(0));
        Assert.Equal(oldNumerator, rows.GetInt32(1));
        Assert.Equal(oldDenominator, rows.GetInt32(2));
        Assert.Equal("2022-07-01", rows.GetString(4));
        Assert.True(rows.Read());
        Assert.Equal(newId, rows.GetString(0));
        Assert.Equal(newYears, rows.GetInt32(1));
        Assert.Equal(1, rows.GetInt32(2));
        Assert.Equal("2022-07-01", rows.GetString(3));
        Assert.False(rows.Read());
    }
}

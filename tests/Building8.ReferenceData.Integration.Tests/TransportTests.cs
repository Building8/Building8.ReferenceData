using System.Net;
using System.Reflection;
using System.Text.Json;
using Microsoft.Data.Sqlite;
using Microsoft.VisualBasic.FileIO;
using ModelContextProtocol.Client;

namespace Building8.ReferenceData.Integration.Tests;

public sealed class TransportTests(Demo demo) : IClassFixture<Demo>
{
    private const string Life = "sample.effective-life";
    private const string Branches = "sample.branches";
    private const string Base = "/v1/datasets";

    private static int Numerator(JsonElement record) =>
        record.GetProperty("data").GetProperty("lifeYears").GetProperty("numerator").GetInt32();

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task SdkAndRestReturnIdenticalRecordsChangesAndHistory(bool stdio)
    {
        await using var server = await TestServer.Start(demo.Root, ["--sample"]);
        IClientTransport transport = stdio
            ? new StdioClientTransport(new StdioClientTransportOptions
            {
                Command = "dotnet",
                Arguments = [Demo.Dll("Host"), "--stdio", "--sample", "--root", demo.Root]
            })
            : new HttpClientTransport(new HttpClientTransportOptions
            {
                Endpoint = new Uri(server.Http.BaseAddress!, "/mcp"),
                TransportMode = HttpTransportMode.StreamableHttp
            });
        // Pin the classic initialize handshake here. HostedTests also uses the SDK's
        // current default discovery handshake with a scoped service token.
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(60));
        await using var client = await McpClient.CreateAsync(transport,
            new McpClientOptions { ProtocolVersion = "2025-11-25" }, cancellationToken: timeout.Token);
        var version = typeof(Mcp.ReferenceDataMcp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!;
        Assert.Equal(version.InformationalVersion.Split('+')[0], client.ServerInfo?.Version);
        var tools = await client.ListToolsAsync(cancellationToken: timeout.Token);
        Assert.Equal(new[] { "compare_releases", "describe_dataset", "get_record", "get_record_history",
            "list_datasets", "list_releases", "search_records" }, tools.Select(t => t.Name).Order(StringComparer.Ordinal));

        async Task<JsonElement> Same(string url, string tool, Dictionary<string, object?> args)
        {
            var expected = await server.Get(Base + url);
            var response = await client.CallToolAsync(tool, args, cancellationToken: timeout.Token);
            Assert.False(response.IsError is true, $"{tool} {string.Join(" ", response.Content)}");
            Assert.True(response.StructuredContent.HasValue);
            Assert.True(JsonElement.DeepEquals(expected, response.StructuredContent.Value), $"Mismatch for {url}.");
            var text = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(response.Content));
            Assert.True(JsonElement.DeepEquals(expected, JsonSerializer.Deserialize<JsonElement>(text.Text)));
            return expected;
        }

        var datasets = await Same("", "list_datasets", []);
        Assert.Equal(2, datasets.GetProperty("datasets").GetArrayLength());
        await Same($"/{Life}", "describe_dataset", new() { ["dataset"] = Life });
        var releases = await Same($"/{Life}/releases", "list_releases", new() { ["dataset"] = Life });
        Assert.Equal(3, releases.GetProperty("releases").GetArrayLength());

        var screens = await Same($"/{Life}/records?q=Status%20screens&table=B", "search_records",
            new() { ["dataset"] = Life, ["q"] = "Status screens", ["filters"] = new { table = "B" } });
        var matches = screens.GetProperty("records").EnumerateArray().ToArray();
        Assert.Equal([4, 6], matches.Select(Numerator).Order());
        Assert.Equal(2, matches.Select(r => r.GetProperty("id").GetString()).Distinct().Count());

        var portable = await Same($"/{Life}/records?q=Portable&industry=01113", "search_records",
            new() { ["dataset"] = Life, ["q"] = "Portable", ["filters"] = new { industry = "01113" } });
        var bench = Assert.Single(portable.GetProperty("records").EnumerateArray());
        var id = bench.GetProperty("id").GetString()!;
        Assert.Equal(8, Numerator(bench));
        var earlier = await Same($"/{Life}/records/{id}?release=SIM-1", "get_record",
            new() { ["dataset"] = Life, ["id"] = id, ["release"] = "SIM-1" });
        var row = earlier.GetProperty("record");
        Assert.Equal(10, Numerator(row));
        Assert.Equal("SIM-1", row.GetProperty("evidence")[0].GetProperty("sourceId").GetString());
        Assert.Equal(4, row.GetProperty("evidence")[0].GetProperty("locator").GetProperty("rowIndex").GetInt32());
        var history = await Same($"/{Life}/records/{id}/history", "get_record_history",
            new() { ["dataset"] = Life, ["id"] = id });
        var periods = history.GetProperty("history");
        Assert.Equal(2, periods.GetArrayLength());
        Assert.Equal("2022-07-01", periods[0].GetProperty("observedToExclusive").GetString());
        Assert.Equal(2, periods[1].GetProperty("releaseIds").GetArrayLength());

        var change = await Same($"/{Life}/changes?from=SIM-1&to=SIM-2", "compare_releases",
            new() { ["dataset"] = Life, ["from"] = "SIM-1", ["to"] = "SIM-2" });
        var edit = change.GetProperty("changes").EnumerateArray().Single(c => c.GetProperty("id").GetString() == id);
        Assert.Equal(10, Numerator(edit.GetProperty("before")));
        Assert.Equal(8, Numerator(edit.GetProperty("after")));

        var disclaimer = releases.GetProperty("disclaimer").GetString();
        Assert.False(string.IsNullOrWhiteSpace(disclaimer));
        foreach (var result in new[] { portable, earlier, history, change })
            Assert.Equal(disclaimer, result.GetProperty("disclaimer").GetString());
        foreach (var citation in history.GetProperty("sources").EnumerateArray()
            .Concat(change.GetProperty("sources").EnumerateArray()).Append(portable).Append(earlier))
        {
            var approved = Assert.Single(releases.GetProperty("releases").EnumerateArray(),
                r => r.GetProperty("releaseId").GetString() == citation.GetProperty("releaseId").GetString());
            foreach (var property in new[] { "attribution", "retrievedAt", "verifiedAt", "sourceSha256" })
                Assert.Equal(approved.GetProperty(property).GetString(), citation.GetProperty(property).GetString());
        }
        var cliGet = await Demo.Run("Cli", null, "get", "--root", demo.Root, "--sample", "--dataset", Life,
            "--id", id, "--release", "SIM-1");
        Assert.True(JsonElement.DeepEquals(earlier, JsonSerializer.Deserialize<JsonElement>(cliGet)));

        var fixedRow = await Same($"/{Life}/records?q=Fixed&release=SIM-2", "search_records",
            new() { ["dataset"] = Life, ["q"] = "Fixed", ["release"] = "SIM-2" });
        var cli = await Demo.Run("Cli", null, "search", "--root", demo.Root, "--sample", "--dataset", Life,
            "--q", "Fixed", "--release", "SIM-2");
        Assert.True(JsonElement.DeepEquals(fixedRow, JsonSerializer.Deserialize<JsonElement>(cli)));
        var exact = fixedRow.GetProperty("records")[0];
        Assert.Equal(40, Numerator(exact));
        Assert.Equal(3, exact.GetProperty("data").GetProperty("lifeYears").GetProperty("denominator").GetInt32());
        Assert.Equal(5, exact.GetProperty("evidence")[0].GetProperty("locator").GetProperty("rowIndex").GetInt32());

        var branches = await Same($"/{Branches}/records?weeklyHours=35", "search_records",
            new() { ["dataset"] = Branches, ["filters"] = new { weeklyHours = "35" } });
        Assert.Equal("0010", Assert.Single(branches.GetProperty("records").EnumerateArray()).GetProperty("id").GetString());
        var hours = await Same($"/{Branches}/records/0010/history", "get_record_history",
            new() { ["dataset"] = Branches, ["id"] = "0010" });
        Assert.Equal([30, 35], hours.GetProperty("history").EnumerateArray()
            .Select(p => p.GetProperty("record").GetProperty("data").GetProperty("weeklyHours").GetInt32()));
        var comparison = await Same($"/{Branches}/changes?from=BR-1&to=BR-2", "compare_releases",
            new() { ["dataset"] = Branches, ["from"] = "BR-1", ["to"] = "BR-2" });
        Assert.Equal(1, comparison.GetProperty("counts").GetProperty("branch").GetProperty("modified").GetInt32());

        var invalid = await client.CallToolAsync("search_records",
            new Dictionary<string, object?> { ["dataset"] = Branches, ["filters"] = new { table = "B" } },
            cancellationToken: timeout.Token);
        Assert.True(invalid.IsError);
    }

    [Fact]
    public async Task StdioEmitsNoStartupOrShutdownChatter() =>
        Assert.Empty(await Demo.Run("Host", null, "--stdio", "--sample", "--root", demo.Root));

    [Fact]
    public async Task OpenApiHealthValidationAndCacheRevalidation()
    {
        await using var server = await TestServer.Start(demo.Root, ["--sample"]);
        var http = server.Http;
        Assert.True((await server.Get("/ready")).GetProperty("ready").GetBoolean());
        var api = await server.Get("/openapi/v1.json");
        var routes = api.GetProperty("paths");
        var search = routes.GetProperty("/v1/datasets/{d}/records").GetProperty("get").GetProperty("responses");
        Assert.True(search.GetProperty("200").GetProperty("content").TryGetProperty("application/json", out _));
        Assert.True(search.TryGetProperty("422", out _));
        var file = routes.GetProperty("/v1/datasets/{d}/releases/{r}/files/{file}").GetProperty("get").GetProperty("responses");
        Assert.True(file.GetProperty("200").GetProperty("content").TryGetProperty("text/csv", out _));
        Assert.True(file.TryGetProperty("206", out _));

        Assert.Equal(HttpStatusCode.NotFound, (await http.GetAsync($"{Base}/unknown")).StatusCode);
        foreach (var invalid in new[] { "asOf=2025-02-31", "asOf=2025-01-01&release=SIM-2",
            "q=one&q=two", "cursor=bad", "limit=0", "limit=invalid", "unknown=true" })
            Assert.Equal(HttpStatusCode.BadRequest, (await http.GetAsync($"{Base}/{Life}/records?{invalid}")).StatusCode);

        var url = $"{Base}/{Life}/records?q=Fixed&release=SIM-2";
        var first = await http.GetAsync(url);
        Assert.True(first.Headers.Contains("X-Request-ID"));
        Assert.NotNull(first.Headers.ETag);
        using var conditional = new HttpRequestMessage(HttpMethod.Get, url);
        conditional.Headers.IfNoneMatch.Add(first.Headers.ETag);
        Assert.Equal(HttpStatusCode.NotModified, (await http.SendAsync(conditional)).StatusCode);

        var release = (await server.Get(url)).GetProperty("releaseId").GetString();
        var files = $"{Base}/{Life}/releases/{release}/files";
        var csv = await http.GetAsync($"{files}/effective-life.csv");
        var bytes = await csv.Content.ReadAsByteArrayAsync();
        Assert.Equal($"\"{Abstractions.Wire.Digest(bytes)}\"", csv.Headers.ETag?.Tag);
        Assert.Contains("\"Fixed\"", System.Text.Encoding.UTF8.GetString(bytes));
        using var partial = new HttpRequestMessage(HttpMethod.Get, $"{files}/effective-life.csv");
        partial.Headers.Range = new(0, 19);
        var chunk = await http.SendAsync(partial);
        Assert.Equal(HttpStatusCode.PartialContent, chunk.StatusCode);
        Assert.Equal(bytes[..20], await chunk.Content.ReadAsByteArrayAsync());
        Assert.Equal(csv.Headers.ETag, chunk.Headers.ETag);
        var unlisted = await http.GetAsync($"{files}/directory.secret");
        Assert.False(unlisted.IsSuccessStatusCode);
        var metrics = await http.GetStringAsync("/metrics");
        Assert.Contains("records", metrics);
        Assert.DoesNotContain("Fixed", metrics);
    }

    [Fact]
    public async Task PinnedResultMatchesDownloadedFilesSqliteAndOriginalBytes()
    {
        await using var server = await TestServer.Start(demo.Root, ["--sample"]);
        var selected = await server.Get($"{Base}/{Life}/records?q=Fixed&release=SIM-2");
        var record = Assert.Single(selected.GetProperty("records").EnumerateArray());
        var id = record.GetProperty("id").GetString()!;
        var release = selected.GetProperty("releaseId").GetString()!;
        var files = $"{Base}/{Life}/releases/{release}/files";
        var ndjson = await server.Http.GetStringAsync($"{files}/records.ndjson");
        var downloaded = ndjson.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonSerializer.Deserialize<JsonElement>(line)).Single(r => r.GetProperty("id").GetString() == id);
        Assert.True(JsonElement.DeepEquals(record, downloaded));

        using var csv = new TextFieldParser(new StringReader(await server.Http.GetStringAsync($"{files}/effective-life.csv")));
        csv.SetDelimiters(",");
        var header = csv.ReadFields()!;
        var rows = new List<Dictionary<string, string>>();
        while (!csv.EndOfData) rows.Add(header.Zip(csv.ReadFields()!).ToDictionary(p => p.First, p => p.Second));
        var flat = rows.Single(r => r["id"] == id);
        Assert.Equal(release, flat["releaseId"]);
        Assert.Equal(("40", "3", "SIM-2"), (flat["yearsNumerator"], flat["yearsDenominator"], flat["sourceId"]));
        var evidence = record.GetProperty("evidence")[0];
        Assert.True(JsonElement.DeepEquals(evidence.GetProperty("locator"), JsonSerializer.Deserialize<JsonElement>(flat["locator"])));

        var db = Path.Combine(demo.Root, "catalogues", selected.GetProperty("revision").GetString()!, "catalogue.sqlite");
        using var connection = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = db, Mode = SqliteOpenMode.ReadOnly, Pooling = false
        }.ToString());
        connection.Open();
        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT yearsNumerator, yearsDenominator, sourceId, locator
            FROM effective_lives WHERE id = $id AND releaseId = $release
            """;
        command.Parameters.AddWithValue("$id", id);
        command.Parameters.AddWithValue("$release", release);
        using var result = command.ExecuteReader();
        Assert.True(result.Read());
        Assert.Equal((40, 3, "SIM-2", flat["locator"]), (result.GetInt32(0), result.GetInt32(1),
            result.GetString(2), result.GetString(3)));
        Assert.False(result.Read());

        var original = await File.ReadAllBytesAsync(Path.Combine(Demo.Repository, "tests", "Fixtures", "fixtures", "ato", "SIM-2.html"));
        Assert.Equal(selected.GetProperty("sourceSha256").GetString(), Abstractions.Wire.Digest(original));
        var locator = evidence.GetProperty("locator");
        var table = System.Text.Encoding.UTF8.GetString(original).Split("<table>")[locator.GetProperty("tableIndex").GetInt32()];
        var line = table.Split("<tr>")[locator.GetProperty("rowIndex").GetInt32()].Split("</tr>")[0];
        Assert.Contains("Fixed", line);
        Assert.Contains("13⅓", line);
        Assert.Contains("*#", line);
    }

    [Fact]
    public async Task ProductionRegistrationNeverServesTheSampleStore()
    {
        await using var server = await TestServer.Start(demo.Root);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await server.Http.GetAsync("/ready")).StatusCode);
        foreach (var dataset in new[] { Life, Branches })
            Assert.Equal(HttpStatusCode.NotFound, (await server.Http.GetAsync($"{Base}/{dataset}/records")).StatusCode);
    }

    [Fact]
    public async Task MissingCatalogueDoesNotBreakLivenessOrCreateStore()
    {
        var absent = Path.Combine(demo.Root, "absent");
        await using var server = await TestServer.Start(absent);
        Assert.Equal(HttpStatusCode.OK, (await server.Http.GetAsync("/health")).StatusCode);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, (await server.Http.GetAsync("/ready")).StatusCode);
        Assert.False(Directory.Exists(absent));
    }

    [Fact]
    public async Task MissingRevisionProducesSafeErrorsOnBothTransports()
    {
        var root = Directory.CreateDirectory(Path.Combine(demo.Root, "incomplete")).FullName;
        // A valid pointer whose catalogue file was lost while copying the store.
        await File.WriteAllTextAsync(Path.Combine(root, "current.json"), JsonSerializer.Serialize(new string('a', 64)));
        await using var server = await TestServer.Start(root, ["--sample"]);
        using var response = await server.Http.GetAsync(Base);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        var problem = JsonSerializer.Deserialize<JsonElement>(await response.Content.ReadAsStringAsync());
        var detail = problem.GetProperty("detail").GetString();
        Assert.DoesNotContain(root, detail);

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(server.Http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }), cancellationToken: timeout.Token);
        var result = await client.CallToolAsync("list_datasets", cancellationToken: timeout.Token);
        Assert.True(result.IsError);
        var error = Assert.IsType<ModelContextProtocol.Protocol.TextContentBlock>(Assert.Single(result.Content));
        Assert.Equal(detail, error.Text);
    }

    [Fact]
    public async Task CursorHoldsReleaseAcrossPromotion()
    {
        var root = Path.Combine(demo.Root, "rolling");
        var created = JsonSerializer.Deserialize<JsonElement>(await Demo.Run("Cli", null, "demo", "--root", root));
        string Field(string source, string key) => created.GetProperty("releases").EnumerateArray()
            .Single(r => r.GetProperty("sourceId").GetString() == source).GetProperty(key).GetString()!;

        await Demo.Run("Cli", null, "rollback", "--revision", Field("BR-1", "revision"), "--sample", "--root", root);
        await using var server = await TestServer.Start(root, ["--sample"]);
        var url = $"{Base}/{Branches}/records?limit=2";
        var first = await server.Get(url);
        Assert.Equal(Field("BR-1", "releaseId"), first.GetProperty("releaseId").GetString());
        var cursor = Uri.EscapeDataString(first.GetProperty("nextCursor").GetString()!);

        await Demo.Run("Cli", null, "promote", "--release", Field("BR-2", "releaseId"), "--sample", "--root", root);
        Assert.Equal(Field("BR-2", "releaseId"), (await server.Get(url)).GetProperty("releaseId").GetString());
        var second = await server.Get($"{url}&cursor={cursor}");
        Assert.Equal(Field("BR-1", "releaseId"), second.GetProperty("releaseId").GetString());
        Assert.Equal("0012", second.GetProperty("records")[0].GetProperty("id").GetString());
    }
}

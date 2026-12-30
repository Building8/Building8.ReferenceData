using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Server.Kestrel.Core;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Building8.ReferenceData.Integration.Tests;

public sealed class ConfigurationTests(Demo demo) : IClassFixture<Demo>
{
    private static readonly string[] Hosted =
    [
        "--Hosted=true", "--PublicOrigin=https://data.example", "--Issuer=https://issuer.example",
        "--Audience=urn:example", "--ReadScope=example.read"
    ];

    [Fact]
    public async Task OperatorAndHostHonourSeparateSampleAndProductionRoots()
    {
        var other = Path.Combine(demo.Root, "unused");
        var settings = new Dictionary<string, string>
        {
            ["REFERENCE_DEMO_ROOT"] = demo.Root,
            ["REFERENCE_ROOT"] = other
        };
        var response = await Demo.RunConfigured("Cli", null, 0, settings, "search", "--sample", "--q", "Fixed");
        Assert.NotEmpty(JsonSerializer.Deserialize<JsonElement>(response).GetProperty("records").EnumerateArray());
        await using var app = Host.Program.Build(["--sample"], b =>
        {
            foreach (var (key, value) in settings) b.Configuration[key] = value;
            // The generic host imports DOTNET_ROOT as "root" on systems that set it.
            b.Configuration["root"] = other;
        });
        Assert.True(app.Services.GetRequiredService<IReferenceQueries>().Ready);
        settings["REFERENCE_DEMO_ROOT"] = other;
        await Demo.RunConfigured("Cli", null, 0, settings, "status", "--sample", "--root", demo.Root);
        await using var explicitRoot = Host.Program.Build(["--sample", "--root", demo.Root], b =>
            b.Configuration["REFERENCE_DEMO_ROOT"] = other);
        Assert.True(explicitRoot.Services.GetRequiredService<IReferenceQueries>().Ready);
        Assert.False(Directory.Exists(other));
    }

    [Fact]
    public async Task OperatorRejectsMalformedOverridesBeforeUsingTheStore()
    {
        var error = await Demo.RunConfigured("Cli", null, 1, new() { ["REFERENCE_MAX_AGE_DAYS"] = "unknown" }, "status");
        Assert.Contains("REFERENCE_MAX_AGE_DAYS", error);
        error = await Demo.RunConfigured("Cli", null, 1, new() { ["REFERENCE_ROOT"] = "  " }, "status");
        Assert.Contains("REFERENCE_ROOT", error);
    }

    [Theory]
    [InlineData("--root")]
    [InlineData("--Hosted")]
    [InlineData("--sample=true")]
    [InlineData("--Issuer=https://issuer.example")]
    [InlineData("--TrustEdge=true")]
    [InlineData("--RequestsPerMinute=0")]
    [InlineData("--MaxRequestBodyBytes=16777217")]
    [InlineData("--MaxConcurrentConnections=0")]
    [InlineData("--RequestHeadersTimeoutSeconds=-1")]
    [InlineData("--BlobIdentityClientId=invalid")]
    [InlineData("--RefreshIntervalSeconds=300")]
    public void BadConfigurationStopsStartup(string argument) =>
        Assert.Throws<InvalidOperationException>(() => Host.Program.Build([argument]));

    [Theory]
    [InlineData("--root=")]
    [InlineData("--REFERENCE_COMPARISON_WAIT_SECONDS=0")]
    [InlineData("--REFERENCE_MAX_AGE_DAYS=31")]
    public void InvalidReaderSettingsStopStartup(string argument) =>
        Assert.ThrowsAny<ArgumentException>(() => Host.Program.Build([argument]));

    [Fact]
    public void BooleanValuesCannotAccidentallyEnableSampleMode() =>
        Assert.Throws<InvalidOperationException>(() => Host.Program.Build(["--sample", "false"]));

    [Fact]
    public async Task HttpLimitsReachKestrel()
    {
        await using var app = Host.Program.Build(["--urls", "http://127.0.0.1:0",
            "--MaxRequestBodyBytes=2048", "--MaxConcurrentConnections=9", "--RequestHeadersTimeoutSeconds=7"]);
        await app.StartAsync();
        var limits = app.Services.GetRequiredService<IOptions<KestrelServerOptions>>().Value.Limits;
        Assert.Equal(2048, limits.MaxRequestBodySize);
        Assert.Equal(9, limits.MaxConcurrentConnections);
        Assert.Equal(TimeSpan.FromSeconds(7), limits.RequestHeadersTimeout);
        await app.StopAsync();
    }

    [Fact]
    public async Task ValidHostedSettingsCanBeResolvedWithoutCloudCredentials()
    {
        await using var app = Host.Program.Build([.. Hosted, "--TokenClockSkewSeconds=0",
            "--BlobContainer=https://example.blob.core.windows.net/data", "--RefreshIntervalSeconds=60",
            $"--BlobIdentityClientId={Guid.NewGuid():D}"]);
        var jwt = app.Services.GetRequiredService<IOptionsMonitor<JwtBearerOptions>>()
            .Get(JwtBearerDefaults.AuthenticationScheme);
        Assert.Equal(TimeSpan.Zero, jwt.TokenValidationParameters.ClockSkew);
    }

    [Theory]
    [InlineData("--TokenClockSkewSeconds=31", "TokenClockSkewSeconds")]
    [InlineData("--RefreshIntervalSeconds=29", "RefreshIntervalSeconds")]
    [InlineData("--RefreshIntervalSeconds=86401", "RefreshIntervalSeconds")]
    [InlineData("--BlobIdentityClientId=not-a-guid", "BlobIdentityClientId")]
    [InlineData("--BlobIdentityClientId=00000000-0000-0000-0000-000000000000", "BlobIdentityClientId")]
    public void InvalidHostedValuesAreRejectedAtStartup(string option, string expected)
    {
        var ex = Assert.ThrowsAny<Exception>(() => Host.Program.Build([.. Hosted,
            "--BlobContainer=https://example.blob.core.windows.net/data", option]));
        Assert.Contains(expected, ex.Message);
    }

    [Fact]
    public Task StdioCannotSilentlyIgnoreRemoteRefresh() =>
        Assert.ThrowsAsync<InvalidOperationException>(() => Host.Program.Main(["--stdio", "--BlobContainer=https://example.invalid/"]));
}

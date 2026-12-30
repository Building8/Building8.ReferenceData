using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

public sealed class RegisterHttpTests
{
    [Fact]
    public void DiscoveryAndRegisterNoticesUseTheReviewedLinks()
    {
        using var manifest = JsonDocument.Parse(OpenDepreciationDataset.Resource("sources.json"));
        var discovery = manifest.RootElement.GetProperty("discovery");
        Assert.Equal(discovery.GetProperty("root").GetString(), FederalRegister.Api);
        var api = new Uri(FederalRegister.Api);
        Assert.Equal("https", api.Scheme);
        Assert.Equal("api.prod.legislation.gov.au", api.Host);
        Assert.EndsWith("/", api.AbsolutePath);

        foreach (var source in HistoricalSchedules.AllEditions)
        {
            bool register = source.SeriesId != "TR2000/18" || HistoricalSchedules.FileNames(source.SourceId).Length > 1;
            var notice = FederalRegister.Attribution(source, DateTimeOffset.UnixEpoch);
            foreach (var name in new[] { "terms", "licence" })
                Assert.Equal(register, notice.Contains(discovery.GetProperty(name).GetString()!));
        }
    }

    [Fact]
    public void UserAgentIdentifiesTheBuildWithoutItsRevision()
    {
        var product = RegisterHttp.UserAgent.Product!;
        var build = typeof(OpenDepreciationDataset).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()!;
        Assert.Equal("Building8.ReferenceData", product.Name);
        Assert.Equal(build.InformationalVersion.Split('+')[0], product.Version);
    }

    [Fact]
    public void RetryAfterAcceptsBothFormatsAndNeverShortensALongWait()
    {
        var now = new DateTimeOffset(2025, 1, 1, 0, 0, 0, TimeSpan.Zero);
        Assert.Equal(TimeSpan.FromSeconds(10), RegisterHttp.RetryDelay(null, now));
        Assert.Equal(TimeSpan.FromSeconds(12), RegisterHttp.RetryDelay(RetryConditionHeaderValue.Parse("12"), now));
        Assert.Equal(TimeSpan.FromSeconds(30), RegisterHttp.RetryDelay(
            RetryConditionHeaderValue.Parse("Wed, 01 Jan 2025 00:00:30 GMT"), now));
        Assert.Equal(TimeSpan.Zero, RegisterHttp.RetryDelay(new(now.AddSeconds(-1)), now));
        Assert.Null(RegisterHttp.RetryDelay(new(TimeSpan.FromSeconds(31)), now));
        Assert.Null(RegisterHttp.RetryDelay(new(now.AddSeconds(31)), now));
    }

    [Theory]
    [InlineData("http://api.prod.legislation.gov.au/v1/")]
    [InlineData("https://api.prod.legislation.gov.au:9443/v1/")]
    [InlineData("https://example.org/v1/")]
    [InlineData("https://www.ato.gov.au/law/")]
    public async Task RequestsOutsideTheReviewedOriginsFailBeforeNetworkAccess(string address)
    {
        var cancelled = new CancellationToken(canceled: true);
        await Assert.ThrowsAsync<InvalidDataException>(() => RegisterHttp.ReadAsync(new(address), null, 1, cancelled));
    }
}

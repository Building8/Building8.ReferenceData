using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Client;

namespace Building8.ReferenceData.Integration.Tests;

public sealed class HostedTests(Demo demo) : IClassFixture<Demo>
{
    private const string Authority = "https://issuer.example";
    private const string Audience = "urn:reference-data";
    private const string Resource = "https://data.example/mcp";

    // Intercept only the authority's discovery and public key requests. The app's
    // JwtBearer handler performs normal discovery, signature and claims validation.
    private sealed class TestIssuer : HttpMessageHandler
    {
        private readonly RSA _rsa = RSA.Create(2048);

        public string Token(string audience = Audience, string scope = "reference.read",
            string issuer = Authority, bool expired = false)
        {
            var now = DateTime.UtcNow;
            return new JsonWebTokenHandler().CreateToken(new SecurityTokenDescriptor
            {
                Issuer = issuer,
                Audience = audience,
                NotBefore = now.AddMinutes(-10),
                IssuedAt = now.AddMinutes(-10),
                Expires = now.AddMinutes(expired ? -5 : 10),
                Claims = new Dictionary<string, object>
                {
                    ["sub"] = "local-service", ["scope"] = scope, ["client_id"] = "local-service",
                    ["jti"] = Guid.NewGuid().ToString()
                },
                SigningCredentials = new SigningCredentials(new RsaSecurityKey(_rsa) { KeyId = "test" },
                    SecurityAlgorithms.RsaSha256)
            });
        }

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var key = _rsa.ExportParameters(false);
            object metadata = request.RequestUri?.AbsoluteUri switch
            {
                Authority + "/.well-known/openid-configuration" =>
                    new { issuer = Authority, jwks_uri = Authority + "/keys" },
                Authority + "/keys" => new
                {
                    keys = new[] { new { kid = "test", kty = "RSA", use = "sig", alg = "RS256",
                        n = Base64UrlEncoder.Encode(key.Modulus!), e = Base64UrlEncoder.Encode(key.Exponent!) } }
                },
                _ => throw new InvalidOperationException("Unexpected issuer endpoint.")
            };
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = JsonContent.Create(metadata) });
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing) _rsa.Dispose();
            base.Dispose(disposing);
        }
    }

    [Fact]
    public void HostedConfigurationMustBeComplete()
    {
        var ex = Assert.Throws<InvalidOperationException>(() => Host.Program.Build(["--Hosted=true", "--PublicOrigin="]));
        Assert.Contains("PublicOrigin", ex.Message);
    }

    [Fact]
    public void RemoteRefreshCannotWriteIntoASampleCatalogue()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Host.Program.Build([
            "--sample", "--Hosted=true", "--PublicOrigin=https://data.example", $"--Issuer={Authority}",
            $"--Audience={Audience}", "--ReadScope=reference.read", "--BlobContainer=https://storage.example/release"
        ]));
        Assert.Contains("sample", error.Message);
    }

    [Fact]
    public async Task StandardIoIsExclusiveWithTheHttpListener()
    {
        Assert.Throws<InvalidOperationException>(() => Host.Program.Build(["--stdio"]));
        await Assert.ThrowsAsync<InvalidOperationException>(() => Host.Program.Main(["--stdio", "--URLs=http://127.0.0.1:0"]));
    }

    [Fact]
    public async Task HostedRequestsValidateTransportHostOriginTokenAndScope()
    {
        using var issuer = new TestIssuer();
        await using var server = await TestServer.Start(demo.Root,
            ["--sample", "--Hosted=true", "--PublicOrigin=https://data.example", $"--Issuer={Authority}",
             $"--Audience={Audience}", "--ReadScope=reference.read", "--TrustEdge=true"],
            builder => builder.Services.Configure<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme,
                options => options.BackchannelHttpHandler = issuer));
        var http = server.Http;
        var headers = http.DefaultRequestHeaders;
        const string datasets = "/v1/datasets";
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(datasets)).StatusCode);
        headers.Host = "data.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(datasets)).StatusCode);
        headers.Add("X-Forwarded-Proto", "https");
        headers.Add("Origin", "https://wrong.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await http.GetAsync(datasets)).StatusCode);
        headers.Remove("Origin");
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(datasets)).StatusCode);

        var challenge = await http.PostAsync("/mcp", null);
        Assert.Equal(HttpStatusCode.Unauthorized, challenge.StatusCode);
        var www = challenge.Headers.WwwAuthenticate.ToString();
        Assert.Contains("scope=\"reference.read\"", www);
        Assert.Contains("resource_metadata=\"https://data.example/.well-known/oauth-protected-resource/mcp\"", www);
        var metadata = await server.Get("/.well-known/oauth-protected-resource/mcp");
        Assert.Equal(Resource, metadata.GetProperty("resource").GetString());
        Assert.Equal(Authority, metadata.GetProperty("authorization_servers")[0].GetString());
        Assert.Equal("reference.read", metadata.GetProperty("scopes_supported")[0].GetString());

        using var otherSigner = new TestIssuer();
        foreach (var bad in new[] { issuer.Token("unrelated"), issuer.Token(Resource), issuer.Token(expired: true),
            issuer.Token(issuer: "https://other.example"), otherSigner.Token() })
        {
            headers.Authorization = new AuthenticationHeaderValue("Bearer", bad);
            Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(datasets)).StatusCode);
        }
        headers.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Token(scope: "reference.read.extra"));
        var denied = await http.GetAsync(datasets);
        Assert.Equal(HttpStatusCode.Forbidden, denied.StatusCode);
        Assert.Contains("insufficient_scope", denied.Headers.WwwAuthenticate.ToString());

        headers.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Token(Resource, scope: "other"));
        var stepUp = await http.PostAsync("/mcp", null);
        Assert.Equal(HttpStatusCode.Forbidden, stepUp.StatusCode);
        Assert.Contains("insufficient_scope", stepUp.Headers.WwwAuthenticate.ToString());
        Assert.Contains("resource_metadata", stepUp.Headers.WwwAuthenticate.ToString());

        headers.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Token(scope: "other reference.read"));
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(datasets)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsync("/mcp", null)).StatusCode);

        headers.Authorization = new AuthenticationHeaderValue("Bearer", issuer.Token(Resource));
        await using var client = await McpClient.CreateAsync(new HttpClientTransport(new HttpClientTransportOptions
        {
            Endpoint = new Uri(http.BaseAddress!, "/mcp"),
            TransportMode = HttpTransportMode.StreamableHttp
        }, http));
        Assert.Equal(7, (await client.ListToolsAsync()).Count);
        var datasetsResult = await client.CallToolAsync("list_datasets");
        Assert.Equal(2, datasetsResult.StructuredContent!.Value.GetProperty("datasets").GetArrayLength());
    }

    [Fact]
    public async Task RateCapProtectsRequestsWithoutStarvingProbes()
    {
        await using var server = await TestServer.Start(demo.Root, ["--sample", "--RequestsPerMinute=1"]);
        Assert.Equal(HttpStatusCode.OK, (await server.Http.GetAsync("/v1/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.TooManyRequests, (await server.Http.GetAsync("/v1/datasets")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await server.Http.GetAsync("/ready")).StatusCode);
    }
}

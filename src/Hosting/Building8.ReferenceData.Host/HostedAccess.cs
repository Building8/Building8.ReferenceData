using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Authorization;
using Microsoft.IdentityModel.Tokens;
using ModelContextProtocol.Authentication;

namespace Building8.ReferenceData.Host;

/// <summary>Defines access requirements shared by the JWT bearer handler and MCP resource metadata.</summary>
/// <param name="PublicOrigin">The external HTTPS origin used to validate the Host and identify the MCP resource.</param>
/// <param name="Issuer">The trusted authority providing discovery metadata and signing keys.</param>
/// <param name="Audience">The REST token audience. The MCP resource uses its own absolute endpoint URI.</param>
/// <param name="ReadScope">The exact scope required to read the catalogue.</param>
/// <param name="TrustEdge">Whether a trusted ingress supplies the external protocol header.</param>
/// <param name="ClockSkew">Permitted clock difference for token lifetime validation.</param>
internal sealed record HostedAccess(Uri PublicOrigin, string Issuer, string Audience, string ReadScope, bool TrustEdge, TimeSpan ClockSkew)
{
    private string Resource => PublicOrigin + "mcp";
    private string Metadata => PublicOrigin + ".well-known/oauth-protected-resource/mcp";

    /// <summary>Validates the full hosted configuration before the application accepts requests.</summary>
    /// <param name="config">The resolved application configuration.</param>
    /// <returns>The access requirements, or <see langword="null"/> when hosted mode is disabled.</returns>
    /// <exception cref="InvalidOperationException">A required setting is missing or malformed.</exception>
    public static HostedAccess? Read(IConfiguration config)
    {
        if (!config.GetValue<bool>("Hosted"))
        {
            if (config["PublicOrigin"] is not null || config["Issuer"] is not null || config["Audience"] is not null ||
                config["ReadScope"] is not null || config["TokenClockSkewSeconds"] is not null || config.GetValue<bool>("TrustEdge"))
                throw new InvalidOperationException("Hosted access settings require Hosted=true.");
            return null;
        }

        string Required(string key) => string.IsNullOrWhiteSpace(config[key])
            ? throw new InvalidOperationException($"Hosted mode requires {key}.") : config[key]!;

        static Uri Https(string value)
        {
            if (!Uri.TryCreate(value, UriKind.Absolute, out var uri) || uri.Scheme != "https" ||
                uri.UserInfo != "" || uri.Query != "" || uri.Fragment != "")
                throw new InvalidOperationException("PublicOrigin and Issuer must be absolute HTTPS URLs.");
            return uri;
        }

        var origin = Https(Required("PublicOrigin"));
        if (origin.AbsolutePath != "/")
            throw new InvalidOperationException("PublicOrigin must contain only scheme, host and optional port.");
        var issuer = Required("Issuer");
        Https(issuer);
        var scope = Required("ReadScope");
        if (!Regex.IsMatch(scope, @"\A[a-zA-Z0-9._:/-]{1,128}\z"))
            throw new InvalidOperationException("ReadScope must name a single read permission.");
        var skew = TimeSpan.FromSeconds(config.Integer("TokenClockSkewSeconds", 30, 0, 30));
        return new HostedAccess(origin, issuer, Required("Audience"), scope, config.GetValue<bool>("TrustEdge"), skew);
    }

    /// <summary>Registers issuer, audience, expiry and scope checks for REST and MCP requests.</summary>
    /// <param name="services">The HTTP application's service collection.</param>
    public void Configure(IServiceCollection services)
    {
        services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
            .AddJwtBearer(options =>
            {
                options.Authority = Issuer;
                options.MapInboundClaims = false;
                options.IncludeErrorDetails = false;
                options.TokenValidationParameters = new TokenValidationParameters
                {
                    ValidateIssuerSigningKey = true,
                    RequireSignedTokens = true,
                    ValidateIssuer = true,
                    ValidIssuer = Issuer,
                    ValidateAudience = true,
                    ValidAudiences = [Audience, Resource],
                    IgnoreTrailingSlashWhenValidatingAudience = false,
                    RequireExpirationTime = true,
                    ValidateLifetime = true,
                    ClockSkew = ClockSkew
                };
                options.Events = new JwtBearerEvents
                {
                    OnTokenValidated = context =>
                    {
                        var audience = IsMcp(context.Request) ? Resource : Audience;
                        if (context.SecurityToken.Issuer != Issuer ||
                            !context.Principal!.HasClaim("aud", audience))
                            context.Fail("Invalid issuer or resource.");
                        return Task.CompletedTask;
                    },
                    OnChallenge = context =>
                    {
                        context.HandleResponse();
                        context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                        context.Response.Headers.WWWAuthenticate = Challenge(context.Request,
                            context.AuthenticateFailure is null ? null : "invalid_token");
                        return Task.CompletedTask;
                    },
                    OnForbidden = context =>
                    {
                        context.Response.Headers.WWWAuthenticate = Challenge(context.Request, "insufficient_scope");
                        return Task.CompletedTask;
                    }
                };
            })
            .AddMcp(options =>
            {
                options.ResourceMetadataUri = new Uri(Metadata);
                options.ResourceMetadata = new ProtectedResourceMetadata
                {
                    Resource = Resource,
                    AuthorizationServers = [Issuer],
                    ScopesSupported = [ReadScope],
                    BearerMethodsSupported = ["header"]
                };
            });

        services.AddAuthorization(options =>
        {
            options.DefaultPolicy = options.FallbackPolicy = new AuthorizationPolicyBuilder()
                .RequireAuthenticatedUser()
                .RequireAssertion(context => context.User.Claims
                    .Where(c => c.Type is "scope" or "scp")
                    .Any(c => c.Value.Split(' ').Contains(ReadScope, StringComparer.Ordinal)))
                .Build();
        });
    }

    private static bool IsMcp(HttpRequest request) => request.Path.StartsWithSegments("/mcp");

    private string Challenge(HttpRequest request, string? error) =>
        $"Bearer scope=\"{ReadScope}\"" +
        (IsMcp(request) ? $", resource_metadata=\"{Metadata}\"" : "") +
        (error is null ? "" : $", error=\"{error}\"");
}

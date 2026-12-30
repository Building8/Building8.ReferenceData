using System.Collections.Concurrent;
using System.Diagnostics;
using System.Net;
using System.Threading.RateLimiting;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Api;
using Building8.ReferenceData.Mcp;

namespace Building8.ReferenceData.Host;

/// <summary>Runs the read-only REST and MCP interfaces against a single catalogue.</summary>
public static class Program
{
    /// <summary>Starts the HTTP host, or a local MCP process when <c>--stdio</c> is present.</summary>
    /// <param name="args">
    /// Host configuration arguments. Use <c>--root</c> to choose a catalogue directory and
    /// <c>--sample</c> for synthetic datasets. The local HTTP default is <c>http://127.0.0.1:5080</c>.
    /// </param>
    /// <returns>A task that completes when the selected host shuts down.</returns>
    /// <exception cref="InvalidOperationException">
    /// Standard I/O was combined with hosted access or an explicit HTTP listener,
    /// or the HTTP host configuration is invalid.
    /// </exception>
    public static async Task Main(string[] args)
    {
        if (args.Contains("--stdio"))
        {
            var builder = Microsoft.Extensions.Hosting.Host.CreateApplicationBuilder(ConfigurationArgs(args));
            if (args.Any(a => a.Equals("--urls", StringComparison.OrdinalIgnoreCase) ||
                    a.StartsWith("--urls=", StringComparison.OrdinalIgnoreCase)) ||
                builder.Configuration.GetValue<bool>("Hosted"))
                throw new InvalidOperationException("Use --stdio only as a local process without --urls or Hosted.");
            builder.Logging.ClearProviders();
            var sample = args.Contains("--sample");
            builder.Services.AddSingleton(Composition.Reader(Root(builder.Configuration, sample), sample));
            builder.Services.AddReferenceDataMcp(stdio: true);
            await builder.Build().RunAsync();
            return;
        }

        await using var app = Build(args);
        await app.RunAsync();
    }

    private static string[] ConfigurationArgs(string[] args) =>
        args.Where(a => a is not "--sample" and not "--stdio").ToArray();

    private static string Root(IConfiguration config, bool sample) =>
        Path.GetFullPath(config["root"] ?? (sample ? "artifacts/demo" : "artifacts/local"));

    /// <summary>Builds the REST and Streamable HTTP MCP application without starting its listener.</summary>
    /// <param name="args">HTTP configuration, including the optional catalogue root and sample flag.</param>
    /// <param name="configure">
    /// An optional callback for configuring the builder before access checks and service registration.
    /// </param>
    /// <returns>The configured application. Its caller controls startup, shutdown and disposal.</returns>
    /// <exception cref="InvalidOperationException">
    /// Standard I/O was requested, hosted settings are incomplete, the request limit is invalid,
    /// or the selected catalogue cannot use remote refresh.
    /// </exception>
    public static WebApplication Build(string[] args, Action<WebApplicationBuilder>? configure = null)
    {
        if (args.Contains("--stdio"))
            throw new InvalidOperationException("Use the local stdio entry point instead of the HTTP builder.");
        var builder = WebApplication.CreateBuilder(ConfigurationArgs(args));
        configure?.Invoke(builder);
        var config = builder.Configuration;
        var access = HostedAccess.Read(config);
        var sample = args.Contains("--sample");
        if (sample && config["BlobContainer"] is { Length: > 0 })
            throw new InvalidOperationException("A sample catalogue cannot use BlobContainer refresh.");
        var root = Root(config, sample);
        var limit = config.GetValue("RequestsPerMinute", 600);
        if (limit < 1) throw new InvalidOperationException("RequestsPerMinute must be positive.");

        if (string.IsNullOrEmpty(config["urls"]))
            builder.WebHost.UseUrls("http://127.0.0.1:5080");
        builder.WebHost.ConfigureKestrel(server =>
        {
            server.Limits.MaxRequestBodySize = 1024 * 1024;
            server.Limits.MaxConcurrentConnections = 256;
            server.Limits.RequestHeadersTimeout = TimeSpan.FromSeconds(15);
        });

        // Framework request logs may include query strings, tokens or raw protocol messages.
        builder.Logging.ClearProviders().AddJsonConsole()
            .AddFilter((category, level) =>
                category?.StartsWith("Building8.ReferenceData", StringComparison.Ordinal) == true &&
                level >= LogLevel.Information);

        builder.Services.AddSingleton(Composition.Reader(root, sample));
        builder.Services.AddCatalogueRefresh(config, root);
        builder.Services.AddReferenceDataApi();
        builder.Services.AddReferenceDataMcp();
        access?.Configure(builder.Services);
        builder.Services.AddRateLimiter(options =>
        {
            options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
            options.GlobalLimiter = PartitionedRateLimiter.Create<HttpContext, string>(_ =>
                RateLimitPartition.GetFixedWindowLimiter("all", _ => new FixedWindowRateLimiterOptions
                {
                    PermitLimit = limit, Window = TimeSpan.FromMinutes(1)
                }));
        });

        var app = builder.Build();
        var requests = new ConcurrentDictionary<string, long>();
        app.UseRouting();
        app.Use(async (context, next) =>
        {
            var route = (context.GetEndpoint() as RouteEndpoint)?.RoutePattern.RawText ?? "unmapped";
            context.Response.Headers["X-Request-ID"] = context.TraceIdentifier;
            var start = Stopwatch.GetTimestamp();
            try
            {
                if (!IsAllowed(context, access, sample))
                {
                    context.Response.StatusCode = StatusCodes.Status403Forbidden;
                    return;
                }
                await next(context);
            }
            catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
            {
                context.Abort();
            }
            catch (Exception e)
            {
                app.Logger.LogError("Request {Id} failed with {Failure}", context.TraceIdentifier, e.GetType().Name);
                if (context.Response.HasStarted) context.Abort();
                else await Results.Problem(statusCode: e is BadHttpRequestException bad ? bad.StatusCode : 500)
                    .ExecuteAsync(context);
            }
            finally
            {
                var status = context.Response.StatusCode;
                requests.AddOrUpdate($"{route} {status}", 1, (_, count) => count + 1);
                app.Logger.LogInformation("Request {Id} {Route} {Status} {ElapsedMs} ms",
                    context.TraceIdentifier, route, status, Stopwatch.GetElapsedTime(start).TotalMilliseconds);
            }
        });
        app.UseRateLimiter();
        if (access is not null)
        {
            app.UseAuthentication();
            app.UseAuthorization();
        }

        app.MapGet("/health", () => Results.Ok(new { alive = true }))
            .AllowAnonymous().DisableRateLimiting().ExcludeFromDescription();
        app.MapGet("/ready", (IReferenceQueries data, RefreshState refresh) =>
        {
            var ready = data.Ready;
            return Results.Json(new { ready, refresh.Stale }, statusCode: ready ? 200 : 503);
        }).AllowAnonymous().DisableRateLimiting().ExcludeFromDescription();
        app.MapGet("/metrics", (ToolCounters tools) => new { requests, tools = tools.Counts })
            .ExcludeFromDescription();
        app.MapReferenceDataApi();
        app.MapReferenceDataMcp();
        app.Lifetime.ApplicationStarted.Register(() =>
            app.Logger.LogInformation("Listening on {Addresses}", string.Join(", ", app.Urls)));
        return app;
    }

    private static bool IsAllowed(HttpContext context, HostedAccess? access, bool sample)
    {
        var request = context.Request;
        // Internal container probes cannot be expected to carry public ingress headers.
        if (request.Path == "/health" || request.Path == "/ready") return true;

        if (access is not null)
        {
            if (access.TrustEdge && request.Headers["X-Forwarded-Proto"] == "https") request.Scheme = "https";
            if (!request.IsHttps || !string.Equals(request.Host.Value, access.PublicOrigin.Authority,
                StringComparison.OrdinalIgnoreCase)) return false;
        }
        else
        {
            if (request.Host.Host.ToLowerInvariant() is not ("127.0.0.1" or "localhost" or "[::1]")) return false;
            if (!sample && context.Connection.RemoteIpAddress is { } remote && !IPAddress.IsLoopback(remote))
                return false;
        }

        return !request.Headers.TryGetValue("Origin", out var origin) ||
            string.Equals(origin.ToString(), $"{request.Scheme}://{request.Host}", StringComparison.OrdinalIgnoreCase);
    }
}

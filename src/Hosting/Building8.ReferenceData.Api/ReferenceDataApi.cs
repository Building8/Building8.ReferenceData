using System.Security.Cryptography;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Net.Http.Headers;

namespace Building8.ReferenceData.Api;

/// <summary>Registers and maps the read-only catalogue REST API for ASP.NET Core.</summary>
/// <remarks>
/// Supply an <see cref="IReferenceQueries"/> implementation through dependency injection.
/// The hosting application controls access to both the API and its OpenAPI document.
/// </remarks>
public static class ReferenceDataApi
{
    /// <summary>Registers the services that describe the catalogue routes in OpenAPI.</summary>
    /// <param name="services">The application's service collection.</param>
    /// <returns>The same collection for further configuration before building the application.</returns>
    public static IServiceCollection AddReferenceDataApi(this IServiceCollection services) =>
        services.AddOpenApi();

    /// <summary>Maps the catalogue GET routes under <c>/v1/datasets</c> and the document at <c>/openapi/v1.json</c>.</summary>
    /// <param name="endpoints">The route builder for the application or the group that owns these paths.</param>
    /// <remarks>
    /// Call <see cref="AddReferenceDataApi"/> during service registration first.
    /// JSON responses support conditional requests using ETags. Downloads additionally support byte ranges.
    /// Query errors are returned as HTTP problem details.
    /// </remarks>
    public static void MapReferenceDataApi(this IEndpointRouteBuilder endpoints)
    {
        endpoints.MapOpenApi();
        var api = endpoints.MapGroup("/v1/datasets").WithTags("Reference data");
        const string notice = "Keep attribution and disclaimer with quoted values. retrievedAt is the source download time. " +
            "verifiedAt is the most recent source check or approval.";
        api.AddEndpointFilter(async (context, next) =>
        {
            try
            {
                if (context.HttpContext.Request.Query.Any(p => p.Value.Count != 1))
                    throw new QueryException("Supply each query parameter only once.");
                return await next(context);
            }
            catch (QueryException ex)
            {
                return Results.Problem(statusCode: ex.Status, detail: ex.Message);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException)
            {
                return Results.Problem(statusCode: StatusCodes.Status503ServiceUnavailable,
                    detail: "The selected catalogue could not be read or verified.");
            }
        });

        JsonGet(api, "", (HttpContext http, IReferenceQueries data) =>
        {
            AllowOnly(http);
            return Json(http, data.ListDatasets());
        }).WithSummary("List available datasets");

        JsonGet(api, "/{d}", (HttpContext http, IReferenceQueries data, string d) =>
        {
            AllowOnly(http);
            return Json(http, data.DescribeDataset(d));
        }).WithSummary("Describe record types, filters, source coverage and schemas");

        JsonGet(api, "/{d}/releases", (HttpContext http, IReferenceQueries data, string d) =>
        {
            AllowOnly(http);
            return Json(http, data.ListReleases(d));
        }).WithSummary("List immutable releases, corrections and downloads")
          .WithDescription("Each release includes its attribution and source dates. " + notice);

        JsonGet(api, "/{d}/records", (HttpContext http, IReferenceQueries data, string d,
            string? q, string? type, string? release, string? asOf, int? limit, string? cursor) =>
        {
            string[] reserved = ["q", "type", "release", "asOf", "limit", "cursor"];
            var filters = http.Request.Query.Where(p => !reserved.Contains(p.Key, StringComparer.OrdinalIgnoreCase))
                .ToDictionary(p => p.Key, p => p.Value.ToString());
            var query = new SearchQuery(q, type, release, asOf, filters, limit ?? PageSize.Default, cursor);
            return Json(http, data.SearchRecords(d, query, http.RequestAborted));
        }).WithSummary("Search published records")
          .WithDescription("Supply release or asOf (YYYY-MM-DD). Pass declared filters as extra query keys. Repeat the same query with nextCursor as cursor. " + notice);

        JsonGet(api, "/{d}/records/{id}", (HttpContext http, IReferenceQueries data,
            string d, string id, string? release, string? asOf) =>
        {
            AllowOnly(http, "release", "asOf");
            return Json(http, data.GetRecord(d, id, release, asOf));
        }).WithSummary("Resolve a record and its source evidence")
          .WithDescription(notice);

        JsonGet(api, "/{d}/records/{id}/history", (HttpContext http, IReferenceQueries data, string d, string id) =>
        {
            AllowOnly(http);
            return Json(http, data.GetRecordHistory(d, id));
        }).WithSummary("Show observed intervals in the active catalogue")
          .WithDescription("Match each observed release ID to its attribution in sources. " + notice);

        JsonGet(api, "/{d}/changes", (HttpContext http, IReferenceQueries data, string d,
            string from, string to, bool? full, int? limit, string? cursor) =>
        {
            AllowOnly(http, "from", "to", "full", "limit", "cursor");
            return Json(http, data.CompareReleases(d, from, to, full ?? false, limit ?? PageSize.Default, cursor, http.RequestAborted));
        }).WithSummary("Compare two releases within one dataset")
          .WithDescription("Match from and to release IDs to their attributions in sources. " + notice);

        api.MapGet("/{d}/releases/{r}/files/{file}", (HttpContext http, IReferenceQueries data,
            string d, string r, string file) =>
        {
            AllowOnly(http);
            var download = data.GetFile(d, r, file);
            http.Response.Headers.CacheControl = "private, no-cache";
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return Results.File(download.Path, download.ContentType, file,
                entityTag: new EntityTagHeaderValue($"\"{download.Sha256}\""), enableRangeProcessing: true);
        }).WithSummary("Download a published, checksummed release file")
          .Produces<byte[]>(200, "application/octet-stream", "text/csv", "application/json", "application/x-ndjson", "text/plain")
          .Produces(206).Produces(304).Produces(416)
          .ProducesProblem(400).ProducesProblem(404).ProducesProblem(503);
    }

    private static RouteHandlerBuilder JsonGet(RouteGroupBuilder api, string route, Delegate handler) =>
        api.MapGet(route, handler).Produces<Dictionary<string, object?>>()
            .Produces(304).ProducesProblem(400).ProducesProblem(404).ProducesProblem(422).ProducesProblem(503);

    private static void AllowOnly(HttpContext http, params string[] allowed)
    {
        if (http.Request.Query.Keys.Except(allowed, StringComparer.OrdinalIgnoreCase).Any())
            throw new QueryException("Unsupported query parameter.");
    }

    private static IResult Json(HttpContext http, object value)
    {
        var bytes = JsonSerializer.SerializeToUtf8Bytes(value, JsonSerializerOptions.Web);
        var tag = new EntityTagHeaderValue($"\"{Convert.ToHexStringLower(SHA256.HashData(bytes))}\"");
        http.Response.GetTypedHeaders().ETag = tag;
        http.Response.Headers.CacheControl = "private, no-cache";
        return http.Request.GetTypedHeaders().IfNoneMatch?.Any(t =>
            t.Equals(EntityTagHeaderValue.Any) || t.Compare(tag, useStrongComparison: false)) == true
            ? Results.StatusCode(StatusCodes.Status304NotModified)
            : Results.Bytes(bytes, "application/json; charset=utf-8");
    }
}

using System.Net;
using System.Net.Http.Headers;
using System.Reflection;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

internal static class RegisterHttp
{
    internal const string ApiHost = "api.prod.legislation.gov.au";
    internal const string WebHost = "www.legislation.gov.au";

    // Identify the software build, including nightly versions, without disclosing source revision metadata.
    internal static readonly ProductInfoHeaderValue UserAgent = new("Building8.ReferenceData",
        typeof(RegisterHttp).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()
            ?.InformationalVersion.Split('+')[0] ?? typeof(RegisterHttp).Assembly.GetName().Version!.ToString(3));

    internal sealed record Response(byte[] Bytes, DateTimeOffset DownloadedAt, string? ETag, DateTimeOffset? LastModified);
    internal sealed record CacheEntry(string Url, string Digest, DateTimeOffset DownloadedAt, string? ETag, DateTimeOffset? LastModified);

    static readonly HttpClient Client = new(new SocketsHttpHandler
    {
        AllowAutoRedirect = false,
        AutomaticDecompression = DecompressionMethods.All,
        ConnectTimeout = TimeSpan.FromSeconds(15),
        UseCookies = false
    });
    static readonly SemaphoreSlim Throttle = new(1);
    static DateTimeOffset nextFetch;

    public static async Task<Download> DownloadAsync(SourceEdition source, string cacheDirectory, CancellationToken token)
    {
        const int limit = OpenDepreciationDataset.MaxHtmlBytes;
        Directory.CreateDirectory(cacheDirectory);
        var path = Path.Combine(cacheDirectory, source.SourceId + ".json");
        CacheEntry? entry = null;
        byte[]? bytes = null;
        if (File.Exists(path))
        {
            entry = JsonSerializer.Deserialize<CacheEntry>(await File.ReadAllBytesAsync(path, token), Wire.Json);
            if (entry == null || entry.Url != source.Url || entry.Digest.Length != 64 || !entry.Digest.All(char.IsAsciiHexDigit))
                throw new InvalidDataException("Invalid Register cache metadata.");
            var file = new FileInfo(Path.Combine(cacheDirectory, entry.Digest));
            if (!file.Exists) entry = null;
            else
            {
                if (file.Length > limit) throw new InvalidDataException("Oversized cache entry.");
                bytes = await File.ReadAllBytesAsync(file.FullName, token);
                if (Wire.Digest(bytes) != entry.Digest) throw new InvalidDataException("Register cache corruption.");
            }
        }
        var response = await ReadAsync(new(source.Url), entry, limit, token);
        if (response == null) return new(source, bytes!, entry!.DownloadedAt);
        var digest = Wire.Digest(response.Bytes);
        var cached = new CacheEntry(source.Url, digest, response.DownloadedAt, response.ETag, response.LastModified);
        await WriteAsync(Path.Combine(cacheDirectory, digest), response.Bytes, token);
        await WriteAsync(path, JsonSerializer.SerializeToUtf8Bytes(cached, Wire.Json), token);
        return new(source, response.Bytes, response.DownloadedAt);
    }

    static async Task WriteAsync(string target, byte[] bytes, CancellationToken token)
    {
        string temporary = target + "." + Guid.NewGuid().ToString("N");
        try
        {
            await File.WriteAllBytesAsync(temporary, bytes, token);
            File.Move(temporary, target, true);
        }
        finally { File.Delete(temporary); }
    }

    public static async Task<Response?> ReadAsync(Uri uri, CacheEntry? cache, int limit, CancellationToken token)
    {
        var ruling = uri.Host == "www.ato.gov.au" && uri.AbsolutePath == "/law/view/document" &&
            uri.Query.StartsWith("?docid=TXR/TR200018/NAT/ATO/00001&PiT=", StringComparison.Ordinal);
        if (uri.Scheme != "https" || !uri.IsDefaultPort || uri.UserInfo.Length != 0 ||
            !ruling && uri.Host is not (WebHost or ApiHost))
            throw new InvalidDataException("Only reviewed Register and ATO source addresses are supported.");
        for (int attempt = 0; ; attempt++)
        {
            if (uri.Host == WebHost || ruling) await RespectDelayAsync(token);
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            timeout.CancelAfter(TimeSpan.FromSeconds(45));
            using var request = new HttpRequestMessage(HttpMethod.Get, uri);
            request.Headers.UserAgent.Add(UserAgent);
            if (cache?.ETag is { } tag) request.Headers.IfNoneMatch.Add(EntityTagHeaderValue.Parse(tag));
            request.Headers.IfModifiedSince = cache?.LastModified;
            using var response = await Client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            if (cache != null && response.StatusCode == HttpStatusCode.NotModified) return null;
            if (attempt == 0 && (int)response.StatusCode is 429 or 502 or 503 or 504 &&
                RetryDelay(response.Headers.RetryAfter, DateTimeOffset.UtcNow) is { } delay)
            {
                await Task.Delay(delay, token);
                continue;
            }
            response.EnsureSuccessStatusCode();
            if (response.Content.Headers.ContentLength > limit) throw new InvalidDataException("Register response too large.");
            await using var input = await response.Content.ReadAsStreamAsync(timeout.Token);
            using var output = new MemoryStream();
            var buffer = new byte[65536];
            int count;
            while ((count = await input.ReadAsync(buffer, timeout.Token)) > 0)
            {
                if (output.Length + count > limit) throw new InvalidDataException("Register response too large.");
                output.Write(buffer, 0, count);
            }
            return new(output.ToArray(), DateTimeOffset.UtcNow, response.Headers.ETag?.ToString(), response.Content.Headers.LastModified);
        }
    }

    // Retry-After can be a duration or a date. Fail rather than retry earlier than the publisher requested.
    internal static TimeSpan? RetryDelay(RetryConditionHeaderValue? retryAfter, DateTimeOffset now)
    {
        var delay = retryAfter?.Delta ?? (retryAfter?.Date - now) ?? TimeSpan.FromSeconds(10);
        if (delay > TimeSpan.FromSeconds(30)) return null;
        return delay < TimeSpan.Zero ? TimeSpan.Zero : delay;
    }

    static async Task RespectDelayAsync(CancellationToken token)
    {
        await Throttle.WaitAsync(token);
        try
        {
            var delay = nextFetch - DateTimeOffset.UtcNow;
            if (delay > TimeSpan.Zero) await Task.Delay(delay, token);
            nextFetch = DateTimeOffset.UtcNow.AddSeconds(10);
        }
        finally { Throttle.Release(); }
    }
}

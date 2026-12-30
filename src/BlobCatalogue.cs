using Azure;
using Azure.Identity;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;

namespace Building8.ReferenceData;

/// <summary>Transfers immutable release files between the operator and managed-identity replicas.</summary>
/// <remarks>The local SQLite file is rebuilt from the verified bundle. It never enters Blob storage.</remarks>
internal sealed class BlobCatalogue
{
    private readonly BlobContainerClient container;
    /// <summary>Connects to a public Azure container endpoint using the configured managed identity.</summary>
    /// <param name="uri">HTTPS container URI without an embedded credential, query or fragment.</param>
    /// <param name="clientId">Managed identity client GUID, or null for the system-assigned identity.</param>
    /// <exception cref="ArgumentException">The endpoint or managed identity is invalid.</exception>
    public BlobCatalogue(string uri, string? clientId)
    {
        if (!Uri.TryCreate(uri, UriKind.Absolute, out var endpoint) ||
            endpoint.Scheme != "https" || !endpoint.Host.EndsWith(".blob.core.windows.net", StringComparison.OrdinalIgnoreCase)
            || !endpoint.IsDefaultPort || endpoint.UserInfo.Length != 0 || endpoint.Fragment.Length != 0
            || endpoint.Query.Length != 0 || endpoint.Segments.Length != 2)
            throw new ArgumentException("Expected an Azure blob container HTTPS URI without credentials.");
        if (clientId is not null && (!Guid.TryParseExact(clientId, "D", out var id) || id == Guid.Empty))
            throw new ArgumentException("BlobIdentityClientId must be a non-empty client GUID. Omit it for system identity.");
        var identity = clientId is null ? ManagedIdentityId.SystemAssigned : ManagedIdentityId.FromUserAssignedClientId(clientId);
        container = new BlobContainerClient(endpoint, new ManagedIdentityCredential(identity));
    }

    /// <summary>Installs a changed remote selection into the replica's local cache.</summary>
    /// <param name="local">Replica-owned store. A failed refresh preserves its last good revision.</param>
    /// <param name="active">Last successfully installed remote revision, or null at startup.</param>
    /// <param name="token">Cancels downloads and index construction.</param>
    /// <returns>The remote revision to supply at the next poll.</returns>
    public async Task<string> Refresh(Catalogue local, string? active, CancellationToken token)
    {
        var blobPointer = container.GetBlobClient("current.json");
        var pointer = await blobPointer.DownloadContentAsync(new BlobDownloadOptions
        {
            Range = new HttpRange(0, 67)
        }, token);
        if (pointer.Value.Content.ToMemory().Length != 66 ||
            pointer.Value.Content.ToObjectFromJson<string>() is not { Length: 64 } revision || !revision.All(char.IsAsciiHexDigit))
            throw new InvalidDataException("Invalid remote catalogue pointer.");
        if (active == revision) return active;
        await local.InstallAsync(revision, async (name, path, ct) =>
        {
            var blob = container.GetBlobClient(name);
            var details = await blob.GetPropertiesAsync(cancellationToken: ct);
            if (details.Value.ContentLength > 512L * 1024 * 1024) throw new InvalidDataException("Oversize bundle member.");
            await blob.DownloadToAsync(path, new BlobDownloadToOptions
            {
                Conditions = new BlobRequestConditions { IfMatch = details.Value.ETag }
            }, ct);
        }, token);
        return revision;
    }

#if OPERATOR
    /// <summary>Uploads approved files before switching the remote pointer with an optimistic concurrency check.</summary>
    /// <param name="local">Store containing the verified release selection to transfer.</param>
    /// <param name="expected">Quoted pointer ETag, or <c>new</c> for an empty container.</param>
    /// <param name="token">Cancels the transfer.</param>
    /// <returns>The ETag of the newly written pointer.</returns>
    /// <exception cref="InvalidDataException">An existing immutable blob has different content.</exception>
    /// <exception cref="RequestFailedException">Azure rejected a transfer or the pointer precondition failed.</exception>
    public async Task<string> Upload(Catalogue local, string expected, CancellationToken token)
    {
        if (expected != "new" && !System.Text.RegularExpressions.Regex.IsMatch(expected, "\\A\"0x[0-9A-Fa-f]+\"\\z"))
            throw new ArgumentException("Supply the quoted pointer ETag or new for an empty container.");
        var revision = local.Read();
        async Task Put(string path, string key)
        {
            var blob = container.GetBlobClient(key);
            try { await blob.UploadAsync(path, overwrite: false, cancellationToken: token); }
            catch (RequestFailedException ex) when (ex.ErrorCode == "BlobAlreadyExists")
            {
                var existing = await blob.DownloadStreamingAsync(cancellationToken: token);
                await using var remote = existing.Value.Content;
                await using var input = File.OpenRead(path);
                var inputHash = await System.Security.Cryptography.SHA256.HashDataAsync(input, token);
                var remoteHash = await System.Security.Cryptography.SHA256.HashDataAsync(remote, token);
                if (!inputHash.SequenceEqual(remoteHash))
                    throw new InvalidDataException("Immutable blob content differs.");
            }
        }
        foreach (var entry in revision.Catalogue.Releases)
        {
            local.Load(entry);
            var manifest = local.Validate(entry.ReleaseId);
            foreach (var name in manifest.Files.Keys.Append("manifest.json"))
            {
                var key = $"releases/{entry.ReleaseId}/{name}";
                await Put(Path.Combine(local.Root, key), key);
            }
        }
        await Put(Path.Combine(Path.GetDirectoryName(revision.Database)!, "catalogue.json"),
            $"catalogues/{revision.Id}/catalogue.json");
        var response = await container.GetBlobClient("current.json").UploadAsync(
            BinaryData.FromObjectAsJson(revision.Id),
            new BlobUploadOptions { Conditions = expected == "new"
                ? new() { IfNoneMatch = ETag.All } : new() { IfMatch = new ETag(expected) } }, token);
        return response.Value.ETag.ToString();
    }
#endif
}

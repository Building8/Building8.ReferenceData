using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

public sealed partial class Catalogue
{
    /// <summary>Downloads a named catalogue bundle, verifies approved files and builds a local index before switching readers.</summary>
    /// <param name="revision">Trusted digest of the remote catalogue selection.</param>
    /// <param name="fetch">Copies one relative object key to the given local file path, honoring the supplied cancellation token.</param>
    /// <param name="token">Signals that the transfer or index build should stop.</param>
    /// <returns>The ID of the installed local revision. Any failed refresh leaves the previous pointer in place.</returns>
    /// <exception cref="InvalidDataException">The selection, manifest, or release content failed verification.</exception>
    public async Task<string> InstallAsync(string revision,
        Func<string,string,CancellationToken,Task> fetch, CancellationToken token)
    {
        using var writer = Lock();
        Files.Key(revision);
        var dir = Directory.CreateDirectory(Path.Combine(Root, "staging", Guid.NewGuid().ToString("N"))).FullName;
        var path = Path.Combine(dir, "catalogue.json");
        await fetch($"catalogues/{revision}/catalogue.json", path, token);
        if (Files.Hash(path) != revision) throw new InvalidDataException("Invalid catalogue bundle.");
        var selection = Files.Read<Selection>(path);
        VerifySelection(selection);
        if (selection.Releases.Length > 1000) throw new InvalidDataException("Invalid bundle size.");
        foreach (var entry in selection.Releases)
        {
            var id = Files.Key(entry.ReleaseId);
            if (Directory.Exists(Release(id))) continue;
            var target = Directory.CreateDirectory(Path.Combine(dir, id)).FullName;
            var manifestPath = Path.Combine(target, "manifest.json");
            await fetch($"releases/{id}/manifest.json", manifestPath, token);
            if (Files.Hash(manifestPath) != entry.ManifestSha256) throw new InvalidDataException("Invalid remote manifest.");
            var manifest = Files.Read<Manifest>(manifestPath);
            foreach (var name in manifest.Files.Keys)
                await fetch($"releases/{id}/{Files.SafeName(name)}", Path.Combine(target,name), token);
            Verify(target, id);
            Directory.CreateDirectory(Path.Combine(Root, "releases"));
            Files.Rename(() => Directory.Move(target, Release(id)));
        }
        return Replace(selection.Releases, token, selection.CreatedAt);
    }
}

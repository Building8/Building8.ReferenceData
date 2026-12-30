namespace Building8.ReferenceData;

/// <summary>Tracks whether the replica was able to refresh its local catalogue on the last attempt.</summary>
public sealed class RefreshState
{
    private volatile bool stale;

    /// <summary>
    /// Gets whether the latest remote refresh failed. An earlier verified catalogue may still be readable.
    /// This flag is independent of the verification dates of individual publications.
    /// </summary>
    public bool Stale { get => stale; internal set => stale = value; }
}

internal static class RefreshRegistration
{
    internal static void AddCatalogueRefresh(this IServiceCollection services, IConfiguration config, string root)
    {
        services.AddSingleton<RefreshState>();
        if (config["BlobContainer"] is { Length: > 0 } uri)
        {
            if (!config.GetValue<bool>("Hosted")) throw new InvalidOperationException("Configure hosted access first.");
            var blob = new BlobCatalogue(uri);
            services.AddHostedService(sp => new CatalogueRefresh(blob, root, sp.GetRequiredService<RefreshState>(),
                sp.GetRequiredService<ILogger<CatalogueRefresh>>()));
        }
    }
}

internal sealed class CatalogueRefresh(BlobCatalogue blob, string root, RefreshState state,
    ILogger<CatalogueRefresh> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        string? current = null;
        var local = Composition.Open(root, false);
        using var timer = new PeriodicTimer(TimeSpan.FromMinutes(5));
        do
        {
            try
            {
                current = await blob.Refresh(local, current, stoppingToken);
                state.Stale = false;
            }
            catch (Exception ex) when (!stoppingToken.IsCancellationRequested)
            {
                state.Stale = true;
                logger.LogWarning("Catalogue refresh failed ({Reason}). Keeping last verified revision.", ex.GetType().Name);
            }
        } while (await timer.WaitForNextTickAsync(stoppingToken));
    }
}

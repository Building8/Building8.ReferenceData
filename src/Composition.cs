using System.Globalization;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.OpenDepreciation;
using Building8.ReferenceData.Storage.Sqlite;
using SampleBranches;

namespace Building8.ReferenceData;

/// <summary>Registers the same datasets and SQLite provider for the operator CLI and the read-only host.</summary>
public static class Composition
{
    internal const string SampleRoot = "artifacts/demo";
    internal const string ProductionRoot = "artifacts/local";

    // Keep the operator and both transports on the same policy without loading web configuration in the CLI.
    internal static string ResolveRoot(string? explicitRoot, bool sample, Func<string, string?> read)
    {
        var key = sample ? "REFERENCE_DEMO_ROOT" : "REFERENCE_ROOT";
        var root = explicitRoot ?? read(key) ?? (sample ? SampleRoot : ProductionRoot);
        if (string.IsNullOrWhiteSpace(root)) throw new ArgumentException($"Specify a non-empty --root or {key}.");
        return Path.GetFullPath(root);
    }

    internal static QueryPolicy ReadPolicy(Func<string, string?> read)
    {
        var defaults = new QueryPolicy();
        return new QueryPolicy(
            Integer("REFERENCE_MAX_AGE_DAYS", defaults.MaximumVerificationAgeDays),
            Integer("REFERENCE_COMPARISON_WAIT_SECONDS", (int)defaults.ComparisonWait.TotalSeconds));

        int Integer(string key, int fallback) => read(key) is not { } value ? fallback :
            int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
                ? parsed : throw new ArgumentException($"Expected an unsigned integer for {key}.");
    }

    /// <summary>Creates a local catalogue without reading or modifying the store.</summary>
    /// <param name="root">Directory containing the active pointer and immutable releases.</param>
    /// <param name="sample">Use only the synthetic datasets when true. Production and demo roots must be separate.</param>
    /// <returns>A catalogue for explicit operator actions or a replica's private index.</returns>
    public static Catalogue Open(string root, bool sample)
    {
        var adapters = new List<IReferenceDataset>().AddOpenDepreciation(sample);
        if (sample) adapters.Add(new BranchDataset());
        return new(root, new SqliteIndex(), adapters);
    }

    /// <summary>Exposes only the query operations used by both public transports.</summary>
    /// <param name="root">Local catalogue directory, resolved relative to the process working directory.</param>
    /// <param name="sample">Selects the synthetic registry when true.</param>
    /// <returns>A reader that observes the active revision at request time.</returns>
    public static IReferenceQueries Reader(string root, bool sample) => new Queries(Open(root, sample));
}

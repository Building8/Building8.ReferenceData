using System.Text.Json;
using System.Text.RegularExpressions;
using Building8.ReferenceData.Abstractions;
using Json.Schema;

namespace Building8.ReferenceData.Engine;

/// <summary>Validates portable record envelopes and versioned payloads with JSON Schema format checks enabled.</summary>
/// <param name="adapter">Adapter defining the dataset ID and supported payload schemas.</param>
public sealed class Validation(IReferenceDataset adapter)
{
    /// <summary>Gets the shared JSON Schema text for an entire record envelope.</summary>
    public static string EnvelopeSchema { get; } = Load();
    private static string Load()
    {
        using var reader = new StreamReader(typeof(Validation).Assembly.GetManifestResourceStream("record.schema.json")!);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    private readonly JsonSchema envelope = JsonSchema.FromText(EnvelopeSchema);
    private readonly Dictionary<(string, int), JsonSchema> schemas = adapter.Definition.Types.ToDictionary(
        t => (t.RecordType, t.SchemaVersion), t => JsonSchema.FromText(t.Schema));
    private readonly EvaluationOptions options = new() { RequireFormatValidation = true };

    /// <summary>Checks a single envelope, its payload schema and its URL-safe identity.</summary>
    /// <param name="item">Complete JSON record including its dataset, type and schema version.</param>
    /// <returns>Blocking diagnostics, empty for a valid record. Enumerate the sequence to run validation.</returns>
    public IEnumerable<Diagnostic> Check(JsonElement item)
    {
        if (!envelope.Evaluate(item, options).IsValid)
        {
            yield return new("envelope", "Invalid record envelope.");
            yield break;
        }
        var type = item.GetProperty("recordType").GetString()!;
        var versionValue = item.GetProperty("schemaVersion");
        if (!versionValue.TryGetInt32(out var version))
        {
            yield return new("schema", $"Unsupported schema version for {type}.");
            yield break;
        }
        var id = item.GetProperty("id").GetString()!;
        if (!schemas.TryGetValue((type, version), out var schema))
            yield return new("schema", $"Unsupported schema {type} v{version} at {id}.");
        else if (!schema.Evaluate(item.GetProperty("data"), options).IsValid)
            yield return new("payload", $"Invalid {type} v{version} payload at {id}.");
        if (item.GetProperty("dataset").GetString() != adapter.Definition.Id ||
            !Regex.IsMatch(id, @"\A[A-Za-z0-9_-][A-Za-z0-9._~-]{0,199}\z"))
            yield return new("identity", $"Wrong dataset or invalid ID '{id}'.");
    }

    /// <summary>Checks all records against one source, including coverage, ID uniqueness and evidence ownership.</summary>
    /// <param name="source">Edition that must account for each record's evidence.</param>
    /// <param name="records">Complete extraction to validate.</param>
    /// <returns>Blocking diagnostics for the source and its records, including a finding for an empty extraction.</returns>
    public IEnumerable<Diagnostic> Check(SourceEdition source, IEnumerable<DataRecord> records)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        if (source.ToExclusive <= source.From || string.IsNullOrWhiteSpace(source.SourceId) || string.IsNullOrWhiteSpace(source.Url))
            yield return new("source", "Missing source or invalid coverage.");
        foreach (var record in records)
        {
            if (!seen.Add(record.Id)) yield return new("duplicate", $"Duplicate ID {record.Id}.");
            foreach (var diagnostic in Check(Wire.Element(record))) yield return diagnostic;
            if (record.Evidence.Any(e => e.SourceId != source.SourceId))
                yield return new("evidence", $"Source mismatch for {record.Id}.");
        }
        if (seen.Count == 0) yield return new("empty", "Empty extraction.");
    }
}

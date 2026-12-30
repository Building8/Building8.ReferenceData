using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

/// <summary>Summarizes membership and value changes for one record type.</summary>
/// <param name="Added">IDs present only in the target.</param>
/// <param name="Absent">IDs present only in the base.</param>
/// <param name="Modified">IDs present in both with a difference under the selected comparison policy.</param>
/// <param name="Unchanged">IDs present in both with equivalent values under that policy.</param>
public sealed record Counts(int Added, int Absent, int Modified, int Unchanged);

/// <summary>Describes how one stable key compares across a pair of releases.</summary>
/// <param name="Id">Dataset-scoped record key.</param>
/// <param name="RecordType">Payload type of the base record or, for additions, the target record.</param>
/// <param name="Kind">One of <c>added</c>, <c>absent</c>, <c>modified</c> or <c>unchanged</c>.</param>
/// <param name="Before">Base record, or null for an addition.</param>
/// <param name="After">Target record, or null for an absence.</param>
/// <param name="Fields">Paths contributing to the reported difference.</param>
/// <param name="Annotations">Changed annotation paths reported separately even when values are equivalent.</param>
/// <param name="Moved">Whether any physical evidence locator changed.</param>
/// <param name="EvidenceChanged">Whether any raw evidence content changed.</param>
/// <param name="ReviewCandidates">Possible related target IDs for manual review. Suggestions do not establish identity.</param>
public sealed record Change(string Id, string RecordType, string Kind, DataRecord? Before, DataRecord? After,
    string[] Fields, string[] Annotations, bool Moved, bool EvidenceChanged, string[] ReviewCandidates);

/// <summary>Opens or closes an observed value at the target edition boundary.</summary>
/// <param name="Action">Either <c>open</c> or <c>close</c>.</param>
/// <param name="Id">Stable key of the affected record.</param>
/// <param name="Boundary">First day covered by the target edition.</param>
/// <param name="Record">Old value for a close, new value for an open.</param>
public sealed record ActionRow(string Action, string Id, DateOnly Boundary, DataRecord Record);

/// <summary>Carries an ordered change file for replay against a known base release.</summary>
/// <param name="Dataset">Registered dataset ID.</param>
/// <param name="From">Required base release digest.</param>
/// <param name="To">Target release digest.</param>
/// <param name="Boundary">Inclusive start of the target edition.</param>
/// <param name="Actions">Membership and value changes, with closes preceding replacement opens.</param>
/// <param name="Metadata">Evidence and annotation changes for equivalent values.</param>
/// <param name="TargetSource">Publisher metadata to use for the reconstructed snapshot.</param>
public sealed record Delta(string Dataset, string From, string To, DateOnly Boundary,
    ActionRow[] Actions, Change[] Metadata, SourceEdition TargetSource);

/// <summary>Contains the complete comparison of two approved releases.</summary>
/// <param name="Dataset">Registered dataset ID.</param>
/// <param name="From">Base release digest.</param>
/// <param name="To">Target release digest.</param>
/// <param name="Boundary">Start of the target edition.</param>
/// <param name="Counts">Complete totals grouped by record type.</param>
/// <param name="Changes">All matched and unmatched keys, including unchanged entries.</param>
/// <param name="Correction">True for distinct extractions of the same source edition.</param>
/// <param name="TargetSource">Publisher metadata of the target release.</param>
public sealed record Comparison(string Dataset, string From, string To, DateOnly Boundary,
    Dictionary<string,Counts> Counts, Change[] Changes, bool Correction, SourceEdition TargetSource)
{
    /// <summary>Converts the comparison into ordered close and open operations with separate metadata edits.</summary>
    /// <returns>A change file pinned to this comparison's base and target digests.</returns>
    public Delta Increment() => new(Dataset, From, To, Boundary,
        [.. Changes.Where(c => c.Kind != "unchanged").SelectMany(Actions)],
        [.. Changes.Where(c => c.Kind == "unchanged" && (c.Annotations.Length != 0 || c.Moved || c.EvidenceChanged))],
        TargetSource);

    private IEnumerable<ActionRow> Actions(Change c)
    {
        if (c.Before != null) yield return new("close", c.Id, Boundary, c.Before);
        if (c.After != null) yield return new("open", c.Id, Boundary, c.After);
    }
}

/// <summary>Compares immutable snapshots by stable key and replays their incremental changes.</summary>
public static class Changes
{
    /// <summary>Applies an incremental change file to its base, returning the snapshot unchanged if already at the target.</summary>
    /// <param name="snapshot">Verified base snapshot, or the result of an earlier replay.</param>
    /// <param name="delta">Trusted change file generated by <see cref="Comparison.Increment"/>.</param>
    /// <returns>A snapshot with the target records and source metadata.</returns>
    /// <exception cref="InvalidDataException">The dataset or base differs, or an operation conflicts with the snapshot.</exception>
    public static Snapshot Replay(Snapshot snapshot, Delta delta)
    {
        if (snapshot.Adapter.Definition.Id != delta.Dataset)
            throw new InvalidDataException("Dataset mismatch.");
        if (snapshot.ReleaseId == delta.To) return snapshot;
        if (snapshot.ReleaseId != delta.From) throw new InvalidDataException("Incorrect base release.");
        var map = snapshot.Records.ToDictionary(x => x.Id);
        foreach (var row in delta.Actions)
        {
            if (row.Id != row.Record.Id || row.Record.Dataset != delta.Dataset || row.Boundary != delta.Boundary ||
                !(row.Action switch
                {
                    "close" => map.TryGetValue(row.Id, out var old) && SameValue(snapshot.Adapter, old, row.Record) && map.Remove(row.Id),
                    "open" => map.TryAdd(row.Id, row.Record),
                    _ => false
                })) throw new InvalidDataException("Inconsistent change file.");
        }
        foreach (var change in delta.Metadata)
        {
            if (change.After == null || change.After.Id != change.Id || change.After.Dataset != delta.Dataset ||
                !map.TryGetValue(change.Id, out var record) ||
                !SameValue(snapshot.Adapter, record, change.After)) throw new InvalidDataException("Invalid metadata.");
            map[change.Id] = change.After;
        }
        var records = map.Values.Select(r => r with
        {
            Evidence = r.Evidence.Select(e => e with { SourceId = delta.TargetSource.SourceId }).ToArray()
        });
        return snapshot with { ReleaseId = delta.To, Source = delta.TargetSource, Records = records.OrderBy(x => x.RecordType, StringComparer.Ordinal)
            .ThenBy(x => x.Id, StringComparer.Ordinal).ToArray() };
    }

    /// <summary>Pairs records by stable ID and classifies each difference using the adapter's annotation policy.</summary>
    /// <param name="before">Base release to compare from.</param>
    /// <param name="after">Target release of the same dataset.</param>
    /// <param name="full">Count changes in annotations, source IDs, locators and raw evidence as modifications.</param>
    /// <param name="token">Signals cancellation between record comparisons.</param>
    /// <returns>Counts and before-and-after records, with unverified candidates kept separate from matches.</returns>
    /// <exception cref="QueryException">The snapshots belong to different datasets.</exception>
    public static Comparison Compare(Snapshot before, Snapshot after, bool full = false, CancellationToken token = default)
    {
        if (before.Adapter.Definition.Id != after.Adapter.Definition.Id)
            throw new QueryException("Cannot compare releases across datasets.");
        var left = before.Records.ToDictionary(r => r.Id);
        var right = after.Records.ToDictionary(r => r.Id);
        // Precompute each added label and payload once, even for comparisons
        // across distant editions that share only a small subset of their keys.
        var added = right.Values.Where(r => !left.ContainsKey(r.Id))
            .Select(r => new Suggestion(r.Id, r.RecordType, r.Label, r.Label.Split(' '), r.Data.GetRawText()))
            .ToLookup(r => r.RecordType);
        var changes = new List<Change>();
        foreach (var id in left.Keys.Union(right.Keys).Order(StringComparer.Ordinal))
        {
            token.ThrowIfCancellationRequested();
            var a = left.GetValueOrDefault(id);
            var b = right.GetValueOrDefault(id);
            var type = (a ?? b)!.RecordType;
            if (a == null || b == null)
            {
                // Suggestions are never an identity join. Retain every unmatched row.
                string[] candidates = b == null ? Candidates(a!, added[type], token) : [];
                changes.Add(new(id, type, a == null ? "added" : "absent", a, b, [], [], false, false, candidates));
                continue;
            }
            var (fields, annotations) = Differences(before.Adapter, a, b);
            var moved = !a.Evidence.Select(e => e.Locator.GetRawText()).SequenceEqual(b.Evidence.Select(e => e.Locator.GetRawText()));
            var evidence = !a.Evidence.Select(e => e.Raw.GetRawText()).SequenceEqual(b.Evidence.Select(e => e.Raw.GetRawText()));
            if (full)
            {
                fields.AddRange(annotations);
                if (moved) fields.Add("evidence.locator");
                if (evidence) fields.Add("evidence.raw");
                if (a.Evidence[0].SourceId != b.Evidence[0].SourceId) fields.Add("evidence.sourceId");
            }
            changes.Add(new(id, type, fields.Count == 0 ? "unchanged" : "modified", a, b,
                [.. fields], [.. annotations], moved, evidence, []));
        }
        var counts = changes.GroupBy(c => c.RecordType).ToDictionary(g => g.Key, g => new Counts(
            g.Count(c => c.Kind == "added"), g.Count(c => c.Kind == "absent"),
            g.Count(c => c.Kind == "modified"), g.Count(c => c.Kind == "unchanged")));
        return new(before.Adapter.Definition.Id, before.ReleaseId, after.ReleaseId, after.Source.From, counts,
            [.. changes.OrderBy(c => c.Kind == "unchanged")],
            before.ReleaseId != after.ReleaseId && before.Source.SourceId == after.Source.SourceId, after.Source);
    }

    private sealed record Suggestion(string Id, string RecordType, string Label, string[] Words, string Payload);

    private static string[] Candidates(DataRecord row, IEnumerable<Suggestion> added, CancellationToken token)
    {
        var words = row.Label.Split([' ', '-', ',', '(', ')'], StringSplitOptions.RemoveEmptyEntries)
            .Where(w => w.Length > 3).ToHashSet(StringComparer.OrdinalIgnoreCase);
        List<string> candidates = [];
        foreach (var item in added)
        {
            token.ThrowIfCancellationRequested();
            if (item.Label.Equals(row.Label, StringComparison.OrdinalIgnoreCase) || words.Overlaps(item.Words)
                || item.Payload.Contains(row.Label, StringComparison.OrdinalIgnoreCase))
                candidates.Add(item.Id);
            if (candidates.Count == 10) break;
        }
        return [.. candidates];
    }

    internal static bool SameValue(IReferenceDataset adapter, DataRecord a, DataRecord b) =>
        a.RecordType == b.RecordType && a.SchemaVersion == b.SchemaVersion && a.Label == b.Label &&
        (JsonElement.DeepEquals(a.Data, b.Data) || Differences(adapter, a, b).Fields.Count == 0);

    private static (List<string> Fields, List<string> Annotations) Differences(IReferenceDataset adapter, DataRecord a, DataRecord b)
    {
        var fields = new List<string>();
        var annotations = new List<string>();
        var ignored = adapter.Definition.Types.First(t => t.RecordType == a.RecordType).AnnotationFields;
        if (a.RecordType != b.RecordType) fields.Add("recordType");
        if (a.SchemaVersion != b.SchemaVersion) fields.Add("schemaVersion");
        if (a.Label != b.Label) fields.Add("label");
        foreach (var name in Names(a.Data, b.Data))
            Walk(a.Data, b.Data, name, "data.", ignored.Contains(name) ? annotations : fields);
        return (fields, annotations);
    }

    private static IEnumerable<string> Names(JsonElement a, JsonElement b) =>
        a.EnumerateObject().Select(p => p.Name).Union(b.EnumerateObject().Select(p => p.Name)).Order(StringComparer.Ordinal);

    private static void Walk(JsonElement left, JsonElement right, string key, string prefix, List<string> paths)
    {
        if (!left.TryGetProperty(key, out var a) || !right.TryGetProperty(key, out var b))
            paths.Add(prefix + key);
        else if (a.ValueKind == JsonValueKind.Object && b.ValueKind == JsonValueKind.Object)
            foreach (var child in Names(a,b)) Walk(a,b,child,prefix + key + ".",paths);
        else if (!JsonElement.DeepEquals(a,b)) paths.Add(prefix + key);
    }
}

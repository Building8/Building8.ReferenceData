using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Microsoft.Data.Sqlite;

namespace Building8.ReferenceData.Storage.Sqlite;

internal static class IndexBuilder
{
    private const string Schema = """
        CREATE TABLE releases (
            releaseId TEXT PRIMARY KEY, dataset TEXT NOT NULL, sourceId TEXT NOT NULL,
            sourceUrl TEXT NOT NULL, coverageFrom TEXT NOT NULL, coverageToExclusive TEXT,
            registeredOn TEXT, edition TEXT, selected INTEGER NOT NULL, adapterVersion TEXT NOT NULL,
            source TEXT NOT NULL
        ) STRICT, WITHOUT ROWID;
        CREATE INDEX by_dataset ON releases(dataset, selected, coverageFrom);

        CREATE TABLE records (
            releaseId TEXT REFERENCES releases, id TEXT, recordType TEXT NOT NULL, schemaVersion INTEGER NOT NULL,
            label TEXT NOT NULL, data TEXT NOT NULL, searchText TEXT NOT NULL,
            PRIMARY KEY(releaseId, id)
        ) STRICT, WITHOUT ROWID;
        CREATE INDEX by_type ON records(releaseId, recordType, id, searchText);

        CREATE TABLE evidence (
            releaseId TEXT, id TEXT, position INTEGER, sourceId TEXT NOT NULL,
            locator TEXT NOT NULL, raw TEXT NOT NULL,
            PRIMARY KEY(releaseId, id, position), FOREIGN KEY(releaseId, id) REFERENCES records
        ) STRICT, WITHOUT ROWID;

        CREATE TABLE facets (
            releaseId TEXT NOT NULL, id TEXT NOT NULL, filterName TEXT NOT NULL,
            fromValue TEXT NOT NULL, toValue TEXT, FOREIGN KEY(releaseId, id) REFERENCES records
        ) STRICT;
        CREATE INDEX by_facet ON facets(releaseId, id, filterName, fromValue, toValue);
        CREATE VIEW code_ranges AS
            SELECT releaseId, id, filterName, fromValue AS fromCode, toValue AS toCode
            FROM facets WHERE toValue IS NOT NULL;

        CREATE TABLE observations (
            dataset TEXT, id TEXT, observedFrom TEXT, observedToExclusive TEXT,
            isCurrent INTEGER NOT NULL, changeKind TEXT NOT NULL, releaseId TEXT NOT NULL, releaseIds TEXT NOT NULL,
            PRIMARY KEY(dataset, id, observedFrom), FOREIGN KEY(releaseId, id) REFERENCES records
        ) STRICT, WITHOUT ROWID;
        """;

    public static void Build(SqliteConnection db, IReadOnlyList<Snapshot> snapshots, IReadOnlyList<Observation> history,
        CancellationToken cancellationToken)
    {
        using var transaction = db.BeginTransaction();
        using var schema = db.CreateCommand();
        schema.Transaction = transaction;
        schema.CommandText = Schema;
        schema.ExecuteNonQuery();
        foreach (var adapter in snapshots.Select(s => s.Adapter).DistinctBy(a => a.Definition.Id))
        {
            foreach (var type in adapter.Definition.Types)
            {
                schema.CommandText = Projection.CreateSchema(type);
                schema.ExecuteNonQuery();
            }
        }

        using var releases = new Insert(transaction, "releases", 11);
        using var records = new Insert(transaction, "records", 7);
        using var evidence = new Insert(transaction, "evidence", 6);
        using var facets = new Insert(transaction, "facets", 5);
        foreach (var snapshot in snapshots)
        {
            var (releaseId, source, adapter, rows, selected) = snapshot;
            var definition = adapter.Definition;
            releases.Add(releaseId, definition.Id, source.SourceId, source.Url, source.From, source.ToExclusive,
                source.RegisteredOn, source.Edition, selected, definition.AdapterVersion, JsonSerializer.Serialize(source, Wire.Json));

            foreach (var group in rows.GroupBy(r => (r.RecordType, r.SchemaVersion)))
            {
                var type = definition.Types.SingleOrDefault(t =>
                    t.RecordType == group.Key.RecordType && t.SchemaVersion == group.Key.SchemaVersion)
                    ?? throw new InvalidDataException($"Unsupported record schema {group.Key}.");
                using var flat = new Insert(transaction, Projection.Table(type), type.Columns.Length + 2);
                foreach (var row in group)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (row.Dataset != definition.Id || row.Evidence.Length == 0)
                        throw new InvalidDataException("Dataset mismatch or missing evidence.");

                    records.Add(releaseId, row.Id, row.RecordType, row.SchemaVersion, row.Label,
                        row.Data.GetRawText(), SqliteIndex.Fold(adapter.SearchText(row)));
                    for (int i = 0; i < row.Evidence.Length; i++)
                    {
                        var item = row.Evidence[i];
                        evidence.Add(releaseId, row.Id, i, item.SourceId, item.Locator.GetRawText(), item.Raw.GetRawText());
                    }
                    foreach (var facet in adapter.Facets(row))
                    {
                        if (!definition.Filters.Contains(facet.Name) || !ValidRange(facet))
                            throw new InvalidDataException($"Invalid filter {facet.Name} on record {row.Id}.");
                        facets.Add(releaseId, row.Id, facet.Name, facet.From, facet.To);
                    }
                    flat.Add(Projection.Values(type, releaseId, row.Id, adapter.Project(row)));
                }
            }
        }

        using var observations = new Insert(transaction, "observations", 8);
        foreach (var item in history)
        {
            cancellationToken.ThrowIfCancellationRequested();
            observations.Add(item.Record.Dataset, item.Id, item.ObservedFrom, item.ObservedToExclusive, item.IsCurrent,
                item.ChangeKind, item.ReleaseIds[0], JsonSerializer.Serialize(item.ReleaseIds));
        }
        cancellationToken.ThrowIfCancellationRequested();
        transaction.Commit();
    }

    private static bool ValidRange(Facet facet) => facet.To is null ||
        (facet.From.Length > 0 && facet.From.Length == facet.To.Length
         && facet.From.All(char.IsAsciiDigit) && facet.To.All(char.IsAsciiDigit)
         && string.CompareOrdinal(facet.From, facet.To) <= 0);

    // Reuse a prepared statement per table across the entire transaction.
    private sealed class Insert : IDisposable
    {
        private readonly SqliteCommand command;
        public Insert(SqliteTransaction transaction, string table, int count)
        {
            command = transaction.Connection!.CreateCommand();
            command.Transaction = transaction;
            var names = Enumerable.Range(0, count).Select(i => $"$p{i}").ToArray();
            command.CommandText = $"INSERT INTO {table} VALUES ({string.Join(',', names)})";
            foreach (var name in names)
                command.Parameters.AddWithValue(name, DBNull.Value);
            command.Prepare();
        }

        public void Add(params object?[] fields)
        {
            if (fields.Length != command.Parameters.Count)
                throw new InvalidDataException("Insert field count mismatch.");
            for (int i = 0; i < fields.Length; i++)
                command.Parameters[i].Value = fields[i] ?? DBNull.Value;
            command.ExecuteNonQuery();
        }

        public void Dispose() => command.Dispose();
    }
}

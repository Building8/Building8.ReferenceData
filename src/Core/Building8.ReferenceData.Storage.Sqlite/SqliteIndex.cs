using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Microsoft.Data.Sqlite;

namespace Building8.ReferenceData.Storage.Sqlite;

/// <summary>Builds a portable catalogue and opens each query against a single read-only SQLite file.</summary>
/// <remarks>Resolve the revision and release before querying. Keep using the same file across pages.</remarks>
public sealed class SqliteIndex : ICatalogueIndex
{
    /// <summary>Creates a new index transactionally and checks integrity and foreign keys before returning.</summary>
    /// <param name="path">Unused file path inside an existing staging directory.</param>
    /// <param name="snapshots">Approved releases, including superseded builds available for pinned queries.</param>
    /// <param name="history">Ordered observations derived from the selected builds in <paramref name="snapshots"/>.</param>
    /// <param name="cancellationToken">Cancels generation between records and before commit.</param>
    /// <exception cref="IOException">The destination already exists or cannot be created.</exception>
    /// <exception cref="InvalidDataException">The projection, source context, schema or integrity check is invalid.</exception>
    /// <exception cref="SqliteException">SQLite cannot populate the index or enforce its constraints.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public void Build(string path, IReadOnlyList<Snapshot> snapshots, IReadOnlyList<Observation> history,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        // Only an unpublished, fresh staging path is valid. Never truncate a serving database.
        File.Open(path, FileMode.CreateNew, FileAccess.Write, FileShare.None).Dispose();
        try
        {
            using var db = Open(path, SqliteOpenMode.ReadWrite);
            IndexBuilder.Build(db, snapshots, history, cancellationToken);
            using var check = db.CreateCommand();
            check.CommandText = "PRAGMA integrity_check";
            if (check.ExecuteScalar() as string != "ok")
                throw new InvalidDataException("SQLite catalogue failed integrity checking.");
            check.CommandText = "PRAGMA foreign_key_check";
            if (check.ExecuteScalar() is not null)
                throw new InvalidDataException("SQLite catalogue has dangling references.");
        }
        catch
        {
            File.Delete(path);
            throw;
        }
    }

    private static SqliteConnection Open(string path, SqliteOpenMode mode = SqliteOpenMode.ReadOnly)
    {
        var db = new SqliteConnection(new SqliteConnectionStringBuilder
        {
            DataSource = Path.GetFullPath(path), Mode = mode, ForeignKeys = true, Pooling = false
        }.ToString());
        try
        {
            db.Open();
            using var setup = db.CreateCommand();
            setup.CommandText = "PRAGMA trusted_schema=OFF";
            setup.ExecuteNonQuery();
            return db;
        }
        catch
        {
            db.Dispose();
            throw;
        }
    }

    // Paginate records, not evidence rows. Position zero is the record's primary source.
    private const string SelectRecords = """
        SELECT r.releaseId, s.dataset, r.recordType, r.schemaVersion, r.id, r.label, r.data,
            (SELECT json_group_array(json_object('sourceId', e.sourceId,
                     'locator', json(e.locator), 'raw', json(e.raw)) ORDER BY e.position)
             FROM evidence e WHERE e.releaseId = r.releaseId AND e.id = r.id)
        FROM records r JOIN releases s USING (releaseId)
        """;

    private static DataRecord ReadRecord(SqliteDataReader reader) => new(
        reader.GetString(1), reader.GetString(2), reader.GetInt32(3), reader.GetString(4),
        reader.GetString(5), JsonSerializer.Deserialize<JsonElement>(reader.GetString(6)),
        JsonSerializer.Deserialize<Evidence[]>(reader.GetString(7), Wire.Json)!);

    /// <summary>Reads a single record and its ordered evidence from a pinned release.</summary>
    /// <param name="path">The selected revision's SQLite file.</param>
    /// <param name="releaseId">Immutable release identifier.</param>
    /// <param name="id">Exact, case-sensitive record identifier.</param>
    /// <returns>The record, or <see langword="null"/> when the release and ID pair is absent.</returns>
    /// <exception cref="SqliteException">The index cannot be opened or queried.</exception>
    public DataRecord? Get(string path, string releaseId, string id)
    {
        using var db = Open(path);
        using var query = db.CreateCommand();
        query.CommandText = SelectRecords + " WHERE r.releaseId = $release AND r.id = $id";
        query.Parameters.AddWithValue("$release", releaseId);
        query.Parameters.AddWithValue("$id", id);
        using var reader = query.ExecuteReader();
        return reader.Read() ? ReadRecord(reader) : null;
    }

    /// <summary>Applies literal folded text search, record type and all supplied facet filters to a release.</summary>
    /// <param name="path">The selected revision's SQLite file.</param>
    /// <param name="releaseId">Immutable release identifier already resolved by the caller.</param>
    /// <param name="query">Validated filters and page size. The caller resolves the date and cursor.</param>
    /// <param name="offset">Number of matching records to skip, starting at zero.</param>
    /// <param name="cancellationToken">Cancels the operation before querying or between results.</param>
    /// <returns>At most the requested limit of records ordered by record type and ID, each with its full evidence.</returns>
    /// <exception cref="ArgumentOutOfRangeException">The offset is negative or the limit is less than one.</exception>
    /// <exception cref="SqliteException">The index cannot be opened or queried.</exception>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public DataRecord[] Search(string path, string releaseId, SearchQuery query, int offset,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentOutOfRangeException.ThrowIfNegative(offset);
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(query.Limit);
        using var db = Open(path);
        using var command = db.CreateCommand();
        var parameters = command.Parameters;
        parameters.AddWithValue("$release", releaseId);
        var sql = SelectRecords + " WHERE r.releaseId = $release";
        if (query.Type is not null)
        {
            sql += " AND r.recordType = $type";
            parameters.AddWithValue("$type", query.Type);
        }
        if (!string.IsNullOrEmpty(query.Q))
        {
            sql += " AND instr(r.searchText, $q) > 0";
            parameters.AddWithValue("$q", Fold(query.Q));
        }

        // SQLite length(TEXT) and GLOB stop at NUL. Reject embedded NULs before checking digit width.
        if (query.Filters is not null)
        {
            int n = 0;
            foreach (var (name, value) in query.Filters)
            {
                sql += $"""
                     AND EXISTS (SELECT 1 FROM facets f
                        WHERE f.releaseId = r.releaseId AND f.id = r.id AND f.filterName = $name{n}
                        AND ((f.toValue IS NULL AND f.fromValue = $value{n})
                            OR ($value{n} BETWEEN f.fromValue AND f.toValue
                                AND instr($value{n}, char(0)) = 0
                                AND length($value{n}) = length(f.fromValue)
                                AND $value{n} NOT GLOB '*[^0-9]*')))
                    """;
                parameters.AddWithValue($"$name{n}", name);
                parameters.AddWithValue($"$value{n}", value);
                n++;
            }
        }

        command.CommandText = sql + " ORDER BY r.recordType, r.id LIMIT $count OFFSET $offset";
        parameters.AddWithValue("$count", query.Limit);
        parameters.AddWithValue("$offset", offset);
        using var reader = command.ExecuteReader();
        List<DataRecord> results = [];
        while (reader.Read())
        {
            cancellationToken.ThrowIfCancellationRequested();
            results.Add(ReadRecord(reader));
        }
        return [.. results];
    }

    internal static string Fold(string text) => text.Normalize().ToUpperInvariant();

    /// <summary>Reconstructs observation intervals and their contributing evidence from the selected releases.</summary>
    /// <param name="path">The selected revision's SQLite file.</param>
    /// <param name="dataset">Dataset that scopes the record ID.</param>
    /// <param name="id">Exact record identifier.</param>
    /// <returns>Intervals in ascending start-date order. Each carries the first record and evidence from all contributing releases.</returns>
    /// <exception cref="SqliteException">The index cannot be opened or queried.</exception>
    public Observation[] History(string path, string dataset, string id)
    {
        using var db = Open(path);
        using var query = db.CreateCommand();
        query.Parameters.AddWithValue("$dataset", dataset);
        query.Parameters.AddWithValue("$id", id);
        query.CommandText = SelectRecords + " WHERE s.dataset = $dataset AND s.selected = 1 AND r.id = $id";
        Dictionary<string, DataRecord> versions = [];
        using (var rows = query.ExecuteReader())
        {
            while (rows.Read())
                versions.Add(rows.GetString(0), ReadRecord(rows));
        }

        query.CommandText = """
            SELECT observedFrom, observedToExclusive, isCurrent, changeKind, releaseIds
            FROM observations WHERE dataset = $dataset AND id = $id ORDER BY observedFrom
            """;
        using var reader = query.ExecuteReader();
        List<Observation> result = [];
        while (reader.Read())
        {
            var releases = JsonSerializer.Deserialize<string[]>(reader.GetString(4))!;
            result.Add(new(id, reader.GetFieldValue<DateOnly>(0), reader.IsDBNull(1) ? null : reader.GetFieldValue<DateOnly>(1),
                reader.GetBoolean(2), reader.GetString(3), versions[releases[0]], releases,
                releases.SelectMany(release => versions[release].Evidence).ToArray()));
        }
        return [.. result];
    }
}

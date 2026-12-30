using System.Globalization;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Storage.Sqlite;

/// <summary>Only validated identifiers and closed-set SQL types enter generated DDL.</summary>
internal static class Projection
{
    public static string Table(RecordDefinition type) => Identifier("flat_" + type.View);

    public static string CreateSchema(RecordDefinition type)
    {
        var table = Table(type);
        var view = Identifier(type.View);
        var history = Identifier(type.HistoryView);
        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase)
        {
            "dataset", "releaseId", "id", "recordType", "label", "sourceId", "sourceUrl", "locator",
            "observedFrom", "observedToExclusive", "isCurrent", "changeKind", "releaseIds"
        };
        List<string> fields = [];
        List<string> selections = [];
        foreach (var column in type.Columns)
        {
            if (!names.Add(column.Name))
                throw new InvalidDataException($"Duplicate or reserved projection column {column.Name}.");
            var name = Identifier(column.Name);
            var sqlType = column.Type switch
            {
                ColumnType.Text => "TEXT",
                ColumnType.Integer => "INTEGER",
                ColumnType.Real => "REAL",
                _ => throw new InvalidDataException("Unsupported projection column type.")
            };
            fields.Add($"{name} {sqlType},");
            selections.Add($"p.{name},");
        }
        return $"""
            CREATE TABLE {table} (
                releaseId TEXT, id TEXT, {string.Join(' ', fields)}
                PRIMARY KEY (releaseId, id), FOREIGN KEY (releaseId, id) REFERENCES records
            ) STRICT, WITHOUT ROWID;
            CREATE VIEW {view} AS
                SELECT s.dataset, p.releaseId, p.id, r.recordType, r.label, {string.Join(' ', selections)}
                       e.sourceId, s.sourceUrl, e.locator
                FROM {table} p JOIN records r USING (releaseId, id)
                JOIN releases s USING (releaseId)
                JOIN evidence e USING (releaseId, id) WHERE e.position = 0;
            CREATE VIEW {history} AS
                SELECT v.*, o.observedFrom, o.observedToExclusive, o.isCurrent, o.changeKind, o.releaseIds
                FROM {view} v JOIN observations o USING (dataset, releaseId, id);
            """;
    }

    private static string Identifier(string name)
    {
        if (name.Length is < 1 or > 68 || !char.IsAsciiLetter(name[0])
            || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_'))
            throw new InvalidDataException($"Unsafe SQL identifier {name}.");
        return $"\"{name}\"";
    }

    public static object?[] Values(RecordDefinition type, string releaseId, string id,
        IReadOnlyDictionary<string, string?> data)
    {
        var fields = new object?[type.Columns.Length + 2];
        fields[0] = releaseId;
        fields[1] = id;
        for (int i = 0; i < type.Columns.Length; i++)
        {
            var column = type.Columns[i];
            var value = data[column.Name];
            if (value is null)
                continue;
            fields[i + 2] = column.Type switch
            {
                ColumnType.Text => value,
                ColumnType.Integer when long.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out long number) => number,
                ColumnType.Real when double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out double number)
                    && double.IsFinite(number) => number,
                _ => throw new InvalidDataException($"Invalid {column.Type} for {column.Name} on record {id}.")
            };
        }
        return fields;
    }
}

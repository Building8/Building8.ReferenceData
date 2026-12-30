using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Security.Cryptography;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

internal static class Files
{
    public static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexStringLower(SHA256.HashData(stream));
    }

    public static string HashJson<T>(T data) => Wire.Digest(JsonSerializer.SerializeToUtf8Bytes(data, Wire.Json));
    public static string Key(string key) => key is { Length: 64 } && key.All(char.IsAsciiHexDigit)
        ? key : throw new QueryException("Expected a SHA-256 identifier.");

    public static T Read<T>(string path)
    {
        using var file = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        return JsonSerializer.Deserialize<T>(file, Wire.Json) ?? throw new InvalidDataException("Empty document.");
    }

    public static void Write<T>(string path, T data)
    {
        var temp = path + "." + Guid.NewGuid().ToString("N");
        using (var file = File.Open(temp, FileMode.CreateNew, FileAccess.Write))
        {
            JsonSerializer.Serialize(file, data, Wire.Json);
            file.Flush(true);
        }
        Rename(() => File.Move(temp, path, true));
    }

    /// <summary>Retries only the final same-volume rename when Windows briefly locks a file.</summary>
    /// <remarks>
    /// A scanner can open a just-closed export without FILE_SHARE_DELETE. Moving the
    /// containing directory can then report access denied (5) as an IOException.
    /// File moves may instead report sharing (32) or lock (33) violations.
    /// </remarks>
    public static void Rename(Action rename)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { rename(); return; }
            catch (Exception ex) when (OperatingSystem.IsWindows() && attempt < 6 &&
                (ex is UnauthorizedAccessException || (ex is IOException && (ex.HResult & 0xffff) is 5 or 32 or 33)))
            {
                Thread.Sleep(25 << attempt);
            }
        }
    }

    public static void Lines<T>(string path, IEnumerable<T> items)
    {
        using var file = new StreamWriter(path, false, new UTF8Encoding(false)) { NewLine = "\n" };
        foreach (var item in items) file.WriteLine(JsonSerializer.Serialize(item, Wire.Json));
    }

    public static DataRecord[] Records(string dir) => File.ReadLines(Path.Combine(dir, "records.ndjson"))
        .Select(line => JsonSerializer.Deserialize<DataRecord>(line, Wire.Json)!).ToArray();

    public static string SafeName(string name) =>
        Regex.IsMatch(name, @"\A[a-zA-Z0-9][a-zA-Z0-9_.-]{0,119}\z") ? name :
            throw new InvalidDataException("Unsafe export name.");
}

/// <summary>Projects typed records into interoperable flat files alongside release and source identifiers.</summary>
public static class FlatExport
{
    /// <summary>Writes a UTF-8 CSV with quoted fields, doubled quotes and CRLF line endings.</summary>
    /// <param name="path">Destination file to create or replace.</param>
    /// <param name="releaseId">Digest identifying the snapshot represented in the file.</param>
    /// <param name="source">Publisher metadata for the snapshot.</param>
    /// <param name="adapter">Adapter supplying flat column values.</param>
    /// <param name="type">Projection definition for the record type to export.</param>
    /// <param name="records">Snapshot or filtered rows. Other record types are skipped.</param>
    /// <param name="spreadsheet">Emit a UTF-8 byte order mark and prefix formula-like text with an apostrophe.</param>
    public static void Csv(string path, string releaseId, SourceEdition source, IReferenceDataset adapter,
        RecordDefinition type, IEnumerable<DataRecord> records, bool spreadsheet = false)
    {
        using var file = new StreamWriter(path, false, new UTF8Encoding(spreadsheet)) { NewLine = "\r\n" };
        string Cell(string? value)
        {
            var text = value ?? "";
            if (spreadsheet && (text.TrimStart().FirstOrDefault() is '=' or '+' or '-' or '@' or '＝' or '＋' or '－' or '＠'
                || text.FirstOrDefault() is '\t' or '\r' or '\n'))
                text = "'" + text;
            return "\"" + text.Replace("\"", "\"\"") + "\"";
        }
        void Row(IEnumerable<string?> fields) => file.WriteLine(string.Join(",", fields.Select(Cell)));
        Row(["releaseId", "id", "label", .. type.Columns.Select(x => x.Name), "sourceId", "sourceUrl", "locator"]);
        foreach (var record in records.Where(r => r.RecordType == type.RecordType))
        {
            var values = adapter.Project(record);
            Row([releaseId, record.Id, record.Label, .. type.Columns.Select(c => values[c.Name]),
                source.SourceId, source.Url, record.Evidence[0].Locator.GetRawText()]);
        }
    }
}

using System.Globalization;
using System.Text;
using System.Text.Json;
using Building8.ReferenceData.Abstractions;
using Microsoft.VisualBasic.FileIO;

namespace SampleBranches;

/// <summary>The version 1 payload for a synthetic directory entry. The envelope holds the branch name.</summary>
/// <param name="BranchCode">Four-digit source code, including any leading zeroes.</param>
/// <param name="WeeklyHours">Whole opening hours per week, from zero to 168 inclusive.</param>
public sealed record Branch(string BranchCode, int WeeklyHours);

/// <summary>An opt-in demonstration of a small dataset with stable publisher IDs.</summary>
public sealed class BranchDataset : IReferenceDataset
{
    /// <summary>Gets the sample schema, native identity, two exact filters and flat projection definitions.</summary>
    public DatasetDefinition Definition { get; } = new(
        "sample.branches", "Synthetic branches", "1.0.0", "UTC", true,
        [new("branch", 1, "branch", ReadSchema(), "branches", "branch_history",
            [new("branchCode"), new("weeklyHours", ColumnType.Integer)], [])],
        ["branchCode", "weeklyHours"], "Publisher's four-digit branch code", ["label", "branchCode"]);

    private static string ReadSchema()
    {
        using var stream = typeof(BranchDataset).Assembly.GetManifestResourceStream("branch.v1.schema.json")
            ?? throw new InvalidOperationException("Missing embedded branch schema.");
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd().ReplaceLineEndings("\n");
    }

    /// <summary>Reads a UTF-8 directory with the CSV header <c>branchCode,name,weeklyHours</c>.</summary>
    /// <param name="edition">Publication supplying the source ID for each evidence entry.</param>
    /// <param name="bytes">Original CSV, optionally with a UTF-8 byte order mark.</param>
    /// <param name="cancellationToken">Cancels processing before decoding or between records.</param>
    /// <returns>Parsed records, diagnostics and a ledger using the first physical line of each quoted row.</returns>
    /// <exception cref="OperationCanceledException">Cancellation was requested.</exception>
    public ParseResult Parse(SourceEdition edition, byte[] bytes, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        string text;
        try
        {
            text = new UTF8Encoding(false, true).GetString(bytes).TrimStart('\uFEFF');
        }
        catch (DecoderFallbackException)
        {
            return new([], [new("encoding", "Expected a UTF-8 CSV file.")], []);
        }

        // TextFieldParser handles quoted commas, double quotes and multi-line names.
        // It skips blank lines, so retain physical line starts for evidence.
        var lines = text.ReplaceLineEndings("\n").Split('\n');
        using var csv = new TextFieldParser(new StringReader(text)) { TrimWhiteSpace = false };
        csv.SetDelimiters(",");
        List<DataRecord> records = [];
        List<Diagnostic> errors = [];
        List<LedgerRow> ledger = [];
        while (!csv.EndOfData)
        {
            cancellationToken.ThrowIfCancellationRequested();
            int rowIndex = checked((int)csv.LineNumber);
            while (rowIndex <= lines.Length && string.IsNullOrWhiteSpace(lines[rowIndex - 1]))
                rowIndex++;
            var locator = Wire.Element(new { rowIndex });
            string[] fields;
            try
            {
                fields = csv.ReadFields()!;
            }
            catch (MalformedLineException)
            {
                ledger.Add(new(locator, "invalid", []));
                errors.Add(new("csv", $"Malformed CSV quoting at line {rowIndex}."));
                break;
            }

            if (ledger.Count == 0)
            {
                if (!fields.SequenceEqual(["branchCode", "name", "weeklyHours"]))
                    return new([], [new("header", "Expected branchCode,name,weeklyHours.")], [new(locator, "invalid", [])]);
                ledger.Add(new(locator, "header", []));
                continue;
            }

            if (fields.Length != 3 || fields[0].Length != 4 || !fields[0].All(char.IsAsciiDigit)
                || string.IsNullOrWhiteSpace(fields[1])
                || !int.TryParse(fields[2], NumberStyles.None, CultureInfo.InvariantCulture, out int hours)
                || hours is < 0 or > 168)
            {
                ledger.Add(new(locator, "invalid", []));
                errors.Add(new("branch", $"Expected four digits, a name and 0–168 whole hours at line {rowIndex}."));
                continue;
            }

            var raw = Wire.Element(new { branchCode = fields[0], name = fields[1], weeklyHours = fields[2] });
            records.Add(new(Definition.Id, "branch", 1, fields[0], fields[1], Wire.Element(new Branch(fields[0], hours)),
                [new(edition.SourceId, locator, raw)]));
            ledger.Add(new(locator, "branch", [fields[0]]));
        }

        if (records.Count == 0)
            errors.Add(new("empty", "A branch snapshot must have a header and at least one branch."));
        return new([.. records], [.. errors], [.. ledger]);
    }

    /// <summary>Flattens a branch payload for CSV and SQLite.</summary>
    /// <param name="record">A validated branch record.</param>
    /// <returns>The original code and invariant weekly hours text.</returns>
    public IReadOnlyDictionary<string, string?> Project(DataRecord record)
    {
        var branch = record.Data.Deserialize<Branch>(Wire.Json)!;
        return new Dictionary<string, string?>
        {
            ["branchCode"] = branch.BranchCode,
            ["weeklyHours"] = branch.WeeklyHours.ToString(CultureInfo.InvariantCulture)
        };
    }

    /// <summary>Exposes the branch code and weekly hours as exact-match filters.</summary>
    /// <param name="record">A validated branch record.</param>
    /// <returns>One facet for each payload field.</returns>
    public IEnumerable<Facet> Facets(DataRecord record) =>
        Project(record).Select(field => new Facet(field.Key, field.Value!));

    /// <summary>Collects the branch name and source code for text search.</summary>
    /// <param name="record">A validated branch record, possibly with a reviewed ID mapping.</param>
    /// <returns>The name and the code printed in the CSV.</returns>
    public string SearchText(DataRecord record) => $"{record.Label} {record.Data.GetProperty("branchCode").GetString()}";
}

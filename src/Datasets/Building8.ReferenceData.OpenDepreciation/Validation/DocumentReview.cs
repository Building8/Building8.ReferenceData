using System.Text.Json;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

internal sealed record Totals(int Rows, int Lives);
internal sealed record IndentReview(string Position, string Reason, int ExpectedIndent);
internal sealed record DocumentReview(string SourceId, string Sha256, Totals TableA, Totals TableB, IndentReview[] Exceptions)
{
    static readonly DocumentReview[] Reviews = JsonSerializer.Deserialize<DocumentReview[]>(
        OpenDepreciationDataset.Resource("review.json"), Wire.Json)!;

    public static DocumentReview? Match(SourceEdition source, string hash, List<Diagnostic> diagnostics)
    {
        var review = Reviews.SingleOrDefault(r => r.SourceId == source.SourceId && r.Sha256 == hash);
        if (review == null)
            diagnostics.Add(new("unreviewed", "Unreviewed source digest. Reconcile the input with sources/review.json before promotion."));
        if (!FederalRegister.Editions.Contains(source))
            diagnostics.Add(new("sourceMetadata", "Descriptor differs from the reviewed publication metadata."));
        return review;
    }

    // Exceptions are keyed by the full source digest and preserve original text.
    // They cannot delete rows, change values or create a continuity link.
    public void Apply(List<PhysicalRow> rows, List<Diagnostic> diagnostics)
    {
        foreach (var change in Exceptions)
        {
            int index = rows.FindIndex(row => row.Position == change.Position);
            if (index < 0 || change.ExpectedIndent < 0 || string.IsNullOrWhiteSpace(change.Reason))
                diagnostics.Add(new("invalidReview", $"Invalid indentation review for {change.Position}."));
            else
                rows[index] = rows[index] with { Indent = change.ExpectedIndent };
        }
        if (Exceptions.Length > 0)
            diagnostics.Add(new("reviewedLayout", $"{Exceptions.Length} digest-bound indentation decisions in sources/review.json.", false));
    }

    public void Check(string section, int rows, int lives, List<Diagnostic> diagnostics)
    {
        var totals = section == "A" ? TableA : TableB;
        if (rows != totals.Rows || lives != totals.Lives)
            diagnostics.Add(new("baseline", $"Table {section}: expected {totals.Rows} rows / {totals.Lives} lives, found {rows} / {lives}."));
    }
}

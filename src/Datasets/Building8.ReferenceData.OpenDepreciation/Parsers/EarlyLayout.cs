using System.Text;
using System.Text.Json;
using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using AngleSharp.Html.Parser;
using Building8.ReferenceData.Abstractions;
using static Building8.ReferenceData.OpenDepreciation.ScheduleHtml;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>Reads only the two schedules in the reviewed, dated TR 2000/18 documents.</summary>
/// <remarks>
/// Physical coordinates count from one in each original HTML file. Preamble examples and lists
/// of changes after Table B are outside the schedules. HistoricalSchedules verifies every file's
/// length and SHA-256 before these coordinates can be used by the adapter.
/// </remarks>
internal static class EarlyLayout
{
    internal sealed record Row(PhysicalRow Original, JsonElement Locator, string? Omission = null, Row? Supersedes = null)
    {
        internal string Label => Original.Label.TrimStart('-').TrimStart();
        internal string Life => Clean(Original.Cell(1));
        internal string Markers => Clean(Original.Cell(2));
        internal string Date => Clean(Original.Cell(3));
    }

    internal static List<Row> Read(string id, byte[] bytes, IReadOnlyDictionary<string, byte[]>? amendments,
        CancellationToken token)
    {
        var (first, second, last) = id switch
        {
            "TR200018C4" => (6, 22, 43),
            "TR200018C5" => (5, 21, 42),
            "TR200018C0" or "TR200018C2" or "TR200018C3" or "TR200018C6" or "TR200018C7"
                or "TR200018C8" or "TR200018C8Q4" => (5, 6, 6),
            _ => throw new FormatException("Unknown ruling layout.")
        };
        using var document = Open(bytes);
        var tables = document.QuerySelectorAll("table");
        if (tables.Length < last) throw new FormatException("Incomplete ruling.");
        List<Row> rows = [];
        for (int i = first; i <= last; i++)
        {
            int n = 0;
            foreach (var tr in tables[i - 1].QuerySelectorAll("tr"))
            {
                token.ThrowIfCancellationRequested();
                var cells = Cells(tr);
                var raw = cells.FirstOrDefault() ?? "";
                n++;
                var row = new PhysicalRow(i < second ? "A" : "B", i, n, cells, Depth(id, raw, i, n), false);
                // Later printings still show the two January 2003 restorations with
                // an explicit end date. These are historical notes, not current lives.
                string? ended = id is "TR200018C6" or "TR200018C7" or "TR200018C8" or "TR200018C8Q4" &&
                    row.Label.EndsWith("(applicable to 30 June 2003)", StringComparison.Ordinal)
                    ? "Ended 30 June 2003" : null;
                rows.Add(new(row, row.Locator, ended));
            }
        }

        // Apply the dated instruments at their original anchor rows. Keep the omitted
        // sub-category in the ledger so the complete source can still be reconciled.
        if (id == "TR200018C2")
        {
            // The principal determination and the next ruling both specify 30 years
            // from 1 July 2001 for Jojoba. The June ruling alone prints 25.
            using var principal = Amendment("F2005B01944");
            Omit(5, 59, 59, "F2005B01944 Table A");
            Insert(principal, "F2005B01944", 5, 5, 59, 2, onlyRow: 51);
        }
        if (id == "TR200018C5")
        {
            using var january = Amendment("F2005B01717");
            Insert(january, "F2005B01717", 2, 14, 248, 0); // after Nail Manufacturing Plant
            Insert(january, "F2005B01717", 4, 15, 5, 0);   // before Mineral Sand Mining
        }
        if (id is "TR200018C8" or "TR200018C8Q4")
        {
            // Item 22 replaces the general security schedule in Table B. The ruling
            // reflects the residential rows in Table A but retains the old Table B.
            using var security = Amendment("F2005B01633");
            Omit(6, 308, 312, "F2005B01633 Schedule 1 [22]");
            Insert(security, "F2005B01633", 53, 6, 312, null);

            using var july = Amendment("F2005B01626");
            Omit(5, 1295, 1308, "F2005B01626 Schedule 1 [1]");
            Insert(july, "F2005B01626", 1, 5, 1240, 0); // after Nail manufacturing plant
            Insert(july, "F2005B01626", 2, 5, 1246, 0); // after Tank manufacturing plant
            if (id == "TR200018C8Q4")
            {
                using var october = Amendment("F2005B01630");
                Insert(october, "F2005B01630", 2, 5, 46, 1); // after Orange, alongside Citrus
            }
        }
        return rows;

        IDocument Amendment(string key) => amendments != null && amendments.TryGetValue(key, out var part)
            ? Open(part) : throw new FormatException($"Missing amendment {key}.");

        int Find(int table, int row)
        {
            int index = rows.FindIndex(r => r.Original.TableIndex == table && r.Original.RowIndex == row);
            return index >= 0 ? index : throw new FormatException($"Missing amendment anchor {table}:{row}.");
        }

        void Omit(int table, int start, int end, string reason)
        {
            for (int i = start; i <= end; i++)
            {
                int index = Find(table, i);
                rows[index] = rows[index] with { Omission = reason };
            }
        }

        void Insert(IDocument amendment, string documentId, int table, int afterTable, int afterRow,
            int? indent, int? onlyRow = null)
        {
            var url = HistoricalSchedules.Reviews[id].Files.Single(f => f.Id == documentId).Url;
            var tables = amendment.QuerySelectorAll("table");
            if (table > tables.Length) throw new FormatException($"Missing table in {documentId}.");
            int index = Find(afterTable, afterRow), row = 0;
            var anchor = rows[index];
            foreach (var tr in tables[table - 1].QuerySelectorAll("tr"))
            {
                row++;
                if (onlyRow != null && row != onlyRow) continue;
                var cells = Cells(tr);
                int depth = indent ?? cells[0].TakeWhile(c => c == '\u00a0').Count();
                var original = new PhysicalRow(anchor.Original.Section, table, row, cells, depth, false);
                var role = onlyRow == null ? "amendment" : "principal";
                rows.Insert(++index, new(original, Wire.Element(new
                {
                    documentId, url, role, original.TableIndex, original.RowIndex
                }), Supersedes: onlyRow == null ? null : anchor));
            }
        }
    }

    static IDocument Open(byte[] bytes) => new HtmlParser().ParseDocument(new UTF8Encoding(false, true).GetString(bytes));

    static string[] Cells(IElement tr) => tr.Children.OfType<IHtmlTableCellElement>()
        .Select((cell, i) => CellText(cell, i == 1)).ToArray();

    // The first layout starts children with two hyphens, the second with one, and the
    // last uses groups of four non-breaking spaces. Preserve the original in evidence.
    static int Depth(string id, string raw, int table, int row)
    {
        int hyphens = raw.TrimStart().TakeWhile(c => c == '-').Count();
        if (id is "TR200018C0" or "TR200018C2" or "TR200018C3")
        {
            // Missing or extra hyphens in these copies, checked against the adjacent editions.
            return (id, table, row) switch
            {
                ("TR200018C2", 5, 441) or ("TR200018C3", 5, 522) => 2, // Bacon bins
                ("TR200018C2", 5, 722) => 1, // Power shovels
                ("TR200018C2", 6, 81) => 2, // Horizontal compressor
                ("TR200018C3", 5, 265 or 422) => 2, // Roller coasters and chimney stacks
                ("TR200018C3", 5, 712) => 0, // Metal forming plant
                _ => Math.Max(0, hyphens - 1)
            };
        }

        // Some indents are missing from copies in both later layouts. These reviews
        // keep adjoining siblings under the same parent even where a tab was lost.
        var label = Clean(raw).TrimStart('-').TrimStart();
        if (label is "Air conditioning plant" or "Billboards (hoarding)" or
            "Semi-automated Baguette, Bread and Bread Roll Making Assets" ||
            label.StartsWith("Tooling (i.e. jigs,", StringComparison.Ordinal) ||
            label.StartsWith("Screen printing plant (automatic", StringComparison.Ordinal) ||
            label.StartsWith("Hydraulic presses, injection moulding", StringComparison.Ordinal) ||
            label.StartsWith("Oil search equipment (used", StringComparison.Ordinal)) return 1;
        if (label == "Mainline and switch tampers" ||
            label.StartsWith("Factory building (66", StringComparison.OrdinalIgnoreCase)) return 2;

        if (id is "TR200018C4" or "TR200018C5")
        {
            if (label.StartsWith("Bowling alleys (timber", StringComparison.Ordinal)) return 1;
            if (table == (id == "TR200018C4" ? 15 : 14) && row == 9) return 2;
            return hyphens;
        }
        // Four fourth-level entries in the residential schedule add a literal hyphen.
        return raw.TakeWhile(char.IsWhiteSpace).Count(c => c == '\u00a0') / 4 + hyphens;
    }
}

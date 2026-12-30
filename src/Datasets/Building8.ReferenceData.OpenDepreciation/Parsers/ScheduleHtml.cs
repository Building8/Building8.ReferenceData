using AngleSharp.Dom;
using AngleSharp.Html.Dom;
using System.Globalization;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.OpenDepreciation;

internal sealed record PhysicalRow(string Section, int TableIndex, int RowIndex, string[] Cells,
    int Indent, bool UnsupportedMerge)
{
    public string Cell(int index) => index < Cells.Length ? Cells[index] : "";
    public string Label => ScheduleHtml.Clean(Cell(0));
    public JsonElement Locator => Wire.Element(new { TableIndex, RowIndex });
    public string Position => FormattableString.Invariant($"{TableIndex}:{RowIndex}");
}

internal static class ScheduleHtml
{
    static readonly Regex Heading = new(@"^Table\s+([AB])\b(?:\s+as\s+at\b|\s*[-–—]\s*Effective\s+li(?:fe|ves)\b|$)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);
    static readonly Regex Whitespace = new(@"\s+");
    static readonly Regex Margin = new(@"(?:margin-left|text-indent)\s*:\s*(-?[0-9]+(?:\.[0-9]+)?)\s*(pt|px|em)",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant);

    public static string Clean(string value) => Whitespace.Replace(value, " ").Trim();

    // Word-exported XHTML expresses most indents as non-breaking tab spans. Capture
    // these before normalising the text. Plain HTML source-code newlines are not tabs.
    static int Indent(IElement? cell, string raw)
    {
        int tabs = raw.TrimStart('\r', '\n', ' ').TakeWhile(c => c is '\u00a0' or '\t').Count();
        if (tabs > 0 || cell is null) return tabs;
        var styles = (cell.GetAttribute("style") ?? "") + ";" + cell.FirstElementChild?.GetAttribute("style");
        // Hanging indent offsets the paragraph margin on the first line.
        double depth = 0;
        foreach (Match match in Margin.Matches(styles))
        {
            var amount = double.Parse(match.Groups[1].Value, CultureInfo.InvariantCulture);
            var unit = match.Groups[2].Value.ToLowerInvariant() switch { "em" => 1, "px" => 18.87, _ => 14.15 };
            depth += amount / unit;
        }
        return (int)Math.Clamp(Math.Round(depth), 0, 64);
    }

    // A CSS superscript is significant: concatenating text nodes would read
    // e.g. 13 followed by raised 1, slash, lowered 3 as the number 131/3.
    internal static string CellText(IElement cell, bool life, bool compilation = false)
    {
        var text = new StringBuilder();
        void Append(INode node)
        {
            if (node is IText t) text.Append(t.Data);
            if (node is not IElement element || element.LocalName is "script" or "style") return;
            if (element.LocalName is "p" or "br" && text.Length > 0) text.Append(' ');
            if ((life || compilation && text.Length > 0 && char.IsAsciiDigit(text[^1])) &&
                (element.LocalName == "sup" || compilation && CompilationParser.RaisedNumerator(element) ||
                Whitespace.Replace(element.GetAttribute("style") ?? "", "").Contains("vertical-align:super",
                    StringComparison.OrdinalIgnoreCase))) text.Append(' ');
            foreach (var child in element.ChildNodes) Append(child);
        }
        Append(cell);
        return text.ToString();
    }

    public static List<PhysicalRow> Read(IDocument document, List<Diagnostic> diagnostics, CancellationToken token, bool compilation = false)
    {
        List<PhysicalRow> rows = [];
        string? section = null;
        int index = 0;
        foreach (var block in Blocks(document.Body!))
        {
            token.ThrowIfCancellationRequested();
            if (block is not IHtmlTableElement table)
            {
                string line = Clean(block.TextContent);
                // Early endnotes quote proposed amendments, including entire replacement tables.
                if (compilation && line.StartsWith("Notes to the Income Tax", StringComparison.OrdinalIgnoreCase))
                    break;
                if (line.StartsWith("Endnotes", StringComparison.OrdinalIgnoreCase) ||
                    line.StartsWith("Schedule ", StringComparison.OrdinalIgnoreCase))
                    section = null;
                var match = Heading.Match(line);
                if (match.Success) section = match.Groups[1].Value.ToUpperInvariant();
                continue;
            }
            index++;
            if (section is null) continue;
            if (table.QuerySelector("table") is not null)
                diagnostics.Add(new("nestedTable", $"Unsupported nested table at table {index}."));
            int number = 0;
            // Iterate the DOM rather than table.Rows, which can reorder footer groups.
            foreach (var tr in table.QuerySelectorAll("tr"))
            {
                token.ThrowIfCancellationRequested();
                var cells = tr.Children.OfType<IHtmlTableCellElement>().ToArray();
                if (compilation) cells = CompilationParser.RemoveSpacers(cells);
                string[] raw = cells.Select((cell, i) => CellText(cell, i == 1, compilation && i <= 1)).ToArray();
                var first = cells.FirstOrDefault();
                var indent = Indent(first, raw.FirstOrDefault() ?? "");
                if (compilation && first != null) indent = CompilationParser.Depth(first, indent);
                rows.Add(new(section, index, ++number, raw, indent,
                    cells.Any(c => c.RowSpan != 1) || cells.Skip(4).Any(c => !string.IsNullOrWhiteSpace(c.TextContent))));
            }
        }
        return rows;
    }

    static IEnumerable<IElement> Blocks(IElement root)
    {
        foreach (var child in root.Children)
        {
            if (child.LocalName is "p" or "table" or "h1" or "h2" or "h3" or "h4" or "h5" or "h6")
                yield return child;
            else
                foreach (var block in Blocks(child)) yield return block;
        }
    }
}

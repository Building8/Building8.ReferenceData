using System.Globalization;
using System.Text.RegularExpressions;

namespace Building8.ReferenceData.OpenDepreciation;

/// <summary>An inclusive interval of industry codes from a Table A heading.</summary>
/// <param name="From">First code, preserving its width and leading zeroes.</param>
/// <param name="To">Last code of the same width. Equals <paramref name="From"/> for a single code.</param>
public sealed record CodeRange(string From, string To);

/// <summary>The industry context inherited by a Table A entry.</summary>
/// <param name="Label">Heading text without the trailing codes.</param>
/// <param name="CodeRanges">All published intervals, including disjoint ranges.</param>
public sealed record Industry(string Label, CodeRange[] CodeRanges);

/// <summary>The date printed alongside an entry. Edition coverage is recorded separately.</summary>
/// <param name="Kind">Meaning of the fourth column, either <c>dateOfApplication</c> or <c>lastUpdated</c>.</param>
/// <param name="Value">The printed date, or <see langword="null"/> when the cell was blank.</param>
public sealed record SourceDate(string Kind, DateOnly? Value);

/// <summary>The version 1 payload for a published numeric observation.</summary>
/// <param name="Table">Logical table, <c>A</c> for industries or <c>B</c> for asset categories.</param>
/// <param name="Industry">Inherited Table A context, or <see langword="null"/> in Table B.</param>
/// <param name="Path">Parent headings from outermost to innermost. The envelope carries the leaf label.</param>
/// <param name="LifeYears">Exact published years before any rounding.</param>
/// <param name="Markers">Published flags. <c>*</c> means reviewed and <c>#</c> indicates a capped life is available.</param>
/// <param name="SourceDate">The row date and its heading-specific meaning.</param>
public sealed record EffectiveLife(string Table, Industry? Industry, string[] Path, Years LifeYears,
    string[] Markers, SourceDate SourceDate);

/// <summary>The version 1 payload for a referral without a numeric life or an inferred target ID.</summary>
/// <param name="Table">Logical table containing the referral.</param>
/// <param name="Industry">Industry of the referring row, or <see langword="null"/> in Table B.</param>
/// <param name="Path">Parent headings of the referring row, outermost first.</param>
/// <param name="TargetText">Published destination wording retained for review.</param>
public sealed record CrossReference(string Table, Industry? Industry, string[] Path, string TargetText);

/// <summary>An exact number of years. Use <see cref="Parse"/> to obtain a reduced pair from published text.</summary>
/// <param name="Numerator">Positive dividend in the reduced fraction.</param>
/// <param name="Denominator">Positive divisor, one for a whole number of years.</param>
public sealed record Years(int Numerator, int Denominator)
{
    static readonly Dictionary<char, string> Fractions = new()
    {
        ['½']="1/2", ['⅓']="1/3", ['⅔']="2/3", ['¼']="1/4", ['¾']="3/4", ['⅕']="1/5",
        ['⅖']="2/5", ['⅗']="3/5", ['⅘']="4/5", ['⅙']="1/6", ['⅚']="5/6", ['⅐']="1/7",
        ['⅛']="1/8", ['⅜']="3/8", ['⅝']="5/8", ['⅞']="7/8", ['⅑']="1/9", ['⅒']="1/10"
    };

    /// <summary>Parses whole, decimal, fractional or mixed years using integer arithmetic.</summary>
    /// <param name="value">Source spelling, for example <c>13 1/3</c>, <c>13⅓</c> or <c>4.125</c>.</param>
    /// <returns>The exact reduced value. Both mixed examples above return <c>40/3</c>.</returns>
    /// <exception cref="FormatException">The input is malformed, nonpositive or longer than 40 trimmed characters.</exception>
    /// <exception cref="OverflowException">A component or intermediate value exceeds 32-bit integer capacity.</exception>
    public static Years Parse(string value)
    {
        var text = value.Trim().Replace('⁄', '/');
        if (text.Length is 0 or > 40) throw new FormatException("Missing or oversized life.");
        if (Fractions.TryGetValue(text[^1], out var fraction))
            text = (text[..^1] + " " + fraction).Trim();

        var parts = Regex.Match(text, @"^(?:([0-9]+)\s+)?([0-9]+)\s*/\s*([0-9]+)$");
        checked
        {
            int n, d;
            if (parts.Success)
            {
                n = Number(parts.Groups[2].Value);
                d = Number(parts.Groups[3].Value);
                if (parts.Groups[1].Success)
                {
                    if (n == 0 || n >= d) throw new FormatException("Invalid mixed fraction.");
                    n += Number(parts.Groups[1].Value) * d;
                }
            }
            else
            {
                if (!Regex.IsMatch(text, @"^[0-9]+(?:\.[0-9]+)?$"))
                    throw new FormatException("Invalid life.");
                n = Number(text.Replace(".", ""));
                d = 1;
                if (text.Contains('.'))
                    for (int i = text.IndexOf('.') + 1; i < text.Length; i++) d *= 10;
            }

            if (n <= 0 || d <= 0) throw new FormatException("Life must be positive.");
            var (a, b) = (n, d);
            while (b > 0) (a, b) = (b, a % b);
            return new(n / a, d / a);
        }
    }

    static int Number(string value) => int.Parse(value, NumberStyles.None, CultureInfo.InvariantCulture);
}

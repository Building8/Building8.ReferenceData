using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;

namespace Building8.ReferenceData.OpenDepreciation.Tests;

public sealed class RegisterTests
{
    [Fact, Trait("Category", "Register")]
    public async Task ReconcileRegisterSchedules()
    {
        var replay = Environment.GetEnvironmentVariable("REGISTER_HTML");
        var adapter = new OpenDepreciationDataset();
        var directory = Directory.CreateDirectory(Path.Combine(AppContext.BaseDirectory, "../../../../../artifacts")).FullName;
        var report = Path.Combine(directory, "register-audit.json");
        List<object> summaries = [];
        List<Snapshot> snapshots = [];
        List<object> comparisons = [];
        void Save(bool passed, string? failure = null) => File.WriteAllText(report, JsonSerializer.Serialize(new
        {
            passed, failure, replay = replay != null, checkedAt = DateTimeOffset.UtcNow, summaries, comparisons
        }, new JsonSerializerOptions(Wire.Json) { WriteIndented = true }));

        try
        {
            foreach (var source in FederalRegister.Editions)
            {
                var download = replay == null ? await FederalRegister.FetchAsync(source.SourceId, Path.Combine(directory, "register-cache"))
                    : new Download(source, await File.ReadAllBytesAsync(Path.Combine(replay, source.SourceId + ".html")),
                        File.GetLastWriteTimeUtc(Path.Combine(replay, source.SourceId + ".html")));
                var parsed = adapter.Parse(download.Edition, download.Bytes);
                var rows = parsed.Ledger;
                summaries.Add(new
                {
                    source, downloadedAt = replay == null ? download.DownloadedAt : (DateTimeOffset?)null,
                    sha256 = Wire.Digest(download.Bytes),
                    totals = rows.GroupBy(r => r.Section).Select(g => new
                    {
                        section = g.Key, rows = g.Count(), counts = g.GroupBy(r => r.Classification).ToDictionary(p => p.Key, p => p.Count())
                    }),
                    parsed.Diagnostics
                });
                Save(false);
                Assert.DoesNotContain(parsed.Diagnostics, d => d.Blocking);
                Reconcile(source.SourceId, download.Bytes, parsed);
                snapshots.Add(new(Wire.Digest(download.Bytes), source, adapter, parsed.Records, true));
            }
            foreach (var (left, right) in snapshots.Zip(snapshots.Skip(1)))
            {
                var comparison = Changes.Compare(left, right);
                comparisons.Add(new
                {
                    from = left.Source.SourceId, to = right.Source.SourceId, comparison.Counts,
                    unresolved = comparison.Changes.Count(c => c.ReviewCandidates.Length > 0)
                });
                await File.WriteAllTextAsync(Path.Combine(directory, $"{left.Source.SourceId}-{right.Source.SourceId}.json"),
                    JsonSerializer.Serialize(comparison.Changes.Where(c => c.Kind != "unchanged"), Wire.Json));
            }
            CheckScope(snapshots);
            Save(true);
        }
        catch (Exception e)
        {
            Save(false, e.Message);
            throw;
        }
    }

    // Independently count original XHTML rows and numeric leaves using XML, without
    // the production DOM parser, its heading search or its number interpretation.
    static void Reconcile(string sourceId, byte[] html, ParseResult parsed)
    {
        using var stream = new MemoryStream(html);
        using var xml = XmlReader.Create(stream, new() { DtdProcessing = DtdProcessing.Ignore, XmlResolver = null });
        var doc = XDocument.Load(xml);
        var ns = doc.Root!.Name.Namespace;
        var tables = doc.Descendants(ns + "table").ToArray();
        var (first, b, last, midLabel, midValue) = sourceId switch
        {
            "F2021C00658" => (1, 214, 232, "Pallet cleaning machines", 15),
            "F2022C00749" => (1, 215, 233, "Track work", 20),
            "F2025L01097" => (2, 216, 234, "Track work", 20),
            _ => throw new InvalidDataException("Hand-check the new source's table boundaries and samples.")
        };
        int ledgerIndex = 0;
        var records = parsed.Records.ToDictionary(r => r.Id);
        (int Table, int Row)? industry = null;
        foreach (var (start, end, section) in new[] { (first, b - 1, "A"), (b, last, "B") })
        {
            var numeric = new List<string>();
            for (int t = start; t <= end; t++)
            {
                int row = 0;
                foreach (var tr in tables[t - 1].Descendants(ns + "tr"))
                {
                    var item = parsed.Ledger[ledgerIndex++];
                    Assert.Equal(section, item.Section);
                    Assert.Equal(t, item.Locator.GetProperty("tableIndex").GetInt32());
                    Assert.Equal(++row, item.Locator.GetProperty("rowIndex").GetInt32());
                    var value = tr.Elements().ElementAtOrDefault(1)?.Value.Trim();
                    var firstCell = tr.Elements().FirstOrDefault()?.Value.Trim() ?? "";
                    if (section == "A" && tr.Elements().Count() < 4 && !firstCell.StartsWith("Note", StringComparison.Ordinal)
                        && firstCell.EndsWith(')') && char.IsDigit(firstCell[^2]))
                    {
                        industry = (t, row);
                        Assert.Equal("industry", item.Classification);
                    }
                    // Matching every classified row to the independently identified industry
                    // catches missed transitions even if the two table totals still match.
                    if (section == "A")
                        foreach (string id in item.RecordIds)
                        {
                            var locator = records[id].Evidence.Single(e =>
                                e.Raw.TryGetProperty("role", out var role) && role.GetString() == "industry").Locator;
                            Assert.Equal(industry, (locator.GetProperty("tableIndex").GetInt32(), locator.GetProperty("rowIndex").GetInt32()));
                        }
                    if (value is { Length: > 0 } && char.IsDigit(value[0]))
                    {
                        Assert.Equal("effectiveLife", item.Classification);
                        numeric.Add(Assert.Single(item.RecordIds));
                    }
                    else Assert.NotEqual("effectiveLife", item.Classification);
                }
            }
            void Sample(int index, string label, int years)
            {
                var asset = parsed.Records.Single(r => r.Id == numeric[index]);
                Assert.StartsWith(label, asset.Label);
                Assert.Equal(new Years(years, 1), Life(asset).LifeYears);
            }
            if (section == "A")
            {
                Sample(0, "All terrain vehicles", 5);
                Sample(numeric.Count / 2, midLabel, midValue);
                Sample(numeric.Count - 1, "Specialist photo", 6);
            }
            else
            {
                Sample(0, "Relocatable homes", 20);
                Sample(numeric.Count / 2, "Brass instruments", 10);
                Sample(numeric.Count - 1, "Working dogs", 8);
            }
        }
        Assert.Equal(parsed.Ledger.Length, ledgerIndex);
    }

    static EffectiveLife Life(DataRecord row) => row.Data.Deserialize<EffectiveLife>(Wire.Json)!;

    static void CheckScope(List<Snapshot> snapshots)
    {
        DataRecord[] Clothing(int index) => snapshots[index].Records.Where(r => r.RecordType == "effectiveLife"
            && Life(r).Industry?.CodeRanges.Any(c => c.From == "13510") == true).ToArray();
        var oldHat = Clothing(0).Single(r => r.Label.StartsWith("Hat manufacturing", StringComparison.Ordinal));
        Assert.Equal(new Years(40, 3), Life(oldHat).LifeYears);
        Assert.Contains(Clothing(0), r => r.Label == "Sewing machines");
        Assert.Equal(7, Clothing(1).Count(r => Life(r).Path.Contains("Sewing machines")));
        var press = Clothing(1).Single(r => r.Label == "Hat pressing machines");
        Assert.NotEqual(oldHat.Id, press.Id);
        Assert.Equal(new Years(20, 1), Life(press).LifeYears);
        Assert.Equal("dateOfApplication", Life(press).SourceDate.Kind);
        var latest = Clothing(2).Single(r => r.Id == press.Id);
        Assert.Equal(new Years(20, 1), Life(latest).LifeYears);
        Assert.Equal("lastUpdated", Life(latest).SourceDate.Kind);
        Assert.Equal(new DateOnly(2025, 9, 15), snapshots[2].Source.RegisteredOn);
        Assert.Equal(new DateOnly(2025, 9, 16), snapshots[2].Source.From);
        Assert.Equal(snapshots[1].Source.ToExclusive, snapshots[2].Source.From);
        var rows = snapshots[2].Records;
        var screens = rows.Where(r => r.Label == "Digital LED screens").Select(Life).ToArray();
        Assert.Equal([new Years(6, 1), new Years(4, 1)], screens.Select(s => s.LifeYears));
        // XHTML table 216. The group headings in rows 7, 8 and 17 have zero,
        // one and two tab spans. The leaves in rows 15 and 18 have two and three.
        Assert.Equal(["Advertising signs", "Billboard assets"], screens[0].Path);
        Assert.Equal(["Advertising signs", "Billboard assets", "Mobile billboard assets"], screens[1].Path);
        Assert.Contains(rows, r => r.RecordType == "effectiveLife" && Life(r).Path.Length >= 2 &&
            Life(r).Industry?.CodeRanges.Any(c => c.From == "01110" && c.To == "05290") == true);
        Assert.Contains(rows, r => r.RecordType == "effectiveLife" && Life(r).Table == "A" && Life(r).Markers.Length == 2);
        Assert.Contains(rows, r => r.RecordType == "crossReference" && r.Data.GetProperty("table").GetString() == "A"
            && r.Data.GetProperty("targetText").GetString()!.StartsWith("Table B", StringComparison.Ordinal));
    }
}

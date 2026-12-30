using Building8.ReferenceData.Abstractions;

namespace Building8.ReferenceData.Engine;

/// <summary>Derives observed membership and values from selected complete editions in source order.</summary>
public static class History
{
    /// <summary>Resolves an exclusive end, preserving explicit gaps and closing open periods at the next edition.</summary>
    /// <param name="source">Edition whose covered interval is being calculated.</param>
    /// <param name="next">Following edition, or null when no successor is known.</param>
    /// <returns>First uncovered day, or null if the final edition remains open.</returns>
    /// <exception cref="InvalidDataException">The two source intervals overlap.</exception>
    public static DateOnly? End(SourceEdition source, SourceEdition? next)
    {
        if (source.ToExclusive > next?.From) throw new InvalidDataException("Overlapping source coverage.");
        return source.ToExclusive ?? next?.From;
    }

    /// <summary>Merges equivalent consecutive observations while retaining evidence from every contributing edition.</summary>
    /// <param name="snapshots">Approved builds. Only selected extractions participate in history.</param>
    /// <param name="now">Instant used to compute the current calendar day separately for each dataset.</param>
    /// <returns>Value periods with exclusive ends. A gap or reappearance begins a new period.</returns>
    /// <exception cref="InvalidDataException">Selected editions have ambiguous, overlapping or empty coverage.</exception>
    public static Observation[] Build(IEnumerable<Snapshot> snapshots, DateTimeOffset now)
    {
        var observations = new List<Observation>();
        foreach (var group in snapshots.Where(s => s.Selected).GroupBy(x => x.Adapter.Definition.Id))
        {
            var editions = group.OrderBy(x => x.Source.From).ToArray();
            var seen = new HashSet<string>();
            var open = new Dictionary<string,int>();
            for (var i = 0; i < editions.Length; i++)
            {
                var snapshot = editions[i];
                var from = snapshot.Source.From;
                var end = End(snapshot.Source, editions.ElementAtOrDefault(i + 1)?.Source);
                if (end <= from) throw new InvalidDataException("Ambiguous or empty source coverage.");
                var today = LocalDate(snapshot.Adapter, now);
                var current = from <= today && (end == null || today < end);
                var next = new Dictionary<string,int>();
                foreach (var row in snapshot.Records)
                {
                    var kind = seen.Add(row.Id) ? "added" : "reappeared";
                    if (open.TryGetValue(row.Id, out var index) && observations[index].ObservedToExclusive == from)
                    {
                        var old = observations[index];
                        if (Changes.SameValue(snapshot.Adapter, old.Record, row))
                        {
                            observations[index] = old with
                            {
                                IsCurrent = old.IsCurrent || current, ObservedToExclusive = end,
                                ReleaseIds = [.. old.ReleaseIds, snapshot.ReleaseId],
                                Evidence = [.. old.Evidence, .. row.Evidence]
                            };
                            next[row.Id] = index;
                            continue;
                        }
                        kind = "modified";
                    }
                    next.Add(row.Id, observations.Count);
                    observations.Add(new(row.Id, from, end, current, kind, row, [snapshot.ReleaseId], row.Evidence));
                }
                open = next;
            }
        }
        return [.. observations];
    }

    /// <summary>Resolves an instant to a calendar day in the dataset's declared time zone.</summary>
    /// <param name="adapter">Adapter declaring the time zone.</param>
    /// <param name="now">Instant to convert.</param>
    /// <returns>The date used to select coverage for this dataset.</returns>
    public static DateOnly LocalDate(IReferenceDataset adapter, DateTimeOffset now) => DateOnly.FromDateTime(
        TimeZoneInfo.ConvertTime(now, TimeZoneInfo.FindSystemTimeZoneById(adapter.Definition.TimeZone)).Date);
}

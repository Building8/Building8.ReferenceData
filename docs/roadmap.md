# Priorities

## Historical coverage

The [source map](datasets/historical-sources.md) now covers 32 periods from January 2001. Priorities for the next review include the following.

- Preserve existing release IDs by scoping each new review to its edition. Raise a correction explicitly when changing an approved result.
- Investigate the preceding schedule and every intervening revision before extending coverage earlier than 1 January 2001.
- Independently reconstruct the early schedules solely from commencement clauses and insertions, omissions and substitutions. Compare that second reconstruction against the dated ATO tables and the January 2005 compilation.
- Recheck changed groupings and publisher permissions before distributing each new source. The [historical marker review](datasets/marker-review.md) resolves the extra plus sign. Keep unfamiliar marks blocked pending evidence.

## Other priorities

1. **New and revised editions.** Extend the review workflow to compare publisher metadata, digests, independent row counts and proposed lineage for the next actual edition. Accept it only after checking complete parts, date headings, attribution and representative records. Keep unsupported multipart, archive and PDF layouts blocked until independently tested.
2. **Operations before hosting.** With separate authorization, verify managed identity separation, conditional Blob pointer conflicts, access policies, refresh failures and rollback in an isolated Azure environment. Verify cursors survive routing to a second replica and a rolling update. Collect redistribution notices for the exact images before shipping them.
3. **Larger collections.** Benchmark a full rebuild and comparison on a documented memory budget. Compare the current in-memory approach with streaming joins and incremental indexes. Require identical release hashes and query results before changing the implementation.
4. **Optional Parquet.** Add a typed snapshot export if requested. Round-trip every record, range, leading zero, nullable date and exact fractional pair against the canonical NDJSON. Keep CSV and SQLite as first-class downloads.

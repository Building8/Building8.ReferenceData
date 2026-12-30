# Priorities

## Historical coverage

Use the [Register inventory](datasets/register-history.json) and [source map](datasets/historical-sources.md) to extend the catalogue in independently testable steps.

- Keep the three existing release IDs reproducible as reviews grow. Scope future layout decisions to the source digest and retain the existing review file unchanged for the original sources.
- Work backwards from July 2021, verifying each complete schedule and both sides of every coverage boundary. Confirm commencement independently for each original instrument.
- For 2001–04, transcribe the original schedule with exact parent context. Apply the nine amendments in legal order, including retrospective changes. Reconcile against dated ATO schedules and the January 2005 compilation after its own amendment.
- Test uncovered dates, omissions, changed groupings and superseded entries. Preserve the gap if at least one relevant amendment or schedule part remains unresolved. Research the pre-July 2001 sources separately.

## Other priorities

1. **New and revised editions.** Extend the review workflow to compare publisher metadata, digests, independent row counts and proposed lineage for the next actual edition. Accept it only after checking complete parts, date headings, attribution and representative records. Keep unsupported multipart, archive and PDF layouts blocked until independently tested.
2. **Operations before hosting.** With separate authorization, verify managed identity separation, conditional Blob pointer conflicts, access policies, refresh failures and rollback in an isolated Azure environment. Verify cursors survive routing to a second replica and a rolling update. Collect redistribution notices for the exact images before shipping them.
3. **Larger collections.** Benchmark a full rebuild and comparison on a documented memory budget. Compare the current in-memory approach with streaming joins and incremental indexes. Require identical release hashes and query results before changing the implementation.
4. **Optional Parquet.** Add a typed snapshot export if requested. Round-trip every record, range, leading zero, nullable date and exact fractional pair against the canonical NDJSON. Keep CSV and SQLite as first-class downloads.

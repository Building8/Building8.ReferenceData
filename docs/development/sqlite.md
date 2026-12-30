# Working with the SQLite catalogue

A catalogue revision includes one `catalogue.sqlite` file. Read the revision identifier from the JSON string in `current.json`, then open `catalogues/<revision>/catalogue.sqlite` read-only. Keep the same file open for a multi-step query. Each file contains every approved release listed in that revision, including superseded builds for pinned lookups. The demo contains **synthetic data only**.

## Explore a release

Use a modern SQLite client with support for STRICT tables. No extension or JSON query is needed to see a value and its source. These examples use the demo.

```sql
SELECT sourceId, releaseId, coverageFrom, coverageToExclusive, selected
FROM releases ORDER BY dataset, coverageFrom, sourceId;

SELECT sourceId, id, "table", industry, parentPath, label,
       yearsNumerator, yearsDenominator, sourceUrl, locator
FROM effective_lives
WHERE sourceId = 'SIM-2' AND label = 'Portable'
ORDER BY parentPath;

SELECT branchCode, label, weeklyHours, sourceId, locator
FROM branches WHERE sourceId = 'BR-2' AND branchCode = '0011';
```

The two Portable rows are distinct. The one under Finishing benches has 8 years and the other has 7. Branch 0011 has the name `Central, East` and 40 weekly hours. Bind IDs and codes as **text** to preserve leading zeroes. Source IDs are convenient for this demonstration. For reproducible work, filter by a specific `releaseId`, since multiple builds can share a source ID.

```sql
SELECT id, observedFrom, observedToExclusive, isCurrent, changeKind,
       yearsNumerator, yearsDenominator, sourceId, locator, releaseIds
FROM effective_life_history
WHERE label = 'Portable' AND parentPath = 'Finishing benches'
ORDER BY observedFrom;
```

A merged observation shows the first contributing release’s flat values and primary evidence. The release IDs list retains every edition in order. Join by record ID and a contributing release ID to retrieve another observation’s exact evidence. The flag `isCurrent` is relative to the date the catalogue was built. Reindex after a time boundary to update that flag. It conveys no advice about application to a taxpayer or asset.

```sql
SELECT e.position, e.sourceId, s.sourceUrl, e.locator, e.raw
FROM evidence e JOIN releases s USING (releaseId)
JOIN effective_lives v USING (releaseId, id)
WHERE s.sourceId = 'SIM-2' AND v.label = 'Fixed'
ORDER BY e.position;
```

Evidence position zero is the primary row. Table and row coordinates **inside** the locator are one-based and include header rows. Use the source URL or the matching private cache bytes to check the text. Compare the digest against `descriptor.sourceSha256` in the release manifest.

## Exact range membership

```sql
SELECT v.label, v.parentPath, v.industry, v.yearsNumerator, v.yearsDenominator
FROM effective_lives v
WHERE v.sourceId = 'SIM-2' AND EXISTS (
  SELECT 1 FROM code_ranges c
  WHERE c.releaseId = v.releaseId AND c.id = v.id
    AND c.filterName = 'industry'
    AND length('01115') = length(c.fromCode)
    AND '01115' BETWEEN c.fromCode AND c.toCode
);
```

`code_ranges` exposes each inclusive, equal-width numeric range separately, including singleton ranges. Avoid searching a flattened list of codes by substring. `years` is rounded to six decimal places for reading. Use the reduced numerator and denominator for equality.

## Storage contract

| Relation | Contents |
| --- | --- |
| `releases` | Publisher metadata, adapter version and selection. `selected = 1` marks the preferred build of each edition in this revision. The coverage dates here are the source’s own bounds. |
| `records` | One row per release and ID, schema version, leaf label, JSON payload and folded search text. |
| `evidence` | Ordered source locators and raw fields. |
| `facets` | Adapter-declared single values and ranges keyed by release, record and filter. |
| `observations` | Inclusive start, exclusive end, change kind, first release and all contributing release IDs. |
| Adapter views | One typed flat snapshot view and one history view per record type. The sample includes `branches`, `branch_history`, `effective_lives`, `effective_life_history`, `cross_references` and `cross_reference_history`. |

The builder uses a fresh file, a transaction, bound values, strict tables, foreign keys, integrity checks and no connection pool. Readers open the file with `Mode=ReadOnly`. To add a projection, declare unique view names and typed columns on the adapter and return matching values in `Project`. Use simple ASCII identifiers beginning with a letter. Supply invariant numeric text, text strings or null. The builder rejects unsupported types, unsafe or conflicting identifiers and invalid numeric conversions. Adapter search text is normalized and uppercased invariantly. Search is a literal substring within the selected release. Filters combine with AND and are case-sensitive. There is no general-purpose SQL endpoint.

When rebuilding, keep immutable release files and the catalogue descriptor. The CLI writes a new revision after validating checksums. Never patch this database to fix a record. Stage and approve a corrected release with evidence and a reason.

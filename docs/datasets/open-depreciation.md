# OpenDepreciation

**Reference data only.** These are observations of the ATO's published schedules. A match does not establish eligibility, asset classification or tax treatment. Always check the original instrument. The Commonwealth has not endorsed this project.

Use `au.ato.effective-life` for the reviewed instruments. `sample.effective-life` uses the same adapter in the isolated synthetic catalogue.

## Five checks for a suspicious record

1. Pin the release ID. Read the source ID, URL, SHA-256, coverage and schema from its manifest. Compare the downloaded bytes with the manifest hash before interpreting the result.
2. Open the original linked HTML. The first evidence entry gives the **one-based physical table and row**, including headers and earlier non-schedule tables. An HTML page number would be misleading.
3. Read the inherited industry, column header and parent rows in the remaining evidence. Compare `raw.label`, `raw.life`, `raw.markers` and `raw.date` to the original. Check the actual layout if a number appears joined to a superscript fraction. A date on a group heading is retained as context.
4. Find the locator in `ledger.ndjson`. Inspect adjacent rows, the quality report and any [layout review](../../sources/review.json) for the document hash. Compare exact fractions using both integers. A redirected asset has a separate record without years.
5. If a value or relationship remains uncertain, preserve the observation and raise the issue with the release ID, locator and reason. Add an original regression case, fix the adapter or the reviewed mapping and stage a correction. Never patch an approved file in place.

## Data dictionary

The [record envelope](../../schemas/record.schema.json) identifies a dataset, record type, schema version, stable ID, leaf label, data and source evidence. The release associates each record with its source edition. The [effectiveLife](../../schemas/effective-life.v1.schema.json) and [crossReference](../../schemas/cross-reference.v1.schema.json) payloads are version 1.

| Field | Interpretation |
|---|---|
| `table` | Logical A for an industry context or B for asset categories. Several physical tables can form one schedule. |
| `industry` | Table A heading and one or more inclusive `codeRanges`. Range endpoints are strings. A single code has identical endpoints. Table B uses null. |
| `path` | Ordered parent group labels, excluding the leaf. The flat `parentPath` joins these with ` > `. |
| `lifeYears` | Reduced positive `numerator` and `denominator`. In the flat view, `yearsNumerator` and `yearsDenominator` are exact. `years` rounds to at most six decimal places for display. |
| `markers` | `*` means reviewed and `#` indicates a capped life is available. Both may occur. `reviewed` and `cappedLifeAvailable` are 0 or 1 in flat exports. No cap is applied. The historical `+` for fodder storage is preserved in `evidence[].raw.markers`. See [what the markers mean](marker-review.md). |
| `sourceDate` | Heading meaning in `kind` and ISO date or null in `value`. These become `dateKind` and `dateValue`. Neither sets the source coverage. |
| `targetText` | Referral wording for `crossReference`. A search can return multiple possible targets. No link is assumed. |

Flat CSVs are `effective-life.csv` and `cross-reference.csv`. The corresponding `.excel.csv` exports apply formula protection. In a spreadsheet use **Data → From Text/CSV** with the UTF-8 encoding. Set IDs, ranges, dates and locators to **Text** before loading. The canonical record files retain the source wording. For exact membership use `code_ranges`, where each inclusive interval occupies a row.

```sql
SELECT v.sourceId, v.parentPath, v.label, v.yearsNumerator,
       v.yearsDenominator, v.sourceUrl, v.locator
FROM effective_lives AS v
JOIN code_ranges AS c USING (releaseId, id)
WHERE c.filterName = 'industry' AND length(c.fromCode) = 5
  AND '13510' BETWEEN c.fromCode AND c.toCode
  AND v.sourceId = 'F2022C00749'
ORDER BY v.id;
```

The `effective_life_history` and `cross_reference_history` views give observed intervals in the selected catalogue. Look up each contributing `releaseId` for edition-specific evidence. A disappearance describes membership only. The default comparison keeps row dates as annotations. Use `--full` to include annotation and evidence changes.

## Source discovery and coverage

![Nine ATO snapshots and 23 Register editions give continuous coverage from 1 January 2001](../images/coverage.svg)

Use [the historical guide](historical-sources.md) for [29 earlier descriptors](../../sources/history.json) and the original documents for each period. Ordinary `discover` checks the three modern editions for changes. `history-sources` lists all supported periods, and `stage-history` verifies their inputs. `discover --history` also inspects superseded principal series and version windows with no ID. The [recorded inventory](register-history.json) is a metadata snapshot from 30 December 2026. Its `inReviewedSources` flag identifies the 23 directly imported Register publication IDs. The earlier ruling snapshots have separate IDs. Its `start` and `end` fields reproduce Register metadata. For example, the 2025 version starts on 15 September in the listing and the instrument commences on 16 September. An open end in the operator catalogue does not forecast future legislation.

The [Register reuse guide](https://www.legislation.gov.au/help-and-resources/using-the-legislation-register/data-share-and-reuse), [service document](https://api.prod.legislation.gov.au/v1/), [OData metadata](https://api.prod.legislation.gov.au/v1/$metadata) and [Swagger](https://api.prod.legislation.gov.au/swagger/index.html) describe the public interfaces. Run these from the repository root after restore.

```powershell
$cli = 'src/Tools/Building8.ReferenceData.Cli'
dotnet run --project $cli -c Release -- discover
dotnet run --project $cli -c Release -- import --source F2022C00749 --root artifacts/local
```

For local replay, add `--file path/to/document_1.html --downloaded yyyy-MM-dd` to the import, using the actual Australian download date. Review `quality.json` before `promote --release <releaseId>`. Importing alone keeps the selection unchanged. Use a dedicated root for government data.

Discovery uses small, bounded OData queries. The following forms were exercised against `https://api.prod.legislation.gov.au/v1/`. URL-encode the filters. The code requests only the needed fields, sets `$top=50` and advances `$skip` on full pages or continuation hints.

- `Titles?$filter=contains(name,'Effective Life of Depreciating Assets')` returns candidates across series. Validate the principal flag, name and status. An amendment title was marked principal, so the flag alone is insufficient.
- `Versions?$filter=titleId eq 'F2025L01097' or titleId eq 'F2015L00798'` gives publication IDs, status, version intervals, compilation numbers and registration instants. A status transition with no register ID is not a complete edition.
- `Documents?$filter=registerId eq 'F2025L01097'` exposes primary and explanatory documents in multiple formats. Filter to primary EPUBs. The 2022 compilation has original and rectified copies. Use rectification 1. Check `latestRectification` for older compilations too.
- `documents/find(registerId='F2025L01097',type='Primary',format='Epub',uniqueTypeNumber=0,volumeNumber=0,rectificationVersionNumber=0)/OEBPS/document_1/document_1.html` returned the 2025 XHTML. On acquisition the adapter uses the keyed `documents(...)/getzipitems` listing to check the expected part before retrieving the reviewed HTML. All three modern listings had one HTML part.
- `Content` describes keyed site material. An unkeyed collection request returned HTTP 404. It does not supply schedule rows.

The [earlier series](https://www.legislation.gov.au/Series/F2015L00798) gives the historical endpoints. [Section 2 of the replacement](https://www.legislation.gov.au/F2025L01097/asmade/text) and paragraphs 5 and 16 of its [explanatory statement](https://www.legislation.gov.au/F2025L01097/asmade/2025-09-15/es/original/pdf) explain commencement and row-date meaning. The replacement was registered on 15 September 2025 and commenced the following day. The API's version start is 15 September. The scheduled future status change in the API is not evidence that the same rows will remain applicable until that date.

| Edition | Registration | Coverage from | Exclusive end | Column 4 |
|---|---|---|---|---|
| [C07](https://www.legislation.gov.au/F2015L00798/2021-07-01/2021-07-01/text/original/epub/OEBPS/document_1/document_1.html) | 2021-07-14 | 2021-07-01 | 2022-07-01 | dateOfApplication |
| [C08](https://www.legislation.gov.au/F2015L00798/2022-07-01/2022-07-01/text/1/epub/OEBPS/document_1/document_1.html) | 2022-07-26 | 2022-07-01 | 2025-09-16 | dateOfApplication |
| [As made](https://www.legislation.gov.au/F2025L01097/asmade/2025-09-15/text/original/epub/OEBPS/document_1/document_1.html) | 2025-09-15 | 2025-09-16 | Open at verification | lastUpdated |

Queries use `Australia/Sydney` for the Canberra calendar day. Run discovery again before assuming currency. Future replacements with substantially different titles may require a new search phrase. A new publication or changed digest needs a source review, even when the parser already supports its format.

## Parser and publication gates

AngleSharp reads complete UTF-8 HTML without fetching linked resources. The parser finds the schedule headings and inspects physical rows in document order. It separates merged headings, dividers, notes, groups, referrals and numeric records. Leading tab spans and first-line margins determine ancestry. A negative hanging indent offsets the paragraph margin. Context survives physical table continuations. Group colons are removed from paths. The original text remains available through heading evidence and source bytes.

A stable ID is the lowercase SHA-256 of the UTF-8 JSON identity fields in the adapter. It includes dataset, type, table, industry label and sorted string ranges, ordered parents and leaf. Text uses collapsed whitespace, Unicode NFC and invariant uppercase. Position, dates, markers and years are excluded. Punctuation and qualifiers remain significant. A change of scope can therefore appear as an absence plus additions. Suggestions are for manual review. A label-only change can appear as a modification without a numeric difference.

Every physical schedule row receives a ledger entry. Unsupported material, missing logical tables, conflicting duplicate identities, invalid data, unexpected markers and changed baselines block promotion. Notes and blank layout rows are visible in the ledger. For the three modern editions a nonempty digest-bound review can correct indentation only. Each exception records the physical position, reason and expected depth. Review the actual XHTML and read neighbouring group headings before changing one. The descriptor includes a digest of the LF-normalised review file. A document hash change invalidates its exceptions. Older editions use a [per-edition review digest](../decisions/005-historical-editions.md) and [documented exceptions](historical-sources.md#how-the-import-reconstructs-a-period).

The downloader restricts traffic to the reviewed Register origins and the ATO ruling endpoint, rejects redirects and limits connection and response times. It retries a transient HTTP failure once within a bounded delay. Metadata responses are limited to 2 MiB, part listings to 64 KiB and HTML to 32 MiB after decompression. The private cache supports conditional requests when validators exist. The reviewed downloads did not supply ETag or Last-Modified. There is no archive extraction or PDF ingestion. In the modern single-edition workflow missing metadata leads to a pinned-link replay with a blocking descriptor warning. The batch workflow stops on missing metadata. Changed metadata or extra parts require investigation. Keep a single acquisition process and leave at least ten seconds between separate website requests, including separate CLI invocations, per [robots.txt](https://www.legislation.gov.au/robots.txt). The downloader enforces this interval within a process.

## Check the full catalogue

After [local promotion](../development/local.md#7-build-the-full-history), run both suites from the root. They use `artifacts/government` or the absolute directory in `REFERENCE_CATALOGUE`. The compilation audit needs the private originals retained by staging. It uses an independent XML reader for the 20 Register editions from January 2005 through June 2021. It checks parts, physical row counts, fractions, markers, dates and emitted leaf locations. The integration suite tests each coverage boundary, several changes of scope, date-specific amendments and a lookup before 2001.

```powershell
dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release --no-restore -p:VerifyCompilations=true --filter Category=Compilations
dotnet test tests/Building8.ReferenceData.Integration.Tests -c Release --no-restore -p:VerifyHistoricalCatalogue=true --filter Category=OfficialCatalogue
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
```

## Live checks

```powershell
dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release -p:VerifyRegister=true --filter Category=Register
```

The opt-in test writes `artifacts/register-audit.json` and local changed-record files. Set `REGISTER_HTML` to a folder of `<sourceId>.html` files for an offline recheck. Remove the variable for a fresh network test. The test parses the original XHTML independently with XML, counts every row in each schedule, ties each numeric or referral row to its industry and checks hand-chosen leaves at the beginning, middle and end of both schedules. The [recorded run](register-audit.json) includes hashes, source URLs, warnings and comparison counts.

| Edition | Table A rows / lives | Table B rows / lives | Referrals | Blank rows | Reviewed indents |
|---|---:|---:|---:|---:|---:|
| C07 | 9,146 / 6,993 | 492 / 345 | 222 | 1 | 24 |
| C08 | 9,262 / 7,082 | 495 / 348 | 236 | 1 | 1 |
| As made | 9,265 / 7,082 | 495 / 348 | 236 | 4 | 0 |

**What to investigate.** For industry 13510, C07 physical table 63 rows 5–6 show a broad machinery entry at 40/3 years and a sewing-machine leaf. In C08 table 63, row 8 gives 20 years for a specific press. Rows 12–19 show a sewing group with seven children. These are changes of scope. No one-to-one continuity has been assigned. The press remains at 20 in 2025 table 64, row 8. For Table B, search for `Digital LED screens` with `table=B`. Physical table 216 rows 15 and 18 carry 6 and 4 years under different parent paths. All referrals remain text. Candidate renames and splits remain unverified. In each edition pair the one modified stable life ID reflects a capitalisation change, with unchanged years.

## Verify the 2022 change of scope

The [Register API](https://www.legislation.gov.au/help-and-resources/using-the-legislation-register/data-share-and-reuse) provides edition metadata. The adapter extracts the tables and evidence from the corresponding HTML. The Register also supplies [the 2025 PDF](https://www.legislation.gov.au/F2025L01097/asmade/2025-09-15/text/original/pdf). There is no dependency on a PDF converter.

Two examples illustrate why a name alone cannot identify a record across editions.

- **Hat pressing machines, 13510.** [Example 1 in the 2025 explanatory statement](https://www.legislation.gov.au/F2025L01097/asmade/2025-09-15/es/original/pdf) connects the earlier broad category at 40/3 years to the specific 20-year entry from 1 July 2022. The earlier category has a parent in the original table. The later entry stands alone. Preserve both identities.
- **Poker/gaming machines, 92010.** [Schedule 1, items 28 and 30 of the 2022 amendment](https://www.legislation.gov.au/F2022L00823/asmade/2022-06-24/text/original/pdf) replace the 7-year gambling entry with a referral and add a 6-year casino entry. On 30 June 2022, see C07 table 204 row 3. On 1 July, see the referral at C08 table 204 row 3 and the numeric entry at table 205 row 16. The 2025 edition retains 6 years at table 206 row 16. Search for the exact label within the results to avoid the similarly named system hardware.

[Import and approve all three reviewed editions](../development/local.md#6-import-and-serve-an-official-edition) under `artifacts/government`. To use a different location set `REFERENCE_CATALOGUE` to the absolute store path. These opt-in tests start a temporary loopback API and compare the responses to read-only SQLite history. They require no external service or additional download. The final build restores the default offline test selection for subsequent `--no-build` runs.

```powershell
dotnet test tests/Building8.ReferenceData.Integration.Tests -c Release --no-restore -p:VerifyOfficialCatalogue=true --filter Category=OfficialCatalogue
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
```

## Check the early amendments

The [archive checklist](../../sources/early-history.json) pins the original July 2001 instrument and ten amending instruments by URL, hash, commencement and table count. Nine of the amendments cover the period without listed consolidations. The tenth commences on 1 January 2005. The checklist is independent of the [historical import manifest](../../sources/history.json).

After a locked restore, run the opt-in test from the solution root. The live run takes about two minutes. For offline replay, set `REGISTER_ARCHIVE` to an absolute directory containing the matching `<id>.html` files. The test checks all eleven hashes before relying on the corresponding text and never promotes a release. Rebuild normally afterwards.

```powershell
dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release --no-restore -p:VerifyArchive=true --filter Category=Archive
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
```

| Evidence | Original [2001 text](https://www.legislation.gov.au/F2005B01944/asmade/2001-07-01/text/original/epub/OEBPS/document_1/document_1.html) | [Amendment from 1 January 2003](https://www.legislation.gov.au/F2005B01735/asmade/2002-12-05/text/original/epub/OEBPS/document_1/document_1.html) |
|---|---|---|
| Escalators | Table 48 row 7, 50/3 years | Item 7 omits the original value in physical table 11 and inserts 20 years in table 12. |
| Lifts and elevators | Table 55 rows 26–28, electric 50/3 and hydraulic 20 years | Item 8 omits the group in physical table 13 and inserts a broader 30-year entry in table 14. |

These are selected evidence checks. To reconstruct a full edition, verify every insertion, omission, substitution and retrospective amendment against a complete independent schedule. A single amendment contains obsolete **and** replacement rows. Never import it as a snapshot.

## Source notice

The 2001–04 snapshots also derive from the [ATO Legal Database](https://www.ato.gov.au/law/view/document?docid=TXR/TR200018/NAT/ATO/00001&PiT=20001221000001), © Commonwealth of Australia. The [ATO copyright notice](https://www.ato.gov.au/about-ato/using-our-website) generally permits adaptation and distribution without implying ATO or Commonwealth endorsement. Check the [Legal Database exceptions](https://www.ato.gov.au/law/view?fid=helpabout), particularly before sale. See [source-specific terms](redistribution.md) and the [data disclaimer](../../DISCLAIMER.md). The software licence covers the code. The Register terms below concern Register material.

Based on content from the Federal Register of Legislation at 30 December 2026. For the latest information on Australian Government legislation please go to https://www.legislation.gov.au.

See the [Register terms](https://www.legislation.gov.au/terms-of-use) and [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The checks summarise and compare selected published rows. Derived releases extract and normalise tabular values and add evidence and identifiers. Each release supplies a changed-content notice dated from its download. Unchanged original documents stay private. Consult the unchanged-content attribution in the Register terms before redistributing one. Exclude the Commonwealth Coat of Arms, logos and third-party content. Keep any material with unclear rights local.

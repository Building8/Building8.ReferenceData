# An asset register that can explain a historical lookup

Imagine a fictional asset **DEMO-ESC-01**, an escalator. A reviewer wants to know what Table B said on two consecutive days. These dates illustrate the publication boundary. Choosing a relevant date, identifying the asset and determining treatment remain separate decisions.

## Run it locally

Follow [Build the full history](../development/local.md#7-build-the-full-history). Leave the host running on port 5081. In another PowerShell 7 terminal at the solution root, run the [example script](../../samples/asset-register.ps1).

```powershell
$observations = ./samples/asset-register.ps1
$observations | Format-Table Asset, AsOf, SourceId, Years, Locator
$observations[0] | Format-List
```

| Date requested | Source | Physical table and row | Exact years |
|---|---|---|---|
| 31 Dec 2002 | TR200018C4 | 26, 6 | 50/3 |
| 1 Jan 2003 | TR200018C5 | 25, 6 | 20/1 |

Compare the record IDs and release IDs. The same escalator entry has two published values. See [Schedule 1, item 7](https://www.legislation.gov.au/F2005B01735/asmade/2002-12-05/text/original/epub/OEBPS/document_1/document_1.html). The script performs four read-only requests on loopback. It never sends the fictional asset ID. It writes nothing to your register.

## Keep a reproducible observation

```mermaid
sequenceDiagram
    participant R as Asset register
    participant A as Local API
    participant U as Reviewer
    R->>A: Search with table, words and date
    A-->>R: Candidates, coverage and release ID
    R->>U: Show label, parents, industry and source
    U-->>R: Confirm one entry or stop
    R->>A: Read record ID at pinned release
    A-->>R: Exact fraction and row evidence
    R->>R: Append dated observation
```

In an application, store an observation alongside the asset. The example hard-codes the reviewed label and empty parent path for this one item. A real search needs a reviewer, including when the search returns only one candidate.

| Save | Why |
|---|---|
| Local asset key, lookup date and reason | Explain the question asked without sharing an asset register with a lookup service. |
| Dataset, record ID and release ID | Reopen the exact version after corrections. Keep that release available. |
| Table, industry code, parent path, label and markers | Distinguish equipment with the same name in different contexts. |
| Numerator and denominator | Preserve thirds exactly. Round only for display. |
| Source ID, URL, digest, row locator and source date with its kind | Let a reviewer trace the answer. A date printed on a row can precede this edition. |
| Attribution, disclaimer, retrieval and verification dates | Keep the [source notice](../datasets/redistribution.md) beside any quoted value, including in a downstream report. |

To reopen the first observation after the active catalogue changes, use its saved release. The [release history](../architecture/design.md#three-editions-two-values) explains the difference between an edition and an observed interval.

```powershell
$first = $observations[0]
$records = 'http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records'
$again = Invoke-RestMethod "$records/$($first.RecordId)?release=$($first.ReleaseId)"
$again.record.data.lifeYears
$again.record.evidence[0]
```

## When to stop and review

- **The scope changes.** Compare [lifts in 2002](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Lifts&asOf=2002-12-31) with [lifts in 2003](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Lifts&asOf=2003-01-01). Electric and hydraulic entries give way to a broader entry with a different ID. Keep both observations and record the [reason for the change](../datasets/historical-sources.md#what-happened-to-lifts).
- **The industry matters.** [Search Table A for a press in industry 13510](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=A&industry=13510&q=Hat%20pressing%20machines&asOf=2022-07-01). Keep the leading zeroes on other codes. A referral has text, no numeric life.
- **Nothing matches.** An empty page with HTTP 200 means the selected schedule was searched. HTTP 422 for an uncovered date means no approved schedule was available. Follow any `nextCursor` before concluding a search is complete. Never substitute today's life or zero.
- **A release changes.** Keep the earlier observation. Append a reviewed replacement with a reason. A source change alone cannot decide whether to change an existing asset's treatment.

This example retrieves published values. It does not calculate depreciation or set a tax policy.

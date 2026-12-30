# Local operator runbook

Use this guide to approve one edition, verify the result and recover from a failed attempt. For the complete 32-edition import, use [the batch workflow](local.md#7-build-the-full-history). For a first look at the data, start with [the local walkthrough](local.md). To practise a blocked import, build below and jump to the [offline rehearsal](#offline-rehearsal).

Run each block in the same PowerShell 7 terminal from the solution root. Stop at a failed command. Use one operator per catalogue and a local volume with atomic rename. Give the serving account read access only. Keep private source caches and intermediate exports out of Git.

```powershell
dotnet restore Building8.ReferenceData.slnx --locked-mode
dotnet build Building8.ReferenceData.slnx --configuration Release --no-restore
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
$hostDll = 'src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll'
$store = 'artifacts/government'
dotnet $cli --help
```

## How an edition reaches readers

The import checks the files. You decide whether to approve them. Readers see a change only when the operator successfully switches `current.json` to a verified revision.

```mermaid
flowchart TD
    Source["Discover and inspect an edition"] --> Stage["Import to staging"]
    Stage --> Gate{"Quality accepted?"}
    Gate -->|No| Hold["Inspect diagnostics and ledger"]
    Gate -->|Yes| Review["Review source, coverage and evidence"]
    Review --> Check{"Approved and validated?"}
    Check -->|No| Hold
    Check -->|Yes| Promote["Promote the exact release ID"]
    Promote --> Build["Build and verify history and SQLite"]
    Build -->|Pass| Switch["Switch current.json"]
    Build -->|Fail| Stay["Leave the pointer unchanged"]
    Hold --> Stay
```

If this is the first import, a blocked operation leaves the store without an active revision. For an established store, the previous revision stays available. A directory under `releases/` alone cannot tell you what readers see. Check `status` and the selected entries in `releases`. See the [store layout](../architecture/design.md#what-lives-in-the-store) for the purpose of each directory.

## Batch replay and recovery

Use [the complete history walkthrough](local.md#7-build-the-full-history) for a connected run. The plan names each immutable release and its counts. The full plan is issued only after all stages succeed. It records the operator's intended selection and stays in the private catalogue. Review all advisories in the actual quality reports. A plan alone confers no approval.

For a disconnected replay with originals collected on the **same Australian calendar day**, put the unmodified files named by `history-sources` into one directory. Use the actual retrieval date in place of the example date. Preserve any separate receipts privately. Use a live run for different acquisition dates. Keep the two HTML volumes separate, including the `.2.html` suffix. Keep the individual amendment files. Never join them with text tools.

```powershell
dotnet $cli history-sources
$batch = dotnet $cli stage-history --root $store --files artifacts/complete-inputs --downloaded 2026-12-30 | ConvertFrom-Json
if ($LASTEXITCODE -or !$batch.plan) { throw 'Replay incomplete.' }
```

Continue at [inspect the staged results](local.md#inspect-the-staged-results). Record the previous revision with `status` if the store is active. A metadata failure, changed source, missing part, incomplete plan or corrupt release stops the batch. Check the affected ID, network and files, then rerun staging. Already verified identical releases can be reused. A new plan never overwrites an old one. Promotion rechecks the order, metadata, digests and counts, preflights the combined timeline, builds the database once and swaps the active pointer. Repeating a successful promotion is safe. If a corrected release is already selected, use the explicit correction workflow below. Keep unrelated approved releases and previous revisions for rollback.

## Official releases

### 1. Check the source

Review registration, commencement, coverage, rectification and document parts against the [reviewed sources](../../sources/sources.json), [layout decisions](../../sources/review.json) and [audit guide](../datasets/open-depreciation.md). The Register API supplies metadata. Extraction uses the reviewed full HTML document and never follows links inside it. A new instrument, unknown digest or incomplete layout needs explicit review.

```powershell
dotnet $cli discover
```

### 2. Stage a candidate

Leave at least ten seconds between separate Register website requests. The following commands import one edition at a time. To reproduce the 2022 and 2025 boundary checks, repeat steps 2–4 for `F2021C00658`, `F2022C00749` and `F2025L01097`, setting `$source` to the chosen ID each time. Imports can run in any order. Keep `artifacts/government` separate from the synthetic store.

```powershell
$source = 'F2025L01097'
$candidate = dotnet $cli import --root $store --source $source | ConvertFrom-Json
$stageExit = $LASTEXITCODE
$candidate.directory
$candidate.quality | ConvertTo-Json -Depth 6
if ($stageExit -ne 0 -or !$candidate.quality.accepted) { throw 'Import failed or blocked. Inspect the stage before continuing.' }
```

For a previously downloaded reviewed single-file document, add `--file .\path\document_1.html --downloaded yyyy-MM-dd` with its actual Australian download date. The local file still needs the matching source ID, metadata and reviewed digest. A local date has day precision, stored as 00:00 UTC. Keep the actual network receipt privately if known. Recheck the Register before approving a local replay.

### 3. Inspect the evidence and validate the files

Exit code 1 means the command failed. Exit code 2 means the quality checks blocked the stage. For a blocked candidate start with the report and ledger in `$candidate.directory`. Resolve every blocking diagnostic before trying again. For an accepted candidate check all four areas below.

| File | What to check |
|---|---|
| `quality.json` | Read warnings and compare counts with the reviewed document. Investigate unexpected changes. |
| `ledger.ndjson` | Check the classification of headers, groups, numeric entries, referrals and blank rows against the original layout. |
| `records.ndjson` | Sample both tables at the beginning, middle and end. Check exact fractions, headings, parent paths, date meanings and evidence locators. |
| `NOTICE.txt` | Verify the download date, source, changes and attribution against the [source-specific terms](../datasets/redistribution.md). Preserve the current [disclaimer](../../DISCLAIMER.md) with any older release. Keep uncertain content local. |

```powershell
if (!$candidate.quality.accepted -or !$candidate.releaseId) { throw 'No accepted candidate.' }
$id = $candidate.releaseId
dotnet $cli validate --root $store --release $id
if ($LASTEXITCODE) { throw 'Integrity check failed' }
```

### 4. Approve locally

Run this block only after review and successful validation. Record the prior revision so that you can restore it later. The first promotion creates `current.json`. Promoting an already selected release returns the existing revision.

```powershell
$previous = $null
if (Test-Path "$store/current.json") {
    $previous = Get-Content -Raw "$store/current.json" | ConvertFrom-Json
    Write-Host "Rollback revision $previous"
}
$promotion = dotnet $cli promote --root $store --release $id | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Promotion failed. Check the active revision.' }
$active = dotnet $cli status --root $store | ConvertFrom-Json
if ($LASTEXITCODE -or $active.id -ne $promotion.revision) { throw 'Unexpected active revision.' }
$active.database
```

### 5. Confirm coverage and serve

Check which editions readers can actually use. The CLI reads the catalogue directly, even with the server stopped.

```powershell
$published = dotnet $cli releases --root $store | ConvertFrom-Json
$published.coverage | Format-Table sourceId, from, toExclusive, stale
dotnet $cli search --root $store --q 'Digital LED screens' --filter table=B --release $id
```

For the following boundary check, first confirm you have both `F2022C00749` and `F2025L01097` in the coverage list.

```powershell
dotnet $cli search --root $store --asOf 2025-09-15 --q 'Hat pressing machines' --filter industry=13510
dotnet $cli search --root $store --asOf 2025-09-16 --q 'Hat pressing machines' --filter industry=13510
```

Expect `F2022C00749` on 15 September and `F2025L01097` on 16 September. Compare the returned source IDs even when the numeric value stays the same. The adapter uses the calendar in `Australia/Sydney`. A full release ID pins one extraction. A source ID follows the preferred build after corrections.

An uncovered date returns HTTP 422 through REST. A row's date column does not extend the edition's coverage. For example, if your earliest approved edition starts in 2021, a request for 2003 remains uncovered even if one row mentions 2003. See [how history is built](../architecture/design.md#three-editions-two-values).

Start the local server with `dotnet $hostDll --root $store`. Open [health](http://127.0.0.1:5080/health), [readiness](http://127.0.0.1:5080/ready) and [the dataset details](http://127.0.0.1:5080/v1/datasets/au.ato.effective-life). Look for `ready: true` and the same coverage as above. Press **Ctrl+C** to stop.

## Recover, correct and retain

| Symptom | First action |
|---|---|
| Import or promotion interrupted | Read `current.json` and `status`. Inspect `staging/`. Re-run the stage and validate it. If the interruption left a verified candidate outside the active catalogue, retry promotion by its full release ID. |
| Wrong selection activated | Save the current revision ID for a forward switch. If you recorded an earlier revision, `dotnet $cli rollback --root $store --revision $previous` verifies that revision and restores its selection. |
| SQLite database missing or damaged | Run `dotnet $cli reindex --root $store`. This rebuilds from the current pointer, catalogue descriptor and matching release directories. It needs no original source download. |
| Immutable export corrupted | Restore the exact verified bytes from a trusted backup or roll back to a healthy revision. Never edit the manifest to match damaged bytes. |
| Selection past the [configured verification window](../hosting/host.md#shared-catalogue-settings) of up to 30 local calendar days | Production lookups require an explicit date or release. Run `dotnet $cli reverify --root $store --release $id` for the affected selected release. Matching metadata and bytes allow a fresh approval revision. Changed sources need a new import and review. |

### Correct an extraction

For a parser fix, update the adapter version, preserve the original bytes and stage with `--supersedes <selected-release-id> --reason "Corrected heading scope"`. Keep the source ID and start unchanged. Validate, compare the staged files and approve separately. The older build remains available by release ID. A comparison between builds of one edition marks a correction.

Optional `--mappings path.json` accepts an array of objects containing `sourceSha256`, `originalId`, `reviewedId` and `reason`. Use version-controlled one-to-one decisions only. A changed digest, missing row, duplicated input mapping or resulting identity collision blocks the stage. Splits and mergers stay unmatched, with suggestions for review. Preserve the reviewed mapping when reproducing an extraction.

### Keep recovery possible

Back up approved release directories, catalogue descriptors, approval evidence, private sources and mappings. Retain complete old revisions while readers or cursors might still use them. There is no automatic garbage collection. Check for references across every retained catalogue before removing abandoned work. Restrict access to private cache and staging folders.

## Offline rehearsal

The rehearsal uses only synthetic fixtures. It creates a separate local catalogue and fresh output directories each time. The final import deliberately omits a required table.

```powershell
$trial = "artifacts/rehearsal-$([guid]::NewGuid().ToString('N'))"
$sample = "$trial/store"
$demo = dotnet $cli demo --root $sample | ConvertFrom-Json
if ($LASTEXITCODE) { throw 'Could not load the demo.' }
$demo.database
dotnet $cli search --sample --root $sample --dataset sample.branches --filter weeklyHours=35
dotnet $cli compare --sample --root $sample --from SIM-1 --to SIM-2 --out "$trial/comparison"
dotnet $cli export --sample --root $sample --release SIM-2 --q Fixed --out "$trial/filtered"
$blocked = dotnet $cli import --sample --root $sample --source SIM-4 --from 2026-07-01 --file tests/Fixtures/fixtures/ato/SIM-4.html | ConvertFrom-Json
$blockedExit = $LASTEXITCODE
$after = dotnet $cli status --sample --root $sample | ConvertFrom-Json
if ($blockedExit -ne 2 -or $blocked.quality.accepted -ne $false -or $after.id -ne $demo.revision) {
    throw 'Expected a blocked stage and the original revision.'
}
$blocked.quality.diagnostics | Format-Table
Write-Host "SIM-4 blocked. Active revision unchanged at $($after.id)"
```

Expect a missing Table B diagnostic and an unchanged revision. The partial snapshot cannot close an observation. Inspect `$trial/comparison` for `comparison.json` and `increment.json` with base and target IDs. See [the replay contract](../architecture/design.md#comparison-and-replay) and [acceptance tests](../../tests/Building8.ReferenceData.Engine.Tests/AcceptanceTests.cs). Export directories must be new or empty. Omit filters for all rows.

When no explicit root is supplied, `--sample` uses `artifacts/demo` and production commands use `artifacts/local`. The official walkthrough above explicitly selects `artifacts/government`.

## Hosting

See [local and protected host settings](../hosting/host.md) and the [Azure operator example](../hosting/azure.md). Offline smoke checks never upload data. Blob writes require the operator image, managed identity, immutable artifacts and an explicit pointer precondition. No deployment is part of the quickstart.

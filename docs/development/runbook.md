# Local operator runbook

Run these PowerShell examples from the solution root. Use a single operator per catalogue. Store the catalogue on a local volume with atomic rename and give the serving account read access only. Keep private source caches and intermediate exports out of Git.

```powershell
dotnet restore Building8.ReferenceData.slnx --locked-mode
dotnet build Building8.ReferenceData.slnx --configuration Release --no-restore
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
$hostDll = 'src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll'
$store = 'artifacts/government'
dotnet $cli --help
```

## Official releases

1. Discover all relevant versions. Review registration, commencement, coverage, rectification and document parts. See [reviewed sources](../../sources/sources.json), [layout decisions](../../sources/review.json) and the [audit guide](../datasets/open-depreciation.md). A new instrument, unknown digest or incomplete layout needs explicit review. The extractor accepts a reviewed complete HTML document. It never follows links in document content.
2. Stage one candidate. No activation happens here. For an initial full historical catalogue repeat the sequence below with `F2021C00658`, `F2022C00749` and `F2025L01097`. Leave at least ten seconds between separate Register website requests. Backfill works in any order.

```powershell
dotnet $cli discover
$source = 'F2025L01097'
$candidate = dotnet $cli import --root $store --source $source | ConvertFrom-Json
$candidate.quality | ConvertTo-Json -Depth 6
```

For a previously downloaded reviewed document, add `--file .\path\document_1.html --downloaded yyyy-MM-dd` with its actual Australian download date. The local file still needs the matching source ID, metadata and reviewed digest. A local date has day precision, stored as 00:00 UTC. Keep the actual network receipt privately if known. Recheck the Register before approving a local replay.

3. Inspect `$candidate.directory`. Review `quality.json` and `ledger.ndjson`, exact numeric pairs, date headings, scope and samples at the beginning, middle and end of each table. Check `NOTICE.txt` against [Register terms](https://www.legislation.gov.au/terms-of-use). Keep uncertain content local. All diagnostics marked blocking require a fix. Exit code 2 means a blocked stage, 1 means a command failure. Neither can advance the pointer.
4. Verify the candidate. Only after review, explicitly promote it. The first promotion creates `current.json`. The prior pointer value, if any, is a rollback target.

```powershell
if (!$candidate.quality.accepted) { throw 'Review blocked input' }
$id = $candidate.releaseId
dotnet $cli validate --root $store --release $id
if ($LASTEXITCODE) { throw 'Integrity check failed' }
if (Test-Path "$store/current.json") { $previous = Get-Content -Raw "$store/current.json" | ConvertFrom-Json }
dotnet $cli promote --root $store --release $id
dotnet $cli status --root $store
dotnet $cli search --root $store --q 'Digital LED screens' --filter table=B --release F2025L01097
```

5. Use `dotnet $hostDll --root $store` to serve that catalogue on loopback. Check `/health` and `/ready`. The local CLI can also query files directly. For the 2025 boundary, after approving both C08 and its replacement, run the following.

```powershell
dotnet $cli search --root $store --asOf 2025-09-15 --q 'Hat pressing machines' --filter industry=13510
dotnet $cli search --root $store --asOf 2025-09-16 --q 'Hat pressing machines' --filter industry=13510
```

These produced C08 and the 2025 as-made text respectively. The adapter uses the Australian eastern calendar in `Australia/Sydney`. A pinned release ID always identifies one extraction. A source ID is a convenience alias for the preferred build and may change with a correction. Unknown coverage returns a separate error. After 30 days a stale production selection requires an explicit release or date. Use `dotnet $cli reverify --root $store --release $id` to recheck publisher metadata and content online. It creates a new approval revision only if the selected publication still matches. A change requires review and a fresh import.

### Recover, correct and retain

- For a failed run, read `current.json` and `status` first. Check `staging/` for a report or partial operation. Re-run the same stage and validate it. If an interruption left a verified but unselected release, retry promotion by its full ID. The old revision remains readable.
- `dotnet $cli rollback --root $store --revision $previous` verifies the earlier revision and restores its selection. Save the later revision ID for a forward switch. Keep complete revision directories while readers and cursors might still use them.
- For a missing or damaged SQLite file run `dotnet $cli reindex --root $store`. This requires the current pointer, catalogue descriptor and matching release directories. Neither source bytes nor an existing database is needed. For a corrupted immutable export restore the exact verified bytes from a trusted backup, or roll back to a healthy revision. Never repair a checksum by editing the manifest.
- For a parser fix, update the adapter version, preserve the original bytes and stage with `--supersedes <selected-release-id> --reason "Corrected heading scope"`. Keep source ID and start unchanged. Validate, compare the staged files and approve separately. The older build remains pinned. Comparing builds of one edition marks a correction.
- Optional `--mappings path.json` accepts an array of objects containing `sourceSha256`, `originalId`, `reviewedId` and `reason`. Use version-controlled one-to-one decisions only. A changed digest, missing row, duplicated input mapping or resulting identity collision blocks the stage. Splits and mergers stay unmatched, with suggestions for review. Preserve the reviewed mapping when reproducing an extraction.
- Back up approved release directories, catalogue descriptors, approval evidence, private sources and mappings. Retain old releases for historical consumers. There is no automatic garbage collection. Inspect for references across every retained catalogue before removing abandoned work. Restrict access to private cache and staging folders.

## Offline rehearsal

```powershell
$demo = dotnet $cli demo --root artifacts/demo | ConvertFrom-Json
$demo.database
dotnet $cli search --sample --dataset sample.branches --filter weeklyHours=35
dotnet $cli compare --sample --from SIM-1 --to SIM-2 --out artifacts/comparison-1
dotnet $cli export --sample --release SIM-2 --q Fixed --out artifacts/filtered-1
dotnet $cli import --sample --source SIM-4 --from 2026-07-01 --file tests/Fixtures/fixtures/ato/SIM-4.html
```

Choose new or empty export directories. Omit filters for all rows. Comparisons include `comparison.json` and `increment.json` with base and target IDs. See [the replay contract](../architecture/design.md) and [tests](../../tests/Building8.ReferenceData.Engine.Tests/AcceptanceTests.cs). The final command deliberately exits 2. Confirm the active revision still equals `$demo.revision`. The partial snapshot cannot close an observation. Demo shortcuts default to `artifacts/demo` with `--sample`. Production commands default to `artifacts/local` when no explicit root is supplied.

## Hosting

See [local and protected host settings](../hosting/host.md) and the [Azure operator example](../hosting/azure.md). Offline smoke checks never upload data. Blob writes require the operator image, managed identity, immutable artifacts and an explicit pointer precondition. No deployment is part of the quickstart.

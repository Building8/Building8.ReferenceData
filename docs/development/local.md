# Run locally from scratch

You can go from a fresh copy of this repository to a working API and a spreadsheet using two terminals. The demo uses invented data. It needs no database installation, cloud account, credentials or AI client. Stop after section 4 if you only want to explore it.

## 1. Open the right folder

If you already have a copy, skip the download. Otherwise, sign in to [the repository](https://github.com/Building8/Building8.ReferenceData) with an account that has access. Choose **Code → Download ZIP** and extract it, or use Git in the folder where you keep your projects.

```sh
git clone https://github.com/Building8/Building8.ReferenceData.git
cd Building8.ReferenceData
```

Open the folder containing `Building8.ReferenceData.slnx`. On Windows, right-click an empty area in that folder and select **Open in Terminal**. On macOS or Linux, open a terminal and use `cd` to enter that folder. Run `ls`. Look for `demo.ps1`, `demo.sh` and the solution file together. Use this folder for every terminal below.

Choose one setup.

- **Windows** — Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and [PowerShell 7](https://learn.microsoft.com/powershell/scripting/install/installing-powershell-on-windows) (7.3 or newer for the verification scripts). Reopen your terminal, run `pwsh` and then `dotnet --version`. Expect `10.0.xxx`. A runtime alone cannot build the solution.
- **macOS or Linux** — Install the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Check `dotnet --version` in this directory. The demo uses the standard `sh` shell. The [PowerShell](https://learn.microsoft.com/powershell/scripting/install/installing-powershell) examples below also work with `pwsh` on these systems.
- **Docker only** — Start [Docker with Compose](https://docs.docker.com/compose/install/) and check `docker compose version`. Use Linux containers. Sections 2–4 work without the SDK.

The first run needs internet access for packages or container images. The sample records come from the repository.

## 2. Start the demo in terminal 1

Run **one** command. Keep this terminal open while you use the service.

| Setup | Command |
|---|---|
| Windows | `pwsh -File ./demo.ps1` |
| macOS or Linux | `sh demo.sh` |
| Docker | `docker compose up --build` |

The scripts restore missing dependencies, build in Release mode, load the fixtures and start the server. With Docker the operator finishes with exit code 0 before the host starts. When [readiness](http://127.0.0.1:5080/ready) shows `"ready":true`, open [the catalogue](http://127.0.0.1:5080/v1/datasets). Look for `sample.effective-life` and `sample.branches`. The server listens on your own machine.

### Optional custom port and data folder

Stop the first demo with **Ctrl+C** before starting another. Both scripts read `REFERENCE_PORT` and `REFERENCE_DEMO_ROOT`. A relative folder starts at the repository root. Here is how to use port 5082 and a separate folder for this run.

```powershell
pwsh -File ./demo.ps1 -Port 5082 -Root 'artifacts/second demo'
```

```sh
REFERENCE_PORT=5082 REFERENCE_DEMO_ROOT='artifacts/second demo' sh demo.sh
```

PowerShell arguments take precedence over the environment. Open [readiness on port 5082](http://127.0.0.1:5082/ready) and use 5082 in place of 5080 for the examples below. For Docker, set `REFERENCE_PORT` in the launching shell and keep using `docker compose up --build`. Compose stores its data in a named volume. The [configuration reference](../hosting/host.md#configuration) covers all overrides, including the separate production root.

To save Docker preferences across terminals, copy [`.env.example`](../../.env.example) to `.env` beside `compose.yaml` if you do not already have one. Edit the local copy, run `docker compose config` to inspect the resolved settings, then start Compose. A shell variable takes precedence over the corresponding file entry. Git ignores `.env`. Keep credentials out of both files.

## 3. Look up a record and see what changed

Open [Fixed](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2) in your browser. Look for `lifeYears`. The numerator 40 and denominator 3 preserve the exact fraction. The first evidence locator points to physical table 1, row 5. [Branch 0011](http://127.0.0.1:5080/v1/datasets/sample.branches/records?branchCode=0011) should read **Central, East**.

In terminal 2, start `pwsh` and run the following blocks in order. Keep this session open so it remembers the variables.

```powershell
$base = 'http://127.0.0.1:5080'
Invoke-RestMethod "$base/health" | Format-List
Invoke-RestMethod "$base/ready" | Format-List
$dataset = "$base/v1/datasets/sample.effective-life"
$fixed = Invoke-RestMethod "$dataset/records?q=Fixed&release=SIM-2"
$fixed.records[0].data.lifeYears
$fixed.records[0].evidence[0].locator
```

Now use a search result to find the history of the Portable bench in industry `01113`.

```powershell
$bench = Invoke-RestMethod "$dataset/records?q=Portable&industry=01113"
$recordId = $bench.records[0].id
$periods = (Invoke-RestMethod "$dataset/records/$recordId/history").history
$periods | Select-Object observedFrom, observedToExclusive,
    @{Name='Years'; Expression={$_.record.data.lifeYears.numerator / $_.record.data.lifeYears.denominator}}
```

Expect 10 years from 1 July 2021 and 8 years from 1 July 2022. The end date is exclusive. Two editions support the second value. [Compare the first two editions](http://127.0.0.1:5080/v1/datasets/sample.effective-life/changes?from=SIM-1&to=SIM-2) to see each changed record.

If you prefer a POSIX shell, use these commands instead.

```sh
base=http://127.0.0.1:5080
curl -fsS "$base/ready"
curl -fsS "$base/v1/datasets/sample.effective-life/records?q=Portable&industry=01113"
curl -fsS "$base/v1/datasets/sample.effective-life/changes?from=SIM-1&to=SIM-2"
```

See [OpenAPI](http://127.0.0.1:5080/openapi/v1.json) for all routes or [the host guide](../hosting/host.md) for matching MCP calls over HTTP and local stdio. The Streamable HTTP endpoint is `http://127.0.0.1:5080/mcp`. It expects an MCP client.

## 4. Save a spreadsheet and stop the server

Use the PowerShell session from step 3 to download the **whole** SIM-2 spreadsheet, including the Fixed row. The release ID pins the exact edition and build. This also works with Docker.

```powershell
$id = $fixed.releaseId
New-Item -ItemType Directory -Path artifacts -Force | Out-Null
Invoke-WebRequest "$dataset/releases/$id/files/effective-life.excel.csv" -OutFile artifacts/SIM-2.csv
Get-Item artifacts/SIM-2.csv
```

Alternatively open [the release list](http://127.0.0.1:5080/v1/datasets/sample.effective-life/releases) and copy the relative URL for `effective-life.excel.csv`. Append it to `http://127.0.0.1:5080` in your browser to download the file. In Excel choose **Data → From Text/CSV**, pick UTF-8, choose **Transform Data** and set code, ID and date columns to **Text** before loading. Keep leading zeroes. For the original values use `records.ndjson`, one JSON record per line. The spreadsheet version protects against formula-like text.

Press **Ctrl+C** in terminal 1. Docker users can now run `docker compose down` to remove the containers and retain the named volume. Run the same startup command to return later. The .NET scripts keep data in `artifacts/demo` by default. Docker keeps its own copy in a volume.

## 5. Build, test and use the CLI

These steps need the SDK. Stop the demo first. In a PowerShell 7 terminal at the solution root run each command separately and stop if it fails.

```powershell
dotnet restore Building8.ReferenceData.slnx --locked-mode
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
dotnet test Building8.ReferenceData.slnx -c Release --no-build
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
$hostDll = 'src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll'
dotnet $cli --help
```

Expect a successful build and four passing test projects. The default tests exercise local listeners and use no government website. To create the demo without starting a server, inspect its active database and read a record directly, run the following.

```powershell
dotnet $cli demo
(dotnet $cli status --sample | ConvertFrom-Json).database
dotnet $cli search --sample --q Fixed --release SIM-2
```

Open the printed `catalogue.sqlite` path read-only and try the [SQLite queries](sqlite.md). Look in `artifacts/demo/releases/<releaseId>/` for exports and checksums if using the default folder. To serve this existing store again use `dotnet $hostDll --sample` and press **Ctrl+C** when finished. To use a custom root, set `REFERENCE_DEMO_ROOT` in the terminal running these commands or supply the same `--root` to each one. [AGENTS.md](../../AGENTS.md) also gives the package and clean-checkout tests.

## 6. Import and serve an official edition

For every edition from January 2001 onward, **skip to [step 7](#7-build-the-full-history)**. This shorter route installs a single official edition. `dotnet $cli discover --history` inventories the Register, including missing compilations. It leaves the local store untouched.

This optional part contacts the Federal Register of Legislation and writes to a separate **local** store. The reviewed inputs are HTML editions. No official catalogue ships in the checkout. Use the same PowerShell session as step 5 or repeat the two DLL assignments. Omit `--sample` throughout.

**Discover and stage.** Check discovery against the [reviewed sources](../../sources/sources.json). Stop if the coverage, source or parts have changed. Leave at least ten seconds between separate Register website requests.

```powershell
$store = 'artifacts/government'
dotnet $cli discover
```

```powershell
$source = 'F2025L01097'
$candidate = dotnet $cli import --root $store --source $source | ConvertFrom-Json
$exitCode = $LASTEXITCODE
$candidate.quality | ConvertTo-Json -Depth 6
if ($exitCode -ne 0 -or !$candidate.quality.accepted) { throw 'Stage failed or blocked. See the runbook.' }
Get-ChildItem $candidate.directory
Get-Content (Join-Path $candidate.directory 'NOTICE.txt')
```

**Review before approval.** Inspect the quality report, row ledger, samples, coverage and source notice using the [audit guide](../datasets/open-depreciation.md) and [operator checklist](runbook.md). An accepted stage alone does not change which release readers see. If satisfied, validate and activate the release locally.

```powershell
$id = $candidate.releaseId
if (!$candidate.quality.accepted -or !$id) { throw 'No accepted candidate.' }
dotnet $cli validate --root $store --release $id
if ($LASTEXITCODE) { throw 'Integrity check failed.' }
dotnet $cli promote --root $store --release $id
if ($LASTEXITCODE) { throw 'Promotion failed.' }
(dotnet $cli status --root $store | ConvertFrom-Json).database
dotnet $cli search --root $store --q 'Hat pressing machines' --filter industry=13510 --asOf 2025-09-16
```

Expect a 20-year entry in the 2025 edition. To follow the 2022 change, repeat the stage, review and activation with `$source = 'F2021C00658'` and then `$source = 'F2022C00749'`. Run each block for one source at a time, changing the assignment at the top of the staging block. You can add the earlier editions after the later one.

**Serve the approved data.** Run this in the same terminal.

```powershell
dotnet $hostDll --root $store --urls http://127.0.0.1:5081
```

Open [the 2025 press entry](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?industry=13510&q=Hat%20pressing%20machines&asOf=2025-09-16). With all three editions, compare the poker/gaming machine entries on [30 June 2022](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=A&industry=92010&q=Poker%2Fgaming&asOf=2022-06-30) and [1 July 2022](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=A&industry=92010&q=Poker%2Fgaming&asOf=2022-07-01). Check both the industry and the exact label. The [historical check](../datasets/open-depreciation.md#verify-the-2022-change-of-scope) explains the referral and how to test the API against SQLite. Press **Ctrl+C** to stop.

## 7. Build the full history

Use **PowerShell 7** at the solution root after [step 5](#5-build-test-and-use-the-cli). Skip the single-edition exercise or use the same official store if you already did it. Stop the local host first. This downloads 49 distinct public HTML documents from the ATO and the Federal Register, some used in multiple periods. Allow about 10–20 minutes, several GB of local disk and a stable connection. The downloader spaces out website requests. Keep one importer running at a time.

### Stage all editions

```powershell
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
$hostDll = 'src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll'
$store = 'artifacts/government'
dotnet $cli history-sources | ConvertFrom-Json | ForEach-Object { $_ } |
    Format-Table sourceId, from, toExclusive, files
$batch = dotnet $cli stage-history --root $store | ConvertFrom-Json
if ($LASTEXITCODE -or !$batch.plan -or $batch.editions.Count -ne 32) { throw 'Incomplete stage. Do not promote.' }
$batch.plan
$batch.editions | Format-Table sourceId, counts, advisories
```

Expect progress from `[1/32]` to `[32/32]`. Save the printed plan path. To resume in another terminal set `$plan` to that exact path and repeat the first three assignments above. If the check fails, use the [runbook](runbook.md#batch-replay-and-recovery). Never substitute a missing volume, change a hash to silence an error or promote a partial plan.

### Inspect the staged results

Read the [history and source decisions](../datasets/historical-sources.md#how-the-import-reconstructs-a-period). The first edition has 982 lives, the last 7,430. The reports identify referrals, printed anomalies and layout decisions. Check the notices and ledger before approval. Already approved entries live under `releases`. Compare the [recorded release IDs](../datasets/history-audit.json) before you promote. A local revision ID can differ because it also reflects approval times.

```powershell
$plan = $batch.plan
$entries = Get-Content -Raw -LiteralPath $plan | ConvertFrom-Json
$expected = (Get-Content -Raw docs/datasets/history-audit.json | ConvertFrom-Json).editions
if (Compare-Object $expected $entries -Property sourceId, releaseId -SyncWindow 0) {
    throw 'The plan differs from the recorded review. Inspect the source and release IDs.'
}
foreach ($entry in $entries) {
    $id = $entry.releaseId
    $folder = Join-Path $store "staging/$id"
    if (!(Test-Path $folder)) { $folder = Join-Path $store "releases/$id" }
    $quality = Get-Content -Raw "$folder/quality.json" | ConvertFrom-Json
    if (!$quality.accepted) { throw "Blocked $id" }
    $entry.sourceId
    $quality.diagnostics | Format-Table code, message -Wrap
    if ($entry.sourceId -eq 'TR200018C5') {
        Get-Content "$folder/NOTICE.txt"
        Get-Content "$folder/ledger.ndjson" | Select-String 'Escalators'
    }
}
```

### Approve and verify

When satisfied with the review, activate the exact plan. A successful operation prints a revision ID and `editions` equal to 32. The old catalogue stays active until validation and indexing finish. Run the optional local integration checks with the server stopped. They start their own temporary listener.

```powershell
dotnet $cli promote-history --root $store --plan $plan
if ($LASTEXITCODE) { throw 'Activation failed. Check status and the runbook.' }
(dotnet $cli status --root $store | ConvertFrom-Json).database
$env:REFERENCE_CATALOGUE = (Resolve-Path $store).Path
dotnet test tests/Building8.ReferenceData.Integration.Tests -c Release --no-restore -p:VerifyHistoricalCatalogue=true --filter Category=OfficialCatalogue
if ($LASTEXITCODE) { throw 'Historical checks failed.' }
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
dotnet $hostDll --root $store --urls http://127.0.0.1:5081
```

Visit [31 December 2002](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Escalators&asOf=2002-12-31) and [1 January 2003](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Escalators&asOf=2003-01-01). Expect `50/3` then `20/1` years for the same escalator record. In terminal 2 run the [asset register example](../examples/asset-register.md). Press **Ctrl+C** in terminal 1 to stop. On later visits only the three assignments and the `dotnet $hostDll` command are needed.

## When something goes wrong

| Symptom | Next step |
|---|---|
| Cannot find the solution or script | Run `ls` and return to the folder containing the solution. Reopen `pwsh` if needed and repeat the DLL assignments. |
| SDK missing or incompatible | Run `dotnet --list-sdks`. Install a stable 10.0 SDK and reopen your terminal. |
| Package restore or build failed | Check access to NuGet, stop any running demo, then retry section 5. Keep the lock files. |
| Port in use | Try `pwsh -File ./demo.ps1 -Port 5082` or `REFERENCE_PORT=5082 sh demo.sh`. For Compose set `REFERENCE_PORT` in your shell before starting. Change 5080 to 5082 in every demo URL. |
| Connection refused | Check that terminal 1 is still running and that the port matches. With Compose use `docker compose logs`. |
| Readiness returns 503 | Check the store path, demo flag and active revision. Run `status` with the matching root. For the demo rerun step 2. For real data follow [recovery](runbook.md#recover-correct-and-retain). |
| No record, 404 or 422 | Check the dataset, code, parent and coverage dates. Use a known release or a covered date, one at a time. Import missing editions separately. |
| A selection is stale or an import is blocked | Follow [reverification and recovery](runbook.md). Leave the previous selection intact until the new input passes review. |

# Building8.ReferenceData

[![Verify build and tests](https://github.com/Building8/Building8.ReferenceData/actions/workflows/verify.yml/badge.svg?branch=main&event=push)](https://github.com/Building8/Building8.ReferenceData/actions/workflows/verify.yml)
[![Nightly build](https://github.com/Building8/Building8.ReferenceData/actions/workflows/nightly.yml/badge.svg?branch=main)](https://github.com/Building8/Building8.ReferenceData/actions/workflows/nightly.yml)
[![Source version v0.1.0](docs/images/source-version.svg)](Directory.Build.props)
[![Target .NET 10](docs/images/runtime.svg)](global.json)
[![Code licence Apache-2.0](docs/images/licence.svg)](LICENSE)

**Look up a published value, see when it changed and trace it to the original row.** Building8.ReferenceData turns published schedules into versioned SQLite databases, CSV files and JSON records. One .NET 10 query service powers the CLI, REST API and seven Model Context Protocol tools.

[Run the demo](#run-your-first-query) · [Check historical coverage](#how-far-back-can-i-search) · [Try an asset register](docs/examples/asset-register.md) · [Read the architecture](docs/architecture/design.md) · [Review the evidence](docs/datasets/open-depreciation.md) · [Contribute](CONTRIBUTING.md)

> **[Data disclaimer](DISCLAIMER.md)** · Each release is an unofficial snapshot. Sources and extractions can contain errors or become outdated. The data comes without warranty to the extent permitted by law. Check the original before relying on a value. This service provides no tax, legal or financial advice.

![In the synthetic demo, Fixed at table 1 row 5 becomes an exact 40/3 years with a trace back to the source.](docs/images/trace.svg)

**OpenDepreciation** is the first dataset. It preserves Australian effective-life schedules, including the headings that distinguish similarly named items. The full import covers **32 editions from 1 January 2001**. It keeps exact fractions, changes of scope and the evidence behind each answer. This is unofficial reference data. A building's age alone cannot establish the applicable schedule or tax treatment.

## Run your first query

Start in the directory containing `Building8.ReferenceData.slnx`. Pick **one** of these paths. See [Run locally from scratch](docs/development/local.md) for installation, step-by-step checks, using the files, switching to official data and troubleshooting.

| Environment | Run this in terminal 1 |
|---|---|
| Windows, [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) and PowerShell 7 | `pwsh -File ./demo.ps1` |
| macOS or Linux and .NET 10 SDK | `sh demo.sh` |
| Docker with Compose | `docker compose up --build` |

The first run downloads dependencies. The .NET scripts restore locked packages when needed and build two **synthetic** datasets. The Docker importer runs without a network and the server mounts its catalogue read-only. No credentials, external database or AI service are required.

Leave terminal 1 running. Open [the dataset list](http://127.0.0.1:5080/v1/datasets) and [the Fixed example](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2) in your browser. Expect two datasets and one Fixed record with a numerator of 40 and denominator of 3.

In a second terminal, query the running server with PowerShell.

```powershell
$result = Invoke-RestMethod 'http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2'
$result.records[0].data.lifeYears
```

Or use curl from any terminal.

```sh
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2"
```

Press **Ctrl+C** in terminal 1 to stop the demo. For Docker, also run `docker compose down` to remove the containers and keep the data volume. If you ran the .NET demo, the local CLI can now read the generated files without the server.

```sh
dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build -- search --sample --q Fixed --release SIM-2
```

## How far back can I search?

The public Register API lists editions and document formats. The importer reads the actual HTML tables. An operator checks completeness, evidence and commencement dates before approving a release. A date on an individual row can predate the entire approved catalogue.

![32 consecutive editions from January 2001. Nine dated ATO schedules with supporting legislation and 23 Register editions.](docs/images/coverage.svg)

**What changed overnight?** In Table B on 31 December 2002 an escalator had a published life of **16⅔ years**. On 1 January 2003 the same entry changed to **20 years**. The lift entries changed differently. Two earlier entries gave way to a single broader one. [Follow the amendment](docs/datasets/historical-sources.md#what-happened-to-lifts) or [run the asset register example](docs/examples/asset-register.md) to see what to save for a repeatable lookup.

| When you need… | Start here |
|---|---|
| A record for a covered day | [Import the reviewed editions](docs/development/local.md#7-build-the-full-history), then inspect `coverage` at `GET /v1/datasets/au.ato.effective-life` and use `asOf=YYYY-MM-DD`. |
| A value for a building asset in 2002 | After the [full import](docs/development/local.md#7-build-the-full-history), [look up the old lift group](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Lifts&asOf=2002-12-31). Earlier than 2001 or outside installed coverage, expect **HTTP 422**. |
| The same answer after a correction | Save the response's `releaseId` and record ID. [Pin the release](docs/hosting/host.md#choosing-releases-and-pages) on the next request. |

The [Register inventory](docs/datasets/register-history.json) lists 31 version windows. Seven in 2002–04 have no compilation ID. For 2001–04 the importer uses dated ATO tables and separately published legislation. The [historical guide](docs/datasets/historical-sources.md) explains how the printed PDFs helped cross-check those tables. The repository ships source links, hashes and extraction rules. The official data stays in your local catalogue.

To refresh the inventory after building, run this metadata-only command. It cannot activate a release.

```sh
dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build -- discover --history
```

## Explore the interfaces

### REST and MCP

While the server is running, read [the OpenAPI document](http://127.0.0.1:5080/openapi/v1.json) or connect an MCP client to `http://127.0.0.1:5080/mcp` using Streamable HTTP. Use these `tools/call` parameters with an initialized MCP client.

```json
{"name":"search_records","arguments":{"dataset":"sample.effective-life","q":"Fixed","release":"SIM-2"}}
```

The matching record has this shape, abridged to show the exact fraction and primary evidence.

```json
{
  "dataset": "sample.effective-life",
  "recordType": "effectiveLife",
  "schemaVersion": 1,
  "id": "1675a34fb75d2c26cdc52fa252f553d0b7847ab0abb44793aa4cc57f7d90a254",
  "label": "Fixed",
  "data": {
    "table": "A",
    "path": ["Finishing benches"],
    "lifeYears": {"numerator": 40, "denominator": 3},
    "markers": ["*", "#"]
  },
  "evidence": [{"sourceId": "SIM-2", "locator": {"tableIndex": 1, "rowIndex": 5}}]
}
```

### Take the files with you

The .NET demo prints the absolute path of `catalogue.sqlite`. Open it in any SQLite client. The database is self-contained.

```sql
SELECT sourceId, id, label, parentPath, yearsNumerator, yearsDenominator, locator
FROM effective_lives
WHERE sourceId = 'SIM-2' AND label = 'Fixed';
```

Use the response's `releaseId` under `artifacts/demo/releases/<releaseId>/` to find `records.ndjson`, `effective-life.csv`, the manifest, schemas, source notice and quality ledger. To open in Excel, choose **Data → From Text/CSV**, select `effective-life.excel.csv` as UTF-8 and set IDs, code ranges and dates to **Text** before loading. This variant quotes cells and prefixes formula-like text. Use canonical NDJSON for original values. The [SQLite guide](docs/development/sqlite.md) includes exact industry membership and history queries.

Try `/v1/datasets/sample.branches/records?branchCode=0011` to see how the same service handles a quoted comma and leading zeroes. For more examples, including local stdio MCP, see the [host guide](docs/hosting/host.md).

## Official material

Follow [the official import walkthrough](docs/development/local.md#6-import-and-serve-an-official-edition) after building the .NET solution. A live import stages a reviewed source and prints its quality report. [Promotion and recovery](docs/development/runbook.md) are separate operator actions. Keep the official and synthetic stores separate.

```sh
dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build -- import --source F2025L01097 --root artifacts/government
```

The [Federal Register of Legislation](https://www.legislation.gov.au/) supplies legislative texts. Earlier schedules also draw on the [ATO Legal Database](https://www.ato.gov.au/law/). Their [reuse conditions differ](docs/datasets/redistribution.md). Keep `attribution` and `disclaimer` with quoted values, including answers generated by an AI client. [Follow the evidence for the historical + marker](docs/datasets/marker-review.md).

The [Apache-2.0 licence](LICENSE) covers original code and original synthetic examples. Government material retains its source terms. The source documents and generated official data are excluded from Git. Consult the [dependency inventory](docs/development/dependencies.md) before distributing binaries.

## Development

- [Five-minute review](docs/development/review.md) with expected results and failure cases
- [Configuration reference](docs/hosting/host.md#configuration) with catalogue paths, environment variables, HTTP limits and safe defaults
- [Nightly builds](docs/development/nightly.md) with dated prerelease versions, package checks and SHA-256 verification
- [Architecture and versioning](docs/architecture/design.md) and [design decisions](docs/decisions/)
- [OpenDepreciation data dictionary and live audit](docs/datasets/open-depreciation.md)
- [Add a dataset](docs/development/adding-a-dataset.md) and [contribute](CONTRIBUTING.md)
- [Host access controls](docs/hosting/host.md) and [Azure example](docs/hosting/azure.md)
- [Report a vulnerability privately](SECURITY.md) and [verify repository protections](docs/development/repository-security.md)
- [Verification log](docs/progress.md) and [roadmap](docs/roadmap.md)

Run `dotnet restore --locked-mode` then `dotnet test -c Release --no-restore`. Live tests are opt-in. The build checks public XML comments, and each of the six library packages ships XML IntelliSense documentation alongside the assembly.

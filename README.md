# Building8.ReferenceData

Turn an edition of a published schedule into a downloadable CSV, a line-oriented JSON snapshot and a searchable SQLite database. Trace a value to the exact source row and compare it across editions. The same read service powers a command line, REST and seven Model Context Protocol tools.

**OpenDepreciation** is the first dataset. It records published effective lives, dates, markers, hierarchy and referrals. This is unofficial reference data. It offers no tax advice, eligibility decisions or recommendations. Check the source before relying on a record.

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

The [Federal Register of Legislation](https://www.legislation.gov.au/) supplies the official texts. Each derived release records the source link, download date, changes, attribution and [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) notice. Review [Register terms](https://www.legislation.gov.au/terms-of-use) and exclusions before redistribution. No government endorsement is implied. Source documents and official-derived downloads are excluded from Git. The [Apache-2.0 licence](LICENSE) covers original code and original synthetic examples. It does not relicense government material. Consult the [dependency inventory](docs/development/dependencies.md) before distributing binaries.

## Development

- [Architecture and versioning](docs/architecture/design.md) and [design decisions](docs/decisions/)
- [OpenDepreciation data dictionary and live audit](docs/datasets/open-depreciation.md)
- [Add a dataset](docs/development/adding-a-dataset.md) and [contribute](CONTRIBUTING.md)
- [Host access controls](docs/hosting/host.md) and [Azure example](docs/hosting/azure.md)
- [Verification log](docs/progress.md) and [roadmap](docs/roadmap.md)

Run `dotnet restore --locked-mode` then `dotnet test -c Release --no-restore`. Live tests are opt-in. The build checks public XML comments, and each of the six library packages ships XML IntelliSense documentation alongside the assembly.

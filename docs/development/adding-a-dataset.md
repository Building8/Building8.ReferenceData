# Add a third dataset

Start with the [CSV adapter](../../samples/SampleBranches/BranchDataset.cs) and the [shared contract](../../src/Core/Building8.ReferenceData.Abstractions/Dataset.cs). A dataset owns the interpretation of its source. The engine handles staging, schema checks, publication, comparisons and queries. No extra database migration, HTTP route group or MCP tool is required.

## Run an import with an explicit source

After a Release build, run this from the repository root in PowerShell. It uses only synthetic branches and a separate local catalogue. The download date in this demonstration is invented. For a real source supply the actual retrieval date, publisher link, verified coverage and required notice.

```powershell
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
$store = 'artifacts/adapter-example'
$stage = dotnet $cli import --sample --root $store --dataset sample.branches `
  --descriptor docs/development/examples/branch-source.json `
  --file tests/Fixtures/fixtures/branches/BR-1.csv --downloaded 2024-01-01 `
  --notice docs/development/examples/branch-notice.txt | ConvertFrom-Json
$stage.quality
```

Inspect the quality report, evidence, checksums and notice at `$stage.directory`. The sample should contain three accepted records. Make approval a separate action.

```powershell
if (-not $stage.quality.accepted) { throw 'Review blocked input' }
dotnet $cli validate --sample --root $store --release $stage.releaseId
dotnet $cli promote --sample --root $store --release $stage.releaseId
dotnet $cli search --sample --root $store --dataset sample.branches --filter branchCode=0011
```

The result should retain the name `Central, East` and code `0011`. The [descriptor](examples/branch-source.json) is a serialized `SourceEdition`. Its URL records provenance and the local file supplies the bytes. The CLI keeps official OpenDepreciation acquisition on its separate reviewed path.

## Implement an adapter

1. **Define scope and editions.** Document the publisher, publication and retrieval dates, exclusive coverage end, evidence for boundaries, licensing, attribution and what counts as a complete edition. Choose a stable URL-safe dataset ID and a date basis such as `Australia/Sydney`. Separate the official and synthetic namespaces and stores.
2. **Create one class library.** Place it under `src/Datasets/Building8.ReferenceData.<Name>/`, use a matching project name and reference only `Building8.ReferenceData.Abstractions` within the solution. Follow an existing adapter for package metadata and central versions. Add the project to `Building8.ReferenceData.slnx`. Add direct project references to both Host and Cli.
3. **Own the payload.** Define an immutable C# record and JSON Schema 2020-12 for each record type. Embed the schema in the adapter as a resource, normalize its line endings to LF and provide the schema text in `RecordDefinition`. Add an example envelope and invalid payload tests. Preserve codes as strings, use ISO dates and avoid floating-point equality for exact values.
4. **Implement `IReferenceDataset`.** The definition describes the adapter version, supported types, schema versions, CSV file stems, SQL view names, columns, filters, identity rules, annotation fields and search fields. An optional `ReviewDigest` binds reviewed adapter rules into release identity. A source-only update need not bump a software version. Version behavioral changes independently and test older releases during reindex.
5. **Parse and reconcile.** Return `ParseResult` containing records, diagnostics and a row ledger. Use `Wire.Element(typedPayload)` for `DataRecord.Data`. The first evidence item identifies the row, with additional items for inherited context. Include original values, a source ID matching the descriptor and one-based coordinates. For CSV or spreadsheets retain header rows in numbering. For JSON, preserve a stable document locator such as a JSON Pointer. Treat cell contents, formulas and links strictly as data. Check cancellation between rows.
6. **Make failure explicit.** Unsupported formats, missing source parts, unaccounted rows and invalid values require blocking diagnostics. Enforce source-specific invariants in the adapter. The engine independently checks IDs, duplicates, evidence and schemas. A digest-bound exception must fail on changed bytes. Add a regression case for every repair.
7. **Declare identity and comparison semantics.** IDs must be unique across all types in the dataset. Use the publisher's stable ID where possible. Otherwise hash a documented normalized scope and qualified name. Values, row positions and edition dates are poor identity inputs. Any top-level payload field listed in `AnnotationFields` remains traceable in comparisons without opening a new value period. The default comparison includes the label and all other payload fields. Require a source-bound reviewed mapping for confirmed continuity across IDs.
8. **Implement query and export metadata.** Return invariant string values or null from `Project` using the exact declared column names. Use `ColumnType.Integer` or `Real` where appropriate. Shared fields and evidence are added automatically. Declare globally unique SQL view names and CSV file stems. Emit exact facets or inclusive equal-width digit ranges from `Facets`. Keep leading zeroes. `SearchText` should return only the declared searchable values. See [SQLite storage](sqlite.md).
9. **Register explicitly.** In [Composition.Open](../../src/Composition.cs), append the adapter to the appropriate production or synthetic list. The two executables share this source. Keep external source acquisition in the adapter, with reviewed URLs, request limits, replayable bytes and no network access in the query path. Local imports use the descriptor example above. The built-in discovery command is specific to the Federal Register.
10. **Verify both surfaces.** Add fixtures for two complete editions and one failure. Check identity stability under reordering, malformed input, duplicate keys, change counts, replay, history, a dataset-specific filter, flat CSV and SQL, and evidence recovery. Cover CLI, REST and both MCP transports with the same pinned release. Confirm a rejected stage leaves the active selection untouched. Add a data dictionary and an operator recipe.

After adding projects or changing packages, run `dotnet restore`, review the regenerated lock files and check `dotnet restore --locked-mode`, `dotnet build -c Release --no-restore` and `dotnet test -c Release --no-build`. The [architecture tests](../../tests/Building8.ReferenceData.Contract.Tests/DependencyTests.cs) inspect direct references and the restored dependency graph. Keep any real source tests opt-in and any private input caches outside version control.

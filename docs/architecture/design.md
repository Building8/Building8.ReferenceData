# Architecture

A reader should be able to repeat a lookup after a new edition arrives. The CLI approves **releases** and assembles them into a **catalogue revision**. The CLI, REST endpoints and MCP tools all use the same [query service](../../src/Core/Building8.ReferenceData.Engine/Queries.cs) to read a revision.

[Projects](#projects) · [Identifiers](#identifiers-and-versions) · [Write path](#write-path) · [Paging](#reads-and-history) · [Historical dates](#three-editions-two-values) · [Comparisons](#comparison-and-replay)

## Projects

One solution builds six libraries, two executables and one opt-in sample. Tests exercise the same public contracts as both executables. See [project decisions](../decisions/001-projects.md) for the dependency direction.

| Project | Owns |
|---|---|
| Abstractions | Envelopes, definitions, source and evidence types, index and read interfaces |
| Engine | Staging, schema checks, integrity, selection, changes, observations and query resolution |
| Storage.Sqlite | Read-only queries and projection of snapshots into a disposable database |
| OpenDepreciation | Register discovery, restricted retrieval, HTML parsing, scope, identity and layout review |
| Api | Versioned minimal REST routes, entity tags and generated OpenAPI |
| Mcp | Seven tools over official SDK Streamable HTTP or local stdio |
| Cli | Operator actions and direct queries |
| Host | Composition, listener or stdio, technical controls and optional local bundle refresh |
| SampleBranches | Synthetic CSV directory, explicitly enabled |

Both executables link [Composition.cs](../../src/Composition.cs). It registers either the official adapter or the two synthetic ones. Each catalogue rejects mixed registrations. The Host normally needs read access only. In managed refresh mode it can rebuild a private, disposable local cache. Only the CLI compiles the Blob uploader.

## Identifiers and versions

| Identifier | What it identifies | When to use it |
|---|---|---|
| Engine package version | Shared logic and public API | Manage library upgrades |
| Adapter version | Extraction, normalisation and identity rules | Reproduce the parser used for a release |
| Payload schema, e.g. `effectiveLife` v1 | Shape and meaning of record data | Validate a consumer |
| `sourceId`, e.g. `F2022C00749` | Publisher edition | Get the selected extraction of an edition, including any approved correction |
| `releaseId` | SHA-256 of one extraction's descriptor | Repeat a lookup against that exact build |
| `revision` | SHA-256 of the catalogue descriptor, including approvals and the local database digest | Reproduce the selection used for a page or restore a catalogue |
| Record `id` | Identity within a dataset, defined by its adapter | Follow a record across editions |

For an audit trail, keep the dataset, `releaseId`, record `id` and evidence locator together. A change of industry or parent can give two identically named assets different record IDs. The [2022 examples](../datasets/open-depreciation.md#verify-the-2022-change-of-scope) show why this matters.

Libraries inherit the default package version in the build props. Override Version in the project when releasing separately and keep the adapter's declared version aligned. A new edition may require reviewed metadata and baselines without a package or schema version change. A parser change warrants a new adapter version. Preserve a reader and schema for older versions while historical releases depend on them.

## Write path

Start with [Stage](../../src/Core/Building8.ReferenceData.Engine/Releases.cs) to follow one extraction. Follow [Promote](../../src/Core/Building8.ReferenceData.Engine/Catalogue.cs) to see when readers can use it. For executable commands see the [operator runbook](../development/runbook.md).

### What lives in the store?

| Path relative to the store | Purpose |
|---|---|
| `private/<source hash>/` | Original bytes and retrieval receipts for audit and replay |
| `staging/` | Quality reports, row ledgers and accepted candidates awaiting review |
| `releases/<releaseId>/` | Immutable snapshots, manifests, CSVs, schemas and notices |
| `catalogues/<revision>/` | Approved selection in `catalogue.json` and a rebuildable `catalogue.sqlite` |
| `current.json` | JSON string naming the active revision |

The CLI obtains reviewed bytes or accepts a local descriptor. The adapter produces typed payloads, a physical row ledger and diagnostics. A reviewed mapping tied to the source hash can correct an individual ID. The engine then checks schemas and uniqueness. Unknown schema versions block acceptance. A blocked stage retains its diagnostics and ledger and receives no promotable ID.

### How do two imports reproduce a release ID?

1. **Order records.** Sort by record type and then by ID using ordinal comparison. Keep fractions as reduced integer pairs and dates as ISO strings.
2. **Write `records.ndjson`.** This is the canonical snapshot. Use .NET 10 `System.Text.Json` web defaults, lower camel case, declaration order, stable adapter property order, UTF-8 without a byte order mark and one LF per record.
3. **Assemble the descriptor.** Include the dataset, source metadata and byte hash, adapter and schema versions, schema digest, mapping and snapshot hashes, counts, any supersession and the optional layout review digest. For the schema digest, order schema files by ordinal filename and hash the compact JSON array of their hashes. Counts follow sorted record types. An adapter can scope this digest to [one historical edition](../decisions/005-historical-editions.md) so unrelated layout reviews leave its ID unchanged.
4. **Hash the descriptor.** The release ID is the lowercase SHA-256 of compact UTF-8 JSON for the manifest's `descriptor` alone, without a trailing newline. This excludes the release ID, CSV bytes, host paths, build time, approval time and retrieval logs. The manifest separately checksums exports, notices and quality files. Its own hash is recorded at approval.

A repeat import verifies and reuses an existing immutable directory. To publish a parser correction, retain the predecessor and stage a new release with the new adapter version.

### When can readers see a release?

Promotion revalidates records and checks coverage in source order. A drop greater than half the previous count of any record type blocks promotion. This check applies to consecutive selected editions and to the predecessor of a correction.

A single local file lock serialises writers. The writer builds the index in a fresh directory, checks SQLite integrity and foreign keys, hashes the database and catalogue, then replaces `current.json` by a same-filesystem rename. Windows file locks can delay a rename. The writer retries only that rename, with six delays totalling 1.575 seconds.

A failed operation can leave unselected files while the current revision remains unchanged. Readers trust only entries in the selected revision. Hashes detect unintended changes. Protect the pointer and write permissions independently.

## Reads and history

### What happens if an operator promotes between pages?

Each call resolves one revision. An initial search reads `current.json`. A continuation carries the revision from the previous page, so promotion cannot shift a row from one page to another. Here A and B stand for two retained catalogue revisions.

```mermaid
sequenceDiagram
    participant C as Client
    participant Q as Query service
    participant S as Catalogue
    participant O as Operator CLI
    C->>Q: Search, first page
    Q->>S: Resolve current revision
    S-->>Q: A
    Q->>S: Search A
    Q-->>C: Page 1 and cursor for A
    O->>S: Promote and switch current to B
    C->>Q: Same search with cursor
    Q->>S: Resume A at saved offset
    Q-->>C: Page 2 from A
    C->>Q: New search without cursor
    Q->>S: Resolve current revision
    S-->>Q: B
    Q-->>C: Page 1 from B
```

Keep old revisions available while clients are paging. A cursor carries the revision, query fingerprint, release and offset. It grants no access. Repeat the original filters on each page and stop when `nextCursor` is null. The default page size is 50 and the allowed range is 1–100.

Search, individual records and history use read-only SQLite connections. The reader verifies the index hash on first use or change. Text searches match literal substrings after case folding. Each adapter declares its available filters. Comparisons load approved snapshots. File downloads require exact membership in the approved manifest and a matching checksum.

### Three editions, two values

In the [synthetic demo](../development/local.md), search for `Portable` in industry `01113` under **Finishing benches**. The first source row contains a date in 2017, but the first available demo edition starts in 2021. A query for 2017 therefore has no coverage. The 2025 edition moves the row and confirms the same value.

```mermaid
flowchart TB
    A["SIM-1 · 1 Jul 2021"] -->|10 years| P["First observation"]
    B["SIM-2 · 1 Jul 2022"] -->|8 years| Q["Second observation"]
    C["SIM-3 · 16 Sep 2025"] -->|8 years| Q
    P --> U["Ends before 1 Jul 2022"]
    Q --> V["Starts 1 Jul 2022"]
```

The [history builder](../../src/Core/Building8.ReferenceData.Engine/History.cs) orders selected editions by their start dates, regardless of import order. An observation includes its start day and excludes its end day. The first observation still covers **30 June 2022**. The second starts **1 July 2022** and retains evidence from both later releases. A gap, disappearance or reappearance breaks continuity.

| Question | Selector | Result |
|---|---|---|
| Which dates can I query? | `GET /v1/datasets/{dataset}` | Inspect `coverage` for this catalogue and its verification dates |
| Which edition covers a day? | `asOf=YYYY-MM-DD` | Exactly one selected interval or HTTP 422 |
| Can I repeat the original lookup? | `release=<releaseId>` | The approved build with that exact ID, even after a correction |
| Does this search match anything? | Valid date and filters | HTTP 200 with an empty `records` array if there are no matches |

Supply at most one of `asOf` and `release`. Without either selector, a lookup uses the dataset's local day. In production this fails with HTTP 422 when verification exceeds the [configured maximum age](../hosting/host.md#shared-catalogue-settings), which defaults to 30 local calendar days. Explicit dates and releases still report freshness in `coverage`. Reindexing preserves the original approval times.

An explicit source end preserves any gap before the next edition. An open interval closes at the next selected start when one exists. Overlaps block activation. Check the returned coverage before using a date from any row as a historical lookup.

### Comparison and replay

[Comparison](../../src/Core/Building8.ReferenceData.Engine/Changes.cs) joins only exact IDs within one dataset. It recursively compares label, version, type and payload fields, separating declared annotations, locator changes and raw evidence. Full mode includes source ID. Similar labels or contexts can generate review suggestions for unmatched rows. Multiple suggestions can indicate a split or merger. An operator must verify any relationship. A corrected build replaces its predecessor in the observation sequence. The predecessor remains addressable by release ID.

Use `Changes.Replay(snapshot, delta)` for same-dataset incremental reads. A modification closes then opens the same ID, addition opens and absence closes. Metadata-only edits carry their own evidence. A matching target is a no-op. A different base fails. The on-disk source files remain authoritative for recovery. See [acceptance tests](../../tests/Building8.ReferenceData.Engine.Tests/AcceptanceTests.cs) for executable examples.

# Architecture

One solution builds six libraries, two composition roots and one opt-in sample. Tests exercise the same public contracts as both executables. See [project decisions](../decisions/001-projects.md) for the dependency direction.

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

`src/Composition.cs` is linked into both executables. The registration list contains either the official adapter or the two synthetic ones. Each catalogue rejects mixed registrations. The Host normally needs read access only. In managed refresh mode it may build a private, disposable local cache. It cannot upload blobs. The CLI alone compiles the uploader.

## Identifiers and versions

| Example | What changes it |
|---|---|
| Engine package `0.1.0` | Shared logic or API release |
| OpenDepreciation adapter `0.1.0` | Extraction, normalisation and identity rules |
| `effectiveLife` schema `1` | The shape and meaning of the public payload |
| `F2022C00749` | Publisher edition, independent of code changes |
| `938c911ac419dfe5e404a1601a8156a132a7b092e24615537aa6760077e991f0` | One full reviewed C08 extraction in the recorded run |
| Catalogue revision | SHA-256 of a selection, approvals and its local database digest |

Libraries inherit the default package version in the build props. Override Version in the project when releasing separately and keep the adapter's declared version aligned. A new edition may require reviewed metadata and baselines without a package or schema version change. A parser change warrants a new adapter version. Preserve a reader and schema for older versions while historical releases depend on them.

## Write path

1. The CLI acquires reviewed bytes or accepts a local descriptor. Original bytes and retrieval metadata stay under `private/`. The adapter produces typed payloads, a physical row ledger and diagnostics. A source-bound mapping can explicitly correct a single ID. Generic schema and uniqueness checks run after mapping.
2. The engine writes canonical records sorted ordinally by type and ID. Each line uses UTF-8 without BOM, lower camel case, .NET 10 System.Text.Json web defaults, declaration order, stable adapter property order and one LF. Keep fractional values as reduced integers and dates as ISO strings. The authoritative file is `records.ndjson`. Unknown schema versions block acceptance.
3. The release ID is the lowercase SHA-256 of the compact UTF-8 serialization of the manifest's `descriptor` alone, with no trailing newline. The descriptor contains dataset, source metadata and byte hash, adapter and schema versions, hashes of schemas, ID mappings and canonical records, counts, any supersession and the optional reviewed layout digest. Schema hashes are ordered by ordinal filename and hashed as a compact JSON array. Counts follow sorted record types. The descriptor excludes release ID, CSV bytes, host paths, build time, approval time and retrieval logs. The manifest separately checksums the exports, notices and quality files. It does not hash itself.
4. Unaccepted input retains its quality report and ledger for investigation without a promotable ID. Repeated accepted inputs reuse a verified immutable directory. Promotion pins the manifest hash, revalidates records and derives complete source-ordered coverage. The active revision is untouched on any failure. A volume drop greater than half of a record type's previous count blocks promotion. The check applies across consecutive selected editions and when a correction supersedes an existing build. Review source completeness and adapter policy before changing this conservative threshold.
5. A single file lock serializes writers. The CLI builds a fresh catalogue in a unique directory, checks SQLite integrity and foreign keys, hashes the database and catalogue, then replaces `current.json` by a same-filesystem rename. Keep the store on a filesystem with atomic local rename. On Windows a transient reader can hold the staged file open. The writer retries only the affected rename, with six delays totalling at most 1.575 seconds. A failed writer can leave unselected files. Only entries in the revision are available through the service. The manifest and revision hashes detect unintended changes. Protect the pointer and write permissions independently.

## Reads and history

The query service resolves one revision per call. It verifies the index hash on first use or change, then opens read-only SQLite connections. A continuation contains the revision, query fingerprint, release and offset. It conveys no authority. Repeat all filter arguments and retain old revisions for active clients. Limits are 1–100 records, default 50. Query text uses literal folded substring matching. Dataset filters are declared by each adapter. File downloads require exact membership in the approved manifest and a matching checksum.

Source dates are inclusive at the start and exclusive at the end. An open end may close at the next selected start. Explicit gaps stay gaps. Overlaps block activation. Unpinned reads use the adapter's local day and reject coverage more than 30 days past verification in production. Explicit dates and pinned releases still report freshness. Approval timestamps record the operator's verification decision. Reindexing does not refresh them.

Comparison joins only exact IDs in a dataset. It recursively compares label, version, type and payload fields, separating declared annotation fields, locator changes and raw evidence. Full mode includes source ID. Review candidates are bounded suggestions for unmatched rows based on overlapping label or context. Multiple candidates can indicate a split or merger. They never assert lineage. Identical adjacent values share an observation and retain evidence for each edition. Gaps, disappearance and reappearance break continuity. A corrected build replaces its predecessor in the observation sequence. The predecessor remains addressable by release ID.

Use `Changes.Replay(snapshot, delta)` for same-dataset incremental reads. A modification closes then opens the same ID, addition opens and absence closes. Metadata-only edits carry their own evidence. A matching target is a no-op. A different base fails. The on-disk source files remain authoritative for recovery. See [acceptance tests](../../tests/Building8.ReferenceData.Engine.Tests/AcceptanceTests.cs) for executable examples.

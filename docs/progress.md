# Verification log

Completed locally on 30 December 2026, Australian eastern time. Windows, .NET SDK 10.0.203, .NET 10 runtime, Docker Engine 29.6.1. The results below cover local checks. See the GitHub Actions run for the exact commit under review. No packages or infrastructure were deployed.

## Milestones

- [x] **Inputs and architecture.** Verified all 21 source-kit checksums before development and again at handover. Inspected the source definitions, schemas, samples and acceptance cases. One solution, eight production projects, one sample and four test projects.
- [x] **A. End-to-end extraction.** The synthetic SIM-2 Fixed row at physical table 1, row 5 retained 40/3, both markers and the original fraction. The same ID, bytes and evidence were checked through the CLI, CSV, NDJSON, SQLite, REST and both MCP transports. SIM-4 exited 2 for missing Table B and left the pointer unchanged.
- [x] **B. History and reuse.** SIM-1 to SIM-2 lives had one addition, one absence, one modification and five unchanged. The bench moved from 10 to 8 at the exclusive 2022-07-01 boundary. SIM-3 preserved all seven values and added evidence to the second observation. Branches had one change in each category. Covered duplicate IDs, wrong bases, replay twice, corrections, shuffled rows, gaps, reappearance, rollback, reindex, corrupt exports, failed refresh and re-verification.
- [x] **Live Register.** An initial pass found 80 unclassified rows and 12 duplicate diagnostics per document. Fixed the historical REVIEW heading, dated parent handling and hanging indents. Reviewed 25 tab positions by source hash. All three full texts then passed gates. The independent XML check reconciled 29,155 physical rows, 22,198 numeric entries and 694 referrals. See the [machine report](datasets/register-audit.json) and [dictionary and warnings](datasets/open-depreciation.md). The referrals remain unlinked, with six blank layout rows recorded. The 15/16 September 2025 queries resolved C08 and its replacement. The CLI reverified the 2025 bytes against the live source. Official release files and the selected SQLite catalogue are local under `artifacts/government`.
- [x] **C. Serving and operations.** Exercised Kestrel, both official SDK transports, challenge and scope checks with a local test issuer, pagination across promotion, conditional downloads, limits, empty stores and failed refresh. Docker Compose served both datasets on loopback port 15080 as UID 1654 with the read-only Host mount. Removed the test containers and volume. Bicep 0.43.8 compiled template and parameters. Seven stubbed operator script cases passed. No live cloud interactions.
- [x] **D. Clean-room handover.** Restored locks after fixing the NuGet advisory and selecting MIT-licensed schema dependencies. Fixed a Windows Git exclusion that omitted the SQLite project. An intermittent Windows staging rename error was reproduced, then addressed with bounded retries around the atomic operation. A disposable source-only copy built, tested, packed and ran the PowerShell demo successfully with the same SIM-2 release ID. The check uses the Git index with no prebuilt database or repository build cache.
- [x] **Public review.** Enforced public API XML documentation, tested the package payloads and expanded the [local walkthrough](development/local.md). Strengthened catalogue validation, correction checks, replay, filtering, transport configuration and CLI argument handling. Rechecked the three reviewed sources and verified two changes of scope across 1 July 2022 in SQLite and REST. See the [historical checks](datasets/open-depreciation.md#verify-the-2022-change-of-scope).

- [x] **Archive review.** Inventoried 31 principal version windows. Checked the original 2001 determination and ten amending texts, including the January 2003 changes to lifts and escalators. Added a [historical source map](datasets/historical-sources.md). Cross-checked the ATO snapshots against principal and amendment texts. Verified the 2001 jojoba discrepancy, the July 2004 security block and the October additions.
- [x] **Continuous catalogue.** Fetched and verified 49 distinct source documents. Staged and approved [32 consecutive editions](datasets/history-audit.json) from 1 January 2001 locally. The combined ledger has 174,235 rows, with 133,700 effective-life records and 2,487 referrals counted across editions. The 20-edition XML audit accounted for 127,500 physical rows and 97,951 numeric positions, including 21 repeated positions. The three previously approved modern release IDs stayed unchanged. Incomplete and mismatched plans were rejected with the old revision still active. The [asset register example](examples/asset-register.md) reopened the exact 2002 value after the 2003 change.

- [x] **Attribution and accuracy.** Added the [data disclaimer](../DISCLAIMER.md) to packages, new notices and query responses, including historical releases. Recorded [separate reuse conditions](datasets/redistribution.md) for ATO and Register sources. Identified the [feed-bin marker](datasets/marker-review.md) and replayed all 32 snapshots. The 136,187 records and their evidence were unchanged. Five advisories now explain the sign.
- [x] **Repository controls.** Added protected-branch checks, workflow permissions, dependency review and redacted local secret scanning. See [which checks depend on public visibility](development/repository-security.md#after-an-authorised-public-transition). No publication or automatic deployment is part of these changes.

## Final commands and results

Run from the repository root. [AGENTS.md](../AGENTS.md) gives the exact command sequence. The [operator runbook](development/runbook.md) covers local import, comparison, correction and recovery.

| Command | Result |
|---|---|
| `dotnet sln Building8.ReferenceData.slnx list` | 13 projects |
| `dotnet restore Building8.ReferenceData.slnx --locked-mode` | All dependencies resolved |
| `dotnet list Building8.ReferenceData.slnx package --include-transitive --vulnerable --no-restore` | NuGet reported no known vulnerabilities across the 13 projects at review time |
| `dotnet build Building8.ReferenceData.slnx -c Release --no-restore` | 0 warnings, 0 errors |
| `dotnet test Building8.ReferenceData.slnx -c Release --no-build` | 138 passed, 0 failed, 0 skipped. Contract 4, Engine 46, OpenDepreciation 63, Integration 25 |
| `dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests --no-restore -c Release -p:VerifyRegister=true --filter Category=Register` | Separately 1 passed, 0 failed, 0 skipped. Real network requests. Rebuilt with the default property afterwards |
| `dotnet test tests/Building8.ReferenceData.Integration.Tests --no-restore -c Release -p:VerifyOfficialCatalogue=true --filter Category=OfficialCatalogue` | Separately 3 passed using three approved editions and a local listener |
| `dotnet test tests/Building8.ReferenceData.Integration.Tests -c Release --no-restore -p:VerifyHistoricalCatalogue=true --filter Category=OfficialCatalogue` | 6 passed, including 64 date probes, pre-2001 rejection, principal and amendment evidence and the 2003 override in REST and SQLite |
| `dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release --no-restore -p:VerifyCompilations=true --filter Category=Compilations` | All 20 independent XML comparisons passed using the locally cached originals |
| `dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release --no-restore -p:VerifyArchive=true --filter Category=Archive` | Separately 1 passed against 11 historical documents |
| `dotnet pack Building8.ReferenceData.slnx -c Release --no-build --output artifacts/packages` | Six reusable libraries, each with the README and XML documentation |
| `pwsh -File ./scripts/test-packages.ps1` | Verified 423 XML member entries and a data disclaimer in every package. External temporary consumer restored the six packages with a fresh dependency cache and ran successfully |
| `pwsh -File ./scripts/test-clean.ps1` | PowerShell clean copy passed all 138 tests, verified 40/3 and bench history, and downloaded a byte-identical spreadsheet. The POSIX startup path was also exercised with Git for Windows during the initial review. |
| `docker compose -p b8-reference-check up --build -d` with `REFERENCE_PORT=15080` | Operator exited 0. Host ready, Fixed 40/3 and branch 0011 verified |
| [Azure local checks](hosting/azure.md) | Bicep build and build-params passed, seven isolated shell checks passed |

Local evidence is in `artifacts/test-results/`, `artifacts/clean-run.log`, `artifacts/clean-sh.log`, `artifacts/package-audit.log`, `artifacts/register-audit.json`, `artifacts/comparison-1/` and `artifacts/container.log`. Use the active pointer or `status` to locate the latest database. Repeat the [demo](../README.md) to recreate the sample on a clean machine.

## Resume

No offline failures or blocked source downloads remain. To pick up work, restore in locked mode, build Release, rerun the suite and compare live discovery with the pinned source list. Stop on changed bytes, changed parts or an unreviewed replacement. Keep affected data staged until independently reconciled. The [roadmap](roadmap.md) lists the next acceptance checks. External issuer, real Azure permissions, ETag conflicts and cross-replica refresh still need separate infrastructure verification.

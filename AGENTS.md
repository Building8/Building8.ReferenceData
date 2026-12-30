# Building8.ReferenceData contributor guidance

Maintain a public, modular .NET reference data solution. Keep a clean checkout usable without private credentials. Start at the repository root and read docs/progress.md before resuming work.

## Boundaries

- Keep one root solution. Use project references within the repository. Version reusable libraries, dataset schemas, source editions and data releases independently.
- Keep dataset-specific code behind Abstractions. The Engine, SQLite provider, REST API and MCP tools remain independent of particular datasets.
- OpenDepreciation publishes reference data only. Exclude taxpayer decisions, deductions, eligibility, rates inferred from effective lives and personalised recommendations.
- Use Host for read-only serving and Cli for explicit staging and publication operations. Keep synthetic examples visibly separate from real data.
- Use one query service for all consumers. Keep account management, billing and private infrastructure outside this repository.

## Changes and verification

- Inspect source structure before changing parsers. Preserve exact fractions, identifier strings, ancestry, raw evidence and source-specific date semantics.
- Keep releases immutable. Regenerate a new release for parser corrections. Never rewrite an approved historical release or infer deletion from an incomplete import.
- Add a regression fixture for each new edge case. Ensure the offline test suite stays deterministic. Run live checks separately and state precisely what was verified.
- Update schemas, examples, documented commands and operational guidance alongside behavioural changes.
- Document public types and members in XML. Describe units, date boundaries, exceptions and cancellation where relevant. Preserve the package XML files and build checks.
- Generate fixtures and examples from original or permitted material. Exclude credentials, private source caches, customer records and proprietary code.
- Make no external release, deployment or package publication without explicit user authorisation.

## Local checks

Use the .NET 10 SDK selected by global.json. Run from the root, one command at a time.

```powershell
dotnet sln Building8.ReferenceData.slnx list
dotnet restore Building8.ReferenceData.slnx --locked-mode
dotnet build Building8.ReferenceData.slnx -c Release --no-restore
dotnet test Building8.ReferenceData.slnx -c Release --no-build
dotnet pack Building8.ReferenceData.slnx -c Release --no-build --output artifacts/packages
pwsh -File ./scripts/test-packages.ps1
pwsh -File ./scripts/test-clean.ps1
pwsh -File ./scripts/test-clean.ps1 -UseSh  # Optional, when sh is installed
pwsh -File ./demo.ps1
```

Stop the loopback demo before rebuilding. The package smoke test restores into a temporary package cache. The clean-checkout check uses Git and PowerShell 7.3 or later. It exports the Git index, including staged changes. Stage the intended files first to exercise your edits. The Linux demo is `sh demo.sh`. The container path is `docker compose up --build`.

Run the opt-in website checks separately using `dotnet test tests/Building8.ReferenceData.OpenDepreciation.Tests -c Release --no-restore -p:VerifyRegister=true --filter Category=Register`. For the separate API and SQLite history tests, use `-p:VerifyOfficialCatalogue=true --filter Category=OfficialCatalogue` on the integration project with the three modern editions available. For all 32 use `-p:VerifyHistoricalCatalogue=true` instead. Follow docs/development/local.md section 7 and preserve the separate promotion decision. For early instruments, see the archive check in docs/datasets/open-depreciation.md. Run opt-in checks sequentially and rebuild without the test properties before an offline `--no-build` run. Read docs/datasets/open-depreciation.md before changing reviewed sources. See docs/development/runbook.md for promotion and recovery, and docs/development/adding-a-dataset.md for extensions.

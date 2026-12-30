# Nightly builds

[Open Nightly runs](https://github.com/Building8/Building8.ReferenceData/actions/workflows/nightly.yml) · [Read the workflow](../../.github/workflows/nightly.yml) · [Run locally](local.md)

The [README](../../README.md) shows **Verify** for pushes to `main` and **Nightly** for the latest `main` run of the scheduled or manual build. Select a [GitHub status badge](https://docs.github.com/en/actions/how-tos/monitor-workflows/add-a-status-badge) to inspect the commit, logs and checks. Private runs require repository access. A new workflow can show no status until its first run on `main`.

The other three badges describe the source version, target framework and code licence in [Directory.Build.props](../../Directory.Build.props). Update the SVGs and README text together when changing those properties. A contract test checks them. The source version can precede a published package. Dataset editions and release IDs have their own timelines.

## When it runs

Once the workflow reaches the upstream default branch, GitHub schedules it daily at **15:37 UTC**. In Sydney this is 01:37 AEST or 02:37 AEDT the following day. [Scheduled runs](https://docs.github.com/en/actions/reference/workflows-and-actions/events-that-trigger-workflows#schedule) can be delayed. To start one manually, open **Actions → Nightly → Run workflow**, select `main`, then choose **Run workflow**. The manual trigger only builds upstream `main`.

Private pull requests from the same repository that change the workflow or the package test rehearse both builds without uploading packages. The rehearsal takes the version prefix from the base branch.

## What a green run means

1. The preparation job picks one version for both operating systems. For example, `0.1.0-nightly.20261230.123.1` means base version 0.1.0, UTC date 30 December 2026, workflow run 123, attempt 1.
2. Linux and Windows restore locked dependencies, audit NuGet dependencies including transitive packages, build Release with warnings treated as errors and run the offline tests.
3. Each runner packs all six libraries and [tests the exact versions](../../scripts/test-packages.ps1) from a temporary consumer with a fresh package cache. It checks the XML documentation and disclaimer, then calculates and verifies the SHA-256 hashes of the packages and licence.
4. Review both jobs and the commit SHA. A successful build checks the software. It says nothing about the currency of an official dataset. There are no scheduled government downloads, data approvals, release tags, registry uploads or deployments.

## Inspect a private build

For private scheduled and manual builds, the Linux job retains a package bundle in GitHub Actions for seven days. Public and pull request runs skip the upload. From a successful trusted run, download the artifact named after the version, extract it into an empty directory and open a terminal there. Compare `SHA256SUMS` with the **Linux** job summary for that commit. In Git Bash or Linux run the following command.

```sh
sha256sum --check SHA256SUMS
```

In PowerShell 7, run this equivalent check.

```powershell
$entries = @(Get-Content -LiteralPath ./SHA256SUMS -ErrorAction Stop)
if ($entries.Count -ne 7) { throw 'Expected six packages and LICENSE.' }
foreach ($line in $entries) {
    if ($line -cnotmatch '^([0-9a-f]{64}) [ *](LICENSE|Building8\.ReferenceData\.[a-zA-Z0-9.-]+\.nupkg)$') {
        throw 'Unexpected checksum entry.'
    }
    $expected, $file = $Matches[1], $Matches[2]
    if ((Get-FileHash -Algorithm SHA256 -LiteralPath $file -ErrorAction Stop).Hash -ne $expected) {
        throw "Checksum mismatch for $file"
    }
    Write-Output "OK  $file"
}
```

Expect seven successful checks. Hashes identify changed bytes. They cannot establish the identity of the builder. If anything differs, stop and investigate the run before using the packages. Follow the [security policy](../../SECURITY.md) for suspected tampering.

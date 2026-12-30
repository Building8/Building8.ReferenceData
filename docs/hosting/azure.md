# Azure Container Apps example

The [Bicep template](../../deploy/azure/main.bicep) targets an Azure public-cloud resource group. It defines an isolated operator job, a versioned Blob container and an optional public HTTPS app. The [example parameters](../../deploy/azure/example.bicepparam) contain deliberately unusable image references and identity settings. The [local demo](../../README.md) needs none of this.

## Verify locally

Run from the repository root with the standalone Bicep CLI and a POSIX shell.

```sh
mkdir -p artifacts
bicep build deploy/azure/main.bicep --no-restore --outfile artifacts/azure-template.json
bicep build-params deploy/azure/example.bicepparam --no-restore --outfile artifacts/azure-parameters.json
sh -n deploy/azure/operator.sh
sh deploy/azure/test-operator.sh
```

On Windows, the Azure CLI installation may place the binary at `$HOME/.azure/bin/bicep.exe`. The two compilations passed locally with Bicep 0.43.8. Fourteen shell tests use a stub CLI to check job commands and reject malformed release IDs, correction settings and ETags before any transfer. No resource was provisioned. Cloud IAM, image pulls, networking, the Blob service, and live job and replica behavior remain unverified.

## Configure an environment

Copy `deploy/azure/example.bicepparam` to `deploy/azure/private/review.bicepparam` in the ignored `private` directory. Change its first line to `using '../main.bicep'`. Replace the example images, location, issuer, audience, scope and source ID. Keep credentials out of parameter files. Leave `serve = false` until the catalogue passes review.

Add only the overrides needed for the workload. For example, `param refreshIntervalSeconds = 900` polls every 15 minutes. Run `bicep build-params deploy/azure/private/review.bicepparam --no-restore --outfile artifacts/review-parameters.json` to compile the local settings without provisioning anything.

| Bicep parameter | Default | Meaning and accepted range |
|---|---:|---|
| `operatorTimeoutSeconds` | 3600 | Time allowed for a manual job, in seconds. Must be positive. |
| `refreshIntervalSeconds` | 300 | Seconds between approved catalogue checks, 30–86400. |
| `requestsPerMinute` | 600 | Shared request budget per replica, 1–2147483647. |
| `maxRequestBodyBytes` | 1048576 | Maximum request body in bytes, 1–16777216. |
| `maxConcurrentConnections` | 256 | Connection cap per replica, 1–65535. |
| `requestHeadersTimeoutSeconds` | 15 | Seconds allowed for request headers, 1–120. |
| `tokenClockSkewSeconds` | 30 | Allowed token validation clock skew in seconds, 0–30. |
| `maxVerificationAgeDays` | 30 | `REFERENCE_MAX_AGE_DAYS` for queries without a date or release, 0–30 dataset-local days. Zero requires same-day verification. |
| `comparisonWaitSeconds` | 10 | `REFERENCE_COMPARISON_WAIT_SECONDS` limits time in the comparison queue, 1–120 seconds. |
| `logRetentionDays` | 30 | [Log Analytics retention](https://learn.microsoft.com/en-us/azure/azure-monitor/logs/data-retention-configure), 30–730 days. |
| `softDeleteDays` | 30 | Recovery window for [blobs](https://learn.microsoft.com/en-us/azure/storage/blobs/soft-delete-blob-enable) and [containers](https://learn.microsoft.com/en-us/azure/storage/blobs/soft-delete-container-enable), 1–365 days. |

The template passes the request, refresh, token and query settings to the [Host](host.md#hosted-protection). The same internal port serves ingress and both probes. Keep the public HTTPS origin and private listener distinct.

## Topology and access

- The manually triggered [job](https://learn.microsoft.com/en-us/azure/container-apps/jobs) runs the CLI image with [operator.sh](../../deploy/azure/operator.sh). Its user-assigned identity has Storage Blob Data Contributor on the one catalogue container. A separate identity gives the Host Storage Blob Data Reader at that scope. The [built-in roles](https://learn.microsoft.com/en-us/azure/role-based-access-control/built-in-roles/storage) give the writer delete rights too. Only trusted release operators should have permission to start or edit the job, since execution overrides can change the image and use its identity.
- The storage account disables anonymous Blob access and shared keys. Its HTTPS endpoint remains network-reachable. The job and host select their identities through `BlobIdentityClientId` and use the `BlobContainer` URL without secrets or query parameters. Add private networking and appropriate egress restrictions for a deployment requiring network isolation.
- The app expects the exact public origin derived from its environment domain. [Container Apps ingress](https://learn.microsoft.com/en-us/azure/container-apps/ingress-overview) terminates TLS and sets the forwarded protocol header. Keep the unencrypted container port isolated behind that ingress. Read [host configuration](host.md) before changing access settings. The supplied ingress leaves the anonymous health and readiness probes reachable.
- Each replica uses disposable local storage under `/tmp/catalogue`. No SQLite database or private source cache is uploaded. Each replica refreshes on startup and at the configured interval, checks catalogue and release hashes, and builds a fresh local SQLite file. A failed refresh keeps the last healthy revision and reports `stale: true` at `/ready`. Without a usable revision, readiness returns 503. Liveness at `/health` remains independent. The template begins with one replica. Before scaling out, verify revision consistency and cursor behavior across a rolling update and size local disk for the retained revisions.
- The template connects [Azure Monitor diagnostics](https://learn.microsoft.com/en-us/azure/container-apps/log-options) to a Log Analytics workspace. Restrict access to logs containing operator review metadata. Compute, log ingestion, retained versions and storage can incur charges.

## Staging and controlled promotion

These steps describe operation in a separately authorized Azure environment. Do not use the synthetic demo as a government release.

1. Supply reviewed, anonymously pullable Linux image digests from the Docker `cli` and `host` targets. For a private registry, add separate registry authentication first. Set the exact HTTPS issuer, audience, scope and reviewed source ID. Begin with `serve = false`. The template outputs the Blob URL, job name and future public origin. Register the exact public origin plus `/mcp` as the MCP resource in the external authorization server.
2. Start the manual job with no overrides. It downloads the pinned edition, stages it, emits quality diagnostics and exits. A blocked import exits nonzero. There is no automatic promotion. The temporary files disappear with the execution. Preserve the source, report and approval evidence privately by independently reproducing the import using the [local operator workflow](../development/runbook.md).
3. Review coverage, row reconciliation, warnings, export hashes, attribution and redistribution rights. Record the full release ID. For a correction provide `SUPERSEDES` and `CORRECTION_REASON` consistently to both executions. An unexplained payload change, uncertain rights or a failing quality check stops promotion.
4. Start a **separate** manual execution with the same source and image digest. Copy the job’s entire existing template into the execution override, keeping its identity configuration, image, command, resources and original environment variables. Append two environment entries like those below. Use `new` only when the container has no pointer. For an existing catalogue, read the ETag of `current.json` at review time and preserve the surrounding double quotes. See [job override semantics](https://learn.microsoft.com/en-us/azure/container-apps/jobs#start-a-job-execution-on-demand).

```yaml
- name: APPROVED_RELEASE
  value: '<reviewed lower-case SHA-256 release ID>'
- name: EXPECTED_ETAG
  value: '"0x8D1234"'
```

5. For an existing catalogue, the script first runs `blob-refresh` to restore approved history. It re-imports and requires the identical staged digest before invoking `validate`, `promote` and `blob-upload`. The uploader creates missing immutable files, verifies byte equality on retries and updates `current.json` last. Bootstrap uses `If-None-Match: *`. Updates use the reviewed ETag in `If-Match`. A [412 response](https://learn.microsoft.com/en-us/azure/storage/blobs/concurrency-manage#optimistic-concurrency) means the pointer changed. Inspect the new catalogue and re-review any conflicting changes before another attempt.
6. Enable `serve = true` after the first valid pointer exists. Confirm readiness, verify an authenticated pinned lookup against the manifest and make sure unauthenticated data requests fail. If an execution was interrupted, compare existing immutable file hashes before retrying. Rebuilding later can change fetch timestamps in a manifest. Investigate conflicts and preserve orphaned files for recovery. Never overwrite a conflicting immutable object to force a retry.

## Rollback and retention

Record the last working revision, the Blob pointer version and its ETag on every change. Stop concurrent promotions before recovery. Read the previously approved pointer version, verify its exact catalogue and referenced release checksums, and confirm the local rebuild and operator approval. Restore the old pointer’s JSON value as a new version of `current.json` using `If-Match` with the **current** ETag. A mismatch requires a fresh review. Confirm refresh, a pinned record and readiness on each replica. This is a controlled Blob operation. The local CLI `rollback` alone only changes its local pointer.

The template enables [Blob versioning](https://learn.microsoft.com/en-us/azure/storage/blobs/versioning-overview) and soft deletion for blobs and containers. It sets no automatic expiry for historical versions. Immutability is enforced by the uploader’s write behavior. Configure storage-level retention separately when required. Preserve all approved files, historical downloads, current and rollback catalogues and any referenced pointer versions before considering cleanup. Archive private source bytes and operator evidence separately from the serving container.

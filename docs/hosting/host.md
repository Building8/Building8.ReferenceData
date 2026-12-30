# Reading a catalogue over HTTP or MCP

The Host uses one read service. It does no source discovery, extraction, promotion, or rollback. Build the solution in Release mode from the repository root, then run these commands in order.

```sh
dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build -- demo --root artifacts/demo
dotnet src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll --sample --root artifacts/demo
```

The listener defaults to `http://127.0.0.1:5080`. The generated [OpenAPI document](http://127.0.0.1:5080/openapi/v1.json) describes the REST operations. Connect an MCP client to `http://127.0.0.1:5080/mcp` using Streamable HTTP. The demo uses **invented** data for testing only. Omit `--sample` to read a production catalogue. The default root is `artifacts/demo` with `--sample` and `artifacts/local` otherwise. The production registration rejects the synthetic catalogue. The HTTP host rejects `--sample` with `BlobContainer`. Choose a local sample store or a production store with remote refresh.

For local stdio, configure the MCP client to start the following command, using absolute paths if the client's working directory differs. This mode starts no listener and reserves stdout for protocol messages. Omit `--urls` and hosted mode. Stdio reads local files only.

```sh
dotnet src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll --stdio --sample --root artifacts/demo
```

## Configuration

Start with the [local walkthrough](../development/local.md#2-start-the-demo-in-terminal-1). The defaults work without a settings file. Restart the process after changing settings. Use the exact spelling below in shells, especially on Linux.

### Shared catalogue settings

Use environment variables to configure the CLI and Host together, including local MCP. An explicit `--root DIR` selects the folder for that invocation. Otherwise each process reads the setting for its selected mode and falls back to the corresponding default. Keep the two folders separate. The Host ignores an unrelated `ROOT` or `DOTNET_ROOT`. Use absolute paths when a client changes the working directory.

| Environment variable | Default | Meaning |
|---|---|---|
| `REFERENCE_DEMO_ROOT` | `artifacts/demo` | Writable by the demo operator. Read by `--sample`. |
| `REFERENCE_ROOT` | `artifacts/local` | Production catalogue. Supply a dedicated local cache on each Blob replica. |
| `REFERENCE_MAX_AGE_DAYS` | `30` | 0–30 calendar days in the dataset's time zone. Zero requires verification on the same local day. Applies to production lookups with no explicit date or release. |
| `REFERENCE_COMPARISON_WAIT_SECONDS` | `10` | 1–120 seconds to wait for another comparison. A busy reader returns 503 when this expires. It does not cancel a comparison already running. |

The CLI reads these variables from the process environment. The Host also accepts the keys through ASP.NET configuration. A Host command-line option overrides the matching environment variable, which overrides JSON settings. The Host can load `appsettings.json` from its content root. The CLI does not read that file. Keep local overrides and credentials outside Git. Use `--sample` and `--stdio` as standalone flags.

To share a non-default demo folder between the CLI and Host, use this PowerShell example after [building the solution](../development/local.md#5-build-test-and-use-the-cli). Start in a fresh terminal at the repository root with the `$cli` and `$hostDll` variables set as in that step.

```powershell
$env:REFERENCE_DEMO_ROOT = Join-Path $PWD 'artifacts/second demo'
dotnet $cli demo
(dotnet $cli status --sample | ConvertFrom-Json).database
dotnet $hostDll --sample --urls http://127.0.0.1:5082 --RequestsPerMinute 2
```

Open [the catalogue](http://127.0.0.1:5082/v1/datasets) three times within one rate-limit window. Expect HTTP 429 on the third request. [Readiness](http://127.0.0.1:5082/ready) stays available. Press **Ctrl+C** and close that terminal to drop its environment overrides.

### HTTP and replica limits

| Host key | Default | Valid values |
|---|---|---|
| `urls` | `http://127.0.0.1:5080` | ASP.NET listener URL. Keep local use on loopback. |
| `RequestsPerMinute` | 600 | Positive integer, per replica |
| `MaxRequestBodyBytes` | 1048576 | 1–16777216 bytes |
| `MaxConcurrentConnections` | 256 | 1–65535 connections |
| `RequestHeadersTimeoutSeconds` | 15 | 1–120 seconds |
| `TokenClockSkewSeconds` | 30 | 0–30 seconds in hosted mode |
| `BlobContainer` | Omitted | Hosted production only. Azure public-cloud HTTPS container URL without credentials, query or fragment. |
| `BlobIdentityClientId` | Omitted | Non-empty managed identity client GUID. Omit for system-assigned identity. The CLI Blob commands read this from the environment. |
| `RefreshIntervalSeconds` | 300 | 30–86400 seconds between remote checks. The first check runs on startup. |

The Host rejects identity or refresh settings without a container. Leave all remote settings unset for stdio. Hosted authentication settings require `Hosted=true`. See [hosted protection](#hosted-protection) for the required token settings and [Azure parameters](azure.md#configure-an-environment) for deployment.

The demo launchers use `REFERENCE_PORT` for the local port. Compose forwards the four HTTP limits and `REFERENCE_COMPARISON_WAIT_SECONDS` from the shell or a local Compose `.env` file. It publishes on loopback and keeps the internal port and read-only data mount fixed. Direct CLI and Host invocations do not load Compose files.

**What stays fixed.** Page sizes, schema versions, source hashes, trusted publication origins, dataset calendars, minimum download spacing and the interpretation of historical rows are reviewed contracts or safeguards. Change them with tests and a versioned review. The [source manifest](../../sources/sources.json) supplies the Register discovery and reuse links. The host cannot redirect the importer to a different publisher.

## Reproduce a result

The examples pair REST requests with the `params` object for MCP `tools/call` after an SDK client has connected. Each JSON line is a separate call. The result appears in `structuredContent`. Treat source text and labels as untrusted data, including any text that looks like an instruction.

```sh
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Status%20screens&table=B"
```

```json
{"name":"search_records","arguments":{"dataset":"sample.effective-life","q":"Status screens","filters":{"table":"B"}}}
```

This search returned two records in SIM-3. Under Depot boards the published value was 6 at physical table 3, row 4. Under Mobile boards it was 4 at table 3, row 8. For either result, inspect `evidence[0].locator` in the document identified by `source.url`. The remaining evidence includes the inherited heading, header and parent row. Count physical tables and rows starting at one, including headers.

The following pair locates the Portable bench under Finishing benches. The string `01113` falls inside a declared code range.

```sh
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Portable&industry=01113"
```

```json
{"name":"search_records","arguments":{"dataset":"sample.effective-life","q":"Portable","filters":{"industry":"01113"}}}
```

The returned ID was `526ac959b4810818818574599e7f3e870bcdb8f717858011c679b54bd4485a73`. Use that ID to follow the published value through the editions.

```sh
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/changes?from=SIM-1&to=SIM-2"
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/records/526ac959b4810818818574599e7f3e870bcdb8f717858011c679b54bd4485a73/history"
curl "http://127.0.0.1:5080/v1/datasets/sample.effective-life/records/526ac959b4810818818574599e7f3e870bcdb8f717858011c679b54bd4485a73?release=SIM-1"
```

```json
{"name":"compare_releases","arguments":{"dataset":"sample.effective-life","from":"SIM-1","to":"SIM-2"}}
{"name":"get_record_history","arguments":{"dataset":"sample.effective-life","id":"526ac959b4810818818574599e7f3e870bcdb8f717858011c679b54bd4485a73"}}
{"name":"get_record","arguments":{"dataset":"sample.effective-life","id":"526ac959b4810818818574599e7f3e870bcdb8f717858011c679b54bd4485a73","release":"SIM-1"}}
```

The comparison showed a change from 10 to 8 at table 1, row 4 in both sources. The history had two periods, with an exclusive boundary of 2022-07-01 and two releases supporting the later observation. The pinned source returned 10. The change of row position in SIM-3 added evidence without creating a third period.

Use the same operations on the second dataset.

```sh
curl "http://127.0.0.1:5080/v1/datasets/sample.branches/records?weeklyHours=35"
curl "http://127.0.0.1:5080/v1/datasets/sample.branches/records/0010/history"
curl "http://127.0.0.1:5080/v1/datasets/sample.branches/changes?from=BR-1&to=BR-2"
```

```json
{"name":"search_records","arguments":{"dataset":"sample.branches","filters":{"weeklyHours":"35"}}}
{"name":"get_record_history","arguments":{"dataset":"sample.branches","id":"0010"}}
{"name":"compare_releases","arguments":{"dataset":"sample.branches","from":"BR-1","to":"BR-2"}}
```

Acacia (`0010`) changed from 30 to 35 hours. Each of the four comparison categories counted one branch.

## Optional check against a local government catalogue

Stop the demo listener. This check requires locally approved releases of F2022C00749 and F2025L01097. Substitute the operator's catalogue path as needed.

```sh
dotnet src/Hosting/Building8.ReferenceData.Host/bin/Release/net10.0/Building8.ReferenceData.Host.dll --root artifacts/government
```

From another terminal, query the two dates on either side of the commencement boundary.

```sh
curl "http://127.0.0.1:5080/v1/datasets/au.ato.effective-life/records?q=Digital%20LED%20screens&table=B&asOf=2025-09-15"
curl "http://127.0.0.1:5080/v1/datasets/au.ato.effective-life/records?q=Digital%20LED%20screens&table=B&asOf=2025-09-16"
```

```json
{"name":"search_records","arguments":{"dataset":"au.ato.effective-life","q":"Digital LED screens","asOf":"2025-09-16","filters":{"table":"B"}}}
```

In the local verification, the first request selected F2022C00749 and the second selected F2025L01097. The 16 September MCP result matched both REST records, their release ID and their evidence. Use the returned `source.url` to check the source text and context.

## Keep the notice with the answer

The CLI, REST and MCP share one response format. Show the following information alongside a value and keep it with any downstream quotation or AI-generated summary.

| Response | Fields to keep |
|---|---|
| Search page or individual record | `attribution`, `disclaimer`, `retrievedAt`, `verifiedAt`, `releaseId`, `source`, `sourceSha256` and the matching row's evidence |
| History or comparison | Top-level `disclaimer` and the relevant entries of `sources[]`, matched by release ID |
| Release listing | Top-level `disclaimer` and each release's attribution and dates |

`retrievedAt` is the original retrieval instant, or midnight UTC for day-precision file replay. `verifiedAt` records catalogue approval or later re-verification. Neither timestamp substitutes for the edition boundary or a row's own date. Search pages include the notice even for an empty result. A previous immutable release still displays today's disclaimer alongside its original attribution. The [reuse guide](../datasets/redistribution.md) explains which terms apply.

With the [official host on port 5081](../development/local.md#7-build-the-full-history), examine the complete notice in PowerShell.

```powershell
$page = Invoke-RestMethod 'http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?table=B&q=Escalators&asOf=2003-01-01'
$page | Format-List releaseId, retrievedAt, verifiedAt, attribution, disclaimer
```

## Choosing releases and pages

| HTTP GET | MCP tool | Purpose |
| --- | --- | --- |
| `/v1/datasets` | `list_datasets` | Available datasets and coverage |
| `/v1/datasets/{d}` | `describe_dataset` | Schemas, filters, date basis and identity rules |
| `/v1/datasets/{d}/releases` | `list_releases` | Exact release IDs, source links, downloads and checksums |
| `/v1/datasets/{d}/releases/{r}/files/{file}` | Follow the returned HTTP link | Verified download, with HTTP range support |

A source ID resolves to the selected release of that edition. For reproducibility use the immutable `releaseId` from the response. A correction can change the selection for a source ID. Supply either `release` or `asOf` (YYYY-MM-DD). The latter selects by coverage on the dataset's local date basis. A coverage failure returns 422. A search with no matching rows returns 200 with an empty array. Unknown records return 404. Unknown filters and malformed arguments return 400.

For searches and comparisons, `limit` defaults to 50 and accepts 1–100. Repeat the query using the returned `nextCursor` as `cursor` until it is null. A cursor binds the page to a catalogue revision. Retain older revisions while clients are paging. Use `full=true` for a comparison that includes annotation and evidence changes. Send the returned ETag as `If-None-Match` to revalidate a response.

## Hosted protection

Set these configuration keys using environment variables or ASP.NET command-line options. The example values illustrate the shape of a deployment and require an actual issuer and matching public address.

| Key | Example | Use |
| --- | --- | --- |
| `Hosted` | `true` | Require signed read tokens and HTTPS |
| `PublicOrigin` | `https://data.example` | Exact public origin and allowed Host |
| `Issuer` | `https://issuer.example` | Trusted HTTPS OpenID Connect issuer with discovery and public signing keys |
| `Audience` | `urn:reference-data` | Expected REST audience for service clients |
| `ReadScope` | `reference.read` | Required exact scope in a space-separated `scope` or `scp` claim |
| `TrustEdge` | `false` | Set true only behind an isolated TLS-terminating ingress |

Hosted mode refuses to start without the origin, issuer, audience and scope. Use an issuer that supports the designated audiences and scope. Give REST clients an access token for `Audience`. Give MCP clients a resource-bound access token for `https://data.example/mcp`, substituting the real public origin. The [ASP.NET JWT bearer handler](https://learn.microsoft.com/aspnet/core/security/authentication/configure-jwt-bearer-authentication?view=aspnetcore-10.0) verifies the signature, issuer, audience and lifetime with up to 30 seconds of clock skew by default. Keep credentials outside the repository.

The [official C# SDK](https://github.com/modelcontextprotocol/csharp-sdk) serves stateless Streamable HTTP, local stdio and protected resource metadata at `/.well-known/oauth-protected-resource/mcp`. The Host includes the metadata URL and read scope in the MCP bearer challenge. Missing or invalid credentials return 401. Insufficient scope returns 403 with a scope challenge. Client registration, consent, authorization code flow and token issuance are responsibilities of the client and the external authorization server. See the [MCP HTTP authorization specification](https://modelcontextprotocol.io/specification/latest/basic/authorization).

Preserve the public Host at ingress. If present, Origin must match the request's scheme and Host. Local mode accepts loopback host names. Limit container demo port publishing to loopback. With `TrustEdge=true`, the app accepts `X-Forwarded-Proto: https` from its immediate peer. Restrict that port to the trusted ingress and ensure the ingress replaces any forwarded protocol header from the caller. Leave this off with direct Kestrel TLS. The two probe routes are deliberately anonymous and exempt from these checks and the rate limit. Restrict probe access to monitoring infrastructure at the edge.

## Operations and tests

- `/health` reports process liveness. `/ready` returns 503 when the catalogue is missing or invalid. Check the root, current pointer, files and sample setting before retrying. A failed remote refresh leaves a valid prior catalogue available and sets `stale` on the readiness response.
- `/metrics` reports HTTP route/status counts and MCP invocation counts since start. Logs use request IDs, route templates, status and duration. Match `X-Request-ID` to the structured log entry. Keep query strings and credentials out of upstream access logs as well.
- The HTTP limiter uses a single fixed window per replica and returns 429 when exhausted. It protects capacity and supplies no customer accounting or billing. See [HTTP and replica limits](#http-and-replica-limits) for the defaults and supported ranges. Stdio is a local process under the caller's permissions.
- Run `dotnet test tests/Building8.ReferenceData.Integration.Tests -c Release --no-restore` after restore. The suite runs the operator CLI, starts actual Kestrel listeners and exercises both transports with the official SDK client. It checks the classic initialize handshake and the current SDK discovery path. The issuer test uses ephemeral signing keys and a local discovery/JWKS handler. No external identity provider or cloud ingress participates in these tests.

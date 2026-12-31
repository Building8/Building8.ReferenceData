# Dependency review

The 13 project lock files resolve **70 external package and version pairs** for .NET 10. The package-level review found 53 under MIT, 16 under Apache-2.0 and one public-domain SQLite distribution. These are compatible with the project's choice of Apache-2.0 for original code, subject to each component's own terms. The [Apache Software Foundation's compatibility guidance](https://www.apache.org/legal/resolved.html) treats both Apache-2.0 and MIT as permissive. The [SQLite authors](https://www.sqlite.org/copyright.html) describe their public-domain dedication and jurisdictional considerations.

## What was checked

For every external entry in `src`, `samples` and `tests`, the resolved version and lock-file content hash matched the restored NuGet metadata. The review used 66 SPDX licence declarations in the packages' `.nuspec` files plus these four checks.

- Apache.Arrow 22.1.0 includes `LICENSE.txt` with Apache-2.0 terms and a FlatBuffers attribution.
- SQLite 3.53.4 includes a public-domain declaration in `LICENSE.txt`. Its managed wrappers have separate licences.
- System.Security.Cryptography.ProtectedData 4.5.0 includes MIT terms in `LICENSE.TXT`.
- xunit.abstractions 2.0.3 links to the [xUnit licence](https://raw.githubusercontent.com/xunit/xunit/master/license.txt), which also describes MIT-licensed imports.

The project deliberately pins [JsonSchema.Net 8.0.5](https://www.nuget.org/packages/JsonSchema.Net/8.0.5) with MIT-licensed dependencies. The later 9.7.3 package and its JSON helper packages carry a binary maintenance-fee agreement. See the [publisher's funding terms](https://github.com/json-everything/json-everything#project-funding--sponsorship). Check the actual package licence before upgrading, including the resolved helper libraries.

## Before redistribution

Keep the [MIT](https://opensource.org/license/mit) copyright and permission text with redistributed copies. For [Apache-2.0](https://www.apache.org/licenses/LICENSE-2.0) components include the licence, retain applicable notices and mark modified files. Review each package's bundled third-party notices, including Microsoft's `THIRD-PARTY-NOTICES.TXT` files, and collect the notices that apply to the specific files being shipped. Keep test tools out of deliverable images. This inventory covers NuGet dependencies only. Recheck the actual binary bundle, runtime and base image before distributing a container. Government documents and generated data have separate terms.

## Recheck a change

### NuGet

Change [central versions](../../Directory.Packages.props) on a review branch. A bot can update the direct project's lock and leave consuming projects on the previous version. If locked restore reports `NU1004` after a deliberate update, regenerate the entire solution once from the repository root.

```sh
dotnet restore Building8.ReferenceData.slnx --force-evaluate
git diff -- Directory.Packages.props '*/packages.lock.json'
```

Review every changed version, hash, dependency and licence. Compare the branch with `main` as well if the bot already committed some changes. Include every affected lock file in the same PR. Keep normal builds and CI in locked mode.

```sh
dotnet restore Building8.ReferenceData.slnx --locked-mode
dotnet build Building8.ReferenceData.slnx -c Release --no-restore -warnaserror
dotnet test Building8.ReferenceData.slnx -c Release --no-build
dotnet list Building8.ReferenceData.slnx package --include-transitive --no-restore
dotnet nuget locals global-packages --list
```

In the reported package directory, inspect `<lowercase-id>/<version>/*.nuspec`. Follow the licence file or URL whenever the package omits an SPDX expression. Recheck all frameworks and any newly introduced runtime-specific locks. Keep the named versions below in sync. Each link opens the exact NuGet package version.

### Docker

The [Dockerfile](../../deploy/docker/Dockerfile) pins the SDK and ASP.NET images by multi-platform digest. The 10.0 tags match [SDK selection](../../global.json) and the [target framework](../../Directory.Build.props). To review a refresh, compare the top-level `Digest` for each image with the proposed pin. A platform-specific digest would restrict the build to one architecture.

```sh
docker buildx imagetools inspect mcr.microsoft.com/dotnet/sdk:10.0
docker buildx imagetools inspect mcr.microsoft.com/dotnet/aspnet:10.0
```

Run the [local container checks](local.md) after updating the pins. The [Dependabot configuration](../../.github/dependabot.yml) groups these images and defers routine major upgrades to a coordinated SDK, runtime, CI and framework migration. It also defers routine JsonSchema.Net major upgrades for licence review. Review security alerts separately.

## Package inventory

### Application libraries and tools

| Package | Resolved version | Licence |
| --- | --- | --- |
| AngleSharp | [1.11.4](https://www.nuget.org/packages/AngleSharp/1.11.4) | MIT |
| Azure.Identity | [1.21.0](https://www.nuget.org/packages/Azure.Identity/1.21.0) | MIT |
| Azure.Storage.Blobs | [12.30.2](https://www.nuget.org/packages/Azure.Storage.Blobs/12.30.2) | MIT |
| JsonSchema.Net | [8.0.5](https://www.nuget.org/packages/JsonSchema.Net/8.0.5) | MIT |
| Microsoft.AspNetCore.Authentication.JwtBearer | [10.0.16](https://www.nuget.org/packages/Microsoft.AspNetCore.Authentication.JwtBearer/10.0.16) | MIT |
| Microsoft.AspNetCore.OpenApi | [10.0.16](https://www.nuget.org/packages/Microsoft.AspNetCore.OpenApi/10.0.16) | MIT |
| Microsoft.Data.Sqlite | [11.0.1](https://www.nuget.org/packages/Microsoft.Data.Sqlite/11.0.1) | MIT |
| ModelContextProtocol.AspNetCore | [2.5.0](https://www.nuget.org/packages/ModelContextProtocol.AspNetCore/2.5.0) | Apache-2.0 |
| SQLitePCLRaw.bundle_e_sqlite3 | [3.0.5](https://www.nuget.org/packages/SQLitePCLRaw.bundle_e_sqlite3/3.0.5) | Apache-2.0 |

### Transitive dependencies

| Package | Resolved version | Licence |
| --- | --- | --- |
| Apache.Arrow | [22.1.0](https://www.nuget.org/packages/Apache.Arrow/22.1.0) | Apache-2.0 |
| Azure.Core | [1.60.0](https://www.nuget.org/packages/Azure.Core/1.60.0) | MIT |
| Azure.Storage.Common | [12.29.1](https://www.nuget.org/packages/Azure.Storage.Common/12.29.1) | MIT |
| Humanizer.Core | [3.0.1](https://www.nuget.org/packages/Humanizer.Core/3.0.1) | MIT |
| Json.More.Net | [2.2.0](https://www.nuget.org/packages/Json.More.Net/2.2.0) | MIT |
| JsonPointer.Net | [6.0.1](https://www.nuget.org/packages/JsonPointer.Net/6.0.1) | MIT |
| Microsoft.Bcl.AsyncInterfaces | [10.0.9](https://www.nuget.org/packages/Microsoft.Bcl.AsyncInterfaces/10.0.9) | MIT |
| Microsoft.Bcl.Cryptography | [10.0.16](https://www.nuget.org/packages/Microsoft.Bcl.Cryptography/10.0.16) | MIT |
| Microsoft.Data.Sqlite.Core | [11.0.1](https://www.nuget.org/packages/Microsoft.Data.Sqlite.Core/11.0.1) | MIT |
| Microsoft.Extensions.AI.Abstractions | [11.1.0](https://www.nuget.org/packages/Microsoft.Extensions.AI.Abstractions/11.1.0) | MIT |
| Microsoft.Extensions.Caching.Abstractions | [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Caching.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.Configuration.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Configuration.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.DependencyInjection.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.DependencyInjection.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.Diagnostics.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Diagnostics.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.FileProviders.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.FileProviders.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.FileProviders.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.Hosting.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Hosting.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Hosting.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.Logging.Abstractions | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Logging.Abstractions/11.0.1) | MIT |
| Microsoft.Extensions.Options | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Options/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Options/11.0.1) | MIT |
| Microsoft.Extensions.Primitives | [10.0.9](https://www.nuget.org/packages/Microsoft.Extensions.Primitives/10.0.9), [11.0.1](https://www.nuget.org/packages/Microsoft.Extensions.Primitives/11.0.1) | MIT |
| Microsoft.Identity.Client | [4.84.2](https://www.nuget.org/packages/Microsoft.Identity.Client/4.84.2) | MIT |
| Microsoft.Identity.Client.Extensions.Msal | [4.84.2](https://www.nuget.org/packages/Microsoft.Identity.Client.Extensions.Msal/4.84.2) | MIT |
| Microsoft.IdentityModel.Abstractions | [8.14.0](https://www.nuget.org/packages/Microsoft.IdentityModel.Abstractions/8.14.0), [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.Abstractions/8.19.2) | MIT |
| Microsoft.IdentityModel.JsonWebTokens | [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.JsonWebTokens/8.19.2) | MIT |
| Microsoft.IdentityModel.Logging | [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.Logging/8.19.2) | MIT |
| Microsoft.IdentityModel.Protocols | [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols/8.19.2) | MIT |
| Microsoft.IdentityModel.Protocols.OpenIdConnect | [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.Protocols.OpenIdConnect/8.19.2) | MIT |
| Microsoft.IdentityModel.Tokens | [8.19.2](https://www.nuget.org/packages/Microsoft.IdentityModel.Tokens/8.19.2) | MIT |
| Microsoft.OpenApi | [2.13.0](https://www.nuget.org/packages/Microsoft.OpenApi/2.13.0) | MIT |
| ModelContextProtocol | [2.5.0](https://www.nuget.org/packages/ModelContextProtocol/2.5.0) | Apache-2.0 |
| ModelContextProtocol.Core | [2.5.0](https://www.nuget.org/packages/ModelContextProtocol.Core/2.5.0) | Apache-2.0 |
| SQLite | [3.53.4](https://www.nuget.org/packages/SQLite/3.53.4) | Public domain |
| SQLitePCLRaw.config.e_sqlite3 | [3.0.5](https://www.nuget.org/packages/SQLitePCLRaw.config.e_sqlite3/3.0.5) | Apache-2.0 |
| SQLitePCLRaw.core | [3.0.5](https://www.nuget.org/packages/SQLitePCLRaw.core/3.0.5) | Apache-2.0 |
| SQLitePCLRaw.provider.e_sqlite3 | [3.0.5](https://www.nuget.org/packages/SQLitePCLRaw.provider.e_sqlite3/3.0.5) | Apache-2.0 |
| System.ClientModel | [1.14.0](https://www.nuget.org/packages/System.ClientModel/1.14.0) | MIT |
| System.Diagnostics.DiagnosticSource | [11.0.1](https://www.nuget.org/packages/System.Diagnostics.DiagnosticSource/11.0.1) | MIT |
| System.IdentityModel.Tokens.Jwt | [8.19.2](https://www.nuget.org/packages/System.IdentityModel.Tokens.Jwt/8.19.2) | MIT |
| System.IO.Hashing | [10.0.9](https://www.nuget.org/packages/System.IO.Hashing/10.0.9) | MIT |
| System.Memory.Data | [10.0.9](https://www.nuget.org/packages/System.Memory.Data/10.0.9) | MIT |
| System.Security.Cryptography.ProtectedData | [4.5.0](https://www.nuget.org/packages/System.Security.Cryptography.ProtectedData/4.5.0) | MIT |

### Test-only packages

| Package | Resolved version | Licence |
| --- | --- | --- |
| Microsoft.CodeCoverage | [18.13.0](https://www.nuget.org/packages/Microsoft.CodeCoverage/18.13.0) | MIT |
| Microsoft.NET.Test.Sdk | [18.13.0](https://www.nuget.org/packages/Microsoft.NET.Test.Sdk/18.13.0) | MIT |
| Microsoft.TestPlatform.ObjectModel | [18.13.0](https://www.nuget.org/packages/Microsoft.TestPlatform.ObjectModel/18.13.0) | MIT |
| Microsoft.TestPlatform.TestHost | [18.13.0](https://www.nuget.org/packages/Microsoft.TestPlatform.TestHost/18.13.0) | MIT |
| xunit | [2.9.3](https://www.nuget.org/packages/xunit/2.9.3) | Apache-2.0 |
| xunit.abstractions | [2.0.3](https://www.nuget.org/packages/xunit.abstractions/2.0.3) | Apache-2.0 |
| xunit.analyzers | [1.18.0](https://www.nuget.org/packages/xunit.analyzers/1.18.0) | Apache-2.0 |
| xunit.assert | [2.9.3](https://www.nuget.org/packages/xunit.assert/2.9.3) | Apache-2.0 |
| xunit.core | [2.9.3](https://www.nuget.org/packages/xunit.core/2.9.3) | Apache-2.0 |
| xunit.extensibility.core | [2.9.3](https://www.nuget.org/packages/xunit.extensibility.core/2.9.3) | Apache-2.0 |
| xunit.extensibility.execution | [2.9.3](https://www.nuget.org/packages/xunit.extensibility.execution/2.9.3) | Apache-2.0 |
| xunit.runner.visualstudio | [4.0.2](https://www.nuget.org/packages/xunit.runner.visualstudio/4.0.2) | Apache-2.0 |

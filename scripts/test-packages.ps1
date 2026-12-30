# Run after a Release pack. The consumer lives outside the checkout and uses package references only.
$ErrorActionPreference = 'Stop'
$root = (Resolve-Path "$PSScriptRoot/..").Path
$packages = (Resolve-Path "$root/artifacts/packages").Path
[xml]$props = Get-Content -LiteralPath "$root/Directory.Build.props" -Raw
$frameworks = $props.SelectNodes('/Project/PropertyGroup/TargetFramework')
if ($frameworks.Count -ne 1 -or $frameworks[0].InnerText -cnotmatch '^net[0-9]+\.[0-9]+$') {
    throw 'Expected one .NET target framework in Directory.Build.props.'
}
$targetFramework = $frameworks[0].InnerText
$work = [System.IO.Directory]::CreateTempSubdirectory('b8-packages-')
Copy-Item "$root/global.json", "$root/NuGet.config" -Destination $work.FullName
Push-Location $work.FullName
try {
    $items = Get-ChildItem -LiteralPath $packages -Filter '*.nupkg'
    if ($items.Count -ne 6) { throw "Expected six reusable library packages. Found $($items.Count)." }
    $packageHashes = @{}
    $expectedVersion = $null
    $references = foreach ($item in $items) {
        if ($item.BaseName -notmatch '^(Building8\.ReferenceData\.[A-Za-z.]+)\.(\d+\.\d+\.\d+(?:-nightly\.\d{8}\.\d+\.\d+)?)$') {
            throw $item.Name
        }
        $assembly, $version = $Matches[1], $Matches[2]
        $id = $assembly.ToLowerInvariant()
        if ($packageHashes.ContainsKey($id)) { throw "Duplicate package ID $assembly." }
        $expectedVersion ??= $version
        if ($version -cne $expectedVersion) { throw "Expected version $expectedVersion for $assembly. Found $version." }
        $packageHashes[$id] = (Get-FileHash -LiteralPath $item.FullName -Algorithm SHA256).Hash
        $archive = [System.IO.Compression.ZipFile]::OpenRead($item.FullName)
        try {
            if (!$archive.GetEntry('DISCLAIMER.md')) { throw "Missing data disclaimer in $($item.Name)" }
            $entry = $archive.GetEntry("lib/$targetFramework/$assembly.xml")
            if (!$entry) { throw "Missing XML documentation in $($item.Name)" }
            $stream = $entry.Open()
            try { $doc = [System.Xml.Linq.XDocument]::Load($stream) } finally { $stream.Dispose() }
            if ($doc.Root.Element('assembly').Element('name').Value -ne $assembly -or
                !$doc.Root.Element('members').Element('member')) { throw "Invalid XML documentation in $($item.Name)" }
            Write-Host "$assembly ships XML documentation for $(@($doc.Root.Element('members').Elements('member')).Count) members."
        } finally { $archive.Dispose() }
        '    <PackageReference Include="{0}" Version="[{1}]" />' -f $assembly, $version
    }
    @"
<Project Sdk="Microsoft.NET.Sdk.Web">
  <PropertyGroup>
    <TargetFramework>$targetFramework</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <DefaultItemExcludes>packages/**</DefaultItemExcludes>
  </PropertyGroup>
  <ItemGroup>
$($references -join [Environment]::NewLine)
  </ItemGroup>
</Project>
"@ | Set-Content Consumer.csproj
    @'
using Building8.ReferenceData.Abstractions;
using Building8.ReferenceData.Engine;
using Building8.ReferenceData.Storage.Sqlite;
using Building8.ReferenceData.OpenDepreciation;
using Building8.ReferenceData.Api;
using Building8.ReferenceData.Mcp;
var datasets = new List<IReferenceDataset>().AddOpenDepreciation();
var reads = new Queries(new Catalogue("empty", new SqliteIndex(), datasets));
var services = new ServiceCollection();
services.AddSingleton<IReferenceQueries>(reads);
services.AddReferenceDataApi();
services.AddReferenceDataMcp();
var editions = HistoricalSchedules.AllEditions;
Console.WriteLine($"{datasets.Single().Definition.Name}, {editions.Length} editions, ready={reads.Ready}");
if (reads.Ready || editions.Length != 32 || editions[0].From != new DateOnly(2001, 1, 1)) return 1;
if (editions.Any(e => datasets.Single().ReviewDigestFor(e)?.Length != 64)) return 1;
return 0;
'@ | Set-Content Program.cs
    dotnet nuget add source $packages --name local --configfile NuGet.config
    if ($LASTEXITCODE) { throw 'Failed to register local packages.' }
    dotnet restore Consumer.csproj --configfile NuGet.config --packages "$($work.FullName)/packages"
    if ($LASTEXITCODE) { throw 'Package restore failed.' }
    # NuGet can find the same version on multiple feeds. Check the actual restored bytes before building.
    foreach ($id in $packageHashes.Keys) {
        $restored = "$($work.FullName)/packages/$id/$expectedVersion/$id.$expectedVersion.nupkg"
        if ((Get-FileHash -LiteralPath $restored -Algorithm SHA256).Hash -ne $packageHashes[$id]) {
            throw "Restored $id $expectedVersion differs from the local package."
        }
    }
    dotnet run -c Release --no-restore --project Consumer.csproj
    if ($LASTEXITCODE) { throw 'Package smoke test failed.' }
} finally {
    Pop-Location
    $parent = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd([char[]]'\/')
    if ($work.Parent.FullName -eq $parent -and $work.Name.StartsWith('b8-packages-')) {
        Remove-Item -LiteralPath $work.FullName -Force -Recurse
    }
}

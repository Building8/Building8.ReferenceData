param(
    [string]$Root = $env:REFERENCE_DEMO_ROOT ?? 'artifacts/demo',
    [string]$Port = $env:REFERENCE_PORT ?? '5080'
)
$ErrorActionPreference = 'Stop'
if ([string]::IsNullOrWhiteSpace($Root)) { throw 'Specify a non-empty demo root.' }
if ($Port -notmatch '^[0-9]{1,5}\z' -or [int]$Port -lt 1 -or [int]$Port -gt 65535) {
    throw 'Use a demo port from 1 through 65535.'
}
$Root = [IO.Path]::GetFullPath($Root, $PSScriptRoot)
Push-Location $PSScriptRoot
try {
    if (!(Get-Command dotnet -ErrorAction SilentlyContinue) -or !(dotnet --list-sdks | Select-String '^10\.')) {
        throw 'Install the .NET 10 SDK from https://dotnet.microsoft.com/download/dotnet/10.0 then reopen this terminal.'
    }
    $projects = ([xml](Get-Content -Raw Building8.ReferenceData.slnx)).Solution.Project
    if ($projects | Where-Object { !(Test-Path (Join-Path (Split-Path $_.Path) 'obj/project.assets.json')) }) {
        Write-Host 'First run. Restoring the locked packages from NuGet.'
        dotnet restore Building8.ReferenceData.slnx --locked-mode
        if ($LASTEXITCODE) { throw 'Package restore failed. Check your internet connection and retry.' }
    }
    dotnet build Building8.ReferenceData.slnx --no-restore -c Release --verbosity quiet
    if ($LASTEXITCODE) { throw 'Build failed. Stop any running demo, run dotnet restore --locked-mode and try again.' }
    $demo = dotnet run --project src/Tools/Building8.ReferenceData.Cli -c Release --no-build --no-launch-profile -- demo --root $Root --fixtures "$PSScriptRoot/tests/Fixtures" | ConvertFrom-Json
    if ($LASTEXITCODE) { throw 'Demo import failed.' }
    $url = "http://127.0.0.1:$Port"
    $release = ($demo.releases | Where-Object sourceId -eq 'SIM-2').releaseId
    Write-Host "Synthetic data only. SQLite database at $($demo.database)"
    Write-Host "Example spreadsheet at $Root/releases/$release/effective-life.excel.csv"
    Write-Host "When the server is listening, open $url/v1/datasets"
    Write-Host "Try $url/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2"
    Write-Host "MCP endpoint $url/mcp"
    Write-Host 'Leave this terminal open. Press Ctrl+C to stop.'
    dotnet run --project src/Hosting/Building8.ReferenceData.Host -c Release --no-build --no-launch-profile -- --sample --root $Root --urls $url
    if ($LASTEXITCODE) { throw 'Server stopped unexpectedly. If the port is busy, try pwsh -File ./demo.ps1 -Port 5081.' }
} finally { Pop-Location }

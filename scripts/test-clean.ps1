# PowerShell 7.3+. Exercise the exact Git index without relying on local outputs or untracked files.
#Requires -Version 7.3
param([switch]$UseSh)

$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$source = (Resolve-Path "$PSScriptRoot/..").Path
$work = [System.IO.Directory]::CreateTempSubdirectory('b8-clean-')
Push-Location $source
try {
    $files = git ls-files --cached
    if ($files -notcontains 'Building8.ReferenceData.slnx') { throw 'Run in a checkout or stage the solution before testing the Git index.' }
    foreach ($relative in $files) {
        if ($relative -match '(^|/)(bin|obj|build-brief|artifacts|\.git)/|\.(zip|sqlite)$') {
            throw "Unexpected build or private input $relative"
        }
    }
    git checkout-index --all --prefix="$($work.FullName.Replace('\','/'))/"
    Set-Location $work.FullName
    Write-Output "Checking $($files.Count) source files in $($work.FullName)"

    $listener = [Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback, 0)
    $listener.Start()
    $port = $listener.LocalEndpoint.Port
    $listener.Stop()
    $start = [Diagnostics.ProcessStartInfo]::new()
    # Exercise paths with spaces, keeping this run independent of the caller's demo settings.
    $demoRoot = 'artifacts/clean demo'
    $start.Environment['REFERENCE_DEMO_ROOT'] = $demoRoot
    if ($UseSh) {
        $start.FileName = 'sh'
        $start.Environment['REFERENCE_PORT'] = "$port"
        $start.ArgumentList.Add('./demo.sh')
    } else {
        $start.FileName = 'pwsh'
        foreach ($option in '-NoProfile', '-File', './demo.ps1', '-Port', "$port") { $start.ArgumentList.Add($option) }
    }
    $start.WorkingDirectory = $work.FullName
    $start.UseShellExecute = $false
    $start.CreateNoWindow = $true
    $start.RedirectStandardOutput = $true
    $start.RedirectStandardError = $true
    $process = [Diagnostics.Process]::Start($start)
    $stdout = $process.StandardOutput.ReadToEndAsync()
    $stderr = $process.StandardError.ReadToEndAsync()
    try {
        $url = "http://127.0.0.1:$port"
        $ready = $false
        for ($i=0; $i -lt 240 -and !$process.HasExited; $i++) {
            try { $ready = (Invoke-RestMethod "$url/ready" -TimeoutSec 2).ready } catch { }
            if ($ready) { break }
            Start-Sleep -Milliseconds 500
        }
        if (!$ready) { throw 'Demo did not start.' }
        $dataset = "$url/v1/datasets/sample.effective-life"
        $fixed = Invoke-RestMethod "$dataset/records?q=Fixed&release=SIM-2"
        $ratio = $fixed.records[0].data.lifeYears
        if ($ratio.numerator -ne 40 -or $ratio.denominator -ne 3) { throw 'Demo result mismatch.' }
        $bench = Invoke-RestMethod "$dataset/records?q=Portable&industry=01113"
        $periods = (Invoke-RestMethod "$dataset/records/$($bench.records[0].id)/history").history
        if ($periods.Count -ne 2 -or $periods[0].record.data.lifeYears.numerator -ne 10 -or
            $periods[1].record.data.lifeYears.numerator -ne 8 -or
            $periods[0].observedToExclusive -ne '2022-07-01' -or $periods[1].observedFrom -ne '2022-07-01') {
            throw 'Portable bench history mismatch.'
        }
        $csv = "$demoRoot/releases/$($fixed.releaseId)/effective-life.excel.csv"
        Invoke-WebRequest "$dataset/releases/$($fixed.releaseId)/files/effective-life.excel.csv" -OutFile artifacts/SIM-2.csv
        if ((Get-FileHash $csv).Hash -ne (Get-FileHash artifacts/SIM-2.csv).Hash) { throw 'Spreadsheet mismatch.' }
        Write-Output "Quickstart verified with $($start.FileName). $($fixed.source.sourceId), $($fixed.releaseId), 40/3, history and CSV."
    } finally {
        if (!$process.HasExited) { $process.Kill($true) }
        $process.WaitForExit()
        if (!$ready) { Write-Output $stdout.Result; Write-Output $stderr.Result }
        $process.Dispose()
    }
    dotnet restore Building8.ReferenceData.slnx --locked-mode --verbosity quiet
    dotnet build Building8.ReferenceData.slnx --configuration Release --no-restore --verbosity quiet
    dotnet test Building8.ReferenceData.slnx --configuration Release --no-build
    dotnet pack Building8.ReferenceData.slnx --configuration Release --no-build --output artifacts/packages
} finally {
    Pop-Location
    $parent = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath()).TrimEnd([char[]]'\/')
    if ($work.Parent.FullName -eq $parent -and $work.Name.StartsWith('b8-clean-')) {
        Remove-Item -LiteralPath $work.FullName -Recurse -Force
    }
}

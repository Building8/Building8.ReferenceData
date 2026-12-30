#requires -Version 7.3
<#
.SYNOPSIS
    Replay two date-specific observations for a fictional escalator using the local REST API.
.DESCRIPTION
    Start the host with the complete official catalogue first. No asset IDs are sent to the
    server and no files are written. The reviewed label and context apply only to this example.
.PARAMETER Port
    Local host port. The official catalogue walkthrough uses 5081.
.EXAMPLE
    ./samples/asset-register.ps1 | Format-List
#>
param([ValidateRange(1, 65535)][int] $Port = 5081)
Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$records = "http://127.0.0.1:$Port/v1/datasets/au.ato.effective-life/records"
$label = 'Escalators (machinery and their moving parts)'

function Get-ScheduleObservation {
    param([string] $AsOf)
    $page = Invoke-RestMethod "$($records)?table=B&type=effectiveLife&q=Escalators&asOf=$AsOf" -TimeoutSec 30
    $matchesForAsset = @($page.records | Where-Object {
        $_.label -ceq $label -and $_.data.table -ceq 'B' -and $_.data.path.Count -eq 0
    })
    if ($page.nextCursor -or $matchesForAsset.Count -ne 1) {
        throw "Review the candidate list for $AsOf. The result is incomplete, missing or ambiguous."
    }

    $id = $matchesForAsset[0].id
    $pinned = Invoke-RestMethod "$records/$($id)?release=$($page.releaseId)" -TimeoutSec 30
    $item = $pinned.record
    if ($pinned.releaseId -ne $page.releaseId -or $item.id -ne $id -or $item.label -cne $label) {
        throw 'The pinned response does not match the reviewed record.'
    }
    $years = $item.data.lifeYears
    $evidence = $item.evidence[0]
    [pscustomobject]@{
        Asset = 'DEMO-ESC-01'
        AsOf = $AsOf
        Dataset = $pinned.dataset
        SourceId = $pinned.source.sourceId
        ReleaseId = $pinned.releaseId
        RecordId = $id
        Table = $item.data.table
        Label = $item.label
        Years = "$($years.numerator)/$($years.denominator)"
        Numerator = $years.numerator
        Denominator = $years.denominator
        SourceDateKind = $item.data.sourceDate.kind
        SourceDate = $item.data.sourceDate.value
        SourceUrl = $pinned.source.url
        SourceSha256 = $pinned.sourceSha256
        RetrievedAt = $pinned.retrievedAt
        VerifiedAt = $pinned.verifiedAt
        Attribution = $pinned.attribution
        Disclaimer = $pinned.disclaimer
        Locator = $evidence.locator | ConvertTo-Json -Compress
    }
}

$before = Get-ScheduleObservation '2002-12-31'
$after = Get-ScheduleObservation '2003-01-01'
if ($before.RecordId -ne $after.RecordId -or $before.ReleaseId -eq $after.ReleaseId -or
    $before.Years -ne '50/3' -or $after.Years -ne '20/1') {
    throw 'The reviewed example changed. Check the source and the two pinned records.'
}
$before
$after

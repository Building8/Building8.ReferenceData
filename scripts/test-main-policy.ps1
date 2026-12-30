#requires -Version 7.3
# Exercise the merge audit with invented GitHub responses. No token, network access or live PR is needed.
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/main-policy.ps1"

function New-PolicyFixture {
    $source = 'example/project'
    $checks = foreach ($job in 'offline (ubuntu-latest)', 'offline (windows-latest)', 'containers', 'Secret scan', 'Workflow policy') {
        @{ context = $job; integration_id = 15368 }
    }
    $review = @{
        required_approving_review_count = 1; dismiss_stale_reviews_on_push = $true
        require_last_push_approval = $true; required_review_thread_resolution = $true
        allowed_merge_methods = @('squash')
    }
    $rules = foreach ($type in 'deletion', 'non_fast_forward', 'required_linear_history', 'pull_request', 'required_status_checks') {
        @{ ruleset_source = $source; ruleset_id = 1; type = $type }
    }
    $rules[3].parameters = $review
    $rules[4].parameters = @{ strict_required_status_checks_policy = $true; required_status_checks = $checks }
    $rules += @{ ruleset_source = $source; ruleset_id = 2; type = 'update' }
    $actor = @{ actor_type = 'RepositoryRole'; actor_id = 12; bypass_mode = 'pull_request' }
    $role = @{ repositoryRoleName = 'admin'; repositoryRoleDatabaseId = 12; bypassMode = 'PULL_REQUEST' }
    $page = @{
        mergeQueue = $null
        pullRequests = @{ nodes = @(@{ number = 7; isInMergeQueue = $false; autoMergeRequest = $null }) }
        rulesets = @{ nodes = @(@{ databaseId = 2; bypassActors = @{ totalCount = 1; nodes = @($role) } }) }
    }
    $repo = @{
        full_name = $source; default_branch = 'main'; visibility = 'private'
        allow_auto_merge = $false; allow_squash_merge = $true; allow_rebase_merge = $false; allow_merge_commit = $false
    }
    $policies = @(
        @{ source = $source; target = 'branch'; enforcement = 'active'; id = 1; bypass_actors = @() }
        @{ source = $source; target = 'branch'; enforcement = 'active'; id = 2; bypass_actors = @($actor) }
    )
    @{ Repository = $repo; Rules = $rules; Policies = $policies; MergePages = @($page) } |
        ConvertTo-Json -Depth 12 | ConvertFrom-Json
}

function Test-PolicySnapshot($Snapshot) {
    Assert-MainProtection $Snapshot.Repository $Snapshot.Rules $Snapshot.Policies $Snapshot.MergePages
}

Test-PolicySnapshot (New-PolicyFixture)
$unsafe = [ordered]@{
    'auto-merge' = { $s.Repository.allow_auto_merge = $true }
    'queued main' = { $s.MergePages[0].mergeQueue = @{ id = 'test' } }
    'queue rule' = { $s.Rules += @{ type = 'merge_queue' } }
    'pending auto-merge' = { $s.MergePages[0].pullRequests.nodes[0].autoMergeRequest = @{ enabledAt = 'today' } }
    'queued PR on a later page' = {
        $other = (New-PolicyFixture).MergePages[0]
        $other.pullRequests.nodes[0].isInMergeQueue = $true
        $s.MergePages += $other
    }
    'no approval' = { $s.Rules[3].parameters.required_approving_review_count = 0 }
    'stale approval' = { $s.Rules[3].parameters.dismiss_stale_reviews_on_push = $false }
    'self approval' = { $s.Rules[3].parameters.require_last_push_approval = $false }
    'bypass of mandatory rules' = { $s.Policies[0].bypass_actors = $s.Policies[1].bypass_actors }
    'anonymous actor response' = { $s.Policies[0].PSObject.Properties.Remove('bypass_actors') }
    'missing admin gate' = { $s.Policies[1].enforcement = 'disabled' }
    'direct push by admin' = { $s.Policies[1].bypass_actors[0].bypass_mode = 'always' }
    'untrusted merge role' = { $s.MergePages[0].rulesets.nodes[0].bypassActors.nodes[0].repositoryRoleName = 'write' }
    'untrusted status provider' = { $s.Rules[4].parameters.required_status_checks[0].integration_id = 1 }
    'missing workflow check' = { $s.Rules[4].parameters.required_status_checks = $s.Rules[4].parameters.required_status_checks[0..3] }
    'outdated base branch' = { $s.Rules[4].parameters.strict_required_status_checks_policy = $false }
    'public without scans' = { $s.Repository.visibility = 'public' }
}
foreach ($case in $unsafe.GetEnumerator()) {
    $s = New-PolicyFixture
    & $case.Value
    try { Test-PolicySnapshot $s }
    catch { continue }
    throw "Policy allowed an unsafe scenario: $($case.Key)"
}

$public = New-PolicyFixture
$public.Repository.visibility = 'public'
$public.Rules += [pscustomobject]@{ type = 'code_scanning'; ruleset_id = 1; ruleset_source = $public.Repository.full_name
    parameters = @{ code_scanning_tools = @(@{ tool = 'CodeQL'; alerts_threshold = 'errors'
        security_alerts_threshold = 'medium_or_higher' }) } }
$public.Rules[4].parameters.required_status_checks += [pscustomobject]@{ context = 'Dependency review'; integration_id = 15368 }
Test-PolicySnapshot $public
$public.Rules[-1].parameters.code_scanning_tools[0].security_alerts_threshold = 'none'
$rejected = $false
try { Test-PolicySnapshot $public } catch { $rejected = $true }
if (!$rejected) { throw 'Policy failed to reject an inactive CodeQL security threshold.' }
Write-Host "Passed private and public policy examples. Rejected $($unsafe.Count + 1) unsafe configurations."

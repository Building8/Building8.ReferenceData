#requires -Version 7.3
# Exercise the repository audit with invented GitHub responses. No token, network access or live PR is needed.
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
    $attachment = @{ status = 'enforced'; configuration = @{
        enforcement = 'enforced'; dependency_graph = 'enabled'
        dependabot_alerts = 'enabled'; dependabot_security_updates = 'enabled'
    } }
    $push = @{ source = $source; target = 'push'; enforcement = 'active'; bypass_actors = @()
        rules = @(@{ type = 'file_path_restriction'; parameters = @{
            restricted_file_paths = @(Get-PrivateFilePatterns); ignored_file_paths = @()
        } })
    }
    @{ Repository = $repo; Rules = $rules; Policies = $policies; MergePages = @($page)
        Attachment = $attachment; Push = $push } |
        ConvertTo-Json -Depth 12 | ConvertFrom-Json
}

function Test-PolicySnapshot($Snapshot) {
    Assert-MainProtection $Snapshot.Repository $Snapshot.Rules $Snapshot.Policies $Snapshot.MergePages
    Assert-DependencyProtection $Snapshot.Attachment
    if ($Snapshot.Repository.visibility -eq 'private') {
        Assert-PrivatePushProtection $Snapshot.Repository.full_name @($Snapshot.Push)
    }
}

$patterns = @(Get-PrivateFilePatterns)
foreach ($path in '.env', '**/.env', '**/private/**/*', '*.pfx', '**/secrets.json', 'build-brief/**/*') {
    if ($path -cnotin $patterns) { throw "Missing sensitive path $path." }
}
foreach ($example in '.env.example', 'docs/.env.example') {
    if ($patterns.Where({ $example -clike $_ }).Count) { throw "Example file blocked by policy: $example." }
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
    'failed configuration' = { $s.Attachment.status = 'failed' }
    'overridable configuration' = { $s.Attachment.status = 'attached' }
    'inconsistent enforcement' = { $s.Attachment.configuration.enforcement = 'unenforced' }
    'missing graph' = { $s.Attachment.configuration.PSObject.Properties.Remove('dependency_graph') }
    'disabled alerts' = { $s.Attachment.configuration.dependabot_alerts = 'disabled' }
    'unmanaged security updates' = { $s.Attachment.configuration.dependabot_security_updates = 'not_set' }
    'no push restriction' = { $s.Push = $null }
    'wrong repository' = { $s.Push.source = 'other/project' }
    'inactive push rule' = { $s.Push.enforcement = 'evaluate' }
    'push bypass' = { $s.Push.bypass_actors = $s.Policies[1].bypass_actors }
    'missing push bypass list' = { $s.Push.PSObject.Properties.Remove('bypass_actors') }
    'missing path exceptions' = { $s.Push.rules[0].parameters.PSObject.Properties.Remove('ignored_file_paths') }
    'ignored private path' = { $s.Push.rules[0].parameters.ignored_file_paths = @('.env') }
    'missing nested key protection' = {
        $paths = $s.Push.rules[0].parameters
        $paths.restricted_file_paths = @($paths.restricted_file_paths | Where-Object { $_ -cne '**/*.key' })
    }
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
$public.Push = $null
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

#requires -Version 7.3
<#
.SYNOPSIS
    Read the effective GitHub controls for the upstream repository.
.DESCRIPTION
    Requires an authenticated GitHub CLI session with repository administration read access.
    Makes only GET requests. Reports missing controls and fails closed if access is unavailable.
    It never changes the visibility, branch rules, alerts or permissions.
#>
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
$repository = 'Building8/Building8.ReferenceData'

function Read-RepositorySetting([string] $Endpoint) {
    gh api --method GET "repos/$repository$Endpoint" | ConvertFrom-Json
}

function Assert-RepositorySetting([bool] $Condition, [string] $Description) {
    if (!$Condition) { throw "Review repository setting: $Description" }
    Write-Host "Passed - $Description"
}

$repo = Read-RepositorySetting ''
Write-Host "$repository ($($repo.visibility))"
Assert-RepositorySetting ($repo.default_branch -ceq 'main') 'Default branch is main'
$rules = @(Read-RepositorySetting '/rules/branches/main')
foreach ($type in 'deletion', 'non_fast_forward', 'required_linear_history', 'pull_request', 'required_status_checks') {
    Assert-RepositorySetting ($type -in $rules.type) "Effective main rule $type"
}
$active = @($rules | Where-Object type -eq 'pull_request' | Where-Object {
    $p = $_.parameters
    $p.required_approving_review_count -ge 1 -and $p.dismiss_stale_reviews_on_push -and
        $p.require_last_push_approval -and $p.required_review_thread_resolution -and
        $p.allowed_merge_methods.Count -eq 1 -and $p.allowed_merge_methods[0] -eq 'squash'
})
Assert-RepositorySetting ($active.Count -gt 0) 'Fresh independent approval, resolved threads and squash merge'
$checks = @($rules | Where-Object { $_.type -eq 'required_status_checks' -and $_.parameters.strict_required_status_checks_policy })
$required = 'offline (ubuntu-latest)', 'offline (windows-latest)', 'containers', 'Secret scan'
foreach ($context in $required) {
    $matchesForCheck = @($checks.parameters.required_status_checks | Where-Object {
        $_.context -ceq $context -and $_.integration_id -eq 15368
    })
    Assert-RepositorySetting ($matchesForCheck.Count -gt 0) "Required GitHub Actions check $context on an up-to-date branch"
}
$ids = @($rules | Where-Object { $_.ruleset_source -eq $repository } | Select-Object -ExpandProperty ruleset_id -Unique)
Assert-RepositorySetting ($ids.Count -gt 0) 'Repository ruleset applies to main'
foreach ($id in $ids) {
    $policy = Read-RepositorySetting "/rulesets/$id"
    Assert-RepositorySetting ($policy.enforcement -eq 'active' -and $null -ne $policy.bypass_actors -and
        $policy.bypass_actors.Count -eq 0) "Active ruleset $id without bypass actors"
}

$permissions = Read-RepositorySetting '/actions/permissions'
Assert-RepositorySetting ($permissions.enabled -and $permissions.allowed_actions -eq 'selected') 'Restricted Actions'
$selected = Read-RepositorySetting '/actions/permissions/selected-actions'
Assert-RepositorySetting ($selected.github_owned_allowed -and !$selected.verified_allowed -and
    $selected.patterns_allowed.Count -eq 0) 'Only GitHub-owned external actions'
$workflow = Read-RepositorySetting '/actions/permissions/workflow'
Assert-RepositorySetting ($workflow.default_workflow_permissions -eq 'read' -and
    $workflow.can_approve_pull_request_reviews -eq $false) 'Read-only default token and no workflow approvals'
gh api --method GET "repos/$repository/vulnerability-alerts" --silent
$updates = Read-RepositorySetting '/automated-security-fixes'
Assert-RepositorySetting ($updates.enabled -and !$updates.paused) 'Dependabot alerts and automatic security PRs'
if ($repo.visibility -eq 'private') {
    $forks = Read-RepositorySetting '/actions/permissions/fork-pr-workflows-private-repos'
    Assert-RepositorySetting ($forks.run_workflows_from_fork_pull_requests -eq $false -and
        $forks.send_write_tokens_to_workflows -eq $false -and $forks.send_secrets_and_variables -eq $false) 'Private fork workflows and credential sharing disabled'
    Write-Host 'Private review only. Check the public launch checklist separately.'
} elseif ($repo.visibility -eq 'public') {
    foreach ($field in 'secret_scanning', 'secret_scanning_push_protection') {
        Assert-RepositorySetting ($repo.security_and_analysis.$field.status -eq 'enabled') "Public $field"
    }
    $reports = Read-RepositorySetting '/private-vulnerability-reporting'
    Assert-RepositorySetting ($reports.enabled -eq $true) 'Private vulnerability reporting'
    $forks = Read-RepositorySetting '/actions/permissions/fork-pr-contributor-approval'
    Assert-RepositorySetting ($forks.approval_policy -eq 'all_external_contributors') 'Approval for all external contributors'
    Assert-RepositorySetting ('code_scanning' -in $rules.type) 'Code scanning merge protection on main'
    Assert-RepositorySetting ('Dependency review' -cin $checks.parameters.required_status_checks.context) 'Required dependency review'
} else {
    throw 'Unexpected repository visibility.'
}

# Check this last to report the remaining controls while migrating from tag-based workflows.
Assert-RepositorySetting ($permissions.sha_pinning_required -eq $true) 'Full commit SHA pins enforced in Actions settings'

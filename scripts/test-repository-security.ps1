#requires -Version 7.3
<#
.SYNOPSIS
    Read the effective GitHub controls for the upstream repository.
.DESCRIPTION
    Requires an authenticated GitHub CLI session with repository administration read access.
    Uses REST GET and read-only GraphQL queries. Reports missing controls and fails closed if access is unavailable.
    It never changes the visibility, branch rules, alerts or permissions.
.PARAMETER MainOnly
    Verify the main merge rules and open PRs only. The default also checks the Actions and security settings.
#>
param([switch]$MainOnly)
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true
. "$PSScriptRoot/main-policy.ps1"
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
$rules = @(Read-RepositorySetting '/rules/branches/main')
$policies = foreach ($id in ($rules | Where-Object ruleset_source -ceq $repository |
    Select-Object -ExpandProperty ruleset_id -Unique)) {
    Read-RepositorySetting "/rulesets/$id"
}
$query = @'
query($owner: String!, $name: String!, $endCursor: String) {
  repository(owner: $owner, name: $name) {
    mergeQueue(branch: "main") { id }
    pullRequests(states: OPEN, baseRefName: "main", first: 100, after: $endCursor) {
      pageInfo { hasNextPage endCursor }
      nodes { number isInMergeQueue autoMergeRequest { enabledAt } }
    }
    rulesets(first: 100, includeParents: false) {
      nodes {
        databaseId
        bypassActors(first: 1) {
          totalCount
          nodes { repositoryRoleDatabaseId repositoryRoleName bypassMode }
        }
      }
    }
  }
}
'@
$owner, $name = $repository.Split('/')
$pages = gh api graphql --paginate --slurp -f "query=$query" -f "owner=$owner" -f "name=$name" | ConvertFrom-Json
Assert-MainProtection -Repository $repo -Rules $rules -Policies $policies -MergePages @($pages.data.repository)
Write-Host 'Passed - manual admin squash via PR, mandatory independent approval, current CI, no merge queue or automatic merges.'
if ($MainOnly) { return }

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
Assert-RepositorySetting ($updates.enabled -eq $true -and $updates.paused -eq $false) 'Dependabot alerts and automatic security PRs'
if ($repo.visibility -eq 'private') {
    Assert-RepositorySetting ($repo.allow_forking -eq $false) 'Private repository forking disabled'
    $access = Read-RepositorySetting '/actions/permissions/access'
    Assert-RepositorySetting ($access.access_level -eq 'none') 'No cross-repository access to private workflows'
    $forks = Read-RepositorySetting '/actions/permissions/fork-pr-workflows-private-repos'
    Assert-RepositorySetting ($forks.run_workflows_from_fork_pull_requests -eq $false -and
        $forks.send_write_tokens_to_workflows -eq $false -and $forks.send_secrets_and_variables -eq $false) 'Private fork workflows and credential sharing disabled'
    # The branch rules endpoint omits push rules. Fetch each push policy to inspect its bypass list.
    $pushPolicies = foreach ($summary in Read-RepositorySetting '/rulesets?includes_parents=false&per_page=100') {
        if ($summary.target -ceq 'push') { Read-RepositorySetting "/rulesets/$($summary.id)" }
    }
    Assert-PrivatePushProtection -Repository $repository -Policies @($pushPolicies)
    Write-Host 'Passed - private file restrictions apply to pushes with no bypass.'
    Write-Host 'Private review only. Check the public launch checklist separately.'
} elseif ($repo.visibility -eq 'public') {
    foreach ($field in 'secret_scanning', 'secret_scanning_push_protection') {
        Assert-RepositorySetting ($repo.security_and_analysis.$field.status -eq 'enabled') "Public $field"
    }
    $reports = Read-RepositorySetting '/private-vulnerability-reporting'
    Assert-RepositorySetting ($reports.enabled -eq $true) 'Private vulnerability reporting'
    $forks = Read-RepositorySetting '/actions/permissions/fork-pr-contributor-approval'
    Assert-RepositorySetting ($forks.approval_policy -eq 'all_external_contributors') 'Approval for all external contributors'
} else {
    throw 'Unexpected repository visibility.'
}

# An organisation profile can fail to apply even when individual settings are enabled.
$configuration = Read-RepositorySetting '/code-security-configuration'
Assert-DependencyProtection $configuration
Write-Host 'Passed - dependency graph, alerts and security updates enforced. Check malware alerts in the GitHub UI.'
if ($permissions.sha_pinning_required -ne $true) {
    throw 'Full commit SHA enforcement in Actions settings is pending. Check the workflows on main first.'
}
Write-Host 'Passed - full commit SHA pins enforced in Actions settings.'

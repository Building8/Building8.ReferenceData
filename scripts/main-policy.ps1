# Evaluate the effective rules with no credentials or network access. The caller supplies the GitHub snapshots.
function Assert-DependencyProtection($Attachment) {
    # "Attached" permits repository overrides. Check the settings inside the enforced profile too.
    $configuration = $Attachment.configuration
    if ($Attachment.status -cne 'enforced' -or $configuration.enforcement -cne 'enforced') {
        throw "Expected an enforced dependency configuration (status '$($Attachment.status)')."
    }
    foreach ($setting in 'dependency_graph', 'dependabot_alerts', 'dependabot_security_updates') {
        if ($configuration.$setting -cne 'enabled') { throw "The configuration must enforce $setting." }
    }
}

function Get-PrivateFilePatterns {
    # GitHub uses path globs. Keep the tracked .env.example and nested examples available.
    $files = '.env', '.env.local', '.env.*.local', '.env.prod', '.env.production', '.env.staging',
        '.env.development', '.env.test', '*.local.json', 'secrets.json', 'appsettings.Development.json',
        '*.pfx', '*.p12', '*.key', '*.pem', '*.snk', 'id_rsa', 'id_ed25519', '*.bak', '*.mdf', '*.ldf',
        '*.db', '*.db-wal', '*.db-shm', '*.sqlite', '*.sqlite-journal', '*.sqlite-wal', '*.sqlite-shm',
        'Building8.ReferenceData-Codex.zip'
    foreach ($file in $files) {
        $file
        "**/$file"
    }
    foreach ($folder in 'build-brief', 'private', '.local') {
        "$folder/**/*"
        "**/$folder/**/*"
    }
}

function Assert-PrivatePushProtection([string] $Repository, [array] $Policies) {
    $blocked = foreach ($policy in $Policies) {
        if ($policy.source -cne $Repository -or $policy.target -cne 'push' -or
            $policy.enforcement -cne 'active' -or $null -eq $policy.bypass_actors -or
            $policy.bypass_actors.Count -ne 0) { continue }
        foreach ($rule in $policy.rules) {
            if ($rule.type -ceq 'file_path_restriction' -and
                $null -ne $rule.parameters.ignored_file_paths -and $rule.parameters.ignored_file_paths.Count -eq 0) {
                $rule.parameters.restricted_file_paths
            }
        }
    }
    foreach ($pattern in Get-PrivateFilePatterns) {
        if ($pattern -cnotin $blocked) { throw "Missing non-bypassable push restriction for $pattern." }
    }
}

function Assert-MainProtection {
    param($Repository, [array]$Rules, [array]$Policies, [array]$MergePages)

    if ($Repository.default_branch -cne 'main' -or $Repository.allow_auto_merge -ne $false -or
        $Repository.allow_squash_merge -ne $true -or $Repository.allow_merge_commit -ne $false -or
        $Repository.allow_rebase_merge -ne $false) {
        throw 'Expected manual squash merges on main with repository auto-merge disabled.'
    }

    # A required queue supports "merge when ready" even with repository auto-merge off.
    if (!$MergePages.Count -or 'merge_queue' -in $Rules.type) { throw 'Check the main merge queue.' }
    foreach ($page in $MergePages) {
        if (!$page.PSObject.Properties['mergeQueue'] -or $null -ne $page.mergeQueue -or
            $null -eq $page.pullRequests.nodes) { throw 'Missing merge state or a queue is enabled on main.' }
        foreach ($pr in $page.pullRequests.nodes) {
            if ($pr.isInMergeQueue -ne $false -or !$pr.PSObject.Properties['autoMergeRequest'] -or
                $null -ne $pr.autoMergeRequest) { throw "Check automatic merge state on PR #$($pr.number)." }
        }
    }

    $adminGate = $false
    $protected = foreach ($policy in $Policies) {
        if ($policy.source -cne $Repository.full_name -or $policy.target -ne 'branch' -or
            $policy.enforcement -ne 'active' -or $null -eq $policy.bypass_actors) { continue }
        $effective = @($Rules | Where-Object {
            $_.ruleset_id -eq $policy.id -and $_.ruleset_source -ceq $Repository.full_name
        })
        if ($policy.bypass_actors.Count -eq 0) {
            # Only non-bypassable rules count towards review, CI and history protection.
            $effective
            continue
        }
        if ($effective.Count -ne 1 -or $effective[0].type -ne 'update' -or
            $effective[0].parameters.update_allows_fetch_and_merge -or $policy.bypass_actors.Count -ne 1) { continue }
        $actor = $policy.bypass_actors[0]
        # Match the live GraphQL role name to the REST ID rather than assuming a numeric role ordering.
        $roles = @($MergePages[0].rulesets.nodes | Where-Object databaseId -eq $policy.id)
        if ($roles.Count -ne 1 -or $roles[0].bypassActors.totalCount -ne 1) { continue }
        $role = $roles[0].bypassActors.nodes[0]
        if ($actor.actor_type -ceq 'RepositoryRole' -and $actor.bypass_mode -ceq 'pull_request' -and
            $role.repositoryRoleName -ceq 'admin' -and $role.repositoryRoleDatabaseId -eq $actor.actor_id -and
            $role.bypassMode -ceq 'PULL_REQUEST') { $adminGate = $true }
    }
    if (!$adminGate) { throw 'Missing the separate admin-only PR merge restriction on main.' }
    foreach ($type in 'deletion', 'non_fast_forward', 'required_linear_history') {
        if ($type -notin $protected.type) { throw "Missing non-bypassable main rule $type." }
    }
    $reviews = @($protected | Where-Object type -eq 'pull_request' | Where-Object {
        $p = $_.parameters
        $p.required_approving_review_count -ge 1 -and $p.dismiss_stale_reviews_on_push -and
            $p.require_last_push_approval -and $p.required_review_thread_resolution -and
            $p.allowed_merge_methods.Count -eq 1 -and $p.allowed_merge_methods[0] -eq 'squash'
    })
    if (!$reviews.Count) { throw 'Fresh independent approval and resolved conversations are required.' }
    $checks = @($protected | Where-Object {
        $_.type -eq 'required_status_checks' -and $_.parameters.strict_required_status_checks_policy
    })
    $required = 'offline (ubuntu-latest)', 'offline (windows-latest)', 'containers', 'Secret scan', 'Workflow policy'
    if ($Repository.visibility -eq 'public') {
        $required += 'Dependency review'
        $scans = @($protected | Where-Object type -eq 'code_scanning')
        $tools = @($scans.parameters.code_scanning_tools | Where-Object {
            $_.tool -eq 'CodeQL' -and $_.security_alerts_threshold -in 'medium_or_higher', 'all' -and
                $_.alerts_threshold -in 'errors', 'errors_and_warnings', 'all'
        })
        if (!$tools.Count) { throw 'Require CodeQL merge protection for errors and medium or higher security alerts.' }
    }
    foreach ($context in $required) {
        $match = @($checks.parameters.required_status_checks | Where-Object {
            $_.context -ceq $context -and $_.integration_id -eq 15368
        })
        if (!$match.Count) { throw "Missing required GitHub Actions check on an up-to-date branch: $context." }
    }
}

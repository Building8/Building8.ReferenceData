# Repository security checklist

The default branch is `main`. Changes go through pull requests. Use the [security policy](../../SECURITY.md) for vulnerability disclosure. This checklist applies to GitHub repository administration. Runtime authentication and network boundaries are covered by the [host guide](../hosting/host.md#hosted-protection).

## Check the effective settings

Use PowerShell 7.3 or later from a trusted maintainer checkout. Run the offline test anywhere. For the live checks, sign in to GitHub CLI with permission to read repository administration settings. Never run code from an untrusted pull request with a maintainer token.

```powershell
# Offline examples and explicit failure cases, also run in CI
pwsh -File ./scripts/test-main-policy.ps1

# Live merge controls on main, including every open PR targeting it
pwsh -File ./scripts/test-repository-security.ps1 -MainOnly

# Full repository settings, including the Actions pinning switch
pwsh -File ./scripts/test-repository-security.ps1
```

The [live audit](../../scripts/test-repository-security.ps1) uses REST GET requests and read-only GraphQL queries. Its [policy checks](../../scripts/main-policy.ps1) fail on missing controls and unavailable settings. The audit makes no changes. A pass in private mode covers the private baseline only.

### Enforce dependency protection

1. Open the repository's [Settings → Advanced Security](https://github.com/Building8/Building8.ReferenceData/settings/security_analysis). Confirm that the configuration manages the dependency graph, Dependabot alerts, security updates and malware alerts. The full audit requires enforcement of the first three. Check **Dependabot malware alerts** manually because the REST response omits that setting.
2. To recreate the [custom configuration](https://docs.github.com/en/code-security/how-tos/secure-at-scale/configure-organization-security/establish-complete-coverage/create-custom-configuration), open organisation **Settings → Advanced Security → Configurations → New configuration**. Give it a name and description. Enable those four controls and private vulnerability reporting for public repositories. Leave paid features unchanged. Select **Enforce** and **Save configuration** without setting an organisation default.
3. Under **Apply configurations**, select only `Building8.ReferenceData`. Choose the saved configuration from **Apply configuration**, confirm no additional licences are required and apply it. Recheck the repository settings.

### Restrict file paths during private review

From the repository root in PowerShell, print the required patterns for files at the root and in subdirectories.

```powershell
. ./scripts/main-policy.ps1
Get-PrivateFilePatterns
```

Open **Settings → Rules → Rulesets**. Review the [push ruleset](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/creating-rulesets-for-a-repository#creating-a-push-ruleset) or select **New ruleset → New push ruleset** and give it a name. Set enforcement to **Active**, select **Restrict file paths** and enter each pattern separately. Leave the bypass list and allowed exceptions empty. Save or create the rule and rerun the full audit.

The rule rejects matching paths on all refs, including pushes outside `main`. It cannot detect credentials embedded in other files. The CI scan runs after GitHub accepts the push. Revoke exposed credentials immediately.

## Protect main

**A public pull request cannot add itself to main.** Opening a PR, approving a workflow run and merging code are separate actions. Public contributors work from forks. Give write access only to trusted contributors. Check the organisation's base permission before inviting a new member. Organisation membership can grant more access than a public fork.

Keep both [branch rulesets](https://github.com/Building8/Building8.ReferenceData/settings/rules) active on `refs/heads/main`. GitHub [combines rulesets](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/about-rulesets#about-rule-layering).

1. **Protect main** has no bypass actors. It blocks deletion and force pushes, requires linear history, up-to-date checks, an independent approval by a writer and resolved conversations. New changes dismiss stale approvals. Someone other than the last pusher must approve the latest changes.
2. **Restrict main merges to repository admins** contains only the update restriction. Its single exception lets the repository admin role complete a pull request. The exception applies only to this second rule and only through a PR. Every administrator must still meet the first rule. Never combine these controls into a single ruleset with an admin exception.

Under **Settings → General → Pull Requests**, allow squash merges only and leave auto-merge disabled. Leave merge queues off. GitHub's [merge queue exception](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/configuring-pull-request-merges/managing-auto-merge-for-pull-requests-in-your-repository) can otherwise permit automatic merging when a PR becomes ready. Review installed apps, deploy keys, organisation membership and workflow permissions when access changes.

### Review a contribution

1. Check the source fork, latest commit, diff, dependencies, build scripts and workflow changes. Keep untrusted code away from privileged runners and secrets.
2. If GitHub asks for permission to run fork workflows, review the code first. Approving that run only starts CI. Repeat the review when new commits arrive.
3. Verify the checks against the latest head and base. Resolve all review conversations. Obtain an independent review from a trusted writer. This also applies to dependency bots.
4. A repository admin checks the commit again and explicitly selects **Squash and merge**. An exception for the update restriction may appear. Stop if any required review or check is missing. Rerun the live audit if a control looks different.

Require an up-to-date branch and all five contexts from the GitHub Actions app. Keep these job names stable when editing [Verify](../../.github/workflows/verify.yml).

| Required check | What it verifies |
|---|---|
| `offline (ubuntu-latest)` and `offline (windows-latest)` | Locked restore, direct and transitive NuGet audit, build, tests, package creation and an external consumer. Moderate or higher advisories and unavailable audit data fail the check. |
| `containers` | Operator checks, infrastructure validation and local synthetic container smoke tests. |
| `Secret scan` | A checksum-pinned Gitleaks CLI scans the history of the checked ref on the runner with redaction. It sends no source to a scanning service and uploads no report. Treat findings as sensitive even with redaction. |
| `Workflow policy` | A checksum-pinned [zizmor](https://docs.zizmor.sh/usage/) scan checks GitHub Actions workflows, local actions and Dependabot offline. It rejects unpinned actions and risky permissions or triggers at medium severity or higher. It ignores checkout-supplied configuration and suppressions. |

The [ruleset documentation](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets) explains these controls. Review changes to workflows, scripts and package sources closely. Use a maintained organisation team for CODEOWNERS if one is established with write access. Avoid personal contact details in repository configuration. Verify contributors and automation can produce signed commits before requiring signatures.

To reproduce the workflow policy check with [zizmor 1.34.0](https://github.com/zizmorcore/zizmor/releases/tag/v1.34.0) on a clean checkout, run the following command. Keep detailed output local. A CI check runs after a push and cannot prevent the original workflow from starting.

```sh
zizmor --offline --no-config --no-ignores --strict-collection --collect=all --pedantic --min-severity medium .
```

## Restrict automation

**First migration from action tags.** Merge the reviewed full-SHA workflows first. Confirm the default branch runs successfully, including the manually triggered Register check. Then open **Settings → Actions → General → Actions permissions**, keep the GitHub-owned action restriction, select **Require actions to be pinned to a full-length commit SHA**, save and repeat the settings check. Enforcing pins while the default branch still uses tags would block those workflows. The script flags this gap until the repository setting is active.

- Keep the default workflow token read-only. Disable Actions approval of pull requests. Restrict external actions to GitHub-owned actions, require full SHA pins and update pins through reviewed changes. Review [GitHub's Actions settings](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/enabling-features-for-your-repository/managing-github-actions-settings-for-a-repository).
- Use GitHub-hosted runners for untrusted changes. Never use a privileged trigger to build an untrusted head. Do not pass write tokens, secrets or deployment credentials to pull requests. Keep private fork workflows disabled. Approval of a workflow run is a decision to execute code, separate from approval of the change.
- Keep Dependabot alerts and security-fix pull requests enabled. The [weekly update policy](../../.github/dependabot.yml) covers NuGet, GitHub Actions and Docker. A [seven-day cooldown](https://docs.github.com/en/code-security/dependabot/working-with-dependabot/dependabot-options-reference#cooldown) applies to routine version updates. Security updates are exempt. Review the full lock-file diff. Update each Gitleaks or zizmor CLI version and checksum together against the upstream release. No workflow should auto-merge, publish packages or deploy services.
- Require multi-factor authentication through organisation policy and review access regularly with the organisation owner. Grant the minimum role needed. Maintain enough independent reviewers to merge changes without weakening branch rules.

## Before changing visibility

1. Review the full Git history, author and committer addresses, tags, branches, discussions, review comments, issues, attachments, build logs and artifacts. Public visibility can expose earlier activity. A no-reply address protects future email metadata only. Use an approved private channel for confidential feedback.
2. Verify that the pinned workflows are on `main`, all five checks passed on the expected commit and the read-only settings check passes. Repeat the [manual malware alert check](#enforce-dependency-protection).
3. Check the [disclaimer](../../DISCLAIMER.md), [source rights](../datasets/redistribution.md), third-party notices and approval to release the exact contents. Keep downloaded originals and official data exports out of Git.
4. Obtain explicit approval for the visibility change. Until then, leave the repository private.

## After an authorised public transition

Keep merges paused while confirming these public-only controls. Run the audit again after [changing visibility](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/managing-repository-settings/setting-repository-visibility). The main protections must be branch rulesets. GitHub disables push rulesets on this transition. The [security workflow](../../.github/workflows/security.yml) checks visibility. Its CodeQL and dependency review jobs intentionally skip private runs without requiring paid features.

1. Enable [secret scanning and push protection](https://docs.github.com/en/code-security/concepts/secret-security/push-protection). Recheck the enforced dependency settings and verify [private vulnerability reporting](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/privately-reporting-a-security-vulnerability) is active. Confirm that the report link in SECURITY.md works for an outside user. Set fork workflow approval to **all external contributors**.
2. Use advanced CodeQL setup from the workflow. Keep conflicting default setup off. Run Security manually on `main` to establish the baseline. Verify both C# and GitHub Actions analyses upload results. Resolve or document findings. Inspect the first real public pull request to confirm `Dependency review` runs and checks the dependency graph.
3. Require `Dependency review` from GitHub Actions on `main` and enable [code scanning merge protection](https://docs.github.com/en/code-security/how-tos/find-and-fix-code-vulnerabilities/manage-your-configuration/set-merge-protection) for CodeQL to block errors and security alerts of medium severity or higher. A successful analysis alone does not mean there are no findings.
4. Repeat the read-only settings check. Confirm all required contexts run for a normal contributor pull request. Resolve unexpected skips or missing capabilities before allowing merges.

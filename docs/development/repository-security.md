# Repository security checklist

The default branch is `main`. Changes go through pull requests. Use the [security policy](../../SECURITY.md) for vulnerability disclosure. This checklist applies to GitHub repository administration. Runtime authentication and network boundaries are covered by the [host guide](../hosting/host.md#hosted-protection).

## Check the effective settings

From the root, with PowerShell 7.3 or later and an authenticated GitHub CLI account that can read repository administration settings, run the following command.

```powershell
pwsh -File ./scripts/test-repository-security.ps1
```

The [script](../../scripts/test-repository-security.ps1) reads the upstream repository via GET requests. It checks the current visibility and stops on a failed check or an unavailable setting. It never changes visibility or buys a licence. A pass in private mode covers the private baseline only. Inspect the settings in GitHub as well, especially inherited rules and any organisation policy failures.

## Protect main

Keep the [branch ruleset](https://github.com/Building8/Building8.ReferenceData/settings/rules) active, matching `refs/heads/main`. Allow no bypass actors. Block deletion and force pushes, preserve linear history and allow squash merges. Require at least one approval by a writer, dismiss stale reviews, require someone other than the last pusher to approve the latest reviewable changes and resolve all review conversations. Do not merge a change you reviewed only yourself.

Require an up-to-date branch and all four contexts from the GitHub Actions app. Keep these job names stable when editing [Verify](../../.github/workflows/verify.yml).

| Required check | What it verifies |
|---|---|
| `offline (ubuntu-latest)` and `offline (windows-latest)` | Locked restore, direct and transitive NuGet audit, build, tests, package creation and an external consumer. Moderate or higher advisories and unavailable audit data fail the check. |
| `containers` | Operator checks, infrastructure validation and local synthetic container smoke tests. |
| `Secret scan` | A checksum-pinned Gitleaks CLI scans the history of the checked ref on the runner with redaction. It sends no source to a scanning service and uploads no report. Treat findings as sensitive even with redaction. |

The [ruleset documentation](https://docs.github.com/en/repositories/configuring-branches-and-merges-in-your-repository/managing-rulesets/available-rules-for-rulesets) explains these controls. Review changes to workflows, scripts and package sources closely. Use a maintained organisation team for CODEOWNERS if one is established with write access. Avoid personal contact details in repository configuration. Verify contributors and automation can produce signed commits before requiring signatures.

## Restrict automation

**First migration from action tags.** Merge the reviewed full-SHA workflows first. Confirm the default branch runs successfully, including the manually triggered Register check. Then open **Settings → Actions → General → Actions permissions**, keep the GitHub-owned action restriction, select **Require actions to be pinned to a full-length commit SHA**, save and repeat the settings check. Enforcing pins while the default branch still uses tags would block those workflows. The script flags this gap until the repository setting is active.

- Keep the default workflow token read-only. Disable Actions approval of pull requests. Restrict external actions to GitHub-owned actions, require full SHA pins and update pins through reviewed changes. Review [GitHub's Actions settings](https://docs.github.com/en/repositories/managing-your-repositorys-settings-and-features/enabling-features-for-your-repository/managing-github-actions-settings-for-a-repository).
- Use GitHub-hosted runners for untrusted changes. Never use a privileged trigger to build an untrusted head. Do not pass write tokens, secrets or deployment credentials to pull requests. Keep private fork workflows disabled. Approval of a workflow run is a decision to execute code, separate from approval of the change.
- Keep Dependabot alerts and security-fix pull requests enabled. The [weekly update policy](../../.github/dependabot.yml) covers NuGet, GitHub Actions and Docker. Review the full lock-file diff. Update the Gitleaks CLI version and checksum together against the upstream release. No workflow should auto-merge, publish packages or deploy services.
- Require multi-factor authentication through organisation policy and review access regularly with the organisation owner. Grant the minimum role needed. Maintain enough independent reviewers to merge changes without weakening branch rules.

## Before changing visibility

1. Review the full Git history, author and committer addresses, tags, branches, discussions, review comments, issues, attachments, build logs and artifacts. Public visibility can expose earlier activity. A no-reply address protects future email metadata only. Use an approved private channel for confidential feedback.
2. Verify that the pinned workflows are on `main`, all four checks passed on the expected commit and the read-only settings check passes. Inspect the [security settings](https://github.com/Building8/Building8.ReferenceData/settings/security_analysis) for unavailable or failed organisation features. A local scanner cannot prevent the first push of a secret. Revoke exposed credentials immediately.
3. Check the [disclaimer](../../DISCLAIMER.md), [source rights](../datasets/redistribution.md), third-party notices and approval to release the exact contents. Keep downloaded originals and official data exports out of Git.
4. Obtain explicit approval for the visibility change. Until then, leave the repository private.

## After an authorised public transition

Keep merges paused while confirming these public-only controls. The [security workflow](../../.github/workflows/security.yml) checks visibility. Its CodeQL and dependency review jobs intentionally skip private runs without requiring paid features.

1. In GitHub enable the dependency graph, [secret scanning and push protection](https://docs.github.com/en/code-security/concepts/secret-security/push-protection) and [private vulnerability reporting](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/privately-reporting-a-security-vulnerability). Confirm that the report link in SECURITY.md works for an outside user. Set fork workflow approval to **all external contributors**.
2. Use advanced CodeQL setup from the workflow. Keep conflicting default setup off. Run Security manually on `main` to establish the baseline. Verify both C# and GitHub Actions analyses upload results. Resolve or document findings. Inspect the first real public pull request to confirm `Dependency review` runs and checks the dependency graph.
3. Require `Dependency review` from GitHub Actions on `main` and enable [code scanning merge protection](https://docs.github.com/en/code-security/how-tos/find-and-fix-code-vulnerabilities/manage-your-configuration/set-merge-protection) for CodeQL with an agreed alert threshold. A successful analysis alone does not mean there are no findings.
4. Repeat the read-only settings check. Confirm all required contexts run for a normal contributor pull request. Resolve unexpected skips or missing capabilities before allowing merges.

# Security policy

## Report a vulnerability privately

Use [Report a vulnerability](https://github.com/Building8/Building8.ReferenceData/security/advisories/new) when available. If the button is unavailable, contact the repository administrators through an existing private organisation channel. If you have no private channel, request one without disclosing the issue. Never put vulnerability details, credentials or personal data in a public issue, pull request or discussion.

Include the affected commit or package version, the interface involved, expected and observed behaviour, impact and minimal reproduction steps using invented data. Redact tokens, local paths and logs. Test only in an isolated system you control. For an exposed credential, revoke or rotate it immediately.

For a public schedule correction use the [contribution guide](CONTRIBUTING.md). Report integrity failures that could let an unauthorised party alter a release privately.

## Supported versions

During pre-release development, fixes target the latest `main`. No long-term support branch is maintained. Rebuild from a reviewed commit and run the [verification steps](AGENTS.md) before updating a deployment.

## Operator safeguards

- Keep the demo on loopback. Follow the [host security guide](docs/hosting/host.md#hosted-protection) before exposing a service.
- Give readers read-only catalogue access. Keep downloaded originals and credentials outside Git. Verify the selected release and file digests against a trusted approval.
- Treat text from publishers and search results as data. Never execute it or follow instructions embedded in it. Use the spreadsheet-safe CSV export for spreadsheet readers.
- See the [maintainer checklist](docs/development/repository-security.md) for branch protection, review, dependency and security checks.

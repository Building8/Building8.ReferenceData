# Contributing

Try the [local walkthrough](docs/development/local.md) first. Then read [AGENTS.md](AGENTS.md) and the [architecture](docs/architecture/design.md). Use .NET 10, restore in locked mode and run the offline suite before and after changes. Add an original, small fixture with a regression test for each extraction edge case. Never include client material, credentials, official source caches or generated official records in the checkout.

For an extraction issue include the source ID, release ID, one-based locator, observed and expected raw text and enough surrounding heading context to verify the difference. Avoid any private asset or taxpayer details. Review the source, preserve evidence and issue a corrected release. Never overwrite history. Do not silently join unmatched records.

For a new dataset follow the [adapter guide](docs/development/adding-a-dataset.md). Keep generics free of dataset-specific conditions. Update schemas, test examples, documentation and version declarations together. Document public members in C# XML comments. Explain boundaries, units, expected input and failure behaviour. The build rejects missing public API comments and the package test checks the generated documentation. Review dependency licences and lock-file changes. Keep the live Register check opt-in. Never publish from CI.

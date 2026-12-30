# 5. Historical editions and activation

Accepted. Each covered interval needs a complete schedule with evidence for both logical tables. The historic Register inventory has seven windows without a compilation identifier. The [reconstruction](../datasets/historical-sources.md#how-the-import-reconstructs-a-period) starts with a dated ATO schedule and applies identified provisions from the principal text or an amendment. Keep omitted rows in the ledger. Do not extend any edition backwards from the date on a leaf.

A descriptor identifies one edition. The [manifest](../../sources/history.json) lists each part's exact length, URL, SHA-256 and physical table count. Concatenate the original bytes without separators in manifest order for the generic release store. Recheck every part before extracting any row. Only the parser combines HTML bodies. This preserves the private originals, including any conflicting wording. Changing a website wrapper can block acquisition even if the legal content is unchanged. Investigate the difference and record the review before accepting a new fingerprint.

The adapter hashes the historical review for that edition and any [layout decisions](../../sources/compilation-layout.json) applying to it. Other datasets use the default definition digest. The three pre-existing modern releases keep their original digest calculation and immutable IDs.

Stage each edition independently. An operator reviews one plan and promotes all listed releases in one transaction on the catalogue pointer. A failed build can leave verified files outside staging, but it cannot expose a partially rebuilt timeline. Rollback selects the prior revision. This trades extra temporary disk for a single index rebuild and predictable date queries during an import.

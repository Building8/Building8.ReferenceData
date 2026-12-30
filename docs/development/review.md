# Five-minute review

Use the synthetic demo to check the product without downloading government material. Allow extra time for the first package restore. You need a browser and [one of the supported setups](local.md#1-open-the-right-folder).

## 1. Follow one value to its source

From the repository root, start `pwsh -File ./demo.ps1`, `sh demo.sh` or `docker compose up --build`. Wait for [readiness](http://127.0.0.1:5080/ready). Open [the Fixed record](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&release=SIM-2) beside the [original sample](../../tests/Fixtures/fixtures/ato/SIM-2.html).

![The Fixed row, reviewed release and query response are joined by the original table and row locator.](../images/trace.svg)

Check the two markers, the parent **Finishing benches** and `lifeYears` with numerator 40 and denominator 3. Count the industry and column headings in the source. The evidence should point to physical table 1, row 5. The publication row says 2017. The sample edition starts in 2022.

## 2. Try to get the wrong answer

| Open in your browser | What to expect | Why it matters |
|---|---|---|
| [Two identically named screens](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Status%20screens&table=B) | 6 years under Depot boards and 4 under Mobile boards | A name alone cannot identify an item. |
| [30 June 2022](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Portable&industry=01113&asOf=2022-06-30) and [1 July 2022](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Portable&industry=01113&asOf=2022-07-01) | The same Portable ID changes from 10 to 8 years | The end date belongs to the next period. |
| [A date without an edition](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=Fixed&asOf=2017-07-01) | HTTP 422 and a coverage error | The row date cannot extend an edition backwards. |
| [A missing item on a covered date](http://127.0.0.1:5080/v1/datasets/sample.effective-life/records?q=NoSuchAsset&asOf=2022-07-01) | HTTP 200 with an empty records array | The source was actually searched. |
| [A second dataset](http://127.0.0.1:5080/v1/datasets/sample.branches/records?branchCode=0011) | Code `0011`, label **Central, East** | A different adapter uses the same query service. |

Stop the demo with **Ctrl+C**. If using Docker, run `docker compose down`.

## 3. Check the limits before sharing

- Read [the 2003 amendment example](../datasets/historical-sources.md#what-happened-to-lifts). Verify the old values, new scope and commencement against the original. With the [full catalogue](local.md#7-build-the-full-history), run the [asset register example](../examples/asset-register.md) to compare dates and pin an answer.
- Confirm the [source notice](../datasets/open-depreciation.md#source-notice) and [dependency inventory](dependencies.md) apply to what you intend to distribute. The repository contains synthetic fixtures, source links and review metadata. Keep downloaded originals and generated official records out of Git.
- Read the [data disclaimer](../../DISCLAIMER.md), [source reuse conditions](../datasets/redistribution.md) and [marker findings](../datasets/marker-review.md). Confirm the notice travels with a quoted result.
- Inspect the [verification log](../progress.md), [security checklist](repository-security.md) and the GitHub Actions run for the commit under review. Resolve any failed checks before changing repository visibility.

For a deeper review, [rehearse a rejected import](runbook.md#offline-rehearsal), [check an official edition](local.md#6-import-and-serve-an-official-edition) or [verify the archive independently](../datasets/open-depreciation.md#check-the-early-amendments).

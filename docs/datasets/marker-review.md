# Reading the review column

**The plus sign is explained.** Five editions show `*+` next to feed bins in Table A, beef cattle farming (`01420`). The extra sign referred to a separate primary production provision. All five rows give **15 years** and a row date of 1 January 2007. The 2021 amendment removed the sign and retained both values.

## What the instruments say

| Evidence | What to look for |
|---|---|
| [2016 compilation](https://www.legislation.gov.au/F2015L00798/2016-07-01/2016-07-01/text/original/epub/OEBPS/document_1/document_1.html), table 11 row 11 | The preceding compilation prints `*` alone and omits the parentheses around the hay-rack qualifier. |
| [2017 amendment, section 4](https://www.legislation.gov.au/F2017L00746/asmade/2017-06-26/text/original/pdf#page=1) and [Schedule 1 item 6](https://www.legislation.gov.au/F2017L00746/asmade/2017-06-26/text/original/pdf#page=3) | Section 4 defines `+` by reference to a conditional three-year deduction under Subdivision 40-F. Item 6 prints `*+` on **both** sides of the substitution. The omission text differs from the 2016 compilation. Keep that earlier snapshot unchanged. |
| [July 2017](https://www.legislation.gov.au/F2015L00798/2017-07-01/2017-07-01/text/original/epub/OEBPS/document_1/document_1.html), [July 2018](https://www.legislation.gov.au/F2015L00798/2018-07-01/2018-07-01/text/original/epub/OEBPS/document_1/document_1.html), [July 2019](https://www.legislation.gov.au/F2015L00798/2019-07-01/2019-07-01/text/original/epub/OEBPS/document_1/document_1.html), [April 2020](https://www.legislation.gov.au/F2015L00798/2020-04-14/2020-04-14/text/original/epub/OEBPS/document_1/document_1.html) and [July 2020](https://www.legislation.gov.au/F2015L00798/2020-07-01/2020-07-01/text/original/epub/OEBPS/document_1/document_1.html) | In each HTML document the only `+` in the body is in physical table 11, row 11. The symbol key in the compiled instrument describes `*` and `#`. Section 4 of the **amending** instrument supplies the missing explanation. |
| [2021 amendment, Schedule 1 item 8](https://www.legislation.gov.au/F2021L00908/asmade/2021-06-30/text/original/pdf#page=9) and [explanatory statement, paragraph 11](https://www.legislation.gov.au/F2021L00908/asmade/2021-06-30/es/original/pdf#page=2) | The replacement effective 1 July 2021 prints `*` alone. Paragraph 11 discusses an immediate deduction for fodder storage in the context of that later instrument. It explains that the indicator was unnecessary for setting effective lives and its removal left the Commissioner's view unchanged. |

The two explanations describe different periods. A single `+` cannot establish a deduction, its timing or anyone's eligibility. Use the [original instruments](historical-sources.md) and obtain appropriate professional advice before relying on a value.

## What the API returns

After [building the full history](../development/local.md#7-build-the-full-history), compare [30 June 2021](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?industry=01420&table=A&q=Feed%20bins&asOf=2021-06-30) and [1 July 2021](http://127.0.0.1:5081/v1/datasets/au.ato.effective-life/records?industry=01420&table=A&q=Feed%20bins&asOf=2021-07-01).

- `evidence[0].raw.markers` preserves `*+` then `*`. In both responses `data.markers` contains only `*`, the review flag. Only `#` sets the capped-life flag.
- The extractor accepts `*+` only for this asset, industry and position in the five checked compilations. A fresh import records the `historicalMarker` advisory. Earlier immutable quality reports may still say `unexplainedMarker`. The records and their source evidence are unchanged.
- For a separate printing issue, the [June 2001 ATO text](https://www.ato.gov.au/law/view/document?docid=TXR/TR200018/NAT/ATO/00001&PiT=20010629000001) repeats `1/3` in table 6, rows 321–323. The [principal determination](https://www.legislation.gov.au/F2005B01944/asmade/2001-07-01/text/original/epub/OEBPS/document_1/document_1.html), table 62 rows 14–16, shows blank marker cells. The adapter preserves the two numeric rows' raw cells, emits no flags for them and treats the last row as a heading.

## Sources and reuse

Based on content from the Federal Register of Legislation at 30 December 2026. For the latest information on Australian Government legislation please go to https://www.legislation.gov.au.

The table above summarises and compares publications. See the [Register terms and exclusions](https://www.legislation.gov.au/terms-of-use) and [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/). The historical ATO text was accessed on 30 December 2026, © Commonwealth of Australia. See the [separate source notice](open-depreciation.md#source-notice).

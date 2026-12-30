# Reusing OpenDepreciation material

**Reviewed on 30 December 2026.** The software, the ATO's ruling tables and the Register's legislative texts have different terms. This guide records the basis for the project's handling of each source. It is a technical review. Obtain legal advice before offering a commercial service or distributing material with uncertain rights.

| Material | Reuse basis | What to retain |
|---|---|---|
| Original code and invented fixtures | [Apache 2.0](../../LICENSE) | Applicable copyright, licence and modification notices. Check [dependency terms](../development/dependencies.md) for binary distributions. |
| Tables from archived ATO TR 2000/18 rulings | The [ATO website copyright notice](https://www.ato.gov.au/about-ato/using-our-website) and [Legal Database terms](https://www.ato.gov.au/law/view?fid=helpabout) generally permit copying, adaptation and distribution without implying ATO or Commonwealth endorsement. Check the exceptions below. | Identify the ATO, © Australian Taxation Office for the Commonwealth of Australia. Keep the dated ruling link, changes and non-endorsement notice. Apply any more specific terms first. |
| Register determinations, compilations, amendments and explanatory statements | [Register terms](https://www.legislation.gov.au/terms-of-use) and [CC BY 4.0](https://creativecommons.org/licenses/by/4.0/) permit reuse and adaptation, including commercial use, for covered material. | Use the Register's required attribution for changed content with the full download date. Link the source and licence, explain changes and avoid implying endorsement. Exclude the Coat of Arms and separately marked or third-party content unless independently authorised. |
| Ruling tables combined with legislation | Both sources contribute. See the [reconstruction decisions](historical-sources.md#how-the-import-reconstructs-a-period). | Keep **both** notices. Limit the CC BY statement to the Register contribution. |

## What the ATO permission covers

The **Legal Database has exceptions**. Some material, particularly principal legislation, carries additional restrictions on reproduction for sale or inclusion in a product intended for sale. The ATO says it marks affected content. Exclude [CCH enhancements and history notes](https://www.ato.gov.au/law/view?fid=copyrightcchprint) and other third-party material. Obtain legislation directly from the Federal Register.

The [historical manifest](../../sources/history.json) identifies eight dated ATO pages used in nine periods. The July and October 2004 snapshots share a base text. The archived HTML carries a Commonwealth copyright footer. We found no separate restriction for the extracted schedules in those pages. Two printed cross-checks were the [original ruling](https://www.ato.gov.au/law/view/pdf?docid=txr%2Ftr200018%2Fnat%2Fato%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018.pdf&pit=20001221000001) and [Addendum 4](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018A4%2FNAT%2FATO%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c4a4.pdf). The parser extracts the dated HTML tables. Permission for these observations relies on the ATO's published website terms. The project makes no claim of a separate licence grant for every archived attachment.

The eight HTML pages carry `noindex, nofollow` directives. Keep downloads local and limited to the reviewed URLs. Do not crawl links or mirror the site. Copyright terms alone do not establish permission for bulk access. The [nightly workflow](../development/nightly.md) builds software using synthetic test inputs and makes no ATO requests.

The Register supplies the principal texts for later editions and some amendments and corrections to earlier ones. The importer changes the presentation, including table structure, dates, fractions, identifiers and row evidence. The full download date in the notice relates to the source material. Preserve the individual receipts if acquiring a multipart document across several days. Check the Register's separate wording for unchanged material if you plan to redistribute an original.

## Checklist for an export or AI answer

1. Read the [disclaimer](../../DISCLAIMER.md) and the exact release's `NOTICE.txt`. Recheck the linked terms and any document-specific exceptions at distribution time. Retain the evidence in your release review. Keep unverified material local.
2. Use `attribution` and `disclaimer` with the value. Keep the source URL, `retrievedAt`, `verifiedAt`, release ID, row locator and explanation of any further changes. For comparisons and history use the matching entries in `sources`. Provide these to readers even if an AI client displays only a summary.
3. Distribute the notices with CSV, SQLite or NDJSON files. The CLI includes `NOTICE.txt` with new exports and comparison bundles. Older immutable release files keep their original notices. Include the current disclaimer alongside them, or use a new export from the pinned release. No blanket licence covers the combined output.
4. Keep logos, seals, unrelated web content, source caches and raw PDFs out of the repository. Check third-party rights separately. Repeat the source review for each new dataset or instrument.

## Before selling data or offering a hosted service

Seek written clarification from the ATO for the proposed use of the historical schedules. Supply the exact dated links and a sample output with attribution. Keep any correspondence outside the repository. A question to adapt for the actual service follows.

> We extract Tables A and B from eight historical versions of TR 2000/18. We normalise dates, headings and fractions, credit the ATO and link to each dated ruling. We obtain legislation separately from the Federal Register. Could you confirm whether any additional terms apply to distributing these derived rows as public data files or serving them through a paid API? Are there access conditions for fetching and periodically verifying these eight URLs?

Have Australian counsel review the actual product, pricing, user experience and terms. In particular, consider [non-excludable consumer guarantees](https://www.accc.gov.au/consumers/buying-products-and-services/consumer-rights-and-guarantees) and [Tax Practitioners Board guidance for digital service providers](https://www.tpb.gov.au/tpb-gs-14-2011-digital-service-providers-and-tax-agent-services-act-2009). A disclaimer alone cannot settle how a service is regulated. Keep the [reference-only boundary](../decisions/003-reference-only.md) under review as features change.

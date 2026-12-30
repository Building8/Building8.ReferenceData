# Reusing OpenDepreciation material

**Reviewed on 30 December 2026.** This open-source project supplies software, synthetic examples and reviewed source definitions. Operators build their own catalogues. Building8 does not sell the data. The software, the ATO's ruling tables and the Register's legislative texts have different terms. This guide records a technical review of those terms. It is not legal advice.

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

## Paid integration and technical support

An optional managed service could charge for installation, connecting an asset register, monitoring and technical support. Record who obtains the source files, who approves releases, where copies are stored and who receives the results. The actual work and material supplied matter even when the invoice covers integration alone.

| Service activity | Practical boundary |
|---|---|
| Install a connector | Test with the synthetic demo. Let the operator retrieve and approve sources in their own environment. Preserve the notice, release ID and evidence when displaying a lookup. |
| Support an asset register | Diagnose a failed connection or show how to retrieve a record. Leave asset classification and the choice of applicable life to the user or their registered adviser. |
| Host a catalogue or supply preloaded rows | Review the exact sources and delivery model before offering this feature. The ATO terms give no blanket exemption for managed services. Seek written clarification for any uncertain rights, including automated retrieval or redistribution of historical ruling tables. |

**Tax agent registration is a separate question.** The [Tax Practitioners Board examples 21 and 44](https://www.tpb.gov.au/tax-agent-services) distinguish general installation from choosing tax codes for a particular customer. Configuring software to deliver a specific tax outcome that a user can reasonably be expected to rely on may require registration. A bundled fee can count and a disclaimer alone cannot resolve the issue. See the [digital service provider guidance, paragraphs 8 and 17–23](https://www.tpb.gov.au/tpb-gs-14-2011-digital-service-providers-and-tax-agent-services-act-2009).

Before offering paid services, review the actual workflow, support procedures, contract and [non-excludable consumer guarantees](https://www.accc.gov.au/consumers/buying-products-and-services/consumer-rights-and-guarantees) with Australian counsel. Keep the [reference-only boundary](../decisions/003-reference-only.md) under review as features change.

If clarification is needed, attach the exact dated links and a sample output with attribution. Adapt this question to the proposed arrangement and keep any correspondence outside the repository.

> We provide open-source software for extracting Tables A and B from eight historical versions of TR 2000/18. Operators retrieve and approve the sources in their own environments. We are considering charging for installation and technical support. Each lookup credits the ATO, links to the dated ruling and identifies changes to the presentation. Do any additional conditions apply to this arrangement, periodic source verification or a separate option where we host the derived rows for the operator?

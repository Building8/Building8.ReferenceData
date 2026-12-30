# How far back can we trace an effective life?

**The complete local import covers every date from 1 January 2001 through the latest reviewed edition.** The Register series starts six months later. Dated ATO schedules, the principal determination and amending texts supply the earlier history. [Build and approve the timeline](../development/local.md#7-build-the-full-history) before querying it.

For a building completed in 2002, the schedule for a particular item of equipment may differ substantially from today's. Use the dates below to locate source documents. The catalogue cannot decide which asset, date or tax treatment applies to a particular building.

## What happened to lifts?

**On 1 January 2003, two separate lift entries became one.** Section 2 of the [amendment](https://www.legislation.gov.au/F2005B01735/asmade/2002-12-05/text/original/epub/OEBPS/document_1/document_1.html) fixes the commencement date. Schedule 1 item 8 gives the exact change. The ATO schedules on either side independently confirm it.

```mermaid
flowchart LR
    subgraph old["Table B · July 2002"]
        direction TB
        e["Electric · 16⅔ years"]
        h["Hydraulic · 20 years"]
    end
    e --> change["1 Jan 2003<br/>Schedule 1, item 8"]
    h --> change
    change --> merged["Lifts · 30 years<br/>Broader scope"]
```

Read **Table B** in the linked editions. Page numbers refer to the printed schedule. A PDF viewer may also count a cover sheet.

| Schedule date | Evidence | Published observation |
|---|---|---|
| 1 Jan 2001 | [TR 2000/18, p. 49](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018%2FNAT%2FATO%2F00001&PiT=20001221000001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018.pdf#page=50) | Under **Lifts and Elevators**, electric has **16⅔ years** and hydraulic **20 years**. The neighbouring **Lift** group covers boom and scissor equipment. |
| 1 Jan 2002 | [Addendum 3, schedule p. 42](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018A3%2FNAT%2FATO%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c3a3.pdf) | Both entries retain their values and the row date 1 Jan 2001. |
| 1 Jul 2002 | [Addendum 4, schedule p. 50](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018A4%2FNAT%2FATO%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c4a4.pdf) | The two entries remain separate. |
| 1 Jul 2003 | [Addendum 6, schedule p. 66](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018A6%2FNAT%2FATO%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c6a6.pdf) | A broader **Lifts** entry includes hydraulic lifts, traction lifts and dumbwaiters. It shows **30 years**, a review marker and a row date of **1 Jan 2003**. |
| 1 Jan 2004 | [Addendum 7, schedule p. 72](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018A7%2FNAT%2FATO%2F00001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c7a7.pdf) | The broader entry retains 30 years. The [ATO's unofficial consolidation, p. 87](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018%2FNAT%2FATO%2F00001&PiT=20031217000001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018c7.pdf#page=88) reproduces it. |

Preserve the original fraction as `50/3`. Record the changed grouping as a separate observation and retain the amendment as evidence linking the entries. Joining every record containing “lift” would also mix building equipment with access platforms.

## How the import reconstructs a period

The [historical manifest](../../sources/history.json) identifies each source by URL, byte length and SHA-256, in reading order. Its `TR200018C…` keys identify this project's dated snapshots. `TR200018C8Q4` uses the same ATO pages as July 2004 with a further amendment. The [modern descriptors](../../sources/sources.json) and their [review file](../../sources/review.json) continue the timeline from July 2021. Use `history-sources` to list all 32 periods and local filenames offline. The [recorded import](history-audit.json) supplies expected release IDs, coverage, ledger and record counts for every period. Counts across editions include observations repeated in later schedules.

| Period | How the importer builds the schedule |
|---|---|
| Jan 2001 – Jun 2001 | Read Tables A and B of the [original ruling](https://www.ato.gov.au/law/view/document?docid=TXR/TR200018/NAT/ATO/00001&PiT=20001221000001). Exclude removal lists and examples. The intervening March text leaves these tables unchanged. |
| Jul 2001 – Dec 2001 | Read the June revision and compare with the [principal determination](https://www.legislation.gov.au/F2005B01944/asmade/2001-07-01/text/original/epub/OEBPS/document_1/document_1.html). Its Table A, physical table 5 row 51, gives jojoba **30** years. The ruling prints 25. Retain the omitted ruling row in the ledger and use the instrument's value. The 995 numeric values then agree as a multiset. One label differs in spelling. |
| Jan 2002 – Jun 2004 | Use each dated schedule. Supply the January 2003 additions from F2005B01717. Keep entries explicitly ended on 30 June 2003 in the ledger only for later periods. |
| Jul 2004 – Sep 2004 | F2005B01633 item 22 replaces the older security block still printed in the ruling. Physical table 53 includes two distinct code-pad entries. F2005B01626 supplies the other changes to Table A. |
| Oct 2004 – Dec 2004 | Apply F2005B01630 to that July base. Three grapevine entries appear with lives of 15, 15 and 20 years. |
| Jan 2005 – Jun 2015 | Verify both HTML volumes of each compilation. Read Table A and Table B across them and stop before the endnotes, which quote changes. The second volume's `locator.url` and `tableInDocument` give its local coordinates. `tableIndex` continues across both volumes. |
| Jul 2015 – Jun 2021 | Use [section 2](https://www.legislation.gov.au/F2015L00798/asmade/text) for commencement on 1 July 2015 despite the 11 June listing. Include the short 14 April to 30 June 2020 period. |
| From Jul 2021 | Use the three [modern checks](open-depreciation.md#live-checks), including the rectified 2022 text and the new date column in 2025. |

**How to follow evidence.** Start with the source ID, then check for a more specific `documentId` and `url` in the locator. A principal or amendment row uses one-based table and row coordinates within that file. The aggregate source hash covers the original bytes concatenated in manifest order. Individual hashes appear in the notice. No synthetic separator or decoding is applied before hashing.

**Known printing issues.** Early coal mining headings print `110202` as the end of a five-digit range. The later table supports indexing it as `11020`. A damaged transmission-line fraction reads `47 12;` and the surrounding schedules support 47½. A gas turbine entry in the combined-cycle group has a blank date, retained as null. A stray backtick after 1 July 2004 and a capital I in two exposure-light dates are corrected during parsing. The [marker review](marker-review.md) explains the separate `+` symbol beside feed bins and the stray fraction in two 2001 review cells.

**Duplicate sections.** Seven identical forestry and logging leaves appear twice in each of five snapshots from July 2004 through January 2006. Both source locations remain in evidence. Each distinct observation is counted once per edition. The [compilation layout decisions](../../sources/compilation-layout.json) explain the reviewed indentation changes, keyed by edition and one-based global `table:row`.

**Limits.** This is a reproducible reconstruction for local research. It has no official endorsement. Source conflicts and changed grouping need human review. Counts cannot establish that every interpretation, parent or historical date applies to a particular asset. Apply the [separate ATO and Register terms](redistribution.md) to each contribution. No PDF processor is required. The [printed examples](#what-happened-to-lifts) provide a second way to inspect the early wording.

## Where the sources overlap

The [Register API](https://www.legislation.gov.au/help-and-resources/using-the-legislation-register/data-share-and-reuse) describes versions and available files. A version can have dates without an attached compilation. The [Register inventory](register-history.json) identified **31 version windows** across three principal series. **24** listed both primary EPUB and PDF files. **Seven** lacked a compilation identifier. Recheck from the repository root after a [Release build](../development/local.md#5-build-test-and-use-the-cli).

```powershell
$cli = 'src/Tools/Building8.ReferenceData.Cli/bin/Release/net10.0/Building8.ReferenceData.Cli.dll'
dotnet $cli discover --history
```

| Period | Where to look | Review status |
|---|---|---|
| Before 1 Jan 2001 | [IT 2685 withdrawal notice](https://www.ato.gov.au/law/view/pdf/pbr/it2685w.pdf) | The notice establishes a boundary. We have yet to verify the preceding full schedule and its revisions. |
| 1 Jan to 30 Jun 2001 | [TR 2000/18, paragraphs 3, 5–6 and 65–66](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018%2FNAT%2FATO%2F00001&PiT=20001221000001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018.pdf) | Tables A and B reproduce the determinations. Tables C–F document removals from the predecessor schedule. Exclude those removal lists from numeric observations. |
| 1 Jul to 31 Dec 2001 | [2001 Determination as made](https://www.legislation.gov.au/F2005B01944/asmade/text) | The original has EPUB and PDF metadata. The year in the Register ID differs from the coverage year. |
| 2002–04 | [2001 series](https://www.legislation.gov.au/Series/F2005B01944) and ATO addenda above | Seven windows have no attached compilation. Separately published amendments cover the dates below. |
| From 2005 | [2001](https://www.legislation.gov.au/Series/F2005B01944), [2015](https://www.legislation.gov.au/Series/F2015L00798) and [2025](https://www.legislation.gov.au/Series/F2025L01097) series | Check each compilation separately. The [withdrawal of TR 2000/18](https://www.ato.gov.au/law/view/pdf?DocID=TXR%2FTR200018%2FNAT%2FATO%2F00001&PiT=20210701000001&filename=law%2Fview%2Fpdf%2Fpbr%2Ftr2000-018w.pdf) from July 2006 concerns that ruling. The determination series continues. |

## Which amendments cover the gaps?

Ten early amending instruments have individual HTML documents. Nine fall within the seven gaps. The tenth begins the next available compilation period. Read section 2 for commencement and section 3 for the base text. Two changes can commence on the same date.

| Start | End, exclusive | Amending instruments in review order |
|---|---|---|
| 1 Jan 2002 | 1 Jul 2002 | [F2005B01789](https://www.legislation.gov.au/F2005B01789/asmade/2001-12-14/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Jul 2002 | 1 Jan 2003 | [F2005B01740](https://www.legislation.gov.au/F2005B01740/asmade/2002-06-20/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Jan 2003 | 1 Jul 2003 | [F2005B01735](https://www.legislation.gov.au/F2005B01735/asmade/2002-12-05/text/original/epub/OEBPS/document_1/document_1.html) then [F2005B01717](https://www.legislation.gov.au/F2005B01717/asmade/2003-01-01/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Jul 2003 | 1 Jan 2004 | [F2005B01715](https://www.legislation.gov.au/F2005B01715/asmade/2003-06-10/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Jan 2004 | 1 Jul 2004 | [F2005B01702](https://www.legislation.gov.au/F2005B01702/asmade/2003-11-27/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Jul 2004 | 1 Oct 2004 | [F2005B01633](https://www.legislation.gov.au/F2005B01633/asmade/2004-06-15/text/original/epub/OEBPS/document_1/document_1.html) then [F2005B01626](https://www.legislation.gov.au/F2005B01626/asmade/2004-07-01/text/original/epub/OEBPS/document_1/document_1.html) |
| 1 Oct 2004 | 1 Jan 2005 | [F2005B01630](https://www.legislation.gov.au/F2005B01630/asmade/2004-09-20/text/original/epub/OEBPS/document_1/document_1.html) |

For an independent check, apply [F2005B01784](https://www.legislation.gov.au/F2005B01784/asmade/2004-12-08/text/original/epub/OEBPS/document_1/document_1.html) from 1 January 2005 and compare the reconstructed schedule against [compilation F2009C00075](https://www.legislation.gov.au/Details/F2009C00075). This is an additional legal reconstruction check. The importer uses the published compilation for January 2005. See [how to check the early amendments](open-depreciation.md#check-the-early-amendments).

## From discovery to a date query

```mermaid
flowchart TD
    date["Requested date"] --> coverage{"Approved edition covers it?"}
    coverage -->|Yes| read["Return records and source evidence"]
    coverage -->|No| gap["Report uncovered date · HTTP 422"]
    gap -. Operator investigates .-> register{"Complete primary schedule?"}
    register -->|Yes| review["Verify dates, parts, rows and rights"]
    register -->|No| archive["Locate amendments and ATO schedules"]
    archive --> reconcile{"Complete period reconciled?"}
    reconcile -->|No| hold["Keep the gap visible"]
    reconcile -->|Yes| review
    review --> approve["Stage, validate and approve separately"]
```

1. **Bound the interval.** Check commencement, amendments, replacements and rectifications. Keep the exclusive end even if the next window lacks a document. Avoid carrying the last known schedule across a gap.
2. **Capture reproducible evidence.** Record each URL, version, retrieval date, digest and part. ATO PDFs can include a generated timestamp on the cover. Preserve the original bytes and investigate hash changes. Verify reuse terms independently for ATO material.
3. **Reconcile the complete edition.** Compare the dated schedules against the instrument and every relevant amendment. Account for every row, parent, fraction, referral and exclusion. Manually check representative rows against the printed pages. The importer reads reviewed ATO and Register HTML. The PDFs above serve as cross-checks.
4. **Prove both sides of each boundary.** Test the day before and the first day of coverage through SQLite and REST. A covered search can legitimately return no matches. An uncovered date must stay distinguishable. Use the [operator runbook](../development/runbook.md) for validation, approval and recovery.

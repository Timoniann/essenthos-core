# *.usfm — Biblica® Open Tagalog Contemporary Bible 2025 — CC BY-SA 4.0

**Biblica® Open Ang Salita ng Diyos™ — Biblica® Open Tagalog Contemporary Bible™, Copyright © 2009, 2011, 2014, 2025 by Biblica, Inc.** Loaded as `ASD2025`, language `tgl`. The first Tagalog Bible here: the whole Bible in present-day Tagalog. (TSK-2143, owner 2026-12-01: "download and add what is useful, licences checked at the holder").

## The rights holder's own statement (RUL-0207)

Biblica, Inc. publishes the text on its own open.bible, page <https://open.bible/bibles/biblica-open-tagalog-contemporary-bible-2025>, read on **2026-12-01** (by the lead in the built-in browser, and by agents with a plain `curl` request, which the page answered; PowerShell's client was refused with 403 the same day). The page names the text "Tagalog: Biblica® Open Tagalog Contemporary Bible 2025", "BIBLE · PHILIPPINES", "Provided by: Biblica, Inc.", "Revision 2 · Updated October 28, 2025" (revision comment "Minor text update"), with the subtitle "Tagalog: Biblica® Open Ang Salita ng Diyos (Bible)", and states:

- "LICENSE: This translation is made available under the following license types(s)." with the one licence `{"licenseType":"CC_BY_SA","licenseUrl":"http://creativecommons.org/licenses/by-sa/4.0"}`;
- "Copyright" "Copyright © 2009, 2011, 2014, 2015 Biblica, Inc.®";
- "Bible translations available under CC BY and CC BY-SA may be freely used subject to their license terms."

**Discrepancy:** every book of the archive opens with `\rem Copyright © 2009, 2011, 2014, 2025 by Biblica, Inc.`, where the page gives the last year as 2015. Both are the holder's; the citation follows the files served.

## The copy taken

No program may fetch it: open.bible refuses programs and eBible carries no copy (only `tglulb`, a different text). The owner downloaded the "PARATEXT (USFM)" archive of revision 2 from the page in a browser on 2026-12-01 (stored there as `797c5bee4849d8b3-rev2.zip`; 66 files `release/USX_1/<BOOK>.usfm`), SHA-256 `68fae4f72a64f9568a1cf90f15a27ec8ac051c2b2cd8b86cae6df115d215a315`. `scripts/fetch-open-texts.ps1 -Only BiblicaTagalog2025 -From <zip>` checks that hash and every book's against `scripts/fetch-open-texts.sha256` and installs the books as `<BOOK>.usfm`; without `-From` it refuses and says where to download it.

**66 books, 30,868 verses** as read (177 places render two or more verses as one, labelled as a range). Numbered as the English Bibles are; a psalm's title (`\d`) stands before its first verse. The verses later manuscripts add stand in square brackets, as printed, each with its note.

## What ShareAlike and the trademark ask here (RUL-0183)

The text is served unchanged, every word and mark as the edition prints it, under its own name with Biblica's mark, as the terms ask of an unmodified copy; the row carries `share-alike`, and no correction is made to it. The searchable folded form is an adaptation of this text and carries its licence; the texts shown beside it and the links drawn to it are a layer beside the text and not adaptations of it. The editors' section headings (`\s1`–`\s3`, `\ms`), the passages printed under them (`\r`, `\mr`) and the speakers' names over the Song of Songs (`\sp`) are not loaded; the footnotes are, as notes, without the typesetting program's categories (`\cat`) and link targets (`|1CH 15:14`).

## Alignment

None exists: no Strong numbers and no word alignment in any format published. The text is to reach the originals only through the project's own composition (KJV and BSB as middle texts, `ComposedSource`), held to hand floors in `Resources/Essenthos/mapping/ASD2025-BHSA/floors.tsv` and `ASD2025-NESTLE1904/floors.tsv` — not yet measured (TSK-2143 handover).

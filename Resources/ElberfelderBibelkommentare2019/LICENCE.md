# *.usfm — Elberfelder Übersetzung (Version von bibelkommentare.de), 2019 — CC BY-NC-ND 4.0

**Elberfelder Übersetzung (Version von bibelkommentare.de), © 2019 by Verbreitung des christlichen Glaubens e.V.** Loaded as `ELBBK2019`, language `deu`: a second modern German text beside the Luther Bible of 1912 (`LUTH1912`) and the unrevised Elberfelder of 1905 (`ELB1905`). (TSK-2137, owner 2026-12-02: "load the texts that may be taken", the Elberfelder of bibelkommentare.de verbatim.)

## The rights holder's own statements (RUL-0207)

The holder is the association Verbreitung des christlichen Glaubens e.V., which runs bibelkommentare.de. It states its terms in two places of its own, both read on **2026-12-02** with a plain `curl` request:

1. **Its own site**, the foreword page of the text, <https://www.bibelkommentare.de/bibel/elb_bk/vorwort>, section "Lizensierung der ELB-BK":
   - "Der Bibeltext der Elberfelder Übersetzung (Version von bibelkommentare.de) darf unter den nachfolgenden Bedingungen verwendet und weiterverbreitet werden."
   - Quotations of fewer than 10 verses need no source line; "Für darüber hinausgehende Verwendungen steht eine Creative-Commons-Lizenz zur Verfügung", with the conditions "Namensnennung", "Nicht kommerziell" ("Der Bibeltext darf nicht für kommerzielle Zwecke genutzt werden") and "Keine Bearbeitungen" ("Der Bibeltext darf nicht bearbeitet, verändert oder erweitert werden"), and the link <https://creativecommons.org/licenses/by-nc-nd/4.0/deed.de>.
   - "Der Herausgeber bittet um Benachrichtigung über die Verwendung und informiert dann über neue Textstände." (A request, not a condition; telling the publisher is the owner's to decide, NOT-0195.)
2. **Its page on open.bible**, where the association publishes the text itself ("Provided by: Verbreitung des christlichen Glaubens e.V."), <https://open.bible/bibles/elberfelder-%C3%BCbersetzung-version-von-bibelkommentarede> (and its Markdown page `…bibelkommentarede.md`): "This translation is made available under the following license types(s)." with the one licence `{"licenseType":"CC_BY_NC_ND","licenseUrl":"http://creativecommons.org/licenses/by-nc-nd/4.0"}`; "Copyright" "© 2019 by Verbreitung des christlichen Glaubens e.V."; "Rights holder: Verbreitung des christlichen Glaubens e.V."; "Revision 4 · Updated November 25, 2021", revision comment "Text version 1.2" (by Johannes Runkel; revisions 1-3 of 2019).

The two agree: **CC BY-NC-ND 4.0**.

## The copy taken

open.bible answers its downloads only to a person (programs get 403), so eBible's copy of the same text is taken (RUL-0207 point 7), after the holder's own statements above were read: <https://ebible.org/Scriptures/deuelbbk_usfm.zip> (1,699,337 bytes, SHA-256 `044e2f63f47f45c4648ab5fbd638d1672e862c975c97db7c066e433742a670c3`, source date 2023-04-13, catalogue update 2023-10-23). Every book's `\id` line reads "Elberfelder Übersetzung (Version 1.2 von bibelkommentare.de)": the **text version 1.2** that open.bible's revision 4 carries. eBible repeats the terms on <https://ebible.org/deuelbbk/copyright.htm> and in the archive's `copr.htm`, kept beside the books: "copyright © 2019 Verbreitung des christlichen Glaubens e.V. … Creative Commons Attribution-Noncommercial-No Derivatives license 4.0 … You do not change any of the words or punctuation of the Scriptures."; its catalogue row says `Copyright © 2019 Verbreitung des christlichen Glaubens e.V.`, `Redistributable` `True`.

**Discrepancy:** bibelkommentare.de now reads the text as version 1.3 of 2023-03-07 ("Diverse kleine Korrekturen an Strongnummern und Bibeltext"), which it offers only online and as an e-book; open.bible and eBible carry version 1.2 of 2021-06-18. Version 1.2 is the holder's own publication on open.bible and is served as that version, named so in the citation; a later version would be a new copy to read and pin.

`scripts/fetch-open-texts.ps1` fetches it into this folder, re-reads both of the holder's statements, eBible's page, its catalogue row and the `copr.htm`, and holds the archive and every file to `scripts/fetch-open-texts.sha256`.

**66 books, 31,165 verses** as read, with **9,422 footnotes**, 3,601 spans the translators supplied (`\add`), the divine name in small capitals (`\nd`, 6,860) and the words of Jesus marked (`\wj`). Numbered as the German Bibles are (`Versification.Original`): a psalm's title is its first verse, Joel has four chapters and Malachi three, and the Old Testament follows the Hebrew numbering. The text is that of the unrevised Elberfelder of 1932 with outdated words replaced by bibelkommentare.de following the Duden (HERR for Jehova, Cent for Pfennig and Heller, and so on, listed in the foreword's history).

## What NonCommercial and NoDerivatives reach here (RUL-0183)

This project is non-commercial (NOT-0014). The text is served **verbatim**: every word, footnote and mark of punctuation as the edition prints it, and **no correction is made to it**, as for the Czech Study Translation and the Updated Gdańsk Bible. The links to the Hebrew and the Greek are a layer beside the text and change none of its words; showing the text verbatim with such a layer around it is not a derivative (owner, TSK-1997, comment of 2026-11-23). The searchable folded form is an index of the text, not a published adaptation. The site's reuse line says CC BY-NC-ND in full (`TextRights`), not the plain "non-commercial" its licence's short name would give.

## Alignment

None exists: version 1.1 of the text added Strong numbers, but neither open.bible's USFM nor eBible's copy carries them, and no word alignment is published. The text reaches the originals only through the project's own composition (KJV and BSB as middle texts, `ComposedSource`), held to hand floors in `Resources/Essenthos/mapping/ELBBK2019-BHSA/floors.tsv` and `ELBBK2019-NESTLE1904/floors.tsv`.

# *.usfm — சத்தியவேதம் (Tamil Sathiyavedam), Bible Society of India and Ceylon, Madras, 1957 — public domain in India and the EU; typing MIT

**சத்தியவேதம் — பழைய ஏற்பாடும் புதிய ஏற்பாடும் (the Old and New Testaments), The Bible Society of India and Ceylon, Madras, 1957**, the Tamil Old Version. Loaded as `TAMOV1957`, language `tam`, the second Tamil text beside `IRVTAM`. (TSK-2172, owner 2026-12-02: "yes, load it".)

**Card statement:** Public domain in India and the EU (Bible Society of India and Ceylon, 1957); digitization MIT, The Free Bible Foundation.

## The printing

The scanned title page (<https://archive.org/details/Tamil-Bible-BSI-OV-1957>, leaf `0000.3.jpg`, read 2026-12-02) reads: "சத்தியவேதம் / அதிலே / பழைய ஏற்பாடும் புதிய ஏற்பாடும் / அடங்கியிருக்கின்றன", then that it was translated into Tamil from the original languages by permission of the British and Foreign Bible Society and revised with the earlier translations, and "THE BIBLE SOCIETY OF INDIA AND CEYLON / MADRAS / 1957".

The Internet Archive item (uploaded 2019-03-01 by TFBF) gives creator and publisher "Bible Society of India and Ceylon", date 1957, licence URL `http://creativecommons.org/publicdomain/mark/1.0/`, and the description "Scanned copy of the Tamil Bible Old Version published by Bible Society of India and Ceylon in the year 1956. This Bible is published with cross-references. This Bible is in Public Domain in India." **Discrepancy:** that description says 1956; the title page, the item's date and TFBF's README say 1957. The title page is followed.

## Why it is public domain, and where (RUL-0207: public domain by age)

The rights holder of 1957, the Bible Society of India and Ceylon (now the Bible Society of India), is the publisher; the printing names no translator or reviser. What has to hold is the arithmetic for the countries it is served in.

- **India:** under the Copyright Act 1957, a work published without its authors' names is protected for 60 years from the beginning of the calendar year after publication (s. 23, anonymous works). This printing names only the Bible Society. Published in 1957, so the term ran out at the end of 2017; public domain since 1 January 2018. If the revisers counted as named authors, the term would be life plus 60; the ticket's reading names the Union Version's last reviser, L. P. Larsen, d. 1940 (not checked further here).
- **EU** (the server is at Hetzner, Helsinki): the Term Directive 2006/116/EC, art. 7(1): a work whose country of origin is outside the EU and whose author is not an EU national gets no longer term than in its country of origin. So public domain here too.
- **United States: the remaining risk, not stated on the card.** The URAA restored foreign works that were still protected in their country of origin on 1 January 1996. This one was, until 2017, so in the US it would be protected for 95 years from publication, to the end of 2052.
- **BSI's current text is not this one.** The Bible Society of India today publishes the "O.V. (New Ortho)" edition, in the new orthography, with "Used by permission. All rights reserved" and a 1,000-verse quotation limit. That is a later edition, not the 1957 printing, and nothing of it is taken.

## The copy taken: The Free Bible Foundation's typing

<https://github.com/tfbf/Bible-Tamil-Sathiyavedam-1957>, commit `23abdb4445e54ddc857d5651931292a70baed72a` (2024-11-29, "Fix typo in Lev 26:15", the last of the corrections merged since 2019), read 2026-12-02. The repository's own statements, kept beside the books as `README.md` and `LICENSE`:

- README: "Digital copy of the Tamil Bible Old Version published by Bible Society of India and Ceylon in the year 1957. This Bible is in Public Domain in India. Digitization was done by TFBF (www.tfbf.in) volunteers and the scanned images of the pages of this Bible can be downloaded from https://archive.org/details/Tamil-Bible-BSI-OV-1957."
- LICENSE, in full:

```
MIT License

Copyright (c) 2019 The Free Bible Foundation

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

The MIT terms cover TFBF's typing. A typed transcription of a public-domain work carries no copyright of its own (guide `sources`, "Transcriptions of public-domain texts"), but the notice is kept anyway: it travels with the files, is quoted here, and the citation names TFBF.

`scripts/fetch-open-texts.ps1 -Only TamilOldVersion1957` fetches the 66 books, the README and the LICENSE at that commit from raw.githubusercontent.com, reads both statements again, and holds every file to its SHA-256 in `scripts/fetch-open-texts.sha256` (68 files, 12.1 MB).

## What the typing holds

- **66 books, 31,102 verses**, numbered as the English Bibles are: chapter for chapter and verse for verse the same as the King James (`KingJames2006`). Against IRVTAM, only 3 John differs: IRVTAM numbers 15 verses there, this text 14.
- **Markup:** only `\id`, `\mt1`–`\mt3`, `\c`, `\p` and `\v`. There are no footnotes, headings or verse ranges. Each book's `\mt3` is an English title ("The Book of Genesis"), and the Tamil title stands in `\mt1` and `\mt2`. The book is named by the Tamil lines in the order printed: ஆதியாகமம், சாமுவேலின் முதலாம் புஸ்தகம். Where the typing kept only part of the printed title, 1-3 John all read அப்போஸ்தலனாகிய யோவான் and 1-2 Peter அப்போஸ்தலனாகிய பேதுரு.
- **Not typed:** the psalms' titles (Psalm 3:1 opens with the psalm itself) and the printing's cross references. Habakkuk 3's closing line to the chief singer is typed as a paragraph after 3:19 and is read as part of 3:19, as the English Bibles number it.
- **New Testament:** it follows the Received Text. Matthew 6:13 has the doxology, Matthew 17:21 and Acts 8:37 stand in the text, Mark 16:9-20 is there, and 1 John 5:7 has the heavenly witnesses in parentheses.
- **Read as written, apart from three repairs.** Twenty verses write the quotation mark as `&quot;`, and 2 Chronicles 30:15 writes an apostrophe as `&#39;`. The reader takes these escapes as the characters they stand for (`EbibleTextSource.CharacterReferences`).
- **The three repairs** are in `Resources/Essenthos/texts/TAMOV1957/corrections.tsv`:
  - a slash typed before Genesis 4:1 is taken off;
  - a verse number in parentheses inside 1 Samuel 20:42, "(43)", is left out;
  - a verse number in parentheses inside Psalm 127:5, "(6)", is left out.
- **Not repaired:** the apostrophe at 2 Chronicles 30:15 may stand for the printing's semicolon. It stays as typed.

## Attribution (RUL-0181)

Credited to the Bible Society of India and Ceylon and its 1957 printing, to The Free Bible Foundation (www.tfbf.in) and its volunteers, who scanned and typed it, and to the Internet Archive, which holds the scans.

## Alignment

None exists: there are no Strong numbers and no word alignment. The text reaches the originals only through the project's own composition, with KJV and BSB as middle texts (`ComposedSource`). It is held to hand floors in `Resources/Essenthos/mapping/TAMOV1957-BHSA/floors.tsv` and `TAMOV1957-NESTLE1904/floors.tsv`.

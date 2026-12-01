# *.usfm — Bíblia Bereia — CC0 1.0 Universal (public domain dedication)

**Bíblia Bereia**, a translation of the whole Bible into Brazilian Portuguese published by its makers at
<https://www.bibliabereia.org>. Loaded as `BEREIA`, language `por`; the Portuguese main text (TSK-2143,
owner 2026-12-01: "download and add what is useful, licences checked at the holder").

## The rights holder's own statement

Read at the makers' own site on **2026-12-01** (RUL-0207: the holder is the translation's makers; no other
publisher or distributor is involved).

1. **The download page**, <https://www.bibliabereia.org/baixar>, section "Licença": "A Bíblia Bereia é dedicada
   ao domínio público sob a Creative Commons CC0 1.0 Universal. Você pode usar, copiar e distribuir o texto
   livremente." Its footer, on every page of the site: "Bíblia Bereia. Dedicada ao domínio público sob a
   Creative Commons CC0 1.0 Universal."
2. **`LEIA-ME.txt`**, inside the archive and kept beside these files: "Esta tradução é dedicada ao domínio
   público sob a Creative Commons CC0 1.0 Universal. Use, copie e distribua livremente.
   https://creativecommons.org/publicdomain/zero/1.0/deed.pt-br"

CC0 waives every right the makers hold, to the extent the law allows; nothing is owed, and the text is credited
anyway (RUL-0181).

## What was taken

The archive `https://www.bibliabereia.org/baixar/biblia-bereia-usfm.zip` as served on 2026-12-01: 1,602,576
bytes, SHA-256 `258e91596113cda4047a0f8fc9da747575dc91939a2cc6ac93a3afa18762a332`, `Last-Modified: Sun, 29 Nov
2026 17:18:34 GMT`, every file inside dated 2026-11-29 17:18:34. It holds `AT/` (39 books) and `NT/` (27 books),
one USFM file per book, and `LEIA-ME.txt`. `scripts/fetch-open-texts.ps1` (action `fetch-open-texts`) installs the
66 books side by side under their own names with `LEIA-ME.txt`, holds every file to the SHA-256 in
`scripts/fetch-open-texts.sha256` and re-reads both statements above first.

**66 books, 31,103 verses, 687,725 words (23,145 Old Testament, 7,958 New).** Numbered as the English Bibles are; a psalm's
title (`\d`) stands before its first verse. The files' `\id` lines name the books in Portuguese abbreviations
(`Gn`, `Êx`, `Jo`), not USFM codes; the number each file name begins with (01-GEN … 66-REV) places it. Section
headings (`\s1`, `\s2`), the parallel passages printed under them (`\r`) and the acrostic letters of Psalm 119
(`\qa`) are its editors' and are not loaded; its 4,720 footnotes are, as notes.

## A text still being revised

The download page: "O texto ainda está sendo revisado, e o arquivo USFM sempre traz a mesma versão exibida em
Ler." The archive is replaced at the same address whenever the text changes, so the fetch is pinned to the bytes
of 2026-11-29 and refuses newer ones; a later revision is read, pinned and loaded as a new copy.

How it is made, from the site's home page (read 2026-12-01): it began as an AI draft from the English of the
Berean Standard Bible ("A Bíblia Bereia começou como um rascunho gerado por IA a partir do texto em inglês da
Berean Standard Bible"), which BibleHub supplied ("Muito obrigado ao BibleHub por disponibilizar gratuitamente a
Berean Standard Bible e a Berean Literal Bible, e por fornecer a tradução inicial por IA"). Since then AI agents
compare the Portuguese with the Hebrew, Aramaic and Greek word by word and propose corrections with the passage of
the original that justifies each; another agent tries to refute them; corrections are applied by a program, and
a human editor reads every changed line and accepts or reverts it. Each book has had 5 to 22 passes; 135,132
changed lines between January 2025 and November 2026. A book is left when a pass finds almost nothing, then
takes readers' suggestions and a yearly revision for three years before it is fixed. The text's `About` here
says so: an AI-begun, human-edited translation, not a fixed edition.

The New Testament follows the critical text (NA28/UBS5, its notes say): Matthew 17:21, Acts 8:37, Romans 16:24 and
the like stand in square brackets with a note; 1 John 5:7's heavenly witnesses are only in a note. The divine
name is written `YaHWeH`.

## Alignment

None is published. The text reaches the originals only through the project's own composition (KJV and BSB as
middle texts, `ComposedSource`), held to the hand floors in `Resources/Essenthos/mapping/BEREIA-BHSA/floors.tsv`
and `BEREIA-NESTLE1904/floors.tsv`.

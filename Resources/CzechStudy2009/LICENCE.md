# CzeCSP — Český studijní překlad (Czech Study Translation), 2009 — CC BY-NC-ND 4.0

**Český studijní překlad Bible (ČSP), © Nakladatelství KMS, s.r.o.** Loaded as `CSP2009`, language `ces`: the main
Czech text (owner, 2026-11-24), beside the Bible of Kralice (`BKR1613`).

The SWORD module `CzeCSP` 1.4.1 as CrossWire publishes it, read at the source on **2026-11-24**:
`https://www.crosswire.org/ftpmirror/pub/sword/packages/rawzip/CzeCSP.zip` (SHA-256
`d4e92e42ad067658fe644780d585be0e98ce801ccbb902a2837f9f3a208b76b9`; module files dated 2022-08-11; History
`1.4=(2018-12-16) New technology for generating data inc. fixes and errata`, `1.4.1=(2022-08-02) Fix typo in
configuration file`). `scripts/fetch-west-slavic.ps1` fetches it into `CzechStudy2009/CzeCSP`, holds the archive and
every file to `scripts/fetch-west-slavic.sha256` and re-reads the conf's licence line first. Taken on the owner's
approval of 2026-11-24 (TSK-1997).

**66 books, 31,169 verses, 569,357 words** as loaded. The module is in SWORD's German versification: the Old
Testament is numbered as the Hebrew is (a psalm's title is verse 1); the frame places it (`original`, measured
against `BKR1613`: two chapters of 1,189 read off by a verse, Job 37 and Ecclesiastes 7, both where the two
translations divide differently).

## The licence

1. **The module's conf**, `mods.d/czecsp.conf`, kept beside the module: `DistributionLicense=Creative Commons:
   BY-NC-ND 4.0`, `CopyrightHolder=Nakladatelství KMS, s.r.o`, `ShortPromo=http://www.biblecsp.cz/`,
   `TextSource=original XML text from the translators`.
2. **The publisher's site**, <https://biblecsp.cz/> (read 2026-11-24): "Copyright © 2026 Český studijní překlad
   Bible"; it names no licence, lists Sword among the free programs that carry ČSP ("Sword (zdarma)",
   <https://biblecsp.cz/ke-stazeni/csp-v-biblickych-softwarech/>) and sells an e-reader edition. Nothing there
   contradicts the conf; the conf is the only statement of terms attached to these bytes.

## What is read, and what NoDerivatives reaches here (RUL-0183)

The verses are served unchanged, every word and sign as the module prints them (the corner brackets ⌈ ⌉ around
wording a note gives literally, the square brackets of supplied words), and no correction is made (owner,
2026-11-24); served for non-commercial use, which this project is (NOT-0014). The links to the Hebrew and the Greek
are a layer beside the text and change none of its words. Loaded beside the verse: the translators' study notes
(26,827) and cross references (34,647). Not read: the section headings the module prints inside the verse
(`<title type="chapter">`), the 22,555 notes pointing to tables of the printed volume (`x-index`, "Pozn. 81 v
tabulce na str. 1499"), and the Strong numbers and parsing codes on 4,377 New Testament words, which tag a word
here and there (`Bůh` with G3588, the article) and are not a tagging of the text.

## Alignment

None exists. The text reaches the originals only through the project's own composition (KJV and BSB as middle
texts), held to the hand floors of its pairs.

## Withdrawn from publication, 2026-12-01 (PRB-2135, TSK-2136)

The licence above is CrossWire's statement in `czecsp.conf`, not the rights holder's. Under RUL-0207 a copyrighted
text's terms are read from its rights holder, and Nakladatelství KMS states none: biblecsp.cz, read again on
2026-12-01 (home, ke-stazeni, csp-v-biblickych-softwarech, pro-ctecky, ruzne), says only "Copyright © 2026 Český
studijní překlad Bible", and the owner was told the translation is restricted. So the owner withdrew it: the text
stays in this machine's corpus, loaded and mapped, marked as withdrawn wherever it is shown, and no release carries it
or anything made from it (`Essenthos.Corpus/Corpus/WithdrawnTexts.tsv`; `forge release` makes the release from a copy
without it). It comes back on the day KMS grants it in writing (office@biblecsp.cz). The source, the mapping floors and
the tests stay meanwhile. Czech readers open the Kralice Bible (BKR1613) until a replacement is loaded (TSK-2137).

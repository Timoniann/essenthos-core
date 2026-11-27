# Strong's dictionary in Ukrainian -- a machine translation, and whose is which

**This is not Strong's dictionary in Ukrainian. It is one model's reading of Strong's
dictionary, rendered into Ukrainian on a date, and it says so on every row.**

## The English underneath

*A Concise Dictionary of the Words in the Hebrew Bible* and *...in the Greek New Testament*, by
**James Strong, LL.D., S.T.D.**, Hunt & Eaton, 1890. **Public Domain**, declared in the OSIS header
of the files this was made from -- see `Resources/Strong/LICENCE.md`, which also records the one
part of those files that is *not* public domain and is not translated here: the TWOT reference on
6,070 Hebrew entries, under a 1980 Moody Bible Institute copyright. The TWOT reference is an
identifier and this file does not carry it.

Because Strong's own text is public domain, translating it needs nobody's permission. That is a
statement about the English and not about this file.

## This file

- **Produced by:** the Essenthos project, `scripts/lexicon.py`.
- **Method:** `model-translation` -- a language model, given the English fields and a glossary of
  Strong's fixed qualifiers, asked for Ukrainian.
- **Model, prompt version and date:** on every row, in `model`, `prompt_version` and
  `translated_at`. They are not metadata about the file; they are part of the claim.
- **Not translated, because they are identifiers and not language:** the lemma, the transliteration,
  the pronunciation, the morphology code, the see-also numbers and the TWOT reference. A translated
  identifier breaks a lookup and nothing says it has.
- **Rendered rather than translated:** `kjv_definition`. The English is the list of words the King
  James actually uses, in Strong's affix notation; what is here is the senses those renderings
  carry. It does not point into the King James text and the English must be shown beside it.

## What a reader is owed

The English, next to it. A Ukrainian gloss standing alone reads as Strong saying it, and
Strong did not say it -- a machine did, once, and nobody has checked that row.

## prefixes.tsv

Not Strong's and not a translation of him. The entries of the six prefixes BHSA writes as words and numbers from the
Open Hebrew Bible (H9000 וְ, H9003 בְּ, H9004 כְּ, H9005 לְ, H9008 הֲ, H9009 הַ), which Strong's dictionary has no entry
for: short grammar notes in English, Ukrainian, German and Spanish, written for this project by a language model
(claude-opus-5-5, 2026-11-18), as every row's `source` says. This project's own work.

## The form dictionaries (`uk.json`, `en.json`, `ru.json`, `de.json`, `es.json`, `el.json`, `greek-*.json`)

Not Strong's either, and not a translation of anybody's text. What each written form of the Hebrew Bible (BHSA) and
of the Greek New Testament (Nestle 1904) means in Ukrainian, English, Russian, German, Spanish and, for a Hebrew form,
Koine Greek, written by a language model (claude-haiku-5-5, Anthropic) on 2026-11-26 in batches on the owner's key
(TSK-2061), by `scripts/haiku-map/lexicon.py`. `forms.tsv` names each file, its original, language, model, day and
run; the run is archived under `generation/model-links-haiku-2026-11-26-v1/lexicon`. The files are model output and
stay out of git; the disk and the backup keep them.

- **Keyed by** the form as BHSA or Nestle spells it (or MACULA Greek's normalised spelling), its grammar in words and
  its English gloss, as `scripts/haiku-map/prepare.py` described the form to the model. The descriptions are made from
  **MACULA Hebrew** and **MACULA Greek Linguistic Datasets** (© 2022-2024 Biblica, Inc., CC BY 4.0), whose glosses
  are **Andi Wu's Cherith Glosses** (CC BY 4.0) and, for the Greek, the **Berean Interlinear**'s (public domain);
  the Hebrew grammar is the **Open Scriptures Hebrew Bible**'s (CC BY 4.0). BHSA's own gloss (CC BY-NC 4.0) stands in
  where MACULA could not be joined to a word. Nothing of those descriptions is served; the key only finds the meaning.
- **Form-level, not contextual.** One meaning per form wherever it stands; a form with two parsings or two glosses is
  two keys. The Hebrew was read by eye on a pilot of 200 forms a language before the whole run; no entry was checked
  one by one.
- **What a reader is owed.** The word card shows a meaning under the gloss as a machine rendering of the form, with
  the model and the day, never in place of the gloss or the dictionary entry. This project's own work, under
  CC BY-NC 4.0 (dataset `form-meaning`), crediting MACULA as above.

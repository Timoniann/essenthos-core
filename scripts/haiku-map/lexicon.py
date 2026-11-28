"""
Lexicons of every Hebrew word form of the Old Testament (BHSA, with Macula's morphology and gloss), one per
language, written by Haiku 5.5 in batches on the owner's key (TSK-2059; cap and estimate on TSK-2061).

Each entry says, in the target language, everything that one written Hebrew word carries: the meaning, the
verb's subject person, a pronoun suffix, the number. Keys are prepare.py's form keys (form | morphology |
gloss), so one written form with two senses or two parsings has two entries.

  lexicon.py --work W --lang en [--lang ru ...] [--limit N]

Writes Resources/Essenthos/lexicon/<lang>.json ({key: rendering}) and keeps what is already there: a rerun
sends only the forms still missing.
"""
import argparse
import json
import re
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import claude_api  # noqa: E402

CORE = Path(__file__).resolve().parents[2]
OUT = CORE / 'Resources' / 'Essenthos' / 'lexicon'
MODEL = 'claude-haiku-5-5'
CAP_USD = 100.0          # the owner's cap for 2026-11-26, every haiku-* label together (TSK-2059, TSK-2061)
PER_REQUEST = 40
# letters an entry of the language must not hold (a name half in Latin, «Еліhu»): such an entry is not kept,
# so the next run asks again
FOREIGN = {'uk': r'[A-Za-zÀ-ÿЁёЫыЭэЪъ]', 'ru': r'[A-Za-zÀ-ÿІіЇїЄєҐґ]', 'el': r'[A-Za-zÀ-ÿА-яЁёІіЇїЄєҐґ]',
           'en': r'[А-яЁёΑ-ωІіЇїЄє]', 'de': r'[А-яЁёΑ-ωІіЇїЄє]', 'es': r'[А-яЁёΑ-ωІіЇїЄє]',
           'la': r'[А-яЁёІіЇїЄєҐґͰ-Ͽἀ-῿א-ת]'}
SCRIPT = {'uk': 'Ukrainian Cyrillic letters', 'ru': 'Russian Cyrillic letters', 'el': 'Greek letters',
          'en': 'Latin letters', 'de': 'Latin letters', 'es': 'Latin letters', 'la': 'Latin letters'}

EXAMPLE_FORMS = [
    ('וַ', 'conjunction', 'and', 'H9000', 'καί'),
    ('יֹּאמֶר', 'verb wayyiqtol qal 3msg', 'he.said', 'H559', 'λέγω'),
    ('הַ', 'particle definite article', 'the', 'H9009', 'ὁ'),
    ('עֲבָדָיו', 'noun common mpl construct + suffix 3msg "his"', 'servants his', 'H5650', 'παῖς'),
    ('אֵת', 'particle direct object marker', '(et)', 'H853', ''),
    ('תֹּאכַל', 'verb yiqtol qal 2msg', 'you.will.eat', 'H398', 'ἐσθίω'),
    ('כָּמוֹךָ', 'preposition + suffix 2msg "yourself"', 'like yourself', 'H3644', 'ὡς'),
    ('רֹפְאִים', 'verb participle active qal mpl', 'physicians', 'H7495', 'ἐνταφιαστής'),
    ('לַ', 'preposition', 'to', 'H9005', ''),
    ('עֵץ', 'noun common msg construct', 'the.tree', 'H6086', 'ξύλον'),
]

LANGS = {
    'uk': {
        'name': 'Ukrainian', 'bible': "Ivan Ohienko's Ukrainian Bible",
        'names': 'יִצְחָק "Ісак", יוֹסֵף "Йосип", מִצְרַיִם "Єгипет / єгипетський", יְהוָה "Господь", אֱלֹהִים "Бог"',
        'pronoun': '"(він) створив"', 'suffix': 'אִשְׁתּוֹ "жінка + його / свій"',
        'answers': ['і / та / а', '(він) сказав / промовив', '—', 'раби + його / свої', '—',
                    '(ти) будеш їсти / їстимеш', 'як ти сам / як самого себе', 'лікарі / ті, хто лікує',
                    'до / для / щоб (перед інфінітивом)', 'дерево'],
    },
    'en': {
        'name': 'English', 'bible': 'the King James Version and other English Bibles',
        'names': 'יִצְחָק "Isaac", יוֹסֵף "Joseph", מִצְרַיִם "Egypt / Egyptian", יְהוָה "the LORD", אֱלֹהִים "God"',
        'pronoun': '"(he) created"', 'suffix': 'אִשְׁתּוֹ "wife + his"',
        'answers': ['and / then / but', '(he) said', '—', 'servants + his', '—',
                    '(you) shall eat / will eat', 'as yourself / like you', 'physicians / those who heal',
                    'to / for (to before an infinitive)', 'tree'],
    },
    'ru': {
        'name': 'Russian', 'bible': 'the Russian Synodal Bible',
        'names': 'יִצְחָק "Исаак", יוֹסֵף "Иосиф", מִצְרַיִם "Египет / египетский", יְהוָה "Господь", אֱלֹהִים "Бог"',
        'pronoun': '"(он) сотворил"', 'suffix': 'אִשְׁתּוֹ "жена + его / своя"',
        'answers': ['и / а / но', '(он) сказал', '—', 'рабы + его / свои', '—',
                    '(ты) будешь есть', 'как самого себя / как ты', 'врачи / те, кто лечит',
                    'к / для / чтобы (перед инфинитивом)', 'дерево'],
    },
    'de': {
        'name': 'German', 'bible': "Luther's German Bible and other German Bibles",
        'names': 'יִצְחָק "Isaak", יוֹסֵף "Joseph", מִצְרַיִם "Ägypten / ägyptisch", יְהוָה "der HERR", אֱלֹהִים "Gott"',
        'pronoun': '"(er) schuf"', 'suffix': 'אִשְׁתּוֹ "Frau + seine"',
        'answers': ['und / da / aber', '(er) sprach / sagte', '—', 'Knechte + seine', '—',
                    '(du) wirst essen / sollst essen', 'wie dich selbst / wie du', 'Ärzte / die Heilenden',
                    'zu / für / um zu (vor einem Infinitiv)', 'Baum'],
    },
    'es': {
        'name': 'Spanish', 'bible': 'the Reina-Valera and other Spanish Bibles',
        'names': 'יִצְחָק "Isaac", יוֹסֵף "José", מִצְרַיִם "Egipto / egipcio", יְהוָה "Jehová / el SEÑOR", אֱלֹהִים "Dios"',
        'pronoun': '"(él) creó"', 'suffix': 'אִשְׁתּוֹ "mujer + suya / su"',
        'answers': ['y / entonces / pero', '(él) dijo', '—', 'siervos + suyos / sus siervos', '—',
                    '(tú) comerás', 'como a ti mismo / como tú', 'médicos / los que sanan',
                    'a / para (para antes de un infinitivo)', 'árbol'],
    },
    'la': {
        'name': 'Latin', 'bible': 'the Clementine Vulgate',
        'names': 'יִצְחָק "Isaac", יוֹסֵף "Ioseph", מִצְרַיִם "Aegyptus / Aegyptius", יְהוָה "Dominus", אֱלֹהִים "Deus"',
        'pronoun': '"(is) creavit"', 'suffix': 'אִשְׁתּוֹ "uxor + eius / sua"',
        'answers': ['et / autem / -que', '(is) dixit / ait', '—', 'servi + eius / sui', '—',
                    '(tu) comedes / vesceris', 'sicut te ipsum / sicut tu', 'medici / qui curant',
                    'ad / in / ut (ante infinitivum)', 'lignum / arbor'],
    },
    'el': {
        'name': 'Koine Greek', 'bible': 'the Septuagint',
        'names': 'יִצְחָק "Ἰσαάκ", יוֹסֵף "Ἰωσήφ", מִצְרַיִם "Αἴγυπτος / Αἰγύπτιος", יְהוָה "κύριος", אֱלֹהִים "θεός"',
        'pronoun': '"ἐποίησεν (αὐτός)"', 'suffix': 'אִשְׁתּוֹ "γυνή + αὐτοῦ"',
        'answers': ['καί / δέ', 'εἶπεν (αὐτός)', 'ὁ / ἡ / τό', 'παῖδες + αὐτοῦ / δοῦλοι αὐτοῦ', '—',
                    'φάγῃ / ἔδεσαι', 'ὡς σεαυτόν', 'ἰατροί / ἐνταφιασταί',
                    'εἰς / πρός / τοῦ (+ infinitive)', 'ξύλον'],
    },
}

SCHEMA = {'type': 'object', 'additionalProperties': False, 'required': ['items'],
          'properties': {'items': {'type': 'array', 'items': {
              'type': 'object', 'additionalProperties': False, 'required': ['i', 'r'],
              'properties': {'i': {'type': 'integer'}, 'r': {'type': 'string'}}}}}}


def line(i, form, morph, gloss, strong, lxx, greek):
    hint = f' | LXX: {lxx}' if greek and lxx else ''
    return f'{i}. {form} | {morph or "?"} | {gloss} | {strong}{hint}'


def system(code):
    c = LANGS[code]
    greek = code == 'el'
    shots = '\n'.join(line(i + 1, *f, greek) for i, f in enumerate(EXAMPLE_FORMS))
    answer = json.dumps({'items': [{'i': i + 1, 'r': r} for i, r in enumerate(c['answers'])]}, ensure_ascii=False)
    article = ('The article הַ: the Greek article, as the Septuagint renders it. The object marker אֵת has no word: write "—".'
               if greek else
               'The article הַ and the object marker אֵת (H853) have no word of their own: write "—". Only those two: '
               'never for a noun or verb, even when its English gloss begins with "the" or "of" (עֵץ "the.tree" is a tree).')
    lxx = ("\n- The LXX column, where present, is the Septuagint's usual word for this Hebrew word: prefer it when it fits "
           "this form, and put it in the form this Hebrew word needs (case, number, person, tense).") if greek else ''
    return f"""<task>
You write a {c['name']} lexicon of Biblical Hebrew word forms. It will be used to match each Hebrew word of a verse with the words of {c['bible']}, so every entry must say, in {c['name']} words, everything that this one written Hebrew word carries.
</task>

<input>
Numbered lines: number. Hebrew form | grammar | English gloss | Strong number{' | LXX: the Septuagint word' if greek else ''}.
In this corpus prefixes are separate words: the conjunction וְ, the prepositions בְּ לְ כְּ מִן, and the article הַ each come as a form of their own. A pronoun suffix stays on its word and the grammar shows it as "+ suffix 3msg "his"".
</input>

<rules>
- Verb: the meaning in the person, number, gender, tense and mood its form has. Show the subject the ending carries: {c['pronoun']}. Wayyiqtol tells a past event; yiqtol a future or a command; an imperative is a command; an infinitive the infinitive; a participle "the one who does it" or the agent noun.
- Pronoun suffix: write it after "+": {c['suffix']}; on a verb it is the object, on a preposition the pronoun governed by it.
- A prefix or particle: its usual renderings, the commonest first. {article}
- Nouns and adjectives: the noun or adjective, plural for a plural, with the construct meaning where the language marks it.
- Names: the traditional form of {c['bible']}: {c['names']}. A name in its basic (nominative) form, unless the gloss says "of".{lxx}
- Up to three different renderings separated by " / ", the commonest first. At most eight words; no explanations.
- Write in {SCRIPT[code]} only, names too; no Hebrew, no transliteration.
</rules>

<examples>
<example>
{shots}
→ {answer}
</example>
</examples>

Answer with the JSON only: one item per numbered line, in order."""


# ------------------------------------------------------------------------------------- Greek (New Testament)
# Nestle 1904 forms with Macula Greek's morphology and gloss (prepare.py --testament nt). Written to
# lexicon/greek-<lang>.json; the Hebrew lexicons stay <lang>.json.

GREEK_FORMS = [
    ('καί', 'conj coordinating', 'and', 'G2532'),
    ('εἶπεν', 'verb aorist active indicative 3sg', 'said', 'G2036'),
    ('ὁ', 'det nominative msg', 'the', 'G3588'),
    ('αὐτοῦ', 'pron personal genitive 3msg', 'of him', 'G846'),
    ('ἐν', 'prep', 'in', 'G1722'),
    ('λέγων', 'verb present active participle nominative msg', 'saying', 'G3004'),
    ('Ἰησοῦς', 'noun proper nominative msg', 'Jesus', 'G2424'),
    ('ἀγαπήσεις', 'verb future active indicative 2sg', 'You will love', 'G25'),
    ('οὐρανῶν', 'noun common genitive mpl', 'of [the] heavens', 'G3772'),
    ('ἵνα', 'conj subordinating', 'that', 'G2443'),
]
GREEK_ANSWERS = {
    'uk': ['і / та / а', '(він) сказав / промовив', '— / той (як займенник)', 'його / свій', 'в / у / серед',
           'кажучи / говорячи', 'Ісус', '(ти) будеш любити / полюбиш', 'небес / небесний', 'щоб / аби / що'],
    'en': ['and / also / even', '(he) said', '— / he (as a pronoun)', 'his / of him', 'in / among / by',
           'saying', 'Jesus', '(you) shall love', 'of heaven / of the heavens', 'that / so that / in order to'],
    'ru': ['и / а / также', '(он) сказал', '— / тот (как местоимение)', 'его / свой', 'в / среди / при',
           'говоря', 'Иисус', '(ты) возлюбишь / будешь любить', 'небес / небесный', 'чтобы / дабы / что'],
    'de': ['und / auch / sogar', '(er) sprach / sagte', '— / der (als Pronomen)', 'sein / seiner', 'in / unter / bei',
           'sagend / und sprach', 'Jesus', '(du) sollst lieben', 'der Himmel / himmlisch', 'damit / dass / auf dass'],
    'es': ['y / también / aun', '(él) dijo', '— / él (como pronombre)', 'su / de él', 'en / entre / con',
           'diciendo', 'Jesús', '(tú) amarás', 'de los cielos / celestial', 'para que / que / a fin de que'],
    'la': ['et / etiam / autem', '(is) dixit / ait', '— / ille (ut pronomen)', 'eius / suus', 'in / inter / apud',
           'dicens', 'Iesus', '(tu) diliges', 'caelorum / caelestis', 'ut / ne / quia'],
}
GREEK_NAMES = {
    'uk': 'Ἰησοῦς "Ісус", Πέτρος "Петро", Ἰωάννης "Іван", Ἰερουσαλήμ "Єрусалим", κύριος "Господь", θεός "Бог"',
    'en': 'Ἰησοῦς "Jesus", Πέτρος "Peter", Ἰωάννης "John", Ἰερουσαλήμ "Jerusalem", κύριος "Lord", θεός "God"',
    'ru': 'Ἰησοῦς "Иисус", Πέτρος "Пётр", Ἰωάννης "Иоанн", Ἰερουσαλήμ "Иерусалим", κύριος "Господь", θεός "Бог"',
    'de': 'Ἰησοῦς "Jesus", Πέτρος "Petrus", Ἰωάννης "Johannes", Ἰερουσαλήμ "Jerusalem", κύριος "Herr", θεός "Gott"',
    'es': 'Ἰησοῦς "Jesús", Πέτρος "Pedro", Ἰωάννης "Juan", Ἰερουσαλήμ "Jerusalén", κύριος "Señor", θεός "Dios"',
    'la': 'Ἰησοῦς "Iesus", Πέτρος "Petrus", Ἰωάννης "Ioannes", Ἰερουσαλήμ "Ierusalem", κύριος "Dominus", θεός "Deus"',
}


def greek_line(i, form, morph, gloss, strong):
    return f'{i}. {form} | {morph or "?"} | {gloss} | {strong}'


def greek_system(code):
    c = LANGS[code]
    shots = '\n'.join(greek_line(i + 1, *f) for i, f in enumerate(GREEK_FORMS))
    answer = json.dumps({'items': [{'i': i + 1, 'r': r} for i, r in enumerate(GREEK_ANSWERS[code])]},
                        ensure_ascii=False)
    return f"""<task>
You write a {c['name']} lexicon of New Testament Greek word forms (Nestle 1904). It will be used to match each Greek word of a verse with the words of {c['bible']}, so every entry must say, in {c['name']} words, everything that this one written Greek word carries.
</task>

<input>
Numbered lines: number. Greek form | grammar | English gloss | Strong number.
</input>

<rules>
- Verb: the meaning in the person, number, tense, voice and mood its form has. Show the subject the ending carries: {c['pronoun']}. An aorist or imperfect tells a past event; a future the future; an imperative a command; an infinitive the infinitive; a participle the participle as the language best says it (a gerund, "the one who…", or a relative clause), in its case where it acts as a noun.
- Noun, adjective, pronoun: the word in the case, number and gender of the form, as the language says it: a genitive often as "of …" or the genitive case, a dative as "to …" or the dative case.
- The article ὁ ἡ τό only marking a noun has no word: write "—", then "/" and the pronoun it renders where it stands as one ("ὁ δέ" = "he").
- A particle or conjunction (καί, δέ, γάρ, οὖν, ἵνα, ὅτι): its usual renderings, the commonest first. An untranslated emphatic particle may be "—".
- Names: the traditional form of {c['bible']}: {GREEK_NAMES[code]}. A name in its basic (nominative) form, unless the form is in another case.
- Up to three different renderings separated by " / ", the commonest first. At most eight words; no explanations.
- Write in {SCRIPT[code]} only, names too; no Greek, no transliteration.
</rules>

<examples>
<example>
{shots}
→ {answer}
</example>
</examples>

Answer with the JSON only: one item per numbered line, in order."""


def spent_all(prefix='haiku-'):
    labels = {r['label'] for r in claude_api.ledger_rows() if r['label'].startswith(prefix)}
    return sum(claude_api.spent(label) for label in labels)


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--work', required=True, type=Path)
    ap.add_argument('--lang', action='append', required=True, choices=sorted(LANGS))
    ap.add_argument('--limit', type=int, default=0, help='only the first N missing forms (a pilot)')
    ap.add_argument('--label', default='', help='the ledger label of this run (default haiku-lex-<langs>)')
    ap.add_argument('--source', choices=('hebrew', 'greek'), default='hebrew',
                    help='greek: Nestle forms from prepare.py --testament nt, into greek-<lang>.json')
    ap.add_argument('--cap', type=float, default=CAP_USD, help='USD the labels under --cap-prefix may spend together')
    ap.add_argument('--cap-prefix', default='haiku-')
    a = ap.parse_args()
    greek = a.source == 'greek'
    forms = json.loads((a.work / 'forms.json').read_text(encoding='utf-8'))
    keys_all = sorted(k for k, f in forms.items() if not f['elided'])
    OUT.mkdir(parents=True, exist_ok=True)
    lexicons, chunks, requests = {}, {}, []
    out_name = (lambda code: f'greek-{code}.json') if greek else (lambda code: f'{code}.json')
    for code in a.lang:
        if greek and code not in GREEK_ANSWERS:
            raise SystemExit(f'{code}: no Greek examples (the Greek lexicon is for translations of the Greek)')
        path = OUT / out_name(code)
        old = json.loads(path.read_text(encoding='utf-8')) if path.exists() else {}
        # forms prepare.py no longer makes go, and so do entries in foreign letters (asked again)
        lexicons[code] = {k: v for k, v in old.items() if k in forms and not re.search(FOREIGN[code], v)}
        keys = [k for k in keys_all if k not in lexicons[code]]
        if a.limit:
            keys = keys[:a.limit]
        print(f'{code}: {len(lexicons[code])} kept, {len(keys)} to ask')
        sys_prompt = greek_system(code) if greek else system(code)
        for n in range(0, len(keys), PER_REQUEST):
            cid = f'{code}-{n // PER_REQUEST:05d}'
            chunk = keys[n:n + PER_REQUEST]
            chunks[cid] = (code, chunk)
            if greek:
                text = '\n'.join(greek_line(i + 1, forms[k]['form'], forms[k]['morph'], forms[k]['gloss'],
                                            forms[k]['strong']) for i, k in enumerate(chunk))
            else:
                text = '\n'.join(line(i + 1, forms[k]['form'], forms[k]['morph'], forms[k]['gloss'], forms[k]['strong'],
                                      forms[k].get('lxx', ''), code == 'el') for i, k in enumerate(chunk))
            p = claude_api.build_params(text, system=sys_prompt, model=MODEL, effort='low', max_tokens=2000,
                                        schema=SCHEMA, ttl='5m')
            p['thinking'] = {'type': 'disabled'}
            requests.append((cid, p))
    if not requests:
        print('complete')
        return
    # one batch for every language: a batch waits minutes in the queue whatever its size
    label = a.label or 'haiku-lex-' + ('greek-' if greek else '') + '-'.join(a.lang)
    left = a.cap - spent_all(a.cap_prefix)
    print(f'{len(requests)} requests in one batch, label {label}; ${left:.2f} left under the cap')
    answers, failures = claude_api.run_batch(requests, label=label, cap_usd=claude_api.spent(label) + left)
    got, foreign = dict.fromkeys(a.lang, 0), dict.fromkeys(a.lang, 0)
    for cid, (code, chunk) in chunks.items():
        try:
            items = {it['i']: it['r'] for it in json.loads(answers.get(cid, '{}')).get('items', [])}
        except json.JSONDecodeError:
            failures[cid] = 'bad json'
            continue
        for i, k in enumerate(chunk):
            r = items.get(i + 1, '').strip()
            if not r:
                continue
            if re.search(FOREIGN[code], r):
                foreign[code] += 1
                continue
            lexicons[code][k] = r
            got[code] += 1
    for code in a.lang:
        (OUT / out_name(code)).write_text(json.dumps(lexicons[code], ensure_ascii=False, indent=0, sort_keys=True),
                                          encoding='utf-8')
        print(f'{code}: +{got[code]} entries, {len(lexicons[code])} in all; {foreign[code]} refused for foreign letters')
    print(f'{len(failures)} failed requests')

if __name__ == '__main__':
    main()

"""
The Haiku mapping pilot (TSK-2059): a Ukrainian lexicon of Hebrew forms, then map, check and score.

  hm.py pick     --work W [--n 100]              choose the pilot verses (gold verses, spread evenly)
  hm.py lexicon  --work W                        Ukrainian rendering of every form in the pilot verses
  hm.py map      --work W --run R [--effort low] [--grammar]   map the pilot verses with the lexicon
  hm.py check    --work W --run R --from M       a second reading that corrects run M
  hm.py score    --work W --run R                precision and recall against the Codex gold
  hm.py dry      --work W --pilot P --n 20       build a pilot's requests, send nothing, price the whole run

Each paid step is one batch on the owner's key through scripts/claude_api.py, label haiku-map-<step>; --cap
is what the labels under --cap-prefix may spend together (RUL-0199), and nothing is sent without it.
--lang en maps the King James Version, --lang ru the Synodal (--gold: its blind hand gold, for score), --lang la the
Clementine Vulgate (--gold as for ru).
--examples gives another Ukrainian translation its own name, example verses with hand gold, and added rules.
"""
import argparse
import json
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parents[1]))
import claude_api  # noqa: E402

MODEL = 'claude-haiku-5-5'
CAP_USD = 0.0          # --cap: what the labels under CAP_PREFIX may spend together, as the owner set it (RUL-0199)
CAP_PREFIX = 'haiku-'  # --cap-prefix: the ledger labels that cap counts
SENT = []             # batch ids of the first chunks, already sent (--sent)
CHUNK = 4000           # requests per batch: a batch holds at most 256 MB, and a map request is about 30 KB
EXAMPLES = ['Gen.4.1', 'Gen.50.2', 'Exod.20.2', 'Lev.19.18', 'Gen.11.13', 'Exod.14.1']
EXAMPLES_UK = list(EXAMPLES)
NO_WORD = '—'
PROFILE = {}           # --examples: {"name", "ot"/"nt": {verse: [[u, h], ...]}, "rules_ot"/"rules_nt": [line, ...]}


def max_tokens_for(v):
    return grc_max_tokens(v) if LANG == 'grc' else 8000


def custom_id(verse):
    """A batch custom_id allows [A-Za-z0-9_-] only: '1 Sam.1.2' -> '1-Sam_1_2'."""
    return verse.replace(' ', '-').replace('.', '_')


def verse_id(custom):
    return custom.replace('_', '.').replace('-', ' ')


def load(work):
    return [json.loads(line) for line in (work / 'verses.jsonl').open(encoding='utf-8')]


def jdump(path, obj):
    path.write_text(json.dumps(obj, ensure_ascii=False, indent=1), encoding='utf-8')


def spent_all():
    return sum(claude_api.spent(label) for label in
               {r['label'] for r in claude_api.ledger_rows() if r['label'].startswith(CAP_PREFIX)})


def run(requests, label):
    """Send in batches of CHUNK, all at once, then collect them all; the batch ids are kept in the ledger folder."""
    chunks = [requests[i:i + CHUNK] for i in range(0, len(requests), CHUNK)]
    ids, reserved = [], 0.0
    for n, chunk in enumerate(chunks):
        if n < len(SENT):  # sent by an earlier run that stopped (--sent): collect it, do not send it again
            ids.append(SENT[n])
            reserved += claude_api.batch_plan(chunk)['reserve_usd']
            print(f'reusing {SENT[n]}: {len(chunk)} requests', flush=True)
            continue
        left = CAP_USD - spent_all() - reserved  # the batches already sent may still spend up to their reserve
        ids.append(claude_api.batch_submit(chunk, label=label, cap_usd=claude_api.spent(label) + left))
        reserved += claude_api.batch_plan(chunk)['reserve_usd']
        print(f'sent {ids[-1]}: {len(chunk)} requests', flush=True)
    out, failures = {}, {}
    for batch_id in ids:
        claude_api.batch_wait(batch_id)
        answers, failed = claude_api.batch_results(batch_id, label=label)
        failures.update(failed)
        for cid, text in answers.items():
            try:
                out[cid] = json.loads(text)
            except json.JSONDecodeError:
                failures[cid] = 'bad json'
    print(claude_api.format_summary(claude_api.summary(label)))
    return out, failures


def params(prompt, system, schema, effort, max_tokens, model=MODEL):
    p = claude_api.build_params(prompt, system=system, model=model, effort=effort, max_tokens=max_tokens,
                                schema=schema, ttl='5m')
    if effort == 'low':
        p['thinking'] = {'type': 'disabled'}
    elif model != MODEL:
        p['thinking'] = {'type': 'adaptive'}  # Sonnet does not think unless asked (runs n and p: 0 thinking tokens)
    return p


# ------------------------------------------------------------------------------------------------ pick

def cmd_pick(a):
    verses = [v for v in load(a.work) if v.get('gold') is not None and v['id'] not in EXAMPLES]
    taken = set()
    for f in a.work.glob('pilot*.json'):
        taken |= set(json.loads(f.read_text(encoding='utf-8')))
    verses = [v for v in verses if v['id'] not in taken]
    step = len(verses) / a.n
    pick = [verses[int((i + a.offset) * step)]['id'] for i in range(a.n)]
    jdump(a.work / f'{a.pilot}.json', pick)
    print(f'{len(pick)} pilot verses of {len(verses)} gold verses')


def with_lamed(v):
    """The owner's ruling of 2026-11-26 (GDE-0034): a word on a lamed infinitive also takes the bare לְ before it."""
    heb = {h['p']: h for h in v['heb']}
    gold = {tuple(x) for x in v['gold']}
    held = {h for _, h in gold}
    for u, h in list(gold):
        before = heb.get(h - 1)
        if ('infinitive construct' in heb[h]['morph'] and before and before['strong'] == 'H9005'
                and before['p'] not in held):
            gold.add((u, h - 1))
    v['gold'] = sorted([u, h] for u, h in gold)
    return v


def pilot(a):
    """The verses of a pilot (<pilot>.json, a list of ids) and the examples; --pilot all: every verse."""
    ids = None if a.pilot == 'all' else set(json.loads((a.work / f'{a.pilot}.json').read_text(encoding='utf-8'))) | set(EXAMPLES)
    out = [with_lamed(v) if v.get('gold') is not None else v for v in load(a.work) if ids is None or v['id'] in ids]
    if LANG == 'grc':
        g = a.work / 'gold' / 'swete.gold'     # the blind hand gold ({id: {"pairs": [[u, h]], "unsure": [u]}})
        hand = json.loads(g.read_text(encoding='utf-8')) if g.exists() else {}
        for v in out:
            if v['id'] in EXAMPLE_GOLD_GRC:
                v['gold'] = [list(x) for x in EXAMPLE_GOLD_GRC[v['id']]]
            elif v['id'] in hand:
                v['gold'], v['unsure'] = hand[v['id']]['pairs'], hand[v['id']].get('unsure', [])
        return out
    if LANG == 'ru' or PROFILE:
        return ru_verses(out, PROFILE.get('nt' if NT else 'ot'))
    if LANG == 'la':
        return la_verses(out)
    if LANG == 'en':
        gold = EXAMPLE_GOLD_EN_NT if NT else EXAMPLE_GOLD_EN
        for v in out:
            if v['id'] in gold:
                v['gold'] = [list(x) for x in gold[v['id']]]
        return out
    if NT:
        for v in out:
            if v['id'] in EXAMPLE_GOLD_NT:
                v['gold'] = sorted({tuple(x) for x in v['gold']} | {tuple(x) for x in EXAMPLE_GOLD_NT[v['id']]})
                v['gold'] = [list(x) for x in v['gold']]
    return out


# --------------------------------------------------------------------------------------------- lexicon

LEXICON_SYSTEM = """<task>
You write a Ukrainian lexicon of Biblical Hebrew word forms. It will be used to match each Hebrew word of a verse with the words of a Ukrainian Bible translation (Ivan Ohienko's), so every entry must say, in Ukrainian words, everything that this one written Hebrew word carries.
</task>

<input>
Numbered lines: number. Hebrew form | grammar | English gloss | Strong number.
In this corpus prefixes are separate words: the conjunction וְ, the prepositions בְּ לְ כְּ מִן, and the article הַ each come as a form of their own. A pronoun suffix stays on its word and the grammar shows it as "+ suffix 3msg "his"".
</input>

<rules>
- Verb: the meaning in the person, number, gender and tense its form has. Put the subject pronoun that the verb's ending carries in parentheses: בָּרָא (qatal 3msg) "(він) створив"; wayyiqtol tells a past event: "(вона) сказала"; yiqtol 2msg "(ти) будеш їсти / їстимеш"; imperative "візьми"; infinitive "забальзамувати"; a participle "той, хто лікує / лікар".
- Pronoun suffix: write the pronoun after "+": אִשְׁתּוֹ "жінка + його / свій"; on a verb it is the object: הוֹצֵאתִיךָ "(я) вивів + тебе"; on a preposition: לוֹ "йому / до нього", אֵלֶיךָ "до тебе / тобі".
- A prefix or particle: וְ "і / та / й / а"; בְּ "в / у / на / при"; לְ "до / для / на"; כְּ "як"; מִן "з / від / ніж"; עַל "на / над / про". לְ before an infinitive: "щоб / (інфінітив)".
- "—" only for the article הַ and the object marker אֵת (H853), which have no Ukrainian word. Never for a noun or verb, even when its English gloss starts with "the" or "of": עֵץ "the.tree" is "дерево".
- Nouns and adjectives: the Ukrainian noun or adjective; plural for a plural.
- Names: the traditional Ukrainian form Ohienko uses: יִצְחָק "Ісак", יוֹסֵף "Йосип", מִצְרַיִם "Єгипет / єгипетський", יְהוָה "Господь", אֱלֹהִים "Бог".
- Up to three renderings separated by " / ", the commonest first. At most eight words in all; no explanations.
</rules>

<examples>
<example>
1. וַ | conjunction | and | H9000
2. יֹּאמֶר | verb wayyiqtol qal 3msg | he.said | H559
3. הַ | particle definite article | the | H9009
4. עֲבָדָיו | noun mpl construct + suffix 3msg "his" | servants his | H5650
5. אֵת | particle direct object marker | (et) | H853
6. תֹּאכַל | verb yiqtol qal 2msg | you.will.eat | H398
7. כָּמוֹךָ | preposition + suffix 2msg "yourself" | like yourself | H3644
8. רֹפְאִים | verb participle active qal mpl | physicians | H7495
→ {"items": [{"i": 1, "uk": "і / та / а"}, {"i": 2, "uk": "(він) сказав / промовив"}, {"i": 3, "uk": "—"}, {"i": 4, "uk": "раби + його / свої"}, {"i": 5, "uk": "—"}, {"i": 6, "uk": "(ти) будеш їсти / їстимеш"}, {"i": 7, "uk": "як ти сам / як самого себе"}, {"i": 8, "uk": "лікарі / ті, хто лікує"}]}
</example>
</examples>

Answer with the JSON only: one item per numbered line, in order."""

LEXICON_SCHEMA = {'type': 'object', 'additionalProperties': False, 'required': ['items'],
                  'properties': {'items': {'type': 'array', 'items': {
                      'type': 'object', 'additionalProperties': False, 'required': ['i', 'uk'],
                      'properties': {'i': {'type': 'integer'}, 'uk': {'type': 'string'}}}}}}


def cmd_lexicon(a):
    forms = json.loads((a.work / 'forms.json').read_text(encoding='utf-8'))
    lex_path = a.work / 'lexicon.json'
    lexicon = json.loads(lex_path.read_text(encoding='utf-8')) if lex_path.exists() else {}
    for k in [k for k, uk in lexicon.items() if uk.strip() == NO_WORD and forms[k]['strong'] not in ('H9009', 'H853')]:
        del lexicon[k]   # v1 wrote "—" for words whose English gloss began with "the"
    keys = sorted({h['key'] for v in pilot(a) for h in v['heb']} - set(lexicon))
    keys = [k for k in keys if not forms[k]['elided']]
    chunks = [keys[i:i + 40] for i in range(0, len(keys), 40)]
    requests = []
    for n, chunk in enumerate(chunks):
        lines = [f'{i + 1}. {forms[k]["form"]} | {forms[k]["morph"] or "?"} | {forms[k]["gloss"]} | {forms[k]["strong"]}'
                 for i, k in enumerate(chunk)]
        requests.append((f'lex-{n:04d}', params('\n'.join(lines), LEXICON_SYSTEM, LEXICON_SCHEMA, 'low', 4000)))
    print(f'{len(keys)} forms in {len(requests)} requests')
    out, failures = run(requests, 'haiku-map-lexicon')
    for n, chunk in enumerate(chunks):
        items = {it['i']: it['uk'] for it in out.get(f'lex-{n:04d}', {}).get('items', [])}
        for i, k in enumerate(chunk):
            if i + 1 in items:
                lexicon[k] = items[i + 1]
    jdump(lex_path, lexicon)
    print(f'lexicon {len(lexicon)} entries; failures {failures}')


# ------------------------------------------------------------------------------------------------- map

RULES = """<rules>
A link says which Hebrew word(s) a Ukrainian word renders, in this verse, at this occurrence.

1. Every Ukrainian word gets the Hebrew word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Hebrew.
2. Prefixes are words of their own. A Ukrainian preposition or conjunction goes on the prefix of its own kind, the noun on the noun: «на початку» → «на» = בְּ, «початку» = רֵאשִׁית. «і», «та», «й», «а» = וְ; «до», «для» = לְ; «в», «у», «на» = בְּ; «як» = כְּ; «з», «від», «ніж» = מִן.
3. The article הַ, an elided article [артикль] and the object marker אֵת are never the target of any Ukrainian word.
4. A possessive or object pronoun goes on the word that carries the suffix: «жінку свою» → both = אִשְׁתּוֹ; «батька його» → both = אָבִיו; «вивів тебе» → both = הוֹצֵאתִיךָ. «свій» agrees with any person.
5. Words Ukrainian needs for what one Hebrew form carries go on that form: a subject pronoun of the verb ending («вона завагітніла» → both = תַּהַר), an auxiliary («будеш любити» → both = אָהַבְתָּ; «Хай станеться» → both = יְהִי). When the Hebrew writes the pronoun as a word (אֲנִי, אַתָּה, הוּא), the Ukrainian pronoun goes on that word.
6. A Ukrainian case ending may render a prefix: «Богові» for לַ + יְהוָה → «Богові» = both.
7. Each noun of a construct chain renders its own noun; an adjective made from a noun goes on that noun («єгипетського краю» for אֶרֶץ מִצְרַיִם: «єгипетського» = מִצְרַיִם).
8. Repeated words (וְ, a preposition, a name): take the occurrence in the same clause and order, never a neighbour.
9. «Господь» renders יְהוָה and «Бог» אֱלֹהִים; Ohienko sometimes writes «Бог» for יְהוָה, which is then right. A name renders the same name.
10. Infinitive absolute with its verb: «напевно помреш» → «напевно» = מוֹת, «помреш» = תָּמוּת.
11. A number word goes on the number; a compound number whole to whole: «одинадцятеро», «одинадцять» for אַחַד עָשָׂר = both words; «дванадцять» for שְׁנֵים עָשָׂר = both. Age: «віку тридцяти літ» for בֶּן שְׁלֹשִׁים שָׁנָה → «віку» = בֶּן (the idiom "son of N years"), «тридцяти» = שְׁלֹשִׁים, «літ» = שָׁנָה.
12. Map by intent: when Ukrainian says in several words what one Hebrew word carries, every one of those words goes on it: «по тому як» = אַחֲרֵי; «потім» = אַחֲרֵי + כֵן; «де» = אֲשֶׁר + שָׁם; an idiom whole to whole («не до вподоби» for וַיֵּרַע בְּעֵינָיו: «не», «до», «вподоби» = יֵּרַע). A relative «що», «який», «хто» for a participle goes on the participle («що ходить» = הֹלֵךְ). A copula «є», «був» supplied where the Hebrew has no verb goes on the predicate («хто був із ним» → «був» = עִמּוֹ).
13. An infinitive with לְ: the Ukrainian verb goes on both («кажучи», «говорячи» for לֵאמֹר = לֵ + אמֹר; «забальзамувати» = לַ + חֲנֹט). A separate «щоб» goes on the לְ.
14. Two forms of one verb side by side (an infinitive absolute and its finite verb, מוֹת תָּמוּת, מָהֹר יִמְהָרֶנָּה): the Ukrainian verb and its helpers («нехай», «будеш») go on the finite form; only an emphasis word («напевно», «конче») goes on the infinitive.
15. A noun or verb never goes on a bare prefix alone. A prefix with no Ukrainian preposition of its own goes with its noun, the case doing its work («дня» for בַּ + יּוֹם = both).
16. Words with nothing in the Hebrew stay unlinked: a subject noun the translator names where the Hebrew has only the verb's person («священик приведе» for יָבִיא: «священик» = []); a demonstrative «той», «ця» standing for the Hebrew article before a noun («того дня» for הַיּוֹם: «того» = []). But a pronoun that stands for the verb's person is the verb's own subject and goes on the verb: «А той відказав» for וַיֹּאמֶר → «той» = יֹּאמֶר; «він» for a 3ms verb, «вона» for a 3fs or passive verb («вона буде з'їдена» for יֵאָכֵל → «вона», «буде», «з'їдена» = יֵאָכֵל); «цей», «той» for a written זֶה, הוּא go on those words.
17. «та й», «і ще», «а також» for one וְ: both words go on the וְ.
18. A Ukrainian preposition the translator supplies for a Hebrew noun of place, time or manner that stands without a prefix (the noun alone means to/in/at) goes on that noun: «пішов до пустині» for הַמִּדְבָּרָה → «до» and «пустині» = מִּדְבָּרָה; «в той день» for הַיּוֹם → «в», «день» = יּוֹם; «на жертівнику» for הַמִּזְבֵּחַ with no בְּ → both = מִּזְבֵּחַ.
19. A phrase that renders one Hebrew verb goes whole on that verb: «спочинеш від праці» for תִּשְׁבֹּת → all three = תִּשְׁבֹּת; «втратять свій плід» for שִׁכֵּלוּ → all = שִׁכֵּלוּ. Only a word with its own Hebrew word goes elsewhere.
20. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Hebrew word is right, give "h": [] rather than a guess.
</rules>"""

# English: the King James Version against BHSA (guide linking-conventions, L3, L17, L23 and the owner's rulings).
LANG = 'uk'
RULES_EN = """<rules>
A link says which Hebrew word(s) an English word renders, in this verse, at this occurrence.

1. Every English word gets the Hebrew word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Hebrew.
2. A word marked "(italic)" is printed in italics in the King James Version: the translators supplied it, and it stays unlinked ("h": []). "I am the LORD" with "am" in italics: "am" = [].
3. Prefixes are words of their own. An English preposition or conjunction goes on the prefix or preposition of its own kind, the noun on the noun: "In the beginning" → "In" = בְּ, "beginning" = רֵאשִׁית. "and", "but", "then" = וְ; "to", "unto", "for" = לְ; "in", "with", "by" = בְּ; "as", "like" = כְּ; "from", "out of", "than" = מִן.
4. "the" goes on the article הַ (or the hidden article [article] inside בַּ, לַ) where the Hebrew writes it. "the" and "of" of a construct noun go on that noun: "the land of Egypt" for אֶרֶץ מִצְרַיִם → "the", "land", "of" = אֶרֶץ; each "of" of a longer chain on the noun before it. "the LORD" → both = יְהוָה. "a", "an" go with their noun.
5. The object marker אֵת (H853) is never the target of any word. A suffixed אֹתוֹ, אֹתָם carries a pronoun: "him", "them" go on it.
6. A possessive or object pronoun goes on the word that carries the suffix: "his wife" → both = אִשְׁתּוֹ; "thy God" → both = אֱלֹהֶיךָ; "brought thee out" → all three = הוֹצֵאתִיךָ.
7. Words English needs for what one Hebrew form carries go on that form: a subject pronoun of the verb ending ("she conceived" → both = תַּהַר), an auxiliary ("I have gotten" → all three = קָנִיתִי; "thou shalt love" → all three = אָהַבְתָּ; "Let there be" → all three = יְהִי). When the Hebrew writes the pronoun as a word (אָנֹכִי, אֲנִי, הוּא), the English pronoun goes on that word.
8. "it came to pass" for וַיְהִי: "And" = וַ, "it came to pass" = יְהִי. "was", "were", "be" that render a written היה go on it; "was" over a Hebrew verb that says the predicate goes on that verb.
9. An infinitive with לְ: "to embalm" for לַחֲנֹט → "to" = לַ, "embalm" = לַ + חֲנֹט; "saying" for לֵאמֹר = לֵ + אמֹר.
10. Two forms of one verb side by side (an infinitive absolute and its finite verb): "thou shalt surely die" for מוֹת תָּמוּת → "surely" = מוֹת, "thou shalt die" = תָּמוּת.
11. Repeated words (וְ, a preposition, a name): take the occurrence in the same clause and order, never a neighbour.
12. "LORD" renders יְהוָה, "God" אֱלֹהִים; "Lord GOD" for אֲדֹנָי יְהוִה: "Lord" = אֲדֹנָי, "GOD" = יְהוִה. A name renders the same name.
13. A number goes on the number; a compound number whole to whole ("four hundred and three years" → the numbers and "years" with the number words and both שָׁנָה/שָׁנִים).
14. Map by intent: when English says in several words what one Hebrew word carries, every one of those words goes on it ("bear any grudge" for תִטֹּר → all three); an idiom whole to whole. A preposition the translators supply, not in italics, for a Hebrew noun of place, time or manner without a prefix goes on that noun ("in the day" for הַיּוֹם with no בְּ → "in" = יּוֹם).
15. A noun or verb never goes on a bare prefix alone.
16. A subject noun the translators name where the Hebrew has only the verb's person stays unlinked; a pronoun for the verb's person goes on the verb.
17. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Hebrew word is right, give "h": [] rather than a guess.
</rules>"""
# The examples' gold for the King James Version, made by hand (the stored KJV links tie whole phrases together).
EXAMPLE_GOLD_EN = {
    'Gen.4.1': [[1, 1], [2, 3], [3, 4], [4, 6], [5, 7], [6, 7], [7, 8], [8, 9], [9, 9], [10, 10], [11, 11], [12, 13],
                [13, 14], [14, 15], [15, 16], [16, 16], [17, 16], [18, 17], [19, 17], [20, 18], [21, 19], [22, 19]],
    'Gen.50.2': [[1, 1], [2, 3], [3, 2], [4, 5], [5, 5], [6, 7], [7, 8], [8, 9], [9, 9], [9, 10], [10, 12], [11, 12],
                 [12, 13], [13, 15], [14, 16], [15, 14], [16, 18]],
    'Exod.20.2': [[1, 1], [3, 2], [4, 2], [5, 3], [6, 3], [7, 4], [8, 5], [9, 5], [10, 5], [11, 5], [12, 6], [13, 7],
                  [14, 7], [15, 7], [16, 8], [17, 9], [18, 9], [19, 10], [20, 10], [21, 10], [22, 11]],
    'Lev.19.18': [[1, 2], [2, 2], [3, 1], [4, 2], [5, 3], [5, 4], [6, 5], [7, 5], [8, 5], [9, 7], [10, 7], [11, 7],
                  [12, 7], [13, 8], [14, 8], [15, 9], [16, 10], [17, 10], [18, 10], [19, 12], [20, 12], [21, 13],
                  [22, 13], [23, 14], [25, 15], [26, 15]],
    'Gen.11.13': [[1, 1], [2, 3], [3, 2], [4, 4], [5, 5], [6, 5], [7, 7], [8, 11], [9, 12], [10, 10], [11, 8],
                  [12, 9], [12, 13], [13, 14], [14, 15], [15, 16], [16, 17], [17, 18]],
    'Exod.14.1': [[1, 1], [2, 3], [3, 3], [4, 2], [5, 4], [6, 5], [7, 6], [7, 7]],
}

# The New Testament: Ohienko against Nestle 1904 (prepare.py --testament nt), the Greek rules of the hand-review prompt.
NT = False
EXAMPLES_NT = ['Matt.1.2', 'Matt.4.4', 'John.11.35', 'John.3.16', 'Mark.1.4', 'Luke.1.13']
# Codex left a few right links out of these verses; an example must be exact, so its gold is completed by hand.
EXAMPLE_GOLD_NT = {'Matt.4.4': [[16, 17]], 'John.3.16': [[13, 16]], 'Mark.1.4': [[5, 3], [12, 10]],
                   'Luke.1.13': [[21, 23]]}
RULES_NT = """<rules>
A link says which Greek word(s) a Ukrainian word renders, in this verse, at this occurrence.

1. Every Ukrainian word gets the Greek word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Greek.
2. The article ὁ ἡ τό only marking a noun is never a target. Where it stands as a pronoun (ὁ δέ, οἱ δέ, ἡ δέ at the head of a clause, or before a participle), the pronoun goes on it, not on the verb or on καί: «А Він відповів» for ὁ δὲ ἀποκριθείς → «Він» = ὁ, «А» = δέ; «кожен, хто вірує» for πᾶς ὁ πιστεύων → «хто» = ὁ; «що христив» for ὁ βαπτίζων → «що» = ὁ.
3. A participle: the Ukrainian verb or noun goes on it, and a relative «що», «який», «хто» or a «коли», «як» that renders it goes on it too when no article carries it («словом, що походить» for ῥήματι ἐκπορευομένῳ → «що», «походить» = ἐκπορευομένῳ).
4. Words Ukrainian needs for what one Greek form carries go on that form: a subject pronoun of the verb ending («ти даси» for καλέσεις → both), an auxiliary («буде жити» for ζήσεται → both). When the Greek writes the pronoun (ἐγώ, σύ, αὐτός), the Ukrainian pronoun goes on that word.
5. A case may render a preposition: a Ukrainian preposition the translator supplies for a Greek case goes, with its noun, on the Greek noun («хрищення на покаяння» for βάπτισμα μετανοίας → «на», «покаяння» = μετανοίας; «духом» for τῷ πνεύματι = πνεύματι). A Greek preposition goes on the Ukrainian preposition that renders it.
6. A genitive pronoun μου, σου, αὐτοῦ, αὐτῶν renders the possessive («молитва твоя» → «твоя» = σου); take its own occurrence. «Свій» for a Greek αὐτοῦ goes on it; «свій» added with no Greek word stays unlinked.
7. καί and δέ go on «і», «та», «а», «ж», «же», «й» that render them; an emphatic particle the translation does not render stays unlinked. «ти ж» for καί before the verb: «ж» = καί.
8. One negation for οὐ μή goes on both. «Не» goes on οὐ, μή. οὐδέ, μηδέ («і не», «й не», «ані», «також не») take all the Ukrainian words that render them; a «то» opening the main clause after «коли», «якщо» stays unlinked.
9. Repeated words (καί, the article, αὐτοῦ, a name): take the occurrence in the same clause and order, never a neighbour.
10. Names render the same person. A name the translator supplies where the Greek has only the verb's person («сказав Ісус» for εἶπεν) stays unlinked; a pronoun for the verb's person («сказав він» for εἶπεν) goes on the verb. «Господь» renders κύριος, «Бог» θεός.
11. «Бути» rendering a written εἰμί, γίνομαι goes on it. A copula «є» the translator supplies goes on the predicate.
12. Map by intent: when Ukrainian says in several words what one Greek word carries, every one of those words goes on it («закапали сльози» for ἐδάκρυσεν → both; «виступив був» for ἐγένετο → both). An idiom whole to whole.
13. A number word goes on the number; a compound number whole to whole.
14. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Greek word is right, give "h": [] rather than a guess.
</rules>"""

# The King James Version's New Testament against Nestle 1904 (guide linking-conventions L3, L13, L16, L17, L20, L23).
RULES_EN_NT = """<rules>
A link says which Greek word(s) an English word renders, in this verse, at this occurrence.

1. Every English word gets the Greek word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Greek.
2. A word marked "(italic)" is printed in italics in the King James Version: the translators supplied it, and it stays unlinked ("h": []).
3. The King James Version follows the Received Text, the Greek shown is Nestle 1904. A word the English has from a Greek word Nestle does not print stays unlinked: "his" in "his only begotten Son" for τὸν Υἱὸν τὸν μονογενῆ = []; "and" in "and preach" where Nestle has no καί = [].
4. "the" goes on the Greek article ὁ ἡ τό where the Greek writes it ("the world" for τὸν κόσμον → "the" = τόν). A "the" the English adds before a noun with no article stays unlinked ("the baptism of repentance" for βάπτισμα μετανοίας → "the" = []). "a", "an" go with their noun. A Greek article the English does not render is never a target.
5. Where the Greek article stands as a pronoun, the English pronoun goes on it: "But he answered" for ὁ δὲ ἀποκριθείς → "he" = ὁ; "he that", "they that" for ὁ, οἱ before a participle → "he" = ὁ, "that" with the participle; "whosoever believeth" for πᾶς ὁ πιστεύων → "whosoever" = πᾶς + ὁ.
6. A case renders a preposition: "of" on a genitive noun or pronoun ("the remission of sins" → "of", "sins" = ἁμαρτιῶν; "the mouth of God" → "of", "God" = Θεοῦ); "to", "unto", "for" on a dative with no Greek preposition. A Greek preposition goes on the English preposition that renders it ("in the wilderness" → "in" = ἐν; "out of" for ἐκ, διά → both words).
7. A genitive pronoun μου, σου, αὐτοῦ, ἡμῶν, ὑμῶν, αὐτῶν is the possessive's own word: "thy prayer" for ἡ δέησίς σου → "thy" = σου, "prayer" = δέησις; take its own occurrence.
8. Words English needs for what one Greek form carries go on that form: a subject pronoun of the verb ending ("thou shalt call" for καλέσεις → all three), an auxiliary ("is heard" for εἰσηκούσθη → both; "shall live" for ζήσεται → both; "It is written" for Γέγραπται → all three). When the Greek writes the pronoun (ἐγώ, σύ, αὐτός, αὐτόν), the English pronoun goes on that word.
9. A participle: the English verb goes on it, and a relative "that", "which", "who" rendering it goes on it too when no article carries it ("every word that proceedeth" for ῥήματι ἐκπορευομένῳ → "that", "proceedeth" = ἐκπορευομένῳ). "answered and said" for ἀποκριθεὶς εἶπεν: "answered" = ἀποκριθείς, "and" = [], "said" = εἶπεν.
10. καί, δέ, γάρ, οὖν, ἀλλά: "and", "but", "now", "then", "for", "therefore" that render them go on them. An emphatic particle the English does not render stays unlinked.
11. "not" goes on οὐ, μή; one "not" for οὐ μή goes on both; "neither", "nor" on οὐδέ, μηδέ, οὔτε.
12. Repeated words (καί, the article, αὐτοῦ, a name): take the occurrence in the same clause and order, never a neighbour.
13. Names render the same person ("Judas" for Ἰούδαν, "Elias" for Ἠλίας). A name the translators supply where the Greek has only the verb's person stays unlinked; a pronoun for the verb's person goes on the verb ("he gave" for ἔδωκεν → both). "Lord" renders κύριος, "God" θεός.
14. "was", "were", "be", "is" that render a written εἰμί, γίνομαι go on it ("it came to pass" for ἐγένετο → all three). A copula the translators supply, not in italics, goes on the predicate.
15. Map by intent: when English says in several words what one Greek word carries, every one of those words goes on it ("only begotten" for μονογενῆ → both; "did baptize" for ἐγένετο … βαπτίζων: "did" = ἐγένετο, "baptize" = βαπτίζων); an idiom whole to whole.
16. A number goes on the number; a compound number whole to whole.
17. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Greek word is right, give "h": [] rather than a guess.
</rules>"""
# The examples' gold for the King James Version's New Testament, made by hand.
EXAMPLE_GOLD_EN_NT = {
    'Matt.1.2': [[1, 1], [2, 2], [3, 4], [4, 6], [5, 5], [6, 7], [7, 9], [8, 11], [9, 10], [10, 12], [11, 14],
                 [12, 15], [13, 18], [14, 17]],
    'Matt.4.4': [[1, 2], [2, 1], [3, 3], [5, 4], [6, 5], [7, 5], [8, 5], [9, 12], [10, 10], [11, 6], [12, 10],
                 [13, 7], [14, 8], [15, 9], [16, 13], [17, 14], [18, 15], [19, 16], [20, 17], [21, 17], [22, 18],
                 [23, 18], [25, 19], [26, 20], [27, 20]],
    'John.11.35': [[1, 3], [2, 1]],
    'John.3.16': [[1, 2], [2, 5], [3, 1], [4, 3], [5, 6], [6, 7], [7, 8], [8, 13], [9, 13], [11, 12], [12, 12],
                  [13, 10], [14, 14], [15, 15], [15, 16], [16, 17], [17, 18], [18, 19], [19, 21], [20, 20], [21, 21],
                  [22, 22], [23, 23], [24, 25], [25, 24]],
    'Mark.1.4': [[1, 2], [2, 1], [3, 4], [4, 5], [5, 6], [6, 7], [8, 8], [10, 9], [11, 10], [12, 10], [13, 11],
                 [15, 12], [16, 13], [17, 13]],
    'Luke.1.13': [[1, 2], [2, 5], [3, 6], [4, 1], [5, 3], [6, 4], [7, 8], [8, 7], [9, 9], [10, 10], [11, 14],
                  [12, 13], [13, 11], [14, 11], [15, 15], [16, 18], [17, 17], [18, 19], [19, 20], [20, 20], [21, 22],
                  [22, 21], [23, 21], [24, 23], [25, 24], [26, 24], [27, 24], [28, 27], [29, 26], [30, 28]],
}

# Russian: the Synodal against BHSA and Nestle 1904 (--lang ru; guide linking-conventions, hand-review/RUSV/text.json).
# The edition prints words of its own or from the Septuagint in square brackets; prepare.py --supplied marks them.
GOLD = None
RULES_RU = """<rules>
A link says which Hebrew word(s) a Russian word renders, in this verse, at this occurrence.

1. Every Russian word gets the Hebrew word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Hebrew.
2. A word marked "(bracketed)" is printed in square brackets in the Synodal: the translators added it or took it from the Greek Septuagint, and it stays unlinked ("h": []). So do words and clauses the Synodal has from the Septuagint where the Hebrew has nothing, and words of a neighbouring verse where the Synodal divides verses its own way.
3. Prefixes are words of their own. A Russian preposition or conjunction goes on the prefix of its own kind, the noun on the noun: «В начале» → «В» = בְּ, «начале» = רֵאשִׁית. «и», «а», «но» = וְ; «к», «для» = לְ; «в», «во», «на» = בְּ; «как» = כְּ; «из», «от», «нежели», «чем» = מִן.
4. The article הַ, an elided article [артикль] and the object marker אֵת (H853) are never the target of any Russian word. A suffixed אֹתוֹ, אֹתָם carries a pronoun: «его», «их» go on it. אֵת meaning "with" is a preposition: «от Господа» for אֶת יְהוָה → «от» = אֶת.
5. A possessive or object pronoun goes on the word that carries the suffix: «жену свою» → both = אִשְׁתּוֹ; «отца его» → both = אָבִיו; «вывел тебя» → both = הוֹצֵאתִיךָ. «свой» agrees with any person.
6. Words Russian needs for what one Hebrew form carries go on that form: a subject pronoun of the verb ending («она зачала» → both = תַּהַר), an auxiliary or a particle of wish or command («будешь любить» → both = אָהַבְתָּ; «да будет» → both = יְהִי; «пусть придет» → both on the verb). When the Hebrew writes the pronoun as a word (אֲנִי, אָנֹכִי, אַתָּה, הוּא), the Russian pronoun goes on that word.
7. A Russian case ending may render a prefix or a preposition: «Господу» for לַ + יְהוָה → «Господу» = both; «Моисею» for אֶל מֹשֶׁה → «Моисею» = both.
8. Each noun of a construct chain renders its own noun («сыны Израилевы» for בְּנֵי יִשְׂרָאֵל: «сыны» = בְּנֵי, «Израилевы» = יִשְׂרָאֵל); an adjective made from a noun goes on that noun («земли Египетской» for אֶרֶץ מִצְרַיִם: «Египетской» = מִצְרַיִם; «горою святою Моею» for הַר קָדְשִׁי: «святою», «Моею» = קָדְשִׁי).
9. Repeated words (וְ, a preposition, a name): take the occurrence in the same clause and order, never a neighbour.
10. «Господь» renders יְהוָה and «Бог» אֱלֹהִים; «Господь Бог» for יְהוָה אֱלֹהִים word for word; «Иегова» renders יְהוָה. In אֲדֹנָי יְהוִה («Владыка Господь», «Господь Бог») the first word renders אֲדֹנָי and the second יְהוִה. A name renders the same name.
11. Two forms of one verb side by side (an infinitive absolute and its finite verb, מוֹת תָּמוּת): «смертью умрешь» → «смертью» = מוֹת, «умрешь» = תָּמוּת. The Russian verb and its helpers («будешь», «да») go on the finite form; only a word of its own for the emphasis («непременно», «смертью») goes on the infinitive.
12. A number word goes on the number; a compound number whole to whole: «одиннадцать» for אַחַד עָשָׂר = both words; «двенадцать» for שְׁנֵים עָשָׂר = both. Age: «тридцати лет» for בֶּן שְׁלֹשִׁים שָׁנָה → «тридцати» = שְׁלֹשִׁים, «лет» = שָׁנָה; a word of its own for בֶּן goes on בֶּן.
13. Map by intent: when Russian says in several words what one Hebrew word carries, every one of those words goes on it: «после того как» = אַחֲרֵי; «потом» = אַחֲרֵי + כֵן; «где» = אֲשֶׁר + שָׁם; an idiom whole to whole. A relative «который», «что», «кто» for a participle goes on the participle («который ходит» = הֹלֵךְ). A copula «есть», «был», «будет» supplied where the Hebrew has no verb goes on the predicate («кто был с ним» → «был» = עִמּוֹ).
14. An infinitive with לְ: the Russian verb goes on both («говоря» for לֵאמֹר = לֵ + אמֹר; «бальзамировать» = לַ + חֲנֹט). A separate «чтобы» goes on the לְ.
15. A noun or verb never goes on a bare prefix alone. A prefix with no Russian preposition of its own goes with its noun, the case doing its work («дня» for בַּ + יּוֹם = both).
16. Words with nothing in the Hebrew stay unlinked: a subject noun the translator names where the Hebrew has only the verb's person («священник принесет» for יָבִיא: «священник» = []); a demonstrative «тот», «сей», «этот» standing for the Hebrew article before a noun («того дня» for הַיּוֹם: «того» = []); an «и» the translator adds. But a pronoun that stands for the verb's person is the verb's own subject and goes on the verb: «И он сказал» for וַיֹּאמֶר → «он» = יֹּאמֶר; «тот», «сей», «этот» for a written זֶה, הוּא go on those words.
17. «и», «а», «но», «да» go on the וְ they render; «и ... также», «а также» for one וְ: both words go on the וְ.
18. A Russian preposition the translator supplies for a Hebrew noun of place, time or manner that stands without a prefix (the noun alone means to/in/at) goes on that noun: «пошел в пустыню» for הַמִּדְבָּרָה → «в» and «пустыню» = מִּדְבָּרָה; «в тот день» for הַיּוֹם → «в», «день» = יּוֹם.
19. A phrase that renders one Hebrew verb goes whole on that verb: «не имей злобы на» for לֹא תִטֹּר → «не» = לֹא, «имей», «злобы», «на» = תִטֹּר. Only a word with its own Hebrew word goes elsewhere.
20. Where the Synodal renders a Hebrew word after the Septuagint's reading, that word is still its counterpart when the meaning corresponds.
21. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Hebrew word is right, give "h": [] rather than a guess.
</rules>"""
# The examples' gold for the Synodal, made by hand from the verses (2026-11-27).
EXAMPLE_GOLD_RU = {
    'Gen.4.1': [[1, 3], [2, 4], [3, 6], [4, 7], [5, 7], [6, 8], [7, 9], [8, 9], [9, 10], [10, 11], [11, 13], [12, 14],
                [13, 15], [14, 16], [15, 16], [16, 17], [17, 18], [18, 19]],
    'Gen.50.2': [[1, 1], [2, 2], [3, 3], [4, 5], [5, 5], [6, 8], [7, 9], [7, 10], [8, 12], [9, 12], [10, 13], [11, 16],
                 [12, 14], [13, 18]],
    'Exod.20.2': [[1, 1], [2, 2], [3, 3], [4, 3], [5, 4], [6, 5], [7, 5], [8, 6], [9, 7], [10, 8], [11, 9], [12, 10],
                  [13, 11]],
    'Lev.19.18': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 5], [6, 5], [7, 5], [8, 7], [9, 8], [10, 8], [11, 9], [12, 10],
                  [13, 11], [13, 12], [14, 12], [15, 13], [16, 13], [17, 13], [18, 14],
                  [19, 15]],
    'Gen.11.13': [[1, 4], [2, 5], [3, 7], [4, 3], [5, 2], [6, 11], [6, 12], [7, 8], [8, 9], [8, 13], [9, 14], [10, 15],
                  [11, 16], [12, 17], [13, 18]],
    'Exod.14.1': [[1, 1], [2, 2], [3, 3], [4, 4], [4, 5], [5, 6], [5, 7]],
}
RULES_RU_NT = """<rules>
A link says which Greek word(s) a Russian word renders, in this verse, at this occurrence.

1. Every Russian word gets the Greek word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Greek.
2. A word marked "(bracketed)" is printed in square brackets in the Synodal: the translators added it, and it stays unlinked ("h": []).
3. The Synodal follows the Received Text; the Greek shown is Nestle 1904. A Russian word rendering a Greek word Nestle does not print stays unlinked and never goes on another Nestle word: «Своего» in «Сына Своего Единородного» for τὸν Υἱὸν τὸν μονογενῆ = []; «и» before a verb where Nestle has no καί = [].
4. The article ὁ ἡ τό only marking a noun is never a target. Where it stands as a pronoun (ὁ δέ, οἱ δέ, ἡ δέ at the head of a clause, or before a participle), the pronoun goes on it, not on the verb or on καί: «Он же сказал» for ὁ δὲ … εἶπεν → «Он» = ὁ, «же» = δέ; «всякий, кто верует» for πᾶς ὁ πιστεύων → «кто» = ὁ; «тех, которые» for τούς before a participle → «тех» = τούς.
5. A participle: the Russian verb, participle or gerund goes on it, and a relative «который», «что», «кто» or a «когда» that renders it goes on it too when no article carries it («словом, исходящим» for ῥήματι ἐκπορευομένῳ → «исходящим» = ἐκπορευομένῳ; «в ответ» for ἀποκριθείς → both words).
6. Words Russian needs for what one Greek form carries go on that form: a subject pronoun of the verb ending («ты наречешь» for καλέσεις → both), an auxiliary («будет жить» for ζήσεται → both). When the Greek writes the pronoun (ἐγώ, σύ, αὐτός), the Russian pronoun goes on that word.
7. A case may stand for a preposition. A Russian preposition the translator supplies for a Greek case goes, with its noun, on the Greek noun. A Greek preposition that the Russian renders only by the case of its noun or pronoun goes on that word with the noun or pronoun («сказал ему» for εἶπεν πρὸς αὐτόν → «ему» = πρός + αὐτόν; «хлебом» for ἐπ᾽ ἄρτῳ → both). A Greek preposition goes on the Russian preposition that renders it.
8. A genitive pronoun μου, σου, αὐτοῦ, αὐτῶν renders the possessive («молитва твоя» → «твоя» = σου); take its own occurrence. «Свой» for a Greek αὐτοῦ goes on it; «свой» added with no Greek word stays unlinked.
9. καί and δέ go on «и», «а», «но», «же», «да» that render them («Ангел же» for ὁ … ἄγγελος … δέ: «же» = δέ); an emphatic «же» the Greek does not have stays unlinked. γάρ = «ибо», «потому что», «ведь»; οὖν = «итак», «потому».
10. «не» goes on οὐ, μή; one «не» for οὐ μή goes on both. οὐδέ, μηδέ («и не», «ни», «также не») take all the Russian words that render them; a «то» opening the main clause after «если», «когда» stays unlinked.
11. Repeated words (καί, the article, αὐτοῦ, a name): take the occurrence in the same clause and order, never a neighbour.
12. Names render the same person. A name the translator supplies where the Greek has only the verb's person («сказал Иисус» for εἶπεν) stays unlinked; a pronoun for the verb's person («сказал он» for εἶπεν) goes on the verb. «Господь» renders κύριος, «Бог» θεός.
13. «быть» rendering a written εἰμί, γίνομαι goes on it. A copula «есть» the translator supplies goes on the predicate.
14. Map by intent: when Russian says in several words what one Greek word carries, every one of those words goes on it («в ответ» for ἀποκριθείς; «не имел детей» for ἄτεκνος → all); an idiom whole to whole.
15. A number word goes on the number; a compound number whole to whole.
16. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Greek word is right, give "h": [] rather than a guess.
</rules>"""
EXAMPLE_GOLD_RU_NT = {
    'Matt.1.2': [[1, 1], [2, 2], [3, 4], [4, 5], [5, 7], [6, 9], [7, 10], [8, 12], [9, 14], [10, 15], [11, 17], [12, 18]],
    'Matt.4.4': [[1, 1], [2, 2], [3, 4], [5, 3], [6, 3], [7, 5], [8, 6], [9, 7], [9, 8], [10, 9], [11, 10], [12, 10],
                 [13, 12], [14, 13], [15, 15], [16, 14], [16, 16], [17, 17], [18, 18], [19, 19], [20, 20]],
    'John.11.35': [[1, 3], [2, 1]],
    'John.3.16': [[1, 2], [2, 1], [3, 3], [4, 5], [5, 7], [6, 8], [7, 13], [8, 10], [10, 12], [11, 14], [12, 15],
                  [13, 17], [14, 18], [15, 19], [16, 20], [17, 21], [18, 22], [19, 23], [20, 24], [21, 25]],
    'Mark.1.4': [[1, 1], [2, 2], [3, 4], [4, 5], [5, 7], [7, 8], [8, 9], [9, 10], [10, 11], [11, 12], [12, 13]],
    'Luke.1.13': [[1, 6], [2, 2], [3, 1], [4, 3], [4, 4], [5, 7], [6, 8], [7, 9], [8, 10], [9, 11], [10, 13], [11, 14],
                  [12, 15], [13, 17], [14, 18], [15, 19], [16, 20], [17, 22], [18, 21], [19, 23], [20, 24], [21, 27],
                  [22, 26], [23, 28]],
}


def ru_verses(verses, examples=None):
    """The examples take their hand gold; with --gold the verses of a blind hand gold take its pairs and unsure words."""
    hand = json.loads(GOLD.read_text(encoding='utf-8')) if GOLD else {}
    examples = examples or (EXAMPLE_GOLD_RU_NT if NT else EXAMPLE_GOLD_RU)
    for v in verses:
        if v['id'] in examples:
            v['gold'] = [list(x) for x in examples[v['id']]]
        elif v['id'] in hand:
            v['gold'] = [list(x) for x in hand[v['id']]['pairs']]
            v['unsure'] = list(hand[v['id']].get('unsure', ()))
    return verses


def russian_block(v):
    return '<russian>\n' + '\n'.join(f'{u["p"]} {u["w"]}' + (' (bracketed)' if u.get('s') else '')
                                     for u in v['uk']) + '\n</russian>'


def russian_system(s):
    s = (s.replace(RULES, RULES_RU_NT if NT else RULES_RU)
          .replace("a verse of Ivan Ohienko's Ukrainian Bible", "a verse of the Russian Synodal Bible")
          .replace('Ukrainian', 'Russian'))
    if NT:
        s = (s.replace("the Hebrew original (BHSA)", "the Greek original (Nestle 1904)")
              .replace("its suffix pronouns and the verb's subject included", "its case and the verb's subject included")
              .replace('Hebrew', 'Greek'))
    return s


# Latin: the Clementine Vulgate against BHSA and Nestle 1904 (--lang la; guide linking-conventions,
# hand-review/VULGCLEM/text.json). Latin has no article, absorbs prepositions into its cases, writes -que and -ne on
# the word they join, and Jerome renders sense for sense in places.
RULES_LA = """<rules>
A link says which Hebrew word(s) a Latin word renders, in this verse, at this occurrence.

1. Every Latin word gets the Hebrew word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Hebrew.
2. The Vulgate renders sense for sense in places: it reorders, condenses, turns a finite verb into a participle or a relative clause, or leaves Hebrew words out (Gen 50:2 leaves out a whole clause). Link a Latin word to the Hebrew word whose meaning it renders, literally or freely; a Latin word with no counterpart in the Hebrew shown stays unlinked, and so does one that says what the Hebrew word there does not mean. Never link a word only because it stands in the same place.
3. Prefixes are words of their own. A Latin preposition or conjunction goes on the prefix or preposition of its own kind, the noun on the noun: «in principio» → «in» = בְּ, «principio» = רֵאשִׁית. «et», «autem», «vero», «sed», «-que», and «igitur», «ergo», «porro», «itaque» standing for it, = וְ when they render it; a Latin verb, noun or pronoun never goes on וְ (only a conjunction word or -que renders it); «ad» = לְ or אֶל; «in», «cum» = בְּ; «sicut», «quasi» = כְּ; «de», «ex», «a», «ab», «quam» = מִן.
4. Enclitics: -que is the וְ, -ne the question particle הֲ. «Vixitque» for וַ + יְחִי → «Vixitque» = both; «Praecepitque» for וַ + יְצַו → both. The word also goes on its own Hebrew word.
5. Latin has no article: the article הַ, an elided article [article] and the object marker אֵת (H853) are never the target of any Latin word. A suffixed אֹתוֹ, אֹתָם carries a pronoun: «eum», «eos» go on it. אֵת meaning "with" is a preposition: «cum», «per», «a» = אֵת.
6. A possessive or object pronoun goes on the word that carries the suffix: «uxorem suam» → both = אִשְׁתּוֹ; «patrem eius» → both = אָבִיו; «eduxi te» → both = הוֹצֵאתִיךָ; «Deus tuus» → both = אֱלֹהֶיךָ. «suus» agrees with any person.
7. Words Latin needs for what one Hebrew form carries go on that form: a perfect passive or a deponent in two words («locutus est» → both = יְדַבֵּר; «factum est» for יְהִי → both; «ingressus est» → both on the verb), a subjunctive of wish («fiat» = יְהִי). When the Hebrew writes the pronoun as a word (אֲנִי, אָנֹכִי, אַתָּה, הוּא), the Latin pronoun goes on that word; «ego», «tu» the Latin adds for the verb's own person go on the verb.
8. A Latin case renders a prefix or a preposition: one word in the dative, ablative or accusative goes on the prefix and its noun: «Domino» for לַ + יְהוָה → both; «Moysi» for אֶל מֹשֶׁה → both; «die» for בַּ + יּוֹם → both; «gladio» for בַּ + חֶרֶב → both.
9. A construct chain: each noun renders its own noun, the Latin genitive the second one: «filii Israel» for בְּנֵי יִשְׂרָאֵל → «filii» = בְּנֵי, «Israel» = יִשְׂרָאֵל; «terra Aegypti» → «terra» = אֶרֶץ, «Aegypti» = מִצְרַיִם. An adjective made from a noun goes on that noun («montem sanctum meum» for הַר קָדְשִׁי: «sanctum», «meum» = קָדְשִׁי).
10. Repeated words (וְ, a preposition, a name): take the occurrence in the same clause and order, never a neighbour.
11. «Dominus» renders יְהוָה and «Deus» אֱלֹהִים; the Vulgate sometimes writes «Deus» for יְהוָה (Gen 4:1 «per Deum» for אֶת יְהוָה), which is then right. «Dominus Deus» for יְהוָה אֱלֹהִים word for word; in אֲדֹנָי יְהוִה («Domine Deus», «Dominus Deus») the first word renders אֲדֹנָי and the second יְהוִה. A name renders the same name, in any Latin spelling (Hevam = חַוָּה, Moysen = מֹשֶׁה).
12. Two forms of one verb side by side (an infinitive absolute and its finite verb, מוֹת תָּמוּת): «morte morieris» → «morte» = מוֹת, «morieris» = תָּמוּת. A single Latin verb goes on the finite form.
13. A number word goes on the number; a compound number whole to whole («duodecim» for שְׁנֵים עָשָׂר = both). A number that differs from the Hebrew's stays unlinked (Gen 11:13 «trecentis» where the Hebrew has four hundred = []); one «annis» for שָׁנִים and שָׁנָה goes on both.
14. Map by intent: when Latin says in several words what one Hebrew word carries, every one of those words goes on it («quaeras ultionem» for תִקֹּם → both; «memor eris injuriae» for תִטֹּר → all three; «aromatibus condirent» for חֲנֹט → both); one Latin word that renders several Hebrew words goes on all of them («nec» for וְ + לֹא; «coram» for לִ + פְנֵי; «ubi» for אֲשֶׁר + שָׁם; «civium» for the idiom בְּנֵי עַמֶּךָ). An idiom whole to whole. A copula «est», «sum», «es», «erat» supplied where the Hebrew has no verb goes on the predicate, never on the subject pronoun («Ego sum Dominus» for אָנֹכִי יְהוָה → «sum» = יְהוָה; «pulvis es» for עָפָר אַתָּה → «es» = עָפָר).
15. Where the Latin turns a Hebrew finite verb into a participle or a relative clause, it still renders that verb: «dicens» for וַתֹּאמֶר → «dicens» = תֹּאמֶר; «quae concepit» for וַתַּהַר → both = תַּהַר. A relative «qui», «quae», «quod» for a Hebrew participle goes on the participle; for אֲשֶׁר on אֲשֶׁר.
16. An infinitive with לְ: a Latin verb alone goes on both («dicens» for לֵאמֹר = לֵ + אמֹר); a separate «ut», «ad» goes on the לְ and the verb on the infinitive.
17. A noun or verb never goes on a bare prefix alone. A prefix with no Latin preposition of its own goes with its noun, the case doing its work.
18. Words with nothing in the Hebrew stay unlinked: a subject noun the translator names where the Hebrew has only the verb's person; a demonstrative «ille», «iste», «hic» standing for the Hebrew article; an «et», «autem», «enim», «vero» the translator adds. But «ille», «hic», «iste», «is» for a written זֶה, הוּא go on those words, a Latin pronoun that stands for a Hebrew noun («ille» for עֵשָׂו) goes on that noun, and a pronoun for the verb's person goes on the verb.
19. A Latin preposition the translator supplies for a Hebrew noun of place, time or manner with no prefix goes on that noun («in desertum» for הַמִּדְבָּרָה → both = מִּדְבָּרָה; «in die illa» for הַיּוֹם → «in», «die» = יּוֹם).
20. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Hebrew word is right, give "h": [] rather than a guess.
</rules>"""
# The examples' gold for the Vulgate, made by hand from the verses (2026-11-28).
EXAMPLE_GOLD_LA = {
    # quae concepit for וַתַּהַר; dicens for וַתֹּאמֶר; per Deum for אֶת יְהוָה
    'Gen.4.1': [[1, 3], [2, 1], [3, 4], [4, 7], [5, 7], [6, 6], [7, 9], [8, 9], [9, 10], [10, 11], [11, 13], [12, 15],
                [13, 16], [14, 17], [15, 18], [16, 19]],
    # the clause וַיַּחַנְטוּ הָרֹפְאִים אֶת יִשְׂרָאֵל is left out; aromatibus condirent = חֲנֹט
    'Gen.50.2': [[1, 1], [1, 2], [2, 5], [3, 5], [4, 8], [5, 9], [6, 10], [7, 10], [8, 12]],
    'Exod.20.2': [[1, 1], [2, 2], [3, 2], [4, 3], [5, 3], [6, 4], [7, 5], [8, 5], [9, 6], [10, 7], [11, 8], [12, 9],
                  [13, 10], [14, 11]],
    'Lev.19.18': [[1, 1], [2, 2], [3, 2], [4, 3], [4, 4], [5, 5], [6, 5], [7, 5], [8, 7], [8, 8], [9, 8], [10, 10],
                  [11, 12], [12, 12], [13, 13], [14, 13], [15, 14], [16, 15]],
    # trecentis (three hundred) where the Hebrew has four hundred: unlinked
    'Gen.11.13': [[1, 1], [1, 2], [2, 3], [3, 4], [4, 5], [5, 7], [7, 8], [8, 9], [8, 13], [9, 14], [10, 15],
                  [11, 16], [12, 17], [13, 18]],
    'Exod.14.1': [[1, 2], [2, 2], [3, 1], [4, 3], [5, 4], [6, 5], [7, 6], [7, 7]],
}
RULES_LA_NT = """<rules>
A link says which Greek word(s) a Latin word renders, in this verse, at this occurrence.

1. Every Latin word gets the Greek word(s) it renders, or none ("h": []) when the translator added it and it renders nothing in the Greek.
2. The Vulgate was translated from a Greek text that is not Nestle 1904, and renders sense for sense in places. A Latin word rendering a Greek word Nestle does not print stays unlinked and never goes on another Nestle word: «suum» in «Filium suum unigenitum» for τὸν Υἱὸν τὸν μονογενῆ = []; «Et» where Nestle has no καί = []. Link by meaning, not by position.
3. Latin has no article: the article ὁ ἡ τό only marking a noun is never a target. Where it stands as a pronoun (ὁ δέ, οἱ δέ, ἡ δέ at the head of a clause, or before a participle), the Latin pronoun or relative goes on it, not on the verb or on δέ: «Qui respondens dixit» for ὁ δὲ ἀποκριθεὶς εἶπεν → «Qui» = ὁ; «omnis qui credit» for πᾶς ὁ πιστεύων → «qui» = ὁ; «ille autem» for ὁ δέ → «ille» = ὁ, «autem» = δέ.
4. A participle: the Latin participle or verb goes on it, and a relative «qui», «quod» or a «cum» that renders it goes on it too when no article carries it («verbo, quod procedit» for ῥήματι ἐκπορευομένῳ → «quod», «procedit» = ἐκπορευομένῳ).
5. Words Latin needs for what one Greek form carries go on that form: a perfect passive or a deponent in two words («Scriptum est» for Γέγραπται → both; «exaudita est» for εἰσηκούσθη → both; «lacrimatus est» for ἐδάκρυσεν → both). When the Greek writes the pronoun (ἐγώ, σύ, αὐτός), the Latin pronoun goes on that word; «ego», «tu» the Latin adds for the verb's own person go on the verb.
6. A case may stand for a preposition. A Latin preposition the translator supplies for a Greek case goes, with its noun, on the Greek noun. A Greek preposition that the Latin renders only by the case of its noun or pronoun goes on that word with the noun or pronoun («dixit ei» for εἶπεν πρὸς αὐτόν → «ei» = πρός + αὐτόν). A Greek preposition goes on the Latin preposition that renders it («in deserto» for ἐν τῇ ἐρήμῳ → «in» = ἐν, «deserto» = ἐρήμῳ).
7. A genitive pronoun μου, σου, αὐτοῦ, ἡμῶν, ὑμῶν, αὐτῶν renders the possessive («deprecatio tua» → «tua» = σου; «fratres ejus» → «ejus» = αὐτοῦ); take its own occurrence. «suus» for a Greek αὐτοῦ, ἑαυτοῦ goes on it; «suus» added with no Greek word stays unlinked.
8. Enclitics: -que is the καί or τε it renders, -ne a question particle; the word goes on its own Greek word and on that one.
9. καί, δέ, τε go on «et», «autem», «vero», «-que», «sed» that render them; γάρ = «enim», «nam»; οὖν = «ergo», «igitur», «itaque»; ἀλλά = «sed». An «et», «autem» the Greek does not have stays unlinked.
10. «non» goes on οὐ, μή; one «non» for οὐ μή goes on both; «ne» for μή before a subjunctive or imperative goes on μή; «neque», «nec» for οὐδέ, μηδέ, οὔτε.
11. Repeated words (καί, the article, αὐτοῦ, a name): take the occurrence in the same clause and order, never a neighbour.
12. Names render the same person, in any Latin spelling (Joannes = Ἰωάνης). A name the translator supplies where the Greek has only the verb's person stays unlinked; a pronoun for the verb's person goes on the verb. «Dominus» renders κύριος, «Deus» θεός.
13. «esse», «fieri» rendering a written εἰμί, γίνομαι go on it («Fuit» for ἐγένετο). A copula «est» the translator supplies goes on the predicate.
14. Map by intent: when Latin says in several words what one Greek word carries, every one of those words goes on it; one Latin word that renders several Greek words goes on all of them; an idiom whole to whole.
15. A number word goes on the number; a compound number whole to whole.
16. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Greek word is right, give "h": [] rather than a guess.
</rules>"""
EXAMPLE_GOLD_LA_NT = {
    'Matt.1.2': [[1, 1], [2, 2], [3, 4], [4, 5], [5, 6], [6, 7], [7, 9], [8, 10], [9, 11], [10, 12], [11, 14], [12, 15],
                 [13, 17], [14, 18]],
    'Matt.4.4': [[1, 1], [2, 3], [3, 4], [4, 5], [5, 5], [6, 6], [7, 7], [8, 9], [9, 8], [10, 10], [11, 12], [12, 13],
                 [13, 14], [14, 15], [15, 16], [16, 17], [17, 17], [18, 18], [19, 19], [20, 20]],
    # Et: Nestle has no καί
    'John.11.35': [[2, 1], [3, 1], [4, 3]],
    # suum: Nestle has no αὐτοῦ
    'John.3.16': [[1, 1], [2, 2], [3, 5], [4, 3], [5, 7], [6, 8], [7, 10], [9, 12], [10, 13], [11, 14], [12, 15],
                  [13, 16], [14, 17], [15, 18], [16, 19], [17, 20], [18, 21], [19, 22], [20, 23], [21, 24], [22, 25]],
    # et before praedicans: Nestle has no καί
    'Mark.1.4': [[1, 1], [2, 2], [3, 5], [4, 7], [5, 4], [7, 8], [8, 9], [9, 10], [10, 11], [11, 12], [12, 13]],
    'Luke.1.13': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 6], [6, 7], [7, 8], [8, 9], [9, 10], [10, 11], [11, 11], [12, 13],
                  [13, 14], [14, 15], [15, 17], [16, 18], [17, 19], [18, 20], [19, 22], [20, 21], [21, 23], [22, 24],
                  [23, 26], [24, 27], [25, 28]],
}


def la_verses(verses):
    """The examples take their hand gold; with --gold the verses of a blind hand gold take its pairs and unsure words."""
    hand = json.loads(GOLD.read_text(encoding='utf-8')) if GOLD else {}
    examples = EXAMPLE_GOLD_LA_NT if NT else EXAMPLE_GOLD_LA
    for v in verses:
        if v['id'] in examples:
            v['gold'] = [list(x) for x in examples[v['id']]]
        elif v['id'] in hand:
            v['gold'] = [list(x) for x in hand[v['id']]['pairs']]
            v['unsure'] = list(hand[v['id']].get('unsure', ()))
    return verses


def latin_block(v):
    return '<latin>\n' + '\n'.join(f'{u["p"]} {u["w"]}' for u in v['uk']) + '\n</latin>'


LA_NEVER = {'H9009', 'H853'}


def la_guarded(verses, answers):
    """What the rules decide without the model, applied to its answers (the raw ones are kept beside them): in the
    Old Testament no Latin word goes on the article or the object marker, and a word that also goes on another Hebrew
    word goes on וְ only when it carries -que."""
    if NT:
        return answers
    by_id = {v['id']: v for v in verses}
    out = {}
    for vid, ans in answers.items():
        v = by_id.get(vid)
        if v is None:
            out[vid] = ans
            continue
        heb = {h['p']: h for h in v['heb']}
        latin = {u['p']: u['w'] for u in v['uk']}
        items = []
        for m in ans.get('m', []):
            hs = [h for h in m['h'] if h in heb and not heb[h]['el'] and heb[h]['strong'] not in LA_NEVER]
            word = latin.get(m['u'], '').lower().strip('[]().,;:!?')
            if len(hs) > 1 and not word.endswith('que'):
                hs = [h for h in hs if heb[h]['strong'] != 'H9000'] or hs
            items.append({**m, 'h': hs})
        out[vid] = {**ans, 'm': items}
    return out


def latin_system(s):
    s = (s.replace(RULES, RULES_LA_NT if NT else RULES_LA)
          .replace("a verse of Ivan Ohienko's Ukrainian Bible", "a verse of the Clementine Vulgate (Latin)")
          .replace('Ukrainian', 'Latin'))
    if NT:
        s = (s.replace("the Hebrew original (BHSA)", "the Greek original (Nestle 1904)")
              .replace("its suffix pronouns and the verb's subject included", "its case and the verb's subject included")
              .replace('Hebrew', 'Greek'))
    return s


MAP_SCHEMA = {'type': 'object', 'additionalProperties': False, 'required': ['m'],
              'properties': {'m': {'type': 'array', 'items': {
                  'type': 'object', 'additionalProperties': False, 'required': ['u', 'h', 'c'],
                  'properties': {'u': {'type': 'integer'}, 'h': {'type': 'array', 'items': {'type': 'integer'}},
                                 'c': {'type': 'integer'}}}}}}

# With ECHO the answer repeats the Ukrainian word and the meaning of the Hebrew word(s) it chose, so the
# model reads the line it points at instead of counting positions (run a/b lost one place in long verses).
ECHO = False
MAP_SCHEMA_ECHO = {'type': 'object', 'additionalProperties': False, 'required': ['m'],
                   'properties': {'m': {'type': 'array', 'items': {
                       'type': 'object', 'additionalProperties': False, 'required': ['u', 'w', 'h', 'g', 'c'],
                       'properties': {'u': {'type': 'integer'}, 'w': {'type': 'string'},
                                      'h': {'type': 'array', 'items': {'type': 'integer'}},
                                      'g': {'type': 'string'}, 'c': {'type': 'integer'}}}}}}


def schema():
    return MAP_SCHEMA_ECHO if ECHO else MAP_SCHEMA


def short(gloss):
    return gloss.split(' / ')[0]


def hebrew_block(v, lexicon, grammar):
    if LANG == 'grc':
        return grc_hebrew_block(v, lexicon)
    lines = []
    for h in v['heb']:
        if h['el']:
            lines.append(f'{h["p"]} [article] — the' if LANG == 'en' else
                         f'{h["p"]} [article] — ' if LANG == 'la' else f'{h["p"]} [артикль] — ')
            continue
        uk = lexicon.get(h['key'], h['gloss'])
        if LANG == 'en' and h['strong'] == 'H9009':
            uk = 'the'  # English "the" renders the article (guide linking-conventions L17); the lexicon writes "—"
        elif LANG == 'en' and NT and uk.strip().startswith(NO_WORD):
            # the Greek lexicon writes "— / the one" for the article; a few nouns got "—" by mistake
            rest = [x.strip() for x in uk.strip()[1:].split('/') if x.strip() and x.strip() != 'the']
            uk = ' / '.join(['the'] + rest) if h['strong'] == 'G3588' else h['gloss']
        extra = f'   ({h["morph"]})' if grammar and h['morph'] else ''
        lines.append(f'{h["p"]} {h["w"]} — {uk}{extra}')
    tag = 'greek' if NT else 'hebrew'
    return f'<{tag}>\n' + '\n'.join(lines) + f'\n</{tag}>'


def ukrainian_block(v):
    if LANG == 'grc':
        return grc_greek_block(v)
    if LANG == 'ru':
        return russian_block(v)
    if LANG == 'la':
        return latin_block(v)
    if LANG == 'en':
        return '<english>\n' + '\n'.join(f'{u["p"]} {u["w"]}' + (' (italic)' if u.get('s') else '')
                                         for u in v['uk']) + '\n</english>'
    return '<ukrainian>\n' + '\n'.join(f'{u["p"]} {u["w"]}' for u in v['uk']) + '\n</ukrainian>'


def gold_answer(v, lexicon):
    if LANG == 'grc':
        return grc_gold_answer(v)
    by = {}
    for u, h in v['gold']:
        by.setdefault(u, []).append(h)
    heb = {h['p']: h for h in v['heb']}
    items = []
    for u in v['uk']:
        hs = sorted(by.get(u['p'], []))
        if ECHO:
            g = ' + '.join(short(lexicon.get(heb[h]['key'], heb[h]['gloss'])) for h in hs)
            items.append({'u': u['p'], 'w': u['w'], 'h': hs, 'g': g, 'c': 3})
        else:
            items.append({'u': u['p'], 'h': hs, 'c': 3})
    return json.dumps({'m': items}, ensure_ascii=False)


def answer_shape():
    if ECHO:
        return ('{"u": its number, "w": the Ukrainian word, "h": [the Hebrew numbers it renders], '
                '"g": the Ukrainian meaning written beside those Hebrew numbers ("" for none), "c": confidence}')
    return '{"u": its number, "h": [the Hebrew numbers it renders], "c": confidence}'


def map_system(verses, lexicon, grammar):
    ex = {v['id']: v for v in verses if v['id'] in EXAMPLES}
    shots = '\n'.join(f'<example>\n{hebrew_block(ex[i], lexicon, grammar)}\n{ukrainian_block(ex[i])}\n→ {gold_answer(ex[i], lexicon)}\n</example>'
                      for i in EXAMPLES)
    return f"""<task>
You align a verse of Ivan Ohienko's Ukrainian Bible with the Hebrew original (BHSA), word by word. Each Hebrew word is numbered and shown with its Ukrainian meaning: everything that one written word carries, its suffix pronouns and the verb's subject included. The Ukrainian words are numbered. For every Ukrainian word say which Hebrew word(s) it renders.
</task>

{RULES}

<examples>
{shots}
</examples>

Answer with the JSON only: every Ukrainian word once, in order, as {answer_shape()}."""


def system_for(verses, lexicon, grammar):
    """map_system, for the New Testament with the Greek rules and wording."""
    if LANG == 'grc':
        return grc_system(verses, lexicon)
    s = map_system(verses, lexicon, grammar)
    if LANG == 'ru':
        return russian_system(s)
    if PROFILE:
        return profile_system(s if not NT else s.replace(RULES, RULES_NT)
                              .replace("the Hebrew original (BHSA)", "the Greek original (Nestle 1904)")
                              .replace("its suffix pronouns and the verb's subject included",
                                       "its case and the verb's subject included")
                              .replace('Hebrew', 'Greek'))
    if LANG == 'la':
        return latin_system(s)
    if LANG == 'en':
        s = (s.replace(RULES, RULES_EN_NT if NT else RULES_EN)
              .replace("a verse of Ivan Ohienko's Ukrainian Bible", "a verse of the King James Version")
              .replace("its Ukrainian meaning", "its English meaning")
              .replace('Ukrainian', 'English'))
    if not NT:
        return s
    return (s.replace(RULES, RULES_NT)
             .replace("the Hebrew original (BHSA)", "the Greek original (Nestle 1904)")
             .replace("its suffix pronouns and the verb's subject included", "its case and the verb's subject included")
             .replace('Hebrew', 'Greek'))


def profile_system(s):
    """The system prompt of --examples: the translation's own name, and its added rules numbered after the others."""
    s = s.replace("Ivan Ohienko's Ukrainian Bible", PROFILE['name']).replace('Ohienko sometimes', 'the translation sometimes')
    extra = PROFILE.get('rules_nt' if NT else 'rules_ot', [])
    if extra:
        end = '\n</rules>'
        last = int(s[:s.index(end)].rsplit('\n', 1)[1].split('.', 1)[0])
        s = s.replace(end, ''.join(f'\n{last + i}. {r}' for i, r in enumerate(extra, 1)) + end, 1)
    return s


def cmd_map(a):
    verses = pilot(a)
    lexicon = json.loads((a.work / 'lexicon.json').read_text(encoding='utf-8'))
    system = system_for(verses, lexicon, a.grammar)
    requests = [(custom_id(v['id']), params(hebrew_block(v, lexicon, a.grammar) + '\n' + ukrainian_block(v),
                                                   system, schema(), a.effort, max_tokens_for(v)))
                for v in verses if v['id'] not in EXAMPLES]
    print(f'{len(requests)} verses, system prompt ~{claude_api.estimate_tokens(system)} tokens')
    out, failures = run(requests, f'haiku-map-{a.run}')
    answers = {verse_id(cid): ans for cid, ans in out.items()}
    if LANG == 'la':
        jdump(a.work / f'run-{a.run}.raw.json', answers)
        answers = la_guarded(verses, answers)
    jdump(a.work / f'run-{a.run}.json', answers)
    print(f'failures {failures}')


# ------------------------------------------------------------------------------------------- Septuagint
# Swete's Greek against BHSA (TSK-2070; prepare.py --septuagint SWETE): the Greek is the translation side ("uk" in
# the packets, so pick, score and calibrate read it unchanged) and the Hebrew the original. The Hebrew words show the
# Septuagint-Greek lexicon of BHSA forms (lexicon.json, from Resources/Essenthos/lexicon/el.json) and the English one
# (lexicon-en.json, from en.json). The Greek renders a Hebrew text that was not always the Masoretic one: pluses,
# minuses and other readings stay unlinked (correctness over coverage). The examples' gold is made by hand.
EXAMPLES_GRC = ['Gen.1.1', 'Gen.2.2', 'Gen.4.8', 'Exod.20.2', 'Gen.50.2', 'Exod.14.1', 'Pss.22.1']
EXAMPLE_GOLD_GRC = {
    'Gen.1.1': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 4], [6, 6], [7, 7], [8, 8], [9, 10], [10, 11]],
    # ἕκτῃ "sixth" where BHSA has הַשְּׁבִיעִי "seventh": another reading, unlinked; ἡμέρᾳ without ἐν = בַּ + יּוֹם
    'Gen.2.2': [[1, 1], [2, 2], [3, 3], [4, 3], [5, 4], [6, 5], [7, 6], [8, 7], [10, 9], [11, 9], [12, 9], [13, 10],
                [14, 11], [15, 12], [16, 13], [17, 15], [18, 14], [18, 16], [19, 17], [20, 18], [21, 19], [22, 20],
                [23, 21], [24, 21], [25, 21], [26, 22], [27, 23]],
    # Διέλθωμεν εἰς τὸ πεδίον: a plus the Masoretic text lacks, unlinked
    'Gen.4.8': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 5], [6, 6], [7, 6], [8, 6], [13, 7], [14, 8], [15, 9], [16, 10],
                [17, 10], [18, 10], [19, 11], [20, 12], [21, 13], [22, 14], [23, 15], [24, 16], [25, 17], [26, 18],
                [27, 19], [28, 19], [29, 19], [30, 20], [31, 21], [32, 21]],
    'Exod.20.2': [[1, 1], [2, 2], [3, 2], [4, 3], [5, 3], [6, 3], [7, 4], [8, 5], [9, 5], [10, 6], [11, 7], [12, 8],
                  [13, 9], [14, 10], [15, 11]],
    'Gen.50.2': [[1, 1], [2, 2], [3, 3], [4, 5], [5, 5], [6, 5], [7, 7], [8, 8], [9, 9], [9, 10], [10, 12], [11, 12],
                 [12, 12], [13, 13], [14, 14], [15, 15], [16, 16], [17, 18], [18, 18]],
    'Exod.14.1': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 5], [6, 6], [6, 7]],
    # καί: a plus; οὐδέν με ὑστερήσει "nothing shall I lack" for לֹא אֶחְסָר
    'Pss.22.1': [[1, 1], [2, 2], [3, 3], [4, 4], [5, 5], [6, 5], [8, 6], [9, 7], [10, 7]],
}
RULES_GRC = """<rules>
A link says which Hebrew word(s) a Greek word of the Septuagint renders, in this verse, at this occurrence. The Septuagint was translated from a Hebrew text that was not always the one shown here (BHSA): Greek words with no counterpart in it are normal.

1. Every Greek word gets the Hebrew word(s) it renders, literally or freely, or none ("h": []) when the Hebrew shown has nothing it renders.
2. Pluses stay unlinked: a Greek word, phrase or clause the Hebrew does not have (Gen 4:8 «Διέλθωμεν εἰς τὸ πεδίον»: each = []), an explanatory addition, a καί or δέ where the Hebrew has no וְ. Hebrew words the Greek leaves out simply get no Greek word.
3. Another reading stays unlinked: a Greek word that stands where a Hebrew word stands but says what that word does not mean (ἕκτῃ "sixth" where the Hebrew has הַשְּׁבִיעִי "seventh") = []. A free rendering of the same meaning is linked: a synonym, a paraphrase of the same verb, κύριος for אֱלֹהִים, θεός for יְהוָה. Never link a word only because it stands in the same place.
4. The order may differ: link by meaning, not by position. Repeated words (וְ, a preposition, a name): take the occurrence in the same clause.
5. Prefixes are words of their own. A Greek preposition or conjunction goes on the prefix or preposition it renders: ἐν, ἐπί = בְּ; εἰς, πρός = לְ or אֶל; ἐκ, ἀπό = מִן; ὡς, καθώς = כְּ; καί, δέ = וְ; «καὶ ἐγένετο» for וַיְהִי → καί = וַ, ἐγένετο = יְהִי. The Greek noun goes on the noun.
6. A Greek case that renders a prefix with no Greek preposition: the Greek word goes on the prefix and its noun (τῇ ἡμέρᾳ for בַּיּוֹם → ἡμέρᾳ = בַּ + יּוֹם; τῷ θεῷ for לֵאלֹהִים → θεῷ = לֵ + אלֹהִים; αὐτῷ for לוֹ). An indeclinable name shows the case by its article: τῷ Δαυείδ for לְדָוִד → τῷ = לְ, Δαυείδ = דָוִד.
7. The Greek article goes on the Hebrew article הַ (or the unwritten [article] inside בַּ, לַ, כַּ) where the Hebrew noun has one. Where the Hebrew noun has none but is definite by itself (a name, יְהוָה, אֱלֹהִים, a noun with a pronoun suffix, a construct noun before a definite noun, an Aramaic noun whose grammar shows + suffix "the"), the article goes with its noun's Hebrew word: ὁ θεός for אֱלֹהִים → both = אֱלֹהִים; τὰ ἔργα αὐτοῦ for מְלַאכְתּוֹ → all three. The article of an infinitive goes with the infinitive (ἐν τῷ εἶναι αὐτούς for בִּהְיוֹתָם → τῷ, εἶναι, αὐτούς = הְיוֹתָם), but τοῦ before an infinitive for לְ goes on the לְ. An article before an indefinite Hebrew noun stays unlinked.
8. The object marker אֵת (H853) is never the target of any word, nor is a לְ that only marks the object; in Ecclesiastes σύν renders אֵת and goes on it. A suffixed אֹתוֹ, אֹתָם carries a pronoun: αὐτόν, αὐτούς go on it.
9. A pronoun goes on the word that carries the Hebrew suffix: τὸν ἀδελφὸν αὐτοῦ for אָחִיו → all three; ἐξήγαγόν σε for הוֹצֵאתִיךָ → both. When the Hebrew writes the pronoun as a word (אָנֹכִי, אֲנִי, הוּא), the Greek pronoun goes on that word; a Greek αὐτός, ἐγώ for the verb's own person goes on the verb.
10. A Greek preposition supplied for a Hebrew noun of place or time with no prefix goes on that noun (εἰς Ἰερουσαλήμ for a bare יְרוּשָׁלַםִ → both = יְרוּשָׁלַםִ). ἄν goes with its conjunction (ἕως ἄν for עַד → both = עַד).
11. An infinitive with לְ: a Greek infinitive or participle alone goes on both (ἐνταφιάσαι for לַחֲנֹט = לַ + חֲנֹט; λέγων for לֵאמֹר = לֵ + אמֹר). With τοῦ, ὥστε or ἵνα before it, that word goes on the לְ and the verb on the infinitive.
12. Map by intent: several Greek words that together render one Hebrew word all go on it (ποιμαίνει με for רֹעִי → both), and one Greek word that renders several Hebrew words goes on all of them (ἐναντίον for לִפְנֵי = לִ + פְנֵי; ἀναβλέψας for וַיִּשָּׂא עֵינָיו → יִּשָּׂא + עֵינָיו). An idiom whole to whole.
13. A copula εἰμί the Greek adds in a Hebrew clause without a verb goes on the predicate (ἐγώ εἰμι κύριος for אֲנִי יְהוָה → εἰμι = יְהוָה). ἐγένετο, ἦν, ἔσται for a written היה go on it.
14. An infinitive absolute with its finite verb: each Greek word to its own (θανάτῳ ἀποθανεῖσθε for מוֹת תְּמֻתוּן → θανάτῳ = מוֹת, ἀποθανεῖσθε = תְּמֻתוּן); a single Greek verb goes on the finite verb.
15. Names: the Greek form of the same name (Μωυσῆς = מֹשֶׁה, Ἰσραήλ = יִשְׂרָאֵל); in a list match names by identity, not by order. κύριος renders יְהוָה, θεός אֱלֹהִים; κύριος ὁ θεός for יְהוָה אֱלֹהִים word for word. A name the Greek supplies where the Hebrew has only the verb's person stays unlinked.
16. Numbers: each number word on the number word it renders (ἐννέα καὶ εἴκοσι for תִּשְׁעָה וְעֶשְׂרִים: each to its own); where one word renders several (ἑπτακόσιοι for שְׁבַע מֵאוֹת) or several one, whole to whole. A different number stays unlinked.
17. The Greek and the Hebrew may each span several verses, marked "(Swete 3:1)" and "(BHSA 2:25)": link where the words correspond, across those marks.
18. Confidence "c": 3 sure, 2 probable, 1 a guess. Correctness over coverage: when no Hebrew word is right, give "h": [] rather than a guess.
</rules>"""
LEX_EN = {}           # --lang grc: the English lexicon of the packets (lexicon-en.json)


def grc_hebrew_block(v, lexicon):
    lines, verse = [], None
    many = len({h.get('v') for h in v['heb']}) > 1
    for h in v['heb']:
        if many and h.get('v') != verse:
            verse = h['v']
            lines.append(f'(BHSA {verse.split(".", 1)[1]})')
        if h['el']:
            lines.append(f'{h["p"]} [article] — ὁ / ἡ / τό · the')
            continue
        en = 'the' if h['strong'] == 'H9009' else LEX_EN.get(h['key'], h['gloss'])   # en.json writes "—" for it
        lines.append(f'{h["p"]} {h["w"]} — {lexicon.get(h["key"], "?")} · {en}')
    return '<hebrew>\n' + '\n'.join(lines) + '\n</hebrew>'


def grc_greek_block(v):
    lines, verse = [], None
    many = len({u.get('v') for u in v['uk']}) > 1
    for u in v['uk']:
        if many and u.get('v') != verse:
            verse = u['v']
            lines.append(f'(Swete {verse.split(".", 1)[1]})')
        lines.append(f'{u["p"]} {u["w"]}')
    return '<greek>\n' + '\n'.join(lines) + '\n</greek>'


def grc_gold_answer(v):
    by = {}
    for u, h in v['gold']:
        by.setdefault(u, []).append(h)
    heb = {h['p']: h for h in v['heb']}
    items = []
    for u in v['uk']:
        hs = sorted(by.get(u['p'], []))
        g = ' + '.join('the' if heb[h]['el'] or heb[h]['strong'] == 'H9009' else
                       short(LEX_EN.get(heb[h]['key'], heb[h]['gloss'])) for h in hs)
        items.append({'u': u['p'], 'w': u['w'], 'h': hs, 'g': g, 'c': 3} if ECHO else {'u': u['p'], 'h': hs, 'c': 3})
    return json.dumps({'m': items}, ensure_ascii=False)


def grc_system(verses, lexicon):
    ex = {v['id']: v for v in verses if v['id'] in EXAMPLES_GRC}
    shots = '\n'.join(f'<example>\n{grc_hebrew_block(ex[i], lexicon)}\n{grc_greek_block(ex[i])}\n→ {grc_gold_answer(ex[i])}\n</example>'
                      for i in EXAMPLES_GRC)
    shape = ('{"u": its number, "w": the Greek word, "h": [the Hebrew numbers it renders], '
             '"g": the English meaning written beside those Hebrew numbers ("" for none), "c": confidence}'
             if ECHO else '{"u": its number, "h": [the Hebrew numbers it renders], "c": confidence}')
    return f"""<task>
You align a verse of the Septuagint (Swete's edition) with the Hebrew text (BHSA), word by word. Each Hebrew word is numbered and shown with how the Septuagint usually renders it and its English meaning ("Greek · English"); both say everything that one written word carries, its suffix pronouns and the verb's subject included. The Greek words are numbered. For every Greek word say which Hebrew word(s) it renders.
</task>

{RULES_GRC}

<examples>
{shots}
</examples>

Answer with the JSON only: every Greek word once, in order, as {shape}."""


def grc_max_tokens(v):
    """Output grows with the Greek words (about 90 tokens a word with thinking in run ot1); a packet of several
    verses can hold 190 words."""
    return min(32000, max(8000, 160 * len(v['uk'])))


ARCHIVE = Path(__file__).resolve().parents[2] / 'Resources' / 'Essenthos' / 'generation' / 'model-links-haiku-2026-11-26-v1'


def cmd_dry(a):
    """No request is sent: a pilot's requests are built, the system prompt and one request written out, and the whole
    run priced from the measured tokens of yesterday's Ohienko OT run (ot1, the archive's ledger and packets), scaled
    by the estimator's bias on those same packets."""
    verses = pilot(a)
    lexicon = json.loads((a.work / 'lexicon.json').read_text(encoding='utf-8'))
    system = system_for(verses, lexicon, a.grammar)
    reqs = [(custom_id(v['id']), params(hebrew_block(v, lexicon, a.grammar) + '\n' + ukrainian_block(v),
                                        system, schema(), a.effort, max_tokens_for(v)))
            for v in verses if v['id'] not in EXAMPLES][:a.n]
    out = a.work / 'dry'
    out.mkdir(exist_ok=True)
    (out / 'system.txt').write_text(system, encoding='utf-8')
    jdump(out / 'request.json', {'custom_id': reqs[0][0], 'params': reqs[0][1]})
    plan = claude_api.batch_plan(reqs)
    sys_tok = claude_api.estimate_tokens(system)
    uniq0 = claude_api.estimate_tokens(reqs[0][1]['messages'][0]['content'][-1]['text'])
    print(f'{len(reqs)} requests built, none sent; system prompt ~{sys_tok} tokens (estimate) -> {out / "system.txt"}')
    print(f'one request -> {out / "request.json"}: unique part ~{uniq0} tokens, max_tokens {reqs[0][1]["max_tokens"]}')
    print(f'batch plan of the {len(reqs)}: reserve ${plan["reserve_usd"]} (upper bound), cached prefixes '
          f'{plan["cached_prefixes"]}, uncached {plan["uncached_requests"]}')

    arch = Path(a.archive) if a.archive else ARCHIVE
    rows = [json.loads(line) for line in (arch / 'usage.jsonl').open(encoding='utf-8')]
    rows = [r for r in rows if r['label'] == 'haiku-map-ot1']
    meas = {k: sum(r.get(k) or 0 for r in rows) for k in ('input', 'cache_read', 'output', 'thinking', 'usd')}
    ub = [json.loads(line) for line in (arch / 'ohienko-ot' / 'verses.jsonl').open(encoding='utf-8')]
    ub_lex = json.loads((arch / 'ohienko-ot' / 'lexicon.json').read_text(encoding='utf-8'))
    global LANG
    lang, LANG = LANG, 'uk'
    examples, EXAMPLES[:] = list(EXAMPLES), EXAMPLES_UK
    try:
        ub_uniq = sum(claude_api.estimate_tokens(hebrew_block(v, ub_lex, False) + '\n' + ukrainian_block(v))
                      for v in ub if v['id'] not in EXAMPLES_UK)
        ub_ex = [v for v in ub if v['id'] in EXAMPLES_UK]
        ub_sys = claude_api.estimate_tokens(map_system(ub_ex, ub_lex, False))
        ub_echo = [m for v in ub_ex if v.get('gold') for m in json.loads(gold_answer(v, ub_lex))['m']]
    finally:
        LANG = lang
        EXAMPLES[:] = examples
    ub_words = sum(len(v['uk']) for v in ub if v['id'] not in EXAMPLES_UK)
    real_per_est = meas['input'] / ub_uniq                 # uncached tokens paid per estimated token
    cache_per_req = meas['cache_read'] / len(rows)         # the cached system prompt, per request
    think = meas['thinking'] / ub_words                    # thinking tokens per word
    visible = (meas['output'] - meas['thinking']) / ub_words
    per = lambda ms: sum(claude_api.estimate_tokens(json.dumps(m, ensure_ascii=False)) for m in ms) / len(ms)  # noqa: E731
    ex = [v for v in verses if v['id'] in EXAMPLES]
    echo_ratio = per([m for v in ex for m in json.loads(grc_gold_answer(v))['m']]) / per(ub_echo)
    allv = [v for v in load(a.work) if v['id'] not in EXAMPLES]
    words = sum(len(v['uk']) for v in allv)
    uniq_all = sum(claude_api.estimate_tokens(hebrew_block(v, lexicon, False) + '\n' + ukrainian_block(v)) for v in allv)
    price = claude_api.PRICES[MODEL]
    inp = uniq_all * real_per_est
    cache = len(allv) * cache_per_req * sys_tok / ub_sys
    outp = words * (think + visible * echo_ratio)
    usd = (inp * price['input'] + cache * price['cache_read'] + outp * price['output']) / 2 / 1e6
    print(f'measured (ot1): {len(rows)} requests, {ub_words} words, ${meas["usd"]:.2f}; uncached {meas["input"]:,} '
          f'tokens ({real_per_est:.2f} paid per estimated), cache read {cache_per_req:,.0f}/request, output '
          f'{think + visible:.1f}/word ({think:.1f} thinking)')
    print(f'whole Swete run: {len(allv)} packets, {words:,} Greek words; uncached ~{inp / 1e6:.1f}M, cache read '
          f'~{cache / 1e6:.1f}M, output ~{outp / 1e6:.1f}M tokens (echo {echo_ratio:.2f}x the Ukrainian per word) '
          f'-> ~${usd:.2f} at batch prices; with 10% retries ~${usd * 1.1:.2f}')

# ----------------------------------------------------------------------------------------------- check

def cmd_check(a):
    verses = pilot(a)
    lexicon = json.loads((a.work / 'lexicon.json').read_text(encoding='utf-8'))
    draft = json.loads((a.work / f'run-{a.source}.json').read_text(encoding='utf-8'))
    system = map_system(verses, lexicon, a.grammar).replace(
        "For every Ukrainian word say which Hebrew word(s) it renders.",
        "Another aligner made a draft. Check every line of the draft against the rules and the meanings, "
        "correct what is wrong (a wrong word, a neighbour, another occurrence, a missing link, a link the rules forbid), "
        "keep what is right, and set the confidence you now have.")
    requests = []
    for v in verses:
        if v['id'] not in draft:
            continue
        heb = {h['p']: h for h in v['heb']}
        uk = {u['p']: u['w'] for u in v['uk']}
        lines = []
        for m in draft[v['id']]['m']:
            tg = ' + '.join(f'{p} {heb[p]["w"]}' for p in m['h'] if p in heb) or '(none)'
            lines.append(f'{m["u"]} {uk.get(m["u"], "?")} → {tg}  [c{m["c"]}]')
        prompt = (hebrew_block(v, lexicon, a.grammar) + '\n' + ukrainian_block(v) +
                  '\n<draft>\n' + '\n'.join(lines) + '\n</draft>')
        requests.append((custom_id(v['id']), params(prompt, system, schema(), a.effort, 8000)))
    out, failures = run(requests, f'haiku-map-{a.run}')
    jdump(a.work / f'run-{a.run}.json', {verse_id(cid): ans for cid, ans in out.items()})
    print(f'failures {failures}')


# -------------------------------------------------------------------------------------------- escalate
# The owner's ruling of 2026-11-26: Haiku's sure links (confidence 3) are taken as they are; every other word of
# the verse goes to Sonnet, which sees the whole verse and Haiku's draft and decides only the unsure words.

SONNET = 'claude-sonnet-5-5'
BLIND = False


def escalate_schema():
    # Sonnet does not think on this task even when asked (adaptive thinking: 57 tokens for 88 verses, run q), so
    # the answer starts with a written analysis of each unsure word, before the decisions.
    base = schema()
    return {'type': 'object', 'additionalProperties': False, 'required': ['analysis', 'm'],
            'properties': {'analysis': {'type': 'string'}, 'm': base['properties']['m']}}


def cmd_escalate(a):
    verses = pilot(a)
    lexicon = json.loads((a.work / 'lexicon.json').read_text(encoding='utf-8'))
    draft = json.loads((a.work / f'run-{a.source}.json').read_text(encoding='utf-8'))
    system = map_system(verses, lexicon, a.grammar).replace(
        "For every Ukrainian word say which Hebrew word(s) it renders.",
        "Another aligner made a draft. Its lines marked [sure] are settled. The lines marked [?] are the ones it was "
        "unsure of (its guess may be shown or hidden as …; do not trust it): decide each of those words yourself from "
        "the rules and the meanings, read with the settled lines "
        "around them (a Hebrew word a sure line already took is rarely the target of another word, unless the rules "
        "say several words render it).").replace(
        "Answer with the JSON only: every Ukrainian word once, in order,",
        "Answer with the JSON only. First \"analysis\": for each [?] word, a line or two: what it means here, which "
        "Hebrew word carries that meaning, and which rule applies. Then \"m\": each [?] word once, in order, and no "
        "other word,")
    requests, unsure_of = [], {}
    for v in verses:
        if v['id'] not in draft:
            continue
        heb = {h['p']: h for h in v['heb']}
        got = {m['u']: m for m in draft[v['id']]['m']}
        unsure = [u['p'] for u in v['uk'] if u['p'] not in got or got[u['p']]['c'] < 3]
        if not unsure:
            continue
        unsure_of[v['id']] = set(unsure)
        lines = []
        for u in v['uk']:
            m = got.get(u['p'])
            tg = ' + '.join(f'{p} {heb[p]["w"]}' for p in (m['h'] if m else []) if p in heb) or '(none)'
            if BLIND and u['p'] in unsure_of[v['id']]:
                tg = '…'  # the draft's guess hidden: Sonnet kept it nine times in ten when it saw it (run n)
            lines.append(f'{u["p"]} {u["w"]} → {tg}  [{"?" if u["p"] in unsure_of[v["id"]] else "sure"}]')
        prompt = (hebrew_block(v, lexicon, a.grammar) + '\n' + ukrainian_block(v) +
                  '\n<draft>\n' + '\n'.join(lines) + '\n</draft>')
        requests.append((custom_id(v['id']), params(prompt, system, escalate_schema(), a.effort, 6000 if a.model == SONNET else 12000, a.model)))
    n_unsure = sum(len(x) for x in unsure_of.values())
    n_all = sum(len(v['uk']) for v in verses if v['id'] in draft and v['id'] not in EXAMPLES)
    print(f'{len(requests)} verses to {a.model}, {n_unsure} of {n_all} Ukrainian words unsure')
    out, failures = run(requests, f'haiku-map-{a.run}')
    merged = {}
    for vid, ans in draft.items():
        if custom_id(vid) not in out:  # no answer (cut off, bad JSON): the draft stands
            merged[vid] = ans
            continue
        sonnet = {m['u']: m for m in out[custom_id(vid)].get('m', [])
                  if m['u'] in unsure_of.get(vid, set())}
        merged[vid] = {'m': [m for m in ans['m'] if m['u'] not in unsure_of.get(vid, set())] + list(sonnet.values())}
    jdump(a.work / f'run-{a.run}.json', merged)
    print(f'failures {failures}')


# ----------------------------------------------------------------------------------------------- score

FUNCTION = {'H9000', 'H9001', 'H9002', 'H9003', 'H9004', 'H9005', 'H9006', 'H9007', 'H9008', 'H9009', 'H853'}


def cmd_score(a):
    verses = {v['id']: v for v in pilot(a) if v['id'] not in EXAMPLES and v.get('gold') is not None}
    answers = json.loads((a.work / f'run-{a.run}.json').read_text(encoding='utf-8'))
    tp = fp = fn = 0
    wrong_content = 0
    by_conf = {}
    exact = 0
    report = []
    for vid, v in verses.items():
        skip = set(v.get('unsure', ()))       # words a hand gold marked unsure are left out of the measure
        gold = {tuple(x) for x in v['gold'] if x[0] not in skip}
        ans = answers.get(vid)
        if ans is None:
            fn += len(gold)
            continue
        heb = {h['p']: h for h in v['heb']}
        uk_pos = {x['p'] for x in v['uk']} - set(v.get('unsure', ()))   # a hand gold's unsure words are not scored
        pred, conf = set(), {}
        for m in ans['m']:
            for h in m['h']:
                if h in heb and m['u'] in uk_pos and m['u'] not in skip:
                    pred.add((m['u'], h))
                    conf[(m['u'], h)] = m['c']
        tp += len(pred & gold)
        fp += len(pred - gold)
        fn += len(gold - pred)
        exact += pred == gold
        for pair in pred:
            c = conf[pair]
            s = by_conf.setdefault(c, [0, 0])
            s[0 if pair in gold else 1] += 1
        gold_u = {u for u, _ in gold}
        for u, h in pred - gold:
            if u in gold_u and heb[h]['strong'] not in FUNCTION:
                wrong_content += 1
        if pred != gold:
            uk = {x['p']: x['w'] for x in v['uk']}
            miss = sorted(gold - pred)
            extra = sorted(pred - gold)
            report.append(f'## {vid}\n  extra: ' + '; '.join(f'{uk[u]}={heb[h]["w"]}' for u, h in extra) +
                          '\n  missing: ' + '; '.join(f'{uk[u]}={heb[h]["w"]}' for u, h in miss))
    p = tp / (tp + fp) if tp + fp else 0
    r = tp / (tp + fn) if tp + fn else 0
    f = 2 * p * r / (p + r) if p + r else 0
    print(f'run {a.run}: {len(answers)}/{len(verses)} verses answered; pairs P {p:.3f} R {r:.3f} F1 {f:.3f}; '
          f'verses exact {exact}; wrong content-word targets {wrong_content}')
    for c in sorted(by_conf):
        ok, bad = by_conf[c]
        print(f'  confidence {c}: {ok + bad} pairs, precision {ok / (ok + bad):.3f}')
    (a.work / f'diff-{a.run}.txt').write_text('\n'.join(report), encoding='utf-8')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd')
    ap.add_argument('--work', required=True, type=Path)
    ap.add_argument('--n', type=int, default=100)
    ap.add_argument('--run', default='a')
    ap.add_argument('--source', default='a')
    ap.add_argument('--effort', default='low')
    ap.add_argument('--grammar', action='store_true')
    ap.add_argument('--pilot', default='pilot')
    ap.add_argument('--offset', type=float, default=0.0)
    ap.add_argument('--echo', action='store_true')
    ap.add_argument('--blind', action='store_true', help='escalate: hide the draft for the unsure words')
    ap.add_argument('--model', default=SONNET, help='escalate: the model that decides the unsure words')
    ap.add_argument('--testament', choices=('ot', 'nt'), default='ot')
    ap.add_argument('--lang', choices=('uk', 'en', 'ru', 'grc', 'la'), default='uk',
                    help="en: the King James Version; ru: the Synodal; grc: Swete's Septuagint against BHSA; "
                         "la: the Clementine Vulgate")
    ap.add_argument('--archive', default='', help='dry: the 2026-11-26 archive (its ledger prices the run)')
    ap.add_argument('--gold', type=Path, help='ru, la: a hand gold {verse: {"pairs": [[u, h], ...], "unsure": [u, ...]}}')
    ap.add_argument('--cap', type=float, default=0.0, help='USD the labels under --cap-prefix may spend together')
    ap.add_argument('--cap-prefix', default='haiku-')
    ap.add_argument('--examples', type=Path, help="uk: another translation's name, example gold and added rules (JSON)")
    ap.add_argument('--sent', default='', help='comma-separated batch ids already sent for the first chunks')
    a = ap.parse_args()
    global ECHO, BLIND, NT
    ECHO, BLIND, NT = a.echo, a.blind, a.testament == 'nt'
    if NT:
        EXAMPLES[:] = EXAMPLES_NT
    global LANG, GOLD, CAP_USD, CAP_PREFIX
    LANG, GOLD, CAP_USD, CAP_PREFIX = a.lang, a.gold, a.cap, a.cap_prefix
    if LANG == 'grc':
        EXAMPLES[:] = EXAMPLES_GRC
        LEX_EN.update(json.loads((a.work / 'lexicon-en.json').read_text(encoding='utf-8')))
    SENT[:] = [x for x in a.sent.split(',') if x]
    if a.examples:
        PROFILE.update(json.loads(a.examples.read_text(encoding='utf-8')))
        EXAMPLES[:] = list(PROFILE[a.testament])
    {'pick': cmd_pick, 'lexicon': cmd_lexicon, 'map': cmd_map, 'check': cmd_check, 'escalate': cmd_escalate, 'score': cmd_score,
     'dry': cmd_dry}[a.cmd](a)


if __name__ == '__main__':
    main()

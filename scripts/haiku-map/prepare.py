"""
Verse packets for the Haiku mapping pilot (TSK-2059), read from the hand-review export of a text.

Every Old Testament verse of the text whose frame is one Hebrew verse becomes one packet: the Hebrew words
(BHSA position, form, Strong, BHSA gloss, Macula's contextual English gloss and its morphology in words),
the translation's words, and, where Codex reviewed the verse as ok or fixed, the gold link pairs: the
export's links minus Codex's refusals plus its accepts.

Read-only. Writes <work>/verses.jsonl and <work>/forms.json (every distinct Hebrew form with its morphology,
the lexicon's keys).

Usage: prepare.py --text UBIO --work <folder>
"""
import argparse
import collections
import csv
import json
import re
import sys
import unicodedata
from pathlib import Path

CORE = Path(__file__).resolve().parents[2]
HAND = CORE / 'Resources' / 'Essenthos' / 'hand-review'
sys.path.insert(0, str(HAND))
from export import Corpus  # noqa: E402
from common import read_result  # noqa: E402

MACULA = CORE / 'Resources' / 'MaculaHebrew' / 'tsv' / 'macula-hebrew.tsv'
MACULA_GREEK = CORE / 'Resources' / 'Macula' / 'tsv' / 'macula-greek-Nestle1904.tsv'
ORIGINAL = {'ot': 'BHSA', 'nt': 'NESTLE1904'}
csv.field_size_limit(1 << 30)

CONSONANT = re.compile(r'[א-ת]')
CANTILLATION = re.compile(r'[֑-ֽ֯׀׃-׆]')

POS = {'N': 'noun', 'V': 'verb', 'A': 'adjective', 'P': 'pronoun', 'R': 'preposition', 'C': 'conjunction',
       'D': 'adverb', 'T': 'particle', 'S': 'suffix'}
PERSON = {'first': '1', 'second': '2', 'third': '3'}
GENDER = {'masculine': 'm', 'feminine': 'f', 'common': 'c', 'both': 'c'}
NUMBER = {'singular': 'sg', 'plural': 'pl', 'dual': 'du'}
SUFFIX = {'1': '1', '2': '2', '3': '3'}


def consonants(s):
    return ''.join(CONSONANT.findall(s))


def plain(s):
    """The pointed form without cantillation, maqaf kept off: the lexicon's spelling of a word."""
    return CANTILLATION.sub('', s).replace('־', '').strip()


def suffix_words(code):
    """Sp3ms -> 'suffix 3ms'."""
    m = re.match(r'S[pdh]?([123])([mfcb])([spd])', code)
    if not m:
        return 'suffix'
    return f'suffix {m.group(1)}{ {"b": "c"}.get(m.group(2), m.group(2)) }{ {"s": "sg", "p": "pl", "d": "du"}[m.group(3)] }'


def morph_words(parts):
    """Macula's description of one BHSA word (its main part and any pronoun suffix) in plain words."""
    main, rest = parts[0], parts[1:]
    bits = [main['pos'] or POS.get(main['morph'][:1], '')]
    if main['type'] and main['pos'] in ('verb', 'particle', 'noun', 'pronoun'):
        bits.append(main['type'])
    if main['stem']:
        bits.append(main['stem'])
    pgn = (PERSON.get(main['person'], '') + GENDER.get(main['gender'], '') + NUMBER.get(main['number'], ''))
    if pgn:
        bits.append(pgn)
    if main['state'] == 'construct':
        bits.append('construct')
    for s in rest:
        bits.append('+ ' + suffix_words(s['morph']) + (f' "{s["english"] or s["gloss"]}"' if (s['english'] or s['gloss']) else ''))
    return ' '.join(b for b in bits if b)


def macula_by_verse():
    out = collections.defaultdict(list)
    with MACULA.open(encoding='utf-8') as handle:
        for r in csv.DictReader(handle, delimiter='\t'):
            i = r['xml:id']
            key = (int(i[1:3]), int(i[3:6]), int(i[6:9]))
            if r['morph'].startswith('S') and out[key]:
                out[key][-1].append(r)
            else:
                out[key].append([r])
    return out


def greek_by_verse():
    out = collections.defaultdict(list)
    with MACULA_GREEK.open(encoding='utf-8') as handle:
        for r in csv.DictReader(handle, delimiter='	'):
            i = r['xml:id']
            out[(int(i[1:3]), int(i[3:6]), int(i[6:9]))].append(r)
    return out


GREEK_PGN = {'first': '1', 'second': '2', 'third': '3'}


def greek_morph(r):
    """Macula Greek's description of one Nestle word in plain words: 'verb aorist active indicative 3sg'."""
    bits = [r['class'] or '']
    if r['type'] and r['class'] in ('noun', 'pron', 'det', 'adv', 'conj', 'ptcl'):
        bits.append(r['type'])
    for f in ('tense', 'voice', 'mood', 'case'):
        if r[f]:
            bits.append(r[f])
    pgn = (GREEK_PGN.get(r['person'], '') + GENDER.get(r['gender'], '') + NUMBER.get(r['number'], ''))
    if pgn:
        bits.append(pgn)
    if r['degree']:
        bits.append(r['degree'])
    return ' '.join(b for b in bits if b)


def join(bhsa_words, groups):
    """Macula groups per BHSA word by consonants: a BHSA word may hold several Macula words (a hyphenated name)."""
    out, g = [], 0
    letters = lambda grp: consonants(''.join(p['text'] for p in grp))  # noqa: E731
    for w in bhsa_words:
        want = consonants(w[3])
        if not want:
            # an elided article (inside בַּ/לַ/כַּ): Macula writes it as a word with no letters; take it here, or
            # it would be glued to the noun that follows and the noun would read as the article
            if g < len(groups) and not letters(groups[g]):
                out.append(groups[g])
                g += 1
            else:
                out.append(None)
            continue
        while g < len(groups) and not letters(groups[g]):
            g += 1  # a letterless Macula word BHSA does not have
        got, taken = '', []
        while g < len(groups) and len(got) < len(want):
            got += consonants(''.join(p['text'] for p in groups[g]))
            taken.append(groups[g])
            g += 1
        if got != want:
            return out + [None] * (len(bhsa_words) - len(out))  # lost the thread: no Macula for the rest
        out.append([p for grp in taken for p in grp])
    return out


# ------------------------------------------------------------------------------------------- Septuagint
# Swete's Greek against BHSA (TSK-2070): the Greek is the translation side, the Hebrew the original. No hand
# review exists for Swete, so the text's verses, words, stored links and verse frame are exported here (read-only,
# the export's own four COPY statements through the database container's psql) into <work>/export.

LEXICON_DIR = CORE / 'Resources' / 'Essenthos' / 'lexicon'
GREEK_STOP = {  # function words left out of the overlap measure (normalised, no accents)
    'και', 'δε', 'γαρ', 'ουν', 'αλλα', 'οτι', 'ινα', 'ωσ', 'ωσπερ', 'καθωσ', 'εαν', 'ει', 'μη', 'ου', 'ουκ', 'ουχ',
    'εν', 'εισ', 'εκ', 'εξ', 'απο', 'προσ', 'επι', 'δια', 'μετα', 'κατα', 'παρα', 'περι', 'υπερ', 'υπο', 'αυτοσ',
    'αυτου', 'αυτω', 'αυτον', 'αυτη', 'αυτησ', 'αυτην', 'αυτοι', 'αυτων', 'αυτοισ', 'αυτουσ', 'αυται', 'αυτασ',
    'ουτοσ', 'τουτο', 'ταυτα', 'τουτου', 'τουτω', 'τουτων', 'αυτο', 'εγω', 'μου', 'μοι', 'εμε', 'συ', 'σου', 'σοι',
    'σε', 'ημεισ', 'ημων', 'ημιν', 'υμεισ', 'υμων', 'υμιν', 'υμασ', 'ημασ', 'τουσ', 'ταισ', 'τοισ', 'των', 'τησ',
    'την', 'του', 'τον', 'τω', 'τη', 'ο', 'η', 'το', 'οι', 'αι', 'τα', 'οσ', 'ην', 'ησ', 'ον', 'ου', 'οσα', 'παντα',
    'πασ', 'πασα', 'παν', 'παντεσ', 'παντων', 'πασι', 'πασιν'}


def greek_norm(s):
    s = unicodedata.normalize('NFD', s.lower())
    s = ''.join(ch for ch in s if 'α' <= ch <= 'ω' or ch == 'ς')
    return s.replace('ς', 'σ')


def greek_stem(s):
    n = greek_norm(s)
    return n[:5] if len(n) > 5 else n


def export_grc(slug, folder):
    """The text's verses, words, links to BHSA and verse frame against BHSA, from the live database, read-only."""
    import types
    from export import psql, queries  # noqa: E402  (hand-review/export.py, already on the path)
    folder.mkdir(parents=True, exist_ok=True)
    for name, sql in queries(types.SimpleNamespace(slug=slug, targets=['BHSA'])).items():
        psql("SET statement_timeout = '600s';\n" + sql, out=folder / f'{name}.tsv')


def hebrew_entry(w, parts):
    """One BHSA word of a packet, as the Old Testament mode writes it (prepare.main), with its lexicon key."""
    eng = ' '.join((p['gloss'] or p['english']) for p in parts) if parts else ''
    morph = morph_words(parts) if parts else ''
    key = f'{plain(w[3]) or "[" + (w[4] or "elided") + "]"}|{morph}|{eng or w[4]}'
    return {'w': w[3], 'el': w[6], 'strong': w[5], 'gloss': w[4], 'mg': eng, 'morph': morph, 'key': key,
            'lxx': parts[0]['greek'] if parts else ''}


def main_grc(args):
    """
    Packets for Swete's canonical Old Testament books against BHSA, paired through the corpus's verse frame.

    A packet is a connected group of the frame: usually one Swete verse and one BHSA verse; where one Greek verse
    covers several Hebrew verses, or several Greek verses one Hebrew verse (Exodus 35-40, 3 Kingdoms), all of them
    together, Greek words and Hebrew words each numbered through the packet ("p") with their own verse and position
    ("v", "vp"). Left out and listed in unpaired.tsv: Swete verses with no BHSA verse in the frame (Esther's and
    Daniel's additions, Psalm 151), and the Septuagint's lettered additions (3 Kgdms 2:35a-o, 12:24a-z, Prov 24:22a-e,
    Job 42:17a-e …), which the corpus stores under their verse's number: the frame pairs them with that verse, but
    they have no counterpart in it. In a frame of one Greek verse to several Hebrew verses, a Hebrew verse that shares
    no content word with the Greek while another does, or under a third of the best one's (at least 3), is dropped
    and listed (Swete Jer 27:1 framed with both BHSA 27:1 and 50:1).
    """
    global MACULA, LEXICON_DIR
    if args.resources:  # a worktree has no corpus: read the main checkout's Resources (NOT-0173)
        MACULA = Path(args.resources) / 'MaculaHebrew' / 'tsv' / 'macula-hebrew.tsv'
        LEXICON_DIR = Path(args.resources) / 'Essenthos' / 'lexicon'
    work = Path(args.work)
    exp = work / 'export'
    if not (exp / 'frame.tsv').exists() or args.refresh:
        export_grc(args.septuagint, exp)
    corpus = Corpus(exp, args.septuagint)
    macula = macula_by_verse()
    el = json.loads((LEXICON_DIR / 'el.json').read_text(encoding='utf-8'))
    en = json.loads((LEXICON_DIR / 'en.json').read_text(encoding='utf-8'))

    def vkey(v):
        b, _, c, n, _ = corpus.verse[v]
        return b, c, int(n) if n.isdigit() else 0, v

    def label(v):
        b, abbr, c, n, _ = corpus.verse[v]
        return f'{abbr}.{c}.{n}'

    greek = sorted((v for v, x in corpus.verse.items() if x[4] == args.septuagint and x[0] <= 39), key=vkey)
    first, additions = {}, set()
    for v in sorted(greek):  # export ids follow the edition's order: 2:35 comes before 2:35a-o
        k = (corpus.verse[v][0], corpus.verse[v][2], corpus.verse[v][3])
        if k in first:
            additions.add(v)
        else:
            first[k] = v

    hebrew_cache = {}

    def hebrew(hv):
        if hv not in hebrew_cache:
            hb, _, hc, hn, _ = corpus.verse[hv]
            hwords = corpus.words[hv]
            mac = join(hwords, macula.get((hb, hc, int(hn)), []))
            hebrew_cache[hv] = [(w, hebrew_entry(w, parts)) for w, parts in zip(hwords, mac)]
        return hebrew_cache[hv]

    def support(gv, hv):
        """Content words of the Greek verse whose stem one of the Hebrew verse's Greek renderings shares."""
        stems = set()
        for _, h in hebrew(hv):
            for r in re.split(r'[/ ()]+', el.get(h['key'], '') + ' ' + (h['lxx'] or '')):
                n = greek_norm(r)
                if len(n) >= 3 and n not in GREEK_STOP:
                    stems.add(greek_stem(r))
        words = [greek_norm(w[3]) for w in corpus.words[gv]]
        content = [n for n in words if len(n) >= 3 and n not in GREEK_STOP]
        hit = sum(1 for n in content if (n[:5] if len(n) > 5 else n) in stems)
        return hit, len(content)

    unpaired = []
    frame = {}
    for v in greek:
        if v in additions:
            main_v = first[(corpus.verse[v][0], corpus.verse[v][2], corpus.verse[v][3])]
            unpaired.append((label(v), corpus.address(v), 'addition', f'a lettered addition stored under {label(main_v)}',
                             len(corpus.words[v])))
            continue
        targets = sorted(corpus.frame.get(v, set()), key=vkey)
        if not targets:
            unpaired.append((label(v), corpus.address(v), 'no-frame', 'no BHSA verse in the frame', len(corpus.words[v])))
            continue
        if len(targets) > 1:
            sup = {hv: support(v, hv)[0] for hv in targets}
            best = max(sup.values())
            if best > 0:
                for hv in [t for t in targets if sup[t] == 0 or (best >= 3 and sup[t] * 3 < best)]:
                    targets.remove(hv)
                    unpaired.append((label(v), corpus.address(v), 'dropped-target',
                                     f'BHSA {corpus.address(hv)} shares {sup[hv]} content words, another {best} (kept: '
                                     f'{", ".join(corpus.address(t) for t in targets)})', 0))
        frame[v] = targets

    # connected groups of the frame
    by_hebrew = collections.defaultdict(set)
    for v, ts in frame.items():
        for hv in ts:
            by_hebrew[hv].add(v)
    seen, groups = set(), []
    for v in greek:
        if v not in frame or v in seen:
            continue
        gs, hs, todo = set(), set(), [v]
        while todo:
            x = todo.pop()
            if x in gs:
                continue
            gs.add(x)
            for hv in frame[x]:
                hs.add(hv)
                todo.extend(by_hebrew[hv] - gs)
        seen |= gs
        groups.append((sorted(gs, key=vkey), sorted(hs, key=vkey)))

    forms, per_book, low = {}, collections.OrderedDict(), []
    missing_el = missing_en = n_heb = 0
    with (work / 'verses.jsonl').open('w', encoding='utf-8') as out:
        for gs, hs in groups:
            heb, uk = [], []
            for hv in hs:
                for w, h in hebrew(hv):
                    forms.setdefault(h['key'], {'form': plain(w[3]), 'elided': w[6], 'morph': h['morph'],
                                                'gloss': h['mg'] or w[4], 'strong': w[5], 'lxx': h['lxx'], 'count': 0})
                    forms[h['key']]['count'] += 1
                    n_heb += 1
                    missing_el += (not w[6]) and h['key'] not in el
                    missing_en += (not w[6]) and h['key'] not in en
                    heb.append({'p': len(heb) + 1, 'v': corpus.address(hv), 'vp': w[2],
                                **{k: h[k] for k in ('w', 'el', 'strong', 'gloss', 'mg', 'morph', 'key')}})
            for gv in gs:
                for w in corpus.words[gv]:
                    uk.append({'p': len(uk) + 1, 'w': w[3], 'v': corpus.address(gv), 'vp': w[2]})
            hit = tot = 0
            for gv in gs:
                for hv in frame[gv]:
                    a, b = support(gv, hv)
                    hit, tot = hit + a, tot + b
            packet = {'id': label(gs[0]), 'addr': corpus.address(gs[0]), 'heb_addr': corpus.address(hs[0]),
                      'heb': heb, 'uk': uk, 'support': round(hit / tot, 3) if tot else None}
            if len(gs) > 1 or len(hs) > 1:
                packet['addrs'] = [corpus.address(x) for x in gs]
                packet['heb_addrs'] = [corpus.address(x) for x in hs]
            out.write(json.dumps(packet, ensure_ascii=False) + '\n')
            book = corpus.verse[gs[0]][1]
            s = per_book.setdefault(book, {'packets': 0, 'greek_verses': 0, 'hebrew_verses': 0, 'greek_words': 0,
                                           'hebrew_words': 0, 'multi': 0})
            s['packets'] += 1
            s['greek_verses'] += len(gs)
            s['hebrew_verses'] += len(hs)
            s['greek_words'] += len(uk)
            s['hebrew_words'] += len(heb)
            s['multi'] += len(gs) > 1 or len(hs) > 1
            if tot >= 4 and hit / tot < 0.15:
                low.append((packet['id'], packet['heb_addr'], f'{hit}/{tot}', ' '.join(u['w'] for u in uk[:12])))

    for u in unpaired:
        s = per_book.setdefault(u[0].rsplit('.', 2)[0], {'packets': 0, 'greek_verses': 0, 'hebrew_verses': 0,
                                                          'greek_words': 0, 'hebrew_words': 0, 'multi': 0})
        s.setdefault('unpaired_verses', 0)
        s.setdefault('unpaired_words', 0)
        if u[2] != 'dropped-target':
            s['unpaired_verses'] += 1
            s['unpaired_words'] += u[4]
    paired_hebrew = {hv for _, hs in groups for hv in hs}
    hebrew_alone = sorted((v for v, x in corpus.verse.items() if x[4] == 'BHSA' and v not in paired_hebrew), key=vkey)
    (work / 'forms.json').write_text(json.dumps(forms, ensure_ascii=False, indent=0), encoding='utf-8')
    keys = set(forms)
    (work / 'lexicon.json').write_text(json.dumps({k: el[k] for k in sorted(keys) if k in el}, ensure_ascii=False,
                                                  indent=0), encoding='utf-8')
    (work / 'lexicon-en.json').write_text(json.dumps({k: en[k] for k in sorted(keys) if k in en},
                                                     ensure_ascii=False, indent=0), encoding='utf-8')
    with (work / 'unpaired.tsv').open('w', encoding='utf-8') as f:
        f.write('verse\taddress\tkind\twhy\tgreek_words\n')
        for u in unpaired:
            f.write('\t'.join(map(str, u)) + '\n')
        for hv in hebrew_alone:
            f.write(f'BHSA {label(hv)}\t{corpus.address(hv)}\thebrew-alone\tno Swete verse in the frame\t0\n')
    with (work / 'low-support.tsv').open('w', encoding='utf-8') as f:
        f.write('packet\thebrew\tshared/content\tgreek\n')
        for row in low:
            f.write('\t'.join(row) + '\n')
    (work / 'counts.json').write_text(json.dumps(per_book, ensure_ascii=False, indent=1), encoding='utf-8')
    tot = {k: sum(s.get(k, 0) for s in per_book.values()) for k in
           ('packets', 'greek_verses', 'hebrew_verses', 'greek_words', 'hebrew_words', 'multi', 'unpaired_verses',
            'unpaired_words')}
    print(f'{tot["packets"]} packets ({tot["multi"]} of several verses): {tot["greek_verses"]} Greek verses, '
          f'{tot["greek_words"]} Greek words; {tot["hebrew_verses"]} BHSA verses, {tot["hebrew_words"]} Hebrew words')
    print(f'unpaired: {tot["unpaired_verses"]} Greek verses ({tot["unpaired_words"]} words); '
          f'{sum(1 for u in unpaired if u[2] == "dropped-target")} frame targets dropped; '
          f'{len(hebrew_alone)} BHSA verses with no Swete verse; {len(low)} packets with low shared content')
    print(f'{len(forms)} distinct Hebrew forms; lexicon missing for {missing_el} (el) and {missing_en} (en) of '
          f'{n_heb} Hebrew words')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--text', default='UBIO')
    ap.add_argument('--work', required=True)
    ap.add_argument('--testament', choices=('ot', 'nt'), default='ot')
    ap.add_argument('--supplied', default='', help='a file of word ids the edition marks as supplied (KJV italics)')
    ap.add_argument('--septuagint', default='', help='a Greek Old Testament (SWETE) against BHSA: see main_grc')
    ap.add_argument('--refresh', action='store_true', help='--septuagint: export again even when <work>/export exists')
    ap.add_argument('--resources', default='', help="the main checkout's Resources (from a worktree, NOT-0173)")
    args = ap.parse_args()
    global MACULA_GREEK
    if args.resources:
        MACULA_GREEK = Path(args.resources) / 'Macula' / 'tsv' / 'macula-greek-Nestle1904.tsv'
    if args.septuagint:
        return main_grc(args)
    nt = args.testament == 'nt'
    global MACULA
    if args.resources:
        MACULA = Path(args.resources) / 'MaculaHebrew' / 'tsv' / 'macula-hebrew.tsv'
    supplied = {int(x) for x in Path(args.supplied).read_text().split()} if args.supplied else set()
    work = Path(args.work)
    work.mkdir(parents=True, exist_ok=True)
    folder = HAND / args.text
    corpus = Corpus(folder / 'run' / 'export', args.text)
    macula = greek_by_verse() if nt else macula_by_verse()

    addr_word = {corpus.word_address(wid): wid for wid in corpus.word}
    verdict, refused, accepted = {}, set(), set()
    for path in sorted((folder / 'results').glob('*.tsv')):
        for kind, frm, to, relation, reason in (r[:5] for r in read_result(path)):
            if kind in ('ok', 'fixed', 'unsure'):
                verdict[frm] = kind
            elif kind == 'refuse':
                refused.add((frm, to))
            elif kind == 'accept':
                for f in frm.split(','):
                    for t in to.split(','):
                        accepted.add((f.strip(), t.strip()))

    links_of = collections.defaultdict(set)
    for lid, (meta, f, t) in corpus.links.items():
        if meta[0] != ORIGINAL[args.testament]:
            continue
        for a in f:
            for b in t:
                links_of[corpus.word[a][1]].add((corpus.word_address(a), corpus.word_address(b)))
    for frm, to in accepted:
        if frm in addr_word:
            links_of[corpus.word[addr_word[frm]][1]].add((frm, to))

    forms = {}
    n = 0
    with (work / 'verses.jsonl').open('w', encoding='utf-8') as out:
        for vid in sorted(corpus.verse, key=lambda v: (corpus.verse[v][0], corpus.verse[v][2], int(corpus.verse[v][3]) if corpus.verse[v][3].isdigit() else 0)):
            book, abbr, chapter, number, slug = corpus.verse[vid]
            if slug != args.text or (book >= 40) != nt:
                continue
            frame = corpus.frame.get(vid, set())
            if len(frame) != 1:
                continue
            hv = next(iter(frame))
            hb, _, hc, hn, _ = corpus.verse[hv]
            hwords = corpus.words[hv]
            if nt:
                rows = macula.get((hb, hc, int(hn) if hn.isdigit() else -1), [])
                mac = [[r] for r in rows] if len(rows) == len(hwords) else [None] * len(hwords)
            else:
                mac = join(hwords, macula.get((hb, hc, int(hn)), []))
            heb = []
            for w, parts in zip(hwords, mac):
                if nt:
                    r = parts[0] if parts else None
                    eng = (r['gloss'] or r['english']) if r else ''
                    lxx = ''
                    morph = greek_morph(r) if r else ''
                    form = r['normalized'] if r else w[3]
                    key = f'{form}|{morph}|{eng or w[4]}'
                    forms.setdefault(key, {'form': form, 'elided': False, 'morph': morph, 'gloss': eng or w[4],
                                           'strong': w[5], 'lemma': r['lemma'] if r else '', 'lxx': '', 'count': 0})
                else:
                    eng = ' '.join((p['gloss'] or p['english']) for p in parts) if parts else ''
                    lxx = parts[0]['greek'] if parts else ''
                    morph = morph_words(parts) if parts else ''
                    key = f'{plain(w[3]) or "[" + (w[4] or "elided") + "]"}|{morph}|{eng or w[4]}'
                    forms.setdefault(key, {'form': plain(w[3]), 'elided': w[6], 'morph': morph, 'gloss': eng or w[4],
                                           'strong': w[5], 'lxx': lxx, 'count': 0})
                forms[key]['count'] += 1
                heb.append({'p': w[2], 'w': w[3], 'el': w[6], 'strong': w[5], 'gloss': w[4], 'mg': eng,
                            'morph': morph, 'key': key})
            uk = [{'p': w[2], 'w': w[3], **({'s': True} if w[0] in supplied else {})} for w in corpus.words[vid]]
            vaddr = corpus.address(vid)
            packet = {'id': f'{abbr}.{chapter}.{number}', 'addr': vaddr, 'heb_addr': corpus.address(hv),
                      'heb': heb, 'uk': uk, 'verdict': verdict.get(vaddr)}
            if packet['verdict'] in ('ok', 'fixed'):
                gold = set()
                for frm, to in links_of.get(vid, set()):
                    if (frm, to) in refused:
                        continue
                    gold.add((int(frm.rsplit('.', 1)[1]), to))
                packet['gold'] = sorted([u, int(t.rsplit('.', 1)[1])] for u, t in gold
                                        if t.rsplit('.', 1)[0] == packet['heb_addr'])
            out.write(json.dumps(packet, ensure_ascii=False) + '\n')
            n += 1
    (work / 'forms.json').write_text(json.dumps(forms, ensure_ascii=False, indent=0), encoding='utf-8')
    print(f'{n} verse packets, {len(forms)} distinct Hebrew forms, {len(verdict)} verses with a Codex verdict')


if __name__ == '__main__':
    main()

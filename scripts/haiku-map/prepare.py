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


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--text', default='UBIO')
    ap.add_argument('--work', required=True)
    ap.add_argument('--testament', choices=('ot', 'nt'), default='ot')
    ap.add_argument('--supplied', default='', help='a file of word ids the edition marks as supplied (KJV italics)')
    args = ap.parse_args()
    nt = args.testament == 'nt'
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

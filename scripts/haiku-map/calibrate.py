"""Calibrate every word-link method against the gold and merge them into one decision per translation word (PLN-2065).

    python calibrate.py --text UBIO --testament ot --work <packets> --run-file <run-x.json> --out <folder>

For each translation word the candidates are the original words that any method links it to: Haiku (with its
confidence 1-3) and each stored method of the export (aligner by its confidence band, stated-by-source, rule-based,
lexical, strong-number). A candidate pair's signature is (Haiku's say on it, the stored methods that hold it, function
or content word). How often each signature is right is measured on the gold verses, shrunk towards its coarser parent
signature where the gold holds few of it; that rate is the pair's probability. A pair is accepted at p >= 0.5 (--accept); a word
with none accepted is decided unlinked, with the measured rate that such a word is truly unlinked. A manual link
(Codex ruling or the owner's) is taken as it stands and alone: it is not calibrated, it is the reference.

Two-fold cross-validation on the gold verses gives the honest figures (calibration.json): the tables are measured on
one half and the decisions scored on the other. The final tables use all the gold."""
import argparse
import collections
import hashlib
import json
import sys
from pathlib import Path

CORE = Path(__file__).resolve().parents[2]
sys.path.insert(0, str(Path(__file__).resolve().parent))
import hm  # noqa: E402

FUNCTION_POS = {'preposition', 'particle', 'conjunction', 'det', 'conj', 'prep', 'ptcl', '?'}
ORIGINAL = {'ot': 'BHSA', 'nt': 'NESTLE1904'}
SHRINK = 12          # pseudo-counts drawn from the parent signature
ACCEPT = 0.5


def band(conf):
    c = float(conf or 0)
    return 'A9' if c >= 0.8 else 'A7' if c >= 0.6 else 'A5' if c >= 0.4 else 'A2'


def tag(method, conf):
    return {'aligner': None, 'stated-by-source': 'S', 'rule-based': 'R', 'lexical': 'L',
            'strong-number': 'N', 'manual': 'M'}.get(method, method[:3]) or band(conf)


METHOD_TAG = {'stated': 'S', 'possessive': 'P', 'names': 'E', 'lexical': 'L', 'strong': 'G', 'evidentia': 'V'}
NOT_METHODS = {'final', 'hashes', 'report', 'statuses', 'verses'}


def stored_links(pair, methods_dir):
    """Every method file of the pair before the merge (essx convert'ed to <methods_dir>/<pair>-<method>.tsv):
    {translation verse address: {word position: {(original verse address, position): set of tags}}}.

    These are the rows the methods propose, before the rulings and the competition of the merge: a link the hand
    review refused is still here, which is what measuring a method needs. The composed aligner gets its
    confidence band as its tag."""
    out = collections.defaultdict(lambda: collections.defaultdict(lambda: collections.defaultdict(set)))
    for path in sorted(Path(methods_dir).glob(f'{pair}-*.tsv')):
        method = path.stem[len(pair) + 1:]
        if method in NOT_METHODS:
            continue
        with open(path, encoding='utf-8') as f:
            for line in f:
                if line.startswith('#') or line.startswith('from\t'):
                    continue
                c = line.rstrip('\n').split('\t')
                tg = band(c[4]) if method == 'composed' else METHOD_TAG.get(method, method[:3])
                froms, tos = c[0].split(), c[1].split()    # a link of several words names them space-separated
                for f_ in froms:
                    fa, fp = f_.rsplit('.', 1)
                    for t_ in tos:          # a stated absence (no counterpart) names no original word
                        ta, tp = t_.rsplit('.', 1)
                        out[fa][int(fp)][(ta, int(tp))].add(tg)
    return out


def rulings(pair):
    """The hand rulings of the pair: accepted shapes {translation verse: {word: {(addr, pos)}}} with who made them,
    and refused pairs (never a link). The owner's own rulings say "(owner-approved)" in their reason."""
    path = CORE / 'Resources' / 'Essenthos' / 'mapping' / pair / 'rulings.tsv'
    accepted = collections.defaultdict(lambda: collections.defaultdict(set))
    who = collections.defaultdict(lambda: collections.defaultdict(set))
    refused = set()
    if not path.exists():
        return accepted, who, refused
    for line in path.read_text(encoding='utf-8').splitlines():
        c = line.split('\t')
        if line.startswith('#') or c[0] not in ('accept', 'refuse') or not c[1]:
            continue
        froms = c[1].replace(',', ' ').split()     # several words: space-separated (commas in older lines)
        tos = c[2].replace(',', ' ').split()
        if c[0] == 'refuse':
            for f in froms:
                for t in tos:
                    refused.add((f, t))
            continue
        maker = 'owner' if 'owner-approved' in c[5] else 'codex' if 'Codex' in c[5] else 'project'
        for f in froms:
            fa, fp = f.rsplit('.', 1)
            for t in tos:
                ta, tp = t.rsplit('.', 1)
                accepted[fa][int(fp)].add((ta, int(tp)))
            who[fa][int(fp)].add(maker)
    return accepted, who, refused


def haiku_answers(path):
    out = {}
    for vid, ans in json.loads(Path(path).read_text(encoding='utf-8')).items():
        try:
            m = json.loads(ans)['m'] if isinstance(ans, str) else ans['m']
        except Exception:
            continue
        out[vid] = {x['u']: (set(x['h']), x['c']) for x in m}
    return out


def with_case(v, stored):
    """Guide linking-conventions L20 and rule 15 of the map: a translation noun whose case renders a preposition
    goes on the preposition and its noun («Сифові» = לְ + שֵׁת). The Codex gold of a verse sometimes holds only the
    preposition for such a word (the noun's own link was stated elsewhere and not repeated); a word whose gold is one
    bare preposition, while a method links it to the noun right after, gets that noun added."""
    heb = {h['p']: h for h in v['heb']}
    gold = collections.defaultdict(set)
    for u, h in v['gold']:
        gold[u].add(h)
    st = stored.get(v['addr'], {})
    for u, hs in list(gold.items()):
        if len(hs) != 1:
            continue
        h = next(iter(hs))
        if not (heb[h]['morph'] or '').startswith('preposition'):
            continue
        nxt = h + 1
        while nxt in heb and heb[nxt]['el']:
            nxt += 1
        if nxt in heb and (heb[nxt]['morph'] or '').startswith('noun') and                 (v['heb_addr'], nxt) in st.get(u, {}) and not any(nxt in g for g in gold.values()):
            gold[u].add(nxt)
    v['gold'] = sorted([u, h] for u, hs in gold.items() for h in hs)
    return v


def records(verses, stored, haiku, ruled=None):
    """One record per translation word: its candidates with their signatures, and the gold when the verse has it.
    With ruled (rulings()), an accepted ruling is the word's manual decision and a refused pair is no candidate."""
    accepted, who, refused = ruled or ({}, {}, set())
    for v in verses:
        heb = {h['p']: h for h in v['heb']}
        # a packet of several verses (prepare.py --septuagint) numbers its words through the packet and keeps each
        # word's own verse and position ("v", "vp"); a packet of one verse has neither and its numbers are positions
        where = {p: (h.get('v', v['heb_addr']), h.get('vp', p)) for p, h in heb.items()}
        at = {a: p for p, a in where.items()}
        hverses = {a for a, _ in where.values()}
        func = {p: h['el'] or (h['morph'] or '?').split(' ')[0] in FUNCTION_POS or h['strong'] in hm.FUNCTION
                for p, h in heb.items()}
        ans = haiku.get(v['id'])
        gold = None
        if v.get('gold') is not None:
            gold = collections.defaultdict(set)
            for u, h in v['gold']:
                gold[u].add(h)
        for u in v['uk']:
            p = u['p']
            uaddr, up = u.get('v', v['addr']), u.get('vp', p)
            hset, hc = ans.get(p, (set(), 0)) if ans else (None, 0)
            by = stored.get(uaddr, {}).get(up, {})
            acc = accepted.get(uaddr, {}).get(up)
            manual = {at[a] for a in acc if a in at} if acc else set()
            makers = sorted(who.get(uaddr, {}).get(up, ())) if acc else []
            outside = any(addr not in hverses for addr, _ in by)
            me = f"{uaddr}.{up}"
            cand = {}
            for a, tg in by.items():
                if a in at and (me, f'{a[0]}.{a[1]}') not in refused:
                    cand.setdefault(at[a], set()).update(tg)
            for pos in hset or ():
                if pos in heb and (me, f"{where[pos][0]}.{where[pos][1]}") not in refused:
                    cand.setdefault(pos, set())
            pairs = {}
            for pos, tg in cand.items():
                if hset is None:
                    hk = 'n'                                    # Haiku has no answer for the verse
                elif pos in hset:
                    hk = str(hc)
                else:
                    hk = 'x' if hset else 'e'                   # Haiku linked the word elsewhere / left it empty
                pairs[pos] = (hk, ''.join(sorted(tg)), 'f' if func[pos] else 'c')
            word_sig = ('e' + str(hc) if hset is not None and not hset else 'l' if hset else 'n',
                        'st' if by else '-', 's' if u.get('s') else '-')
            yield {'vid': v['id'], 'addr': v['addr'], 'oaddr': v['heb_addr'], 'u': p, 'w': u['w'], 'from': me,
                   'to': {pos: f'{a}.{q}' for pos, (a, q) in where.items()},
                   'pairs': pairs, 'manual': manual if acc else None, 'makers': makers, 'outside': outside,
                   'wsig': word_sig,
                   'gold': None if gold is None or p in v.get('unsure', ()) else gold.get(p, set())}


def parents(sig):
    hk, st, cls = sig
    has = 'S' if st else ''
    return [sig, (hk, st, '*'), (hk, has, cls), (hk, has, '*'), (hk, '*', '*')]


class Table:
    def __init__(self):
        self.n = collections.Counter()
        self.ok = collections.Counter()

    def add(self, sig, right):
        for s in parents(sig):
            self.n[s] += 1
            self.ok[s] += right

    def p(self, sig, prior=0.5):
        chain = parents(sig)[::-1]
        p = prior
        for s in chain:
            p = (self.ok[s] + SHRINK * p) / (self.n[s] + SHRINK)
        return p


def measure(recs):
    pair, word = Table(), Table()
    for r in recs:
        if r['gold'] is None or r['manual'] is not None:
            continue
        for pos, sig in r['pairs'].items():
            pair.add(sig, pos in r['gold'])
        wsig = r['wsig'] + ('*',)
        word.add(wsig[:3], not r['gold'])
    return pair, word


def decide(r, pair, word):
    if r['manual'] is not None:
        return sorted(r['manual']), 1.0, 'manual-' + '+'.join(r['makers']), []
    scored = {pos: pair.p(sig) for pos, sig in r['pairs'].items()}
    acc = sorted(pos for pos, p in scored.items() if p >= ACCEPT)
    rejected = sorted((round(p, 3), pos) for pos, p in scored.items() if p < ACCEPT)
    if acc:
        prob = min(scored[x] for x in acc)
        return acc, prob, 'model', rejected
    return [], word.p(r['wsig']), 'unlinked', rejected


def score(recs, pair, word):
    c = collections.Counter()
    bins = collections.defaultdict(lambda: [0, 0])
    for r in recs:
        if r['gold'] is None or r['manual'] is not None:
            continue
        got, prob, how, _ = decide(r, pair, word)
        got = set(got)
        c['tp'] += len(got & r['gold']); c['fp'] += len(got - r['gold']); c['fn'] += len(r['gold'] - got)
        c['words'] += 1; c['exact'] += got == r['gold']
        b = min(9, int(prob * 10))
        bins[b][0] += 1; bins[b][1] += got == r['gold']
        hk = {pos for pos, s in r['pairs'].items() if s[0] in '123'}
        c['h_tp'] += len(hk & r['gold']); c['h_fp'] += len(hk - r['gold']); c['h_fn'] += len(r['gold'] - hk)
        stp = {pos for pos, s in r['pairs'].items() if s[1]}
        c['s_tp'] += len(stp & r['gold']); c['s_fp'] += len(stp - r['gold']); c['s_fn'] += len(r['gold'] - stp)
    return c, bins


def prf(tp, fp, fn):
    return {'P': round(tp / max(1, tp + fp), 4), 'R': round(tp / max(1, tp + fn), 4),
            'F1': round(2 * tp / max(1, 2 * tp + fp + fn), 4)}


def fold(vid):
    return int(hashlib.sha256(vid.encode()).hexdigest(), 16) % 2


def main():
    global ACCEPT
    ap = argparse.ArgumentParser()
    ap.add_argument('--text', required=True)
    ap.add_argument('--testament', choices=('ot', 'nt'), required=True)
    ap.add_argument('--work', required=True, type=Path)
    ap.add_argument('--run-file', required=True, type=Path)
    ap.add_argument('--out', required=True, type=Path)
    ap.add_argument('--methods', required=True, type=Path, help='the method files of the pair as TSV (essx convert)')
    ap.add_argument('--links', type=Path, help='write the model links for Forge (model-links/<pair>.tsv)')
    ap.add_argument('--note', default='', help='the source text of every model link: model, run, calibration')
    ap.add_argument('--gold', type=Path, help='a gold of its own: {verse id: [[u, h], ...]} (replaces the packets\')')
    ap.add_argument('--accept', type=float, default=ACCEPT,
                    help='the calibrated probability a pair needs to be accepted; raise it for a pair whose merge '
                         'stays under the precision bar at 0.5')
    a = ap.parse_args()
    ACCEPT = a.accept
    hm.NT = a.testament == 'nt'
    verses = [hm.with_lamed(v) if v.get('gold') is not None and not hm.NT else v for v in hm.load(a.work)]
    if a.gold:
        g = json.loads(a.gold.read_text(encoding='utf-8'))
        for v in verses:
            entry = g.get(v['id'])   # a hand gold sheet: {"pairs": [[u, h], ...], "unsure": [u, ...]}
            v['gold'] = entry['pairs'] if entry else None
            v['unsure'] = set(entry.get('unsure', ())) if entry else set()
    pair_name = f'{a.text}-{ORIGINAL[a.testament]}'
    stored = stored_links(pair_name, a.methods)
    haiku = haiku_answers(a.run_file)
    recs = list(records(verses, stored, haiku, rulings(pair_name)))
    gold_verses = [v for v in verses if v.get('gold') is not None]
    if not a.gold and not hm.NT:
        before = sum(len(v['gold']) for v in gold_verses)
        gold_verses = [with_case(v, stored) for v in gold_verses]
        print(f'gold: {sum(len(v["gold"]) for v in gold_verses) - before} noun links added after a bare preposition (L20)')
    gold_recs = list(records(gold_verses, stored, haiku))
    print(f'{len(recs)} words; {len(gold_recs)} on gold verses')

    cv = collections.Counter()
    cbins = collections.defaultdict(lambda: [0, 0])
    for k in (0, 1):
        pair, word = measure([r for r in gold_recs if fold(r['vid']) != k])
        c, bins = score([r for r in gold_recs if fold(r['vid']) == k], pair, word)
        cv.update(c)
        for b, (n, ok) in bins.items():
            cbins[b][0] += n; cbins[b][1] += ok
    report = {
        'words': len(recs), 'gold_words': cv['words'], 'accept': ACCEPT,
        'merged': prf(cv['tp'], cv['fp'], cv['fn']), 'merged_exact_words': round(cv['exact'] / max(1, cv['words']), 4),
        'haiku_alone': prf(cv['h_tp'], cv['h_fp'], cv['h_fn']), 'stored_union': prf(cv['s_tp'], cv['s_fp'], cv['s_fn']),
        'calibration': {f'{b / 10:.1f}-{(b + 1) / 10:.1f}': {'words': n, 'exact': round(ok / n, 3)}
                        for b, (n, ok) in sorted(cbins.items())},
    }
    pair, word = measure(gold_recs)
    report['pair_table'] = {'|'.join(s): {'n': pair.n[s], 'right': round(pair.ok[s] / pair.n[s], 3)}
                            for s in sorted(pair.n, key=lambda s: -pair.n[s]) if pair.n[s] >= 30 and '*' not in s}
    report['unlinked_table'] = {'|'.join(s): {'n': word.n[s], 'truly_unlinked': round(word.ok[s] / word.n[s], 3)}
                                for s in sorted(word.n, key=lambda s: -word.n[s]) if '*' not in s}

    a.out.mkdir(parents=True, exist_ok=True)
    counts = collections.Counter()
    links = []
    with open(a.out / 'decisions.tsv', 'w', encoding='utf-8', newline='\n') as f:
        f.write('verse\taddr\tword\tform\toriginal\ttargets\tp\thow\tsignatures\trejected\n')
        for r in recs:
            got, prob, how, rejected = decide(r, pair, word)
            counts[how] += 1
            if how == 'model':
                links += [(r['from'], r['to'][h], prob if len(got) == 1 else pair.p(r['pairs'][h])) for h in got]
            counts[how, 'low'] += prob < 0.8
            sigs = ';'.join(f'{pos}:{"|".join(s)}' for pos, s in sorted(r['pairs'].items()))
            f.write(f"{r['vid']}\t{r['addr']}\t{r['u']}\t{r['w']}\t{r['oaddr']}\t{','.join(map(str, got))}\t"
                    f"{prob:.3f}\t{how}\t{sigs}\t{','.join(f'{pos}:{p}' for p, pos in rejected)}\n")
    report['decided'] = {k if isinstance(k, str) else '/'.join(k): v for k, v in counts.items()}
    if a.links:
        a.links.parent.mkdir(parents=True, exist_ok=True)
        head = [f'# product    Essenthos/model-links/{a.links.stem}.tsv',
                '# producer   scripts/haiku-map/calibrate.py (kept: written by hand, never by the build)',
                f'# note       {len(links)} links; merged F1 {report["merged"]["F1"]} on the gold verses by two-fold '
                f'cross-validation (Haiku alone {report["haiku_alone"]["F1"]}); PLN-2065',
                'from\tto\tconfidence\tsource']
        body = [f'{fr}\t{to}\t{p:.4f}\t{a.note}' for fr, to, p in links]
        a.links.write_text('\n'.join(head + body) + '\n', encoding='utf-8', newline='\n')
        print(f'{len(links)} model links written to {a.links}')
    (a.out / 'calibration.json').write_text(json.dumps(report, ensure_ascii=False, indent=1), encoding='utf-8')
    print(json.dumps({k: report[k] for k in ('merged', 'merged_exact_words', 'haiku_alone', 'stored_union',
                                             'calibration', 'decided')}, ensure_ascii=False, indent=1))


if __name__ == '__main__':
    main()

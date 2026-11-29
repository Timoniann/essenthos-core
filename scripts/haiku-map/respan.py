"""Read again, with the model, the verses a frame fix now puts at more than one original verse, and splice the answers
into the pair's model links (PRB-2076, PRB-2095).

A full run maps only verses whose frame is one original verse (prepare.py), so a verse that holds words of the next or
the previous original verse was read against its own verse alone, and those words stayed unlinked or were linked to a
wrong word there. After the frame is fixed (versification/supplements.tsv), such a verse is read against all the
original verses it now stands at, and only its words the new reading puts across the boundary take new rows; the
neighbouring translation verse (the one numbered as the other original verse) is assumed to be numbered as that verse.

  respan.py packets --work <run work> --verses <file> --out <new work>
      <file>: one line per translation verse, its own address and the original verses it stands at, in order,
      tab-separated ("40.4:3<TAB>40.4:3 40.4:4"). Each packet is the verse's own packet with the original words of every
      verse, numbered through the packet; each word keeps its verse and position ("v", "vp"), as prepare.py --septuagint
      does, so calibrate.py places them. The examples' packets are copied unchanged, with lexicon.json and forms.json.
      Then: hm.py map --work <new work> --pilot all ..., with the flags of the full run.

  respan.py splice --text T --testament nt --work <run work> --run-file <run> --gold <gold> --methods <methods>
                   --new-work <new work> --new-run <new run> --links <links.tsv> --note <source> --out <links.tsv>
      Measures calibrate.py's tables exactly as the full run did (its packets, answers, gold and method files), so every
      other verse keeps its rows and probabilities; decides the new packets' words with those tables; and writes the
      links file with the rows of those verses replaced. It first decides the same verses from their old packets and old
      answers and stops unless that gives back the file's rows: the tables are the full run's only when it does
      (--tolerance lets the probabilities drift that far, where the method files had to be made again).
"""
import argparse
import collections
import json
import shutil
import sys
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
import calibrate  # noqa: E402
import hm  # noqa: E402


def packets(a):
    plan = []
    for line in a.verses.read_text(encoding='utf-8').splitlines():
        if line.strip() and not line.startswith('#'):
            own, originals = line.split('\t')
            plan.append((own, originals.split()))
    verses = hm.load(a.work)
    by_addr = {v['addr']: v for v in verses}
    by_original = collections.defaultdict(list)
    for v in verses:
        by_original[v['heb_addr']].append(v)
    examples = set(hm.EXAMPLES_NT) | set(hm.EXAMPLES)
    a.out.mkdir(parents=True, exist_ok=True)
    out = [v for v in verses if v['id'] in examples]
    for own, originals in plan:
        v = dict(by_addr[own])
        heb = []
        for addr in originals:
            sources = by_original.get(addr, [])
            if len(sources) != 1:
                raise SystemExit(f'{own}: the original verse {addr} is the frame of {len(sources)} packets, not one')
            for h in sources[0]['heb']:
                heb.append({**h, 'p': len(heb) + 1, 'v': addr, 'vp': h['p']})
        v.update(heb=heb, heb_addr=originals[0])
        for k in ('gold', 'verdict', 'unsure'):
            v.pop(k, None)
        out.append(v)
    with (a.out / 'verses.jsonl').open('w', encoding='utf-8', newline='\n') as f:
        for v in out:
            f.write(json.dumps(v, ensure_ascii=False) + '\n')
    for name in ('lexicon.json', 'forms.json'):
        shutil.copyfile(a.work / name, a.out / name)
    print(f'{len(plan)} packets, {len(out) - len(plan)} examples written to {a.out}')


def link_rows(recs, pair, word):
    rows = []
    for r in recs:
        got, prob, how, _ = calibrate.decide(r, pair, word)
        if how == 'model':
            rows += [(r['from'], r['to'][h], prob if len(got) == 1 else pair.p(r['pairs'][h])) for h in got]
    return rows


def splice(a):
    calibrate.ACCEPT = a.accept
    hm.NT = a.testament == 'nt'
    if hm.NT:
        hm.EXAMPLES[:] = hm.EXAMPLES_NT
    pair_name = f'{a.text}-{calibrate.ORIGINAL[a.testament]}'
    verses = [hm.with_lamed(v) if v.get('gold') is not None and not hm.NT else v for v in hm.load(a.work)]
    g = json.loads(a.gold.read_text(encoding='utf-8'))
    for v in verses:
        entry = g.get(v['id'])
        v['gold'] = entry['pairs'] if entry else None
        v['unsure'] = set(entry.get('unsure', ())) if entry else set()
    stored = calibrate.stored_links(pair_name, a.methods)
    haiku = calibrate.haiku_answers(a.run_file)
    ruled = calibrate.rulings(pair_name)
    pair, word = calibrate.measure(list(calibrate.records([v for v in verses if v.get('gold') is not None], stored, haiku)))

    new = [v for v in hm.load(a.new_work) if v['id'] not in hm.EXAMPLES]
    moved = {v['addr'] for v in new}
    head, body = [], []
    for line in a.links.read_text(encoding='utf-8').splitlines():
        (head if line.startswith('#') or line.startswith('from\t') else body).append(line)
    rows = [line.split('\t') for line in body]

    def verse_of(word_key):
        return word_key.rsplit('.', 1)[0]

    kept = [r for r in rows if verse_of(r[0]) in moved]
    again = link_rows(calibrate.records([v for v in verses if v['addr'] in moved], stored, haiku, ruled), pair, word)
    sources = {r[3] for r in kept}
    before = {(r[0], r[1]): float(r[2]) for r in kept}
    now = {(f, t): p for f, t, p in again}
    drift = max((abs(now[k] - before[k]) for k in now.keys() & before.keys()), default=0.0)
    if now.keys() != before.keys() or drift > a.tolerance + 5e-5:
        diff = sorted(now.keys() ^ before.keys())
        raise SystemExit(f'the old packets do not give back the file\'s rows of these verses ({len(diff)} links differ, '
                         f'e.g. {diff[:4]}; probabilities by up to {drift:.4f}): the method files or the gold are not '
                         f'the full run\'s')
    print(f'the old packets give back the file\'s {len(kept)} rows of the {len(moved)} verses, probabilities within '
          f'{drift:.4f} (sources: {sources})')

    answers = calibrate.haiku_answers(a.new_run)
    missing = [v['id'] for v in new if v['id'] not in answers]
    if missing:
        raise SystemExit(f'{len(missing)} new packets have no answer: {missing[:5]}')
    fresh = link_rows(calibrate.records(new, stored, answers, ruled), pair, word)

    # Only what the frame fix is for is taken from the new reading: a word it links into the other original verse, and
    # there only into the words at the boundary that the translation's neighbouring verse leaves (before the first word
    # that verse links in the original verse after, after the last it links in the verse before). Read blind on ELB1905,
    # the new reading's other rows were worse than the full run's (new links inside the verse 35 of 50 right, a word
    # placed across the boundary on a word the neighbour renders: the wrong occurrence), so every other word keeps the
    # full run's rows.
    def position(word_key):
        return int(word_key.rsplit('.', 1)[1])

    covered = collections.defaultdict(set)     # (translation verse, original verse) -> positions it links there
    for r in rows:
        covered[verse_of(r[0]), verse_of(r[1])].add(position(r[1]))
    frames = {v['addr']: sorted({h['v'] for h in v['heb']}, key=lambda x: tuple(int(n) for n in x.replace(':', '.').split('.')))
              for v in new}

    def at_edge(f, t):
        own, there = verse_of(f), verse_of(t)
        if there == own:
            return False
        order = frames[own]
        if own not in order or there not in order:
            return False
        neighbour = covered.get((there, there), set())
        if order.index(there) > order.index(own):
            return not neighbour or position(t) < min(neighbour)
        return not neighbour or position(t) > max(neighbour)

    across = collections.defaultdict(list)
    for f, t, p in fresh:
        if at_edge(f, t):
            across[f].append((t, p))
    old_of = collections.defaultdict(list)
    for line, r in zip(body, rows):
        if verse_of(r[0]) in moved:
            old_of[r[0]].append(line)
    by_verse = collections.defaultdict(list)
    for v in new:
        for u in v['uk']:
            f = f"{v['addr']}.{u['p']}"
            by_verse[v['addr']] += ([f'{f}\t{t}\t{p:.4f}\t{a.note}' for t, p in across[f]] if f in across else old_of[f])
    taken = sum(len(x) for x in across.values())
    refused = sum(1 for f, t, p in fresh if verse_of(f) != verse_of(t)) - taken
    print(f'{taken} rows across the boundary taken from the new reading for {len(across)} words; {refused} rows across '
          f'it refused (not at the edge the neighbouring verse leaves); every other word keeps its rows')
    out, done = [], set()
    for line, r in zip(body, rows):
        v = verse_of(r[0])
        if v in moved:
            if v not in done:
                out += by_verse.get(v, [])
                done.add(v)
            continue
        out.append(line)
    lost = moved - done   # a verse with no rows before: its new rows go where its verse falls in order
    for v in sorted(lost, key=lambda x: tuple(int(n) for n in x.replace(':', '.').split('.'))):
        key = tuple(int(n) for n in v.replace(':', '.').split('.'))
        at = next((i for i, line in enumerate(out)
                   if tuple(int(n) for n in verse_of(line.split('\t')[0]).replace(':', '.').split('.')) > key), len(out))
        out[at:at] = by_verse.get(v, [])
    head = [line.replace(f'# note       {len(body)} links', f'# note       {len(out)} links') for line in head]
    a.out.parent.mkdir(parents=True, exist_ok=True)
    a.out.write_text('\n'.join(head + out) + '\n', encoding='utf-8', newline='\n')
    print(f'{len(kept)} rows of {len(moved)} verses now {sum(len(x) for x in by_verse.values())}; {len(out)} links '
          f'written to {a.out}')


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('cmd', choices=('packets', 'splice'))
    ap.add_argument('--work', required=True, type=Path)
    ap.add_argument('--verses', type=Path)
    ap.add_argument('--out', type=Path)
    ap.add_argument('--text')
    ap.add_argument('--testament', choices=('ot', 'nt'))
    ap.add_argument('--run-file', type=Path)
    ap.add_argument('--gold', type=Path)
    ap.add_argument('--methods', type=Path)
    ap.add_argument('--new-work', type=Path)
    ap.add_argument('--new-run', type=Path)
    ap.add_argument('--links', type=Path)
    ap.add_argument('--note', default='')
    ap.add_argument('--accept', type=float, default=calibrate.ACCEPT)
    ap.add_argument('--tolerance', type=float, default=0.0,
                    help='splice: how far the old packets may give back a probability from the file\'s, where the '
                         'method files had to be made again from the store (they moved since the run)')
    a = ap.parse_args()
    packets(a) if a.cmd == 'packets' else splice(a)


if __name__ == '__main__':
    main()

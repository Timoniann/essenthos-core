#!/usr/bin/env python3
"""Proves that every Portuguese known-for clause is quoted from the Bíblia Bereia, and writes the file.

A quoter answers a chunk of known_for_work.py with rows `id TAB portuguese` (an empty answer says the
verses give no quote for the clause, which then stays English). The verses are read again from the
Bereia's USFM, not from the chunk. A clause passes when its words, split at spaces and punctuation
(a hyphen or apostrophe inside a word keeps it one word: tornou-se), are the words of its verses in
the verses' order, every word exactly as the Bereia prints it (the clause's first word may differ in
case only), taken in at most MAX_PIECES unbroken runs: the verses with words left out, never a word
added, changed or moved.

A clause no quote says may instead be rendered into Portuguese from its English: known-for-rendered.tsv
(`id TAB english TAB portuguese`) lists those. A rendering is not proved against the verses; it is
accepted only for a clause with no quote, and only while its English is still the clause's English.
Every other row must pass as a quote.

Without --answers the rows are read from the Portuguese file itself, so the shipped file can be proved
again from the repository alone: every row is a quote that passes, or the rendering the list gives.

Usage:
  python known_for_check.py --resources <Resources> --store <Resources/Essenthos> [--answers <dir of *.out.tsv>]
      [--rendered <known-for-rendered.tsv>] [--write] [--report <file.tsv>]
Without --write it checks and writes nothing; it exits 1 when any answer fails.
"""
import argparse
import glob
import os
import re
import sys
import unicodedata

import known_for_work

MAX_PIECES = 4
WORD = re.compile(r"\w+(?:[-'’]\w+)*")
ALLOWED = re.compile(r"^[\w\s,;:.!?'’()-]+$")


def words(text):
    return WORD.findall(unicodedata.normalize('NFC', text))


def pieces(clause, verse_words):
    """The fewest runs of the verses' words that make the clause in order, or None."""
    n, m = len(clause), len(verse_words)
    if n == 0:
        return None

    def same(i, j):
        a, b = clause[i], verse_words[j]
        return a == b or (i == 0 and a.casefold() == b.casefold())

    inf = float('inf')
    previous = None  # best[j]: fewest runs making clause[:i], the last word at verse position j
    back = []
    for i in range(n):
        best = [inf] * m
        how = [None] * m
        prefix, prefix_at = inf, None
        for j in range(m):
            if previous is not None and j > 0:
                if previous[j - 1] < prefix:
                    prefix, prefix_at = previous[j - 1], j - 1
            if not same(i, j):
                continue
            if i == 0:
                best[j], how[j] = 1, None
                continue
            if j > 0 and previous[j - 1] < inf:
                best[j], how[j] = previous[j - 1], ('go on', j - 1)
            if prefix + 1 < best[j]:
                best[j], how[j] = prefix + 1, ('new', prefix_at)
        previous = best
        back.append(how)
    end = min(range(m), key=lambda j: previous[j]) if m else None
    if end is None or previous[end] == inf:
        return None
    path = [end]
    for i in range(n - 1, 0, -1):
        path.append(back[i][path[-1]][1])
    path.reverse()
    runs, start = [], 0
    for i in range(1, n + 1):
        if i == n or path[i] != path[i - 1] + 1:
            runs.append(' '.join(clause[start:i]))
            start = i
    return runs


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--resources', required=True)
    parser.add_argument('--store', required=True)
    parser.add_argument('--answers', help="the quoters' answers; without it, the rows of the Portuguese file")
    parser.add_argument('--rendered', default=os.path.join(os.path.dirname(os.path.abspath(__file__)),
                                                            'known-for-rendered.tsv'))
    parser.add_argument('--write', action='store_true')
    parser.add_argument('--report')
    args = parser.parse_args()

    clauses = {c['id']: c for c in known_for_work.load(args.resources, args.store)}
    answers, problems = {}, []
    por_path = os.path.join(args.store, 'records', 'i18n', 'por', 'known-for.tsv')
    answer_files = sorted(glob.glob(os.path.join(args.answers, '*.out.tsv'))) if args.answers else []
    if not args.answers:
        for row in known_for_work.rows(por_path):
            key = f'{row["slug"]}#{row["ordinal"]}'
            if key not in clauses:
                problems.append(f'{key}: no such clause')
            elif key in answers:
                problems.append(f'{key}: two rows')
            else:
                answers[key] = unicodedata.normalize('NFC', row['text'].strip())
        for key in clauses:
            answers.setdefault(key, '')
    for path in answer_files:
        with open(path, encoding='utf-8') as f:
            for number, line in enumerate(f, 1):
                line = line.rstrip('\r\n')
                if not line.strip():
                    continue
                if line.count('\t') != 1:
                    problems.append(f'{os.path.basename(path)}:{number}: not "id TAB portuguese"')
                    continue
                key, text = line.split('\t')
                text = unicodedata.normalize('NFC', text.strip())
                if key not in clauses:
                    problems.append(f'{key}: no such clause')
                elif key in answers:
                    problems.append(f'{key}: answered twice')
                else:
                    answers[key] = text

    rendered = {}
    for row in known_for_work.rows(args.rendered) if os.path.exists(args.rendered) else []:
        key, text = row['id'], unicodedata.normalize('NFC', row['portuguese'].strip())
        if key not in clauses:
            problems.append(f'{key}: rendered, but no such clause')
        elif key in rendered:
            problems.append(f'{key}: rendered twice')
        elif row['english'] != clauses[key]['english']:
            problems.append(f'{key}: rendered from an English the clause no longer has: {row["english"]}')
        elif not text or not ALLOWED.match(text) or text.endswith('.'):
            problems.append(f'{key}: the rendering is empty, holds a character no clause holds or ends with a full stop: {text}')
        else:
            rendered[key] = text
    for key, text in rendered.items():
        answer = answers.get(key, '')
        if args.answers and answer:
            problems.append(f'{key}: both quoted and rendered: {answer}')
        elif not args.answers and answer != text:
            problems.append(f'{key}: the file says other than its rendering: {answer}')
        answers[key] = None

    passed, report = {}, []
    for key, text in answers.items():
        if text is None:
            report.append((key, 'rendered', rendered[key], ''))
            continue
        if not text:
            report.append((key, 'empty', '', ''))
            continue
        clause = clauses[key]
        verse_words = [w for run in clause['runs'] for _, t in run['verses'] for w in words(t)]
        runs = pieces(words(text), verse_words)
        if not ALLOWED.match(text):
            problems.append(f'{key}: a character no quote holds: {text}')
        elif text.endswith('.'):
            problems.append(f'{key}: ends with a full stop: {text}')
        elif runs is None:
            problems.append(f'{key}: not the words of {", ".join(r["reference"] for r in clause["runs"])} in their order: {text}')
        elif len(runs) > MAX_PIECES:
            problems.append(f'{key}: {len(runs)} pieces, more than {MAX_PIECES}: {" | ".join(runs)}')
        else:
            passed[key] = text
            report.append((key, str(len(runs)), text, ' | '.join(runs)))

    missing = [k for k in clauses if k not in answers]
    if args.report:
        with open(args.report, 'w', encoding='utf-8', newline='\n') as f:
            f.write('id\tpieces\tportuguese\truns\n')
            for row in report:
                f.write('\t'.join(row) + '\n')
    counts = {}
    for row in report:
        counts[row[1]] = counts.get(row[1], 0) + 1
    print(f'{len(clauses)} clauses, {len(answers)} answered, {len(passed)} quoted, {len(rendered)} rendered, '
          f'{counts.get("empty", 0)} left English, {len(missing)} not answered, {len(problems)} problems; '
          f'pieces {dict(sorted((k, v) for k, v in counts.items() if k not in ("empty", "rendered")))}')
    for problem in problems:
        print('  ' + problem)
    if problems:
        return 1
    if args.write:
        path = por_path
        with open(path, encoding='utf-8') as f:
            comments = [line for line in f if line.startswith('#')]
        with open(path, 'w', encoding='utf-8', newline='\n') as f:
            f.writelines(comments)
            f.write('slug\tordinal\ttext\n')
            for key in clauses:
                text = passed.get(key) or rendered.get(key)
                if text:
                    slug, ordinal = key.split('#')
                    f.write(f'{slug}\t{ordinal}\t{text}\n')
        print(f'written {len(passed)} quoted and {len(rendered)} rendered rows to {path}')
    return 0


if __name__ == '__main__':
    sys.exit(main())

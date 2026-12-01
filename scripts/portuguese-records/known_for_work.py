#!/usr/bin/env python3
"""Builds the work list for the Portuguese known-for clauses, quoted from the Bíblia Bereia.

Each clause of records/facts/known-for gets its English, its Spanish (only as a hint of the reading), the
runs of verses it rests on, and those verses as the Bereia prints them. A quoter answers each clause with
words of those verses only (known_for_check.py proves it).

Usage:
  python known_for_work.py --resources <Resources> --store <Resources/Essenthos> --out <dir> [--chunk 60000]
writes <out>/clauses.jsonl (every clause) and <out>/chunks/known-for-NN.jsonl.
"""
import argparse
import json
import os

import usfm_verses

BOOKS = ['GEN', 'EXO', 'LEV', 'NUM', 'DEU', 'JOS', 'JDG', 'RUT', '1SA', '2SA', '1KI', '2KI', '1CH', '2CH', 'EZR', 'NEH',
         'EST', 'JOB', 'PSA', 'PRO', 'ECC', 'SNG', 'ISA', 'JER', 'LAM', 'EZK', 'DAN', 'HOS', 'JOL', 'AMO', 'OBA', 'JON',
         'MIC', 'NAM', 'HAB', 'ZEP', 'HAG', 'ZEC', 'MAL', 'MAT', 'MRK', 'LUK', 'JHN', 'ACT', 'ROM', '1CO', '2CO', 'GAL',
         'EPH', 'PHP', 'COL', '1TH', '2TH', '1TI', '2TI', 'TIT', 'PHM', 'HEB', 'JAS', '1PE', '2PE', '1JN', '2JN', '3JN',
         'JUD', 'REV']


def rows(path):
    with open(path, encoding='utf-8') as f:
        lines = [line.rstrip('\n') for line in f if not line.startswith('#')]
    header = lines[0].split('\t')
    return [dict(zip(header, line.split('\t'))) for line in lines[1:] if line]


def written(book, chapter, verse, end_chapter, end_verse):
    end = '' if (end_chapter, end_verse) == (chapter, verse) else (
        f'-{end_verse}' if end_chapter == chapter else f'-{end_chapter}:{end_verse}')
    return f'{BOOKS[book - 1]} {chapter}:{verse}{end}'


def load(resources, store):
    """Every clause of the store, in its order, with the Bereia's words of the verses it rests on."""
    verses = usfm_verses.read(os.path.join(resources, 'BibliaBereia'))
    i18n = os.path.join(store, 'records', 'i18n')
    english = {(r['slug'], r['ordinal']): r['text'] for r in rows(os.path.join(i18n, 'eng', 'known-for.tsv'))}
    spanish = {(r['slug'], r['ordinal']): r['text'] for r in rows(os.path.join(i18n, 'spa', 'known-for.tsv'))}
    references = {}
    for r in sorted(rows(os.path.join(store, 'records', 'facts', 'known-for-references.tsv')),
                    key=lambda r: (r['slug'], int(r['ordinal']), int(r['position']))):
        book, rest = r['ref'].split('.')
        chapter, verse = rest.split(':')
        references.setdefault((r['slug'], r['ordinal']), []).append(
            (int(book), int(chapter), int(verse), int(r['end_chapter']), int(r['end_verse'])))

    clauses = []
    for r in rows(os.path.join(store, 'records', 'facts', 'known-for.tsv')):
        key = (r['slug'], r['ordinal'])
        runs = []
        for run in references.get(key, []):
            runs.append({'reference': written(*run),
                         'verses': [[f'{BOOKS[run[0] - 1]} {c}:{v}', t] for c, v, t in usfm_verses.span(verses, *run)]})
        clauses.append({'id': f'{key[0]}#{key[1]}', 'english': english[key], 'spanish': spanish.get(key),
                        'runs': runs})
    return clauses


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument('--resources', required=True)
    parser.add_argument('--store', required=True)
    parser.add_argument('--out', required=True)
    parser.add_argument('--chunk', type=int, default=60000)
    args = parser.parse_args()

    clauses = load(args.resources, args.store)
    os.makedirs(os.path.join(args.out, 'chunks'), exist_ok=True)
    with open(os.path.join(args.out, 'clauses.jsonl'), 'w', encoding='utf-8', newline='\n') as f:
        for clause in clauses:
            f.write(json.dumps(clause, ensure_ascii=False) + '\n')

    chunks, current, size = [], [], 0
    for clause in clauses:
        line = json.dumps(clause, ensure_ascii=False)
        same_record = current and current[-1]['id'].split('#')[0] == clause['id'].split('#')[0]
        if current and size + len(line) > args.chunk and not same_record:
            chunks.append(current)
            current, size = [], 0
        current.append(clause)
        size += len(line)
    if current:
        chunks.append(current)
    for n, chunk in enumerate(chunks, 1):
        with open(os.path.join(args.out, 'chunks', f'known-for-{n:02}.jsonl'), 'w', encoding='utf-8', newline='\n') as f:
            for clause in chunk:
                f.write(json.dumps(clause, ensure_ascii=False) + '\n')
    total = sum(len(json.dumps(c, ensure_ascii=False)) for c in clauses)
    empty = [c['id'] for c in clauses if not any(run['verses'] for run in c['runs'])]
    print(f'{len(clauses)} clauses, {total} characters, {len(chunks)} chunks; no verse text for {len(empty)}: {empty[:20]}')


if __name__ == '__main__':
    main()

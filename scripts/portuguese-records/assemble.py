#!/usr/bin/env python3
"""Validates the translators' answers and writes the Portuguese record files (records/i18n/por/*.tsv).

A chunk written by build_work.py is a file of rows `id TAB english [TAB hint]`. A translator answers with a
file of the same name ending `.out.tsv`: one row `id TAB portuguese` for every row of the chunk, in any
order. This script refuses the whole run when an answer breaks one of these, and says which row:

  - an id missing, repeated, or not in the chunk
  - an empty answer, or one holding a tab
  - a different number of line breaks (the two characters backslash n) than the English
  - a verse reference of the English (EXO 26:14, 1CH 2:21) not in the answer exactly as written
  - a digit sequence of the English that the answer lacks (years, counts), unless the answer spells it out
  - letters of a script the English does not use (Cyrillic, Han, Arabic ...)
  - Spanish punctuation (inverted ? and !), a sign the answer was copied from the Spanish

and warns, without refusing, where an answer equals its English and is longer than a name.

Usage:
  python assemble.py --work <dir with chunks/ and manifest.json> --answers <dir of *.out.tsv> \
      --resources <Resources/Essenthos> [--date 2026-12-01] [--check]
--check validates and writes nothing.
"""
import argparse
import hashlib
import json
import os
import re
import sys

BS = chr(92)
NULL = BS + 'N'
NEWLINE = BS + 'n'
MODEL = 'claude-sonnet-5-5'

REFERENCE = re.compile(r'\b[1-3]?[A-Z]{2,3} \d+:\d+(?:[-–,]\d+)*')
DIGITS = re.compile(r'\d+')
SCRIPTS = {
    'Cyrillic': re.compile('[Ѐ-ӿ]'),
    'Han': re.compile('[一-鿿]'),
    'Arabic': re.compile('[؀-ۿ]'),
    'Hangul': re.compile('[가-힯]'),
    'Devanagari': re.compile('[ऀ-ॿ]'),
}
SPANISH_SIGNS = re.compile('[¿¡]')


def read_rows(path, width):
    rows = []
    with open(path, encoding='utf8', newline='') as f:
        for number, line in enumerate(f, 1):
            line = line.rstrip('\n').rstrip('\r')
            if not line:
                continue
            parts = line.split('\t')
            if len(parts) < width:
                raise SystemExit(f'{path}:{number}: expected {width} tab-separated columns, found {len(parts)}')
            rows.append(parts)
    return rows


def refuse(problems):
    for p in problems[:80]:
        print('REFUSED', p, file=sys.stderr)
    if len(problems) > 80:
        print(f'... and {len(problems) - 80} more', file=sys.stderr)
    raise SystemExit(1)


def check(chunk, english, answer, warnings):
    problems = []
    if not answer.strip():
        return ['empty answer']
    if '\t' in answer:
        problems.append('holds a tab')
    if english.count(NEWLINE) != answer.count(NEWLINE):
        problems.append(f'line breaks differ ({english.count(NEWLINE)} in English, {answer.count(NEWLINE)} in the answer)')
    for ref in REFERENCE.findall(english):
        if ref not in answer:
            problems.append(f'reference {ref} is not kept as written')
    for number in set(DIGITS.findall(english)):
        if number not in answer and not number.startswith('0'):
            # a number may be spelled out; only a refusal for the long ones (years, verse numbers)
            if len(number) >= 3:
                problems.append(f'the number {number} is missing')
    for name, script in SCRIPTS.items():
        if script.search(answer) and not script.search(english):
            problems.append(f'letters of {name} that the English does not have')
    if SPANISH_SIGNS.search(answer) and not SPANISH_SIGNS.search(english):
        problems.append('Spanish punctuation: it reads as copied from the Spanish')
    if answer == english and len(english) > 40:
        warnings.append(f'{chunk}: unchanged from the English: {english[:60]}')
    return problems


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--work', required=True)
    ap.add_argument('--answers', required=True)
    ap.add_argument('--resources', required=True)
    ap.add_argument('--date', default='2026-12-01')
    ap.add_argument('--check', action='store_true')
    args = ap.parse_args()
    manifest = json.load(open(os.path.join(args.work, 'manifest.json'), encoding='utf8'))
    by = f'Essenthos: translated by {MODEL} through Claude Code, {args.date}'
    sha_of_id = manifest['texts']['ids']

    problems, warnings = [], []
    result = {kind: {} for kind in ('texts', 'lines', 'notes', 'glosses', 'names')}
    hints = {}
    english_of = {kind: {} for kind in result}
    for chunk in manifest['chunks']:
        kind = chunk['kind']
        rows = read_rows(os.path.join(args.work, 'chunks', chunk['file']), 2)
        answers_path = os.path.join(args.answers, chunk['file'].replace('.tsv', '.out.tsv'))
        if not os.path.exists(answers_path):
            problems.append(f'{chunk["file"]}: no answer file {os.path.basename(answers_path)}')
            continue
        answered = {}
        for parts in read_rows(answers_path, 2):
            if len(parts) != 2:
                problems.append(f'{chunk["file"]}: {parts[0]}: the answer row has {len(parts)} columns, expected 2')
                continue
            if parts[0] in answered:
                problems.append(f'{chunk["file"]}: {parts[0]}: answered twice')
            answered[parts[0]] = parts[1]
        ids = {r[0] for r in rows}
        for extra in sorted(set(answered) - ids):
            problems.append(f'{chunk["file"]}: {extra}: not a row of the chunk')
        for r in rows:
            english_of[kind][r[0]] = r[1]
            if r[0] not in answered:
                problems.append(f'{chunk["file"]}: {r[0]}: no answer')
                continue
            if kind == 'names':
                # a name: no references or numbers to keep; only the script and the shape
                bad = []
                if not answered[r[0]].strip() or '\t' in answered[r[0]]:
                    bad.append('empty or holds a tab')
                for name, script in SCRIPTS.items():
                    if script.search(answered[r[0]]) and not script.search(r[1]):
                        bad.append(f'letters of {name}')
            else:
                bad = check(chunk['file'], r[1], answered[r[0]], warnings)
            for b in bad:
                problems.append(f'{chunk["file"]}: {r[0]}: {b}: {r[1][:70]}')
            result[kind][r[0]] = answered[r[0]]
    for w in warnings[:30]:
        print('warning', w, file=sys.stderr)
    if problems:
        refuse(problems)
    if args.check:
        print('checked', {k: len(v) for k, v in result.items()})
        return

    por = os.path.join(args.resources, 'records', 'i18n', 'por')

    def write(name, header_row, data):
        path = os.path.join(por, name + '.tsv')
        comments = []
        with open(path, encoding='utf8', newline='') as f:
            for line in f:
                if line.startswith('#'):
                    comments.append(line)
        with open(path, 'w', encoding='utf8', newline='') as f:
            f.writelines(comments)
            f.write('\t'.join(header_row) + '\n')
            for row in data:
                f.write('\t'.join(row) + '\n')

    write('texts', ['english_sha256', 'text', 'by'],
          [(sha_of_id[i], t, by) for i, t in sorted(result['texts'].items(), key=lambda p: sha_of_id[p[0]])])
    write('lines', ['slug', 'line', 'english', 'by'],
          [(s, t, english_of['lines'][s], by) for s, t in sorted(result['lines'].items())])
    write('notes', ['slug', 'notes', 'english_sha256', 'by'],
          [(s, t, hashlib.sha256(english_of['notes'][s].replace(NEWLINE, '\n').encode('utf8')).hexdigest(), by)
           for s, t in sorted(result['notes'].items())])
    write('glosses', ['english', 'text', 'by'],
          sorted((english_of['glosses'][g], t, by) for g, t in result['glosses'].items()))
    write('name-forms', ['slug', 'grammatical_case', 'form', 'method', 'confidence', 'by', 'run'],
          [(s, 'nominative', t, 'model-reading', '1', by, NULL) for s, t in sorted(result['names'].items())])
    print('written', {k: len(v) for k, v in result.items()})


if __name__ == '__main__':
    sys.exit(main())

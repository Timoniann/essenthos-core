#!/usr/bin/env python3
"""Builds the work list for the Portuguese record files (records/i18n/por/*), in chunks a translator reads whole.

What it reads: the English the Spanish files render, as the checkout holds it, with the owner-rows files'
puts of records/i18n/eng/records laid over it (an English line changed there since the last export wins).
What it writes into --out:

  chunks/<kind>-NN.tsv   id <TAB> english [<TAB> context]      one row per thing to translate
  manifest.json          what each chunk holds, its size, and how assemble.py reads its answer
  texts-english.tsv      sha256 <TAB> english                  (kept so a rebuild needs no database)

The english of records/i18n/<lang>/texts is not in any file, only its SHA-256: harvest_texts.py finds it.

Usage:
  python build_work.py --resources <Resources/Essenthos> --texts-english <texts-english.tsv> --out <dir>
"""
import argparse
import csv
import glob
import hashlib
import json
import os
import re
import sys

CHUNK_CHARS = 50_000
NULL = chr(92) + 'N'


def rows(path):
    with open(path, encoding='utf8', newline='') as f:
        lines = [l.rstrip('\n') for l in f if not l.startswith('#')]
    header = lines[0].split('\t')
    return header, [dict(zip(header, l.split('\t'))) for l in lines[1:] if l]


def owner_english_records(forge_owner_rows):
    """The latest put of records/i18n/eng/records per slug across the owner-rows files, in file-name order."""
    puts = {}
    csv.field_size_limit(10 ** 9)
    for path in sorted(glob.glob(os.path.join(forge_owner_rows, '*.records.tsv'))):
        with open(path, encoding='utf8', newline='') as f:
            for row in csv.reader(f, delimiter='\t', quotechar=None):
                if len(row) >= 5 and row[1] == 'records/i18n/eng/records' and row[2] == 'put':
                    try:
                        puts[row[3]] = json.loads(row[4])
                    except json.JSONDecodeError:
                        pass
    return puts


def escaped(value):
    return value.replace('\n', '\\n')


def write_chunks(out, kind, items, manifest):
    """items: [(id, english, context)] -> chunks of about CHUNK_CHARS english characters."""
    os.makedirs(os.path.join(out, 'chunks'), exist_ok=True)
    chunk, size, number = [], 0, 1

    def flush():
        nonlocal chunk, size, number
        if not chunk:
            return
        name = f'{kind}-{number:02d}.tsv'
        with open(os.path.join(out, 'chunks', name), 'w', encoding='utf8', newline='') as f:
            for item in chunk:
                f.write('\t'.join(item) + '\n')
        manifest['chunks'].append({'file': name, 'kind': kind, 'rows': len(chunk), 'english_chars': size})
        chunk, size, number = [], 0, number + 1

    for item in items:
        if size + len(item[1]) > CHUNK_CHARS and chunk:
            flush()
        chunk.append(item)
        size += len(item[1])
    flush()


def main():
    ap = argparse.ArgumentParser()
    ap.add_argument('--resources', required=True, help='Resources/Essenthos')
    ap.add_argument('--owner-rows', required=True, help='Essenthos.Forge/Records/OwnerRows')
    ap.add_argument('--texts-english', required=True)
    ap.add_argument('--out', required=True)
    args = ap.parse_args()
    i18n = os.path.join(args.resources, 'records', 'i18n')
    manifest = {'chunks': []}

    # English record lines and notes, with the owner rows' latest English on top.
    _, eng = rows(os.path.join(i18n, 'eng', 'records.tsv'))
    english = {r['slug']: r for r in eng}
    for slug, put in owner_english_records(args.owner_rows).items():
        row = english.setdefault(slug, {'slug': slug, 'line': '\\N', 'notes': '\\N', 'modern': '\\N'})
        for key in ('line', 'notes', 'modern'):
            if put.get(key) is not None:
                row[key] = escaped(put[key])

    # texts: keyed by the hash, with the english harvest.
    _, spa_texts = rows(os.path.join(i18n, 'spa', 'texts.tsv'))
    harvest = {}
    with open(args.texts_english, encoding='utf8', newline='') as f:
        for line in f:
            sha, text = line.rstrip('\n').split('\t', 1)
            harvest[sha] = text
    wanted = [r['english_sha256'] for r in spa_texts if r['english_sha256'] in harvest]
    missing = [r['english_sha256'] for r in spa_texts if r['english_sha256'] not in harvest]
    ids = {}
    items = []
    for n, sha in enumerate(sorted(wanted, key=lambda s: (len(harvest[s]), s)), 1):
        # grouped by length so one chunk holds like with like
        ids[f't{n:04d}'] = sha
        items.append((f't{n:04d}', harvest[sha]))
    items.sort(key=lambda i: i[0])
    write_chunks(args.out, 'texts', items, manifest)
    manifest['texts'] = {'ids': ids, 'english_missing_for_spanish_rows': len(missing)}

    # lines: the slugs the Spanish file renders, the English as it stands now.
    _, spa_lines = rows(os.path.join(i18n, 'spa', 'lines.tsv'))
    items = []
    for r in spa_lines:
        line = english.get(r['slug'], {}).get('line', '\\N')
        if line != '\\N':
            items.append((r['slug'], line))
    write_chunks(args.out, 'lines', items, manifest)

    # notes: the slugs the Spanish file renders; the key of a note is the sha-256 of the English it renders.
    _, spa_notes = rows(os.path.join(i18n, 'spa', 'notes.tsv'))
    items = []
    for r in spa_notes:
        notes = english.get(r['slug'], {}).get('notes', '\\N')
        if notes != '\\N':
            items.append((r['slug'], notes))
    write_chunks(args.out, 'notes', items, manifest)

    # glosses: english only.
    _, spa_glosses = rows(os.path.join(i18n, 'spa', 'glosses.tsv'))
    items = [(f'g{n:04d}', r['english']) for n, r in enumerate(spa_glosses, 1)]
    manifest['glosses'] = {r[0]: r[1] for r in items}
    write_chunks(args.out, 'glosses', items, manifest)

    # name forms: slug, the English name form, the Spanish form beside it as a hint.
    _, eng_forms = rows(os.path.join(i18n, 'eng', 'name-forms.tsv'))
    english_form = {r['slug']: r['form'] for r in eng_forms if r['grammatical_case'] == 'nominative'}
    _, kept = rows(os.path.join(args.resources, 'records', 'records.tsv'))
    for r in kept:
        if r.get('name') and r['name'] != NULL:
            english_form.setdefault(r['slug'], r['name'])
    _, spa_forms = rows(os.path.join(i18n, 'spa', 'name-forms.tsv'))
    items = [(r['slug'], english_form.get(r['slug'], r['form']), r['form']) for r in spa_forms if r['grammatical_case'] == 'nominative']
    write_chunks(args.out, 'names', items, manifest)

    manifest['totals'] = {c['kind']: sum(x['english_chars'] for x in manifest['chunks'] if x['kind'] == c['kind'])
                          for c in manifest['chunks']}
    with open(os.path.join(args.out, 'manifest.json'), 'w', encoding='utf8') as f:
        json.dump(manifest, f, ensure_ascii=False, indent=1)
    print(json.dumps({'chunks': len(manifest['chunks']), 'totals': manifest['totals'],
                      'texts without english': len(missing)}, ensure_ascii=False))


if __name__ == '__main__':
    sys.exit(main())

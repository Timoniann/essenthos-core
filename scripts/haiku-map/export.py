"""A text's words, links and verse mapping read from the live database, for prepare.py's verse packets.

Read-only: four COPY statements through the database container's own psql, which signs in with the container's
environment, so no password passes through here (guide database). The export is made again only when the database
has changed since the last one: a landing swaps a new database in (another oid) and changes the text's links.

  exports/<slug>/export/{verses,words,links,frame}.tsv   what the database held, as CSV with tabs
  exports/<slug>/export.json                             when, from which database, how many rows (written last)

The text needs texts/<slug>/text.json (common.TextFolder), which names the originals it is read against.

Usage: export.py --text UBIO [--force] [--check]
  --check   say whether the export is current, export nothing (exit 0 current, 3 stale)
"""
import argparse
import collections
import csv
import json
import os
import shutil
import subprocess
import sys
import time
from pathlib import Path

sys.path.insert(0, str(Path(__file__).resolve().parent))
from common import PidLock, TextFolder, atomic_write, now  # noqa: E402

CONTAINER = os.environ.get('HAIKU_MAP_DB_CONTAINER', 'essenthos-core-db-1')
DATABASE = os.environ.get('HAIKU_MAP_DATABASE', 'essenthos_core')
csv.field_size_limit(1 << 30)


def psql(sql, out=None, timeout=1800):
    """Run SQL in the database container; COPY output goes to the file `out`, else stdout is returned."""
    command = ['docker', 'exec', '-i', CONTAINER, 'sh', '-c',
               f'psql -X -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d {DATABASE}']
    with open(out, 'wb') if out else open(os.devnull, 'wb') as sink:
        p = subprocess.run(command, input=sql.encode('utf-8'), stdout=sink if out else subprocess.PIPE,
                           stderr=subprocess.PIPE, timeout=timeout)
    if p.returncode:
        raise RuntimeError(f'psql exit {p.returncode}: {p.stderr.decode("utf-8", "replace").strip()[-400:]}')
    return None if out else p.stdout.decode('utf-8', 'replace')


def slugs(text):
    return ', '.join(f"'{s}'" for s in [text.slug, *text.targets])


def targets_sql(text):
    return ', '.join(f"'{s}'" for s in text.targets)


def fingerprint(text):
    """What says the database has changed for this text: the database's oid and the count of its links."""
    sql = ("SET statement_timeout = '60s';\n"
           "COPY (SELECT (SELECT oid FROM pg_database WHERE datname = current_database()), "
           f"(SELECT count(*) FROM link WHERE from_text_id = (SELECT id FROM text WHERE slug = '{text.slug}') "
           f"AND to_text_id IN (SELECT id FROM text WHERE slug IN ({targets_sql(text)})))) TO STDOUT;\n")
    oid, links = psql(sql, timeout=120).split()
    return {'database': oid, 'links': int(links)}


def current(text):
    """The export's own record, or None when there is none or it was cut short."""
    record = text.run / 'export.json'
    if not record.exists():
        return None
    try:
        return json.loads(record.read_text(encoding='utf-8'))
    except json.JSONDecodeError:
        return None


def stale(text):
    """Why the export must be made again, or None when it is current."""
    made = current(text)
    if not made:
        return 'there is no export yet'
    now_is = fingerprint(text)
    if now_is != made.get('fingerprint'):
        return f'the database changed since {made.get("at")} ({made.get("fingerprint")} -> {now_is})'
    return None


def queries(text):
    t = f"(SELECT id FROM text WHERE slug = '{text.slug}')"
    targets = f"(SELECT id FROM text WHERE slug IN ({targets_sql(text)}))"
    copy = "COPY ({}) TO STDOUT WITH (FORMAT csv, DELIMITER E'\\t');"
    return {
        'verses': copy.format(
            "SELECT v.id, b.canonical_ordinal, b.abbreviation, v.chapter_number, v.number, t.slug FROM verse v "
            f"JOIN book b ON b.id = v.book_id JOIN text t ON t.id = v.text_id WHERE t.slug IN ({slugs(text)})"),
        'words': copy.format(
            "SELECT w.id, w.verse_id, w.position, w.text, coalesce(w.gloss, ''), coalesce(w.strong_number, ''), "
            f"w.elided FROM word w JOIN text t ON t.id = w.text_id WHERE t.slug IN ({slugs(text)})"),
        'links': copy.format(
            "SELECT l.id, tt.slug, l.method, coalesce(round(l.confidence::numeric, 2)::text, ''), l.relation, "
            "lw.side, lw.word_id FROM link l JOIN text tt ON tt.id = l.to_text_id "
            f"JOIN link_word lw ON lw.link_id = l.id WHERE l.from_text_id = {t} AND l.to_text_id IN {targets}"),
        'frame': copy.format(
            "SELECT f.verse_id, o.verse_id FROM verse_link vl "
            "JOIN verse_link_verse f ON f.verse_link_id = vl.id AND f.side = 'from' "
            "JOIN verse_link_verse o ON o.verse_link_id = vl.id AND o.side = 'to' "
            f"WHERE vl.from_text_id = {t} AND vl.to_text_id IN {targets}"),
    }


def rows(path):
    with open(path, encoding='utf-8', newline='') as handle:
        yield from csv.reader(handle, delimiter='\t')


class Corpus:
    """The export in memory: verses, words and links, keyed by the export's own row ids (never kept beyond it)."""

    def __init__(self, folder, slug):
        self.slug = slug
        self.verse = {}
        for vid, book, abbr, chapter, number, text in rows(folder / 'verses.tsv'):
            self.verse[int(vid)] = (int(book), abbr, int(chapter), number, text)
        self.words = collections.defaultdict(list)
        self.word = {}
        for wid, vid, position, form, gloss, strong, elided in rows(folder / 'words.tsv'):
            w = (int(wid), int(vid), int(position), form, gloss, strong, elided == 't')
            self.word[w[0]] = w
            self.words[w[1]].append(w)
        for ws in self.words.values():
            ws.sort(key=lambda w: w[2])
        meta, sides = {}, collections.defaultdict(lambda: ([], []))
        for lid, target, method, confidence, relation, side, wid in rows(folder / 'links.tsv'):
            meta[int(lid)] = (target, method, confidence, relation)
            sides[int(lid)][0 if side == 'from' else 1].append(int(wid))
        self.links = {lid: (meta[lid], f, t) for lid, (f, t) in sides.items() if f}
        self.frame = collections.defaultdict(set)
        for f, o in rows(folder / 'frame.tsv'):
            self.frame[int(f)].add(int(o))

    def address(self, vid):
        book, _, chapter, number, _ = self.verse[vid]
        return f'{book}.{chapter}:{number}'

    def word_address(self, wid):
        w = self.word[wid]
        return f'{self.address(w[1])}.{w[2]}'


def refresh(text, log=print, force=False):
    """Export again if the database moved, one exporter at a time (prepare.py's runs and the converter share it).
    Returns why it exported, or None."""
    text.run.mkdir(parents=True, exist_ok=True)
    with PidLock(text.run / 'export.lock'):
        why = 'forced' if force else stale(text)
        if why:
            log(f'export: {why}')
            export(text, log)
        return why


def export(text, log=print):
    """Read the text from the database again; the old export stands until the new one is whole.
    Call it through refresh(), which holds the export lock."""
    text.run.mkdir(parents=True, exist_ok=True)
    started = time.time()
    before = fingerprint(text)
    fresh = text.run / 'export.new'
    shutil.rmtree(fresh, ignore_errors=True)
    fresh.mkdir()
    counts = {}
    for name, sql in queries(text).items():
        log(f'export: {name} from {DATABASE}')
        psql("SET statement_timeout = '15min';\n" + sql + '\n', out=fresh / f'{name}.tsv')
        counts[name] = sum(1 for _ in rows(fresh / f'{name}.tsv'))
    after = fingerprint(text)
    if after != before:
        shutil.rmtree(fresh, ignore_errors=True)
        raise RuntimeError(f'the database changed while it was read ({before} -> {after}); try again')
    shutil.rmtree(text.export, ignore_errors=True)
    os.replace(fresh, text.export)
    record = {'at': now(), 'fingerprint': after, 'rows': counts, 'seconds': round(time.time() - started)}
    atomic_write(text.run / 'export.json', json.dumps(record, indent=1))
    log(f'export: {counts} in {record["seconds"]} s')
    return record


def main():
    parser = argparse.ArgumentParser(description=__doc__, formatter_class=argparse.RawDescriptionHelpFormatter)
    parser.add_argument('--text', required=True)
    parser.add_argument('--force', action='store_true')
    parser.add_argument('--check', action='store_true')
    args = parser.parse_args()
    text = TextFolder(args.text)
    if args.check:
        why = stale(text)
        print(why or 'current')
        return 3 if why else 0
    if not refresh(text, force=args.force):
        print('export: current')
    return 0


if __name__ == '__main__':
    sys.exit(main())

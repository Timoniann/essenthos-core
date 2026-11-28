"""Prepare the evaluation: check the test set against the corpus, ask the lexical search, export the sample.

    python export.py books      # write books.tsv from the KJV's canonical books
    python export.py verify     # every expected verse and record exists; prints KJV text to read
    python export.py baseline   # the lexical search (API on 5279, read-only) on every query
    python export.py sample     # verse texts of the seven texts and record documents for the sample

Everything reads the live database read-only or the public API; output goes to the work folder.
"""

import json
import random
import sys
import urllib.parse
import urllib.request

from common import (API_LANGUAGE, BOOKS, RECORD_LANGUAGES, TEXTS, TEXT_LANGUAGE, expand, load_books,
                    load_queries, parse_address, psql_rows, ref_key, work_dir)

API = "http://127.0.0.1:5279"
SEED = 1171
RANDOM_BLOCKS = 700
BLOCK = 3
NEIGHBOURS = 3


def canon():
    path = work_dir() / "data" / "canon.json"
    if path.exists():
        rows = json.loads(path.read_text())
    else:
        slugs = ",".join(f"'{t}'" for t in TEXTS)
        rows = psql_rows(
            "SELECT DISTINCT r.canonical_book, r.canonical_chapter, r.canonical_verse FROM verse_reference r "
            "JOIN verse v ON v.id = r.verse_id JOIN text t ON t.id = v.text_id "
            f"WHERE r.is_primary AND r.canonical_verse > 0 AND t.slug IN ({slugs}) ORDER BY 1, 2, 3")
        rows = [[int(x) for x in r] for r in rows]
        path.parent.mkdir(parents=True, exist_ok=True)
        path.write_text(json.dumps(rows))
    return {tuple(r): i for i, r in enumerate(rows)}


def books():
    rows = psql_rows("SELECT b.canonical_ordinal, b.slug FROM book b JOIN text t ON t.id = b.text_id "
                     "WHERE t.slug = 'KJV' ORDER BY 1")
    BOOKS.write_text("ordinal\tslug\n" + "".join(f"{o}\t{s}\n" for o, s in rows), encoding="utf-8")
    print(f"{len(rows)} books -> {BOOKS}")


def verse_texts(refs, texts):
    values = ",".join(f"({b},{c},{v})" for b, c, v in refs)
    slugs = ",".join(f"'{t}'" for t in texts)
    rows = psql_rows(
        "SELECT t.slug, r.canonical_book, r.canonical_chapter, r.canonical_verse, "
        "string_agg(w.text || w.trailer, '' ORDER BY v.sequence, w.position) "
        f"FROM (VALUES {values}) AS q(b, c, v) "
        "JOIN verse_reference r ON r.is_primary AND r.canonical_book = q.b AND r.canonical_chapter = q.c AND r.canonical_verse = q.v "
        "JOIN verse v ON v.id = r.verse_id JOIN text t ON t.id = v.text_id "
        f"JOIN word w ON w.verse_id = v.id WHERE t.slug IN ({slugs}) "
        "GROUP BY 1, 2, 3, 4")
    return [(s, int(b), int(c), int(v), txt.strip()) for s, b, c, v, txt in rows]


def verify():
    order = canon()
    book_of = load_books()
    slugs_wanted = sorted({s for q in load_queries() for s in q.get("records", [])})
    problems = []
    first_last = {}
    for q in load_queries():
        if q["kind"] == "absent":
            if q.get("verses") or q.get("records"):
                problems.append(f"{q['id']}: an absent query lists answers")
            continue
        if not q.get("verses") and not q.get("records"):
            problems.append(f"{q['id']}: no expected answer")
        for a in q.get("verses", []):
            try:
                expand(a, book_of, order)
                s, e = parse_address(a, book_of)
                first_last[a] = (s, e)
            except ValueError as err:
                problems.append(f"{q['id']}: {err}")
    refs = sorted({r for s, e in first_last.values() for r in (s, e)})
    kjv = {(b, c, v): t for _, b, c, v, t in verse_texts(refs, ["KJV"])}
    ubio = {(b, c, v): t for _, b, c, v, t in verse_texts(refs, ["UBIO"])}
    record_values = ",".join(f"('{s}')" for s in slugs_wanted)
    found = {s: (k, n, d) for s, k, n, d in psql_rows(
        f"SELECT e.slug, e.kind, e.name, coalesce(e.distinguisher, '') FROM (VALUES {record_values}) q(s) "
        "JOIN entity e ON e.slug = q.s")}
    for s in slugs_wanted:
        if s not in found:
            problems.append(f"record {s} does not exist")
    out = work_dir() / "data" / "verify.txt"
    with out.open("w", encoding="utf-8") as f:
        for q in load_queries():
            f.write(f"\n{q['id']} [{q['kind']}] {q['query']}\n")
            for a in q.get("verses", []):
                s, e = first_last.get(a, (None, None))
                f.write(f"  {a}: {kjv.get(s, '?')[:160]}\n")
                if s != e:
                    f.write(f"     ...{kjv.get(e, '?')[:120]}\n")
                if q["lang"] == "uk" and s == e:
                    f.write(f"     uk: {ubio.get(s, '?')[:160]}\n")
            for r in q.get("records", []):
                k, n, d = found.get(r, ("?", "?", ""))
                f.write(f"  record {r}: {k} {n} {d[:80]}\n")
    print(f"{sum(1 for q in load_queries())} queries; {len(first_last)} addresses; {len(slugs_wanted)} records")
    print("\n".join(problems) if problems else "no problems")
    print(f"texts to read -> {out}")


def get_json(path, **params):
    url = f"{API}{path}?{urllib.parse.urlencode(params)}"
    with urllib.request.urlopen(url, timeout=60) as r:
        return json.loads(r.read().decode("utf-8"))


def baseline():
    result = {}
    lang_texts = {}
    for t in TEXTS:
        lang_texts.setdefault(TEXT_LANGUAGE[t], []).append(t)
    for q in load_queries():
        lists = []
        for t in lang_texts[q["lang"]]:
            try:
                items = get_json("/v1/search", corpus=t, q=q["query"], take=10).get("items", [])
            except Exception as err:  # a 4xx for a query the parser refuses counts as nothing found
                print(f"{q['id']} {t}: {err}")
                items = []
            lists.append([f"{i['book']['ordinal']}:{i['canonicalChapter']}:{i['canonicalVerse']}" for i in items])
        merged = []
        for rank in range(10):
            for lst in lists:
                if rank < len(lst) and lst[rank] not in merged:
                    merged.append(lst[rank])
        try:
            ents = get_json("/v1/entities", q=q["query"], language=API_LANGUAGE[q["lang"]], take=10).get("items", [])
        except Exception as err:
            print(f"{q['id']} entities: {err}")
            ents = []
        result[q["id"]] = {"verses": merged[:10], "records": [e["slug"] for e in ents][:10]}
    path = work_dir() / "data" / "baseline.json"
    path.write_text(json.dumps(result, ensure_ascii=False, indent=0))
    print(f"lexical results for {len(result)} queries -> {path}")


def sample():
    order = canon()
    book_of = load_books()
    by_index = sorted(order, key=order.get)
    wanted = set()
    for q in load_queries():
        for a in q.get("verses", []):
            covered = expand(a, book_of, order)
            wanted.update(covered)
            lo, hi = order[covered[0]], order[covered[-1]]
            for i in range(max(0, lo - NEIGHBOURS), min(len(by_index), hi + NEIGHBOURS + 1)):
                if by_index[i][:2] == covered[0][:2] or by_index[i][:2] == covered[-1][:2]:
                    wanted.add(by_index[i])
    expected_and_neighbours = len(wanted)
    lexical = json.loads((work_dir() / "data" / "baseline.json").read_text(encoding="utf-8"))
    for hit in lexical.values():
        for key in hit["verses"]:
            b, c, v = (int(x) for x in key.split(":"))
            if (b, c, v) in order:
                wanted.add((b, c, v))
    lexical_added = len(wanted) - expected_and_neighbours
    rng = random.Random(SEED)
    before = len(wanted)
    while len(wanted) - before < RANDOM_BLOCKS * BLOCK:
        i = rng.randrange(len(by_index) - BLOCK)
        block = by_index[i:i + BLOCK]
        if all(r[:2] == block[0][:2] for r in block):
            wanted.update(block)
    refs = sorted(wanted, key=order.get)
    rows = verse_texts(refs, TEXTS)
    rows.sort(key=lambda r: (TEXTS.index(r[0]), order[(r[1], r[2], r[3])]))
    data = work_dir() / "data"
    with (data / "verses.jsonl").open("w", encoding="utf-8") as f:
        for s, b, c, v, txt in rows:
            if txt:
                f.write(json.dumps({"text": s, "ref": ref_key((b, c, v)), "order": order[(b, c, v)], "body": txt},
                                   ensure_ascii=False) + "\n")
    print(f"sample: {len(refs)} canonical verses ({expected_and_neighbours} expected+neighbours, "
          f"{lexical_added} lexical hits, {len(refs) - expected_and_neighbours - lexical_added} random); "
          f"{len(rows)} verse texts")
    records(data)


def records(data):
    langs = ",".join(f"'{l}'" for l in RECORD_LANGUAGES)
    lines = psql_rows(
        "SELECT n.slug, n.names, coalesce(n.local_name, n.name), coalesce(n.distinguisher, ''), "
        "coalesce(l.descriptor_line, l.line, '') FROM record_name n "
        "LEFT JOIN record_line l ON l.slug = n.slug AND l.names = n.names AND l.prose = n.names "
        f"WHERE n.names IN ({langs})")
    known = psql_rows(
        "SELECT e.slug, 'eng', k.english, k.ordinal FROM entity_known_for k JOIN entity e ON e.id = k.entity_id "
        "UNION ALL SELECT e.slug, x.language, x.text, k.ordinal FROM entity_known_for_text x "
        "JOIN entity_known_for k ON k.id = x.known_for_id JOIN entity e ON e.id = k.entity_id WHERE x.language = 'ukr'")
    kf = {}
    for slug, lang, text, ordinal in known:
        kf.setdefault((slug, lang), []).append((int(ordinal), text))
    n = 0
    with (data / "records.jsonl").open("w", encoding="utf-8") as f:
        for slug, lang, name, distinguisher, line in lines:
            parts = [line] if line else []
            if lang == "eng" and distinguisher and distinguisher != line:
                parts.append(distinguisher)
            parts += [t for _, t in sorted(kf.get((slug, lang), []))]
            body = f"{name}: " + "; ".join(parts) if parts else name
            f.write(json.dumps({"slug": slug, "lang": lang, "name": name, "body": body}, ensure_ascii=False) + "\n")
            n += 1
    print(f"records: {n} documents")


if __name__ == "__main__":
    {"books": books, "verify": verify, "baseline": baseline, "sample": sample}[sys.argv[1]]()

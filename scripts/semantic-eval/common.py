"""Shared pieces of the semantic search evaluation: the test set, verse addresses, read-only database access."""

import csv
import io
import json
import os
import re
import subprocess
from pathlib import Path

HERE = Path(__file__).resolve().parent
REPO = HERE.parents[1]
QUERIES = REPO / "Resources" / "Essenthos" / "search" / "semantic-queries.json"
BOOKS = HERE / "books.tsv"

TEXTS = ["UBIO", "NPU2022", "KJV", "BSB", "RUSV", "RV1909", "LUTH1912"]
TEXT_LANGUAGE = {"UBIO": "uk", "NPU2022": "uk", "KJV": "en", "BSB": "en", "RUSV": "ru", "RV1909": "es", "LUTH1912": "de"}
RECORD_LANGUAGES = ["eng", "ukr"]
API_LANGUAGE = {"uk": "ukr", "en": "eng", "ru": "rus", "de": "deu", "es": "spa"}


def work_dir() -> Path:
    path = Path(os.environ.get("SEMANTIC_EVAL_WORK", r"C:\Users\timon\Projects\Essenthos\scratchpad\semantic-eval"))
    path.mkdir(parents=True, exist_ok=True)
    return path


def load_queries():
    return [q for q in json.loads(QUERIES.read_text(encoding="utf-8"))["queries"] if q["kind"] != "fact"]


def load_books():
    with BOOKS.open(encoding="utf-8") as f:
        rows = list(csv.reader(f, delimiter="\t"))
    return {slug: int(ordinal) for ordinal, slug in rows[1:]}


def psql_rows(sql: str):
    """One read-only statement through the container's own psql; returns CSV rows. Never prints credentials."""
    script = "SET statement_timeout = '180s';\nSET default_transaction_read_only = on;\n" \
             f"COPY ({sql}) TO STDOUT WITH (FORMAT csv);\n"
    done = subprocess.run(
        ["docker", "exec", "-i", "essenthos-core-db-1", "sh", "-c",
         'psql -X -q -v ON_ERROR_STOP=1 -U "$POSTGRES_USER" -d essenthos_core'],
        input=script.encode("utf-8"), capture_output=True, check=False)
    if done.returncode != 0:
        raise RuntimeError(done.stderr.decode("utf-8", "replace"))
    return list(csv.reader(io.StringIO(done.stdout.decode("utf-8"))))


ADDRESS = re.compile(r"^(\w+) (\d+):(\d+)(?:-(?:(\d+):)?(\d+))?$")


def parse_address(text: str, books):
    """'gen 6:9-8:22' -> ((1, 6, 9), (1, 8, 22)); a single verse is a range of one."""
    m = ADDRESS.match(text)
    if not m or m.group(1) not in books:
        raise ValueError(f"not a canonical address: {text!r} (expected '<book> c:v', 'c:v-v' or 'c:v-c:v')")
    book = books[m.group(1)]
    start = (book, int(m.group(2)), int(m.group(3)))
    if m.group(5) is None:
        return start, start
    end_chapter = int(m.group(4)) if m.group(4) else start[1]
    return start, (book, end_chapter, int(m.group(5)))


def expand(address: str, books, canon_order):
    """Every canonical verse a range covers, by the canonical verse order."""
    start, end = parse_address(address, books)
    if start not in canon_order or end not in canon_order:
        missing = [str(r) for r in (start, end) if r not in canon_order]
        raise ValueError(f"{address}: no such canonical verse {', '.join(missing)}")
    order = canon_order
    lo, hi = order[start], order[end]
    return [r for r, i in order.items() if lo <= i <= hi]


def ref_key(ref):
    return f"{ref[0]}:{ref[1]}:{ref[2]}"

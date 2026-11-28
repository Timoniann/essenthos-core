"""
The AI search exam (FTR-2100): every query of Resources/Essenthos/search/semantic-queries.json put to a running
API's POST /v1/ai/search, and the answers scored.

    python -I scripts/ai-search-exam/exam.py run   --api http://127.0.0.1:5289 --label r1 --cap 2.00 [--only fact] [--limit 20]
    python -I scripts/ai-search-exam/exam.py score --label r1 [--against r0]

run writes one line per query to <work>/<label>.jsonl (work: AI_EXAM_WORK, default ./ai-search-exam) and, for
every question the model answered, a line to the project's Claude API ledger (.claude-api/usage.jsonl of the main
checkout, through scripts/claude_api.py) under the label ai-search-exam-<label>. It stops before the next query
once the run has cost --cap dollars; the API's own balance is the hard stop behind it.

score reads that file and prints, for the fact questions and for the rest apart:
- pages: a card names a page the query expects (a verse in an expected range, an expected record, the expected
  Strong page, event, verse or list);
- answers (fact questions only): right, abstained (found false or no answer), or wrong; a wrong answer that did
  not say the tools lacked it is wrong-confident;
- cost, tokens, rounds and latency per query: mean, median, p95.
"""
import argparse
import csv
import json
import os
import pathlib
import re
import statistics
import sys
import time
import unicodedata
import urllib.error
import urllib.parse
import urllib.request
from concurrent.futures import ThreadPoolExecutor

sys.stdout.reconfigure(encoding="utf-8")
REPO = pathlib.Path(__file__).resolve().parents[2]
SEARCH = REPO / "Resources" / "Essenthos" / "search"
BOOKS = REPO / "scripts" / "semantic-eval" / "books.tsv"
WORK = pathlib.Path(os.environ.get("AI_EXAM_WORK", "ai-search-exam"))
RECORD_ROUTES = {"people", "places", "peoples", "terms", "titles", "objects", "observances", "beings"}


def main_checkout():
    return REPO.parent.parent if REPO.parent.name == ".worktrees" else REPO


def ledger():
    sys.path.insert(0, str(main_checkout() / "scripts"))
    import claude_api  # the main checkout's client: its ledger, its lock (guide claude-api)
    return claude_api


def queries():
    return json.loads((SEARCH / "semantic-queries.json").read_text(encoding="utf-8"))["queries"]


def answers():
    return json.loads((SEARCH / "semantic-answers.json").read_text(encoding="utf-8"))["answers"]


def ask(api, query, lang):
    body = json.dumps({"query": query, "language": lang}).encode("utf-8")
    request = urllib.request.Request(api + "/v1/ai/search", data=body, headers={"Content-Type": "application/json"})
    started = time.monotonic()
    try:
        with urllib.request.urlopen(request, timeout=300) as response:
            result = json.load(response)
    except urllib.error.HTTPError as e:
        result = {"state": f"http-{e.code}", "error": e.read().decode("utf-8", "replace")[:500]}
    result["wallMs"] = int((time.monotonic() - started) * 1000)
    return result


def run(args):
    WORK.mkdir(parents=True, exist_ok=True)
    out = WORK / f"{args.label}.jsonl"
    done = {json.loads(line)["id"] for line in out.open(encoding="utf-8")} if out.exists() else set()
    todo = [q for q in queries() if q["id"] not in done and (args.only is None or (q["kind"] == "fact") == (args.only == "fact"))]
    if args.limit:
        todo = todo[:args.limit]
    client = ledger()
    label = f"ai-search-exam-{args.label}"
    spent = sum(json.loads(line).get("response", {}).get("cost", 0) for line in out.open(encoding="utf-8")) if out.exists() else 0.0
    print(f"{len(todo)} queries to ask, {spent:.4f} USD spent so far under {args.label}, cap {args.cap:.2f}")

    def one(q):
        return q, ask(args.api, q["query"], q["lang"])

    # The first alone, so the cached prefix is written before the rest read it.
    batches = [todo[:1]] + [todo[i:i + args.parallel] for i in range(1, len(todo), args.parallel)]
    with out.open("a", encoding="utf-8") as f, ThreadPoolExecutor(args.parallel) as pool:
        for batch in batches:
            if spent >= args.cap:
                print(f"stopped at the cap: {spent:.4f} USD")
                break
            for q, response in pool.map(one, batch):
                f.write(json.dumps({"id": q["id"], "response": response}, ensure_ascii=False) + "\n")
                f.flush()
                cost = response.get("cost") or 0
                spent += cost
                usage = response.get("usage") or {}
                if cost > 0:
                    client.record(label, response.get("model"), {
                        "input_tokens": usage.get("inputTokens", 0),
                        "output_tokens": usage.get("outputTokens", 0),
                        "cache_read_input_tokens": usage.get("cacheReadTokens", 0),
                        "cache_creation_input_tokens": usage.get("cacheWriteTokens", 0),
                    }, request_id=response.get("id"))
                print(f"{q['id']:12} {response.get('state', '?'):11} {cost:.5f} {response.get('wallMs', 0):6} ms  {(response.get('answer') or '')[:90]!r}")
    print(f"spent {spent:.4f} USD under {args.label}")


# ------------------------------------------------------------------ scoring

def books():
    with BOOKS.open(encoding="utf-8") as f:
        rows = list(csv.reader(f, delimiter="\t"))[1:]
    return {key: int(ordinal) for ordinal, key in rows}


def slugs(api):
    with urllib.request.urlopen(api + "/v1/books", timeout=60) as response:
        data = json.load(response)
    items = data["items"] if isinstance(data, dict) else data
    return {b["ordinal"]: b["slug"] for b in items}


def expected_verses(q, key_to_ordinal, ordinal_to_slug):
    """Every (slug, chapter, verse) a query's verse addresses name."""
    wanted = set()
    for address in q.get("verses", []):
        book, _, place = address.partition(" ")
        slug = ordinal_to_slug[key_to_ordinal[book]]
        first, _, last = place.partition("-")
        c1, v1 = (int(x) for x in first.split(":"))
        if not last:
            c2, v2 = c1, v1
        elif ":" in last:
            c2, v2 = (int(x) for x in last.split(":"))
        else:
            c2, v2 = c1, int(last)
        for c in range(c1, c2 + 1):
            for v in range(v1 if c == c1 else 0, (v2 if c == c2 else 200) + 1):
                wanted.add((slug, c, v))
    return wanted


def page_hit(q, cards, verses):
    chapters = {(s, c) for s, c, _ in verses}
    for card in cards:
        url = card["url"]
        path = url.split("?")[0]
        parts = [p for p in path.split("/") if p]
        if len(parts) == 4 and parts[0] in ("verse", "read") and (parts[1], int(parts[2]), int(parts[3])) in verses:
            return True
        if len(parts) == 3 and parts[0] == "read" and (parts[1], int(parts[2])) in chapters:
            return True
        if len(parts) == 2 and parts[0] in RECORD_ROUTES and parts[1] in q.get("records", []):
            return True
        if url.startswith("/family-tree") and any(f"person={r}" in url for r in q.get("records", [])):
            return True
        for page in q.get("pages", []):
            if path == page or path.startswith(page + "/") or (page == "/concordance" and path == "/concordance") or (page == "/search" and path == "/search"):
                return True
    return False


def holds_number(text, number):
    return re.search(rf"(?<![\d.,]){re.escape(number)}(?![\d])", text.replace(" ", "").replace(" ", " ")) is not None


def fold(text):
    """Lower case without diacritics, so Rachêl is Rachel and Ісаак is Ісаак."""
    return "".join(c for c in unicodedata.normalize("NFD", text.casefold()) if unicodedata.category(c) != "Mn")


def judge(expected, response):
    """right, abstained or wrong; and whether a wrong one was confident."""
    answer = response.get("answer") or ""
    found = response.get("found")
    folded = fold(answer)
    if expected.get("absent"):
        if found is False or holds_number(answer, "0") or re.search(r"\b(not|no|нема|не |немає|нет|kein|ningún|no hay)", folded):
            return "right"
        return "wrong"
    if not answer or found is False:
        return "abstained"
    ok = True
    if "numbers_any" in expected:
        ok &= any(holds_number(answer.replace(",", "").replace(" ", ""), n) for n in expected["numbers_any"])
    for group in expected.get("all", []):
        ok &= any(fold(alias) in folded for alias in group)
    return "right" if ok else "wrong"


def stats(values):
    if not values:
        return "-"
    values = sorted(values)
    p95 = values[min(len(values) - 1, int(round(0.95 * (len(values) - 1))))]
    return f"mean {statistics.mean(values):.4g}, median {statistics.median(values):.4g}, p95 {p95:.4g}"


def score(args):
    rows = [json.loads(line) for line in (WORK / f"{args.label}.jsonl").open(encoding="utf-8")]
    by_id = {q["id"]: q for q in queries()}
    expected = answers()
    key_to_ordinal, ordinal_to_slug = books(), slugs(args.api)
    report = {"label": args.label, "groups": {}}
    detail = []
    for group_name, chosen in (("fact", lambda q: q["kind"] == "fact"), ("semantic", lambda q: q["kind"] not in ("fact", "absent")),
                               ("absent", lambda q: q["kind"] == "absent")):
        group = [r for r in rows if chosen(by_id[r["id"]])]
        if not group:
            continue
        hits, paged, verdicts, costs, prompts, outputs, rounds, latency, states = 0, 0, {}, [], [], [], [], [], {}
        for r in group:
            q, response = by_id[r["id"]], r["response"]
            states[response.get("state")] = states.get(response.get("state"), 0) + 1
            cards = response.get("cards") or []
            expects = bool(q.get("verses") or q.get("records") or q.get("pages"))
            hit = page_hit(q, cards, expected_verses(q, key_to_ordinal, ordinal_to_slug)) if expects else None
            hits += bool(hit)
            paged += expects
            verdict = judge(expected[q["id"]], response) if q["id"] in expected else None
            confident = verdict == "wrong" and response.get("found") is not False and bool(response.get("answer"))
            if verdict:
                verdicts[verdict] = verdicts.get(verdict, 0) + 1
                verdicts["wrong-confident"] = verdicts.get("wrong-confident", 0) + confident
            usage = response.get("usage") or {}
            if not response.get("cached") and response.get("state") in ("answered", "no-answer"):
                costs.append(response.get("cost") or 0)
                prompts.append(usage.get("inputTokens", 0) + usage.get("cacheReadTokens", 0) + usage.get("cacheWriteTokens", 0))
                outputs.append(usage.get("outputTokens", 0))
                rounds.append(usage.get("rounds", 0))
                latency.append(response.get("wallMs", 0) / 1000)
            detail.append({"id": q["id"], "kind": q["kind"], "query": q["query"], "state": response.get("state"), "hit": hit,
                           "verdict": verdict, "confident": confident, "found": response.get("found"), "answer": response.get("answer"),
                           "cards": [c["url"] for c in cards], "tools": [t["tool"] for t in response.get("trace") or []],
                           "unsupported": response.get("unsupportedNumbers"), "cost": response.get("cost")})
        n = len(group)
        report["groups"][group_name] = {
            "queries": n, "states": states,
            "page_hit": f"{hits}/{paged} ({100 * hits / paged:.0f}%)" if paged else None,
            "answers": verdicts or None,
            "cost_usd": stats(costs), "total_usd": round(sum(costs), 4),
            "prompt_tokens": stats(prompts), "output_tokens": stats(outputs), "rounds": stats(rounds), "latency_s": stats(latency),
        }
    (WORK / f"{args.label}.score.json").write_text(json.dumps({"report": report, "detail": detail}, ensure_ascii=False, indent=1), encoding="utf-8")
    print(json.dumps(report, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("command", choices=["run", "score"])
    parser.add_argument("--api", default="http://127.0.0.1:5289")
    parser.add_argument("--label", required=True)
    parser.add_argument("--cap", type=float, default=1.0)
    parser.add_argument("--only", choices=["fact", "semantic"])
    parser.add_argument("--limit", type=int)
    parser.add_argument("--parallel", type=int, default=4)
    arguments = parser.parse_args()
    (run if arguments.command == "run" else score)(arguments)

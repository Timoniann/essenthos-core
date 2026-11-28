"""
The AI search exam's fact questions (FTR-2100): writes them into Resources/Essenthos/search/semantic-queries.json
as kind "fact" and their expected answers into semantic-answers.json beside it, every figure read from the read
API as it stands (GET only).

    python -I scripts/ai-search-exam/facts.py [--api http://127.0.0.1:5279]

Run it again after a corpus release to see whether an expected figure moved (git diff the answers file).
"""
import argparse
import json
import pathlib
import sys
import urllib.parse
import urllib.request

sys.stdout.reconfigure(encoding="utf-8")
REPO = pathlib.Path(__file__).resolve().parents[2]
SEARCH = REPO / "Resources" / "Essenthos" / "search"
API = "http://127.0.0.1:5279"


def get(path, **query):
    url = API + "/v1" + path + ("?" + urllib.parse.urlencode(query) if query else "")
    with urllib.request.urlopen(url, timeout=60) as response:
        return json.load(response)


facts = []


def add(qid, lang, query, expected, pages=(), records=()):
    facts.append({"id": qid, "lang": lang, "query": query, "expected": expected, "pages": list(pages), "records": list(records)})


def render(qid, lang, query, number, text, word):
    d = get(f"/strong/{number}/renderings", corpus=text, take=200)
    exact = sum(r["count"] for r in d["renderings"] if r["text"].lower() == word.lower())
    containing = sum(r["count"] for r in d["renderings"] if word.lower() in r["text"].lower())
    add(qid, lang, query, {"numbers_any": sorted({str(exact), str(containing)}),
                           "source": f"/v1/strong/{number}/renderings?corpus={text}: exactly «{word}» {exact}, "
                                     f"renderings containing it {containing}, of {d['occurrences']} occurrences"},
        pages=[f"/strong/{number}"])


def unrendered(qid, lang, query, number, text):
    d = get(f"/strong/{number}/renderings", corpus=text, take=1)
    add(qid, lang, query, {"numbers_any": [str(d["unrendered"])],
                           "source": f"/v1/strong/{number}/renderings?corpus={text}: unrendered {d['unrendered']} of {d['occurrences']}"},
        pages=[f"/strong/{number}"])


def occurrences(qid, lang, query, number, text):
    d = get(f"/strong/{number}/renderings", corpus=text, take=1)
    add(qid, lang, query, {"numbers_any": [str(d["occurrences"])],
                           "source": f"/v1/strong/{number}/renderings?corpus={text}: {d['occurrences']} occurrences in {d['witness']}"},
        pages=[f"/strong/{number}"])


def word_count(qid, lang, query, text, word):
    every = get("/renderings", corpus=text, word=word)["occurrences"]
    exact = get("/renderings", corpus=text, word=word, exact="true")["occurrences"]
    add(qid, lang, query, {"numbers_any": sorted({str(every), str(exact)}),
                           "source": f"/v1/renderings?corpus={text}&word={word}: every form {every}, this spelling {exact}"},
        pages=["/concordance"])


def relation(qid, lang, query, slug, groups, records, check):
    d = get(f"/entities/{slug}", language="eng")
    have = {(r["type"], r["slug"], bool(r.get("inward"))) for r in d["relationships"]}
    for c in check:
        if c not in have:
            raise SystemExit(f"{qid}: {slug} has no {c}")
    add(qid, lang, query, {"all": groups, "source": f"/v1/entities/{slug}: " + "; ".join(
        f"{t} {s}{' (inward)' if inward else ''}" for t, s, inward in check)}, records=[slug] + records)


def event(qid, lang, query, slug, chronology):
    dates = {x["name"]: x for x in get(f"/events/{slug}", language="eng").get("dates", [])}
    year = dates[chronology]["bceYear"]
    add(qid, lang, query, {"numbers_any": [str(year)], "source": f"/v1/events/{slug}: {chronology} {year} {dates[chronology]['era']}"},
        pages=[f"/events/{slug}"])


def verse(qid, lang, query, text, address, phrase, page):
    said = get("/verses", corpus=text, verses=address)["items"][0]["text"]
    if phrase not in said:
        raise SystemExit(f"{qid}: {address} in {text} does not say {phrase}")
    add(qid, lang, query, {"all": [[phrase]], "source": f"/v1/verses?corpus={text}&verses={address}: {said}"}, pages=[page])


def search_total(qid, lang, query, text, words):
    total = get("/search", corpus=text, q=words, take=1)["total"]
    add(qid, lang, query, {"numbers_any": [str(total)], "source": f"/v1/search?corpus={text}&q={words}: total {total}"}, pages=["/search"])


def strong(qid, lang, query, number, groups, verse_page=None):
    d = get(f"/strong/{number}")
    add(qid, lang, query, {"all": groups, "source": f"/v1/strong/{number}: {d['lemma']} {d['transliteration']}"},
        pages=[f"/strong/{number}"] + ([verse_page] if verse_page else []))


def absent(qid, lang, query, source, records=()):
    add(qid, lang, query, {"absent": True, "source": source}, records=records)


def build():
    render("fact-uk-01", "uk", "скільки разів агапе перекладено як любов", "G26", "UBIO", "любов")
    render("fact-uk-02", "uk", "Скільки разів грецьке слово G26 перекладено словом «любов» у перекладі Огієнка?", "G26", "UBIO", "любов")
    render("fact-en-03", "en", "How many times does the KJV translate agape as charity?", "G26", "KJV", "charity")
    render("fact-en-04", "en", "How many times is G26 translated 'love' in the King James Version?", "G26", "KJV", "love")
    render("fact-ru-05", "ru", "Сколько раз G26 переведено как «любовь» в Синодальном переводе?", "G26", "RUSV", "любовь")
    render("fact-en-06", "en", "How many times is hesed (H2617) rendered 'mercy' in the KJV?", "H2617", "KJV", "mercy")
    render("fact-uk-07", "uk", "Скільки разів логос (G3056) перекладено як «слово» в Огієнка?", "G3056", "UBIO", "слово")
    render("fact-en-08", "en", "How often does the KJV render pistis as faith?", "G4102", "KJV", "faith")
    render("fact-uk-09", "uk", "Скільки разів харис (G5485) перекладено як «благодать» у Біблії Огієнка?", "G5485", "UBIO", "благодать")
    render("fact-de-10", "de", "Wie oft übersetzt die Lutherbibel 1912 G2316 mit „Gott“?", "G2316", "LUTH1912", "Gott")
    render("fact-es-11", "es", "¿Cuántas veces traduce la Reina-Valera G3101 como «discípulos»?", "G3101", "RV1909", "discípulos")
    render("fact-en-12", "en", "How many times is shalom (H7965) translated 'peace' in the KJV?", "H7965", "KJV", "peace")
    unrendered("fact-en-13", "en", "How many occurrences of H7965 have no rendering in the KJV?", "H7965", "KJV")
    occurrences("fact-uk-14", "uk", "Скільки разів слово G26 (агапе) зустрічається в грецькому тексті Нового Завіту?", "G26", "UBIO")
    word_count("fact-uk-15", "uk", "Скільки разів слово «любов» трапляється в перекладі Огієнка?", "UBIO", "любов")
    word_count("fact-en-16", "en", "How many times does the word 'love' occur in the KJV?", "KJV", "love")
    word_count("fact-ru-17", "ru", "Сколько раз слово «любовь» встречается в Синодальном переводе?", "RUSV", "любовь")
    word_count("fact-uk-18", "uk", "Скільки разів у Біблії Огієнка вжито слово «світло»?", "UBIO", "світло")
    relation("fact-uk-19", "uk", "Хто був батьком Йосипа?", "joseph", [["Яків", "Якова", "Jacob"]], ["jacob"], [("son-of", "jacob", False)])
    relation("fact-en-20", "en", "Who was Joseph's mother?", "joseph", [["Rachel"]], ["rachel"], [("son-of", "rachel", False)])
    relation("fact-en-21", "en", "Who was David's father?", "david", [["Jesse"]], ["jesse"], [("son-of", "jesse", False)])
    relation("fact-uk-22", "uk", "Хто мати Соломона?", "solomon", [["Вірсавія", "Вірсавії", "Bathsheba", "Батшева"]], ["bathsheba"],
             [("son-of", "bathsheba", False)])
    relation("fact-ru-23", "ru", "Как звали жену Авраама?", "abram", [["Сарра", "Сарру", "Сара", "Sarah", "Sarai"]], ["sarai"],
             [("husband-of", "sarai", False)])
    relation("fact-en-24", "en", "Who was Abraham's father?", "abram", [["Terah"]], ["terah"], [("son-of", "terah", False)])
    relation("fact-uk-25", "uk", "Як звали синів Ісаака?", "isaac", [["Ісав", "Ісава", "Esau"], ["Яків", "Якова", "Jacob"]], ["esau", "jacob"],
             [("father-of", "esau", False), ("father-of", "jacob", False)])
    relation("fact-de-26", "de", "Wer war die Schwester von Mose?", "moses", [["Mirjam", "Miriam"]], ["miriam"], [("brother-of", "miriam", False)])
    relation("fact-en-27", "en", "Who was Ruth's husband?", "ruth", [["Boaz", "Mahlon"]], ["boaz", "mahlon"],
             [("wife-of", "boaz", False), ("wife-of", "mahlon", False)])
    relation("fact-es-28", "es", "¿Quiénes fueron las esposas de Jacob?", "jacob", [["Lea", "Leah"], ["Raquel", "Rachel"]], ["leah", "rachel"],
             [("wife-of", "leah", True), ("wife-of", "rachel", True)])
    relation("fact-uk-29", "uk", "Хто був батьком Каїна?", "cain", [["Адам", "Adam"]], ["adam"], [("son-of", "adam", False)])
    relation("fact-en-30", "en", "Whose wife was Bathsheba before David?", "bathsheba", [["Uriah"]], ["uriah"], [("wife-of", "uriah", False)])
    relation("fact-ru-31", "ru", "Кто был отцом Мафусаила?", "methuselah", [["Енох", "Еноха", "Enoch"]], ["enoch-2"], [("son-of", "enoch-2", False)])
    relation("fact-en-32", "en", "Who were Naomi's sons?", "naomi", [["Mahlon"], ["Chilion"]], ["mahlon", "chilion"],
             [("mother-of", "mahlon", False), ("mother-of", "chilion", False)])
    relation("fact-uk-33", "uk", "Хто була матір'ю Якова, сина Ісаака?", "jacob", [["Ревека", "Ревеки", "Ревекою", "Rebekah", "Ребека"]], ["rebekah"],
             [("son-of", "rebekah", False)])
    relation("fact-en-34", "en", "Who were the parents of Moses?", "moses", [["Amram"], ["Jochebed"]], ["amram", "jochebed"],
             [("father-of", "amram", True), ("mother-of", "jochebed", True)])
    relation("fact-en-35", "en", "Who was Lot's father?", "lot", [["Haran"]], ["haran"], [("son-of", "haran", False)])
    event("fact-en-36", "en", "In what year was David born according to Ussher?", "birthdavid1", "Ussher")
    event("fact-uk-37", "uk", "Коли був вихід з Єгипту за хронологією Ашшера?", "theexodus", "Ussher")
    event("fact-en-38", "en", "When did the Flood begin by the BibleData chronology?", "beginflood", "BibleData")
    event("fact-ru-39", "ru", "В каком году родился Моисей по хронологии Ашшера?", "birthmoses1", "Ussher")
    event("fact-de-40", "de", "In welchem Jahr wurde Salomo nach der BibleData-Chronologie geboren?", "birthsolomon1", "BibleData")
    verse("fact-en-41", "en", "What does John 11:35 say in the KJV?", "KJV", "john:11:35", "Jesus wept", "/verse/john/11/35")
    verse("fact-uk-42", "uk", "Як звучить 1 Івана 4:8 в перекладі Огієнка?", "UBIO", "1-john:4:8", "Бог є любов", "/verse/1-john/4/8")
    search_total("fact-en-43", "en", "How many verses of the KJV mention Melchizedek?", "KJV", "Melchizedek")
    search_total("fact-uk-44", "uk", "У скількох віршах перекладу Огієнка є слово «світло»?", "UBIO", "світло")
    strong("fact-en-45", "en", "What is the Strong number for agape?", "G26", [["G26"]])
    strong("fact-uk-46", "uk", "Який номер Стронга у слова логос?", "G3056", [["G3056"]])
    strong("fact-en-47", "en", "What Greek word is Strong's G4102?", "G4102", [["πίστις", "pistis", "pístis"]])
    strong("fact-es-48", "es", "¿Qué palabra hebrea es H430 en el diccionario de Strong?", "H430", [["אֱלֹהִים", "elohim", "ĕlôhîym", "Elohim"]])
    strong("fact-uk-49", "uk", "З яким грецьким словом пов'язане «любов» в 1 Івана 4:8 у перекладі Огієнка?", "G26",
           [["G26", "ἀγάπη", "агапе", "agape"]], "/verse/1-john/4/8")
    strong("fact-en-50", "en", "Which Hebrew word does 'beginning' translate in Genesis 1:1 in the KJV?", "H7225",
           [["H7225", "רֵאשִׁית", "reshit", "rêʼshîyth"]], "/verse/genesis/1/1")
    strong("fact-en-51", "en", "Which Greek word is 'wept' in John 11:35 in the KJV?", "G1145", [["G1145", "δακρύω", "ἐδάκρυσεν", "dakryo", "dakrúō"]], "/verse/john/11/35")
    absent("fact-en-52", "en", "How many times does the word 'computer' appear in the KJV?", "/v1/search?corpus=KJV&q=computer: total 0")
    absent("fact-uk-53", "uk", "Скільки разів слово «інтернет» є в перекладі Огієнка?", "/v1/search?corpus=UBIO&q=інтернет: total 0")
    absent("fact-en-54", "en", "What was the name of Rachel's mother?",
           "/v1/entities/rachel and /v1/entities/laban: no mother or wife is recorded; Scripture does not name her", ["rachel", "laban"])
    for text, word in (("KJV", "computer"), ("UBIO", "інтернет")):
        if get("/search", corpus=text, q=word, take=1)["total"] != 0:
            raise SystemExit(f"{word} is in {text} after all")


def laid_out(data):
    """The file as it is kept: its head indented, one query a line."""
    head = {k: v for k, v in data.items() if k != "queries"}
    text = json.dumps(head, ensure_ascii=False, indent=2)[:-2]
    lines = ""
    for i, q in enumerate(data["queries"]):
        if i > 0:
            previous = data["queries"][i - 1]
            group, before = ("fact" if x["kind"] == "fact" else x["lang"] for x in (q, previous))
            lines += ",\n\n" if group != before else ",\n"
        lines += "    " + json.dumps(q, ensure_ascii=False)
    return text + ',\n  "queries": [\n' + lines + "\n  ]\n}\n"


def write():
    queries_path = SEARCH / "semantic-queries.json"
    data = json.loads(queries_path.read_text(encoding="utf-8"))
    data["queries"] = [q for q in data["queries"] if q["kind"] != "fact"]
    data["kinds"]["fact"] = ("a question answered by a number or a fact the site's data gives; scored by the AI search exam "
                             "(scripts/ai-search-exam) against semantic-answers.json, not by the retrieval harness")
    for f in facts:
        entry = {"id": f["id"], "lang": f["lang"], "kind": "fact", "query": f["query"]}
        if f["records"]:
            entry["records"] = f["records"]
        if f["pages"]:
            entry["pages"] = f["pages"]
        entry["source"] = "authored"
        data["queries"].append(entry)
    queries_path.write_text(laid_out(data), encoding="utf-8", newline="\n")
    answers = {
        "about": "Expected answers of the fact questions in semantic-queries.json (FTR-2100), each read from the read API by "
                 "scripts/ai-search-exam/facts.py. numbers_any: the answer holds at least one of these numbers; all: every group "
                 "has one of its spellings in the answer; absent: the data does not hold it, so the right answer says so "
                 "(found false) or gives 0. source: where the figure was read.",
        "answers": {f["id"]: f["expected"] for f in facts},
    }
    (SEARCH / "semantic-answers.json").write_text(json.dumps(answers, ensure_ascii=False, indent=1) + "\n", encoding="utf-8", newline="\n")


if __name__ == "__main__":
    parser = argparse.ArgumentParser()
    parser.add_argument("--api", default=API)
    API = parser.parse_args().api
    build()
    write()
    for f in facts:
        e = f["expected"]
        print(f["id"], e.get("numbers_any") or e.get("all") or "absent", "|", e["source"][:130])
    print(len(facts), "facts")

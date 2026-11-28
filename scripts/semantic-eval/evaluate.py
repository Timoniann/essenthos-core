"""Measure one embedding model on the semantic test set.

    python evaluate.py <model> gpu        # embed the sample on the GPU (fp32), score it, GPU throughput
    python evaluate.py <model> cpu-fp32   # CPU: build throughput (THREADS threads), query latency (1 thread), RAM
    python evaluate.py <model> cpu-int8   # the same for the int8 model, and its query vectors scored against the fp32 sample
    python evaluate.py lexical            # the lexical search's answers (export.py baseline) scored the same way
    python evaluate.py <model> hybrid     # lexical and model answers fused by reciprocal rank (after gpu)
    python evaluate.py <model> all        # gpu, cpu-fp32, cpu-int8, each in its own process so RAM is its own

Results go to <work>/results/<model>.json; report.py turns them into the table.
"""

import json
import os
import statistics
import subprocess
import sys
import time
from pathlib import Path

import numpy as np

from common import TEXT_LANGUAGE, load_queries, load_books, work_dir

os.environ.setdefault("HF_HUB_OFFLINE", "1")
os.environ.setdefault("TOKENIZERS_PARALLELISM", "false")

THREADS = 8
MAX_TOKENS = 256
WINDOW = 3
TASK = ("Given a question, a description or a half-remembered quotation, "
        "retrieve the Bible verse or the encyclopedia entry that answers it")

MODELS = {
    "granite-97m": dict(repo="ibm-granite/granite-embedding-97m-multilingual-r2", params="97M", dims=384,
                        licence="Apache-2.0", int8="onnx", onnx_int8="onnx/model_quint8_avx2.onnx", pooling="cls"),
    "granite-311m": dict(repo="ibm-granite/granite-embedding-311m-multilingual-r2", params="311M", dims=768,
                         licence="Apache-2.0", int8="onnx", onnx_int8="onnx/model_quint8_avx2.onnx", pooling="cls"),
    "e5-large-instruct": dict(repo="intfloat/multilingual-e5-large-instruct", params="560M", dims=1024, licence="MIT",
                              query_prompt=f"Instruct: {TASK}\nQuery: ", int8="onnx-quantize",
                              onnx_fp32="onnx/model.onnx", pooling="mean"),
    "bge-m3": dict(repo="BAAI/bge-m3", params="568M", dims=1024, licence="MIT", int8="onnx-quantize",
                   onnx_fp32="onnx/model.onnx", pooling="cls"),
    "qwen3-0.6b": dict(repo="Qwen/Qwen3-Embedding-0.6B", params="596M", dims=1024, licence="Apache-2.0",
                       query_prompt=f"Instruct: {TASK}\nQuery:", int8="torch"),
    "embeddinggemma-2": dict(repo="google/embeddinggemma-2", params="270M text (740M with vision/audio)", dims=768,
                             licence="Apache-2.0", query_prompt="task: search result | query: ",
                             doc_prompt="title: none | text: ", record_prompt="title: {name} | text: ", int8="torch"),
}


def snapshot(name):
    downloaded = json.loads((work_dir() / "hf-cache" / "downloaded.json").read_text())
    return downloaded[MODELS[name]["repo"]]


# ---------------------------------------------------------------- sample

def load_sample():
    verses = [json.loads(l) for l in (work_dir() / "data" / "verses.jsonl").open(encoding="utf-8")]
    records = [json.loads(l) for l in (work_dir() / "data" / "records.jsonl").open(encoding="utf-8")]
    docs = []
    for v in verses:
        docs.append({"kind": "verse", "key": "v" + v["ref"], "refs": [v["ref"]], "text": v["text"], "body": v["body"]})
    by_text = {}
    for v in verses:
        by_text.setdefault(v["text"], []).append(v)
    for text, rows in by_text.items():
        rows.sort(key=lambda r: r["order"])
        for i in range(len(rows) - WINDOW + 1):
            run = rows[i:i + WINDOW]
            same_chapter = len({r["ref"].rsplit(":", 1)[0] for r in run}) == 1
            consecutive = run[-1]["order"] - run[0]["order"] == WINDOW - 1
            if same_chapter and consecutive:
                docs.append({"kind": "window", "key": "w" + run[0]["ref"], "refs": [r["ref"] for r in run],
                             "text": text, "body": " ".join(r["body"] for r in run)})
    for r in records:
        docs.append({"kind": "record", "key": r["slug"], "refs": [], "text": r["lang"], "body": r["body"],
                     "name": r["name"]})
    return docs


def expected(query, books, order):
    from common import expand
    refs = set()
    for a in query.get("verses", []):
        refs.update(f"{b}:{c}:{v}" for b, c, v in expand(a, books, order))
    return refs, set(query.get("records", []))


def canon_order():
    rows = json.loads((work_dir() / "data" / "canon.json").read_text())
    return {tuple(r): i for i, r in enumerate(rows)}


# ---------------------------------------------------------------- scoring

def rank_of(ranked, refs_of, want, as_records=False):
    for i, key in enumerate(ranked[:10]):
        if (key in want) if as_records else (refs_of[key] & want):
            return i + 1
    return None


def score_lists(per_query):
    """per_query: {id: {"verse_rank": int|None, "record_rank": int|None}} -> rows for the table."""
    queries = {q["id"]: q for q in load_queries()}
    rows = []
    for qid, r in per_query.items():
        q = queries[qid]
        if q["kind"] == "absent":
            continue
        ranks = [x for x in (r.get("verse_rank"), r.get("record_rank")) if x]
        best = min(ranks) if ranks else None
        rows.append({"id": qid, "lang": q["lang"], "kind": q["kind"], "rank": best,
                     "verse_rank": r.get("verse_rank"), "record_rank": r.get("record_rank"),
                     "has_records": bool(q.get("records")), "has_verses": bool(q.get("verses"))})
    return rows


def summarise(rows):
    def agg(sel):
        if not sel:
            return None
        return {"n": len(sel), "recall10": round(100 * sum(1 for r in sel if r["rank"]) / len(sel), 1),
                "mrr": round(sum(1 / r["rank"] for r in sel if r["rank"]) / len(sel), 3)}
    out = {"overall": agg(rows)}
    for lang in sorted({r["lang"] for r in rows}):
        out[f"lang:{lang}"] = agg([r for r in rows if r["lang"] == lang])
    for kind in ["quote", "question", "story", "record"]:
        out[f"kind:{kind}"] = agg([r for r in rows if r["kind"] == kind])
    rec = [r for r in rows if r["has_records"]]
    out["records-only"] = agg([dict(r, rank=r["record_rank"]) for r in rec])
    out["verses-only"] = agg([dict(r, rank=r["verse_rank"]) for r in rows if r["has_verses"]])
    return out


def evaluate_vectors(docs, doc_vecs, query_vecs, with_windows=True):
    books, order = load_books(), canon_order()
    queries = load_queries()
    refs_of = {}
    kinds = np.array([d["kind"] for d in docs])
    keys = [d["key"] for d in docs]
    for d in docs:
        refs_of[d["key"]] = set(d["refs"])
    verse_mask = (kinds == "verse") | ((kinds == "window") if with_windows else False)
    record_mask = kinds == "record"
    per_query, tops, absent_tops = {}, [], []
    for q, qv in zip(queries, query_vecs):
        sims = doc_vecs @ qv
        want_refs, want_records = expected(q, books, order)
        result = {}
        for mask, name, want, as_records in ((verse_mask, "verse", want_refs, False),
                                             (record_mask, "record", want_records, True)):
            idx = np.nonzero(mask)[0]
            best = {}
            for i in idx[np.argsort(-sims[idx])][:400]:
                k = keys[i]
                if k not in best:
                    best[k] = sims[i]
                if len(best) >= 10:
                    break
            ranked = list(best)
            if name == "verse":
                result["top_score"] = float(sims[idx].max())
            if want:
                result[f"{name}_rank"] = rank_of(ranked, refs_of, want, as_records)
            result[f"{name}_top"] = ranked
        per_query[q["id"]] = result
        (absent_tops if q["kind"] == "absent" else tops).append(result["top_score"])
    rows = score_lists(per_query)
    floor = {"absent_top_scores": [round(x, 3) for x in absent_tops],
             "answered_top_score_median": round(statistics.median(tops), 3),
             "answered_top_score_p10": round(float(np.percentile(tops, 10)), 3)}
    return summarise(rows), rows, per_query, floor


# ---------------------------------------------------------------- models

def doc_inputs(name, docs):
    m = MODELS[name]
    out = []
    for d in docs:
        if d["kind"] == "record" and m.get("record_prompt"):
            out.append(m["record_prompt"].format(name=d["name"]) + d["body"])
        else:
            out.append(m.get("doc_prompt", "") + d["body"])
    return out


def query_inputs(name):
    return [MODELS[name].get("query_prompt", "") + q["query"] for q in load_queries()]


def st_model(name, device):
    from sentence_transformers import SentenceTransformer
    model = SentenceTransformer(snapshot(name)["path"], device=device, model_kwargs={"torch_dtype": "float32"})
    model.max_seq_length = MAX_TOKENS
    return model


def encode(model, texts, batch=64):
    return model.encode(texts, batch_size=batch, normalize_embeddings=True, convert_to_numpy=True,
                        show_progress_bar=False).astype(np.float32)


def run_gpu(name):
    import torch
    torch.set_num_threads(4)
    docs = load_sample()
    model = st_model(name, "cuda")
    inputs = doc_inputs(name, docs)
    verse_idx = [i for i, d in enumerate(docs) if d["kind"] == "verse"]
    encode(model, inputs[:256])
    torch.cuda.synchronize()
    t = time.perf_counter()
    verse_vecs = encode(model, [inputs[i] for i in verse_idx])
    torch.cuda.synchronize()
    gpu_rate = len(verse_idx) / (time.perf_counter() - t)
    rest_idx = [i for i, d in enumerate(docs) if d["kind"] != "verse"]
    rest_vecs = encode(model, [inputs[i] for i in rest_idx])
    vecs = np.zeros((len(docs), verse_vecs.shape[1]), dtype=np.float32)
    vecs[verse_idx] = verse_vecs
    vecs[rest_idx] = rest_vecs
    qv = encode(model, query_inputs(name))
    out_dir = work_dir() / "emb" / name
    out_dir.mkdir(parents=True, exist_ok=True)
    np.save(out_dir / "docs.npy", vecs)
    np.save(out_dir / "queries-fp32.npy", qv)
    summary, rows, per_query, floor = evaluate_vectors(docs, vecs, qv)
    summary_v, _, _, _ = evaluate_vectors(docs, vecs, qv, with_windows=False)
    counts = {k: sum(1 for d in docs if d["kind"] == k) for k in ("verse", "window", "record")}
    save(name, gpu={"verses_per_s": round(gpu_rate, 1), "device": torch.cuda.get_device_name(0),
                    "peak_vram_mb": round(torch.cuda.max_memory_allocated() / 2**20)},
         sample=counts, fp32=summary, fp32_verses_without_windows=summary_v, floor=floor,
         rows=rows, tops={k: {"verse": v.get("verse_top"), "record": v.get("record_top")} for k, v in per_query.items()})


class OnnxEncoder:
    """onnxruntime and the tokenizers library only, as a server process would hold them (no torch)."""

    def __init__(self, name, path):
        import onnxruntime as ort
        from tokenizers import Tokenizer
        self.tok = Tokenizer.from_file(str(Path(snapshot(name)["path"]) / "tokenizer.json"))
        self.tok.enable_truncation(max_length=MAX_TOKENS)
        self.tok.enable_padding()
        self.pooling = MODELS[name]["pooling"]
        self.path = path
        self.ort = ort
        self.session = None

    def threads(self, n):
        opts = self.ort.SessionOptions()
        opts.intra_op_num_threads = n
        opts.inter_op_num_threads = 1
        self.session = self.ort.InferenceSession(str(self.path), opts, providers=["CPUExecutionProvider"])
        self.names = {i.name for i in self.session.get_inputs()}

    def encode(self, texts, batch=32):
        out = []
        for i in range(0, len(texts), batch):
            encs = self.tok.encode_batch(texts[i:i + batch])
            ids = np.array([e.ids for e in encs], dtype=np.int64)
            mask = np.array([e.attention_mask for e in encs], dtype=np.int64)
            feed = {"input_ids": ids, "attention_mask": mask}
            if "token_type_ids" in self.names:
                feed["token_type_ids"] = np.zeros_like(ids)
            hidden = self.session.run(None, {k: v for k, v in feed.items() if k in self.names})[0]
            if hidden.ndim == 2:
                v = hidden
            elif self.pooling == "cls":
                v = hidden[:, 0]
            else:
                m = mask[..., None].astype(np.float32)
                v = (hidden * m).sum(1) / m.sum(1)
            out.append(v / np.linalg.norm(v, axis=1, keepdims=True))
        return np.concatenate(out).astype(np.float32)


def int8_onnx_path(name):
    m = MODELS[name]
    if m["int8"] == "onnx":
        return Path(snapshot(name)["path"]) / m["onnx_int8"]
    target = work_dir() / "onnx" / f"{name}-int8.onnx"
    if not target.exists():
        import shutil
        from onnxruntime.quantization import QuantType, quantize_dynamic
        source = Path(snapshot(name)["path"]) / m["onnx_fp32"]
        real = work_dir() / "onnx" / f"{name}-fp32"  # the ONNX checker refuses external data behind the HF cache's symlinks
        real.mkdir(parents=True, exist_ok=True)
        for f in source.parent.iterdir():
            if f.name.startswith(source.stem):
                shutil.copyfile(f.resolve(), real / f.name)
        quantize_dynamic(str(real / source.name), str(target), weight_type=QuantType.QInt8)
        shutil.rmtree(real)
    return target


class TorchEncoder:
    def __init__(self, name, int8):
        import torch
        self.torch = torch
        self.model = st_model(name, "cpu")
        if int8:
            import gc
            torch.ao.quantization.quantize_dynamic(self.model, {torch.nn.Linear}, dtype=torch.qint8, inplace=True)
            gc.collect()

    def threads(self, n):
        self.torch.set_num_threads(n)

    def encode(self, texts, batch=32):
        with self.torch.inference_mode():
            return encode(self.model, texts, batch)


def run_cpu(name, precision):
    import psutil
    proc = psutil.Process()
    queries = query_inputs(name)
    rss_start = proc.memory_info().rss
    if precision == "int8" and MODELS[name]["int8"].startswith("onnx"):
        path = int8_onnx_path(name)
        rss_start = proc.memory_info().rss
        enc = OnnxEncoder(name, path)
        engine = "onnxruntime int8 (dynamic) + tokenizers"
        model_bytes = path.stat().st_size
    else:
        import sentence_transformers  # noqa: F401  (the runtime, measured apart from the model)
        rss_start = proc.memory_info().rss
        enc = TorchEncoder(name, precision == "int8")
        engine = "torch int8 (dynamic, Linear layers)" if precision == "int8" else "torch fp32"
        model_bytes = snapshot(name)["bytes"] if precision == "fp32" else None
    enc.threads(1)
    for q in queries[:5]:
        enc.encode([q], 1)
    lat, qv = [], []
    for q in queries:
        t = time.perf_counter()
        qv.append(enc.encode([q], 1)[0])
        lat.append((time.perf_counter() - t) * 1000)
    mem = proc.memory_info()
    serving_peak = getattr(mem, "peak_wset", mem.rss)
    serving_now = mem.rss
    enc.threads(THREADS)
    docs = load_sample()
    verses = [d for d in docs if d["kind"] == "verse"]
    pick = verses[::max(1, len(verses) // 512)][:512]
    texts = doc_inputs(name, pick)
    enc.encode(texts[:32])
    t = time.perf_counter()
    enc.encode(texts)
    cpu_rate = len(texts) / (time.perf_counter() - t)
    result = {"engine": engine, "threads_build": THREADS, "verses_per_s": round(cpu_rate, 1),
              "query_ms_median": round(statistics.median(lat), 1), "query_ms_p95": round(float(np.percentile(lat, 95)), 1),
              "peak_rss_mb": round(serving_peak / 2**20), "rss_serving_mb": round(serving_now / 2**20),
              "runtime_before_model_mb": round(rss_start / 2**20)}
    if model_bytes:
        result["model_file_mb"] = round(model_bytes / 1e6)
    if precision == "int8":
        vecs = np.load(work_dir() / "emb" / name / "docs.npy")
        qv = np.stack(qv)
        summary, rows, _, _ = evaluate_vectors(docs, vecs, qv)
        result["quality_int8_queries_over_fp32_sample"] = summary
        result["rows"] = rows
    save(name, **{f"cpu_{precision}": result})


def run_lexical():
    baseline = json.loads((work_dir() / "data" / "baseline.json").read_text(encoding="utf-8"))
    books, order = load_books(), canon_order()
    per_query = {}
    for q in load_queries():
        hit = baseline[q["id"]]
        want_refs, want_records = expected(q, books, order)
        r = {}
        if want_refs:
            r["verse_rank"] = rank_of(hit["verses"], {k: {k} for k in hit["verses"]}, want_refs)
        if want_records:
            r["record_rank"] = rank_of(hit["records"], None, want_records, as_records=True)
        per_query[q["id"]] = r
    rows = score_lists(per_query)
    empty = sum(1 for q in load_queries() if q["kind"] != "absent" and not baseline[q["id"]]["verses"])
    save("lexical", fp32=summarise(rows), rows=rows, nothing_found=empty)


RRF_K = 60


def run_hybrid(name):
    """Reciprocal-rank fusion of the lexical answers and the model's (fp32), on canonical verses and record slugs."""
    data = json.loads((work_dir() / "results" / f"{name}.json").read_text(encoding="utf-8"))
    baseline = json.loads((work_dir() / "data" / "baseline.json").read_text(encoding="utf-8"))
    books, order = load_books(), canon_order()
    rows_by_index = sorted(order, key=order.get)

    def verses_of(key):
        b, c, v = (int(x) for x in key[1:].split(":"))
        if key[0] == "v":
            return [f"{b}:{c}:{v}"]
        i = order[(b, c, v)]
        return [f"{r[0]}:{r[1]}:{r[2]}" for r in rows_by_index[i:i + WINDOW]]

    def fuse(*lists):
        score = {}
        for lst in lists:
            for rank, key in enumerate(lst):
                score[key] = score.get(key, 0) + 1 / (RRF_K + rank + 1)
        return sorted(score, key=lambda k: -score[k])

    per_query = {}
    for q in load_queries():
        want_refs, want_records = expected(q, books, order)
        semantic = []
        for key in data["tops"][q["id"]]["verse"] or []:
            semantic += [r for r in verses_of(key) if r not in semantic]
        lex = baseline[q["id"]]
        r = {}
        if want_refs:
            fused = fuse(lex["verses"], semantic)
            r["verse_rank"] = rank_of(fused, {k: {k} for k in fused}, want_refs)
        if want_records:
            fused = fuse(lex["records"], data["tops"][q["id"]]["record"] or [])
            r["record_rank"] = rank_of(fused, None, want_records, as_records=True)
        per_query[q["id"]] = r
    save(name, hybrid=summarise(score_lists(per_query)))


def save(name, **parts):
    path = work_dir() / "results" / f"{name}.json"
    path.parent.mkdir(parents=True, exist_ok=True)
    data = json.loads(path.read_text()) if path.exists() else {}
    if name in MODELS:
        m = MODELS[name]
        data["model"] = {k: m[k] for k in ("repo", "params", "dims", "licence")}
        data["model"]["revision"] = snapshot(name)["revision"]
        data["model"]["download_mb"] = round(snapshot(name)["bytes"] / 1e6)
    data.update(parts)
    path.write_text(json.dumps(data, ensure_ascii=False, indent=1))


if __name__ == "__main__":
    if sys.argv[1] == "lexical":
        run_lexical()
    elif sys.argv[2] == "hybrid":
        run_hybrid(sys.argv[1])
    elif sys.argv[2] == "all":
        for stage in ("gpu", "hybrid", "cpu-fp32", "cpu-int8"):
            done = subprocess.run([sys.executable, __file__, sys.argv[1], stage], cwd=Path(__file__).parent)
            if done.returncode:
                sys.exit(done.returncode)
    elif sys.argv[2] == "gpu":
        run_gpu(sys.argv[1])
    else:
        run_cpu(sys.argv[1], sys.argv[2].split("-")[1])

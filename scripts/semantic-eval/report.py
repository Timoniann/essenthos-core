"""Turn <work>/results/*.json into the comparison tables (Markdown) and one combined results file.

    python report.py            # prints the tables; writes <work>/results/semantic-eval-results.json and .md
"""

import json

from common import work_dir

ORDER = ["lexical", "granite-97m", "granite-311m", "embeddinggemma-2", "e5-large-instruct", "bge-m3", "qwen3-0.6b"]
VECTORS = 300_000


def cell(summary, key, metric="recall10"):
    s = (summary or {}).get(key)
    return "–" if not s else (f"{s[metric]:.0f}" if metric == "recall10" else f"{s[metric]:.2f}")


def main():
    results = {}
    for name in ORDER:
        path = work_dir() / "results" / f"{name}.json"
        if path.exists():
            results[name] = json.loads(path.read_text(encoding="utf-8"))
    lines = []
    langs = ["uk", "en", "ru", "de", "es"]
    kinds = ["quote", "question", "story", "record"]
    lines.append("**Quality** (recall@10 % / MRR; fp32 vectors; verses + 3-verse windows + records)\n")
    lines.append("| Model | all R@10 | all MRR | " + " | ".join(langs) + " | " + " | ".join(kinds)
                 + " | record page found | int8 R@10 / MRR | hybrid (RRF with lexical) R@10 / MRR |")
    lines.append("|---" * (7 + len(langs) + len(kinds)) + "|")
    for name, r in results.items():
        s = r["fp32"]
        int8 = (r.get("cpu_int8") or {}).get("quality_int8_queries_over_fp32_sample")
        int8_cell = f"{int8['overall']['recall10']:.0f} / {int8['overall']['mrr']:.2f}" if int8 else "–"
        h = r.get("hybrid")
        hybrid_cell = f"{h['overall']['recall10']:.0f} / {h['overall']['mrr']:.2f}" if h else "–"
        lines.append(f"| {name} | {cell(s, 'overall')} | {cell(s, 'overall', 'mrr')} | "
                     + " | ".join(cell(s, f"lang:{l}") for l in langs) + " | "
                     + " | ".join(cell(s, f"kind:{k}") for k in kinds)
                     + f" | {cell(s, 'records-only')} | {int8_cell} | {hybrid_cell} |")
    lines.append("\n**Cost** (workstation: Ryzen 9 9950X, RTX 5060 Ti; query latency on one thread; build on "
                 f"{8} threads)\n")
    lines.append("| Model | params | dims | download MB | RAM fp32 MB (torch; runtime alone) | RAM int8 MB (serving / peak) "
                 "| int8 engine | query ms fp32 | query ms int8 | CPU verses/s fp32 | CPU verses/s int8 | GPU verses/s "
                 "| full build on GPU | vectors 300k halfvec | licence |")
    lines.append("|---" * 15 + "|")
    for name, r in results.items():
        if name == "lexical":
            continue
        m, f, i, g = r["model"], r.get("cpu_fp32", {}), r.get("cpu_int8", {}), r.get("gpu", {})
        build = f"{VECTORS / g['verses_per_s'] / 60:.0f} min" if g.get("verses_per_s") else "–"
        store = f"{VECTORS * m['dims'] * 2 / 2**20:.0f} MB"
        engine = "ONNX" if "onnx" in i.get("engine", "") else "torch"
        # torch's dynamic int8 keeps repacked copies and does not return freed memory: not what a server would hold
        int8_ram = f"{i.get('rss_serving_mb', '–')} / {i.get('peak_rss_mb', '–')}" if engine == "ONNX" else "not representative"
        lines.append(f"| {name} | {m['params']} | {m['dims']} | {m['download_mb']} | "
                     f"{f.get('rss_serving_mb', '–')} ({f.get('runtime_before_model_mb', '–')}) | "
                     f"{int8_ram} | {engine} | "
                     f"{f.get('query_ms_median', '–')} | {i.get('query_ms_median', '–')} | "
                     f"{f.get('verses_per_s', '–')} | {i.get('verses_per_s', '–')} | {g.get('verses_per_s', '–')} | "
                     f"{build} | {store} | {m['licence']} |")
    text = "\n".join(lines)
    (work_dir() / "results" / "semantic-eval-results.md").write_text(text, encoding="utf-8")
    (work_dir() / "results" / "semantic-eval-results.json").write_text(
        json.dumps(results, ensure_ascii=False, indent=1), encoding="utf-8")
    print(text)


if __name__ == "__main__":
    main()

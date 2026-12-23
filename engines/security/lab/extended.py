"""Evaluasi lanjutan eksperimen A-D dari rekaman yang sudah di-commit (tanpa memanggil model lagi).

    python -m lab.extended --units <run>/units.jsonl --results research/results/<id> --out <folder>

Masukan: `units.jsonl` hasil `lab.run dataset` (dibangun ulang dari commit dan versi pemindai yang dipin di
dataset-manifest) dan rekaman analisis `analyses/condition-{B,C}/<model>/*.jsonl.gz`.
Keluaran: `extended.json` dan tabel CSV. Semua angka dihitung dari rekaman; tidak ada nilai yang diisi manual.

Kelas positif = kerentanan nyata (label TP). "Pertahankan" = diprediksi positif (lihat lab.metrics).
"""

from __future__ import annotations

import argparse
import csv
import gzip
import json
import math
from collections import Counter, defaultdict
from collections.abc import Sequence
from pathlib import Path
from typing import Any

import numpy as np

from lab import benchmark, metrics
from lab.benchmark import Unit
from lab.run import SEED, _rank, hypothesis

CONDITIONS = ("B", "C")


def load_records(results: Path, condition: str, model: str) -> dict[str, dict[str, Any]]:
    folder = results / "analyses" / f"condition-{condition}" / model.replace(":", "_")
    out: dict[str, dict[str, Any]] = {}
    for f in sorted(folder.glob("shard-*.jsonl.gz")):
        with gzip.open(f, "rt", encoding="utf-8") as fh:
            for line in fh:
                if line.strip():
                    rec = json.loads(line)
                    out[rec["subject"]["finding_id"]] = rec
    return out


# ------------------------------------------------------------------ klasifikasi


def classification(labels: Sequence[bool], keep: Sequence[bool]) -> dict[str, float | int | None]:
    c = metrics.confusion(labels, keep)
    tp, fp, fn, tn = c["tp_kept"], c["fp_kept"], c["tp_filtered"], c["fp_filtered"]
    n = tp + fp + fn + tn

    def div(a: float, b: float) -> float | None:
        return round(a / b, 4) if b else None

    precision, recall = div(tp, tp + fp), div(tp, tp + fn)
    f1 = div(2 * tp, 2 * tp + fp + fn)
    mcc_den = math.sqrt((tp + fp) * (tp + fn) * (tn + fp) * (tn + fn))
    return {
        "n": n,
        "tp": tp,
        "fp": fp,
        "fn": fn,
        "tn": tn,
        "accuracy": div(tp + tn, n),
        "precision": precision,
        "recall": recall,
        "f1": f1,
        "fpr": div(fp, fp + tn),
        "fnr": div(fn, fn + tp),
        "specificity": div(tn, tn + fp),
        "mcc": round((tp * tn - fp * fn) / mcc_den, 4) if mcc_den else 0.0,
    }


def bootstrap(labels: list[bool], keep: list[bool], samples: int) -> dict[str, list[float]]:
    rng = np.random.default_rng(SEED)
    y, k = np.array(labels), np.array(keep)
    keys = ("accuracy", "precision", "recall", "f1", "fpr", "fnr")
    acc: dict[str, list[float]] = {key: [] for key in keys}
    for _ in range(samples):
        idx = rng.integers(0, len(y), len(y))
        m = classification(list(y[idx]), list(k[idx]))
        for key in keys:
            v = m[key]
            if v is not None:
                acc[key].append(float(v))
    return {
        key: [round(float(np.percentile(v, 2.5)), 4), round(float(np.percentile(v, 97.5)), 4)]
        for key, v in acc.items()
        if v
    }


def keep_rule(hyp: str | None, rule: str) -> bool:
    if rule == "filter_fp":  # aturan utama eksperimen
        return hyp != "likely_false_positive"
    if rule == "filter_fp_and_insufficient":  # sensitivitas: abstain juga disaring
        return hyp not in ("likely_false_positive", "insufficient_evidence")
    raise ValueError(rule)


def classification_block(
    units: list[Unit], hyps: dict[str, dict[str, str | None]], samples: int, label_attr: str = "label"
) -> dict[str, Any]:
    labels = [getattr(u, label_attr) == "TP" for u in units]
    out: dict[str, Any] = {}
    out["A_scanner"] = {
        **classification(labels, [True] * len(units)),
        "ci95": bootstrap(labels, [True] * len(units), samples),
    }
    for c in CONDITIONS:
        for rule in ("filter_fp", "filter_fp_and_insufficient"):
            keep = [keep_rule(hyps[c].get(u.unit_id), rule) for u in units]
            out[f"{c}_{rule}"] = {**classification(labels, keep), "ci95": bootstrap(labels, keep, samples)}
        dec = [(y, hyps[c].get(u.unit_id)) for y, u in zip(labels, units, strict=True)]
        dec = [(y, h) for y, h in dec if h in ("likely_true_positive", "likely_false_positive")]
        out[f"{c}_decisive_only"] = {
            "coverage": round(len(dec) / len(units), 4),
            **classification([y for y, _ in dec], [h == "likely_true_positive" for _, h in dec]),
        }
    correct_a = list(labels)  # A mempertahankan semua: benar tepat pada TP
    out["mcnemar_vs_A"] = {}
    for c in CONDITIONS:
        for rule in ("filter_fp", "filter_fp_and_insufficient"):
            keep = [keep_rule(hyps[c].get(u.unit_id), rule) for u in units]
            out["mcnemar_vs_A"][f"{c}_{rule}"] = metrics.mcnemar_exact(
                correct_a, [y == k for y, k in zip(labels, keep, strict=True)]
            )
    return out


def breakdown(units: list[Unit], hyps: dict[str, dict[str, str | None]], key: str) -> list[dict[str, Any]]:
    groups: dict[str, list[Unit]] = defaultdict(list)
    for u in units:
        g = "+".join(sorted(u.tools)) if key == "tools" else str(getattr(u, key))
        groups[g].append(u)
    rows = []
    for g, us in sorted(groups.items()):
        labels = [u.label == "TP" for u in us]
        row: dict[str, Any] = {key: g, "n": len(us), "tp": sum(labels), "fp": len(us) - sum(labels)}
        for c in CONDITIONS:
            m = classification(labels, [keep_rule(hyps[c].get(u.unit_id), "filter_fp") for u in us])
            row[f"{c}_fp_filtered"] = m["tn"]
            row[f"{c}_tp_filtered"] = m["fn"]
            row[f"{c}_precision"] = m["precision"]
            row[f"{c}_recall"] = m["recall"]
        rows.append(row)
    return rows


# ------------------------------------------------------------------ retrieval (rujukan kondisi C)


def retrieval_block(units: list[Unit], rec_c: dict[str, dict[str, Any]]) -> dict[str, Any]:
    """Precision@k dan hit@k atas rujukan yang benar-benar diberikan ke model di kondisi C.

    Relevan = chunk memetakan CWE kategori uji (proksi; bukan penilaian manusia). Recall@k tidak dihitung:
    jumlah chunk relevan di seluruh basis pengetahuan tidak tercatat dalam rekaman.
    """
    by_unit = {u.unit_id: u for u in units}
    ks = (1, 2, 3, 4)
    prec: dict[int, list[float]] = {k: [] for k in ks}
    hit: dict[int, list[float]] = {k: [] for k in ks}
    cited_rel, cited_total, uncited_rel, uncited_total = 0, 0, 0, 0
    first_rel_rank: list[int] = []
    for uid, rec in rec_c.items():
        u = by_unit.get(uid)
        if u is None:
            continue
        refs = sorted(rec.get("references") or [], key=lambda r: int(str(r["id"]).lstrip("R")))
        rel = [int(u.expected_cwe in (r.get("cwe_ids") or [])) for r in refs]
        for k in ks:
            top = rel[:k]
            if len(top) == k:
                prec[k].append(sum(top) / k)
            hit[k].append(float(any(top)))
        first_rel_rank.append(next((i for i, r in enumerate(rel, 1) if r), 0))
        for r, ok in zip(refs, rel, strict=True):
            if r.get("cited"):
                cited_total += 1
                cited_rel += ok
            else:
                uncited_total += 1
                uncited_rel += ok
    return {
        "relevance": "chunk cwe_ids contain the test category CWE (proxy, not human judgement)",
        "units": len(first_rel_rank),
        "precision_at_k": {k: round(float(np.mean(v)), 4) for k, v in prec.items() if v},
        "hit_at_k": {k: round(float(np.mean(v)), 4) for k, v in hit.items() if v},
        "mrr_at_4": round(float(np.mean([1 / r if r else 0 for r in first_rel_rank])), 4),
        "no_relevant_in_top4": sum(1 for r in first_rel_rank if r == 0),
        "cited_relevance_rate": round(cited_rel / cited_total, 4) if cited_total else None,
        "uncited_relevance_rate": round(uncited_rel / uncited_total, 4) if uncited_total else None,
        "recall_at_k": "not computed: total relevant chunks per query not recorded",
    }


# ------------------------------------------------------------------ peringkat


def ndcg_full(rel: Sequence[int]) -> float | None:
    dcg = sum(r / math.log2(i + 1) for i, r in enumerate(rel, start=1))
    ideal = sum(1 / math.log2(i + 1) for i in range(1, sum(rel) + 1))
    return round(dcg / ideal, 4) if ideal else None


def spearman(a: Sequence[float], b: Sequence[float]) -> float | None:
    from scipy.stats import spearmanr  # type: ignore[import-untyped]

    r = spearmanr(a, b)
    v = float(r.statistic)
    return None if math.isnan(v) else round(v, 4)


def kendall(a: Sequence[float], b: Sequence[float]) -> float | None:
    from scipy.stats import kendalltau

    v = float(kendalltau(a, b).statistic)
    return None if math.isnan(v) else round(v, 4)


VARIANTS = {
    "A_severity_only": ("severity_only", "equal", False, None),
    "prio_v1_no_ai": ("prio_v1", "equal", False, None),
    "topsis_no_ai": ("topsis", "equal", False, None),
    "topsis_entropy_no_ai": ("topsis", "entropy", False, None),
    "topsis_with_B": ("topsis", "equal", True, "B"),
    "D_topsis_with_C": ("topsis", "equal", True, "C"),
    "D_topsis_entropy_with_C": ("topsis", "entropy", True, "C"),
}


def ranking_block(units: list[Unit], hyps: dict[str, dict[str, str | None]]) -> dict[str, Any]:
    label = {u.unit_id: int(u.label == "TP") for u in units}
    orders: dict[str, list[str]] = {}
    out: dict[str, Any] = {"variants": {}, "agreement_spearman": {}, "agreement_kendall": {}}
    for name, (method, weighting, use_ai, cond) in VARIANTS.items():
        order = _rank(units, hyps[cond] if cond else {}, method, weighting, use_ai)
        orders[name] = order
        rel = [label[i] for i in order]
        pos = {fid: i for i, fid in enumerate(order, start=1)}
        ids = [u.unit_id for u in units]
        out["variants"][name] = {
            **metrics.ranking_scores(rel),
            "ndcg_full": ndcg_full(rel),
            # Spearman antara posisi peringkat dan label biner (negatif = TP cenderung di atas).
            "spearman_rank_vs_label": spearman([pos[i] for i in ids], [label[i] for i in ids]),
        }
    # Baseline urutan acak: AP dan NDCG yang diharapkan bila peringkat tidak membawa informasi apa pun.
    rng = np.random.default_rng(SEED)
    lab_arr = np.array([label[u.unit_id] for u in units])
    rand = [metrics.ranking_scores(list(rng.permutation(lab_arr))) for _ in range(2000)]
    out["random_order_baseline"] = {
        key: {
            "mean": round(float(np.mean([r[key] for r in rand if r[key] is not None])), 4),
            "p2_5": round(float(np.percentile([r[key] for r in rand if r[key] is not None], 2.5)), 4),
            "p97_5": round(float(np.percentile([r[key] for r in rand if r[key] is not None], 97.5)), 4),
        }
        for key in ("average_precision", "ndcg@10", "ndcg@25", "ndcg@50")
    }
    out["prevalence"] = round(float(lab_arr.mean()), 4)
    names = list(orders)
    ids = [u.unit_id for u in units]
    for i, a in enumerate(names):
        for b in names[i + 1 :]:
            pa = {fid: k for k, fid in enumerate(orders[a])}
            pb = {fid: k for k, fid in enumerate(orders[b])}
            key = f"{a}~{b}"
            out["agreement_spearman"][key] = spearman([pa[x] for x in ids], [pb[x] for x in ids])
            out["agreement_kendall"][key] = kendall([pa[x] for x in ids], [pb[x] for x in ids])
    return out


# ------------------------------------------------------------------ efisiensi dan analisis kesalahan


def efficiency_block(recs: dict[str, dict[str, dict[str, Any]]]) -> dict[str, Any]:
    out: dict[str, Any] = {}
    for c, rr in recs.items():
        wall = [float(r["wall_ms"]) for r in rr.values() if r.get("wall_ms") is not None]
        usage = [u for r in rr.values() for u in (r.get("usage") or [])]
        pt = [float(u["prompt_tokens"]) for u in usage if u.get("prompt_tokens") is not None]
        ot = [float(u["output_tokens"]) for u in usage if u.get("output_tokens") is not None]
        attempts = Counter(int(r.get("attempts") or 0) for r in rr.values())
        out[c] = {
            "records": len(rr),
            "failed": sum(1 for r in rr.values() if r.get("status") != "completed"),
            "attempts": dict(sorted(attempts.items())),
            "wall_s_median": round(float(np.median(wall)) / 1000, 1),
            "wall_s_p90": round(float(np.percentile(wall, 90)) / 1000, 1),
            "wall_s_max": round(max(wall) / 1000, 1),
            "wall_hours_total": round(sum(wall) / 3_600_000, 2),
            "prompt_tokens_median": float(np.median(pt)),
            "output_tokens_median": float(np.median(ot)),
            "prompt_tokens_total": int(sum(pt)),
            "output_tokens_total": int(sum(ot)),
            "data_left_device": sum(1 for r in rr.values() if r.get("data_left_device")),
        }
    return out


def errors_block(units: list[Unit], recs: dict[str, dict[str, dict[str, Any]]]) -> list[dict[str, Any]]:
    """Kesalahan triase kondisi B dan C: TP yang disaring dan FP yang dipertahankan dengan keyakinan."""
    rows = []
    for u in units:
        for c, rr in recs.items():
            rec = rr.get(u.unit_id)
            h = hypothesis(rec)
            kind = None
            if u.label == "TP" and h == "likely_false_positive":
                kind = "tp_filtered"
            elif u.label == "FP" and h == "likely_true_positive":
                kind = "fp_kept_confident"
            if kind is None:
                continue
            assert rec is not None
            g = rec.get("grounding") or {}
            rows.append(
                {
                    "condition": c,
                    "error": kind,
                    "unit_id": u.unit_id,
                    "test_case": u.test_case,
                    "category": u.category,
                    "expected_cwe": u.expected_cwe,
                    "reported_cwe": ";".join(str(x) for x in u.cwe_ids),
                    "tools": "+".join(sorted(u.tools)),
                    "rules": ";".join(r.split(".")[-1] for r in u.rule_ids),
                    "citation_validity": g.get("citation_validity"),
                    "rationale": str(rec["output"]["assessment"].get("rationale", ""))[:300].replace(
                        "\n", " "
                    ),
                }
            )
    return rows


def write_csv(path: Path, rows: list[dict[str, Any]]) -> None:
    if not rows:
        path.write_text("")
        return
    with path.open("w", newline="", encoding="utf-8") as fh:
        w = csv.DictWriter(fh, fieldnames=list(rows[0]))
        w.writeheader()
        w.writerows(rows)


def main(argv: list[str] | None = None) -> None:
    p = argparse.ArgumentParser(description=__doc__)
    p.add_argument("--units", required=True)
    p.add_argument("--results", required=True)
    p.add_argument("--model", default="qwen3:4b")
    p.add_argument("--out", required=True)
    p.add_argument("--bootstrap", type=int, default=2000)
    a = p.parse_args(argv)
    results, out = Path(a.results), Path(a.out)
    out.mkdir(parents=True, exist_ok=True)
    all_units = benchmark.load(Path(a.units))
    recs = {c: load_records(results, c, a.model) for c in CONDITIONS}
    units = [
        u for u in all_units if u.label in ("TP", "FP") and all(u.unit_id in recs[c] for c in CONDITIONS)
    ]
    hyps = {c: {k: hypothesis(r) for k, r in recs[c].items()} for c in CONDITIONS}
    manifest = json.loads((results / "dataset-manifest.json").read_text())
    rebuilt = Counter(u.label for u in all_units)
    secondary_units = [
        u
        for u in all_units
        if u.label_secondary in ("TP", "FP") and all(u.unit_id in recs[c] for c in CONDITIONS)
    ]
    result: dict[str, Any] = {
        "reproduction": {
            "units_rebuilt": len(all_units),
            "labels_rebuilt": {k: rebuilt.get(k, 0) for k in ("TP", "FP", "unscored")},
            "labels_manifest": manifest["labels"],
            "units_manifest": manifest["units"],
            "records_matched": {c: sum(1 for u in units if u.unit_id in recs[c]) for c in CONDITIONS},
        },
        "hypotheses": {c: dict(Counter(hyps[c][u.unit_id] for u in units)) for c in CONDITIONS},
        "classification": classification_block(units, hyps, a.bootstrap),
        "classification_secondary_labels": {
            "n": len(secondary_units),
            "note": "label_secondary (author equivalence map) on units that also have records",
            **classification_block(secondary_units, hyps, a.bootstrap, "label_secondary"),
        },
        "retrieval_given_to_C": retrieval_block(units, recs["C"]),
        "ranking": ranking_block(units, hyps),
        "efficiency": efficiency_block(recs),
    }
    (out / "extended.json").write_text(json.dumps(result, indent=1, ensure_ascii=False), encoding="utf-8")
    write_csv(out / "by-category.csv", breakdown(units, hyps, "category"))
    write_csv(out / "by-tools.csv", breakdown(units, hyps, "tools"))
    write_csv(out / "errors.csv", errors_block(units, recs))
    print(json.dumps({k: result[k] for k in ("reproduction", "hypotheses")}, indent=1))


if __name__ == "__main__":
    main()

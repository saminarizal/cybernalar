"""Metrik eksperimen: triase (A-C), peringkat (D), grounding penjelasan, retrieval; CI bootstrap dan McNemar.

Kelas positif = kerentanan nyata (label TP). Prediksi "pertahankan" = positif. Hipotesis
`likely_false_positive` berarti "saring"; `insufficient_evidence` dan analisis gagal berarti "pertahankan"
(konservatif: tanpa keputusan, temuan tetap di antrean analis).
"""

from __future__ import annotations

import math
from collections.abc import Callable, Sequence
from typing import Any

import numpy as np


def confusion(labels: Sequence[bool], keep: Sequence[bool]) -> dict[str, int]:
    tp = sum(1 for y, k in zip(labels, keep, strict=True) if y and k)
    fn = sum(1 for y, k in zip(labels, keep, strict=True) if y and not k)
    fp = sum(1 for y, k in zip(labels, keep, strict=True) if not y and k)
    tn = sum(1 for y, k in zip(labels, keep, strict=True) if not y and not k)
    return {"tp_kept": tp, "tp_filtered": fn, "fp_kept": fp, "fp_filtered": tn}


def triage_scores(labels: Sequence[bool], keep: Sequence[bool]) -> dict[str, float | None]:
    c = confusion(labels, keep)
    tp, fn, fp, tn = c["tp_kept"], c["tp_filtered"], c["fp_kept"], c["fp_filtered"]
    precision = tp / (tp + fp) if tp + fp else None
    recall = tp / (tp + fn) if tp + fn else None
    fp_filtered = tn / (tn + fp) if tn + fp else None
    f1 = 2 * precision * recall / (precision + recall) if precision and recall else None
    denom = math.sqrt((tp + fp) * (tp + fn) * (tn + fp) * (tn + fn))
    mcc = (tp * tn - fp * fn) / denom if denom else 0.0
    return {
        "precision_kept": precision,
        "tp_retention": recall,
        "fp_filtered_rate": fp_filtered,
        "f1": f1,
        "mcc": mcc,
        "accuracy": (tp + tn) / len(labels) if labels else None,
    }


def bootstrap_ci(
    n: int,
    stat: Callable[[np.ndarray], float | None],
    samples: int = 2000,
    seed: int = 20261220,
    alpha: float = 0.05,
) -> tuple[float | None, float | None]:
    rng = np.random.default_rng(seed)
    vals = []
    for _ in range(samples):
        idx = rng.integers(0, n, n)
        v = stat(idx)
        if v is not None:
            vals.append(v)
    if not vals:
        return None, None
    return float(np.percentile(vals, 100 * alpha / 2)), float(np.percentile(vals, 100 * (1 - alpha / 2)))


def triage_report(labels: list[bool], keep: list[bool], samples: int = 2000) -> dict[str, Any]:
    base = triage_scores(labels, keep)
    y, k = np.array(labels), np.array(keep)
    out: dict[str, Any] = {
        "n": len(labels),
        **confusion(labels, keep),
        **{m: _r(v) for m, v in base.items()},
        "ci95": {},
    }
    for metric in ("precision_kept", "tp_retention", "fp_filtered_rate", "mcc", "f1"):

        def stat(idx: np.ndarray, m: str = metric) -> float | None:
            return triage_scores(list(y[idx]), list(k[idx]))[m]

        lo, hi = bootstrap_ci(len(labels), stat, samples)
        out["ci95"][metric] = [_r(lo), _r(hi)]
    return out


def mcnemar_exact(correct_a: Sequence[bool], correct_b: Sequence[bool]) -> dict[str, Any]:
    """Uji McNemar eksak (binomial dua sisi) atas pasangan yang berbeda benar/salah."""
    b = sum(1 for a, c in zip(correct_a, correct_b, strict=True) if a and not c)
    c = sum(1 for a, cc in zip(correct_a, correct_b, strict=True) if not a and cc)
    n = b + c
    if n == 0:
        return {"a_only_correct": b, "b_only_correct": c, "p_value": 1.0}
    k = min(b, c)
    p = sum(math.comb(n, i) for i in range(k + 1)) / 2**n
    return {"a_only_correct": b, "b_only_correct": c, "p_value": round(min(1.0, 2 * p), 6)}


# ------------------------------------------------------------------ peringkat


def ranking_scores(
    relevance_in_rank_order: Sequence[int], ks: Sequence[int] = (10, 25, 50)
) -> dict[str, float | None]:
    rel = list(relevance_in_rank_order)
    total = sum(rel)
    out: dict[str, float | None] = {}
    hits, ap = 0, 0.0
    for i, r in enumerate(rel, start=1):
        if r:
            hits += 1
            ap += hits / i
    out["average_precision"] = _r(ap / total) if total else None
    for k in ks:
        top = rel[:k]
        dcg = sum(r / math.log2(i + 1) for i, r in enumerate(top, start=1))
        ideal = sum(1 / math.log2(i + 1) for i in range(1, min(k, total) + 1))
        out[f"ndcg@{k}"] = _r(dcg / ideal) if ideal else None
        out[f"precision@{k}"] = _r(sum(top) / min(k, len(rel))) if rel else None
    return out


# ------------------------------------------------------------------ grounding


def grounding_summary(records: list[dict[str, Any]]) -> dict[str, Any]:
    done = [r for r in records if r.get("status") == "completed"]

    def mean(key: str) -> float | None:
        vals = [r["grounding"]["metrics"].get(key) for r in done if r.get("grounding")]
        vals = [v for v in vals if v is not None]
        return _r(sum(vals) / len(vals)) if vals else None

    validity = [
        r["grounding"]["citation_validity"]
        for r in done
        if r.get("grounding") and r["grounding"]["citation_validity"] is not None
    ]
    latency = [u["total_ms"] for r in records for u in r.get("usage", []) if u.get("total_ms")]
    out_tokens = [u["output_tokens"] for r in records for u in r.get("usage", []) if u.get("output_tokens")]
    hyp: dict[str, int] = {}
    for r in done:
        h = r["output"]["assessment"]["hypothesis"]
        hyp[h] = hyp.get(h, 0) + 1
    return {
        "records": len(records),
        "completed": len(done),
        "failed": len(records) - len(done),
        "repair_rate": _r(sum(1 for r in records if r.get("attempts", 1) > 1) / len(records))
        if records
        else None,
        "hypotheses": hyp,
        "citation_validity_mean": _r(sum(validity) / len(validity)) if validity else None,
        "observed_support_mean": mean("observed_support_mean"),
        "inference_grounded_rate_mean": mean("inference_grounded_rate"),
        "remediation_referenced_rate_mean": mean("remediation_referenced_rate"),
        "latency_ms_median": _r(float(np.median(latency))) if latency else None,
        "latency_ms_p90": _r(float(np.percentile(latency, 90))) if latency else None,
        "output_tokens_median": _r(float(np.median(out_tokens))) if out_tokens else None,
    }


def reference_relevance(records: list[dict[str, Any]], expected_cwe: dict[str, int]) -> dict[str, Any]:
    """Proksi relevansi rujukan: rujukan yang dikutip memetakan CWE kategori yang benar."""
    cited = relevant = with_refs = 0
    for r in records:
        exp = expected_cwe.get(r["subject"].get("finding_id", ""))
        refs = [x for x in r.get("references", []) if x.get("cited")]
        if refs:
            with_refs += 1
        for x in refs:
            cited += 1
            relevant += int(exp is not None and exp in x.get("cwe_ids", []))
    return {
        "analyses_citing_references": with_refs,
        "references_cited": cited,
        "cited_reference_cwe_match_rate": _r(relevant / cited) if cited else None,
    }


def retrieval_scores(
    ranked_relevance: list[list[int]], ks: Sequence[int] = (1, 3, 5, 10)
) -> dict[str, float | None]:
    out: dict[str, float | None] = {"queries": float(len(ranked_relevance))}
    if not ranked_relevance:
        return out
    for k in ks:
        out[f"hit@{k}"] = _r(sum(1 for rel in ranked_relevance if any(rel[:k])) / len(ranked_relevance))
    rr = [next((1 / (i + 1) for i, r in enumerate(rel[:10]) if r), 0.0) for rel in ranked_relevance]
    out["mrr@10"] = _r(sum(rr) / len(rr))
    return out


def _r(v: float | None) -> float | None:
    return None if v is None else round(float(v), 4)

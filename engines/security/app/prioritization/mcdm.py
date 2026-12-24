"""Metode keputusan multikriteria: TOPSIS, jumlah berbobot absolut (prio-v1), severity-only; bobot sama,
entropi,
AHP; penanganan data hilang; analisis sensitivitas; penjelasan per temuan.

Catatan metodologis: TOPSIS menilai alternatif relatif terhadap himpunan yang sedang diperingkat (ideal
positif
dan negatif diambil dari himpunan itu), sehingga dapat terjadi pembalikan peringkat saat temuan ditambah atau
dihapus. Uji `rank_reversal` mengukur hal ini; prio-v1 memakai skala tetap sehingga tidak terpengaruh.
"""

from __future__ import annotations

import math
from dataclasses import dataclass, field
from typing import Any, Literal

import numpy as np

from app.prioritization.criteria import CRITERIA, EXCLUDED, SCALES, FindingFacts, extract

# Saaty Random Index untuk n = 1..10
RANDOM_INDEX = [0.0, 0.0, 0.58, 0.90, 1.12, 1.24, 1.32, 1.41, 1.45, 1.49]
Method = Literal["topsis", "prio_v1", "severity_only"]


# ------------------------------------------------------------------ bobot


def equal_weights(n: int) -> np.ndarray:
    return np.full(n, 1.0 / n)


def entropy_weights(matrix: np.ndarray) -> np.ndarray:
    """Bobot entropi Shannon. Kriteria tanpa variasi mendapat bobot 0 (tidak membedakan alternatif)."""
    m, n = matrix.shape
    if m < 2:
        return equal_weights(n)
    col_sum = matrix.sum(axis=0)
    with np.errstate(divide="ignore", invalid="ignore"):
        p = np.where(col_sum > 0, matrix / col_sum, 0.0)
        logp = np.where(p > 0, np.log(p), 0.0)
    e = -(p * logp).sum(axis=0) / math.log(m)
    d = np.clip(1 - e, 0, None)
    d[np.ptp(matrix, axis=0) == 0] = 0.0
    return d / d.sum() if d.sum() > 0 else equal_weights(n)


def ahp_weights(pairwise: list[list[float]]) -> tuple[np.ndarray, float]:
    """Vektor eigen utama matriks perbandingan berpasangan Saaty; mengembalikan (bobot, consistency ratio)."""
    a = np.asarray(pairwise, dtype=float)
    n = a.shape[0]
    if a.shape != (n, n) or np.any(a <= 0) or not np.allclose(a * a.T, 1.0, atol=1e-6):
        raise ValueError("The AHP matrix must be square, positive, and reciprocal (a_ij = 1/a_ji).")
    vals, vecs = np.linalg.eig(a)
    i = int(np.argmax(vals.real))
    w = np.abs(vecs[:, i].real)
    w /= w.sum()
    lam = float(vals[i].real)
    ci = (lam - n) / (n - 1) if n > 1 else 0.0
    ri = RANDOM_INDEX[n - 1] if n <= len(RANDOM_INDEX) else 1.49
    return w, round(ci / ri, 4) if ri else 0.0


# ------------------------------------------------------------------ data hilang


def impute(
    matrix: np.ndarray, strategy: Literal["mean", "worst", "best"] = "mean"
) -> tuple[np.ndarray, np.ndarray, list[int]]:
    """Mengisi NaN per kriteria. Kriteria yang hilang di semua alternatif dibuang (indeks dikembalikan).

    mean  = netral: nilai rata-rata alternatif yang diketahui (tidak mendorong ke ideal mana pun);
    worst = konservatif terhadap urutan: nilai terendah yang diketahui (data hilang tidak menaikkan
    prioritas);
    best  = kebalikan worst, dipakai pada analisis sensitivitas."""
    m = matrix.copy()
    mask = np.isnan(m)
    dropped = [j for j in range(m.shape[1]) if mask[:, j].all()]
    for j in range(m.shape[1]):
        if j in dropped or not mask[:, j].any():
            continue
        known = m[~mask[:, j], j]
        fill = {"mean": known.mean(), "worst": known.min(), "best": known.max()}[strategy]
        m[mask[:, j], j] = fill
    return m, mask, dropped


# ------------------------------------------------------------------ metode


@dataclass(slots=True)
class TopsisResult:
    closeness: np.ndarray
    d_plus: np.ndarray
    d_minus: np.ndarray
    weighted: np.ndarray
    ideal: np.ndarray
    anti: np.ndarray


def topsis(matrix: np.ndarray, weights: np.ndarray) -> TopsisResult:
    """TOPSIS klasik (Hwang & Yoon, 1981): normalisasi vektor, bobot, jarak Euclid ke ideal/anti-ideal."""
    norms = np.linalg.norm(matrix, axis=0)
    norms[norms == 0] = 1.0
    v = matrix / norms * weights
    ideal, anti = v.max(axis=0), v.min(axis=0)
    dp = np.sqrt(((v - ideal) ** 2).sum(axis=1))
    dm = np.sqrt(((v - anti) ** 2).sum(axis=1))
    denom = dp + dm
    cc = np.where(denom > 0, dm / np.where(denom > 0, denom, 1), 0.5)
    return TopsisResult(cc, dp, dm, v, ideal, anti)


def absolute_scale(matrix: np.ndarray, criteria: list[str]) -> np.ndarray:
    lo = np.array([SCALES[c][0] for c in criteria])
    hi = np.array([SCALES[c][1] for c in criteria])
    return np.asarray(np.clip((matrix - lo) / (hi - lo), 0, 1), dtype=float)


def weighted_sum(matrix: np.ndarray, weights: np.ndarray, criteria: list[str]) -> np.ndarray:
    return np.asarray(absolute_scale(matrix, criteria) @ weights * 100, dtype=float)


def ranks(scores: np.ndarray, ids: list[str], tiebreak: np.ndarray | None = None) -> np.ndarray:
    """Peringkat 1 = prioritas tertinggi. Seri dipecah oleh `tiebreak` (menurun) lalu ID (stabil)."""
    tb = tiebreak if tiebreak is not None else np.zeros(len(ids))
    rounded = np.array([round(float(x), 9) for x in scores], dtype=float)
    # lexsort: kunci terakhir = kunci utama. Sama dengan sorted(key=(-skor, -tiebreak, id)).
    order = np.lexsort((np.array(ids, dtype=object), -np.asarray(tb, dtype=float), -rounded))
    r = np.empty(len(ids), dtype=int)
    r[order] = np.arange(1, len(ids) + 1)
    return r


def _strict_inversions(values: np.ndarray) -> int:
    """Pasangan i < j dengan values[i] > values[j] (seri tidak dihitung).

    O(n log² n): merge sort bottom-up, tiap tingkat dihitung sekaligus dengan numpy.
    """
    x = np.unique(np.asarray(values), return_inverse=True)[1].astype(np.int64)
    n = len(x)
    span = n + 1
    total = 0
    width = 1
    while width < n:
        idx = np.arange(n)
        pair = idx // (2 * width)
        right = (idx // width) % 2 == 1
        keys = pair * span + x
        left_keys = np.sort(keys[~right])  # tiap blok kiri sudah terurut dan blok berurutan menurut pasangan
        r_keys, r_pair = keys[right], pair[right]
        # Elemen kiri pada pasangan yang sama yang lebih besar dari elemen kanan.
        end = np.searchsorted(left_keys, r_pair * span + n, side="right")
        le = np.searchsorted(left_keys, r_keys, side="right")
        total += int((end - le).sum())
        x = (np.sort(keys) - np.repeat(np.arange(pair[-1] + 1) * span, np.bincount(pair))).astype(np.int64)
        width *= 2
    return total


def _discordant(a: np.ndarray, b: np.ndarray) -> int:
    """Pasangan dengan urutan a dan b berlawanan secara tegas (seri di a atau b tidak dihitung)."""
    order = np.lexsort((np.asarray(b), np.asarray(a)))
    return _strict_inversions(np.asarray(b)[order])


def _pair_signs(a: np.ndarray, b: np.ndarray, block: int = 1024) -> tuple[int, int]:
    """Pasangan (i < j) searah dan berlawanan antara a dan b; O(n²), per blok agar memori kecil."""
    a = np.asarray(a, dtype=float)
    b = np.asarray(b, dtype=float)
    conc = disc = 0
    for start in range(0, len(a), block):
        rows = slice(start, start + block)
        s = np.sign(a[rows, None] - a[None, :]) * np.sign(b[rows, None] - b[None, :])
        # Hanya j > i: buang segitiga bawah dan diagonal blok ini.
        idx = np.arange(start, min(start + block, len(a)))
        s[np.arange(s.shape[1])[None, :] <= idx[:, None]] = 0
        conc += int((s > 0).sum())
        disc += int((s < 0).sum())
    return conc, disc


# ------------------------------------------------------------------ sensitivitas


def kendall_tau(a: np.ndarray, b: np.ndarray) -> float:
    n = len(a)
    if n < 2:
        return 1.0
    pairs = n * (n - 1) / 2
    if len(np.unique(a)) == n and len(np.unique(b)) == n:
        disc = _discordant(a, b)  # tanpa seri: semua pasangan searah atau berlawanan
        conc = int(pairs) - disc
    else:
        conc, disc = _pair_signs(a, b)
    return round(float((conc - disc) / pairs), 4)


def top_k_overlap(a: np.ndarray, b: np.ndarray, k: int) -> float:
    k = min(k, len(a))
    if k == 0:
        return 1.0
    sa, sb = set(np.where(a <= k)[0]), set(np.where(b <= k)[0])
    return round(len(sa & sb) / k, 4)


def sensitivity(
    matrix: np.ndarray,
    weights: np.ndarray,
    ids: list[str],
    criteria: list[str],
    *,
    delta: float = 0.2,
    samples: int = 500,
    concentration: float = 50.0,
    seed: int = 20261220,
    top_k: int = 10,
) -> dict[str, Any]:
    base = ranks(topsis(matrix, weights).closeness, ids)
    oat = []
    for j, c in enumerate(criteria):
        for sign in (-1, 1):
            w = weights.copy()
            w[j] = max(0.0, w[j] * (1 + sign * delta))
            w = w / w.sum()
            r = ranks(topsis(matrix, w).closeness, ids)
            oat.append(
                {
                    "criterion": c,
                    "change": f"{'+' if sign > 0 else '-'}{int(delta * 100)}%",
                    "kendall_tau": kendall_tau(base, r),
                    f"top{top_k}_overlap": top_k_overlap(base, r, top_k),
                    "max_rank_shift": int(np.abs(base - r).max()) if len(ids) else 0,
                }
            )
    rng = np.random.default_rng(seed)
    alpha = np.maximum(weights * concentration, 1e-3)
    all_ranks = np.zeros((samples, len(ids)), dtype=int)
    for s in range(samples):
        all_ranks[s] = ranks(topsis(matrix, rng.dirichlet(alpha)).closeness, ids)
    taus = [kendall_tau(base, all_ranks[s]) for s in range(min(samples, 200))]
    per_item = []
    for i, fid in enumerate(ids):
        col = all_ranks[:, i]
        per_item.append(
            {
                "finding_id": fid,
                "base_rank": int(base[i]),
                "mean_rank": round(float(col.mean()), 2),
                "p5_rank": int(np.percentile(col, 5)),
                "p95_rank": int(np.percentile(col, 95)),
                f"p_top{top_k}": round(float((col <= top_k).mean()), 3),
            }
        )
    return {
        "one_at_a_time": oat,
        "monte_carlo": {
            "samples": samples,
            "concentration": concentration,
            "seed": seed,
            "kendall_tau_mean": round(float(np.mean(taus)), 4) if taus else None,
            "kendall_tau_min": round(float(np.min(taus)), 4) if taus else None,
            "items": per_item,
        },
    }


def rank_reversal(
    matrix: np.ndarray, weights: np.ndarray, ids: list[str], max_removals: int = 50
) -> dict[str, Any]:
    """Hapus satu alternatif, peringkat ulang sisanya, dan hitung pasangan yang urutannya berbalik."""
    base = topsis(matrix, weights).closeness
    events, worst = 0, 0
    n = len(ids)
    for k in range(min(n, max_removals)):
        keep = [i for i in range(n) if i != k]
        cc = topsis(matrix[keep], weights).closeness
        flips = _discordant(base[keep], cc)
        events += flips > 0
        worst = max(worst, flips)
    return {
        "removals_tested": min(n, max_removals),
        "removals_with_reversal": events,
        "max_pairs_reversed": worst,
    }


# ------------------------------------------------------------------ orkestrasi


@dataclass(slots=True)
class PrioritizationRequest:
    facts: list[FindingFacts]
    method: Method = "topsis"
    weighting: Literal["equal", "entropy", "ahp", "custom"] = "equal"
    custom_weights: dict[str, float] | None = None
    ahp_pairwise: list[list[float]] | None = None
    missing: Literal["mean", "worst", "best"] = "mean"
    use_ai_hypothesis: bool = True
    with_sensitivity: bool = False
    top_k: int = 10
    extra: dict[str, Any] = field(default_factory=dict)


def prioritize(req: PrioritizationRequest) -> dict[str, Any]:
    excluded = [
        {"finding_id": f.finding_id, "reason": EXCLUDED[f.validation_status]}
        for f in req.facts
        if f.validation_status in EXCLUDED
    ]
    active = [f for f in req.facts if f.validation_status not in EXCLUDED]
    criteria = list(CRITERIA)
    if not active:
        return {"method": req.method, "items": [], "excluded": excluded, "criteria": [], "weights": {}}
    values = [extract(f, req.use_ai_hypothesis) for f in active]
    raw = np.array(
        [[np.nan if cv.values[c] is None else cv.values[c] for c in criteria] for cv in values], dtype=float
    )
    filled, missing_mask, dropped = impute(raw, req.missing)
    keep = [j for j in range(len(criteria)) if j not in dropped]
    crit = [criteria[j] for j in keep]
    mat = filled[:, keep]
    variance = {c: round(float(np.var(mat[:, i])), 6) for i, c in enumerate(crit)}

    cr = None
    if req.weighting == "entropy":
        w = entropy_weights(mat)
    elif req.weighting == "ahp":
        if not req.ahp_pairwise:
            raise ValueError("AHP weights require a pairwise comparison matrix.")
        full, cr = ahp_weights(req.ahp_pairwise)
        w = full[keep] / full[keep].sum()
    elif req.weighting == "custom":
        cw = req.custom_weights or {}
        w = np.array([max(0.0, float(cw.get(c, 0.0))) for c in crit])
        if w.sum() <= 0:
            raise ValueError("Custom weights must have a positive sum.")
        w = w / w.sum()
    else:
        w = equal_weights(len(crit))

    ids = [f.finding_id for f in active]
    sev_idx = crit.index("technical_severity") if "technical_severity" in crit else None
    severity = mat[:, sev_idx] if sev_idx is not None else np.zeros(len(ids))
    top: TopsisResult | None = None
    if req.method == "topsis":
        top = topsis(mat, w)
        scores = top.closeness
    elif req.method == "prio_v1":
        scores = weighted_sum(mat, w, crit) / 100
    else:
        scores = severity / 10
    r = ranks(scores, ids, tiebreak=severity)

    items = []
    for i, f in enumerate(active):
        comps = []
        for j, c in enumerate(crit):
            comp: dict[str, Any] = {
                "criterion": c,
                "value": round(float(mat[i, j]), 4),
                "weight": round(float(w[j]), 4),
                "imputed": bool(missing_mask[i, keep[j]]),
                "provenance": values[i].provenance[c],
            }
            if top is not None:
                comp["gap_to_ideal"] = round(float(top.ideal[j] - top.weighted[i, j]), 6)
                comp["gap_from_anti_ideal"] = round(float(top.weighted[i, j] - top.anti[j]), 6)
            else:
                comp["contribution"] = round(
                    float(absolute_scale(mat[i : i + 1, j : j + 1], [c])[0, 0] * w[j] * 100), 3
                )
            comps.append(comp)
        if top is not None:
            raising = sorted(comps, key=lambda x: -x["gap_from_anti_ideal"])[:2]
            lowering = sorted(comps, key=lambda x: -x["gap_to_ideal"])[:2]
            why = {
                "raised_by": [x["criterion"] for x in raising if x["gap_from_anti_ideal"] > 0],
                "held_back_by": [x["criterion"] for x in lowering if x["gap_to_ideal"] > 0],
            }
        else:
            why = {
                "raised_by": [
                    x["criterion"] for x in sorted(comps, key=lambda x: -x.get("contribution", 0))[:2]
                ],
                "held_back_by": [],
            }
        items.append(
            {
                "finding_id": f.finding_id,
                "rank": int(r[i]),
                "score": round(float(scores[i]), 6),
                "technical_severity": None if sev_idx is None else round(float(severity[i]), 2),
                "technical_severity_source": values[i].provenance.get("technical_severity"),
                "d_plus": None if top is None else round(float(top.d_plus[i]), 6),
                "d_minus": None if top is None else round(float(top.d_minus[i]), 6),
                "components": comps,
                "why": why,
                "imputed_criteria": [c for j, c in enumerate(crit) if missing_mask[i, keep[j]]],
            }
        )
    items.sort(key=lambda x: int(x["rank"]))  # type: ignore[call-overload]
    result: dict[str, Any] = {
        "method": req.method,
        "method_version": {"topsis": "topsis-v1", "prio_v1": "prio-v1", "severity_only": "severity-v1"}[
            req.method
        ],
        "weighting": req.weighting,
        "weights": {c: round(float(w[j]), 4) for j, c in enumerate(crit)},
        "ahp_consistency_ratio": cr,
        "missing_strategy": req.missing,
        "use_ai_hypothesis": req.use_ai_hypothesis,
        "criteria": crit,
        "dropped_criteria": [criteria[j] for j in dropped],
        "criterion_variance": variance,
        "items": items,
        "excluded": excluded,
        "note": (
            "Contextual ranking relative to this set of findings; technical severity is shown separately."
            if req.method == "topsis"
            else "Absolute score on a fixed scale."
        ),
    }
    if req.with_sensitivity and req.method == "topsis" and len(ids) >= 2:
        result["sensitivity"] = sensitivity(mat, w, ids, crit, top_k=req.top_k)
        result["rank_reversal"] = rank_reversal(mat, w, ids)
    return result

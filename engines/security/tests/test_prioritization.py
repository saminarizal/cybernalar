"""Prioritas: TOPSIS dicek terhadap pustaka independen (pymcdm), bobot, data hilang, sensitivitas."""

from __future__ import annotations

import numpy as np
import pytest
from pymcdm.methods import TOPSIS
from pymcdm.normalizations import vector_normalization

from app.prioritization.criteria import FindingFacts, extract
from app.prioritization.mcdm import (
    PrioritizationRequest,
    ahp_weights,
    entropy_weights,
    impute,
    kendall_tau,
    prioritize,
    rank_reversal,
    topsis,
)


def test_topsis_matches_independent_implementation() -> None:
    rng = np.random.default_rng(1)
    for _ in range(20):
        m = rng.uniform(0.01, 10, size=(12, 4))
        w = rng.dirichlet(np.ones(4))
        ref = TOPSIS(normalization_function=vector_normalization)(m, w, np.ones(4))
        assert np.allclose(topsis(m, w).closeness, ref, atol=1e-9)


def test_weights() -> None:
    m = np.array([[1.0, 5.0, 3.0], [2.0, 5.0, 1.0], [3.0, 5.0, 2.0]])
    w = entropy_weights(m)
    assert w[1] == 0 and pytest.approx(w.sum()) == 1
    consistent = [[1, 2, 4], [0.5, 1, 2], [0.25, 0.5, 1]]
    aw, cr = ahp_weights(consistent)
    assert np.allclose(aw, [4 / 7, 2 / 7, 1 / 7], atol=1e-6) and cr == pytest.approx(0, abs=1e-6)
    _, cr_bad = ahp_weights([[1, 9, 1 / 9], [1 / 9, 1, 9], [9, 1 / 9, 1]])
    assert cr_bad > 0.1
    with pytest.raises(ValueError):
        ahp_weights([[1, 2], [2, 1]])


def test_impute_strategies() -> None:
    m = np.array([[1.0, np.nan, np.nan], [3.0, 2.0, np.nan], [5.0, 4.0, np.nan]])
    filled, mask, dropped = impute(m, "mean")
    assert dropped == [2] and filled[0, 1] == 3.0 and mask[0, 1]
    assert impute(m, "worst")[0][0, 1] == 2.0 and impute(m, "best")[0][0, 1] == 4.0


def test_criteria_avoid_double_counting() -> None:
    v = extract(FindingFacts("a", reported_severity="low", cvss_base=9.1)).values
    assert v["technical_severity"] == 9.1  # CVSS dipakai, severity alat diabaikan
    v = extract(FindingFacts("b", reported_severity="high")).values
    assert v["technical_severity"] == 7.95 and v["exploitation_evidence"] is None
    assert extract(FindingFacts("c", kev=True, epss=0.01)).values["exploitation_evidence"] == 1.0
    assert (
        extract(
            FindingFacts("d", validation_status="confirmed", ai_hypothesis="likely_false_positive")
        ).values["evidence_confidence"]
        == 1.0
    )
    with_ai = extract(FindingFacts("e", tool_confidence="high", ai_hypothesis="likely_false_positive")).values
    without = extract(
        FindingFacts("e", tool_confidence="high", ai_hypothesis="likely_false_positive"), use_ai=False
    ).values
    assert with_ai["evidence_confidence"] == pytest.approx((0.8 + 0.5 + 0.2) / 3, abs=1e-4)
    assert without["evidence_confidence"] == pytest.approx(0.65)


FACTS = [
    FindingFacts("a", "critical", tool_confidence="high", tool_count=2, asset_criticality=5),
    FindingFacts("b", "high", cvss_base=7.5, epss=0.9, asset_criticality=3, tool_confidence="medium"),
    FindingFacts("c", "medium", asset_criticality=1, validation_status="confirmed"),
    FindingFacts(
        "d",
        "low",
        kev=True,
        asset_criticality=4,
        tool_confidence="low",
        ai_hypothesis="likely_false_positive",
    ),
    FindingFacts("e", "high", validation_status="false_positive"),
    FindingFacts("f", "unknown", asset_criticality=2),
]


def test_prioritize_topsis_explains_and_keeps_severity_separate() -> None:
    res = prioritize(PrioritizationRequest(FACTS, with_sensitivity=True, top_k=2))
    assert res["excluded"] == [{"finding_id": "e", "reason": "False positive (analyst decision)"}]
    assert [i["rank"] for i in res["items"]] == list(range(1, 6))
    first = res["items"][0]
    assert {"technical_severity", "d_plus", "d_minus", "why", "components"} <= first.keys()
    f_item = next(i for i in res["items"] if i["finding_id"] == "f")
    assert (
        "technical_severity" in f_item["imputed_criteria"]
        and f_item["technical_severity_source"] == "missing"
    )
    assert pytest.approx(sum(res["weights"].values())) == 1
    assert (
        len(res["sensitivity"]["one_at_a_time"]) == 8 and res["sensitivity"]["monte_carlo"]["samples"] == 500
    )
    assert res["rank_reversal"]["removals_tested"] == 5
    again = prioritize(PrioritizationRequest(FACTS, with_sensitivity=True, top_k=2))
    assert again["sensitivity"] == res["sensitivity"]  # seed tetap


def test_baselines_and_ai_toggle() -> None:
    sev = prioritize(PrioritizationRequest(FACTS, method="severity_only"))
    assert [i["finding_id"] for i in sev["items"]][:2] == ["a", "b"]
    p1 = prioritize(PrioritizationRequest(FACTS, method="prio_v1"))
    assert (
        all(0 <= i["score"] <= 1 for i in p1["items"]) and "contribution" in p1["items"][0]["components"][0]
    )
    no_ai = prioritize(PrioritizationRequest(FACTS, use_ai_hypothesis=False))
    d_ai = next(i for i in prioritize(PrioritizationRequest(FACTS))["items"] if i["finding_id"] == "d")
    d_no = next(i for i in no_ai["items"] if i["finding_id"] == "d")
    assert d_ai["score"] < d_no["score"]
    with pytest.raises(ValueError):
        prioritize(PrioritizationRequest(FACTS, weighting="ahp"))
    custom = prioritize(
        PrioritizationRequest(FACTS, weighting="custom", custom_weights={"technical_severity": 1})
    )
    assert custom["weights"]["technical_severity"] == 1.0


def test_rank_reversal_and_kendall() -> None:
    assert kendall_tau(np.array([1, 2, 3]), np.array([1, 2, 3])) == 1.0
    assert kendall_tau(np.array([1, 2, 3]), np.array([3, 2, 1])) == -1.0
    m = np.array([[1.0, 9.0], [9.0, 1.0], [5.0, 5.2]])
    res = rank_reversal(m, np.array([0.5, 0.5]), ["x", "y", "z"])
    assert res["removals_tested"] == 3


def test_fast_pair_counts_match_brute_force() -> None:
    # DEF-QA-07: hitungan pasangan cepat (merge sort) harus sama persis dengan perbandingan semua pasangan.
    from app.prioritization import mcdm

    rng = np.random.default_rng(7)
    for n in [*range(2, 40), 257]:
        a, b = np.round(rng.random(n), 1), np.round(rng.random(n), 1)  # dengan seri
        assert mcdm._discordant(a, b) == mcdm._pair_signs(a, b)[1]
        p, q = rng.permutation(n) + 1, rng.permutation(n) + 1  # tanpa seri
        conc, disc = mcdm._pair_signs(p, q)
        assert mcdm.kendall_tau(p, q) == round((conc - disc) / (n * (n - 1) / 2), 4)

"""Kerangka eksperimen: metrik dengan nilai yang dihitung tangan, label Benchmark, dan alur A-D end-to-end.

Alur memakai penyedia pengganti sehingga yang diuji adalah mekanika (resume, shard, evaluasi), bukan mutu model.
"""

from __future__ import annotations

import json
from pathlib import Path
from typing import Any

import pytest

from lab import benchmark, metrics, run
from tests.ai_fakes import FakeModel


def test_triage_metrics_by_hand() -> None:
    labels = [True, True, True, False, False]
    keep = [True, True, False, True, False]
    c = metrics.confusion(labels, keep)
    assert c == {"tp_kept": 2, "tp_filtered": 1, "fp_kept": 1, "fp_filtered": 1}
    s = metrics.triage_scores(labels, keep)
    assert s["precision_kept"] == pytest.approx(2 / 3) and s["tp_retention"] == pytest.approx(2 / 3)
    assert s["fp_filtered_rate"] == pytest.approx(0.5)
    assert s["mcc"] == pytest.approx((2 * 1 - 1 * 1) / (3 * 3 * 2 * 2) ** 0.5)
    rep = metrics.triage_report(labels, [True] * 5, samples=200)
    assert rep["tp_retention"] == 1.0 and rep["fp_filtered_rate"] == 0.0 and rep["mcc"] == 0.0


def test_mcnemar_and_ranking_by_hand() -> None:
    res = metrics.mcnemar_exact([True] * 6 + [False] * 4, [False] * 6 + [True] * 4)
    assert res["a_only_correct"] == 6 and res["b_only_correct"] == 4
    assert res["p_value"] == pytest.approx(2 * (1 + 10 + 45 + 120 + 210) / 1024)
    r = metrics.ranking_scores([1, 0, 1, 0], ks=(2,))
    assert r["average_precision"] == pytest.approx((1 + 2 / 3) / 2, abs=1e-4)
    assert r["precision@2"] == 0.5 and r["ndcg@2"] == pytest.approx(1 / (1 + 1 / 1.58496), abs=1e-3)
    assert metrics.retrieval_scores([[0, 1, 0], [0, 0, 0]], ks=(1, 3)) == {
        "queries": 2.0,
        "hit@1": 0.0,
        "hit@3": 0.5,
        "mrr@10": 0.25,
    }


def make_bench(tmp: Path) -> tuple[Path, Path]:
    bench = tmp / "BenchmarkPython"
    (bench / "testcode").mkdir(parents=True)
    (bench / "expectedresults-0.1.csv").write_text(
        "# test name, category, real vulnerability, cwe, Benchmark version: 0.1\n"
        "BenchmarkTest00001,deserialization,true,502\nBenchmarkTest00002,deserialization,false,502\n"
        "BenchmarkTest00003,hash,true,328\n"
    )
    for i in (1, 2, 3):
        (bench / "testcode" / f"BenchmarkTest0000{i}.py").write_text(
            "'''\nLisensi header uji\n'''\n\nimport pickle\n\ndef f(x):\n    return pickle.loads(x)\n"
        )
    base = json.loads((Path(__file__).parent / "fixtures/bandit/bandit.json").read_text())
    template = base["results"][0]
    results = []
    for i, (cwe, test) in enumerate([(502, "B301"), (502, "B301"), (327, "B324")], start=1):
        results.append(
            {
                **template,
                "filename": f"testcode/BenchmarkTest0000{i}.py",
                "line_number": 8,
                "line_range": [8],
                "issue_cwe": {"id": cwe, "link": ""},
                "test_id": test,
            }
        )
    report = tmp / "bandit.json"
    report.write_text(json.dumps({**base, "results": results}))
    return bench, report


def test_benchmark_labels(tmp_path: Path) -> None:
    bench, report = make_bench(tmp_path)
    units, manifest = benchmark.build(bench, [report])
    by_test = {u.test_case: u for u in units}
    assert by_test["BenchmarkTest00001"].label == "TP" and by_test["BenchmarkTest00002"].label == "FP"
    # CWE-327 dari Bandit tidak sama dengan CWE-328 kategori: tidak dinilai di aturan utama, dinilai di sekunder.
    assert (
        by_test["BenchmarkTest00003"].label == "unscored"
        and by_test["BenchmarkTest00003"].label_secondary == "TP"
    )
    code = next(e for e in by_test["BenchmarkTest00001"].finding["evidence"] if e["kind"] == "code_snippet")[
        "text"
    ]
    assert "Lisensi header" not in code and "   8> " in code
    assert manifest["labels"] == {"TP": 1, "FP": 1, "unscored": 1}


REPLY = {
    "summary": "s",
    "observed_evidence": [{"evidence_id": "E1", "statement": "pickle loads"}],
    "inferences": [],
    "assessment": {"hypothesis": "likely_false_positive", "rationale": "r", "based_on": ["E1"]},
    "remediation": [{"step": "avoid pickle", "based_on": ["R1"]}],
    "references_used": ["R1"],
}


def test_pipeline_end_to_end(tmp_path: Path, monkeypatch: pytest.MonkeyPatch) -> None:
    bench, report = make_bench(tmp_path)
    out = tmp_path / "run"
    run.main(["dataset", "--bench", str(bench), "--reports", str(report), "--out", str(out)])
    notes = tmp_path / "CheatSheetSeries" / "cheatsheets"
    notes.mkdir(parents=True)
    (notes / "Deserialization_Cheat_Sheet.md").write_text(
        "# Deserialization\n\nAvoid pickle.loads on untrusted data. CWE-502."
    )
    run.main(["kb", "--out", str(out / "kb"), "--cheatsheets", str(tmp_path / "CheatSheetSeries")])
    fake = FakeModel([REPLY] * 10)
    monkeypatch.setattr(run, "_provider", lambda args: fake.provider())
    for cond in ("B", "C"):
        run.main(["analyze", "--run", str(out), "--condition", cond, "--shard", "0/2"])
        run.main(["analyze", "--run", str(out), "--condition", cond, "--shard", "1/2"])
    calls = len(fake.requests)
    run.main(
        ["analyze", "--run", str(out), "--condition", "B", "--shard", "0/2"]
    )  # resume: tidak memanggil ulang
    assert len(fake.requests) == calls == 4
    run.main(["evaluate", "--run", str(out), "--bootstrap", "50", "--rank-bootstrap", "5"])
    res: dict[str, Any] = json.loads((out / "results-qwen3_4b.json").read_text())
    assert res["units_evaluated"] == 2 and res["evaluation_set"].startswith("units analysed")
    a, b = res["triage"]["A_scanner_as_reported"], res["triage"]["B_llm"]
    assert (a["tp_kept"], a["fp_kept"]) == (1, 1) and (b["tp_filtered"], b["fp_filtered"]) == (1, 1)
    assert res["mcnemar"]["A_vs_B"] == {"a_only_correct": 1, "b_only_correct": 1, "p_value": 1.0}
    assert res["references"]["C"]["cited_reference_cwe_match_rate"] == 1.0
    assert res["references"]["B"]["references_cited"] == 0
    assert set(res["ranking"]) >= {
        "A_severity_only",
        "topsis_no_ai",
        "D_topsis_with_C",
        "paired_bootstrap_ap_difference",
    }
    assert res["retrieval"]["bm25"]["hit@1"] == 1.0
    assert res["dataset_manifest"]["labels"]["TP"] == 1


def test_extended_classification_by_hand() -> None:
    from lab.extended import classification, keep_rule, ndcg_full

    # 3 TP (1 disaring), 2 FP (1 disaring): tp=2 fp=1 fn=1 tn=1
    m = classification([True, True, True, False, False], [True, True, False, True, False])
    assert (m["tp"], m["fp"], m["fn"], m["tn"]) == (2, 1, 1, 1)
    assert m["accuracy"] == 0.6 and m["precision"] == 0.6667 and m["recall"] == 0.6667
    assert m["fpr"] == 0.5 and m["fnr"] == 0.3333 and m["f1"] == 0.6667
    assert keep_rule("insufficient_evidence", "filter_fp") is True
    assert keep_rule("insufficient_evidence", "filter_fp_and_insufficient") is False
    assert ndcg_full([1, 1, 0]) == 1.0 and ndcg_full([0, 1, 1]) is not None and ndcg_full([0, 0]) is None

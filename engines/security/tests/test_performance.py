"""Benchmark engine: parsing laporan besar, prioritas TOPSIS + sensitivitas, dan pencarian BM25.

Mengukur waktu dinding dan puncak alokasi Python (tracemalloc) serta RSS proses; mencetak `=====PERF {json}` dan,
bila CYBERNALAR_QA_DIR diisi, menulis perf-engine.json. Batas sengaja longgar: uji ini mengukur.
"""

from __future__ import annotations

import json
import os
import sys
import time
import tracemalloc
from collections.abc import Callable
from pathlib import Path
from typing import Any

from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.registry import parse_report
from app.prioritization.criteria import FindingFacts
from app.prioritization.mcdm import PrioritizationRequest, prioritize

RESULTS = 20_000


def sarif(n: int) -> bytes:
    rules = [{"id": f"R{i}", "properties": {"tags": [f"CWE-{79 + i}"]}} for i in range(50)]
    results = [
        {
            "ruleId": f"R{i % 50}",
            "level": ("error", "warning", "note")[i % 3],
            "message": {"text": f"Masalah {i} pada masukan pengguna"},
            "locations": [
                {
                    "physicalLocation": {
                        "artifactLocation": {"uri": f"src/modul{i % 40}/berkas{i}.py"},
                        "region": {"startLine": i % 500 + 1},
                    }
                }
            ],
        }
        for i in range(n)
    ]
    doc = {
        "$schema": "https://json.schemastore.org/sarif-2.1.0.json",
        "version": "2.1.0",
        "runs": [
            {
                "tool": {"driver": {"name": "Semgrep", "version": "1.190.0", "rules": rules}},
                "results": results,
            }
        ],
    }
    return json.dumps(doc).encode()


def measure(name: str, out: dict[str, Any], fn: Callable[[], Any], trace: bool = True) -> Any:
    """Waktu dinding; dengan `trace`, juga puncak alokasi Python (tracemalloc memperlambat kode Python murni)."""
    if trace:
        tracemalloc.start()
    t = time.perf_counter()
    value = fn()
    out[f"{name}_ms"] = round((time.perf_counter() - t) * 1000, 1)
    if trace:
        out[f"{name}_py_peak_mb"] = round(tracemalloc.get_traced_memory()[1] / 1048576, 1)
        tracemalloc.stop()
    return value


def test_engine_benchmarks() -> None:
    out: dict[str, Any] = {"platform": sys.platform, "python": sys.version.split()[0], "cpus": os.cpu_count()}
    data = sarif(RESULTS)
    out["sarif_mb"] = round(len(data) / 1048576, 1)
    _, candidates, _ = measure(
        "parse_sarif_20k", out, lambda: parse_report(data, "big.sarif", ParseContext(Limits(), CancelToken()))
    )
    assert len(candidates) == RESULTS

    facts = [
        FindingFacts(
            f"f{i}",
            ("critical", "high", "medium", "low", "info")[i % 5],
            cvss_base=(i % 100) / 10,
            kev=i % 17 == 0,
            epss=(i % 1000) / 1000,
            asset_criticality=i % 5 + 1,
            tool_confidence=("high", "medium", "low")[i % 3],
            tool_count=i % 3 + 1,
        )
        for i in range(5000)
    ]
    res = measure(
        "topsis_5000",
        out,
        lambda: prioritize(PrioritizationRequest(facts, method="topsis", weighting="entropy")),
    )
    assert len(res["items"]) == 5000
    # Sensitivitas (OAT, Monte Carlo, rank reversal) diukur pada beberapa ukuran untuk melihat skalanya.
    for n in (100, 200, 400, 1000, 2000):
        res = measure(
            f"topsis_sensitivity_{n}",
            out,
            lambda n=n: prioritize(  # type: ignore[misc]
                PrioritizationRequest(facts[:n], method="topsis", weighting="equal", with_sensitivity=True)
            ),
            trace=False,
        )
        assert len(res["items"]) == n

    if sys.platform != "win32":
        import resource

        rss = resource.getrusage(resource.RUSAGE_SELF).ru_maxrss
        out["process_max_rss_mb"] = round(rss / (1048576 if sys.platform == "darwin" else 1024), 1)
    line = "=====PERF " + json.dumps(out)
    print(line)
    if qa := os.environ.get("CYBERNALAR_QA_DIR"):
        Path(qa).mkdir(parents=True, exist_ok=True)
        (Path(qa) / f"perf-engine-{sys.platform}.json").write_text(json.dumps(out))
    assert all(v < 300_000 for k, v in out.items() if k.endswith("_ms"))
    # DEF-QA-07: sensitivitas tidak lagi kuadratik (sebelumnya 400 temuan = 10,6 s, 2000 tidak diukur).
    assert out["topsis_sensitivity_2000_ms"] < 60_000

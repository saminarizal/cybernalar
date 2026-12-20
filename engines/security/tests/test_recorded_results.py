"""Keluaran engine yang direkam untuk uji integrasi .NET (tests/CyberNalar.Tests/Fixtures/engine).

Uji .NET memakai hasil `import.parse` nyata tanpa menjalankan proses engine. Uji ini memastikan rekaman
selalu sama dengan keluaran engine saat ini. Perbarui dengan: CYBERNALAR_UPDATE_RECORDED=1 pytest -k recorded
"""

from __future__ import annotations

import json
import os
from pathlib import Path

import pytest

from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.registry import parse_report

FIX = Path(__file__).resolve().parent / "fixtures"
OUT = Path(__file__).resolve().parents[3] / "tests" / "CyberNalar.Tests" / "Fixtures" / "engine"
CI_ROOT = ("/home/runner/work/cybernalar/cybernalar/tests/sample-apps/vuln-python/",)

RECORDED = {
    "bandit.result.json": "bandit/bandit.json",
    "semgrep.result.json": "semgrep/semgrep.json",
    "trivy.result.json": "trivy/trivy-fs.json",
    "osv.result.json": "osv-scanner/osv.json",
    "zap.result.json": "zap/zap.json",
}


def render(rel: str) -> str:
    ctx = ParseContext(Limits(), CancelToken(), path_bases=CI_ROOT)
    report, candidates, parser_version = parse_report((FIX / rel).read_bytes(), rel, ctx)
    result = {
        "source": {
            "detected_format": report.detected_format,
            "support_level": report.support_level,
            "tool_name": report.tool_name,
            "tool_version": report.tool_version,
            "parser_version": parser_version,
            "sha256_verified": True,
        },
        "raw_results": [r.to_json() for r in report.results],
        "candidate_findings": [c.to_json() for c in candidates],
        "warnings": report.warnings,
    }
    return json.dumps(result, ensure_ascii=False, indent=1, sort_keys=True) + "\n"


@pytest.mark.parametrize(("name", "rel"), sorted(RECORDED.items()))
def test_recorded_engine_results_are_current(name: str, rel: str) -> None:
    expected = render(rel)
    target = OUT / name
    if os.environ.get("CYBERNALAR_UPDATE_RECORDED") == "1":
        target.write_text(expected, encoding="utf-8")
    assert target.read_text(encoding="utf-8") == expected, (
        f"{name} usang; jalankan ulang dengan CYBERNALAR_UPDATE_RECORDED=1"
    )

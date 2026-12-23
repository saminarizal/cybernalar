"""Importer 0.2.0 (docs/18) terhadap fixture NYATA dari tests/sample-apps/vulnlab-portal.

Fixture dibuat oleh .github/workflows/generate-fixtures-vulnlab.yml; manifest.json di setiap folder
mencatat versi alat, perintah, dan sha256. Angka di sini adalah jumlah yang benar-benar ada di fixture.
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.registry import parse_report

FIX = Path(__file__).resolve().parent / "fixtures"
# Akar runner CI tempat vulnlab-portal dipindai; dibuang agar path relatif.
VULNLAB = ("/home/runner/work/cybernalar/cybernalar/tests/sample-apps/vulnlab-portal/",)


def parse(rel: str, bases: tuple[str, ...] = VULNLAB, expected: str = "auto"):  # type: ignore[no-untyped-def]
    ctx = ParseContext(Limits(), CancelToken(), path_bases=bases)
    return parse_report((FIX / rel).read_bytes(), rel, ctx, expected)


# ---------------------------------------------------------------- Gitleaks


def test_gitleaks_json_fixture() -> None:
    report, candidates, version = parse("gitleaks/gitleaks.json")
    assert (report.detected_format, report.support_level, report.tool_name) == (
        "gitleaks-json",
        "L3",
        "Gitleaks",
    )
    assert version == "gitleaks-json-1.0.0"
    rules = sorted((r.rule_id, r.location.uri) for r in report.results)
    assert rules == [("generic-api-key", "app/portal.py"), ("hashicorp-tf-password", "infra/main.tf")]
    assert all(r.cwe_ids == (798,) and r.reported_severity == "medium" for r in report.results)
    assert all(r.reported_level is None for r in report.results)
    # Fixture dibuat dengan --redact: tidak ada nilai rahasia, dan hasil ditandai tersamarkan.
    assert all(r.secret_masked for r in report.results)
    assert "vlk_9f3b7c1e5a2d8046b1c9e7f3a5d2b8c4" not in json.dumps([r.to_json() for r in report.results])
    assert len(candidates) == 2


def test_gitleaks_sarif_goes_through_generic_sarif() -> None:
    report, candidates, _ = parse("gitleaks/gitleaks.sarif")
    assert report.detected_format == "sarif-2.1.0"
    assert report.tool_name == "gitleaks"
    assert sorted(r.rule_id or "" for r in report.results) == ["generic-api-key", "hashicorp-tf-password"]
    assert len(candidates) == 2


def test_gitleaks_unredacted_secret_is_masked_everywhere() -> None:
    # Dokumen sintetis berbentuk laporan Gitleaks TANPA --redact (bukan fixture alat): menguji bahwa
    # importer sendiri menyamarkan nilai rahasia di Secret, Match, dan Line.
    secret = "vlk_0000aaaa1111bbbb2222cccc3333dddd"
    doc = [
        {
            "RuleID": "generic-api-key",
            "Description": "Detected a Generic API Key.",
            "StartLine": 3,
            "EndLine": 3,
            "StartColumn": 1,
            "EndColumn": 40,
            "Line": f'ADMIN_API_KEY = "{secret}"',
            "Match": f'ADMIN_API_KEY = "{secret}"',
            "Secret": secret,
            "File": "app/config.py",
            "Commit": "0123456789abcdef0123",
            "Entropy": 4.1,
            "Tags": [],
            "Fingerprint": "0123456789abcdef0123:app/config.py:generic-api-key:3",
        }
    ]
    ctx = ParseContext(Limits(), CancelToken())
    report, _, _ = parse_report(json.dumps(doc).encode(), "leaks.json", ctx)
    out = json.dumps([r.to_json() for r in report.results], ensure_ascii=False)
    assert secret not in out
    assert "…dddd" in out
    result = report.results[0]
    assert result.secret_masked
    assert result.message == "Detected a Generic API Key. (commit 0123456789ab)"


def test_gitleaks_empty_report_is_not_detected_as_gitleaks() -> None:
    # Gitleaks menulis `[]` bila tidak ada temuan; isi itu tidak dapat dibedakan dari format lain.
    from app.importers.base import ImportFailure

    with pytest.raises(ImportFailure):
        parse_report(b"[]", "leaks.json", ParseContext(Limits(), CancelToken()))
    report, _, _ = parse_report(b"[]", "leaks.json", ParseContext(Limits(), CancelToken()), "gitleaks-json")
    assert report.results == []

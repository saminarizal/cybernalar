"""Uji regresi importer terhadap fixture NYATA (tests/fixtures/*/manifest.json mencatat versi alat dan perintah).

Angka yang diuji di sini adalah jumlah yang benar-benar ada di fixture; bila fixture dibuat ulang
dengan versi alat lain, angka diperbarui bersama manifest.
"""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from app.importers.base import CancelToken, Limits, ParseContext
from app.importers.correlate import Candidate
from app.importers.registry import IMPORTERS, detect, parse_report

FIX = Path(__file__).resolve().parent / "fixtures"
# Runner CI tempat fixture Trivy/OSV-Scanner/ZAP dibuat; dibuang agar path relatif.
CI_ROOT = ("/home/runner/work/cybernalar/cybernalar/tests/sample-apps/vuln-python/",)


def parse(rel: str, bases: tuple[str, ...] = CI_ROOT):  # type: ignore[no-untyped-def]
    ctx = ParseContext(Limits(), CancelToken(), path_bases=bases)
    return parse_report((FIX / rel).read_bytes(), rel, ctx)


def fps(cands: list[Candidate] | tuple[Candidate, ...]) -> set[str]:
    return {c.fingerprint for c in cands}


@pytest.mark.parametrize(
    ("rel", "fmt", "level", "tool", "raw", "cand"),
    [
        ("bandit/bandit.json", "bandit-json", "L3", "Bandit", 12, 12),
        ("bandit/bandit.sarif", "sarif-2.1.0", "L2", "Bandit", 12, 12),
        ("semgrep/semgrep.json", "semgrep-json", "L3", "Semgrep", 5, 5),
        ("semgrep/semgrep.sarif", "sarif-2.1.0", "L2", "Semgrep OSS", 5, 5),
        ("trivy/trivy-fs.json", "trivy-json", "L3", "Trivy", 97, 97),
        ("trivy/trivy-fs.sarif", "sarif-2.1.0", "L2", "Trivy", 97, 97),
        ("osv-scanner/osv.json", "osv-json", "L3", "OSV-Scanner", 133, 75),
        ("osv-scanner/osv.sarif", "sarif-2.1.0", "L2", "osv-scanner", 75, 75),
        ("zap/zap.json", "zap-json", "L3", "ZAP", 40, 11),
        ("zap/zap.sarif", "sarif-2.1.0", "L2", "ZAP", 40, 11),
    ],
)
def test_fixture_counts_and_detection(rel: str, fmt: str, level: str, tool: str, raw: int, cand: int) -> None:
    report, candidates, parser_version = parse(rel)
    assert report.detected_format == fmt
    assert report.support_level == level
    assert report.tool_name == tool
    assert len(report.results) == raw
    assert len(candidates) == cand
    assert parser_version
    # Tidak ada path absolut yang lolos setelah prefiks akar dibuang.
    assert not any((r.location.uri or "").startswith("/") for r in report.results)


def test_manifests_match_fixture_hashes() -> None:
    import hashlib

    for manifest in FIX.glob("*/manifest.json"):
        data = json.loads(manifest.read_text())
        for name, meta in data["files"].items():
            digest = hashlib.sha256((manifest.parent / name).read_bytes()).hexdigest()
            assert digest == meta["sha256"], (
                f"{manifest.parent.name}/{name} berubah tanpa memperbarui manifest"
            )


def test_bandit_mapping_keeps_tool_values_and_masks_password() -> None:
    report, _, _ = parse("bandit/bandit.json")
    by_rule = {r.rule_id: r for r in report.results}
    sqli = by_rule["B608"]
    assert (sqli.reported_level, sqli.reported_severity, sqli.reported_confidence) == (
        "MEDIUM",
        "medium",
        "low",
    )
    assert sqli.cwe_ids == (89,)
    assert (sqli.location.uri, sqli.location.start_line) == ("src/inventory.py", 15)
    pwd = by_rule["B105"]
    assert pwd.secret_masked
    assert "hunter2" not in json.dumps(pwd.to_json())


def test_bandit_sarif_masks_password_like_json() -> None:
    report, _, _ = parse("bandit/bandit.sarif")
    pwd = next(r for r in report.results if r.rule_id == "B105")
    assert pwd.secret_masked
    assert "hunter2" not in json.dumps(pwd.to_json())


def test_semgrep_login_placeholders_are_not_evidence() -> None:
    report, _, _ = parse("semgrep/semgrep.json")
    assert all(r.snippet is None and r.tool_fingerprint is None for r in report.results)
    sqli = next(r for r in report.results if r.rule_id == "cybernalar.python.sql-string-format")
    assert sqli.cwe_ids == (89,)
    assert sqli.reported_severity == "high" and sqli.reported_level == "ERROR"


def test_trivy_classes_map_to_finding_types() -> None:
    report, _, _ = parse("trivy/trivy-fs.json")
    types = {r.finding_type for r in report.results}
    assert types == {"dependency", "configuration"}
    vuln = next(r for r in report.results if r.rule_id == "CVE-2019-14234")
    assert vuln.package is not None
    assert (vuln.package.ecosystem, vuln.package.name, vuln.package.version) == ("PyPI", "Django", "2.2.0")
    assert vuln.reported_severity == "critical" and 89 in vuln.cwe_ids
    misconfig = [r for r in report.results if r.finding_type == "configuration"]
    assert {r.location.uri for r in misconfig} == {"deploy/Dockerfile", "deploy/deployment.yaml"}


def test_osv_aliases_collapse_into_one_candidate_per_vulnerability() -> None:
    _, candidates, _ = parse("osv-scanner/osv.json")
    target = next(c for c in candidates if "CVE-2019-14234" in c.to_json()["vuln_ids"])
    members = {r.rule_id for r in target.members}
    assert len(members) == 2  # PYSEC dan GHSA untuk CVE yang sama
    assert target.to_json()["correlation_rule"] == "package_vuln"


def test_zap_instances_group_per_alert_and_cookie_values_are_masked() -> None:
    report, candidates, _ = parse("zap/zap.json")
    csp = next(c for c in candidates if c.to_json()["title"].startswith("Content Security Policy"))
    assert len(csp.members) == 4 and csp.to_json()["correlation_rule"] == "alert_instance"
    cookie = next(r for r in report.results if r.rule_id == "10010")
    assert "demo123" not in json.dumps(cookie.to_json())
    assert all(r.finding_type == "web" and r.web is not None for r in report.results)


def test_zap_sarif_drops_http_bodies() -> None:
    report, _, _ = parse("zap/zap.sarif")
    for raw in report.results:
        assert "body" not in raw.raw_json.get("webResponse", {})
        assert "demo123" not in json.dumps(raw.raw_json)


@pytest.mark.parametrize(
    ("a", "b", "expected"),
    [
        ("bandit/bandit.json", "bandit/bandit.sarif", 12),  # format berbeda, alat sama
        ("semgrep/semgrep.json", "semgrep/semgrep.sarif", 5),
        ("trivy/trivy-fs.json", "trivy/trivy-fs.sarif", 97),
        ("osv-scanner/osv.json", "osv-scanner/osv.sarif", 75),
        ("zap/zap.json", "zap/zap.sarif", 11),
        ("trivy/trivy-fs.json", "osv-scanner/osv.json", 75),  # dua alat SCA, CVE dan paket sama
        ("bandit/bandit.json", "semgrep/semgrep.json", 2),  # SQLi (CWE-89) dan command injection (CWE-78)
    ],
)
def test_cross_format_and_cross_tool_fingerprints(a: str, b: str, expected: int) -> None:
    assert len(fps(parse(a)[1]) & fps(parse(b)[1])) == expected


def test_relative_paths_require_known_root() -> None:
    report, _, _ = parse("osv-scanner/osv.json", bases=())
    assert report.results[0].location.uri.startswith("/")  # type: ignore[union-attr]
    assert any("absolute paths" in w for w in report.warnings)


@pytest.mark.parametrize("rel", ["bandit/manifest.json", "semgrep/manifest.json"])
def test_unrelated_json_is_not_detected(rel: str) -> None:
    document = json.loads((FIX / rel).read_text())
    assert detect(document, rel) is None


def test_every_importer_has_unique_format_id() -> None:
    ids = [i.format_id for i in IMPORTERS]
    assert len(ids) == len(set(ids))

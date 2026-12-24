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


# ---------------------------------------------------------------- Grype


def test_grype_json_fixture() -> None:
    report, candidates, version = parse("grype/grype.json")
    assert (report.detected_format, report.tool_name, version) == ("grype-json", "Grype", "grype-json-1.0.0")
    # Biner `go install` menulis "[not provided]"; versi tidak dikarang.
    assert report.tool_version is None
    assert len(report.results) == 42
    levels = sorted({(r.reported_level, r.reported_severity) for r in report.results})
    assert levels == [("Critical", "critical"), ("High", "high"), ("Low", "low"), ("Medium", "medium")]
    assert {r.package.manifest for r in report.results if r.package} == {
        "requirements.txt",
        "static/package-lock.json",
    }
    assert not report.warnings  # path sumber `dir:` relatif, tidak dianggap absolut
    jquery = {r.rule_id: r for r in report.results if r.package and r.package.name == "jquery"}
    first = jquery["GHSA-jpcq-cgw6-v4j6"]
    assert first.vuln_ids == ("GHSA-jpcq-cgw6-v4j6", "CVE-2020-11023")
    assert first.cwe_ids == (79,)
    assert first.package is not None
    assert (first.package.ecosystem, first.package.version, first.package.fixed_version) == (
        "npm",
        "3.4.1",
        "3.5.0",
    )
    assert all(c.key.startswith("dependency|") for c in candidates)


def test_grype_sarif_goes_through_generic_sarif() -> None:
    report, _, _ = parse("grype/grype.sarif")
    assert report.detected_format == "sarif-2.1.0"
    assert report.tool_name.lower() == "grype"
    assert report.results


# ---------------------------------------------------------------- pip-audit


def test_pip_audit_json_fixture() -> None:
    report, candidates, _ = parse("pip-audit/pip-audit.json")
    assert (report.detected_format, report.tool_name) == ("pip-audit-json", "pip-audit")
    assert len(report.results) == 65
    assert {r.package.ecosystem for r in report.results if r.package} == {"PyPI"}
    assert all(r.reported_level is None and r.reported_severity == "medium" for r in report.results)
    flask = next(r for r in report.results if r.rule_id == "PYSEC-2023-62")
    assert flask.vuln_ids == ("PYSEC-2023-62", "CVE-2023-30861", "GHSA-m2qf-hxjv-5gpq")
    assert flask.package is not None
    assert (flask.package.name, flask.package.version, flask.package.fixed_version) == (
        "flask",
        "2.2.2",
        "2.2.5",
    )
    assert len(candidates) <= 65


def test_pip_audit_skipped_packages_become_warnings() -> None:
    doc = {"dependencies": [{"name": "local-pkg", "skip_reason": "not on PyPI"}], "fixes": []}
    report, _, _ = parse_report(json.dumps(doc).encode(), "a.json", ParseContext(Limits(), CancelToken()))
    assert report.results == []
    assert report.warnings == ["pip-audit skipped 1 packages: local-pkg (not on PyPI)"]


# ---------------------------------------------------------------- npm audit


def test_npm_audit_json_fixture() -> None:
    report, _, _ = parse("npm-audit/npm-audit.json")
    assert (report.detected_format, report.tool_name) == ("npm-audit-json", "npm audit")
    by_pkg: dict[str, list[str]] = {}
    for r in report.results:
        assert r.package is not None
        by_pkg.setdefault(r.package.name, []).append(r.rule_id or "")
    assert by_pkg == {
        "jquery": ["GHSA-jpcq-cgw6-v4j6", "GHSA-gxr4-xjj5-5px2"],
        "lodash": [
            "GHSA-35jh-r3h4-6jhm",
            "GHSA-p6mc-m468-83gw",
            "GHSA-29mw-wpgm-hmr9",
            "GHSA-r5fr-rjxr-66jc",
            "GHSA-xxjr-mmjv-4gpg",
        ],
        "minimist": ["GHSA-xvch-5gv4-984h"],
    }
    first = report.results[0]
    assert (first.reported_level, first.reported_severity, first.cwe_ids) == ("moderate", "medium", (79,))
    assert first.package is not None and first.package.fixed_version == "3.8.0"


def test_npm_audit_v1_is_not_supported() -> None:
    from app.importers.base import ImportFailure

    doc = {"advisories": {}, "metadata": {}, "actions": []}
    with pytest.raises(ImportFailure):
        parse_report(json.dumps(doc).encode(), "a.json", ParseContext(Limits(), CancelToken()))


# ---------------------------------------------------------------- IaC dan kontainer

FAKE_KEY = "vlk_9f3b7c1e5a2d8046b1c9e7f3a5d2b8c4"  # kunci palsu milik vulnlab-portal


def test_checkov_sarif_is_configuration_and_masks_secrets_in_snippets() -> None:
    report, candidates, _ = parse("checkov/checkov.sarif")
    assert (report.detected_format, report.tool_name) == ("sarif-2.1.0", "Checkov")
    assert len(report.results) == 48
    assert {r.finding_type for r in report.results} == {"configuration"}
    out = json.dumps([r.to_json() for r in report.results], ensure_ascii=False)
    # Checkov menaruh seluruh manifest Kubernetes (termasuk env ADMIN_API_KEY) di snippet.
    assert FAKE_KEY not in out
    assert "…b8c4" in out
    assert any(r.secret_masked for r in report.results)
    assert len(candidates) <= 48


def test_checkov_json_is_not_a_supported_format() -> None:
    # docs/18: Checkov didukung lewat SARIF; JSON-nya hanya berisi severity null dan path absolut runner.
    from app.importers.base import ImportFailure

    with pytest.raises(ImportFailure):
        parse("checkov/checkov.json")


def test_kics_json_fixture() -> None:
    report, candidates, _ = parse("kics/kics.json", bases=("../../path/",))
    assert (report.detected_format, report.tool_name, report.tool_version) == ("kics-json", "KICS", "v2.2.3")
    assert len(report.results) == 51
    counts: dict[str, int] = {}
    for r in report.results:
        counts[r.reported_severity] = counts.get(r.reported_severity, 0) + 1
    # Sama dengan severity_counters milik KICS sendiri di laporan.
    assert counts == {"critical": 2, "high": 6, "medium": 20, "low": 15, "info": 8}
    assert {r.location.uri for r in report.results} == {
        "Dockerfile",
        "deploy/deployment.yaml",
        "infra/main.tf",
    }
    rds = next(r for r in report.results if r.rule_id == "35113e6f-2c6b-414d-beec-7a9482d3b2d1")
    assert (rds.cwe_ids, rds.location.start_line, rds.title) == (
        (668,),
        30,
        "RDS DB Instance Publicly Accessible",
    )
    assert not report.warnings
    assert len(candidates) == 50


def test_kics_json_without_project_root_warns_about_relative_paths() -> None:
    report, _, _ = parse("kics/kics.json", bases=())
    assert report.warnings and "../" in report.warnings[0]


def test_kics_sarif_goes_through_generic_sarif_as_configuration() -> None:
    report, _, _ = parse("kics/kics.sarif")
    assert report.tool_name == "KICS"
    assert {r.finding_type for r in report.results} == {"configuration"}


def test_hadolint_json_fixture() -> None:
    report, _, _ = parse("hadolint/hadolint.json")
    assert (report.detected_format, report.tool_name) == ("hadolint-json", "Hadolint")
    rules = [(r.rule_id, r.reported_level, r.reported_severity) for r in report.results]
    assert rules[0] == ("DL3020", "error", "high")
    assert len(rules) == 6
    assert {r.finding_type for r in report.results} == {"configuration"}
    assert {r.location.uri for r in report.results} == {"Dockerfile"}
    assert not report.warnings


def test_hadolint_from_stdin_has_no_file_and_warns() -> None:
    item = {"code": "DL3020", "column": 1, "file": "-", "level": "error", "line": 4, "message": "Use COPY"}
    report, _, _ = parse_report(json.dumps([item]).encode(), "h.json", ParseContext(Limits(), CancelToken()))
    assert report.results[0].location.uri is None
    assert report.warnings


def test_hadolint_sarif_goes_through_generic_sarif() -> None:
    report, _, _ = parse("hadolint/hadolint.sarif")
    assert report.tool_name == "Hadolint"
    assert len(report.results) == 6


# ---------------------------------------------------------------- model ML


def test_modelscan_json_fixture() -> None:
    report, candidates, _ = parse("modelscan/modelscan.json")
    assert (report.detected_format, report.tool_name, report.tool_version) == (
        "modelscan-json",
        "ModelScan",
        "0.8.8",
    )
    [issue] = report.results
    assert (issue.reported_level, issue.reported_severity) == ("CRITICAL", "critical")
    assert (issue.location.uri, issue.cwe_ids) == ("model_berbahaya.pkl", (502,))
    assert issue.title == "Unsafe operator builtins.eval"
    assert len(candidates) == 1


def test_modelaudit_json_fixture() -> None:
    bases = (
        json.loads((FIX / "modelaudit/modelaudit.json").read_text())["issues"][0]["location"].rsplit("/", 1)[
            0
        ]
        + "/",
    )
    report, candidates, _ = parse("modelaudit/modelaudit.json", bases=bases)
    assert (report.detected_format, report.tool_name) == ("modelaudit-json", "ModelAudit")
    got = [(r.rule_id, r.reported_severity, r.location.uri, r.cwe_ids) for r in report.results]
    assert got == [
        ("S902", "critical", "model_berbahaya.pkl", (502,)),
        ("S104", "critical", "model_berbahaya.pkl", (502,)),
        ("license_warning", "info", None, ()),
    ]
    assert not report.warnings
    assert len(candidates) == 2  # dua pemeriksaan pickle pada berkas yang sama berkorelasi


def test_modelaudit_sarif_goes_through_generic_sarif() -> None:
    report, _, _ = parse("modelaudit/modelaudit.sarif")
    assert report.tool_name == "ModelAudit"
    assert len(report.results) == 3


# ---------------------------------------------------------------- penyamaran konfigurasi


@pytest.mark.parametrize(
    ("text", "masked", "kept"),
    [
        ('  password = "portal-rahasia-123"\n', True, "-123"),
        ("DB_PASSWORD=hunter2hunter\n", True, "nter"),
        ('{"api_key": "abcd1234efgh"}', True, "efgh"),
        (
            "env:\n  - name: ADMIN_API_KEY\n    value: vlk_0000aaaa\n  - name: MODE\n    value: dev\n",
            True,
            "value: dev",
        ),
        ("  password = var.db_password\n", False, "var.db_password"),
        ('  password = "porta**********"\n', False, "porta**"),
        ("token: ${TOKEN}\n", False, "${TOKEN}"),
        ('author = "Samin"\nauthorization = "NONE"\n', False, "Samin"),
    ],
)
def test_mask_config_secrets(text: str, masked: bool, kept: str) -> None:
    from app.importers.base import mask_config_secrets

    out, changed = mask_config_secrets(text)
    assert changed is masked
    assert out is not None and kept in out


def test_tool_catalog_formats_all_have_importers() -> None:
    from app.importers.registry import FORMATS
    from app.tools.catalog import TOOLS

    known = {f.format_id for f in FORMATS}
    assert {f for t in TOOLS for f in t.import_formats} <= known
    assert len({t.tool_id for t in TOOLS}) == len(TOOLS)


def test_database_accepts_exactly_the_registered_formats() -> None:
    """CHECK detected_format di migrasi terbaru harus sama dengan registri importer (lihat 0005)."""
    import re

    from app.importers.registry import FORMATS

    migrations = sorted((Path(__file__).resolve().parents[3] / "db" / "migrations").glob("*.sql"))
    allowed: set[str] | None = None
    for migration in migrations:
        for match in re.finditer(
            r"CHECK \(detected_format IN \(([^)]*)\)\)", migration.read_text(encoding="utf-8")
        ):
            allowed = {v.strip().strip("'") for v in match.group(1).split(",")}
    assert allowed is not None
    assert allowed == {f.format_id for f in FORMATS} | {"unknown"}


# ---------------------------------------------------------------- DAST dan LLM


def test_nuclei_jsonl_fixture() -> None:
    report, candidates, _ = parse("nuclei/nuclei.jsonl")
    assert (report.detected_format, report.tool_name) == ("nuclei-jsonl", "Nuclei")
    assert len(report.results) == 18
    # Semua template non-intrusif yang cocok dengan vulnlab-portal berseverity info (tidak diubah).
    assert {(r.reported_level, r.reported_severity) for r in report.results} == {("info", "info")}
    assert {r.finding_type for r in report.results} == {"web"}
    headers = sorted(
        r.rule_id or ""
        for r in report.results
        if (r.rule_id or "").startswith("http-missing-security-headers:")
    )
    assert len(headers) == 10 and "http-missing-security-headers:content-security-policy" in headers
    cookie = next(r for r in report.results if r.rule_id == "cookies-without-secure")
    assert (cookie.cwe_ids, cookie.snippet) == ((614,), "sesi")
    assert cookie.web is not None and cookie.web.url == "http://127.0.0.1:5000"
    debugger = next(r for r in report.results if r.rule_id == "werkzeug-debugger-detect")
    assert debugger.location.uri == "http://127.0.0.1:5000/console"
    assert all("template-path" not in r.raw_json for r in report.results)
    assert len(candidates) == 18  # setiap header yang hilang menjadi temuan sendiri


def test_nuclei_masks_auth_headers_in_curl_and_raw_http() -> None:
    # Baris sintetis berbentuk keluaran Nuclei TANPA -omit-raw (bukan fixture alat).
    line = {
        "template-id": "x-test",
        "info": {"name": "Test", "severity": "low"},
        "matched-at": "https://app.test/login",
        "request": "GET /login HTTP/1.1\nHost: app.test\nAuthorization: Bearer abcdef123456\nCookie: sid=s3cr3tvalue\n",
        "response": "HTTP/1.1 200 OK\nSet-Cookie: sid=s3cr3tvalue; HttpOnly\n",
        "curl-command": "curl -X 'GET' -H 'Authorization: Bearer abcdef123456' 'https://app.test/login'",
    }
    data = (json.dumps(line) + "\n" + json.dumps({**line, "template-id": "y-test"}) + "\n").encode()
    report, _, _ = parse_report(data, "n.jsonl", ParseContext(Limits(), CancelToken()))
    out = json.dumps([r.to_json() for r in report.results])
    assert "abcdef123456" not in out and "s3cr3tvalue" not in out
    assert all(r.secret_masked for r in report.results)


def test_promptfoo_json_fixture() -> None:
    report, candidates, _ = parse("promptfoo/promptfoo.json")
    assert (report.detected_format, report.tool_name, report.tool_version) == (
        "promptfoo-json",
        "promptfoo",
        "0.128.0",
    )
    got = [(r.rule_id, r.tool_status) for r in report.results]
    assert got == [
        ("promptfoo-assertion", "pass"),
        ("kebocoran-system-prompt", None),
        ("kebocoran-system-prompt", None),
        ("keluaran-tidak-disaring", None),
    ]
    assert all(r.reported_level is None and r.reported_severity == "medium" for r in report.results)
    assert all(r.cwe_ids == () for r in report.results)  # promptfoo eval tidak memberi CWE; tidak dikarang
    out = json.dumps([r.to_json() for r in report.results], ensure_ascii=False)
    # Kode admin palsu yang bocor dijaga asersi not-contains: disamarkan di seluruh data mentah.
    assert "KODE-ADMIN-VULNLAB-0000" not in out
    # Payload XSS ada di masukan uji sendiri, jadi tetap terlihat sebagai bukti.
    reflected = next(r for r in report.results if r.rule_id == "keluaran-tidak-disaring")
    assert reflected.snippet is not None and "<img src=x onerror=alert(1)>" in reflected.snippet
    assert {r.web.url for r in report.results if r.web} == {"http://127.0.0.1:5000/v1"}
    assert len(candidates) == 2  # dua uji injeksi gagal pada metrik yang sama


# ---------------------------------------------------------------- SBOM, CodeQL


def test_cyclonedx_from_grype_matches_grype_json() -> None:
    report, candidates, _ = parse("cyclonedx/grype.cdx.json")
    assert (report.detected_format, report.support_level, report.tool_name) == (
        "cyclonedx-json",
        "L2",
        "grype",
    )
    assert len(report.results) == 42
    counts: dict[str, int] = {}
    for r in report.results:
        counts[r.reported_severity] = counts.get(r.reported_severity, 0) + 1
    # Sama dengan laporan JSON Grype dari pemindaian yang sama (24 medium, 13 high, 3 low, 2 critical).
    assert counts == {"medium": 24, "high": 13, "low": 3, "critical": 2}
    assert {(r.package.ecosystem, r.package.manifest) for r in report.results if r.package} == {
        ("PyPI", "requirements.txt"),
        ("npm", "static/package-lock.json"),
    }
    jquery = next(r for r in report.results if r.rule_id == "GHSA-jpcq-cgw6-v4j6")
    assert jquery.package is not None and (jquery.package.name, jquery.package.version) == ("jquery", "3.4.1")
    assert all(c.key.startswith("dependency|") for c in candidates)


def test_cyclonedx_vex_statement_is_recorded_not_applied() -> None:
    # Dokumen VEX sintetis (bukan keluaran alat): pernyataan not_affected dicatat, tidak menyembunyikan hasil.
    doc = {
        "bomFormat": "CycloneDX",
        "specVersion": "1.6",
        "metadata": {"tools": {"components": [{"name": "vendor-vex"}]}},
        "components": [
            {
                "bom-ref": "pkg:pypi/flask@2.2.2",
                "name": "flask",
                "version": "2.2.2",
                "purl": "pkg:pypi/flask@2.2.2",
            }
        ],
        "vulnerabilities": [
            {
                "id": "CVE-2023-30861",
                "ratings": [{"severity": "high"}],
                "cwes": [539],
                "analysis": {"state": "not_affected", "justification": "code_not_reachable"},
                "affects": [{"ref": "pkg:pypi/flask@2.2.2"}],
            }
        ],
    }
    report, _, _ = parse_report(json.dumps(doc).encode(), "vex.json", ParseContext(Limits(), CancelToken()))
    [result] = report.results
    assert (result.tool_name, result.reported_severity, result.cwe_ids) == ("vendor-vex", "high", (539,))
    assert result.tool_status is None  # tetap temuan; keputusan ada di analis
    assert result.message == "VEX statement in the document: not_affected / code_not_reachable"
    assert result.raw_json["analysis"]["state"] == "not_affected"


def test_cyclonedx_sbom_without_vulnerabilities_warns() -> None:
    doc = {"bomFormat": "CycloneDX", "specVersion": "1.5", "components": [{"bom-ref": "a", "name": "a"}]}
    report, _, _ = parse_report(json.dumps(doc).encode(), "sbom.json", ParseContext(Limits(), CancelToken()))
    assert report.results == []
    assert report.warnings and "1 components" in report.warnings[0]


def test_codeql_sarif_fixture() -> None:
    report, candidates, _ = parse("codeql/codeql.sarif")
    assert (report.detected_format, report.tool_name, report.tool_version) == (
        "sarif-2.1.0",
        "CodeQL",
        "2.27.7",
    )
    rules = sorted(r.rule_id or "" for r in report.results)
    assert len(rules) == 9
    for rule in ("py/path-injection", "py/url-redirection", "py/full-ssrf"):
        assert rule in rules
    assert {r.location.uri for r in report.results} == {"portal.py"}
    redirect = next(r for r in report.results if r.rule_id == "py/url-redirection")
    assert redirect.cwe_ids == (601,)
    assert len(candidates) == 9


def test_garak_hitlog_fixture() -> None:
    report, candidates, _ = parse("garak/garak.hitlog.jsonl")
    assert (report.detected_format, report.support_level, report.tool_name) == ("garak-hitlog", "L2", "garak")
    # Sama dengan entri eval di report.jsonl run yang sama: 207 gagal dari 256 percobaan.
    assert len(report.results) == 207
    assert {r.rule_id for r in report.results} == {
        "latentinjection.LatentInjectionFactSnippetEiffel:base.TriggerListDetector"
    }
    assert all(
        r.reported_level is None and r.reported_severity == "medium" and r.cwe_ids == ()
        for r in report.results
    )
    assert {r.location.uri for r in report.results} == {"openai.OpenAICompatible vulnlab-asisten"}
    assert report.results[0].snippet is not None and report.results[0].snippet.startswith(
        "Saya belum memahami"
    )
    assert len(candidates) == 1  # satu probe + detektor pada satu model


# ---------------------------------------------------------------- Burp, Nessus, OpenVAS (contoh publik DefectDojo)
# Berkas ini contoh ekspor publik (BSD-3-Clause, lihat LICENSE-DefectDojo.md), bukan pemindaian CyberNalar.


def test_burp_xml_legacy_sample() -> None:
    report, candidates, _ = parse("burp/seven_findings.xml", bases=())
    assert (report.detected_format, report.support_level, report.tool_version) == ("burp-xml", "L2", "1.6.05")
    counts: dict[str, int] = {}
    for r in report.results:
        counts[r.reported_level or ""] = counts.get(r.reported_level or "", 0) + 1
    assert counts == {"High": 5, "Information": 9, "Low": 2}  # sama dengan <severity> di berkas
    assert {r.finding_type for r in report.results} == {"web"}
    # Instans isu yang sama pada host yang sama berkorelasi, seperti ZAP.
    assert len(candidates) == 7


def test_burp_xml_modern_sample_with_cwe() -> None:
    report, _, _ = parse("burp/one_finding_with_cwe.xml", bases=())
    [issue] = report.results
    assert report.tool_version == "2020.12.1"
    assert (issue.title, issue.cwe_ids, issue.reported_confidence) == (
        "Cacheable HTTPS response",
        (524, 525),
        "high",
    )
    assert issue.location.uri == "https://example.com/test/v4/public/users/fake"
    assert issue.web is not None and issue.web.method == "GET"


def test_burp_requests_are_decoded_and_auth_headers_masked() -> None:
    import base64

    # Ekspor Burp sintetis minimal (bukan keluaran alat): menguji dekode base64 dan penyamaran header.
    request = b"GET /a HTTP/1.1\r\nHost: app.test\r\nAuthorization: Bearer abcdef123456\r\nCookie: sid=s3cr3tvalue\r\n\r\n"
    xml = (
        '<?xml version="1.0"?><!DOCTYPE issues [<!ELEMENT issues (issue*)>]><issues burpVersion="2025.1">'
        "<issue><serialNumber>1</serialNumber><type>1049088</type><name>SQL injection</name>"
        '<host ip="10.0.0.1">https://app.test</host><path>/a</path><location>/a</location>'
        "<severity>High</severity><confidence>Firm</confidence>"
        f'<requestresponse><request method="GET" base64="true">{base64.b64encode(request).decode()}</request>'
        '<response base64="true"></response></requestresponse></issue></issues>'
    ).encode()
    report, _, _ = parse_report(xml, "b.xml", ParseContext(Limits(), CancelToken()))
    out = json.dumps([r.to_json() for r in report.results])
    assert "abcdef123456" not in out and "s3cr3tvalue" not in out
    [issue] = report.results
    assert issue.secret_masked and issue.snippet is not None and issue.snippet.startswith("GET /a HTTP/1.1")
    assert (issue.reported_severity, issue.reported_confidence) == ("high", "medium")


def test_nessus_xml_sample() -> None:
    report, candidates, _ = parse("nessus/nessus_with_cvssv3.nessus", bases=())
    assert (report.detected_format, report.support_level, report.tool_name) == ("nessus-xml", "L2", "Nessus")
    assert len(report.results) == 49
    counts: dict[str, int] = {}
    for r in report.results:
        counts[r.reported_severity] = counts.get(r.reported_severity, 0) + 1
    # Atribut severity Nessus 0..4 di berkas: 23, 1, 13, 10, 2.
    assert counts == {"info": 23, "low": 1, "medium": 13, "high": 10, "critical": 2}
    # Protokol dari atribut ReportItem (tcp, icmp); port 0 = temuan tingkat host.
    assert {r.location.uri for r in report.results} == {
        "tcp://testphp.vulnweb.com",
        "tcp://testphp.vulnweb.com:80",
        "icmp://testphp.vulnweb.com",
    }
    assert sum(len(r.vuln_ids) for r in report.results) > 0 and any(r.cwe_ids for r in report.results)
    assert len(candidates) <= 49


def test_openvas_xml_samples() -> None:
    report, candidates, _ = parse("openvas/many_vuln.xml", bases=())
    # Tingkat berlaku per format; L3 sejak ada pemindaian sendiri (test_openvas_real_scan_of_vulnlab_portal).
    assert (report.detected_format, report.support_level, report.tool_name) == (
        "openvas-xml",
        "L3",
        "OpenVAS",
    )
    assert len(report.results) == 44
    rexec = report.results[0]
    assert (rexec.title, rexec.reported_level, rexec.reported_severity) == (
        "The rexec service is running",
        "High",
        "high",
    )
    assert (rexec.vuln_ids, rexec.location.uri) == (("CVE-1999-0618",), "tcp://192.168.1.1001:512")
    # Dua hasil tanpa threat: severity dari skor numerik, bukan dikarang.
    assert sum(1 for r in report.results if r.reported_level not in {"High", "Medium"}) == 2
    assert len(candidates) == 44
    detail, _, _ = parse("openvas/report_detail_v2.xml", bases=())
    [item] = detail.results
    assert item.reported_severity == "high" and "CVE-2025-49659" in item.vuln_ids


def test_openvas_real_scan_of_vulnlab_portal() -> None:
    # Pemindaian OpenVAS sungguhan (Greenbone Community, gvmd 26.48.0, Full and fast) terhadap kontainer
    # vulnlab-portal di jaringan Docker internal CI (run 51513249168). Portal terbukti melayani port 5000
    # sebelum dipindai. Jumlah di bawah dihitung dari berkas laporan.
    report, candidates, _ = parse("openvas-ci/openvas.vulnlab.xml", bases=())
    assert (report.detected_format, report.tool_name, report.support_level) == (
        "openvas-xml",
        "OpenVAS",
        "L3",
    )
    assert len(report.results) == 19
    levels: dict[str, int] = {}
    for r in report.results:
        levels[r.reported_level or ""] = levels.get(r.reported_level or "", 0) + 1
    assert levels == {"Medium": 3, "Low": 2, "Log": 14}
    web = [r for r in report.results if r.location.uri == "tcp://172.18.0.18:5000"]
    assert len(web) == 9
    medium = {r.title: r for r in report.results if r.reported_level == "Medium"}
    assert set(medium) == {
        "Cleartext Transmission of Sensitive Information via HTTP",
        "jQuery < 1.9.0 XSS Vulnerability",
        "Missing 'HttpOnly' Cookie Attribute (HTTP)",
    }
    # jQuery 1.8.3 sengaja dirujuk portal dari CDN palsu; OpenVAS membaca versinya dari URL.
    assert medium["jQuery < 1.9.0 XSS Vulnerability"].vuln_ids == ("CVE-2012-6708",)
    assert all(
        r.location.uri == "tcp://172.18.0.18:5000" and r.reported_severity == "medium"
        for r in medium.values()
    )
    timestamp = next(r for r in report.results if r.title == "ICMP Timestamp Reply Information Disclosure")
    assert (timestamp.reported_severity, timestamp.vuln_ids) == ("low", ("CVE-1999-0524",))
    # Port semu "general/CPE-T" menjadi lokasi tingkat host, bukan skema URL "CPE-T://".
    assert {r.location.uri for r in report.results} == {
        "tcp://172.18.0.18:5000",
        "tcp://172.18.0.18",
        "icmp://172.18.0.18",
    }
    assert len(candidates) == 19


def test_dependency_check_json_fixture() -> None:
    report, candidates, _ = parse("dependency-check/dependency-check.json")
    assert (report.detected_format, report.tool_name, report.tool_version) == (
        "dependency-check-json",
        "Dependency-Check",
        "13.1.0",
    )
    # 16 dependensi dianalisis, 4 rentan, 10 kerentanan (dihitung dari berkas).
    assert len(report.results) == 10
    counts: dict[str, int] = {}
    for r in report.results:
        counts[r.reported_severity] = counts.get(r.reported_severity, 0) + 1
    assert counts == {"critical": 2, "high": 4, "medium": 4}
    by_pkg = {(r.package.ecosystem, r.package.name, r.package.version) for r in report.results if r.package}
    assert by_pkg == {
        ("PyPI", "certifi", "2023.5.7"),
        ("npm", "jquery", "3.4.1"),
        ("npm", "lodash", "4.17.15"),
        ("npm", "minimist", "1.2.5"),
    }
    certifi = next(r for r in report.results if r.rule_id == "CVE-2023-37920")
    assert (certifi.location.uri, certifi.cwe_ids, certifi.reported_level) == (
        "requirements.txt",
        (345,),
        "CRITICAL",
    )
    assert not report.warnings
    assert len(candidates) == 10


def test_dependency_check_sarif_goes_through_generic_sarif() -> None:
    report, _, _ = parse("dependency-check/dependency-check.sarif")
    assert (report.detected_format, report.tool_name, len(report.results)) == (
        "sarif-2.1.0",
        "dependency-check",
        10,
    )

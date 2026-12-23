"""Masukan tidak tepercaya: batas, JSON berbahaya, format salah, pembatalan (ADR-0009, docs/04 §5)."""

from __future__ import annotations

import json
from pathlib import Path

import pytest

from app.importers.base import (
    CancelToken,
    ImportErrorCode,
    ImportFailure,
    JsonLines,
    Limits,
    ParseContext,
    XmlDocument,
    load_document,
    load_json,
    normalize_path,
    vuln_ids,
)
from app.importers.registry import parse_report

FIX = Path(__file__).resolve().parent / "fixtures"


def ctx(limits: Limits | None = None, cancel: CancelToken | None = None) -> ParseContext:
    return ParseContext(limits or Limits(), cancel or CancelToken())


def code_of(data: bytes, limits: Limits | None = None, expected: str = "auto") -> ImportErrorCode:
    with pytest.raises(ImportFailure) as info:
        parse_report(data, "x.json", ctx(limits), expected)
    return info.value.code


def test_size_limit() -> None:
    assert code_of(b"{}" + b" " * 100, Limits(max_bytes=10)) is ImportErrorCode.TOO_LARGE


def test_depth_limit() -> None:
    nested = b'{"a":' * 70 + b"1" + b"}" * 70
    assert code_of(nested, Limits(max_json_depth=64)) is ImportErrorCode.SCHEMA_INVALID


def test_pathological_nesting_does_not_crash() -> None:
    assert code_of(b"[" * 200_000 + b"]" * 200_000) is ImportErrorCode.SCHEMA_INVALID


@pytest.mark.parametrize("payload", [b'{"version": NaN}', b'{"a": Infinity}'])
def test_non_standard_constants_rejected(payload: bytes) -> None:
    assert code_of(payload) is ImportErrorCode.SCHEMA_INVALID


def test_duplicate_keys_rejected() -> None:
    assert code_of(b'{"version":"2.1.0","version":"2.0.0","runs":[]}') is ImportErrorCode.SCHEMA_INVALID


def test_not_json_and_not_utf8() -> None:
    assert code_of(b"<?xml version='1.0'?><OWASPZAPReport/>") is ImportErrorCode.UNSUPPORTED_FORMAT
    assert code_of(b"\xff\xfe{\x00}\x00") is ImportErrorCode.UNSUPPORTED_FORMAT


def test_unknown_json_structure() -> None:
    assert code_of(json.dumps({"hello": "world"}).encode()) is ImportErrorCode.UNSUPPORTED_FORMAT


def test_sarif_other_version_rejected() -> None:
    doc = {"version": "2.0.0", "$schema": "https://example/sarif-2.0.0.json", "runs": []}
    assert code_of(json.dumps(doc).encode()) is ImportErrorCode.UNSUPPORTED_FORMAT


def test_expected_format_must_match_content() -> None:
    data = (FIX / "bandit/bandit.json").read_bytes()
    assert code_of(data, expected="trivy-json") is ImportErrorCode.UNSUPPORTED_FORMAT


def test_result_count_limit() -> None:
    data = (FIX / "bandit/bandit.json").read_bytes()
    assert code_of(data, Limits(max_results=5)) is ImportErrorCode.TOO_LARGE


def test_cancellation_is_cooperative() -> None:
    token = CancelToken()
    token.cancel()
    with pytest.raises(ImportFailure) as info:
        parse_report((FIX / "trivy/trivy-fs.json").read_bytes(), "t.json", ctx(cancel=token))
    assert info.value.code is ImportErrorCode.CANCELLED


def test_bom_is_accepted() -> None:
    assert load_json(b"\xef\xbb\xbf{}", Limits()) == {}


@pytest.mark.parametrize(
    ("uri", "bases", "expected"),
    [
        ("file:///repo/src/a.py", ("/repo/",), ("src/a.py", False)),
        ("./src//a.py", (), ("src/a.py", False)),
        ("src\\win\\a.py", (), ("src/win/a.py", False)),
        ("/elsewhere/a.py", ("/repo/",), ("/elsewhere/a.py", True)),
        ("C:/work/a.py", (), ("C:/work/a.py", True)),
    ],
)
def test_normalize_path(uri: str, bases: tuple[str, ...], expected: tuple[str, bool]) -> None:
    assert normalize_path(uri, bases) == expected


def test_vuln_ids_are_validated_and_canonicalised() -> None:
    assert vuln_ids(["cve-2020-1", "GHSA-ABCD-efgh-1234", "PYSEC-2019-10", "not an id", "CVE-2020-1"]) == (
        "CVE-2020-1",
        "GHSA-abcd-efgh-1234",
        "PYSEC-2019-10",
    )


def test_cwe_is_never_guessed_from_message() -> None:
    sarif = {
        "version": "2.1.0",
        "runs": [
            {
                "tool": {"driver": {"name": "SomeTool", "rules": [{"id": "r1"}]}},
                "results": [{"ruleId": "r1", "message": {"text": "Looks like CWE-89 SQL injection"}}],
            }
        ],
    }
    report, _, _ = parse_report(json.dumps(sarif).encode(), "s.sarif", ctx())
    assert report.support_level == "L1"
    assert report.results[0].cwe_ids == ()


def test_suppressed_and_pass_results_are_not_candidates() -> None:
    sarif = {
        "version": "2.1.0",
        "runs": [
            {
                "tool": {"driver": {"name": "SomeTool"}},
                "results": [
                    {"ruleId": "a", "message": {"text": "m"}, "suppressions": [{"kind": "inSource"}]},
                    {"ruleId": "b", "message": {"text": "m"}, "kind": "pass"},
                    {"ruleId": "c", "message": {"text": "m"}, "level": "error"},
                ],
            }
        ],
    }
    report, candidates, _ = parse_report(json.dumps(sarif).encode(), "s.sarif", ctx())
    assert [r.tool_status for r in report.results] == ["suppressed", "pass", None]
    assert len(candidates) == 1 and candidates[0].to_json()["severity"] == "high"


# ---------------------------------------------------------------- JSON Lines dan XML (0.2.0)


def test_json_lines_parsed_line_by_line() -> None:
    doc = load_document(b'{"a":1}\n\n{"a":2}\n', Limits())
    assert isinstance(doc, JsonLines)
    assert [(item.line, item.value["a"]) for item in doc.lines] == [(1, 1), (3, 2)]


def test_json_lines_bad_line_reports_line_number() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b'{"a":1}\n{"a":\n', Limits())
    assert info.value.code is ImportErrorCode.SCHEMA_INVALID
    assert "line 2" in info.value.detail


def test_json_lines_rejects_non_object_line() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b'{"a":1}\n[1,2]\n', Limits())
    assert "Line 2" in info.value.detail


def test_json_lines_per_line_limit_and_duplicate_keys() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b'{"a":1}\n{"b":"' + b"x" * 100 + b'"}\n', Limits(max_line_bytes=50))
    assert info.value.code is ImportErrorCode.TOO_LARGE
    with pytest.raises(ImportFailure) as info:
        load_document(b'{"a":1}\n{"b":1,"b":2}\n', Limits())
    assert info.value.code is ImportErrorCode.SCHEMA_INVALID


def test_json_lines_result_limit() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b'{"a":1}\n' * 5, Limits(max_results=3))
    assert info.value.code is ImportErrorCode.TOO_LARGE


def test_empty_file_rejected() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b"  \n", Limits())
    assert info.value.code is ImportErrorCode.UNSUPPORTED_FORMAT


def test_xml_internal_element_dtd_accepted() -> None:
    # Ekspor Burp memakai DTD internal yang hanya berisi deklarasi elemen.
    data = b'<?xml version="1.0"?><!DOCTYPE issues [<!ELEMENT issues (issue*)>]><issues><issue/></issues>'
    doc = load_document(data, Limits())
    assert isinstance(doc, XmlDocument)
    assert doc.root.tag == "issues"


@pytest.mark.parametrize(
    "payload",
    [
        # XXE: entitas eksternal ke berkas lokal.
        b'<?xml version="1.0"?><!DOCTYPE r [<!ENTITY x SYSTEM "file:///etc/passwd">]><r>&x;</r>',
        # Billion laughs: entitas bersarang.
        b'<?xml version="1.0"?><!DOCTYPE r [<!ENTITY a "aaaa"><!ENTITY b "&a;&a;&a;">]><r>&b;</r>',
        # Entitas parameter dengan DTD eksternal.
        b'<?xml version="1.0"?><!DOCTYPE r [<!ENTITY % p SYSTEM "http://127.0.0.1/x.dtd"> %p;]><r/>',
    ],
)
def test_xml_entities_and_external_references_rejected(payload: bytes) -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(payload, Limits())
    assert info.value.code is ImportErrorCode.SCHEMA_INVALID


def test_xml_external_dtd_rejected() -> None:
    data = b'<?xml version="1.0"?><!DOCTYPE r SYSTEM "http://127.0.0.1/r.dtd"><r/>'
    with pytest.raises(ImportFailure) as info:
        load_document(data, Limits())
    assert info.value.code is ImportErrorCode.SCHEMA_INVALID


def test_xml_element_limit_and_malformed() -> None:
    with pytest.raises(ImportFailure) as info:
        load_document(b"<r>" + b"<i/>" * 20 + b"</r>", Limits(max_xml_elements=10))
    assert info.value.code is ImportErrorCode.TOO_LARGE
    with pytest.raises(ImportFailure) as info:
        load_document(b"<r><i></r>", Limits())
    assert info.value.code is ImportErrorCode.SCHEMA_INVALID

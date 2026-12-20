"""Importer JSON asli Bandit (`bandit -f json`), dukungan L3.

Untuk pemeriksaan kata sandi tertanam (B105, B106, B107) literal string pada potongan kode
disamarkan sebelum disimpan: CyberNalar tidak menyimpan nilai rahasia.
"""

from __future__ import annotations

import re
from typing import Any

from app.importers.base import (
    Confidence,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_dict,
    as_list,
    as_pos_int,
    as_str,
    cwe_list,
    iter_with_index,
    mask_secret,
    normalize_path,
    pointer,
)

SEVERITY: dict[str, Severity] = {"HIGH": "high", "MEDIUM": "medium", "LOW": "low", "UNDEFINED": "info"}
CONFIDENCE: dict[str, Confidence] = {"HIGH": "high", "MEDIUM": "medium", "LOW": "low"}
SECRET_TESTS = frozenset({"B105", "B106", "B107"})
_STRING_LITERAL = re.compile(r"""(?P<q>['"])(?P<v>(?:(?!(?P=q)).){4,})(?P=q)""")


def mask_string_literals(code: str) -> tuple[str, bool]:
    masked = False

    def repl(match: re.Match[str]) -> str:
        nonlocal masked
        masked = True
        return match.group("q") + mask_secret(match.group("v")) + match.group("q")

    return _STRING_LITERAL.sub(repl, code), masked


class BanditJsonImporter:
    format_id = "bandit-json"
    parser_version = "bandit-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if not isinstance(doc.get("results"), list) or not isinstance(doc.get("metrics"), dict):
            return 0.0
        first = next((r for r in doc["results"] if isinstance(r, dict)), None)
        if first is not None:
            return 0.95 if "test_id" in first and "issue_severity" in first else 0.0
        return 0.8 if "generated_at" in doc and "_totals" in doc["metrics"] else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        items = as_list(doc.get("results"))
        results: list[RawResult] = []
        for index, item in iter_with_index(items):
            ctx.tick(len(items))
            test_id = as_str(item.get("test_id"))
            code = as_str(item.get("code"))
            text = as_str(item.get("issue_text"))
            raw_json = dict(item)
            secret_masked = False
            if test_id in SECRET_TESTS:
                # Literal kata sandi muncul di `code` dan di `issue_text`
                # ("Possible hardcoded password: '...'").
                if code:
                    code, masked_code = mask_string_literals(code)
                    raw_json["code"] = code
                    secret_masked = secret_masked or masked_code
                if text:
                    text, masked_text = mask_string_literals(text)
                    raw_json["issue_text"] = text
                    secret_masked = secret_masked or masked_text
            line_range = [n for n in as_list(item.get("line_range")) if isinstance(n, int)]
            col = item.get("col_offset")
            end_col = item.get("end_col_offset")
            path, _ = normalize_path(as_str(item.get("filename")), ctx.path_bases)
            raw_sev = as_str(item.get("issue_severity"))
            results.append(
                RawResult(
                    json_pointer=pointer("results", index),
                    tool_name="Bandit",
                    rule_id=test_id,
                    reported_level=raw_sev,
                    reported_severity=SEVERITY.get((raw_sev or "").upper(), "info"),
                    message=text,
                    finding_type="code",
                    title=as_str(item.get("test_name")),
                    location=SourceLocation(
                        uri=path,
                        start_line=as_pos_int(item.get("line_number")),
                        # Bandit memakai kolom berbasis 0; kontrak memakai berbasis 1.
                        start_column=col + 1 if isinstance(col, int) and col >= 0 else None,
                        end_line=max(line_range) if line_range else None,
                        end_column=end_col + 1 if isinstance(end_col, int) and end_col >= 0 else None,
                    ),
                    cwe_ids=cwe_list([as_dict(item.get("issue_cwe")).get("id")]),
                    reported_confidence=CONFIDENCE.get((as_str(item.get("issue_confidence")) or "").upper()),
                    snippet=code,
                    help_uri=as_str(item.get("more_info")),
                    secret_masked=secret_masked,
                    raw_json=raw_json,
                )
            )
        errors = as_list(doc.get("errors"))
        if errors:
            ctx.warnings.append(f"Bandit melaporkan {len(errors)} berkas yang gagal dianalisis.")
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Bandit",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )

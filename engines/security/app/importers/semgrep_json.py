"""Importer JSON asli Semgrep CE / Opengrep (`semgrep scan --json`), dukungan L3.

Catatan versi: sejak Semgrep 1.100.0 sebagian field (`extra.fingerprint`, `extra.lines`) berisi
"requires login" bila pemindaian dijalankan tanpa login; importer memperlakukannya sebagai kosong.
"""

from __future__ import annotations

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
    normalize_path,
    pointer,
)

SEVERITY: dict[str, Severity] = {
    "CRITICAL": "critical",
    "HIGH": "high",
    "ERROR": "high",
    "MEDIUM": "medium",
    "WARNING": "medium",
    "LOW": "low",
    "INFO": "low",
    "INVENTORY": "info",
    "EXPERIMENT": "info",
}
CONFIDENCE: dict[str, Confidence] = {"HIGH": "high", "MEDIUM": "medium", "LOW": "low"}
LOGIN_PLACEHOLDER = "requires login"


def _clean(value: Any) -> str | None:
    text = as_str(value)
    return None if text is None or text == LOGIN_PLACEHOLDER else text


class SemgrepJsonImporter:
    format_id = "semgrep-json"
    parser_version = "semgrep-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if not isinstance(doc.get("results"), list) or "runs" in doc:
            return 0.0
        first = next((r for r in doc["results"] if isinstance(r, dict)), None)
        if first is not None:
            return 0.95 if "check_id" in first and "extra" in first else 0.0
        return 0.7 if "paths" in doc and "errors" in doc and "version" in doc else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        items = as_list(doc.get("results"))
        results: list[RawResult] = []
        for index, item in iter_with_index(items):
            ctx.tick(len(items))
            extra = as_dict(item.get("extra"))
            meta = as_dict(extra.get("metadata"))
            start = as_dict(item.get("start"))
            end = as_dict(item.get("end"))
            path, _ = normalize_path(as_str(item.get("path")), ctx.path_bases)
            raw_sev = as_str(extra.get("severity"))
            conf = CONFIDENCE.get((as_str(meta.get("confidence")) or "").upper())
            cwe_values = meta.get("cwe")
            results.append(
                RawResult(
                    json_pointer=pointer("results", index),
                    tool_name="Semgrep",
                    rule_id=as_str(item.get("check_id")),
                    reported_level=raw_sev,
                    reported_severity=SEVERITY.get((raw_sev or "").upper(), "medium"),
                    message=as_str(extra.get("message")),
                    finding_type="code",
                    location=SourceLocation(
                        uri=path,
                        start_line=as_pos_int(start.get("line")),
                        start_column=as_pos_int(start.get("col")),
                        end_line=as_pos_int(end.get("line")),
                        end_column=as_pos_int(end.get("col")),
                    ),
                    cwe_ids=cwe_list(as_list(cwe_values) if isinstance(cwe_values, list) else [cwe_values]),
                    reported_confidence=conf,
                    snippet=_clean(extra.get("lines")),
                    help_uri=as_str(meta.get("source")) or next(iter(as_list(meta.get("references"))), None),
                    tool_fingerprint=_clean(extra.get("fingerprint")),
                    raw_json=item,
                )
            )
        errors = as_list(doc.get("errors"))
        if errors:
            ctx.warnings.append(
                f"Semgrep melaporkan {len(errors)} galat pemindaian; cakupan mungkin tidak lengkap."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Semgrep",
            tool_version=as_str(doc.get("version")),
            results=results,
            warnings=ctx.warnings,
        )

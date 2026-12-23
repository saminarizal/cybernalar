"""Importer JSON asli KICS (`kics scan --report-formats json`), dukungan L3.

Setiap `queries[].files[]` menjadi satu temuan konfigurasi. JSON dipilih di atas SARIF karena
membawa severity CRITICAL dan CWE apa adanya. Nilai sensitif di `actual_value`/`search_value`
disamarkan seperti snippet IaC lain.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_list,
    as_pos_int,
    as_str,
    cwe_list,
    iter_with_index,
    mask_config_in_json,
    mask_config_secrets,
    normalize_path,
    pointer,
)

SEVERITY: dict[str, Severity] = {
    "CRITICAL": "critical",
    "HIGH": "high",
    "MEDIUM": "medium",
    "LOW": "low",
    "INFO": "info",
    "TRACE": "info",
}


class KicsJsonImporter:
    format_id = "kics-json"
    parser_version = "kics-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = document if isinstance(document, dict) else {}
        return 0.98 if "kics_version" in doc and isinstance(doc.get("queries"), list) else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = document if isinstance(document, dict) else {}
        queries = as_list(doc.get("queries"))
        total = sum(len(as_list(q.get("files"))) for q in queries if isinstance(q, dict))
        results: list[RawResult] = []
        relative_up = 0
        for q_index, query in iter_with_index(queries):
            reported = as_str(query.get("severity"))
            query_meta = {k: v for k, v in query.items() if k != "files"}
            for f_index, file in iter_with_index(as_list(query.get("files"))):
                ctx.tick(total)
                path, _ = normalize_path(as_str(file.get("file_name")), ctx.path_bases)
                relative_up += int(bool(path and path.startswith("../")))
                raw_json, masked = mask_config_in_json({**query_meta, "file": file})
                actual = as_str(file.get("actual_value"))
                expected = as_str(file.get("expected_value"))
                joined = " ".join(x for x in (as_str(query.get("description")), actual, expected) if x)
                message, msg_masked = mask_config_secrets(joined or None)
                results.append(
                    RawResult(
                        json_pointer=pointer("queries", q_index, "files", f_index),
                        tool_name="KICS",
                        rule_id=as_str(query.get("query_id")),
                        reported_level=reported,
                        reported_severity=SEVERITY.get((reported or "").upper(), "info"),
                        message=message,
                        title=as_str(query.get("query_name")),
                        finding_type="configuration",
                        location=SourceLocation(uri=path, start_line=as_pos_int(file.get("line"))),
                        cwe_ids=cwe_list([query.get("cwe")]),
                        help_uri=as_str(query.get("query_url")),
                        tool_fingerprint=as_str(file.get("similarity_id")),
                        secret_masked=masked or msg_masked,
                        raw_json=raw_json,
                    )
                )
        if relative_up:
            ctx.warnings.append(
                f"{relative_up} results use paths relative to the KICS output folder (../); "
                "set the project root on the asset so paths are normalized."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="KICS",
            tool_version=as_str(doc.get("kics_version")),
            results=results,
            warnings=ctx.warnings,
        )

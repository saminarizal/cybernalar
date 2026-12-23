"""Importer JSON asli ModelScan (`modelscan -p <path> -r json`), dukungan L3.

Setiap `issues[]` menjadi satu temuan pada berkas model. Galat pemindaian (`errors[]`) dan berkas
yang dilewati dicatat sebagai peringatan, bukan temuan, karena tidak menyatakan ada atau tidaknya
masalah keamanan.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_dict,
    as_list,
    as_str,
    iter_with_index,
    normalize_path,
    pointer,
)

SEVERITY: dict[str, Severity] = {"CRITICAL": "critical", "HIGH": "high", "MEDIUM": "medium", "LOW": "low"}


class ModelScanJsonImporter:
    format_id = "modelscan-json"
    parser_version = "modelscan-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        summary = as_dict(as_dict(document).get("summary"))
        return 0.98 if "modelscan_version" in summary and "issues" in as_dict(document) else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        summary = as_dict(doc.get("summary"))
        issues = as_list(doc.get("issues"))
        results: list[RawResult] = []
        for index, issue in iter_with_index(issues):
            ctx.tick(len(issues))
            path, _ = normalize_path(as_str(issue.get("source")), ctx.path_bases)
            reported = as_str(issue.get("severity"))
            operator = ".".join(x for x in (as_str(issue.get("module")), as_str(issue.get("operator"))) if x)
            results.append(
                RawResult(
                    json_pointer=pointer("issues", index),
                    tool_name="ModelScan",
                    rule_id=as_str(issue.get("scanner")),
                    reported_level=reported,
                    reported_severity=SEVERITY.get((reported or "").upper(), "info"),
                    message=as_str(issue.get("description")),
                    title=f"Unsafe operator {operator}" if operator else None,
                    finding_type="code",
                    location=SourceLocation(uri=path),
                    # CWE-502: Deserialization of Untrusted Data, dari kelas pemeriksaan (operator berbahaya
                    # di berkas model berserialisasi).
                    cwe_ids=(502,) if "Unsafe" in (as_str(issue.get("scanner")) or "") else (),
                    raw_json=issue,
                )
            )
        errors = as_list(doc.get("errors"))
        if errors:
            ctx.warnings.append(
                f"ModelScan reported {len(errors)} scan errors; those files were not checked."
            )
        skipped = as_list(as_dict(summary.get("skipped")).get("skipped_files"))
        if skipped:
            ctx.warnings.append(f"ModelScan skipped {len(skipped)} files.")
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="ModelScan",
            tool_version=as_str(summary.get("modelscan_version")),
            results=results,
            warnings=ctx.warnings,
        )

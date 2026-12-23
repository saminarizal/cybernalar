"""Importer JSON asli ModelAudit (`modelaudit scan <path> --format json`), dukungan L3.

Setiap `issues[]` menjadi satu temuan. ModelAudit menulis path absolut dan kadang akhiran posisi
(`model.pkl (pos 55)`); akhiran itu dipisah dan path dinormalisasi terhadap akar proyek aset.
"""

from __future__ import annotations

import re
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

SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "error": "high",
    "warning": "medium",
    "info": "info",
    "debug": "info",
}
_POS = re.compile(r"^(?P<path>.*?)\s*\(pos \d+\)$")


class ModelAuditJsonImporter:
    format_id = "modelaudit-json"
    parser_version = "modelaudit-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        keys = {"issues", "files_scanned", "bytes_scanned", "scanner_names"}
        return 0.95 if keys <= doc.keys() else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        issues = as_list(doc.get("issues"))
        results: list[RawResult] = []
        absolute = 0
        for index, issue in iter_with_index(issues):
            ctx.tick(len(issues))
            location = as_str(issue.get("location")) or None
            if location and (m := _POS.match(location)):
                location = m.group("path")
            path, is_abs = normalize_path(location, ctx.path_bases)
            absolute += int(is_abs)
            reported = as_str(issue.get("severity"))
            rule = as_str(issue.get("rule_code")) or as_str(issue.get("type"))
            details = as_dict(issue.get("details"))
            results.append(
                RawResult(
                    json_pointer=pointer("issues", index),
                    tool_name="ModelAudit",
                    rule_id=rule,
                    reported_level=reported,
                    reported_severity=SEVERITY.get((reported or "").lower(), "info"),
                    message=" ".join(x for x in (as_str(issue.get("message")), as_str(issue.get("why"))) if x)
                    or None,
                    title=as_str(issue.get("message")),
                    finding_type="code",
                    location=SourceLocation(uri=path),
                    # CWE-502 hanya bila ModelAudit sendiri menyebut opcode/pemanggilan pickle berbahaya.
                    cwe_ids=(502,) if ("opcode" in details or "pickle_rule_code" in details) else (),
                    raw_json=issue,
                )
            )
        if absolute:
            ctx.warnings.append(
                f"{absolute} issues use absolute paths; "
                "set the project root on the asset so paths are normalized."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="ModelAudit",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )

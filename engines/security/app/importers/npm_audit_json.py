"""Importer `npm audit --json` format v2 (`auditReportVersion: 2`, npm 7 ke atas), dukungan L3.

Setiap advisory di `vulnerabilities.<paket>.via[]` yang berupa objek menjadi satu hasil mentah. Entri
`via` berupa string hanya menunjuk paket lain yang rentan; advisory-nya dilaporkan di paket itu
sendiri, jadi tidak digandakan. Format v1 (npm 6 ke bawah) tidak didukung.

npm audit tidak menyebut versi terpasang; yang dicatat adalah rentang rentan dari advisory.
"""

from __future__ import annotations

import re
from typing import Any

from app.importers.base import (
    PackageRef,
    ParseContext,
    ParsedReport,
    RawResult,
    Severity,
    SourceLocation,
    as_dict,
    as_list,
    as_str,
    cwe_list,
    pointer,
    vuln_ids,
)

SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "high": "high",
    "moderate": "medium",
    "low": "low",
    "info": "info",
}
_GHSA = re.compile(r"GHSA(?:-[23456789cfghjmpqrvwx]{4}){3}", re.IGNORECASE)


class NpmAuditJsonImporter:
    format_id = "npm-audit-json"
    parser_version = "npm-audit-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        if doc.get("auditReportVersion") == 2 and isinstance(doc.get("vulnerabilities"), dict):
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        packages = as_dict(doc.get("vulnerabilities"))
        total = sum(
            1 for p in packages.values() for v in as_list(as_dict(p).get("via")) if isinstance(v, dict)
        )
        results: list[RawResult] = []
        for key, entry_any in packages.items():
            entry = as_dict(entry_any)
            name = as_str(entry.get("name")) or key
            fix = entry.get("fixAvailable")
            fixed = as_str(as_dict(fix).get("version")) if as_dict(fix).get("name") == name else None
            for v_index, via in enumerate(as_list(entry.get("via"))):
                if not isinstance(via, dict):
                    continue
                ctx.tick(total)
                url = as_str(via.get("url"))
                ghsa = _GHSA.search(url or "")
                reported = as_str(via.get("severity"))
                results.append(
                    RawResult(
                        json_pointer=pointer("vulnerabilities", key, "via", v_index),
                        tool_name="npm audit",
                        rule_id=ghsa.group(0) if ghsa else str(via.get("source")),
                        reported_level=reported,
                        reported_severity=SEVERITY.get((reported or "").lower(), "info"),
                        message=as_str(via.get("title")),
                        title=as_str(via.get("title")),
                        finding_type="dependency",
                        location=SourceLocation(),
                        cwe_ids=cwe_list(as_list(via.get("cwe"))),
                        vuln_ids=vuln_ids([ghsa.group(0)] if ghsa else []),
                        help_uri=url,
                        package=PackageRef(
                            ecosystem="npm",
                            name=name,
                            version=None,
                            fixed_version=fixed,
                            manifest=None,
                        ),
                        raw_json={**via, "package": name, "isDirect": entry.get("isDirect")},
                    )
                )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="npm audit",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )

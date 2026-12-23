"""Importer JSON asli pip-audit (`pip-audit -f json`), dukungan L3.

Setiap `dependencies[].vulns[]` menjadi satu hasil mentah ketergantungan PyPI; ID dan `aliases`
(PYSEC, CVE, GHSA) dibawa sebagai `vuln_ids` untuk korelasi dengan Grype, Trivy, dan OSV-Scanner.

pip-audit tidak melaporkan severity. Hasil diberi `medium` dengan field severity asli kosong, sama
seperti importer lain untuk alat tanpa severity; severity dari alat lain tetap terlihat lewat korelasi.
Paket yang dilewati pip-audit (`skip_reason`) dicatat sebagai peringatan, bukan temuan.
"""

from __future__ import annotations

from typing import Any

from app.importers.base import (
    PackageRef,
    ParseContext,
    ParsedReport,
    RawResult,
    SourceLocation,
    as_dict,
    as_list,
    as_str,
    iter_with_index,
    pointer,
    vuln_ids,
)


class PipAuditJsonImporter:
    format_id = "pip-audit-json"
    parser_version = "pip-audit-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        deps = doc.get("dependencies")
        if not isinstance(deps, list) or "fixes" not in doc:
            return 0.0
        first = next((d for d in deps if isinstance(d, dict)), None)
        if first is None:
            return 0.0
        return 0.95 if "name" in first and ("vulns" in first or "skip_reason" in first) else 0.0

    def accepts_empty(self, document: Any) -> bool:
        """`{"dependencies": [], "fixes": []}`: tidak ada paket yang diaudit."""
        doc = as_dict(document)
        return doc.get("dependencies") == [] and "fixes" in doc

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        deps = as_list(as_dict(document).get("dependencies"))
        total = sum(len(as_list(as_dict(d).get("vulns"))) for d in deps)
        results: list[RawResult] = []
        skipped: list[str] = []
        for d_index, dep in iter_with_index(deps):
            name = as_str(dep.get("name")) or "?"
            if (reason := as_str(dep.get("skip_reason"))) is not None:
                skipped.append(f"{name} ({reason})")
                continue
            for v_index, vuln in iter_with_index(as_list(dep.get("vulns"))):
                ctx.tick(total)
                vid = as_str(vuln.get("id"))
                fixes = as_list(vuln.get("fix_versions"))
                results.append(
                    RawResult(
                        json_pointer=pointer("dependencies", d_index, "vulns", v_index),
                        tool_name="pip-audit",
                        rule_id=vid,
                        reported_level=None,
                        reported_severity="medium",
                        message=as_str(vuln.get("description")),
                        finding_type="dependency",
                        location=SourceLocation(),
                        vuln_ids=vuln_ids([vid, *as_list(vuln.get("aliases"))]),
                        help_uri=f"https://osv.dev/vulnerability/{vid}" if vid else None,
                        package=PackageRef(
                            ecosystem="PyPI",
                            name=name,
                            version=as_str(dep.get("version")),
                            fixed_version=as_str(fixes[0]) if fixes else None,
                            manifest=None,
                        ),
                        raw_json={**vuln, "package": {"name": name, "version": dep.get("version")}},
                    )
                )
        if skipped:
            ctx.warnings.append(f"pip-audit skipped {len(skipped)} packages: " + ", ".join(skipped[:10]))
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="pip-audit",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )

"""Importer JSON asli OSV-Scanner v2 (`osv-scanner scan source --format json`), dukungan L3.

Setiap rekaman kerentanan OSV menjadi satu hasil mentah. Alias (CVE/GHSA/PYSEC) dibawa sebagai
`vuln_ids` sehingga rekaman yang merujuk kerentanan yang sama berkorelasi ke satu temuan.
"""

from __future__ import annotations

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
    iter_with_index,
    normalize_path,
    parse_score,
    pointer,
    severity_from_score,
    vuln_ids,
)

DB_SEVERITY: dict[str, Severity] = {
    "CRITICAL": "critical",
    "HIGH": "high",
    "MODERATE": "medium",
    "MEDIUM": "medium",
    "LOW": "low",
}


def _fixed_version(vuln: dict[str, Any], name: str, ecosystem: str | None) -> str | None:
    for affected in (as_dict(a) for a in as_list(vuln.get("affected"))):
        pkg = as_dict(affected.get("package"))
        if as_str(pkg.get("name")) != name or (ecosystem and as_str(pkg.get("ecosystem")) != ecosystem):
            continue
        for rng in (as_dict(r) for r in as_list(affected.get("ranges"))):
            for event in (as_dict(e) for e in as_list(rng.get("events"))):
                if (fixed := as_str(event.get("fixed"))) is not None:
                    return fixed
    return None


class OsvJsonImporter:
    format_id = "osv-json"
    parser_version = "osv-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        results = doc.get("results")
        if not isinstance(results, list) or "runs" in doc:
            return 0.0
        first = next((r for r in results if isinstance(r, dict)), None)
        if first is not None:
            return 0.95 if "packages" in first and "source" in first else 0.0
        return 0.3 if set(doc) <= {"results", "experimental_config", "experimental_licenses"} else 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        sources = as_list(doc.get("results"))
        total = sum(
            len(as_list(as_dict(p).get("vulnerabilities")))
            for s in sources
            for p in as_list(as_dict(s).get("packages"))
        )
        results: list[RawResult] = []
        absolute = 0
        for s_index, src in iter_with_index(sources):
            source = as_dict(src.get("source"))
            path, is_abs = normalize_path(as_str(source.get("path")), ctx.path_bases)
            absolute += int(is_abs)
            for p_index, pkg_entry in iter_with_index(as_list(src.get("packages"))):
                pkg = as_dict(pkg_entry.get("package"))
                name = as_str(pkg.get("name")) or "?"
                ecosystem = as_str(pkg.get("ecosystem"))
                group_score: dict[str, float] = {}
                for group in (as_dict(g) for g in as_list(pkg_entry.get("groups"))):
                    score = parse_score(group.get("max_severity"))
                    for ident in as_list(group.get("ids")):
                        if score is not None and (key := as_str(ident)):
                            group_score[key] = score
                for v_index, vuln in iter_with_index(as_list(pkg_entry.get("vulnerabilities"))):
                    ctx.tick(total)
                    vid = as_str(vuln.get("id"))
                    db = as_dict(vuln.get("database_specific"))
                    db_sev = (as_str(db.get("severity")) or "").upper()
                    score = group_score.get(vid or "")
                    severity: Severity = (
                        severity_from_score(score) if score is not None else DB_SEVERITY.get(db_sev, "info")
                    )
                    reported = f"{score:g}" if score is not None else (db_sev or None)
                    results.append(
                        RawResult(
                            json_pointer=pointer(
                                "results", s_index, "packages", p_index, "vulnerabilities", v_index
                            ),
                            tool_name="OSV-Scanner",
                            rule_id=vid,
                            reported_level=reported,
                            reported_severity=severity,
                            message=as_str(vuln.get("details")) or as_str(vuln.get("summary")),
                            finding_type="dependency",
                            title=as_str(vuln.get("summary")),
                            location=SourceLocation(uri=path),
                            cwe_ids=cwe_list(as_list(db.get("cwe_ids"))),
                            vuln_ids=vuln_ids([vid, *as_list(vuln.get("aliases"))]),
                            help_uri=f"https://osv.dev/vulnerability/{vid}" if vid else None,
                            package=PackageRef(
                                ecosystem=ecosystem,
                                name=name,
                                version=as_str(pkg.get("version")),
                                fixed_version=_fixed_version(vuln, name, ecosystem),
                                manifest=path,
                            ),
                            raw_json=vuln,
                        )
                    )
        if absolute:
            ctx.warnings.append(
                f"{absolute} sources use absolute paths; "
                "set the project root on the asset so paths are normalized."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="OSV-Scanner",
            tool_version=None,
            results=results,
            warnings=ctx.warnings,
        )

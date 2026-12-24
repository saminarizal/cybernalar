"""Importer JSON OWASP Dependency-Check (`--format JSON`, reportSchema 1.1), dukungan L3.

Setiap `dependencies[].vulnerabilities[]` menjadi satu hasil ketergantungan. Paket diambil dari purl di
`packages[]` (atau `fileName` "nama:versi"); manifest dari `filePath`, yang untuk dependensi virtual
berakhiran `:paket/versi` atau `?paket`. Kerentanan di `suppressedVulnerabilities` (aturan supresi
Dependency-Check) disimpan dengan status alat `suppressed`.

Dependency-Check mencocokkan paket lewat CPE dan analyzer Python-nya eksperimental, jadi jumlah temuannya
dapat jauh berbeda dari pip-audit atau Grype untuk berkas yang sama; nilai itu disimpan apa adanya.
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
    iter_with_index,
    normalize_path,
    pointer,
    vuln_ids,
)

SEVERITY: dict[str, Severity] = {
    "critical": "critical",
    "high": "high",
    "medium": "medium",
    "moderate": "medium",
    "low": "low",
    "info": "info",
    "unknown": "info",
}
PURL_ECOSYSTEM: dict[str, str] = {
    "pypi": "PyPI",
    "npm": "npm",
    "maven": "Maven",
    "nuget": "NuGet",
    "golang": "Go",
}
_VIRTUAL_SUFFIX = re.compile(r"(?:\?[^/]+|:[^/:]+/[^/]+)$")
_PURL = re.compile(r"^pkg:(?P<type>[^/]+)/(?P<name>[^@?#]+)(?:@(?P<version>[^?#]+))?")


def _package(dep: dict[str, Any], manifest: str | None) -> PackageRef:
    for pkg in (as_dict(p) for p in as_list(dep.get("packages"))):
        if (m := _PURL.match(as_str(pkg.get("id")) or "")) is not None:
            name = m["name"].split("/")[-1] if m["type"] != "npm" else m["name"].replace("%40", "@")
            return PackageRef(
                ecosystem=PURL_ECOSYSTEM.get(m["type"], m["type"]),
                name=name,
                version=m["version"],
                fixed_version=None,
                manifest=manifest,
            )
    name, _, version = (as_str(dep.get("fileName")) or "?").partition(":")
    return PackageRef(
        ecosystem=None, name=name, version=version or None, fixed_version=None, manifest=manifest
    )


class DependencyCheckJsonImporter:
    format_id = "dependency-check-json"
    parser_version = "dependency-check-json-1.0.0"

    def detect(self, document: Any, filename: str) -> float:
        doc = as_dict(document)
        engine = as_str(as_dict(doc.get("scanInfo")).get("engineVersion"))
        if "reportSchema" in doc and engine and isinstance(doc.get("dependencies"), list):
            return 0.98
        return 0.0

    def parse(self, document: Any, ctx: ParseContext) -> ParsedReport:
        doc = as_dict(document)
        deps = as_list(doc.get("dependencies"))
        total = sum(
            len(as_list(as_dict(d).get("vulnerabilities")))
            + len(as_list(as_dict(d).get("suppressedVulnerabilities")))
            for d in deps
        )
        results: list[RawResult] = []
        absolute = 0
        for d_index, dep in iter_with_index(deps):
            raw_path = _VIRTUAL_SUFFIX.sub("", as_str(dep.get("filePath")) or "") or None
            manifest, is_abs = normalize_path(raw_path, ctx.path_bases)
            package = _package(dep, manifest)
            for key, status in (("vulnerabilities", None), ("suppressedVulnerabilities", "suppressed")):
                for v_index, vuln in iter_with_index(as_list(dep.get(key))):
                    ctx.tick(total)
                    absolute += int(is_abs)
                    vid = as_str(vuln.get("name"))
                    reported = as_str(vuln.get("severity"))
                    refs = [as_str(as_dict(r).get("url")) for r in as_list(vuln.get("references"))]
                    results.append(
                        RawResult(
                            json_pointer=pointer("dependencies", d_index, key, v_index),
                            tool_name="Dependency-Check",
                            rule_id=vid,
                            reported_level=reported,
                            reported_severity=SEVERITY.get((reported or "").lower(), "info"),
                            message=as_str(vuln.get("description")),
                            finding_type="dependency",
                            location=SourceLocation(uri=manifest),
                            cwe_ids=cwe_list(as_list(vuln.get("cwes"))),
                            vuln_ids=vuln_ids([vid]),
                            help_uri=next((r for r in refs if r), None),
                            package=package,
                            tool_status=status,
                            raw_json={
                                **vuln,
                                "dependency": {k: dep.get(k) for k in ("fileName", "packages", "isVirtual")},
                            },
                        )
                    )
        if absolute:
            ctx.warnings.append(
                f"{absolute} results use absolute paths; "
                "set the project root on the asset so paths are normalized."
            )
        return ParsedReport(
            detected_format=self.format_id,
            support_level="L3",
            tool_name="Dependency-Check",
            tool_version=as_str(as_dict(doc.get("scanInfo")).get("engineVersion")),
            results=results,
            warnings=ctx.warnings,
        )
